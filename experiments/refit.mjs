// Offline refit of dumped donut samples (budget_mc.mjs dump=file) with different field models:
//   - hole-offset fit with / without quadratic field terms (coma error in tolerances, scale)
//   - from both-side windows: the coma from one side only (the extra- or intrafocal frames of the
//     same window), raw and calibrated with the offset one side - both sides of the first half
//     of the window (what a plugin would learn in phase 1 and use while turning)
// Usage: node experiments/refit.mjs results/dump/*.jsonl [budget=60]
import { readFileSync } from 'node:fs';
import { SCOPES } from '../core/optics.js';
import { makeModel, measureField } from '../core/measure.js';

const files = process.argv.slice(2).filter((a) => !a.includes('='));
const A = Object.fromEntries(process.argv.slice(2).filter((a) => a.includes('=')).map((a) => a.split('=')));
// group by the file name without the seed (it carries the conditions: seeing, sensor, ...)
const cond = (f) => f.split('/').pop().replace(/_s\d+\.jsonl$/, '').replace(/scope-/, '').replace(/_/g, ' ');
const rows = files.flatMap((f) => readFileSync(f, 'utf8').trim().split('\n').filter(Boolean).map((l) => ({ ...JSON.parse(l), cond: cond(f) })))
  .filter((r) => !A.budget || r.budget === +A.budget);
const models = new Map();
const groups = new Map();
const d2 = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
for (const r of rows) {
  if (!models.has(r.scope)) models.set(r.scope, makeModel(SCOPES[r.scope]));
  const model = models.get(r.scope), tol = model.tol.coma;
  const k = `${r.cond} | ${r.budget}`;
  if (!groups.has(k)) groups.set(k, { lin: [], quad: [], sLin: [0, 0], sQuad: [0, 0], plus: [], minus: [], plusCal: [], minusCal: [] });
  const g = groups.get(k);
  for (const [name, quad] of [['lin', false], ['quad', true]]) {
    const m = measureField(r.samples, model, { quad });
    if (!m) continue;
    g[name].push(d2(m.coma, r.truth.coma) / tol);
    const sc = name === 'lin' ? g.sLin : g.sQuad;
    for (let i = 0; i < 2; i++) { sc[0] += m.coma[i] * r.truth.coma[i]; sc[1] += r.truth.coma[i] ** 2; }
  }
  if (r.plan === 'both') {
    // calibration from the first half of the window, one-side estimate from the second half
    const frames = [...new Set(r.samples.map((s) => s.frame))].sort((a, b) => a - b);
    const half = frames[Math.floor(frames.length / 2)];
    const first = r.samples.filter((s) => s.frame < half), second = r.samples.filter((s) => s.frame >= half);
    const mb = measureField(first, model);
    for (const [name, sg] of [['plus', 1], ['minus', -1]]) {
      const all = measureField(r.samples.filter((s) => Math.sign(s.sigma) === sg), model);
      const c1 = measureField(first.filter((s) => Math.sign(s.sigma) === sg), model);
      const c2 = measureField(second.filter((s) => Math.sign(s.sigma) === sg), model);
      if (all) g[name].push(d2(all.coma, r.truth.coma) / tol);
      if (mb && c1 && c2) {
        const off = [c1.coma[0] - mb.coma[0], c1.coma[1] - mb.coma[1]];
        g[name + 'Cal'].push(d2([c2.coma[0] - off[0], c2.coma[1] - off[1]], r.truth.coma) / tol);
      }
    }
  }
}
const q = (a, p) => { if (!a.length) return NaN; const v = [...a].sort((x, y) => x - y); return v[Math.min(v.length - 1, Math.floor(p * v.length))]; };
const f = (a) => (a.length ? `${q(a, 0.5).toFixed(2)} / ${q(a, 0.9).toFixed(2)}` : '–');
console.log('| condition | s | n | coma, linear field model [tol] | scale | with quadratic terms [tol] | scale | one side of the window: extra / intra | the same, calibrated from the first half: extra / intra |');
console.log('|---|---|---|---|---|---|---|---|---|');
for (const [k, g] of [...groups].sort()) {
  const [c, b] = k.split(' | ');
  console.log(`| ${c} | ${b} | ${g.lin.length} | ${f(g.lin)} | ${(g.sLin[0] / g.sLin[1]).toFixed(3)} | ${f(g.quad)} | ${(g.sQuad[0] / g.sQuad[1]).toFixed(3)} | ${f(g.plus)} / ${f(g.minus)} | ${f(g.plusCal)} / ${f(g.minusCal)} |`);
}
