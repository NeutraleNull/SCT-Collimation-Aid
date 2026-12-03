// Live engine for the web demo: a simulated Schmidt–Cassegrain and camera (core/render.js,
// core/turbulence.js) feeding the measurement of the N.I.N.A. plugin (session.js) and its
// automatic workflow (workflow.js). Runs in a Web Worker (worker.js) or on the main thread.
import { SCTelescope, PRESETS } from './core/optics.js';
import { Renderer, makeStarField } from './core/render.js';
import { ScreenAtmosphere } from './core/turbulence.js';
import { analyseFrame } from './core/analysis.js';
import { estimate, jacobian, screwsFromImage } from './core/solver.js';
import { RNG } from './core/random.js';
import { CollimationSession, tiltFromTurn } from './session.js';
import { Workflow } from './workflow.js';

// APS-C (3.76 um, 6248 x 4176) read out binned 3x3 for speed
export const SCOPES = {
  c8: { ...PRESETS.c8, bin: 3 },
  acf8: { ...PRESETS.acf8, bin: 3 },
  edge8: { ...PRESETS.edge8, bin: 3 },
  c11: { ...PRESETS.c11, bin: 3 },
};
// physical seeing presets (phase screens): seeing ["], ground wind [m/s], tube seeing r0 [m]
export const SEEING = {
  wind: { seeing: 2.0, wind: 3, tubeR0: Infinity },
  calm: { seeing: 2.0, wind: 0.7, tubeR0: Infinity },
  tube: { seeing: 2.0, wind: 0.7, tubeR0: 0.35 },
  good: { seeing: 1.5, wind: 3, tubeR0: Infinity },
  poor: { seeing: 3.5, wind: 5, tubeR0: Infinity },
};
// measuring distance: at f/10 and 11.3 um pixels (bin 3) +-4.5 mm gives donuts of about 20 px radius
export const DEFOCUS = 4.5;
const OVERHEAD = 1.5; // s per frame: download + focuser move
// start: the secondary this many coma tolerances off; "new misalignment" draws from START_RANGE
const START_COMA = 3, START_RANGE = [2.5, 7];
// manual workflow: usable frames per focus side before adjusting (plugin: ManualFramesPerSide)
const MANUAL_PER_SIDE = 3;
// live view in the magnifier: short exposures at the camera's native resolution (bin 1); the
// measurement frames are binned 3x for speed
const LIVE = { exp: 0.1, steps: 2, dtMs: 100, rays: 14000, min: 8, max: 16 };
const now = () => (typeof performance !== 'undefined' ? performance.now() : Date.now());
const KEYS = { secondary: 'secondaryScrews', tilter: 'tilterScrews' };
const withAngle = (scr, deg, cw) => ({ ...scr, angles: screwsFromImage(deg, cw) });
const hyp = (v) => Math.hypot(v[0], v[1]);

/**
 * A telescope to collimate: factory errors (fixed and unknown, the ranges of the study's Monte
 * Carlo: plate and secondary decentre +-0.3 mm, primary tilt +-1 mrad, lens group +-0.1 mm /
 * +-1 mrad, camera tilt +-1.5 mrad), and the secondary `comaTol` coma tolerances off. The
 * secondary is first set to zero coma (two linear steps on the exact model), then turned off in a
 * random direction.
 */
export function misalign(sc, J, tol, rng, comaTol) {
  const u = (a) => rng.uniform(-a, a);
  const mis = {
    cDecX: u(0.3), cDecY: u(0.3), pTiltX: u(1e-3), pTiltY: u(1e-3), sDecX: u(0.3), sDecY: u(0.3),
    ...(sc.lens ? { lDecX: u(0.1), lDecY: u(0.1), lTiltX: u(1e-3), lTiltY: u(1e-3) } : {}),
    sTiltX: 0, sTiltY: 0, camTiltX: u(1.5e-3), camTiltY: u(1.5e-3), camDecX: u(0.5), camDecY: u(0.5),
  };
  const secFor = (coma) => estimate(J, { coma, eComa: [1e-4, 1e-4] }).est; // secondary tilt that produces this coma
  for (let it = 0; it < 2; it++) {
    const e = secFor(new SCTelescope(sc, mis).truth({ n: 3 }).coma);
    mis.sTiltX -= e.sTiltX; mis.sTiltY -= e.sTiltY;
  }
  const a = rng.uniform(0, 2 * Math.PI), c = comaTol * tol.coma;
  const e = secFor([c * Math.cos(a) + J.ref.coma[0], c * Math.sin(a) + J.ref.coma[1]]);
  mis.sTiltX += e.sTiltX; mis.sTiltY += e.sTiltY;
  return mis;
}

