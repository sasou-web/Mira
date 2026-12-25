// Lab only: what the interface's thread ran, from a speedscope file of dotnet-trace. node hot.mjs <file> [from s] [to s]
import { readFileSync } from 'node:fs';
const [file, from = '0', to = '1e9'] = process.argv.slice(2);
const data = JSON.parse(readFileSync(file, 'utf8')); const names = data.shared.frames.map(f => f.name);
const main = names.findIndex(n => /App\.Main\(/.test(n)); const { profiles } = data;
const profile = profiles.find(p => p.events.some(e => e.frame === main)) ?? profiles.toSorted((a, b) => b.events.length - a.events.length)[0];
const unit = profile.unit === 'milliseconds' ? 1 : profile.unit === 'seconds' ? 1000 : 1;
const isWork = names.map(n => /DispatcherOperation\.InvokeImpl|MediaContext\.|HwndSubclass|InputProviderSite|HwndMouseInput/.test(n));
const waits = names.map(n => /WaitForSingleObject|WaitOne|GetMessage|WaitHandle/.test(n));
const inclusive = new Map(), exclusive = new Map(), stack = []; let last = 0, busy = 0, total = 0;
const [a, b] = [+from * 1000, +to * 1000]; const start = profile.startValue * unit;
for (const e of profile.events) {
  const at = e.at * unit - start; const ms = Math.min(at, b) - Math.max(last, a); last = at;
  if (ms > 0 && stack.length) {
    total += ms;
    if (stack.some(f => isWork[f])) {
      busy += ms; for (const f of new Set(stack)) inclusive.set(f, (inclusive.get(f) ?? 0) + ms);
      let k = stack.length - 1; while (k > 0 && /UNMANAGED_CODE_TIME|CPU_TIME/.test(names[stack[k]])) k--;
      exclusive.set(stack[k], (exclusive.get(stack[k]) ?? 0) + ms);
    }
  }
  if (e.type === 'O') stack.push(e.frame); else { const i = stack.lastIndexOf(e.frame); if (i >= 0) stack.splice(i, 1); }
}
const short = n => n.replace(/^.*?!/, '').replace(/\(.*/, '').slice(0, 110);
const show = (title, map, keep, n) => { console.log(`\n## ${title}`); [...map].filter(([f]) => keep(names[f])).sort((x, y) => y[1] - x[1]).slice(0, n).forEach(([f, ms]) => console.log(`${ms.toFixed(0).padStart(7)} ms ${(100 * ms / busy).toFixed(1).padStart(5)} %  ${short(names[f])}`)); };
console.log(`thread seen ${total.toFixed(0)} ms, at work ${busy.toFixed(0)} ms (${(100 * busy / total).toFixed(0)} %), waiting frames ${waits.filter(Boolean).length}`);
show('Mira, inclusive', inclusive, n => /Mira/.test(n), 70);
show('WPF, inclusive', inclusive, n => /System\.Windows|MS\.Internal/.test(n), 70);
show('Self', exclusive, () => true, 50);
