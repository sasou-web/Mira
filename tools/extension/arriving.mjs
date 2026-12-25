// A download arriving on the PC of Jellyfin, as Mira for Windows reports it (LiveAgent.cs), for the checks: a file written
// piece by piece in order, its end first, where Jellyfin reads it; the pieces not here yet are zeros, as qBittorrent leaves them.
import crypto from 'node:crypto';
import fs from 'node:fs';

/** LivePhase (WatchNow.cs), as numbers in the relay's JSON. */
const PHASE = { ready: 4, done: 6 };

export class Arriving {
  /**
   * @param {{ call: Function, token: string, source: string, folder: string, seen: string, rate: number, piece?: number, device?: string }} options
   * call: the checks' own request; source: the whole file; folder: where it arrives, as this machine writes it, and `seen` as
   * Jellyfin reads it; rate: bytes a second.
   */
  constructor(options) {
    Object.assign(this, { piece: 256 * 1024, device: 'check-live-agent', ...options });
    this.bytes = fs.readFileSync(this.source);
    this.name = this.source.split('/').pop();
    this.target = `${this.folder}/${this.name}`;
    this.pieces = new Array(Math.ceil(this.bytes.length / this.piece)).fill(false);
    this.began = 0;
    this.paused = false;
    this.silent = false;
    this.id = null;
  }

  async start() {
    fs.mkdirSync(this.folder, { recursive: true });
    fs.writeFileSync(this.target, Buffer.alloc(0));
    fs.truncateSync(this.target, this.bytes.length);
    fs.chmodSync(this.target, 0o644);
    this.file = fs.openSync(this.target, 'r+');
    await this.report();
    const magnet = `magnet:?xt=urn:btih:${crypto.randomBytes(20).toString('hex')}&dn=Test`;
    const asked = await this.call('POST', 'Mira/live', { token: this.token, body: { releases: [{ magnet, name: this.name, size: this.bytes.length, seeders: 5, source: 'check' }] } });
    this.id = asked.json?.id;
    if (!this.id) throw new Error(`live: ${asked.status} ${asked.text}`);
    this.credit = 0;
    this.write(this.pieces.length - 1);
    this.last = Date.now();
    this.timer = setInterval(() => this.tick(), 200);
    this.reports = setInterval(() => { if (!this.silent) this.report().catch(() => {}); }, 1000);
    await this.report();
    return this.id;
  }

  write(index) {
    if (this.pieces[index]) return;
    const from = index * this.piece;
    const part = this.bytes.subarray(from, Math.min(this.bytes.length, from + this.piece));
    fs.writeSync(this.file, part, 0, part.length, from);
    this.pieces[index] = true;
  }

  tick() {
    const now = Date.now();
    if (!this.paused) this.credit += this.rate * (now - this.last) / 1000;
    this.last = now;
    for (let i = this.pieces.indexOf(false); i >= 0 && this.credit >= this.piece; i = this.pieces.indexOf(false)) { this.write(i); this.credit -= this.piece; }
  }

  get edge() { const at = this.pieces.indexOf(false); return at < 0 ? this.bytes.length : at * this.piece; }
  get whole() { return this.edge === this.bytes.length; }

  report() {
    const bits = Buffer.alloc(Math.ceil(this.pieces.length / 8));
    this.pieces.forEach((here, i) => { if (here) bits[i >> 3] |= 1 << (i & 7); });
    const reports = this.id ? [{
      state: { id: this.id, phase: this.whole ? PHASE.done : PHASE.ready, percent: 100, eta: null, speed: Math.round(this.rate), peers: 3, size: this.bytes.length, arrived: this.pieces.filter(Boolean).length * this.piece, name: this.name, quality: null, source: 1, sources: 1, error: null },
      path: `${this.seen}/${this.name}`, pieceSize: this.piece, fileOffset: 0, bits: bits.toString('base64'),
    }] : [];
    return this.call('POST', 'Mira/live/agent', { token: this.token, device: this.device, body: { reports, handover: true, deletes: true } });
  }

  /** Over, once: what the relay answered to « Stop and delete », and what it then tells the PC to do. */
  async stop() {
    if (this.over) return this.over;
    clearInterval(this.timer);
    clearInterval(this.reports);
    const asked = this.id ? await this.call('POST', `Mira/live/${this.id}/delete`, { token: this.token }) : null;
    const told = await this.report().catch(() => null);
    this.over = { status: asked?.status, orders: (told?.json?.controls ?? []).filter((c) => c.id === this.id).map((c) => c.action) };
    fs.closeSync(this.file);
    fs.rmSync(this.target, { force: true });
    return this.over;
  }
}