export class SimEngine {
  constructor(opts = {}) {
    this.scopeKey = SCOPES[opts.scopeKey] ? opts.scopeKey : 'c8';
    this.sc = { ...SCOPES[this.scopeKey] };
    this.focusPos = opts.focus ?? DEFOCUS; // simulated focuser: mm from best focus, + = extrafocal (outwards)
    this.exp = opts.exp ?? 2;
    this.seeing = SEEING[opts.seeing] ? opts.seeing : 'wind';
    this.target = opts.target === 'tilter' ? 'tilter' : 'secondary';
    this.tightenOnly = !!opts.tightenOnly;
    // simulation only: mirror shift between the focus sides (arcsec of image shift), as when the
    // telescope focuses by moving its primary and the primary tilts on its slide
    this.mirrorShift = opts.mirrorShift ?? 0;
    this.lang = opts.lang === 'en' ? 'en' : 'de';
    // screw positions as seen in the image: angle of the first screw (0 = top, clockwise) and order
    this.screwView = { secondary: { deg: 0, cw: true }, tilter: { deg: 0, cw: true } };
    this._applyScrewView();
    // 'auto': phase 1 alternates intra/extra with the focuser, phase 2 stays at one position
    this.workflow = new Workflow(opts.workflow ?? 'auto');
    // simulation only: the real telescope differs from the model the analysis uses (e.g. { secPivot: 20 })
    this.modelError = opts.modelError ?? {};
    this.seed = opts.seed ?? 0;
    this.rng = new RNG(4242 + this.seed);
    this.frameNo = 0;
    this.turnNo = 0; // counts changes of the secondary or camera (screw turns, new misalignment) for the UI history
    this.reached = false; // the flow has reached "adjust" (plugin: _reachedAdjust)
    this.session = new CollimationSession(this.sc, {
      window: opts.window ?? 20, target: this.target, tightenOnly: this.tightenOnly, seeing: SEEING[this.seeing].seeing, lang: this.lang,
    });
    this.truth = opts.truth ? { ...opts.truth } : this._startTruth();
    this._buildOptics();
    this._buildAtmosphere();
    this.workflow.start(this.focusPos);
  }

  // reproducible start per telescope: the same misalignment every time the page opens
  _startTruth(comaTol = START_COMA, rng = new RNG(2026 + 7919 * this.seed + 31 * Object.keys(SCOPES).indexOf(this.scopeKey))) {
    const { sc, J, tol } = this.session.model;
    return misalign(sc, J, tol, rng, comaTol);
  }

  _applyScrewView() {
    for (const [m, key] of Object.entries(KEYS)) this.sc = { ...this.sc, [key]: withAngle(this.sc[key], this.screwView[m].deg, this.screwView[m].cw) };
  }

  _buildOptics(newStars = false) {
    const ref = new SCTelescope(this.sc);
    if (!this.stars || newStars) this.stars = makeStarField(ref, 17 + this.seed, { n: 90, magMin: 6.5, magMax: 11.5, minSepPx: 46 });
    // primary tilt per arcsec of image shift (for the simulated mirror shift)
    const Jp = jacobian(this.sc, {}, ['pTiltX']);
    this.tiltPerArc = 1 / (hyp(Jp.cols.pTiltX.shift) * 206265 / this.sc.F);
    this.sens = this._sensitivity();
    this._buildRenderers();
  }

  // one secondary screw: degrees per coma tolerance, and the image shift of an eighth of a turn
  _sensitivity() {
    const { J, tol } = this.session.model, s = this.sc.secondaryScrews;
    const [ax, ay] = tiltFromTurn('secondary', s, 0, 1);
    const lin = (o) => { const a = J.cols.sTiltX[o], b = J.cols.sTiltY[o]; return Math.hypot(a[0] * ax + b[0] * ay, a[1] * ax + b[1] * ay); };
    return { degPerTol: tol.coma / lin('coma'), shift45Arcmin: 45 * lin('shift') / this.sc.F * 206265 / 60, pitch: s.pitch };
  }

