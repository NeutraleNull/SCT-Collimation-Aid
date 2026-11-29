// Field models (taken over from the RC project): turn per-star measurements into the collimation
// observables of an SCT
//   coma   = field-constant coma, as the hole offset c0 it causes in a donut (sensor mm)
//   centre = centre of the astigmatism pattern (sensor mm): where its two zeros are centred
//   T      = focal-plane tilt (rad)
//   H      = field point where the baffle shadow sits centred in the donut (sensor mm, diagnostic)
import { lstsq, lstsqCov, SCTelescope } from './optics.js';

export function pixToSensor(x, y, W, H, pixMM) { return [(x - W / 2) * pixMM, (H / 2 - y) * pixMM]; }
export function vecPixToSensor(dx, dy, pixMM) { return [dx * pixMM, -dy * pixMM]; }

const inv2 = (m) => { const d = m[0] * m[3] - m[1] * m[2]; return [m[3] / d, -m[1] / d, -m[2] / d, m[0] / d]; };
const mv = (m, v) => [m[0] * v[0] + m[1] * v[1], m[2] * v[0] + m[3] * v[1]];

// Convert analysed donuts of one frame into field samples.
// e2: m = 2 harmonic of the rim radius in the sensor frame (mm; the pixel frame has y down, so
// its sin 2phi part changes sign), null if the rim fit had no m = 2 term.
export function donutSamples(an, frameInfo, scope) {
  const pix = scope.pixMM;
  const sgn = Math.sign(frameInfo.focus);
  return an.items.filter((d) => d.inner).map((d) => {
    const q = pixToSensor(d.outer.cx, d.outer.cy, an.W, an.H, pix);
    const h = vecPixToSensor(d.inner.cx - d.outer.cx, d.inner.cy - d.outer.cy, pix);
    const eh = Math.hypot(d.inner.ex, d.inner.ey, d.outer.ex, d.outer.ey) * pix;
    const e2 = d.outer.m2 ? [d.outer.e2[0] * pix, -d.outer.e2[1] * pix] : null;
    const eE = d.outer.rms * Math.sqrt(2 / Math.max(10, d.outer.used)) * pix;
    return { q, h, R: d.outer.R * pix, eR: d.outer.eR * pix, eh, e2, eE, sigma: sgn, frame: frameInfo.id, asym: d.asym, clip: d.outer.clipFrac };
  });
}

// Iteratively reweighted / clipped linear least squares on 2-component data
export function robustFit(build, samples, nPar, clip = 3.5, iters = 4) {
  let use = samples.map(() => true), sol = null, rows, rhs, wts, chi = 1;
  for (let it = 0; it < iters; it++) {
    rows = []; rhs = []; wts = [];
    samples.forEach((s, k) => { if (use[k]) for (const [r, y, w] of build(s)) { rows.push(r); rhs.push(y); wts.push(w); } });
    if (rows.length < nPar + 2) return null;
    sol = lstsq(rows, rhs, wts);
    // normalised residual per sample
    const res = samples.map((s) => {
      let r2 = 0;
      for (const [r, y, w] of build(s)) { let p = 0; for (let i = 0; i < nPar; i++) p += r[i] * sol[i]; r2 += w * (y - p) ** 2; }
      return Math.sqrt(r2);
    });
    const ur = res.filter((_, k) => use[k]).sort((a, b) => a - b);
    const med = ur[ur.length >> 1] || 1;
    let changed = false;
    samples.forEach((_, k) => { const u = res[k] < clip * 1.48 * med; if (u !== use[k]) changed = true; use[k] = u; });
    // reduced chi^2 for error scaling
    let ss = 0, n = 0;
    samples.forEach((s, k) => { if (use[k]) for (const [r, y, w] of build(s)) { let p = 0; for (let i = 0; i < nPar; i++) p += r[i] * sol[i]; ss += w * (y - p) ** 2; n++; } });
    chi = ss / Math.max(1, n - nPar);
    if (!changed) break;
  }
  if (!sol.every(Number.isFinite)) return null;
  const cov = lstsqCov(rows, wts).map((r) => r.map((v) => v * chi));
  return { sol, cov, used: use.filter(Boolean).length, chi };
}

// 1-sigma errors of x = A y given cov(y)
function propagate(A, cov) {
  return [0, 1].map((i) => {
    let v = 0;
    for (let j = 0; j < 2; j++) for (let k = 0; k < 2; k++) v += A[2 * i + j] * cov[j][k] * A[2 * i + k];
    return Math.sqrt(Math.max(v, 0));
  });
}
const sub2 = (cov, i) => [[cov[i][i], cov[i][i + 1]], [cov[i + 1][i], cov[i + 1][i + 1]]];

