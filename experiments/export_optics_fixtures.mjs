// Reference numbers of the SCT ray tracer (core/optics.js) for the C# port in the N.I.N.A. plugin
// (nina/src/CollimationSCT.Core/Optics/SCTelescope.cs, checked by nina/tests/CollimationSCT.Core.Tests/OpticsTests.cs).
// For every preset: the scope data, the paraxial layout and the solved design; then for every preset aligned and
// in three misaligned states: traced rays (return codes and sensor hits, obstructed and vignetted rays included),
// imageOf, directionFor, bestFocusAt, primaryForDefocus, the focal surface, one geometric donut, the full truth
// (n = 5) and the efl. Two of the states use a full-frame sensor (6000 x 4000, 5.94 um, bin 1), one a rotated camera.
// Non-finite numbers are written as the strings "NaN", "Infinity", "-Infinity" (JSON has no NaN).
// Usage: node experiments/export_optics_fixtures.mjs  -> nina/tests/fixtures/optics.json
import { mkdirSync, writeFileSync } from 'node:fs';
import { SCTelescope, PRESETS, ZERO_STATE, design, layout, fitAstig, makeRing, makePupil } from '../core/optics.js';

const FULL_FRAME = { pixel: 5.94, bin: 1, nx: 6000, ny: 4000 };
const norm = (a) => { const l = Math.hypot(...a); return a.map((x) => x / l); };

// Misaligned states (rad, mm): secondary (collimation screws), primary (mirror flop, focus position), corrector,
// camera; the lens group only where there is one.
function states(sc) {
  const s = [
    { name: 'aligned', state: {} },
    { name: 'secondary', state: { sTiltX: 3e-4, sTiltY: -2e-4, sDecX: 0.05, focus: 0.4 } },
    { name: 'primary', scope: FULL_FRAME, state: { pTiltX: -2e-4, pTiltY: 1.2e-4, pDecX: 0.15, pDecY: -0.1, pZ: 0.12, sTiltY: 1e-4 } },
    {
      name: 'corrector+camera', scope: { ...FULL_FRAME, camRot: 30 },
      state: { cDecX: 0.2, cDecY: -0.1, cTiltX: 1e-4, cTiltY: -5e-5, camTiltX: 5e-4, camTiltY: -3e-4, camDecX: 0.1, camDecY: -0.05, focus: -0.3, pZ: -0.05 },
    },
  ];
  if (sc.type === 'edge') Object.assign(s[3].state, { lDecX: 0.1, lDecY: -0.06, lTiltX: 2e-4, lTiltY: -1e-4 });
  return s;
}

const designOut = (d) => ({
  m: d.m, d: d.d, p: d.p, q: d.q, R1: d.R1, R2: d.R2, K1: d.K1, K2: d.K2, a4: d.a4, a6: d.a6, zImg: d.zImg,
  lensCurv: d.lensCurv, zc: d.zc, zStop: d.zStop, edgeRms: d.edgeRms ?? null,
});

function rayProbes(tel) {
  const sc = tel.sc, a = sc.D / 2, zs = tel.design.zStop;
  const field = (ax, ay) => norm([ax, ay, 1]);
  const U = [[0, 0, 1], field(0.003, -0.002), field(0, 0.0105), field(0.0123, 0.0123)];
  const P = [[0.6 * a, 0], [0, -0.8 * a], [0.95 * a * Math.cos(Math.PI / 6), 0.95 * a * Math.sin(Math.PI / 6)], [-0.5 * a, 0.5 * a],
    [0.15 * a, 0.1 * a], // inside the shadow of the secondary holder
    [1.02 * a, 0], // outside the aperture stop
    [-0.99 * a, 0], [0, 0.99 * a]];
  const rays = [];
  for (const u of U) for (const [px, py] of P) for (const flags of [0, 1, 2, 3]) {
    const out = [0, 0, 0, 0];
    const code = tel.tracePupil(px, py, u, flags, out);
    rays.push({ px, py, u, flags, code, out });
  }
  const codes = new Set(rays.filter((r) => r.flags === 3).map((r) => r.code));
  if (!codes.has(0) || !codes.has(1) || ![2, 3, 4, 5].some((c) => codes.has(c))) throw new Error(`${sc.key}: probes miss a ray class (${[...codes]})`);
  // direct traceFrom: a start point and direction of its own
  const from = [];
  for (const [p, d] of [[[10, -20, zs + 400], norm([-0.001, 0.002, -1])], [[-30, 25, zs + 50], norm([0.004, -0.003, -1])]]) for (const flags of [0, 3]) {
    const out = [0, 0, 0, 0];
    const code = tel.traceFrom(p, d, flags, out);
    from.push({ p, d, flags, code, out });
  }
  return { rays, from };
}

