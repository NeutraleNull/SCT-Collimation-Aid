// Shake protection for the web demo: JS port of the plugin's StabilityMonitor.cs (SCT version), which follows the
// Newton aid's core/stability.js with its drift tracking in seconds (2026-11-30). Touching the telescope (turning a
// screw, a gust of wind) shakes the image for a few seconds; frames taken meanwhile have smeared donuts and would
// falsify the measurement. A turned screw also moves the whole field (on an SCT a secondary screw turned by 1 deg shifts
// it by 4-10"), so a field jump between two steady phases means "the secondary was moved": the measurement window must
// restart, because the older frames describe the old state.
//
// The monitor compares each frame with the previous frame taken at the same focuser position
// (intra- and extrafocal donut centres differ by several arcsec, so sides are not compared).
// The field may wander slowly (unguided tracking, polar alignment error, periodic error of the
// mount): its velocity (arcsec per second) is learnt from the recent frames (median), and every
// comparison is made against where the field should be by now, not where it was. A turned screw is a
// sudden jump (4-10" per degree of a secondary screw), a drifting mount a smooth motion (well below 1" per second). Once the
// drift is established it may change only slowly: a mount accelerates slowly, a slowly turned screw does
// not. The drift itself, its limits and the prediction are per second (the frame interval in N.I.N.A. is 3.5-8 s);
// the seeing jitter and the field jump of a turned screw do not depend on it and stay per comparison or frame:
//   moving   (field shifted by more than steadyArcsec, or rims smeared in a common direction)
//                                                                         -> 'disturbed', dropped
//   steady after a disturbance                                           -> 'settling', dropped
//   `settleFrames` steady frames in a row                                -> 'stable', used again;
//     if the field now sits more than jumpArcsec away from where it was before the disturbance,
//     `reset` is set and the caller restarts the measurement window.
// SCT additions: the smear margin is also given in arcsec (an SCT at f/10 samples finely, where 2" seeing alone smears
// steady frames by 0.15-0.7 px); the first frame at a new focus is judged against the smear baseline of the other focus
// positions; before any frame was accepted, the smear of the last frames is the baseline (a strongly comatic field
// broadens all rims to one side; a fixed guess rejected such a field for ever); restart() for "Turned" keeps the smear
// baseline (the Newton aid clears it).

export const STABILITY_DEFAULTS = {
  // field shift between consecutive frames that still counts as steady. Common image motion of
  // 2 s frames in 2" seeing plus mount jitter: ~1" (up to ~2"); unguided tracking adds a little
  steadyArcsec: 3.0,
  // shift vs. the last steady frame that means "mirror moved" -> restart. A secondary screw turned by 1 deg shifts the
  // field by 4-10" (M3 x 0.5 screws, 6"-14" SCT), about a third of a coma tolerance; smaller turns: the "Turned" button
  jumpArcsec: 6.0,
  // smear: field-wide common direction of rim broadening (analyseFrame stats.edgeSmear, px).
  // Steady frames: ~0.05 px; one 2 s frame while the telescope is touched (8" wobble): ~0.7 px
  smearPx: 0.3,       // smeared if this much above the steady baseline (px) ...
  smearArcsec: 0.45,  // ... or this much in arcsec, whichever is larger ...
  smearFactor: 2,     // ... and more than this multiple of it
  settleFrames: 2,    // steady frames needed after a disturbance before frames count again
  // allowance per frame of age of the reference beyond one frame, for what the learnt velocity does not explain. It
  // stays per frame: the velocity error comes from the seeing jitter of the samples, so the prediction error grows
  // with the number of frames, not with the seconds (per second it would also raise the jump threshold at long frame
  // intervals: at 8 s per frame a 0.75 deg turn went unnoticed in 4 of 5 synthetic runs)
  driftArcsec: 0.5,
  // largest field velocity taken as drift (arcsec per second; 3" per frame at 3.5 s): a faster motion is not a mount
  maxDriftArcsecPerS: 3 / 3.5,
  // a focus position that was left for more frames than this: its references are compared along the field motion measured
  // meanwhile on the other side, not along the present velocity (the automatic workflow rests on one side for a while)
  staleFrames: 6,
  driftFrames: 5,     // recent frames whose shifts give the velocity (median: one jump or wobble does not count)
  // largest change of the learnt drift once it is established, as an acceleration of the field (arcsec/s^2; the first
  // driftFrames updates after reset() are free: a mount drifting from the start must be learnt at once). A mount
  // accelerates the field slowly: periodic error +-20" over 288 s by up to 0.0095"/s^2, polar-alignment drift not at
  // all. A screw turned slowly (a few degrees over 40-60 s) does ~10x faster (5 deg of the primary in 60 s: 0.09"/s^2);
  // without the limit it is learnt as drift within three frames and no restart follows (0.3" per frame per frame at
  // 3.5 s per frame)
  maxDriftAccel: 0.3 / 3.5 ** 2,
  // frame interval the per-comparison thresholds (steadyArcsec, jumpArcsec) were set for, and assumed when the frames
  // carry no time (frame.time), s
  frameSeconds: 3.5,
  minMatches: 5,      // stars needed to measure a field shift; a frame with fewer is never used as a reference
  maxPoints: 25,      // brightest donuts used for matching
};

