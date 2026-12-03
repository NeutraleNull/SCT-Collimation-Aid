// Measurement session for the web demo: JS port of the plugin's CollimationSession.cs (SCT).
// Frames in, collimation result out: a rolling window of frames, shake protection on every frame,
// the field fits of core/measure.js (measureField) with the plugin's error floors, the secondary
// (and tilter) screw advice and the assistant's tips.
//   both sides in the window: coma (hole field with field coma and quadratic terms), field-linear
//     and constant astigmatism, focal-plane tilt, field curvature; the coma of each side alone
//     (a mirror shift shows as a difference) and the field shift between the sides
//   one side: the coma only. The holder sits at the aperture stop, its shadow hardly moves
//     (G ~ 0.001-0.03 against 0.23 in an RC): the constant hole offset is the coma, no calibration
//     needed. The tilt needs both sides (one side: several tolerances wrong on a classic SCT).
// Not ported: the check for swapped focus sides (the demo's focuser always knows its side) and
// manual focusing without a focuser (SidesKnown = false). As in the plugin, the two sides are
// compared for the mirror-shift check only from MIN_SIDE_FRAMES frames per side on (see _evaluate).
import { SCTelescope, lstsq } from './core/optics.js';
import { donutSamples, fitHoleField, fitHoleFieldOneSide, fitAstigField, fitSizeField, theoryG } from './core/fieldfit.js';
import { jacobian, tolerances, estimate, screwDisplacements, tiltFromScrew } from './core/solver.js';
import { StabilityMonitor, framePoints, fieldShift } from './stability.js';
import { advise } from './advisor.js';

/** |focus| below this (mm) counts as "in focus": no donuts, only the defocus tip. */
export const NEAR_FOCUS_MM = 0.5;
// image measurement / geometric hole offset of the coma (study: pooled ratio measured / true 1.0)
export const COMA_CAL = 1.0;
// errors the fit error does not see, added in quadrature to each component of eComa: COMA_SYS (mm)
// because the ground-layer seeing is the same for every star of a frame, COMA_REL x |coma| because
// a large coma is measured slightly compressed (fitted to the study's image Monte Carlo)
export const COMA_SYS = 0.4e-3, COMA_REL = 0.04;
/** Frames per focus side before the coma of the two sides is compared (mirror-shift check). */
export const MIN_SIDE_FRAMES = 4;
/** Turns below this (deg) are not worth doing even with a tiny error bar (1 coma tolerance ~ 3 deg). */
export const MIN_USEFUL_TURN_DEG = 0.5;
/** Which way a positive turn (= tighten, clockwise) moves the part at that screw: the secondary
 *  towards the sky (pull screws: Celestron, Meade, Bob's Knobs), the camera away from the telescope. */
export const SCREW_SIGN = { secondary: 1, tilter: -1 };

/** A turn within its own error (or below MIN_USEFUL_TURN_DEG): "leave it". */
export const isQuiet = (s) => Math.abs(s.deg) <= Math.max(s.errDeg ?? 0, MIN_USEFUL_TURN_DEG);

/** Model quantities that only depend on the telescope description (CollimationSession.SetScope). */
export function makeModel(sc, designSeeing = 2) {
  const scope = new SCTelescope(sc);
  const design = scope.truth({ n: 5 });
  const tol = tolerances(scope.sc, designSeeing);
  // the design has a field coma that matters on this sensor (more than a coma tolerance in the
  // corner): a classic SCT. Only then is the coma-free point worth showing.
  tol.hasComaFree = Number.isFinite(tol.comaFree) && Math.abs(tol.kIso) * tol.rCorner > tol.coma;
  tol.comaArcsec = tol.seeing / 3;
  return { sc: scope.sc, scope, design, J: jacobian(scope.sc), G: theoryG(scope.sc), tol };
}

/** Coma as the length of the coma flare in arcsec (tangential length 3 C_s; hole offset = holePerCs x C_s). */
export const comaArcsec = (coma, F, holePerCs) => 3 * Math.hypot(coma[0], coma[1]) / holePerCs / F * 206265;

/** Secondary setting (and tilter) from the estimate as screw turns; positive deg = tighten. */
export function correction(sc, est, tightenOnly = false) {
  let ds = screwDisplacements(sc.secondaryScrews, -(est.sTiltX ?? 0), -(est.sTiltY ?? 0), SCREW_SIGN.secondary);
  // only tighten: keep the screw that would be loosened most, the others turn by the difference
  if (tightenOnly) { const min = Math.min(...ds); ds = ds.map((v) => v - min); }
  const mk = (s, d) => d.map((mm, i) => ({ label: s.labels[i], angleDeg: s.angles[i], mm, turns: mm / s.pitch, deg: 360 * mm / s.pitch }));
  const c = { secondary: mk(sc.secondaryScrews, ds), tilter: null };
  if (est.camTiltX !== undefined && sc.tilterScrews) {
    c.tilter = mk(sc.tilterScrews, screwDisplacements(sc.tilterScrews, -est.camTiltX, -(est.camTiltY ?? 0), SCREW_SIGN.tilter));
  }
  return c;
}