function caseOf(key, s) {
  const sc = { ...PRESETS[key], ...(s.scope ?? {}) };
  const tel = new SCTelescope(sc, s.state);
  const ps = tel.plateScale();
  const { rays, from } = rayProbes(tel);
  const us = [[0, 0, 1], norm([0.002, -0.001, 1]), norm([-0.006, 0.004, 1])];
  const qs = [[0, 0], [4.5, -3.2], [-11, 7.5]];
  const a = sc.D / 2;
  const pupil = makePupil(a, 40, sc.obsD / 2);
  const dir = norm([0.004, 0.002, 1]);
  const ts = tel.traceStar(dir, pupil);
  const t0 = performance.now();
  const truth = tel.truth();
  const truthMs = performance.now() - t0;
  return {
    preset: key, name: s.name, scope: s.scope ?? {}, state: s.state,
    efl: tel.efl, plateScale: ps,
    rays, traceFrom: from,
    imageOf: us.map((u) => ({ u, q: tel.imageOf(u) })),
    directionFor: qs.map((q) => ({ q, u: tel.directionFor(q) })),
    bestFocusAt: [[0, 0], [9, -6]].map((q) => ({ q, f: tel.bestFocusAt(q) })),
    primaryForDefocus: [{ defocus: 1.5, q: [0, 0] }, { defocus: -2, q: [6, 4] }].map((o) => ({ ...o, pZ: tel.primaryForDefocus(o.defocus, o.q) })),
    focalSurface: tel.focalSurface(),
    traceStar: { dir, pupil: { R: a, n: 40, r0: sc.obsD / 2 }, flags: 3, ...ts },
    geoDonut: { q: [6, -4], ...tel.geoDonut([6, -4]) },
    truth, truthMs,
  };
}

// Least-squares astigmatism fit with weights and covariance (synthetic samples)
function fitAstigCase() {
  const samples = [];
  for (let i = -1; i <= 1; i++) for (let j = -1; j <= 1; j++) {
    const q = [7 * i + 0.3 * j, 5 * j - 0.2 * i];
    samples.push({ q, A: [1e-3 * (q[0] * q[0] - q[1] * q[1]) * 2e-3 + 1e-4 * q[0] + 3e-3 + 1e-5 * i * j, 4e-6 * q[0] * q[1] - 2e-4 * q[1] - 1e-3 + 2e-5 * i], w: 1 + 0.25 * (i + 1) + 0.1 * (j + 1) });
  }
  return { samples, ...fitAstig(samples, { cov: true }) };
}

const out = { node: process.version, zeroStateKeys: Object.keys(ZERO_STATE), presets: {}, cases: [] };
for (const key of Object.keys(PRESETS)) {
  const sc = PRESETS[key];
  const t0 = performance.now();
  const des = design(sc); // first call for this design: cached for the cases below
  const designMs = performance.now() - t0;
  out.presets[key] = { scope: sc, layout: layout(sc), design: designOut(des), designMs };
  console.error(`${key}: design ${designMs.toFixed(0)} ms`);
}
for (const key of Object.keys(PRESETS)) for (const s of states(PRESETS[key])) out.cases.push(caseOf(key, s));
out.fitAstig = fitAstigCase();
out.makeRing = { r: 50, n: 12, ...makeRing(50, 12) };
out.makePupil = { R: 100, n: 50, r0: 30, ...makePupil(100, 50, 30) };

const json = JSON.stringify(out, (k, v) => {
  if (ArrayBuffer.isView(v)) return Array.from(v, (x) => (Number.isFinite(x) ? x : String(x)));
  if (typeof v === 'number' && !Number.isFinite(v)) return String(v);
  return v;
});
const dir = new URL('../nina/tests/fixtures/', import.meta.url);
mkdirSync(dir, { recursive: true });
writeFileSync(new URL('optics.json', dir), json);
console.error(`wrote ${new URL('optics.json', dir).pathname} (${(json.length / 1024).toFixed(0)} kB, ${out.cases.length} cases)`);