  _buildRenderers() {
    this.real = new SCTelescope({ ...this.sc, ...this.modelError }, this.truth); // the simulated telescope
    this.renderers = new Map(); // one per focuser position (ray traces are cached inside)
    this.liveRenderers = new Map();
    this.truthObs = this.real.truth();
    // the focuser zero is the best focus of the telescope at the sensor centre
    this.focus0 = this.truthObs.focus0;
  }

  // telescope state at a focuser position: sensor moved, and with a mirror shift the primary tilted
  // by half the shift to either side of its mean position
  _sideState(focus) {
    const st = { focus: this.focus0 + focus };
    if (this.mirrorShift > 0 && Math.abs(focus) >= 0.1) {
      const f = Math.sign(focus) * this.mirrorShift / 2 * this.tiltPerArc, phi = 0.8;
      st.pTiltX = (this.truth.pTiltX ?? 0) + f * Math.cos(phi);
      st.pTiltY = (this.truth.pTiltY ?? 0) + f * Math.sin(phi);
    }
    return st;
  }

  _renderer(focus) {
    const key = focus.toFixed(2);
    if (!this.renderers.has(key)) {
      if (this.renderers.size > 12) this.renderers.delete(this.renderers.keys().next().value);
      this.renderers.set(key, new Renderer(this.real.clone(this._sideState(focus)), { rays: 4000, raysFocus: 1500 }));
    }
    return this.renderers.get(key);
  }

  // same telescope, sensor read out at native resolution (for the magnifier)
  _liveRenderer(focus) {
    const key = focus.toFixed(2);
    if (!this.liveRenderers.has(key)) {
      if (this.liveRenderers.size > 4) this.liveRenderers.delete(this.liveRenderers.keys().next().value);
      const sc = { ...this.sc, ...this.modelError, bin: 1 };
      this.liveRenderers.set(key, new Renderer(new SCTelescope(sc, { ...this.truth, ...this._sideState(focus) }), { rays: LIVE.rays, raysFocus: 1500 }));
    }
    return this.liveRenderers.get(key);
  }

  _buildAtmosphere() {
    const p = SEEING[this.seeing];
    this.atm = new ScreenAtmosphere({
      seeing: p.seeing, expTime: this.exp, tubeR0: p.tubeR0, steps: Math.round(Math.min(32, Math.max(10, 8 * this.exp))),
      layers: [{ h: 0, frac: 0.6, v: p.wind, dir: 0.4, delta: 0.02, fine: true }, { h: 8000, frac: 0.4, v: 20, dir: 1.9, delta: 0.04 }],
    }, 99 + this.frameNo + 7919 * this.seed);
  }

  reset(withStability = false) { this.session.reset(withStability); this.workflow.turned(); }

  /** Imaging tolerances (core/solver.js tolerances(), 2" design seeing). */
  tolerance() { return this.session.model.tol; }

  // a new measurement from the start: window, shake protection and the automatic workflow (phase 1)
  _restartMeasurement() {
    this.workflow.restart();
    this.reset(true);
    this.reached = false;
    this.lastAdvice = null;
  }

