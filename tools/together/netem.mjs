#!/usr/bin/env node
// A network between a Mira and Jellyfin, for the together lab (tools/server-check.ps1 -TogetherNetwork):
// node tools/together/netem.mjs <listen port> <target host:port> <profile> [log file]
// Every TCP connection made to the port goes on to the target through one shared link, each way: its speed (bytes wait
// their turn behind the others, as on one line), a delay with jitter (order kept within a connection, as TCP does),
// and, for some profiles, a stall now and then (nothing passes, either way, for a moment: Wi-Fi that drops, a relay
// that changes). A source that sends faster than the link is paused, as TCP's window would, rather than buffered here.
// Profiles are guesses of real paths, not measures: say so with any number they give. The log (JSON lines) has each
// stall, so that a timeline can be read against it. No dependency.
import net from 'node:net';
import fs from 'node:fs';
import { performance } from 'node:perf_hooks';

// delay: one way, ms; jitter: ± ms around it; rate: bits per second each way (0 = no limit); stall: every s, for s.
export const profiles = {
  // The same machine: the link only, to compare with the others.
  lan: { delay: 0, jitter: 0, rate: 0 },
  // Two homes on one tailnet, a direct WireGuard path in one country: ~25 ms there and back.
  tailscale: { delay: 12, jitter: 4, rate: 40e6 },
  // A relayed path (Funnel's ingress, a DERP relay): ~90 ms there and back, uneven.
  funnel: { delay: 45, jitter: 20, rate: 15e6 },
  // A weak path (far Wi-Fi, 4G): ~180 ms there and back, very uneven, and 2.5 s with nothing every 75 s.
  weak: { delay: 90, jitter: 60, rate: 6e6, stall: { every: 75, for: 2.5 } },
};

export function stallEnd(at, start, stall) {
  if (!stall) return at;
  const every = stall.every * 1000, length = stall.for * 1000;
  // The first stall half a period in, then each period.
  const since = at - start - every / 2;
  if (since < 0) return at;
  const into = since % every;
  return into < length ? at + (length - into) : at;
}

function main() {
  const [port, target, name, logFile] = process.argv.slice(2);
  const profile = profiles[name];
  if (!port || !target || !profile) {
    console.error(`node netem.mjs <listen port> <host:port> <${Object.keys(profiles).join('|')}> [log file]`);
    process.exit(2);
  }
  const [host, targetPort] = [target.slice(0, target.lastIndexOf(':')), Number(target.slice(target.lastIndexOf(':') + 1))];
  const start = performance.now();
  const startedAt = Date.now();
  const log = (entry) => { if (logFile) fs.appendFileSync(logFile, JSON.stringify({ at: Date.now(), ...entry }) + '\n'); };
  log({ event: 'start', profile: name, ...profile });
  if (profile.stall) {
    // Each stall in the log, by the wall clock, as the timeline reads it.
    const every = profile.stall.every * 1000;
    let stalls = 0;
    const tick = () => {
      log({ event: 'stall', seconds: profile.stall.for });
      stalls++;
      setTimeout(tick, Math.max(0, start + every / 2 + stalls * every - performance.now()));
    };
    setTimeout(tick, every / 2);
  }
  const links = { up: { free: 0 }, down: { free: 0 } };
  const high = 1 << 20, low = 256 << 10;
  let connections = 0;

  // One way of one connection: chunks leave in turn on the shared link, then arrive after the delay, in order.
  function pipe(from, to, link) {
    const queue = []; let queued = 0, last = 0, timer = null, ended = false;
    const drain = () => {
      timer = null;
      const now = performance.now();
      while (queue.length && queue[0].at <= now) {
        const { chunk } = queue.shift();
        queued -= chunk.length;
        if (!to.destroyed) to.write(chunk);
      }
      if (queued < low && from.isPaused()) from.resume();
      if (queue.length) timer = setTimeout(drain, Math.max(0, queue[0].at - performance.now()));
      else if (ended && !to.destroyed) to.end();
    };
    from.on('data', (chunk) => {
      const now = performance.now();
      const leave = Math.max(now, link.free);
      const sending = profile.rate ? (chunk.length * 8 / profile.rate) * 1000 : 0;
      link.free = leave + sending;
      let at = leave + sending + profile.delay + (profile.jitter ? (Math.random() * 2 - 1) * profile.jitter : 0);
      at = stallEnd(at, start, profile.stall);
      at = Math.max(at, last, now); last = at;
      queue.push({ at, chunk }); queued += chunk.length;
      if (queued > high) from.pause();
      if (!timer) timer = setTimeout(drain, Math.max(0, queue[0].at - performance.now()));
    });
    from.on('end', () => { ended = true; if (!timer && !queue.length && !to.destroyed) to.end(); });
  }

  // Half-open both ways: a side that has said all it had still gets what the other one sends, once it has come.
  const server = net.createServer({ allowHalfOpen: true }, (client) => {
    connections++;
    const upstream = net.connect({ host, port: targetPort, allowHalfOpen: true });
    client.setNoDelay(true); upstream.setNoDelay(true);
    const close = () => { client.destroy(); upstream.destroy(); };
    client.on('error', close); upstream.on('error', close);
    pipe(client, upstream, links.up);
    pipe(upstream, client, links.down);
  });
  server.listen(Number(port), '0.0.0.0', () => {
    console.log(`netem ${name} on ${port} → ${target} (one way ${profile.delay} ± ${profile.jitter} ms, ${profile.rate ? profile.rate / 1e6 + ' Mb/s' : 'no limit'}${profile.stall ? `, ${profile.stall.for} s stall every ${profile.stall.every} s` : ''}), started ${new Date(startedAt).toISOString()}`);
  });
  setInterval(() => log({ event: 'connections', total: connections }), 60_000).unref();
}

if (import.meta.url === `file://${process.argv[1]}` || process.argv[1]?.endsWith('netem.mjs')) main();