// Hole-offset field (both focus sides):
//   h = sigma * (R/a) * (G q + g0) + k q + c0
// G: parallax of the baffle shadow (free, or fixed to theory), k: radial coma gradient (a
// flattener at the wrong distance; zero for an aplanatic RC), c0: field-constant coma.
export function fitHoleField(samples, scope, opts = {}) {
  const a = scope.sc.D / 2;
  // quad: sigma-even quadratic field terms (SCT): the large field-linear coma of a classic SCT is
  // measured slightly compressed at the field edge, and misalignment adds field-quadratic coma;
  // both would bias c0 (the value at the centre) without them
  const o = { fixG: null, isoK: true, floor: 0.4e-3, quad: false, ...opts };
  const freeG = !o.fixG;
  const idx = {}; let n = 0;
  if (freeG) idx.G = (n += 4) - 4;
  idx.g0 = (n += 2) - 2;
  if (o.isoK) idx.K = n++;
  idx.c0 = (n += 2) - 2;
  if (o.quad) idx.Q = (n += 6) - 6;
  const build = (s) => {
    const sr = s.sigma * s.R / a;
    const w = 1 / (s.eh * s.eh + o.floor * o.floor);
    const out = [];
    for (let c = 0; c < 2; c++) {
      const r = new Array(n).fill(0);
      let y = s.h[c];
      if (freeG) { r[idx.G + 2 * c] = sr * s.q[0]; r[idx.G + 2 * c + 1] = sr * s.q[1]; }
      else y -= sr * (o.fixG[2 * c] * s.q[0] + o.fixG[2 * c + 1] * s.q[1]);
      r[idx.g0 + c] = sr;
      if (o.isoK) r[idx.K] = s.q[c];
      r[idx.c0 + c] = 1;
      if (o.quad) { r[idx.Q + 3 * c] = s.q[0] * s.q[0]; r[idx.Q + 3 * c + 1] = s.q[0] * s.q[1]; r[idx.Q + 3 * c + 2] = s.q[1] * s.q[1]; }
      out.push([r, y, w]);
    }
    return out;
  };
  const fit = robustFit(build, samples, n);
  if (!fit) return null;
  const p = fit.sol;
  const G = freeG ? p.slice(idx.G, idx.G + 4) : o.fixG;
  const g0 = [p[idx.g0], p[idx.g0 + 1]], c0 = [p[idx.c0], p[idx.c0 + 1]];
  const Gi = inv2(G);
  const Hp = mv(Gi, g0).map((v) => -v);
  const ec0 = [Math.sqrt(Math.max(0, fit.cov[idx.c0][idx.c0])), Math.sqrt(Math.max(0, fit.cov[idx.c0 + 1][idx.c0 + 1]))];
  return {
    G, g0, c0, ec0, H: Hp, eH: propagate(Gi, sub2(fit.cov, idx.g0)),
    kIso: o.isoK ? p[idx.K] : 0, eK: o.isoK ? Math.sqrt(Math.max(0, fit.cov[idx.K][idx.K])) : 0, used: fit.used, chi: fit.chi,
  };
}