  set(cfg) {
    let optics = false, atmo = false;
    if (cfg.seeing && cfg.seeing !== this.seeing && SEEING[cfg.seeing]) { this.seeing = cfg.seeing; this.session.o.seeing = SEEING[cfg.seeing].seeing; atmo = true; }
    if (cfg.exp && cfg.exp !== this.exp) { this.exp = cfg.exp; atmo = true; }
    if (cfg.scopeKey && cfg.scopeKey !== this.scopeKey && SCOPES[cfg.scopeKey]) {
      this.scopeKey = cfg.scopeKey;
      this.sc = { ...SCOPES[cfg.scopeKey] };
      this._applyScrewView();
      this.session.setScope(this.sc); // new model: window and shake protection start over
      this.truth = this._startTruth(); // another telescope: its own factory errors and start
      this.turnNo++;
      optics = true;
      this._restartMeasurement();
    }
    // focuser: absolute position or relative move; earlier frames stay valid (the model knows R per donut)
    if (cfg.focus !== undefined) this.focusPos = Math.round(cfg.focus * 100) / 100;
    if (cfg.focusMove) this.focusPos = Math.round((this.focusPos + cfg.focusMove) * 100) / 100;
    if (cfg.defocusMM) {
      this.focusPos = Math.round((this.focusPos < 0 ? -1 : 1) * cfg.defocusMM * 100) / 100;
      // automatic workflow: a new distance means a new measurement (phase 1 again)
      if (this.workflow.mode === 'auto') { this.workflow.setDistance(cfg.defocusMM, this.focusPos); this.reset(); }
    }
    if (cfg.target && cfg.target !== this.target) { this.target = cfg.target === 'tilter' ? 'tilter' : 'secondary'; this.session.o.target = this.target; }
    if (cfg.tightenOnly !== undefined && !!cfg.tightenOnly !== this.tightenOnly) { this.tightenOnly = !!cfg.tightenOnly; this.session.o.tightenOnly = this.tightenOnly; this.lastAdvice = null; }
    if (cfg.lang) { this.lang = cfg.lang === 'en' ? 'en' : 'de'; this.session.o.lang = this.lang; }
    if (cfg.workflow && cfg.workflow !== this.workflow.mode) { this.workflow.setMode(cfg.workflow, this.focusPos); this.reset(); this.reached = false; }
    if (cfg.remeasure) this._restartMeasurement();
    for (const m of Object.keys(KEYS)) {
      const v = cfg[m + 'Screws'];
      if (!v) continue;
      const cur = this.screwView[m];
      const deg = Number.isFinite(+v.deg) ? +v.deg : cur.deg, cw = v.cw ?? cur.cw;
      if (deg === cur.deg && cw === cur.cw) continue;
      this.screwView[m] = { deg, cw };
      this.sc = { ...this.sc, [KEYS[m]]: withAngle(this.sc[KEYS[m]], deg, cw) };
      this.session.setScrews(this.sc);
      this.lastAdvice = null; // screw labels and turns refer to the old positions
    }
    if (cfg.mirrorShift !== undefined && +cfg.mirrorShift !== this.mirrorShift) {
      this.mirrorShift = Math.max(0, +cfg.mirrorShift || 0);
      this.renderers = new Map(); this.liveRenderers = new Map();
      this.reset(true);
    }
    // simulator changes (not a hand on the telescope): restart without the shake protection
    if (cfg.truth) { this.truth = { ...this.truth, ...cfg.truth }; this.turnNo++; this._buildRenderers(); this.reset(true); }
    if (cfg.randomize) {
      this.truth = this._startTruth(this.rng.uniform(START_RANGE[0], START_RANGE[1]), this.rng);
      this.turnNo++;
      this._buildRenderers();
      this._restartMeasurement();
    }
    if (atmo) { this._buildAtmosphere(); this.reset(); }
    if (optics) this._buildOptics(true);
    if (cfg.resetMeasurement) { this.reset(true); this.reached = false; }
    // "turned" (plugin button): a small turn or a tilter turn does not move the star field enough for
    // the shake protection; the user restarts the measurement window
    if (cfg.turned) this.reset('refs');
  }

  // Turn one screw by `deg` degrees (positive = tighten, clockwise: the secondary moves towards the
  // sky at that screw, the tilter pushes the camera away). The hand on the telescope shakes the
  // image; the measurement is NOT reset here: like with a real telescope, the shake protection has
  // to notice the moved field by itself.
  turnScrew(part, idx, deg, kick = true) {
    const scr = this.sc[KEYS[part]];
    if (!scr || !Number.isFinite(deg)) return;
    const [ax, ay] = tiltFromTurn(part, scr, idx, deg);
    const k = part === 'secondary' ? ['sTiltX', 'sTiltY'] : ['camTiltX', 'camTiltY'];
    this.truth[k[0]] = (this.truth[k[0]] ?? 0) + ax; this.truth[k[1]] = (this.truth[k[1]] ?? 0) + ay;
    this.turnNo++;
    this._buildRenderers();
    if (kick) this.atm.kick();
  }

