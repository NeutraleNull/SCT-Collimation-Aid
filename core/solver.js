// From the observables to the secondary screws (SCT).
//   coma:  field-constant coma, as the sigma-even hole offset of a donut at the sensor centre (mm)
//   beta:  field-linear astigmatism (complex, rim harmonic per mm of field)
//   gamma: constant astigmatism (rim harmonic, mm)
//   T:     focal-plane tilt against the sensor (rad)
//   shift: image of the axial star on the sensor (mm): pointing, shows mirror shift
// All of them come from the exact optical model (ray tracer). Frame: the sensor frame (u right,
// v up in the image).
import { SCTelescope, solve } from './optics.js';

export const CONTROLS = {
  secondary: ['sTiltX', 'sTiltY'],      // the only collimation control of an SCT
  camera: ['camTiltX', 'camTiltY'],     // tilter between focuser and camera
};
// errors the user cannot set with the secondary screws
export const FACTORY = {
  secondaryDec: ['sDecX', 'sDecY'],
  primaryTilt: ['pTiltX', 'pTiltY'],
  primaryDec: ['pDecX', 'pDecY'],
  correctorDec: ['cDecX', 'cDecY'],
  correctorTilt: ['cTiltX', 'cTiltY'],
  lensDec: ['lDecX', 'lDecY'],
  lensTilt: ['lTiltX', 'lTiltY'],
  camera: ['camTiltX', 'camTiltY'],
};
export const OBS = ['coma', 'beta', 'T'];
export const ALL_OBS = ['coma', 'beta', 'gamma', 'T', 'shift'];
const isAngle = (c) => /Tilt/.test(c);

export function observe(sc, state, opts = {}) {
  const t = new SCTelescope(sc, state).truth({ n: 5, ...opts });
  return { coma: t.coma, beta: t.beta, gamma: t.gamma, T: t.T, shift: t.chief, kIso: t.kIso, curv: t.curv };
}

// Jacobian d(obs)/d(controls), central differences of the exact model. Angles per rad, decentres
// per mm.
export function jacobian(sc, state = {}, controls = [...CONTROLS.secondary, ...CONTROLS.camera], opts = {}) {
  const cols = {};
  for (const c of controls) {
    const h = isAngle(c) ? 2e-4 : 0.05;
    const p = observe(sc, { ...state, [c]: (state[c] ?? 0) + h }, opts);
    const m = observe(sc, { ...state, [c]: (state[c] ?? 0) - h }, opts);
    cols[c] = Object.fromEntries(ALL_OBS.map((k) => [k, [(p[k][0] - m[k][0]) / (2 * h), (p[k][1] - m[k][1]) / (2 * h)]]));
  }
  return { cols, ref: observe(sc, state, opts), controls };
}

/** Sagittal coma C_s (vector, mm) of the star at q at its best focus: half the offset of the
 *  centroid of the rim ring from the chief ray. */
export function comaCs(scope, q = [0, 0]) {
  const u = scope.directionFor(q), a = scope.sc.D / 2;
  const t = scope.clone({ focus: scope.bestFocusAt(q) });
  const ch = t.imageOf(u), o = [0, 0, 0, 0];
  let mx = 0, my = 0;
  for (let k = 0; k < 64; k++) {
    const ph = 2 * Math.PI * k / 64;
    t.tracePupil(a * Math.cos(ph), a * Math.sin(ph), u, 0, o);
    mx += o[0] / 64; my += o[1] / 64;
  }
  return [(mx - ch[0]) / 2, (my - ch[1]) / 2];
}