/** Tilt [ax, ay] of a part when one of its screws is turned by `deg` (positive = tighten). */
export const tiltFromTurn = (part, screws, idx, deg) => tiltFromScrew(screws, idx, deg, SCREW_SIGN[part]);

/**
 * Field shift (px) at the sensor centre between a frame of one focus side and one of the other.
 * The donuts of the two sides are not at the same places (the field scales by about
 * 1 +- defocus / exit pupil distance), so this finds the pairs with a generous vote, then fits
 * scale and translation about the sensor centre. Null without at least 6 matched stars.
 */
export function sideShift(a, b, W, H) {
  const cx = W / 2, cy = H / 2, tol = 3 + 0.03 * Math.hypot(cx, cy);
  const sh = fieldShift(a, b, { tolPx: tol });
  if (!sh) return null;
  const A = [...a].sort((p, q) => (q.w ?? 0) - (p.w ?? 0)).slice(0, 40);
  const pairs = [];
  for (const p of A) {
    let best = null, bd = tol * tol;
    for (const q of b) {
      const dx = q.x - p.x - sh.dx, dy = q.y - p.y - sh.dy, d2 = dx * dx + dy * dy;
      if (d2 < bd) { bd = d2; best = q; }
    }
    if (best) pairs.push([p.x - cx, p.y - cy, best.x - cx, best.y - cy]);
  }
  // b = s a + t: unknowns s, tx, ty
  const fit = (ps) => {
    const rows = [], rhs = [];
    for (const [ax, ay, bx, by] of ps) { rows.push([ax, 1, 0]); rhs.push(bx); rows.push([ay, 0, 1]); rhs.push(by); }
    return lstsq(rows, rhs);
  };
  if (pairs.length < 6) return null;
  let x = fit(pairs);
  // one robust pass: drop pairs more than 2 px off the fit
  const keep = pairs.filter(([ax, ay, bx, by]) => Math.hypot(bx - x[0] * ax - x[1], by - x[0] * ay - x[2]) < 2);
  if (keep.length < 6) return null;
  x = fit(keep);
  return Number.isFinite(x[1]) && Number.isFinite(x[2]) ? Math.hypot(x[1], x[2]) : null;
}

// coma error per component: fit error, seeing floor and scale error
function comaErr(e, c) {
  const rel = COMA_REL * Math.hypot(c[0], c[1]) / COMA_CAL;
  return e.map((v) => Math.max(Math.sqrt((v / COMA_CAL) ** 2 + COMA_SYS ** 2 + rel * rel), 0.05e-3));
}
// the part of it that falls with more frames (fit error and seeing floor): what the workflow integrates down
const comaErrFit = (e) => e.map((v) => Math.max(Math.sqrt((v / COMA_CAL) ** 2 + COMA_SYS ** 2), 0.05e-3));

/**
 * The error of each screw turn (deg) from the covariance of the estimate: the turns are linear in
 * the controls, turn i = g_i . controls, so sigma_i^2 = g_i' Cov g_i. "Tighten only" keeps one
 * screw (the one the balanced correction loosens most) and turns the others by their difference to it.
 */
export function turnErrors(sc, est, adv, tightenOnly = false) {
  const ctl = est.controls, cov = est.cov;
  if (!ctl || !cov) return;
  // the turns per unit of each control (balanced)
  const unit = ctl.map((c) => correction(sc, Object.fromEntries(ctl.map((k) => [k, k === c ? 1 : 0]))));
  let keep = null;
  if (tightenOnly) { const bal = correction(sc, est.est).secondary; keep = bal.reduce((m, s, i) => (s.deg < bal[m].deg ? i : m), 0); }
  const sigma = (part, i, fixed) => {
    const g = (a) => { const l = unit[a][part]; return l ? l[i].deg - (fixed !== null ? l[fixed].deg : 0) : 0; };
    let v = 0;
    for (let a = 0; a < ctl.length; a++) for (let b = 0; b < ctl.length; b++) v += g(a) * cov[a][b] * g(b);
    return Math.sqrt(Math.max(v, 0));
  };
  adv.secondary.forEach((s, i) => { s.errDeg = sigma('secondary', i, keep); });
  if (adv.tilter) adv.tilter.forEach((s, i) => { s.errDeg = sigma('tilter', i, null); });
}