// Hole-offset fit when all frames are on ONE side of focus (G fixed to theory):
//   h - sigma*rho*G q = k q + sigma*rho*g0 + c0
// With several defocus distances rho varies and g0, c0 separate ("two").
// With a single distance only d0 = sigma*rho*g0 + c0 is measurable ("single").
export function fitHoleFieldOneSide(samples, scope, G, opts = {}) {
  const a = scope.sc.D / 2;
  const o = { floor: 0.4e-3, minRhoRatio: 1.35, quad: false, ...opts };
  const rhos = samples.map((s) => s.R / a).sort((x, y) => x - y);
  const r10 = rhos[Math.floor(rhos.length * 0.1)], r90 = rhos[Math.floor(rhos.length * 0.9)];
  const separable = r90 / r10 >= o.minRhoRatio;
  const n0 = separable ? 5 : 3, n = n0 + (o.quad ? 6 : 0);
  const build = (s) => {
    const sr = s.sigma * s.R / a;
    const w = 1 / (s.eh * s.eh + o.floor * o.floor);
    const out = [];
    for (let c = 0; c < 2; c++) {
      const r = new Array(n).fill(0);
      const y = s.h[c] - sr * (G[2 * c] * s.q[0] + G[2 * c + 1] * s.q[1]);
      r[0] = s.q[c];
      if (separable) { r[1 + c] = sr; r[3 + c] = 1; } else r[1 + c] = 1;
      if (o.quad) { r[n0 + 3 * c] = s.q[0] * s.q[0]; r[n0 + 3 * c + 1] = s.q[0] * s.q[1]; r[n0 + 3 * c + 2] = s.q[1] * s.q[1]; }
      out.push([r, y, w]);
    }
    return out;
  };
  const fit = robustFit(build, samples, n);
  if (!fit) return null;
  const p = fit.sol, cv = fit.cov;
  const res = { separable, kIso: p[0], eK: Math.sqrt(Math.max(0, cv[0][0])), used: fit.used, chi: fit.chi };
  res.sigma = Math.sign(samples[0].sigma);
  res.rhoBar = samples.reduce((t, s) => t + s.R / a, 0) / samples.length;
  if (separable) {
    res.g0 = [p[1], p[2]]; res.c0 = [p[3], p[4]];
    res.ec0 = [Math.sqrt(Math.max(0, cv[3][3])), Math.sqrt(Math.max(0, cv[4][4]))];
    const Gi = inv2(G);
    res.H = mv(Gi, res.g0).map((v) => -v);
    res.eH = propagate(Gi, sub2(cv, 1));
  } else {
    res.d0 = [p[1], p[2]];
    res.ed0 = [Math.sqrt(Math.max(0, cv[1][1])), Math.sqrt(Math.max(0, cv[2][2]))];
  }
  return res;
}

// Astigmatism field from the m = 2 rim harmonic e2 = (a2, b2) of every donut, as complex
// numbers in the sensor frame (q = u + iv):
//   e2 = sigma * (alpha q^2 + beta q + gamma) + delta + eps q^2 + eta q
// The astigmatism part turns by 90 deg between intra- and extrafocal (sigma-odd). The rest does
// not (sigma-even, only separable with both focus sides): delta = guiding errors, wind,
// dispersion; eps q^2 + eta q = vignetting towards the field edge (the primary baffle clips the
// rim on the radial side; what the robust rim fit leaves of the chord flattens the donut
// radially, up to half the astigmatism signal in the corners, centred on the baffle axis).
// alpha is real (the design astigmatism of the aligned RC, rotationally symmetric about the
// axis), beta the field-linear astigmatism of a misalignment, gamma a constant astigmatism
// (second order in the misalignment, or a mirror that is pinched / astigmatic itself).
//   centre = -beta / (2 alpha): the astigmatism pattern is centred there; its two zeros (nodes)
//   lie at centre +- sqrt(centre^2 - gamma / alpha).
// One focus side: opts.even = {delta, eps, eta} (calibrated from an earlier both-side window)
// is subtracted, and alpha is best fixed to the calibrated value too (opts.fixAlpha).
export function fitAstigField(samples, opts = {}) {
  const o = { floor: 0.3e-3, fixAlpha: null, even: null, ...opts };
  const use = samples.filter((s) => s.e2);
  if (use.length < 12) return null;
  const both = new Set(use.map((s) => Math.sign(s.sigma))).size === 2;
  const freeA = o.fixAlpha === null;
  // unknowns: [alpha?, bR, bI, gR, gI, (dR, dI, eps, etaR, etaI)]
  const iA = 0, iB = freeA ? 1 : 0, iG = iB + 2, iD = iG + 2, iE = iD + 2, iH = iE + 1, n = both ? iH + 2 : iD;
  const ev = !both && o.even ? o.even : null;
  const build = (s) => {
    const sg = Math.sign(s.sigma), [u, v] = s.q;
    const q2 = [u * u - v * v, 2 * u * v];
    const w = 1 / (s.eE * s.eE + o.floor * o.floor);
    const out = [];
    for (let c = 0; c < 2; c++) {
      const r = new Array(n).fill(0);
      let y = s.e2[c];
      if (freeA) r[iA] = sg * q2[c]; else y -= sg * o.fixAlpha * q2[c];
      // beta q: real part bR u - bI v, imaginary part bR v + bI u
      const lin = (cR, cI) => (c === 0 ? cR * u - cI * v : cR * v + cI * u);
      r[iB] = sg * (c === 0 ? u : v); r[iB + 1] = sg * (c === 0 ? -v : u);
      r[iG + c] = sg;
      if (both) {
        r[iD + c] = 1; r[iE] = q2[c];
        r[iH] = c === 0 ? u : v; r[iH + 1] = c === 0 ? -v : u;
      } else if (ev) y -= ev.delta[c] + ev.eps * q2[c] + lin(ev.eta[0], ev.eta[1]);
      out.push([r, y, w]);
    }
    return out;
  };
  const fit = robustFit(build, use, n);
  if (!fit) return null;
  const p = fit.sol, cv = fit.cov;
  const alpha = freeA ? p[iA] : o.fixAlpha;
  const beta = [p[iB], p[iB + 1]], gamma = [p[iG], p[iG + 1]];
  // centre = -beta / (2 alpha), error with the covariance of (alpha, beta)
  const centre = [-beta[0] / (2 * alpha), -beta[1] / (2 * alpha)];
  const J = [0, 1].map((i) => {
    const g = new Array(n).fill(0);
    g[iB + i] = -1 / (2 * alpha);
    if (freeA) g[iA] = beta[i] / (2 * alpha * alpha);
    return g;
  });
  const varOf = (g) => { let s = 0; for (let i = 0; i < n; i++) for (let j = 0; j < n; j++) s += g[i] * cv[i][j] * g[j]; return Math.sqrt(Math.max(0, s)); };
  const res = {
    both, alpha, eAlpha: freeA ? Math.sqrt(Math.max(0, cv[iA][iA])) : 0, beta, gamma,
    eBeta: [Math.sqrt(Math.max(0, cv[iB][iB])), Math.sqrt(Math.max(0, cv[iB + 1][iB + 1]))],
    eGamma: [Math.sqrt(Math.max(0, cv[iG][iG])), Math.sqrt(Math.max(0, cv[iG + 1][iG + 1]))],
    centre, eCentre: J.map(varOf), used: fit.used, chi: fit.chi,
  };
  if (both) res.even = { delta: [p[iD], p[iD + 1]], eps: p[iE], eta: [p[iH], p[iH + 1]] };
  res.nodes = astigNodes(alpha, beta, gamma);
  return res;
}

