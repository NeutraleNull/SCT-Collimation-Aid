// What the secondary can and cannot do (ray tracer, no images): random factory errors (corrector
// plate decentre, primary tilt, secondary decentre, lens group decentre and tilt) plus a camera
// tilt and a detuned secondary. Then the secondary is set
//   'coma':  coma at the sensor centre to zero (= a perfectly centred donut)
//   'field': coma, field-linear astigmatism and focal-plane tilt weighted with their tolerances
//            (the best the secondary can do for the whole sensor)
//   'tilter': coma to zero with the secondary, T to zero with a camera tilter
// and the state after the correction is traced again. Values in tolerances (median / 90th pct).
// Also: the classic method with a star that is not exactly in the centre (k q of a classic SCT).
// Usage: node experiments/compromise.mjs [scope=c8,acf8,edge8,c11,edge11] [n=200] [sensor=apsc]
import { SCTelescope, SCOPES } from '../core/optics.js';
import { jacobian, estimate, tolerances } from '../core/solver.js';
import { RNG } from '../core/random.js';

const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const SENSORS = { apsc: { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 }, ff: { pixel: 3.76, nx: 9576, ny: 6388, bin: 3 } };
const keys = (A.scope ?? 'c8,acf8,edge8,c11,edge11').split(',');
const n = +(A.n ?? 200);
const q = (a, p) => { const v = [...a].sort((x, y) => x - y); return v[Math.min(v.length - 1, Math.floor(p * v.length))]; };
const f = (a) => `${q(a, 0.5).toFixed(2)} / ${q(a, 0.9).toFixed(2)}`;
const L = (v) => Math.hypot(v[0], v[1]);

console.log('| scope | start: coma / beta / T | coma → 0: beta / T | field compromise: coma / beta / T | coma → 0 + tilter: beta / T | all < 1 tol: coma→0 / field / +tilter |');
console.log('|---|---|---|---|---|---|');
const centring = [];
for (const key of keys) {
  const sc = { ...SCOPES[key], ...SENSORS[A.sensor ?? 'apsc'] };
  const tol = tolerances(sc);
  const J = jacobian(sc);
  const rng = new RNG(4242);
  const u = (a) => rng.uniform(-a, a);
  const res = { start: [], coma: [], field: [], tilter: [] };
  for (let i = 0; i < n; i++) {
    const mis = {
      cDecX: u(0.3), cDecY: u(0.3), pTiltX: u(1e-3), pTiltY: u(1e-3), sDecX: u(0.3), sDecY: u(0.3),
      ...(sc.lens ? { lDecX: u(0.1), lDecY: u(0.1), lTiltX: u(1e-3), lTiltY: u(1e-3) } : {}),
      sTiltX: u(0.6e-3), sTiltY: u(0.6e-3), camTiltX: u(1.5e-3), camTiltY: u(1.5e-3),
    };
    const t0 = new SCTelescope(sc, mis).truth();
    const meas = { coma: t0.coma, beta: t0.beta, T: t0.T, eComa: [1e-4, 1e-4] };
    const norm = (t) => [L(t.coma) / tol.coma, L(t.beta) / tol.beta, L(t.T) / tol.T];
    res.start.push(norm(t0));
    // two linear steps each (the model is linear in the tilts; the second step removes the rest)
    const apply = (target, tilter) => {
      let st = { ...mis };
      for (let it = 0; it < 2; it++) {
        const t = new SCTelescope(sc, st).truth();
        const e = estimate(J, { coma: t.coma, beta: t.beta, T: t.T, eComa: [1e-5, 1e-5], eT: [1e-6, 1e-6] }, { target, tilter, tol }).est;
        st = { ...st, sTiltX: st.sTiltX - e.sTiltX, sTiltY: st.sTiltY - e.sTiltY, ...(tilter ? { camTiltX: st.camTiltX - e.camTiltX, camTiltY: st.camTiltY - e.camTiltY } : {}) };
      }
      return norm(new SCTelescope(sc, st).truth());
    };
    void meas;
    res.coma.push(apply('coma', false));
    res.field.push(apply('field', false));
    res.tilter.push(apply('coma', true));
  }
  const col = (arr, k) => arr.map((v) => v[k]);
  const ok = (arr) => (arr.filter((v) => v.every((x) => x < 1)).length / arr.length * 100).toFixed(0) + ' %';
  console.log(`| ${sc.name} | ${f(col(res.start, 0))} / ${f(col(res.start, 1))} / ${f(col(res.start, 2))} | ${f(col(res.coma, 1))} / ${f(col(res.coma, 2))} | ${f(col(res.field, 0))} / ${f(col(res.field, 1))} / ${f(col(res.field, 2))} | ${f(col(res.tilter, 1))} / ${f(col(res.tilter, 2))} | ${ok(res.coma)} / ${ok(res.field)} / ${ok(res.tilter)} |`);
  // classic method: the coma is zeroed at the star; the star sits r mm from the sensor centre
  centring.push(`| ${sc.name} | ${(tol.kIso * 1e3).toFixed(2)} | ${[0.25, 0.5, 1, 2].map((r) => (Math.abs(tol.kIso) * r / tol.coma).toFixed(2)).join(' | ')} | ${(0.25 * tol.coma / Math.abs(tol.kIso)).toFixed(2)} |`);
}
console.log('\nClassic method, star not in the centre: coma left at the sensor centre (tolerances) when the donut of a star r mm from the centre is made concentric');
console.log('| scope | field coma k [um/mm] | r = 0.25 mm | 0.5 mm | 1 mm | 2 mm | r for 0.25 tol [mm] |');
console.log('|---|---|---|---|---|---|---|');
for (const l of centring) console.log(l);