export class CollimationSession {
  /** opts: {window (frames), target ('secondary' | 'tilter'), tightenOnly, designSeeing, seeing (arcsec, for the assistant), lang} */
  constructor(sc, opts = {}) {
    this.o = { window: 20, target: 'secondary', tightenOnly: false, designSeeing: 2, seeing: 2, lang: 'de', ...opts };
    this.stability = new StabilityMonitor(opts.stability);
    this.keepSides = false; // automatic workflow at rest on one side: see _oldest()
    this.setScope(sc);
  }

  /** New optical model (design, Jacobian, tolerances): drops the frames. */
  setScope(sc) {
    this.model = makeModel(sc, this.o.designSeeing);
    this.reset(true);
  }

  /** New screw positions (they do not change the optics, only the screw turns): keeps the model. */
  setScrews(sc) {
    this.model = { ...this.model, sc: { ...this.model.sc, secondaryScrews: sc.secondaryScrews, tilterScrews: sc.tilterScrews } };
  }

  /** Forget the frames (new measurement window); withStability: the shake-protection history too (a new measurement),
   *  'refs': only its references, keeping the learnt drift of the mount as the start value (the user turned a screw). */
  reset(withStability = false) {
    this.frames = [];
    this.sidePoints = { 1: null, '-1': null };
    this.lastSide = 0; // side of the latest usable frame
    this.sideShiftPx = null;
    this.sideComa = null; // coma of each side alone (see _evaluate)
    if (withStability === 'refs') this.stability.restart();
    else if (withStability) this.stability.reset();
  }

  /** Index of the frame that leaves the full window: the oldest one; with keepSides the oldest one of the side with
   *  more frames, so that frames taken on one side only (the focuser at rest) do not push the other side out. */
  _oldest() {
    if (!this.keepSides) return 0;
    const n = (s) => this.frames.filter((f) => Math.sign(f.focus) === s).length, a = n(1), b = n(-1);
    return a === b ? 0 : Math.max(0, this.frames.findIndex((f) => Math.sign(f.focus) === (a > b ? 1 : -1)));
  }

  /** Frames of the window on one focus side (sgn = +1 / -1) that carry samples. */
  count(sgn) { return this.frames.filter((f) => f.samples.length && Math.sign(f.focus) === sgn).length; }

  /**
   * Add one analysed frame. info: {id, focus (mm, + = extrafocal), exp (s), pixMM, time (s, start of the exposure, for the
   * shake protection's drift limit; optional)}
   * Returns the result of the window (meas null while there are too few donuts).
   */
  addFrame(an, info) {
    const { sc, tol } = this.model;
    const nearFocus = Math.abs(info.focus) < NEAR_FOCUS_MM;
    const asp = 206265 * info.pixMM / sc.F;
    // shake protection: drop frames while the telescope moves; restart when the field jumped
    const points = framePoints(an);
    const stab = this.stability.update({ focus: info.focus, points, smear: an.stats.edgeSmear, arcsecPerPx: asp, time: info.time });
    if (stab.reset) this.reset();
    const samples = nearFocus || !stab.accept ? [] : donutSamples(an, { id: info.id, focus: info.focus }, { pixMM: info.pixMM });
    if (stab.accept) {
      this.frames.push({ id: info.id, focus: info.focus, samples, stats: { ...an.stats, focus: info.focus, exp: info.exp } });
      // field shift against the latest frame of the other side (mirror shift when the primary focuses): only right
      // after the change of sides. Later (the focuser rests on one side) the mount's drift would count as a shift
      if (!nearFocus && samples.length) {
        const me = info.focus > 0 ? 1 : -1, other = this.sidePoints[-me];
        if (other && this.lastSide === -me) { const s = sideShift(other, points, an.W, an.H); if (s !== null) this.sideShiftPx = s; }
        this.sidePoints[me] = points;
        this.lastSide = me;
      }
    }
    while (this.frames.length > this.o.window) this.frames.splice(this._oldest(), 1);
    const res = { accepted: stab.accept, stability: stab, nearFocus, windowFrames: this.frames.length, stats: an.stats, tol, ...this._evaluate(asp) };
    const recent = this.frames.filter((f) => f.focus === info.focus).slice(-4).map((f) => f.stats);
    const m = res.meas;
    res.tips = advise(recent, {
      N: sc.F / sc.D, pixMM: info.pixMM, seeingFwhmPx: this.o.seeing / asp, focusNow: info.focus, measMode: res.measMode,
      tolComa: tol.coma, nearFocus, sidesKnown: true, lang: this.o.lang, type: sc.type,
      optics: res.measMode === 'both' && m?.gamma
        ? { gamma: m.gamma, eGamma: m.eGamma, tolGamma: tol.gamma, beta: m.beta, eBeta: m.eBeta, tolBeta: tol.beta, kIso: m.kIso, eK: m.eK, kIsoModel: tol.kIso, rCorner: tol.rCorner, tolComa: tol.coma }
        : null,
      sideComaDiffTol: m?.sideComaDiffTol ?? null, sideShiftArcsec: m?.sideShiftArcsec ?? null,
    });
    return res;
  }