// Field shift between two lists of star positions [{x, y, w}] (px): the displacement that most
// star pairs agree on (vote over all pairs; robust to large jumps, missing and extra stars).
// Returns {dx, dy, n, frac} or null if no consistent shift was found.
export function fieldShift(prev, cur, opts = {}) {
  const o = { tolPx: 2.5, minMatches: STABILITY_DEFAULTS.minMatches, maxPoints: STABILITY_DEFAULTS.maxPoints, ...opts };
  const top = (a) => [...a].sort((p, q) => (q.w ?? 0) - (p.w ?? 0)).slice(0, o.maxPoints);
  const A = top(prev), B = top(cur);
  if (A.length < o.minMatches || B.length < o.minMatches) return null;
  const d = [];
  for (const a of A) for (const b of B) d.push([b.x - a.x, b.y - a.y]);
  const t2 = o.tolPx * o.tolPx;
  let best = -1, bi = -1;
  for (let i = 0; i < d.length; i++) {
    let n = 0;
    for (let j = 0; j < d.length; j++) { const ex = d[j][0] - d[i][0], ey = d[j][1] - d[i][1]; if (ex * ex + ey * ey < t2) n++; }
    if (n > best) { best = n; bi = i; }
  }
  // refine: mean of the supporting displacements
  let sx = 0, sy = 0, n = 0;
  for (const v of d) { const ex = v[0] - d[bi][0], ey = v[1] - d[bi][1]; if (ex * ex + ey * ey < t2) { sx += v[0]; sy += v[1]; n++; } }
  const frac = n / Math.min(A.length, B.length);
  if (n < o.minMatches || frac < 0.4) return null;
  return { dx: sx / n, dy: sy / n, n, frac };
}

/** Star positions for fieldShift() from analyseFrame() items (rim centres, weight ring level x R^2). */
export function framePoints(an) {
  return an.items.map((d) => ({ x: d.outer.cx, y: d.outer.cy, w: (d.ringLevel ?? 1) * d.outer.R * d.outer.R }));
}

const median = (v) => { const a = v.filter(Number.isFinite).sort((x, y) => x - y); return a.length ? a[a.length >> 1] : NaN; };

export class StabilityMonitor {
  constructor(opts = {}) {
    this.o = { ...STABILITY_DEFAULTS, ...opts };
    this.reset();
  }

  /** The user turned a screw ("Turned"): as after a detected jump, every reference shows the field before, so the
   *  references go. The mount's drift goes on: the learnt drift stays as the start value of the prediction and is learnt
   *  anew from the next frames, without the acceleration limit (as after reset()), so a slow turn that was taken for
   *  drift is forgotten after three frames (as in the Newton aid). The smear baseline stays (the telescope's own; without
   *  it the first frame was judged against 0.05 px and dropped). reset() forgets everything (a new measurement). */
  restart() {
    this.last.clear(); this.anchor.clear();
    this.settled = this.o.settleFrames; this.disturbed = false; this.jump = false;
    this.velSamples = []; this.velCount = 0;
  }

  reset() {
    this.last = new Map();    // focus key -> {points, n, t, path, blind} of the latest frame at that focus
    this.anchor = new Map();  // focus key -> {points, n, t, path, blind} of the latest frame that was used
    this.n = 0;               // frame counter
    this.base = new Map();    // focus key -> smear values of recent steady frames
    this.raw = [];            // smear of the last frames, accepted or not
    this.settled = this.o.settleFrames;
    this.disturbed = false;
    this.jump = false;
    this.velSamples = [];     // field velocity (arcsec/s) of recent unsmeared frames: shift / time since the reference
    this.vel = [0, 0];        // field drift (arcsec/s): median of velSamples, rate-limited
    this.velCount = 0;        // drift updates since reset() or restart()
    this.velT = 0;            // time of the last drift update (s)
    this.times = [];          // times of the recent frames (s): the frame interval
    this.now = 0;             // time of the current frame (s)
    this.path = [0, 0];       // way of the field so far (arcsec): measured from frame to frame where possible, else velocity
    this.blind = 0;           // frame steps of the path that were not measured (other focus, disturbed)
    this.seen = new Map();    // focus key -> number of its latest frame
    this.back = new Map();    // focus key -> number of its first frame after it was left for a while
  }