/** The two zeros of alpha q^2 + beta q + gamma (complex, alpha real): [[u, v], [u, v]]. */
export function astigNodes(alpha, beta, gamma) {
  const c = [-beta[0] / (2 * alpha), -beta[1] / (2 * alpha)];
  // q = c +- sqrt(c^2 - gamma / alpha)
  const s = [c[0] * c[0] - c[1] * c[1] - gamma[0] / alpha, 2 * c[0] * c[1] - gamma[1] / alpha];
  const m = Math.hypot(s[0], s[1]), ph = Math.atan2(s[1], s[0]) / 2;
  const r = [Math.sqrt(m) * Math.cos(ph), Math.sqrt(m) * Math.sin(ph)];
  return [[c[0] + r[0], c[1] + r[1]], [c[0] - r[0], c[1] - r[1]]];
}

// Donut-size field: sigma * R * 2N = focus_frame + s_u u + s_v v + c2 |q|^2
// The best-focus surface tilt (same convention as RCTelescope.focalSurface) is T = -(s_u, s_v)
export function fitSizeField(samples, scope, opts = {}) {
  const N2 = 2 * scope.sc.F / scope.sc.D;
  const frames = [...new Set(samples.map((s) => s.frame))];
  const nf = frames.length;
  const both = new Set(samples.map((s) => Math.sign(s.sigma))).size === 2;
  // SCT: the donut size is |distance from focus| x a scale that varies over the field (cone
  // angle: radially, and linearly when misaligned). That part flips sign with the focus side;
  // with both sides it is fitted (sigma-odd terms) so that it cannot leak into T and the curvature
  // when the two sides cover the field differently.
  const o = { floor: 0.3e-3, curvature: true, odd: both, ...opts };
  const iOdd = nf + (o.curvature ? 3 : 2);
  const n = iOdd + (o.odd ? 3 : 0);
  const build = (s) => {
    const r = new Array(n).fill(0);
    r[frames.indexOf(s.frame)] = 1;
    r[nf] = s.q[0]; r[nf + 1] = s.q[1];
    const q2 = s.q[0] ** 2 + s.q[1] ** 2;
    if (o.curvature) r[nf + 2] = q2;
    if (o.odd) { const sg = Math.sign(s.sigma); r[iOdd] = sg * s.q[0]; r[iOdd + 1] = sg * s.q[1]; r[iOdd + 2] = sg * q2; }
    const e = (s.eR ?? 0) * N2;
    return [[r, s.sigma * s.R * N2, 1 / (e * e + (o.floor * N2) ** 2)]];
  };
  const fit = robustFit(build, samples, n);
  if (!fit) return null;
  const p = fit.sol;
  return {
    T: [-p[nf], -p[nf + 1]], eT: [Math.sqrt(Math.max(0, fit.cov[nf][nf])), Math.sqrt(Math.max(0, fit.cov[nf + 1][nf + 1]))],
    curv: o.curvature ? p[nf + 2] : 0, focus: frames.map((f, i) => ({ frame: f, focus: p[i] })), used: fit.used, chi: fit.chi,
    odd: o.odd ? p.slice(iOdd, iOdd + 3) : null,
  };
}