  // Fit the window: measurement mode, observables, estimate, screw turns
  _evaluate(asp) {
    const { sc, scope, J, G, tol } = this.model;
    const none = { measMode: null, meas: null, est: null, advice: null };
    const all = this.frames.flatMap((f) => f.samples);
    if (all.length <= 20) return none;
    const sides = new Set(this.frames.filter((f) => f.samples.length).map((f) => Math.sign(f.focus))).size;
    const sf = fitSizeField(all, scope);
    if (!sf) return none;
    const m = { T: null, eT: null, beta: null, eBeta: null, gamma: null, eGamma: null, alpha: null, alphaRatio: null, curv: null, cornerDefocus: null, comaExtra: null, comaIntra: null, sideComaDiffTol: null };
    let measMode;
    if (sides === 2) {
      const hf = fitHoleField(all, scope, { isoK: true, quad: true });
      const af = fitAstigField(all);
      if (!hf || !af) return none;
      measMode = 'both';
      m.coma = hf.c0.map((v) => v / COMA_CAL); m.eComa = comaErr(hf.ec0, hf.c0); m.eComaFit = comaErrFit(hf.ec0);
      m.kIso = hf.kIso; m.eK = hf.eK;
      m.T = sf.T; m.eT = sf.eT.map((e) => Math.max(e, 2e-5));
      m.curv = sf.curv; m.cornerDefocus = -sf.curv * tol.rCorner * tol.rCorner;
      m.beta = af.beta; m.eBeta = af.eBeta; m.gamma = af.gamma; m.eGamma = af.eGamma;
      m.alpha = af.alpha; m.alphaRatio = tol.alpha ? af.alpha / tol.alpha : null;
      // the coma of each side alone: they differ when the primary moved between the sides (mirror shift).
      // Only from MIN_SIDE_FRAMES frames per side on, as in the plugin: with one or two frames on a side
      // the seeing alone makes the sides differ by 0.8-1.1 tolerances, above the warning threshold.
      const oneSide = (sgn) => {
        const fr = this.frames.filter((f) => f.samples.length && Math.sign(f.focus) === sgn);
        const one = fr.flatMap((f) => f.samples);
        const fo = fr.length >= MIN_SIDE_FRAMES && one.length > 20 ? fitHoleFieldOneSide(one, scope, G, { minRhoRatio: Infinity, quad: true }) : null;
        return fo ? fo.d0.map((v) => v / COMA_CAL) : null;
      };
      // Not at rest: the sides are of different age then, and an unnoticed slow turn would look like a mirror shift
      if (!this.keepSides || !this.sideComa) this.sideComa = { extra: oneSide(1), intra: oneSide(-1) };
      m.comaExtra = this.sideComa.extra; m.comaIntra = this.sideComa.intra;
      if (m.comaExtra && m.comaIntra) m.sideComaDiffTol = Math.hypot(m.comaExtra[0] - m.comaIntra[0], m.comaExtra[1] - m.comaIntra[1]) / tol.coma;
    } else {
      const hf = fitHoleFieldOneSide(all, scope, G, { minRhoRatio: Infinity, quad: true });
      if (!hf) return none;
      measMode = 'single';
      m.coma = hf.d0.map((v) => v / COMA_CAL); m.eComa = comaErr(hf.ed0, hf.d0); m.eComaFit = comaErrFit(hf.ed0);
      m.kIso = hf.kIso; m.eK = hf.eK;
    }
    m.kIsoModel = tol.kIso;
    // coma-free point of a classic SCT: where the field coma cancels the coma at the centre
    m.comaFree = null; m.eComaFree = null;
    if (tol.hasComaFree && Math.abs(m.kIso) > 4 * m.eK) {
      m.comaFree = m.coma.map((c) => -c / m.kIso);
      m.eComaFree = m.eComa.map((e, i) => Math.hypot(e / m.kIso, m.comaFree[i] * m.eK / m.kIso));
    }
    m.focusMeasured = sf.focus.length ? sf.focus[sf.focus.length - 1].focus : null;
    m.sideShiftArcsec = this.sideShiftPx !== null ? this.sideShiftPx * asp : null;
    m.n = all.length;
    // the secondary from the coma alone; with a tilter (and a measured T) the camera tilt as well
    const est = estimate(J, { coma: m.coma, eComa: m.eComa, T: m.T, eT: m.eT }, { target: 'coma', tilter: this.o.target === 'tilter' && !!m.T });
    const advice = correction(sc, est.est, this.o.tightenOnly);
    turnErrors(sc, est, advice, this.o.tightenOnly);
    return { measMode, meas: m, est, advice };
  }
}