  // Apply the current recommendation, with a human error of `err` (fraction)
  applyAdvice(err = 0.2) {
    const adv = this.lastAdvice;
    if (!adv) return;
    for (const m of Object.keys(KEYS)) (adv[m] ?? []).forEach((s, i) => this.turnScrew(m, i, s.deg * (1 + err * this.rng.gauss()), false));
    this.atm.kick({ dur: adv.tilter ? 5 : 3.5 });
  }

  // Step bar and banner of the plugin panel (CollimationVM.UpdateFlow) from the latest result.
  // step 2 measure, 3 adjust, 4 confirm (1 "prepare" is behind us: the demo is always running);
  // kind: 'act' (your turn), 'wait' (hands off), 'done'.
  _flow(res, focus) {
    const auto = this.workflow.mode === 'auto', wf = this.workflow, m = res.meas, tol = res.tol;
    const comaOk = !!m && hyp(m.coma) <= tol.coma;
    const tiltOk = !!m?.T && hyp(m.T) <= tol.T;
    const a = this.session.count(1), b = this.session.count(-1), cur = focus < 0 ? -1 : 1;
    const nCur = cur > 0 ? a : b, nOther = cur > 0 ? b : a;
    let step, kind, hint, vars = {}, done = false, progress = null;
    const manualMeasuring = !auto && !this.reached && Math.min(a, b) < MANUAL_PER_SIDE;
    if (auto && wf.failure) {
      step = 2; kind = 'act'; hint = wf.failure === 'shake' ? 'phFailShake' : 'phFailDonuts';
    } else if (auto && wf.phase === 'measure') {
      step = 2; kind = 'wait'; hint = 'hintMeasureAuto';
      progress = wf.progress && wf.progress.total ? wf.progress.done / wf.progress.total : 0;
    } else if (manualMeasuring) {
      step = 2;
      progress = (Math.min(a, MANUAL_PER_SIDE) + Math.min(b, MANUAL_PER_SIDE)) / (2 * MANUAL_PER_SIDE);
      if (nCur >= MANUAL_PER_SIDE && nOther === 0) { kind = 'act'; hint = 'hintSwitchFocuser'; vars = { mm: -cur * Math.max(Math.abs(focus), 0.5) }; } else {
        kind = 'wait'; hint = nOther > 0 ? 'hintMeasureSecond' : 'hintMeasureFirst';
        vars = { d: Math.min(nCur, MANUAL_PER_SIDE), n: MANUAL_PER_SIDE };
      }
    } else if (!m && !this.reached) {
      step = 2; kind = 'wait'; hint = auto ? 'hintMeasureAuto' : 'hintMeasureManual';
    } else {
      this.reached = true;
      // the secondary only takes out the coma; the tilt needs a tilter (and both sides), else it is information
      const ok = comaOk && (tiltOk || this.target !== 'tilter');
      if (!res.stability.accept || !m) { step = 3; kind = 'wait'; hint = 'hintSettling'; } else if (!ok) { step = 3; kind = 'act'; hint = 'hintAdjust'; } else if (res.measMode === 'single') {
        // one side gives the coma; the other side confirms it (and gives the tilt)
        step = 4; kind = auto ? 'wait' : 'act'; hint = auto ? 'hintConfirmAuto' : 'hintConfirmManual'; vars = { mm: -focus };
      } else { step = 4; done = true; kind = 'done'; hint = 'hintDone'; vars = { tilt: tiltOk ? 'ok' : m.T ? 'info' : '' }; }
    }
    return { step, kind, hint, vars, done, progress };
  }

