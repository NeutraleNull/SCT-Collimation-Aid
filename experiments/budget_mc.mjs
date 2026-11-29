// Monte Carlo for an SCT with physical (phase-screen) seeing and a fixed wall-clock budget: how
// accurately are the coma (and the coma-free point), the field-linear astigmatism and the
// focal-plane tilt measured from all donuts, compared with the classic method (the donut of one
// star near the sensor centre)?
// Usage: node experiments/budget_mc.mjs scope=c8 defocus=3 exp=2 seeing=2 wind=3 trials=3 seed=1 >> results/mc/run.jsonl
//   plan=both (alternating +-defocus, default) | plus | minus (one side)
//   focus=locked (mirror locked, external focuser moves the camera, default) | primary (focusing
//     moves the primary; shift=S: the mirror sits S arcsec of image shift apart on the two sides)
//   cen=0.5: the central star lies up to this far (mm) from the sensor centre (centring error)
//   near=2: start close to collimation: the secondary is first set to zero coma, then detuned by
//     a random coma of 0..near tolerances (the final adjustment)
// One JSON line per trial and time budget; summarise with budget_summary.mjs.
import { SCTelescope, SCOPES } from '../core/optics.js';
import { Renderer, makeStarField } from '../core/render.js';
import { ScreenAtmosphere } from '../core/turbulence.js';
import { analyseFrame } from '../core/analysis.js';
import { donutSamples } from '../core/fieldfit.js';
import { makeModel, measureField, measureSingle } from '../core/measure.js';
import { jacobian, estimate } from '../core/solver.js';
import { RNG } from '../core/random.js';
import { appendFileSync } from 'node:fs';

const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const key = A.scope ?? 'c8';
const defocus = +(A.defocus ?? 3), exp = +(A.exp ?? 2), seed = +(A.seed ?? 1), trials = +(A.trials ?? 3);
const overhead = 1.5; // s per frame: download + focuser move + settle
const budgets = (A.budgets ?? '30,60,120').split(',').map(Number);
const SENSORS = { apsc: { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 }, ff: { pixel: 3.76, nx: 9576, ny: 6388, bin: 3 }, small: { pixel: 3.76, nx: 3008, ny: 3008, bin: 2 } };
const sc = { ...SCOPES[key], ...SENSORS[A.sensor ?? 'apsc'] };
const model = makeModel(sc);
const tol = model.tol;
const plan = A.plan ?? 'both', focusMode = A.focus ?? 'locked', shift = +(A.shift ?? 0), cen = +(A.cen ?? 0.5);
const rng = new RNG(seed * 104729 + 17);
const steps = Math.round(Math.min(40, Math.max(12, 12 * exp)));
// primary tilt per arcsec of image shift (for the mirror shift)
const Jp = jacobian(sc, {}, ['pTiltX']);
const tiltPerArc = 1 / (Math.hypot(...Jp.cols.pTiltX.shift) * 206265 / sc.F);
const sideOf = (fid) => (plan === 'plus' ? 1 : plan === 'minus' ? -1 : fid % 2 === 0 ? 1 : -1);
const r5 = (v) => v.map((x) => +x.toPrecision(5));
// state after turning the secondary as advised (coma to zero), in tolerances
const Jsec = jacobian(sc);
const after = (mis, coma) => {
  const est = estimate(Jsec, { coma, eComa: [1e-4, 1e-4] }).est;
  const t = new SCTelescope(sc, { ...mis, sTiltX: mis.sTiltX - est.sTiltX, sTiltY: mis.sTiltY - est.sTiltY }).truth();
  return { coma: Math.hypot(...t.coma) / tol.coma, beta: Math.hypot(...t.beta) / tol.beta, T: Math.hypot(...t.T) / tol.T };
};
const d2 = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);

