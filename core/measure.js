// Measurement for the SCT study: donut samples of a window of frames -> coma (and the coma-free
// point of a classic SCT), field-linear astigmatism beta, focal-plane tilt T; and, for comparison,
// the classic method: the hole offset of the one donut nearest to the sensor centre.
import { SCTelescope } from './optics.js';
import { fitHoleField, fitHoleFieldOneSide, fitAstigField, fitSizeField, theoryG } from './fieldfit.js';
import { jacobian, tolerances } from './solver.js';

// Image measurement / geometric hole offset of the coma (simulator calibration,
// experiments/budget_summary.mjs: pooled ratio measured/true over the MC runs)
export const COMA_CAL = 1.0;
// quadratic field terms in the hole-offset fit (see fitHoleField)
export const QUAD = true;

/** Model quantities that only depend on the telescope description. */
export function makeModel(sc, designSeeing = 2) {
  const scope = new SCTelescope(sc);
  const t0 = scope.truth({ n: 5 });
  const tol = tolerances(scope.sc, designSeeing);
  return { sc: scope.sc, scope, G: theoryG(scope.sc), tol, alpha: t0.alpha[0], kIso: t0.kIso, J: null };
}

export function jacobianOf(model) {
  if (!model.J) model.J = jacobian(model.sc);
  return model.J;
}

/**
 * Field measurement from all donuts of a window.
 * Both focus sides: hole field h = sigma*(R/a)*(G q + g0) + k q + c0 with G free; astigmatism with
 * its sigma-even (vignetting, guiding) terms; donut size -> T.
 * One side: G fixed to theory (it is small in an SCT: the holder sits at the aperture stop), the
 * constant part of the hole offset is the coma; astigmatism with alpha fixed to the model.
 */
export function measureField(samples, model, opts = {}) {
  const { scope } = model;
  if (samples.length <= 20) return null;
  const sides = new Set(samples.map((s) => Math.sign(s.sigma)));
  const sf = fitSizeField(samples, scope);
  if (!sf) return null;
  let coma, eComa, kIso, af, mode;
  if (sides.size === 2) {
    const hf = fitHoleField(samples, scope, { isoK: true, quad: opts.quad ?? QUAD });
    af = fitAstigField(samples);
    if (!hf || !af) return null;
    mode = 'both'; coma = hf.c0; eComa = hf.ec0; kIso = hf.kIso;
  } else {
    const hf = fitHoleFieldOneSide(samples, scope, model.G, { minRhoRatio: Infinity, quad: opts.quad ?? QUAD });
    af = fitAstigField(samples, { fixAlpha: model.alpha });
    if (!hf || !af) return null;
    mode = 'one'; coma = hf.d0; eComa = hf.ed0; kIso = hf.kIso;
  }
  coma = coma.map((v) => v / COMA_CAL);
  return {
    mode, coma, eComa, kIso, comaFree: Math.abs(kIso) > 1e-3 ? [-coma[0] / kIso, -coma[1] / kIso] : null,
    beta: af.beta, eBeta: af.eBeta, alpha: af.alpha, gamma: af.gamma, T: sf.T, eT: sf.eT, curv: sf.curv, n: samples.length,
  };
}

/**
 * The classic method, done in software: the hole offset of the donut of one star near the sensor
 * centre (samples within `radius` mm of q0), averaged over the frames (both sides: the mean of the
 * two side means, which removes the sigma-odd parallax). fieldCorr: subtract the field coma k q
 * of the model at the star's position (what centring cannot do).
 */
export function measureSingle(samples, model, q0 = [0, 0], opts = {}) {
  const o = { radius: 1.0, fieldCorr: false, ...opts };
  const near = samples.filter((s) => Math.hypot(s.q[0] - q0[0], s.q[1] - q0[1]) < o.radius);
  if (!near.length) return null;
  const mean = (arr) => [arr.reduce((t, s) => t + s.h[0], 0) / arr.length, arr.reduce((t, s) => t + s.h[1], 0) / arr.length];
  const plus = near.filter((s) => s.sigma > 0), minus = near.filter((s) => s.sigma < 0);
  let h;
  if (plus.length && minus.length) { const a = mean(plus), b = mean(minus); h = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]; } else h = mean(near);
  const q = mean(near.map((s) => ({ h: s.q })));
  if (o.fieldCorr) { h = [h[0] - model.kIso * q[0], h[1] - model.kIso * q[1]]; }
  return { coma: h.map((v) => v / COMA_CAL), q, n: near.length };
}