  step() {
    const t0 = now();
    const cycleMs = this._lastStep ? t0 - this._lastStep : 1000;
    this._lastStep = t0;
    const focus = this.focusPos = this.workflow.nextFocus(this.session, this.focusPos);
    const r = this._renderer(focus);
    this.atm.next(this.exp + OVERHEAD);
    // scintillation averages to ~2 % in 2 s: left out of the measurement frames for speed
    const fr = r.render(this.stars, this.atm, { seed: 1000 + this.frameNo, expTime: this.exp, focusMode: Math.abs(focus) < 0.1, scintillation: false });
    const an = analyseFrame(fr);
    const res = this.session.addFrame(an, { id: this.frameNo, focus, exp: this.exp, pixMM: r.scope.pixMM, time: this.atm.t });
    this.workflow.update(this.session, res, focus);
    this.session.keepSides = this.workflow.keepSides;
    this.frameNo++;
    const { measMode, meas, est, advice, nearFocus, stability: stab, tol } = res;
    if (advice) this.lastAdvice = advice;
    const flow = this._flow(res, focus);
    // downsampled preview
    const F = Math.max(1, Math.ceil(fr.W / 760));
    const pw = Math.floor(fr.W / F), ph = Math.floor(fr.H / F);
    const prev = new Float32Array(pw * ph);
    for (let y = 0; y < ph; y++) for (let x = 0; x < pw; x++) {
      let s = 0;
      for (let j = 0; j < F; j++) for (let i = 0; i < F; i++) s += fr.data[(y * F + j) * fr.W + x * F + i];
      prev[y * pw + x] = s / (F * F);
    }
    const sorted = Array.from(prev.filter((_, i) => i % 7 === 0)).sort((a, b) => a - b);
    const lo = sorted[Math.floor(sorted.length * 0.4)], hi = sorted[Math.floor(sorted.length * 0.998)];
    const img = new Uint8ClampedArray(pw * ph);
    for (let i = 0; i < pw * ph; i++) img[i] = 255 * Math.pow(Math.max(0, Math.min(1, (prev[i] - lo) / (hi - lo))), 0.6);
    // magnifier stamps: donuts closest to the centre and the four corners
    // keys: c = centre, tl/tr/bl/br = corners (the UI translates them)
    const targets = [[0.5, 0.5, 'c'], [0.15, 0.17, 'tl'], [0.85, 0.17, 'tr'], [0.15, 0.83, 'bl'], [0.85, 0.83, 'br']];
    const S = 76, used = new Set();
    const stamps = targets.map(([tx, ty, name]) => {
      let best = null, bd = Infinity;
      for (const d of an.items) {
        if (used.has(d)) continue;
        const dd = Math.hypot(d.outer.cx - tx * fr.W, d.outer.cy - ty * fr.H);
        if (dd < bd) { bd = dd; best = d; }
      }
      if (!best) return null;
      used.add(best);
      const x0 = Math.round(best.outer.cx - S / 2), y0 = Math.round(best.outer.cy - S / 2);
      const buf = new Float32Array(S * S);
      for (let y = 0; y < S; y++) for (let x = 0; x < S; x++) {
        const X = x0 + x, Y = y0 + y;
        buf[y * S + x] = X >= 0 && Y >= 0 && X < fr.W && Y < fr.H ? fr.data[Y * fr.W + X] : 0;
      }
      const srt = Array.from(buf).sort((a, b) => a - b);
      const lo2 = srt[Math.floor(S * S * 0.1)], hi2 = srt[Math.floor(S * S * 0.995)];
      const data = new Uint8ClampedArray(S * S);
      for (let i = 0; i < S * S; i++) data[i] = 255 * Math.max(0, Math.min(1, (buf[i] - lo2) / (hi2 - lo2)));
      return {
        name, fx: best.outer.cx / fr.W, fy: best.outer.cy / fr.H, S, x0, y0, data, ox: best.outer.cx - x0, oy: best.outer.cy - y0, R: best.outer.R,
        e2: best.outer.m2 ? best.outer.e2 : [0, 0], ix: best.inner.cx - x0, iy: best.inner.cy - y0, r: best.inner.R,
      };
    }).filter(Boolean);
    const donuts = an.items.map((d) => ({
      x: d.outer.cx / F, y: d.outer.cy / F, R: d.outer.R / F, ix: d.inner.cx / F, iy: d.inner.cy / F, r: d.inner.R / F,
      e2: d.outer.m2 ? [d.outer.e2[0] / F, d.outer.e2[1] / F] : null,
    }));
    const live = nearFocus || !stamps.length ? null : this._live(focus, stamps, fr, cycleMs);
    const t = this.truthObs, mis = this.truth;
    return {
      frameNo: this.frameNo, turnNo: this.turnNo, focus, pairs: res.windowFrames, nDonuts: an.items.length, measMode,
      preview: { w: pw, h: ph, data: img, scale: F, W: fr.W, H: fr.H, pixMM: r.scope.pixMM },
      donuts, stamps, meas, est, advice, target: this.target, flow, sens: this.sens,
      live,
      stability: { state: stab.state, settled: stab.settled, needed: stab.needed, shiftArcsec: stab.shiftArcsec, reason: stab.reason, reset: stab.reset, accept: stab.accept },
      workflow: this.workflow.state(),
      tips: res.tips,
      settings: {
        scopeKey: this.scopeKey, focus, exp: this.exp, seeing: this.seeing, N: this.sc.F / this.sc.D, bin: this.sc.bin,
        pixelUm: this.sc.pixel * this.sc.bin, lang: this.lang, screwView: JSON.parse(JSON.stringify(this.screwView)), target: this.target,
        tightenOnly: this.tightenOnly, mirrorShift: this.mirrorShift,
      },
      truth: {
        coma: t.coma, comaFree: tol.hasComaFree ? t.comaFree : null, T: t.T, beta: t.beta, gamma: t.gamma, kIso: t.kIso,
        mis: { ...mis }, mirrorShift: this.mirrorShift,
      },
      sc: { type: this.sc.type, secondaryScrews: this.sc.secondaryScrews, tilterScrews: this.sc.tilterScrews, D: this.sc.D, F: this.sc.F, obstruction: this.real.obstruction },
      tol: {
        coma: tol.coma, comaArcsec: tol.comaArcsec, comaFree: tol.comaFree, hasComaFree: tol.hasComaFree, T: tol.T, beta: tol.beta, gamma: tol.gamma,
        blur: tol.blur, rCorner: tol.rCorner, seeing: tol.seeing, holePerCs: tol.holePerCs, kIso: tol.kIso,
      },
    };
  }

