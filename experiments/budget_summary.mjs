// Summary of budget_mc.mjs runs: median / 90th percentile of the measurement errors per condition
// and time budget (tolerances unless noted), the classic method (one donut near the centre) for
// comparison, the state after one correction, and the scale measured / true of the coma.
// Usage: node experiments/budget_summary.mjs results/mc/*.jsonl [budget=60]
import { readFileSync } from 'node:fs';

const files = process.argv.slice(2).filter((a) => !a.includes('='));
const A = Object.fromEntries(process.argv.slice(2).filter((a) => a.includes('=')).map((a) => a.split('=')));
const rows = files.flatMap((f) => readFileSync(f, 'utf8').trim().split('\n').filter(Boolean).map((l) => JSON.parse(l)));
const key = (r) => `${r.scope} ${r.sensor !== 'apsc' ? r.sensor + ' ' : ''}${r.plan === 'both' ? 'both sides' : r.plan === 'plus' ? 'one side (extra)' : 'one side (intra)'}, ${r.focus === 'primary' ? `primary focus${r.plan === 'both' ? `, shift ${r.shift}"` : ''}` : 'mirror locked'}, ±${r.defocus} mm${r.seeing !== 2 ? `, seeing ${r.seeing}"` : ''}${r.cen !== 0.5 ? `, star ≤ ${r.cen} mm off` : ''}${r.near ? `, near collimation (start ≤ ${r.near} tol)` : ''}`;
const groups = new Map();
for (const r of rows) {
  if (A.budget && r.budget !== +A.budget) continue;
  const k = key(r) + ` | ${r.budget}`;
  if (!groups.has(k)) groups.set(k, []);
  groups.get(k).push(r);
}
const q = (a, p) => { const v = a.filter(Number.isFinite).sort((x, y) => x - y); return v.length ? v[Math.min(v.length - 1, Math.floor(p * v.length))] : NaN; };
const f = (a, d = 2) => `${q(a, 0.5).toFixed(d)} / ${q(a, 0.9).toFixed(d)}`;
console.log('| condition | s | n | coma [tol] | coma, start < 3 tol [tol] | coma [um] | one donut [tol] | one donut, k q removed [tol] | beta [tol] | T [tol] | coma-free point [mm] | after: coma / beta / T [tol] | after, one donut: coma | donuts | R [px] |');
console.log('|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|');
for (const [k, g] of [...groups].sort()) {
  const [cond, b] = k.split(' | ');
  const free = g.map((r) => r.errFree).filter((v) => v !== null);
  console.log(`| ${cond} | ${b} | ${g.length} | ${f(g.map((r) => r.errComaTol))} | ${f(g.filter((r) => r.startTol.coma < 3).map((r) => r.errComaTol))} | ${f(g.map((r) => r.errComa))} | ${f(g.map((r) => r.errSingle ?? NaN))} | ${f(g.map((r) => r.errSingleCorr ?? NaN))} | ${f(g.map((r) => r.errBeta))} | ${f(g.map((r) => r.errTTol))} | ${free.length ? f(free) : '–'} | ${q(g.map((r) => r.after.coma), 0.5).toFixed(2)} / ${q(g.map((r) => r.after.beta), 0.5).toFixed(2)} / ${q(g.map((r) => r.after.T), 0.5).toFixed(2)} | ${q(g.map((r) => r.afterSingle?.coma ?? NaN), 0.5).toFixed(2)} | ${q(g.map((r) => r.quality.donuts), 0.5).toFixed(0)} | ${q(g.map((r) => r.quality.medR), 0.5).toFixed(0)} |`);
}
// scale factors measured / true per scope (pooled components)
const scopes = [...new Set(rows.map((r) => r.scope))];
for (const s of scopes) {
  const rs = rows.filter((r) => r.scope === s && r.plan === 'both' && r.focus === 'locked');
  const scale = (m, t, sel = rs) => { let a = 0, b = 0; for (const r of sel) if (r[m]) for (let i = 0; i < 2; i++) { a += r[m][i] * r[t][i]; b += r[t][i] ** 2; } return a / b; };
  if (rs.length) console.log(`${s}: scale measured/true (both sides, locked, ${rs.length} rows): coma ${scale('measComa', 'trueComa').toFixed(3)}, one donut ${scale('singleComa', 'trueComa').toFixed(3)}, beta ${scale('measBeta', 'trueBeta').toFixed(3)}, T ${scale('measT', 'trueT').toFixed(3)}`);
}
const sd = rows.filter((r) => r.sideComaDiff > 0);
if (sd.length) console.log(`mirror shift: coma difference between the two focus sides ${[...new Set(sd.map((r) => r.shift))].map((s) => `${s}": ${q(sd.filter((r) => r.shift === s).map((r) => r.sideComaDiff), 0.5).toFixed(2)} tol`).join(', ')}`);
