// Shake protection for the web demo: JS port of the plugin's StabilityMonitor.cs (SCT version).
// Touching the telescope (turning a screw, a gust of wind) shakes the image for a few seconds;
// frames taken meanwhile have smeared donuts and would falsify the measurement. A turned screw
// also moves the whole field (on an SCT 1/8 turn throws the star 4-8' across the field), so a
// field jump between two steady phases means "the secondary was moved": the measurement window
// must restart, because the older frames describe the old state.
//
// The monitor compares each frame with the previous frame taken at the same focuser position
// (intra- and extrafocal donut centres differ, so sides are not compared; a reference that is
// several frames old allows for tracking drift):
//   moving   (field shifted by more than steadyArcsec, or rims smeared in a common direction)
//                                                                         -> 'disturbed', dropped
//   steady after a disturbance                                           -> 'settling', dropped
//   `settleFrames` steady frames in a row                                -> 'stable', used again;
//     if the field now sits more than jumpArcsec away from where it was before the disturbance,
//     `reset` is set and the caller restarts the measurement window.
// Differences from the RC version: the smear margin is also given in arcsec (an SCT at f/10
// samples finely, where 2" seeing alone smears steady frames by 0.15-0.7 px), and the first frame
// at a new focus is judged against the smear baseline of the other focus positions.

export const STABILITY_DEFAULTS = {
  steadyArcsec: 3.0,  // field shift between consecutive frames that still counts as steady
  jumpArcsec: 6.0,    // shift vs. the last steady frame that means "mirror moved" -> restart
  smearPx: 0.3,       // smeared if this much above the steady baseline (px) ...
  smearArcsec: 0.45,  // ... or this much in arcsec, whichever is larger ...
  smearFactor: 2,     // ... and more than this multiple of it
  settleFrames: 2,    // steady frames needed after a disturbance before frames count again
  driftArcsec: 0.5,   // allowance per frame of age of the reference (unguided tracking drift)
  minMatches: 5,      // stars needed to measure a field shift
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

  reset() {
    this.last = new Map();    // focus key -> {points, n} of the latest frame at that focus
    this.anchor = new Map();  // focus key -> {points, n} of the latest frame that was used
    this.base = new Map();    // focus key -> smear values of recent steady frames
    this.raw = [];            // smear of the last frames, accepted or not
    this.n = 0;               // frame counter
    this.settled = this.o.settleFrames;
    this.disturbed = false;
    this.jump = false;
  }

  /** frame: {focus (mm), points (framePoints), smear (px, stats.edgeSmear), arcsecPerPx}
   *  -> {state, settled, needed, shiftArcsec, reason, reset, accept} */
  update(frame) {
    const o = this.o, key = frame.focus.toFixed(2), asp = frame.arcsecPerPx, n = ++this.n;
    const tolPx = Math.max(1.5, 1.2 * o.steadyArcsec / asp);
    const toArc = (s) => (s ? Math.hypot(s.dx, s.dy) * asp : null);
    const drift = (ref) => o.driftArcsec * Math.max(0, n - ref.n - 1);
    const prevRef = this.last.get(key), prev = prevRef?.points;
    const sPrev = prev ? fieldShift(prev, frame.points, { tolPx: tolPx + drift(prevRef) / asp, minMatches: o.minMatches, maxPoints: o.maxPoints }) : null;
    const shiftArcsec = toArc(sPrev);
    // smear baseline of steady frames at this focus (median of the last 6); the first frame at a
    // new focus is judged against the other focus positions (the seeing smears both sides alike)
    const bl = this.base.get(key);
    // before any frame was accepted there is no baseline: the smear of the last frames is taken (a smear that stays
    // the same is the telescope's own, e.g. a strongly comatic field, not a shake), as in the plugin
    let base = bl && bl.length ? median(bl) : this.base.size ? median([...this.base.values()].flat()) : this.raw.length ? median(this.raw) : 0.05;
    if (!Number.isFinite(base)) base = 0.05;
    if (Number.isFinite(frame.smear)) { this.raw.push(frame.smear); if (this.raw.length > 3) this.raw.shift(); }
    const margin = Math.max(o.smearPx, o.smearArcsec / asp);
    const smear = Number.isFinite(frame.smear) && frame.smear > base + margin && frame.smear > o.smearFactor * base;
    // no consistent shift although both frames have stars: the field changed completely
    const lost = !!prev && !sPrev && prev.length >= o.minMatches && frame.points.length >= o.minMatches;
    const moving = smear || lost || (shiftArcsec !== null && shiftArcsec > o.steadyArcsec + drift(prevRef));
    this.last.set(key, { points: frame.points, n });
    let state, accept = false, reset = false, reason = null;
    if (moving) {
      state = 'disturbed'; reason = smear ? 'smear' : 'shift';
      this.disturbed = true; this.settled = 0;
    } else if (this.disturbed) {
      this.settled++;
      // compare with where the field was before the disturbance (same focus)
      const anc = this.anchor.get(key);
      if (anc) {
        const sA = fieldShift(anc.points, frame.points, { tolPx: Math.max(tolPx, 3) + drift(anc) / asp, minMatches: o.minMatches, maxPoints: o.maxPoints });
        if (!sA || toArc(sA) > o.jumpArcsec + drift(anc)) this.jump = true;
      }
      if (this.settled >= o.settleFrames) {
        state = 'stable'; accept = true; reset = this.jump;
        this.disturbed = false; this.jump = false;
        if (reset) {
          // every older reference shows the field before the mirror moved
          this.anchor.clear(); this.base.clear(); this.last.clear(); this.last.set(key, { points: frame.points, n });
        }
      } else state = 'settling';
    } else {
      state = 'stable'; accept = true;
    }
    if (accept) {
      this.anchor.set(key, { points: frame.points, n });
      if (Number.isFinite(frame.smear)) { const b = this.base.get(key) ?? []; b.push(frame.smear); if (b.length > 6) b.shift(); this.base.set(key, b); }
    }
    return { state, settled: Math.min(this.settled, o.settleFrames), needed: o.settleFrames, shiftArcsec, reason, reset, accept };
  }
}
