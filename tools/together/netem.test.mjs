// node --test tools/together/netem.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import net from 'node:net';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { profiles, stallEnd } from './netem.mjs';

test('a stall holds what would arrive during it until it ends, and nothing else', () => {
  const stall = { every: 10, for: 2 };
  // First stall half a period in (5 s to 7 s), then every 10 s (15 s to 17 s…).
  assert.equal(stallEnd(4_000, 0, stall), 4_000);
  assert.equal(stallEnd(5_000, 0, stall), 7_000);
  assert.equal(stallEnd(6_500, 0, stall), 7_000);
  assert.equal(stallEnd(7_000, 0, stall), 7_000);
  assert.equal(stallEnd(15_500, 0, stall), 17_000);
  assert.equal(stallEnd(15_500, 0, undefined), 15_500);
});

test('every profile has a delay, a jitter under it and a rate', () => {
  for (const [name, p] of Object.entries(profiles)) {
    assert.ok(p.jitter <= p.delay, name);
    assert.ok(p.rate >= 0, name);
  }
});

test('bytes come through whole and in order, both ways, half-closed sides included', async () => {
  // An echo server that answers once the client has said all.
  const echo = net.createServer({ allowHalfOpen: true }, (s) => { const parts = []; s.on('data', (d) => parts.push(d)); s.on('end', () => s.end(Buffer.concat(parts))); });
  await new Promise((r) => echo.listen(0, '127.0.0.1', r));
  const port = 20000 + Math.floor(Math.random() * 20000);
  const proxy = spawn(process.execPath, [fileURLToPath(new URL('./netem.mjs', import.meta.url)), String(port), `127.0.0.1:${echo.address().port}`, 'funnel'], { stdio: ['ignore', 'pipe', 'inherit'] });
  try {
    await new Promise((r) => proxy.stdout.once('data', r));
    const sent = Buffer.from(Array.from({ length: 300_000 }, (_, i) => i % 251));
    const got = await new Promise((resolve, reject) => {
      const parts = [];
      const c = net.connect({ port, host: '127.0.0.1', allowHalfOpen: true }, () => {
        for (let i = 0; i < sent.length; i += 1000) c.write(sent.subarray(i, i + 1000));
        c.end();
      });
      c.on('data', (d) => parts.push(d)); c.on('end', () => resolve(Buffer.concat(parts))); c.on('error', reject);
    });
    assert.ok(got.equals(sent));
  } finally {
    proxy.kill(); echo.close();
  }
});