// Imaging tolerances for a design seeing (arcsec): an aberration may blur a star by at most a
// third of the seeing FWHM (blur b, mm on the sensor).
//   coma:  tangential length 3 C_s <= b; the hole offset of a donut is `holePerCs` x C_s (traced)
//   beta:  added astigmatism in the corner |beta| r_corner (rim harmonic) <= b / 2
//   gamma: constant astigmatism |gamma| <= b / 2
//   T:     corner defocus T r_corner / N <= b
// For a classic SCT the coma tolerance also limits the coma-free point: |c0 / k|.
export function tolerances(sc, designSeeing = 2) {
  const scope = new SCTelescope(sc);
  const N = sc.F / sc.D;
  const blur = designSeeing / 206265 * sc.F / 3;
  const rCorner = Math.hypot(sc.nx, sc.ny) / 2 * sc.pixel * 1e-3;
  // hole offset per sagittal coma, from a small secondary tilt (the image analysis measures the
  // hole offset; theory 3 (1 - eps^2) for small coma)
  const mis = new SCTelescope(sc, { sTiltX: 3e-4 });
  const holePerCs = Math.abs(mis.truth({ n: 3 }).coma[1] / comaCs(mis)[1]);
  const t0 = scope.truth({ n: 5 });
  return {
    coma: holePerCs * blur / 3, beta: blur / 2 / rCorner, gamma: blur / 2, T: blur * N / rCorner,
    comaFree: Math.abs(t0.kIso) > 1e-4 ? holePerCs * blur / 3 / Math.abs(t0.kIso) : Infinity,
    blur, rCorner, seeing: designSeeing, holePerCs, kIso: t0.kIso, alpha: t0.alpha[0], N,
  };
}

// Weighted linear least squares for the control vector: normal equations, solution, covariance
function solveWeighted(controls, rows, rhs, w) {
  const m = controls.length;
  const A = Array.from({ length: m }, () => new Array(m).fill(0)), b = new Array(m).fill(0);
  rows.forEach((r, k) => { for (let i = 0; i < m; i++) { b[i] += w[k] * r[i] * rhs[k]; for (let j = 0; j < m; j++) A[i][j] += w[k] * r[i] * r[j]; } });
  const x = solve(A, b);
  const cov = controls.map((_, i) => solve(A, controls.map((__, j) => (i === j ? 1 : 0))));
  return { est: Object.fromEntries(controls.map((c, i) => [c, x[i]])), err: Object.fromEntries(controls.map((c, i) => [c, Math.sqrt(Math.max(0, cov[i][i]))])), cov };
}

/**
 * Secondary (and tilter) setting from measured observables.
 * meas: {coma, eComa, beta, eBeta, T, eT}; the state that reproduces them is estimated with the
 * Jacobian, then undone. target:
 *   'coma'   (default): coma to zero, the secondary does nothing else (= centring one donut, done
 *            with the whole field); tilter (if any) takes T
 *   'field':  coma, beta and T weighted with their tolerances: the secondary may trade a little
 *            coma for less astigmatism / tilt over the field
 * tilter: true when the camera tilt is a control too.
 */
export function estimate(J, meas, opts = {}) {
  const o = { target: 'coma', tilter: false, tol: null, ...opts };
  const controls = [...CONTROLS.secondary, ...(o.tilter ? CONTROLS.camera : [])];
  const rows = [], rhs = [], w = [];
  const use = o.target === 'coma' ? (o.tilter ? ['coma', 'T'] : ['coma']) : ['coma', 'beta', 'T'];
  for (const ob of use) {
    if (!meas[ob]) continue;
    for (let k = 0; k < 2; k++) {
      rows.push(controls.map((c) => J.cols[c][ob][k]));
      rhs.push(meas[ob][k] - J.ref[ob][k]);
      // 'coma': measurement errors as weights; 'field': tolerances (how much each one costs)
      const e = o.target === 'field' && o.tol ? o.tol[ob] : (meas['e' + ob[0].toUpperCase() + ob.slice(1)]?.[k] ?? 1e-4);
      w.push(1 / (e * e));
    }
  }
  return { ...solveWeighted(controls, rows, rhs, w), controls };
}