for (let t = 0; t < trials; t++) {
  const u = (a) => rng.uniform(-a, a);
  // factory errors (fixed, unknown) and the state to be collimated
  const mis = {
    cDecX: u(0.3), cDecY: u(0.3), pTiltX: u(1e-3), pTiltY: u(1e-3), sDecX: u(0.3), sDecY: u(0.3),
    ...(sc.lens ? { lDecX: u(0.1), lDecY: u(0.1), lTiltX: u(1e-3), lTiltY: u(1e-3) } : {}),
    sTiltX: u(0.6e-3), sTiltY: u(0.6e-3), camTiltX: u(1.5e-3), camTiltY: u(1.5e-3), camDecX: u(0.5), camDecY: u(0.5),
  };
  if (A.near) {
    for (let it = 0; it < 2; it++) {
      const t = new SCTelescope(sc, mis).truth();
      const e = estimate(Jsec, { coma: t.coma, eComa: [1e-4, 1e-4] }).est;
      mis.sTiltX -= e.sTiltX; mis.sTiltY -= e.sTiltY;
    }
    const c = rng.uniform(0, +A.near) * tol.coma, a = rng.uniform(0, 2 * Math.PI);
    const e = estimate(Jsec, { coma: [c * Math.cos(a), c * Math.sin(a)].map((v, i) => v + Jsec.ref.coma[i]), eComa: [1e-4, 1e-4] }).est;
    mis.sTiltX += e.sTiltX; mis.sTiltY += e.sTiltY;
  }
  const base = new SCTelescope(sc, mis);
  const t0 = base.truth();
  const focus0 = t0.focus0;
  // mirror shift between the focus sides: the primary sits at +-shift/2 (image shift) about its state
  const phi = rng.uniform(0, 2 * Math.PI);
  const flop = (s) => (focusMode === 'primary' && plan === 'both' ? s * shift / 2 * tiltPerArc : 0);
  const stateOf = (s) => {
    const f = flop(s);
    const st = { ...mis, pTiltX: mis.pTiltX + f * Math.cos(phi), pTiltY: mis.pTiltY + f * Math.sin(phi) };
    if (focusMode === 'primary') {
      const tel = new SCTelescope(sc, { ...st, focus: focus0 });
      return { ...st, focus: focus0, pZ: tel.primaryForDefocus(s * defocus) };
    }
    return { ...st, focus: focus0 + s * defocus };
  };
  // truth: the state at focus (with mirror shift between the sides: the mean state)
  const one = plan !== 'both';
  const truth = t0;
  const tSides = plan === 'both' && shift > 0 && focusMode === 'primary' ? [1, -1].map((s) => new SCTelescope(sc, { ...stateOf(s), focus: 0, pZ: 0 }).truth().coma) : null;
  // star field + one bright star near the centre (the classic method's star)
  const qc = (() => { const r = cen * Math.sqrt(rng.next()), a = rng.uniform(0, 2 * Math.PI); return [r * Math.cos(a), r * Math.sin(a)]; })();
  const sep = 2 * defocus / (2 * sc.F / sc.D) / base.pixMM + 12;
  let stars = makeStarField(base, seed * 100 + t, { n: +(A.stars ?? 90), magMin: 6.5, magMax: 11.5, minSepPx: sep });
  stars = stars.filter((s) => Math.hypot(s.q0[0] - qc[0], s.q0[1] - qc[1]) > sep * base.pixMM * 1.5);
  stars.push({ id: 9999, dir: base.directionFor(qc), mag: 8, q0: qc }); // centred in the real (misaligned) telescope
  const wind = +(A.wind ?? 3);
  const atm = new ScreenAtmosphere({
    seeing: +(A.seeing ?? 2), expTime: exp, steps,
    layers: [{ h: 0, frac: 0.6, v: wind, dir: 0.4, delta: 0.02, fine: true }, { h: 8000, frac: 0.4, v: 20, dir: 1.9, delta: 0.04 }],
  }, seed * 1000 + t);
  const rend = new Map();
  const rendAt = (s) => { if (!rend.has(s)) rend.set(s, new Renderer(base.clone(stateOf(s)), { rays: 4000 })); return rend.get(s); };
  const samples = [];
  let time = 0, fid = 0, bi = 0;
  const qual = [];
  while (bi < budgets.length) {
    const s = sideOf(fid), r = rendAt(s);
    atm.next(exp + overhead);
    const fr = r.render(stars, atm, { seed: seed * 1e5 + t * 1000 + fid, scintillation: false, focusMode: false });
    const an = analyseFrame(fr);
    qual.push(an.stats);
    samples.push(...donutSamples(an, { id: fid, focus: s * defocus }, r.scope));
    fid++; time += exp + overhead;
    if ((one || fid % 2 === 0) && time >= budgets[bi] - 1e-9) {
      const m = measureField(samples, model);
      const s1 = measureSingle(samples, model, qc);
      const s1c = measureSingle(samples, model, qc, { fieldCorr: true });
      if (A.dump) appendFileSync(A.dump, JSON.stringify({ scope: key, plan, focus: focusMode, shift, defocus, trial: t, seed, budget: budgets[bi], mis, qc, truth: { coma: truth.coma, beta: truth.beta, alpha: truth.alpha, gamma: truth.gamma, T: truth.T, kIso: truth.kIso, curv: truth.curv }, samples }) + '\n');
      if (m) {
        const qm = (k) => { const v = qual.map((x) => x[k]).filter(Number.isFinite).sort((a, b) => a - b); return v[v.length >> 1]; };
        console.log(JSON.stringify({
          scope: key, sensor: A.sensor ?? 'apsc', near: +(A.near ?? 0), plan, focus: focusMode, shift, defocus, exp, seeing: +(A.seeing ?? 2), wind, cen,
          trial: t, seed, budget: budgets[bi], frames: fid, nSamples: samples.length,
          errComa: d2(m.coma, truth.coma) * 1e3, errComaTol: d2(m.coma, truth.coma) / tol.coma,
          eComa: Math.hypot(...m.eComa) * 1e3,
          errSingle: s1 ? d2(s1.coma, truth.coma) / tol.coma : null, errSingleCorr: s1c ? d2(s1c.coma, truth.coma) / tol.coma : null, qc: r5(qc),
          errBeta: d2(m.beta, truth.beta) / tol.beta, errT: d2(m.T, truth.T) * 1e3, errTTol: d2(m.T, truth.T) / tol.T,
          errK: (m.kIso - truth.kIso) * 1e3, errFree: m.comaFree && Number.isFinite(truth.comaFree[0]) ? d2(m.comaFree, truth.comaFree) : null,
          sideComaDiff: tSides ? d2(tSides[0], tSides[1]) / tol.coma : 0,
          measComa: r5(m.coma.map((v) => v * 1e3)), trueComa: r5(truth.coma.map((v) => v * 1e3)), singleComa: s1 ? r5(s1.coma.map((v) => v * 1e3)) : null,
          measBeta: r5(m.beta.map((v) => v * 1e6)), trueBeta: r5(truth.beta.map((v) => v * 1e6)), measT: r5(m.T.map((v) => v * 1e3)), trueT: r5(truth.T.map((v) => v * 1e3)),
          after: after(mis, m.coma), afterSingle: s1 ? after(mis, s1.coma) : null, afterSingleCorr: s1c ? after(mis, s1c.coma) : null,
          startTol: { coma: Math.hypot(...truth.coma) / tol.coma, beta: Math.hypot(...truth.beta) / tol.beta, T: Math.hypot(...truth.T) / tol.T },
          quality: { donuts: qm('used'), medR: qm('medR'), ringSNR: qm('medRingSNR') },
        }));
      }
      bi++;
    }
  }
}