  /** Frame interval (s): median of the recent intervals; frameSeconds while there are none. */
  _frameInterval() {
    const t = this.times, d = [];
    for (let i = 1; i < t.length; i++) d.push(t[i] - t[i - 1]);
    if (!d.length) return this.o.frameSeconds;
    d.sort((p, q) => p - q);
    return Math.max(1e-3, d[d.length >> 1]);
  }

  /** Drift = component-wise median of the recent velocity samples (at least 3; with fewer the drift stays: zero after
   *  reset(), the learnt one after restart()), limited to maxDriftArcsecPerS: a mount drifts smoothly, while a turned
   *  screw or a touch gives single outliers that the median ignores.
   *  After the first driftFrames updates it may change by at most maxDriftAccel x (time since the last update). */
  _updateVelocity(T) {
    const s = this.velSamples, prev = this.vel;
    if (s.length >= 3) {
      const med = (a) => { const v = [...a].sort((p, q) => p - q); return v[v.length >> 1]; };
      const v = [med(s.map((p) => p[0])), med(s.map((p) => p[1]))], L = Math.hypot(v[0], v[1]), max = this.o.maxDriftArcsecPerS;
      this.vel = L > max ? [v[0] * max / L, v[1] * max / L] : v;
    }
    if (++this.velCount > this.o.driftFrames) {
      const a = this.o.maxDriftAccel * Math.max(T, this.now - this.velT), d = [this.vel[0] - prev[0], this.vel[1] - prev[1]], L = Math.hypot(d[0], d[1]);
      if (L > a) this.vel = [prev[0] + d[0] * a / L, prev[1] + d[1] * a / L];
    }
    this.velT = this.now;
  }