  // Live view for the magnifier: a series of short exposures (LIVE.exp) at native resolution
  // around each magnifier star, covering the same field as its 2 s stamp. They show what the
  // camera's live view would show: the donuts dance and boil, and they shake when touched.
  _live(focus, stamps, fr, cycleMs) {
    const lr = this._liveRenderer(focus), z = this.sc.bin;
    const n = Math.max(LIVE.min, Math.min(LIVE.max, Math.round(cycleMs / LIVE.dtMs)));
    const S = stamps[0].S * z, WL = lr.scope.width, HL = lr.scope.height;
    // brighter than a real 0.1 s exposure (about the 2 s frame's level per pixel): the eye should
    // judge the motion, not the photon noise
    const fluxScale = 0.75 * this.exp / LIVE.exp * z * z;
    const windows = Array.from({ length: n }, (_, k) => this.atm.window(this.atm.t + k * LIVE.dtMs / 1000, LIVE.exp, LIVE.steps));
    const out = stamps.map((st, si) => {
      const x0 = Math.round((st.x0 - fr.W / 2) * z + WL / 2), y0 = Math.round((st.y0 - fr.H / 2) * z + HL / 2);
      const raw = windows.map((w, k) => lr.renderWindow(this.stars, w, { x0, y0, w: S, h: S }, { seed: 7 + 131 * this.frameNo + 17 * k + si, expTime: LIVE.exp, fluxScale, convolve: false, fastNoise: true }).data);
      // one stretch for the whole series, so brightness changes stay visible
      const smp = [];
      for (const d of raw) for (let i = 0; i < d.length; i += 11) smp.push(d[i]);
      smp.sort((a, b) => a - b);
      const lo = smp[Math.floor(smp.length * 0.1)], hi = smp[Math.floor(smp.length * 0.998)];
      const k = 255 / Math.max(1, hi - lo);
      const frames = raw.map((d) => { const u = new Uint8ClampedArray(S * S); for (let i = 0; i < S * S; i++) u[i] = (d[i] - lo) * k; return u; });
      return { key: st.name, frames };
    });
    return { S, zoom: z, dtMs: LIVE.dtMs, expMs: LIVE.exp * 1000, stamps: out };
  }
}