// ---- screws (as in the RC project) ----
// Tilt of a plate supported by screws -> axial displacement at each screw (mm).
// Rotation R = Ry(ay) Rx(ax): a point (x, y) moves along z by ax*y - ay*x.
// sign -1 for the secondary: positive displacement = the mirror moves towards the primary at that
// screw (a push screw pushed in). The study uses this convention; the plugin's default is the other
// one (tightening a Celestron / Meade screw pulls the secondary towards the sky), see
// CollimationSolver.ScrewSign in the C# port.
// The screw azimuths are in the sensor frame, the tilts in the tube frame: with camRot != 0 rotate first.
export function screwDisplacements(screws, ax, ay, sign = -1, fixed = null) {
  const d = screws.angles.map((deg) => {
    const a = deg * Math.PI / 180, x = screws.radius * Math.cos(a), y = screws.radius * Math.sin(a);
    return sign * (ax * y - ay * x);
  });
  const p = fixed === null ? d.reduce((s, v) => s + v, 0) / d.length : d[fixed];
  return d.map((v) => v - p);
}

/** Tilt (ax, ay) of a part when one of its screws is turned by `deg` (positive = push screw in). */
export function tiltFromScrew(screws, idx, deg, sign = -1) {
  const dz = screws.angles.map((_, i) => (i === idx ? deg / 360 * screws.pitch : 0));
  const rows = screws.angles.map((a) => { const r = a * Math.PI / 180; return [sign * screws.radius * Math.sin(r), -sign * screws.radius * Math.cos(r), 1]; });
  const [ax, ay] = solve(rows, dz);
  return [ax, ay];
}

/** Screw positions as they appear in the image (0 = top, clockwise) -> sensor-frame azimuths. */
export function screwsFromImage(deg, cw = true) {
  return [0, 1, 2].map((k) => { const a = 90 - (deg + (cw ? 1 : -1) * 120 * k); return ((a % 360) + 540) % 360 - 180; });
}

export function correction(sc, est) {
  const ds = screwDisplacements(sc.secondaryScrews, -(est.sTiltX ?? 0), -(est.sTiltY ?? 0), -1);
  return ds.map((mm, i) => ({ label: sc.secondaryScrews.labels[i], mm, deg: 360 * mm / sc.secondaryScrews.pitch }));
}

// ---- small helpers for the studies ----
/** Symmetric eigen-decomposition (Jacobi), A as array of rows. Returns {values, vectors (columns)}. */
export function eigSym(A) {
  const n = A.length, a = A.map((r) => [...r]), V = Array.from({ length: n }, (_, i) => Array.from({ length: n }, (__, j) => (i === j ? 1 : 0)));
  for (let sweep = 0; sweep < 100; sweep++) {
    let off = 0;
    for (let i = 0; i < n; i++) for (let j = i + 1; j < n; j++) off += a[i][j] ** 2;
    if (off < 1e-30) break;
    for (let p = 0; p < n; p++) for (let q = p + 1; q < n; q++) {
      if (Math.abs(a[p][q]) < 1e-300) continue;
      const th = (a[q][q] - a[p][p]) / (2 * a[p][q]);
      const t = Math.sign(th || 1) / (Math.abs(th) + Math.sqrt(th * th + 1)), c = 1 / Math.sqrt(t * t + 1), s = t * c;
      for (let k = 0; k < n; k++) { const akp = a[k][p], akq = a[k][q]; a[k][p] = c * akp - s * akq; a[k][q] = s * akp + c * akq; }
      for (let k = 0; k < n; k++) { const apk = a[p][k], aqk = a[q][k]; a[p][k] = c * apk - s * aqk; a[q][k] = s * apk + c * aqk; }
      for (let k = 0; k < n; k++) { const vkp = V[k][p], vkq = V[k][q]; V[k][p] = c * vkp - s * vkq; V[k][q] = s * vkp + c * vkq; }
    }
  }
  const idx = [...Array(n).keys()].sort((i, j) => a[j][j] - a[i][i]);
  return { values: idx.map((i) => a[i][i]), vectors: idx.map((i) => V.map((r) => r[i])) };
}