  /** frame: {focus (mm), points (framePoints), smear (px, stats.edgeSmear), arcsecPerPx, time (s, optional: start of
   *  the exposure on any steady clock; without it the frames are taken as frameSeconds apart)}
   *  -> {state, settled, needed, shiftArcsec, reason, reset, accept} */
  update(frame) {
    const o = this.o, key = frame.focus.toFixed(2), asp = frame.arcsecPerPx, n = ++this.n;
    const before = this.now, now = this.now = Number.isFinite(frame.time) ? frame.time : n * o.frameSeconds;
    this.times.push(now);
    if (this.times.length > 6) this.times.shift();
    const T = this._frameInterval();
    const tolPx = Math.max(1.5, 1.2 * o.steadyArcsec / asp);
    const toArc = (s) => (s ? Math.hypot(s.dx, s.dy) * asp : null);
    // references from before this position was left for a while: the way of the field was measured on the other side
    if (n - (this.seen.get(key) ?? n) > o.staleFrames) this.back.set(key, n);
    const stale = (ref) => ref.n < (this.back.get(key) ?? 0);
    const drift = (ref) => o.driftArcsec * Math.max(0, stale(ref) ? this.blind - ref.blind : n - ref.n - 1);
    const dt = n > 1 ? now - before : 0;
    // shift expected since the reference (arcsec): along the measured way, or along the velocity
    const expected = (ref, i) => (stale(ref) ? this.path[i] - ref.path[i] + this.vel[i] * dt : this.vel[i] * (now - ref.t));
    const residual = (s, ref) => Math.hypot(s.dx * asp - expected(ref, 0), s.dy * asp - expected(ref, 1));
    // while the drift is not established the residual is the raw shift: at longer frame intervals than frameSeconds a
    // drift up to maxDriftArcsecPerS moves the field further per frame, so that much more may be learnt
    const learning = (ref) => (this.velCount < o.driftFrames ? o.maxDriftArcsecPerS * Math.max(0, now - ref.t - (n - ref.n) * o.frameSeconds) : 0);
    // after restart() the prediction uses the drift learnt before the press until three new samples are in. It may be
    // wrong (a slow turn taken for drift, or a periodic error that went on meanwhile), so a shift that fits no drift at
    // all fits too; otherwise its samples would never be learnt and every frame dropped. After reset() the drift is
    // zero until then: both are the same
    const fit = (s, ref) => (this.velSamples.length < 3 ? Math.min(residual(s, ref), Math.hypot(s.dx * asp, s.dy * asp)) : residual(s, ref));
    const prevRef = this.last.get(key), prev = prevRef?.points;
    const sPrev = prev ? fieldShift(prev, frame.points, { tolPx: tolPx + drift(prevRef) / asp, minMatches: o.minMatches }) : null;
    const shiftArcsec = toArc(sPrev);
    // smear baseline of steady frames at this focus (median of the last 6); the first frame at a new focus is judged
    // against the other focus positions (the seeing smears both sides alike); before any frame was accepted, the smear
    // of the last frames (a smear that stays the same is the telescope's own, not a shake), as in the plugin
    const bl = this.base.get(key);
    let base = bl && bl.length ? median(bl) : this.base.size ? median([...this.base.values()].flat()) : this.raw.length ? median(this.raw) : 0.05;
    if (!Number.isFinite(base)) base = 0.05;
    if (Number.isFinite(frame.smear)) { this.raw.push(frame.smear); if (this.raw.length > 3) this.raw.shift(); }
    const margin = Math.max(o.smearPx, o.smearArcsec / asp);
    const smear = Number.isFinite(frame.smear) && frame.smear > base + margin && frame.smear > o.smearFactor * base;
    // learn the drift from this frame's shift, then judge the frame against it. Not from smeared frames, and not from
    // a jump (a turned screw): only shifts within the jump threshold of the current prediction can be drift
    // (an old reference says nothing about the present velocity)
    if (sPrev && !smear && !stale(prevRef) && fit(sPrev, prevRef) <= o.jumpArcsec + drift(prevRef) + learning(prevRef)) {
      const age = Math.max(1e-3, now - prevRef.t);
      this.velSamples.push([sPrev.dx * asp / age, sPrev.dy * asp / age]);
      if (this.velSamples.length > o.driftFrames) this.velSamples.shift();
      this._updateVelocity(T);
    }
    // no consistent shift although both frames have stars: the field changed completely
    const lost = !!prev && !sPrev && prev.length >= o.minMatches && frame.points.length >= o.minMatches;
    const moving = smear || lost || (sPrev !== null && fit(sPrev, prevRef) > o.steadyArcsec + drift(prevRef));
    // a frame with too few stars (cloud) cannot be compared with: the older reference stays
    const enoughStars = frame.points.length >= o.minMatches;
    // the way of the field: only what calm frames show (a turned screw must stay visible as a jump)
    if (sPrev && prevRef.n === n - 1 && !moving && !this.disturbed) this.path = [this.path[0] + sPrev.dx * asp, this.path[1] + sPrev.dy * asp];
    else { this.path = [this.path[0] + this.vel[0] * dt, this.path[1] + this.vel[1] * dt]; this.blind++; }
    this.seen.set(key, n);
    const here = { points: frame.points, n, t: now, path: this.path, blind: this.blind };
    if (enoughStars) this.last.set(key, here);
    let state, accept = false, reset = false, reason = null;
    if (moving) {
      state = 'disturbed'; reason = smear ? 'smear' : 'shift';
      this.disturbed = true; this.settled = 0;
    } else if (this.disturbed) {
      this.settled++;
      // compare with where the field was before the disturbance (same focus)
      const anc = this.anchor.get(key);
      if (anc) {
        const sA = fieldShift(anc.points, frame.points, { tolPx: Math.max(tolPx, 3) + drift(anc) / asp, minMatches: o.minMatches });
        if (!sA || fit(sA, anc) > o.jumpArcsec + drift(anc)) this.jump = true;
      }
      if (this.settled >= o.settleFrames) {
        state = 'stable'; accept = true; reset = this.jump;
        this.disturbed = false; this.jump = false;
        if (reset) {
          // every older reference shows the field before the mirror moved (the mount's drift goes on)
          this.anchor.clear(); this.base.clear(); this.last.clear();
          if (enoughStars) this.last.set(key, here);
        }
      } else state = 'settling';
    } else {
      state = 'stable'; accept = true;
    }
    if (accept) {
      if (enoughStars) this.anchor.set(key, here);
      if (Number.isFinite(frame.smear)) { const b = this.base.get(key) ?? []; b.push(frame.smear); if (b.length > 6) b.shift(); this.base.set(key, b); }
    }
    return { state, settled: Math.min(this.settled, o.settleFrames), needed: o.settleFrames, shiftArcsec, reason, reset, accept,
      driftArcsecPerFrame: Math.hypot(this.vel[0], this.vel[1]) * T };
  }
}