// Theoretical parallax matrix of the baffle shadow, h_geo = sigma*(R/a)*(G q + g0), from the
// ray tracer (aligned system)
export function theoryG(sc) {
  return new SCTelescope(sc).truth({ n: 3 }).G;
}

// ---- Which side of focus? (manual focusing without a focuser, focuser direction check) ----
// The baffle shadow moves across the field with the parallax term sigma*rho*G q, a coma term k q
// does not change sign with the focus side. The linear part of the hole offsets of one frame,
//   h = A q + d,   A = sigma*rho*G + k,
// therefore changes by (rho - rho_r)*G between two frames on the same side and by (rho + rho_r)*G
// between frames on opposite sides (up to the common sign sigma).

/** Linear part A (2x2, row-major) of the hole offsets of one frame, its covariance and the median rho = R/a. */
export function holeSlope(samples, scope, opts = {}) {
  const o = { floor: 0.4e-3, minSamples: 12, ...opts };
  if (samples.length < o.minSamples) return null;
  const a = scope.sc.D / 2;
  const build = (s) => {
    const w = 1 / (s.eh * s.eh + o.floor * o.floor);
    return [0, 1].map((c) => {
      const r = [0, 0, 0, 0, 0, 0];
      r[2 * c] = s.q[0]; r[2 * c + 1] = s.q[1]; r[4 + c] = 1;
      return [r, s.h[c], w];
    });
  };
  const fit = robustFit(build, samples, 6);
  if (!fit || fit.used < o.minSamples) return null;
  const rhos = samples.map((s) => s.R / a).sort((x, y) => x - y);
  return { A: fit.sol.slice(0, 4), covA: fit.cov.slice(0, 4).map((r) => r.slice(0, 4)), rho: rhos[rhos.length >> 1], n: fit.used };
}

const dotG = (A, G) => A.reduce((t, v, i) => t + v * G[i], 0);
/** Error of <A, G>/|G|^2 from the covariance of A. */
function projErr(cov, G) {
  let v = 0;
  for (let i = 0; i < 4; i++) for (let j = 0; j < 4; j++) v += G[i] * cov[i][j] * G[j];
  const gg = dotG(G, G);
  return Math.sqrt(Math.max(0, v)) / gg;
}

/**
 * Focus side of a frame (its holeSlope) from reference frames whose side is known: refs [{A, covA, rho, sigma}].
 * Per reference v = (|p| - max(rho, rho_r)) / min(rho, rho_r) with p = <A - A_r, G>/|G|^2 is -1 for the same
 * side and +1 for the other side. maxRhoRatio: only compare frames with similar donut size.
 * Returns {side, score (+-1 = side), err} or null.
 */
export function readFocusSide(cur, refs, G, opts = {}) {
  const o = { maxRhoRatio: Infinity, minScore: 0.5, minSignif: 4, ...opts };
  const gg = dotG(G, G), eCur = projErr(cur.covA, G);
  let sum = 0, n = 0, eRef2 = 0, lo = 0;
  for (const r of refs) {
    const ratio = cur.rho / r.rho;
    if (!(ratio <= o.maxRhoRatio && ratio >= 1 / o.maxRhoRatio)) continue;
    const p = cur.A.reduce((t, v, i) => t + (v - r.A[i]) * G[i], 0) / gg;
    const l = Math.min(cur.rho, r.rho), h = Math.max(cur.rho, r.rho);
    sum += -r.sigma * (Math.abs(p) - h) / l;
    eRef2 += projErr(r.covA, G) ** 2; lo += l; n++;
  }
  if (!n) return null;
  const score = sum / n, err = Math.sqrt(eCur ** 2 + eRef2 / n / n) / (lo / n);
  const side = Math.abs(score) >= o.minScore && Math.abs(score) >= o.minSignif * err ? Math.sign(score) : 0;
  return { side, score, err };
}

/** Orientation of the focus sides from a both-side hole fit: <G_fit, G>/|G|^2 is +1, or -1 if every frame
 *  carried the wrong side (user defocused inwards first, focuser direction reversed). */
export function focusOrientation(Gfit, G) { return dotG(Gfit, G) / dotG(G, G); }
