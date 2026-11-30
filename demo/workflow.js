// Automatic measuring workflow (drives the focuser): JS port of the plugin's CollimationWorkflow.cs.
//
//   Phase 1 'measure': the focuser alternates between +d and -d and integrates until the coma and
//     the focal-plane tilt are known to `precision` x their tolerance (seeing averages out with
//     ~1/sqrt(time); the scale error of a large coma does not, so it is left out here), with at
//     least minPerSide and at most maxPerSide usable frames per side. The maximum counts the frames
//     of phase 1, not the (sliding) measurement window.
//   Phase 2 'adjust': the focuser stays on the side the user started on while the secondary screws
//     are being turned (one side gives the coma directly: the holder shadow hardly moves). Once the
//     telescope has been calm for calmFrames frames (the user is not touching it), the other side
//     is taken in again ('refining'): the tilt and the astigmatism need both sides. Any
//     disturbance sends the focuser back to the home side.
//   'manual': the user moves the focuser; the workflow does nothing.
// The workflow only decides; the caller moves the focuser and clears the session window on a
// (re)start.

export const WORKFLOW_DEFAULTS = {
  minPerSide: 4,   // usable frames per side before phase 1 may end
  maxPerSide: 12,  // ...and after which it ends in any case (about 80 s at 2 s exposures)
  precision: 0.25, // phase 1 ends when |eComa| and |eT| are below this fraction of the tolerance
  calmFrames: 3,   // calm frames in phase 2 before the other side is taken in again
};

export class Workflow {
  constructor(mode = 'auto', opts = {}) {
    this.o = { ...WORKFLOW_DEFAULTS, ...opts };
    this.mode = mode === 'manual' ? 'manual' : 'auto';
    this.start(2);
  }

  /** (Re)start phase 1 around the focuser position `focusNow` (mm from focus): distance
   *  = |focusNow| (at least 0.5 mm), home side = its sign. The caller clears the window. */
  start(focusNow) {
    this.phase = this.mode === 'auto' ? 'measure' : null;
    this.dist = Math.max(0.5, Math.abs(Number.isFinite(focusNow) ? focusNow : 0));
    this.home = focusNow < 0 ? -1 : 1; // phase 2 stays on the side the user started on
    this.calm = 0;
    this.refining = false;
    this.progress = null;
    this.last = 0; // side of the last frame (0 = none yet)
    this.seenPlus = 0; this.seenMinus = 0; // usable frames per side since the start of phase 1
  }

  /** "Measure again": phase 1 at the same distance, same home side. */
  restart() { this.start(this.home * this.dist); }

  setMode(mode, focusNow) { this.mode = mode === 'manual' ? 'manual' : 'auto'; this.start(focusNow); }

  /** New measuring distance (assistant action): phase 1 again on the side of `focusNow`. */
  setDistance(d, focusNow) { this.start((focusNow < 0 ? -1 : 1) * d); }

  /** Focuser position for the next frame; `focusNow` unchanged in manual mode. */
  nextFocus(session, focusNow) {
    if (this.mode !== 'auto') return focusNow;
    const at = (sgn) => Math.round(sgn * this.dist * 100) / 100;
    if (this.phase === 'adjust' && !this.refining) return at(this.home);
    // both sides: the one with fewer usable frames; on a tie the other side than last time
    const a = session.count(1), b = session.count(-1);
    return at(a === b ? -(this.last || -this.home) : a < b ? 1 : -1);
  }

  /** Update after a frame. res: CollimationSession.addFrame() result; focus: that frame's position. */
  update(session, res, focus) {
    if (this.mode !== 'auto') return;
    this.last = focus < 0 ? -1 : 1;
    const o = this.o;
    if (this.phase === 'measure') {
      // usable frames of phase 1 per side (the window may hold fewer: it slides)
      if (res.stability?.accept !== false && (!res.stats || res.stats.used > 0)) { if (focus < 0) this.seenMinus++; else this.seenPlus++; }
      const a = session.count(1), b = session.count(-1), n = a + b, seen = this.seenPlus + this.seenMinus;
      const m = res.meas, tol = res.tol;
      const e = (v) => (v ? Math.hypot(v[0], v[1]) : Infinity);
      // frames still needed: errors fall with 1/sqrt(n). Statistical errors only (fit and seeing
      // floor; the scale error of a large coma does not fall with time)
      const f = res.measMode === 'both' && m && tol
        ? Math.max(1, (e(m.eComaFit ?? m.eComa) / (o.precision * tol.coma)) ** 2, (e(m.eT) / (o.precision * tol.T)) ** 2)
        : Infinity;
      const need = n * f;
      const total = Math.min(2 * o.maxPerSide, Math.max(2 * o.minPerSide, Number.isNaN(need) ? 0 : Math.ceil(need)));
      this.progress = { done: Math.min(seen, total), total };
      const enough = Math.min(a, b) >= o.minPerSide && res.measMode === 'both';
      if (enough && (f <= 1 || Math.min(this.seenPlus, this.seenMinus) >= o.maxPerSide)) { this.phase = 'adjust'; this.progress = null; this.calm = 0; }
      return;
    }
    // phase 2: count calm frames; touching the telescope ends the excursions to the other side
    if (res.stability.state === 'stable' && !res.stability.reset) this.calm++;
    else this.calm = 0;
    this.refining = this.calm >= o.calmFrames;
  }

  state() {
    return { mode: this.mode, phase: this.phase, progress: this.progress, refining: this.refining, distance: this.dist, home: this.home };
  }
}
