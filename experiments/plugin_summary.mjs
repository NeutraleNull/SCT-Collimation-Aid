// Summary of plugin_mc.mjs runs (the plugin's C# measurement core in the loop): per condition the measurement
// errors in the first and second round against the traced truth, the coma left after each round of turning the
// screws as advised (with the user's turning error, and turned exactly), the focus-side detection and the mirror-shift
// warning. Median / 90th percentile; tolerances unless noted.
// Usage: node experiments/plugin_summary.mjs results/plugin/*.jsonl
import { readFileSync } from 'node:fs';

const rows = process.argv.slice(2).flatMap((f) => readFileSync(f, 'utf8').trim().split('\n').filter(Boolean).map((l) => JSON.parse(l)));
const cond = (r) => [
  r.scope,
  r.plan === 'both' ? 'both sides' : r.plan === 'one' ? 'no focuser' : r.plan === 'plus' ? 'one side (extra)' : 'one side (intra)',
  r.reversed ? 'focuser reversed' : '', r.focus === 'primary' ? `primary focus, shift ${r.shift}″` : '', r.tilter ? 'tilter' : '',
  r.tightenOnly ? 'tighten only' : '', r.defocus && r.defocus !== 3 ? `±${r.defocus} mm` : '', r.seeing && r.seeing !== 2 ? `seeing ${r.seeing}″` : '',
].filter(Boolean).join(', ');
const q = (a, p) => { const v = a.filter(Number.isFinite).sort((x, y) => x - y); return v.length ? v[Math.min(v.length - 1, Math.floor(p * v.length))] : NaN; };
const f = (a, d = 2) => { const v = a.filter(Number.isFinite); return v.length ? `${q(v, 0.5).toFixed(d)} / ${q(v, 0.9).toFixed(d)}` : '–'; };
const pct = (a) => (a.length ? `${Math.round((100 * a.filter(Boolean).length) / a.length)} %` : '–');

const groups = new Map();
for (const r of rows) {
  const k = cond(r);
  if (!groups.has(k)) groups.set(k, new Map());
  const trials = groups.get(k);
  const id = `${r.seed}/${r.trial}`;
  if (!trials.has(id)) trials.set(id, []);
  trials.get(id)[r.round] = r;
}

console.log('| condition | trials | start coma | 1st: coma error | 1st: T error | 1st: β error | coma-free point [mm] | after 1st turn: coma | 2nd: coma error | after 2nd turn: coma | exactly turned: coma | final coma < 0.5 tol | final T | donuts/frame |');
console.log('|---|---|---|---|---|---|---|---|---|---|---|---|---|---|');
const notes = [];
for (const [k, trials] of [...groups].sort()) {
  const t = [...trials.values()].filter((x) => x[0]);
  const r0 = t.map((x) => x[0]), r1 = t.map((x) => x[1]).filter(Boolean);
  const last = t.map((x) => x[x.length - 1]);
  console.log(`| ${k} | ${t.length} | ${f(r0.map((r) => r.start.coma), 1)} | ${f(r0.map((r) => r.errComa))} | ${f(r0.map((r) => r.errT ?? NaN))} | ${f(r0.map((r) => r.errBeta ?? NaN))} | ${f(r0.map((r) => r.errFree ?? NaN))} | ${f(r0.map((r) => r.after.coma))} | ${f(r1.map((r) => r.errComa))} | ${f(r1.map((r) => r.after.coma))} | ${f(last.map((r) => r.afterExact?.coma ?? NaN))} | ${pct(last.map((r) => r.after.coma < 0.5))} | ${f(last.map((r) => r.after.T))} | ${q(r0.map((r) => r.donutsPerFrame), 0.5).toFixed(0)} |`);
  // focus sides, mirror shift, error estimate, hand test
  const all = t.flat();
  const both = all.filter((r) => r.mode === 'both');
  const swapped = both.map((r) => r.focusSign === -1);
  const shiftTip = all.map((r) => r.tips.includes('optics.mirrorShift'));
  const covered = all.filter((r) => r.eComaTol).map((r) => r.errComa <= 2 * r.eComaTol);
  notes.push(`- ${k}: modes ${[...new Set(all.map((r) => r.mode))].join('/')}; focus sign turned round in ${pct(swapped)} of the both-side results` +
    `; mirror-shift tip in ${pct(shiftTip)} (side coma difference ${f(all.map((r) => r.sideComaDiffTol ?? NaN))} tol, side shift ${f(all.map((r) => r.sideShiftArcsec ?? NaN), 1)}″)` +
    `; coma error within 2 × the stated error in ${pct(covered)}; hand test off by at most ${Math.max(...all.map((r) => Math.abs(r.handCheck))).toFixed(1)}°` +
    `; screw advice ${f(r0.map((r) => Math.max(...(r.advice ?? [NaN]).map(Math.abs))), 1)}° (largest turn, 1st round)`);
}
console.log('\n' + notes.join('\n'));
