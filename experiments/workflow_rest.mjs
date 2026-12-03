// The automatic workflow after phase 1, rendered (demo engine: the plugin's workflow, session and shake protection in
// JS): how often does the focuser change sides while nobody touches the telescope, and what does resting on one side
// cost in accuracy? Compared with another engine (engine=path/to/demo/engine.js, e.g. of an older version).
//   calm      nobody touches the telescope for `frames` frames after phase 1
//   shift60   the same, focusing moves the primary: the image sits 60" apart on the two sides
//   small     a screw is turned by 0.5 deg after 60 frames, with a hand on the tube (below the jump threshold)
//   slow      a screw is turned by 3 deg in 12 frames after 60 frames, so gently that no frame shows it
// Errors against the ray-traced truth, in tolerances; `stale`: frames after the turn until the coma is within 0.5 tol for good.
// Usage: node experiments/workflow_rest.mjs scope=c8 scen=calm,shift60,small,slow seeds=3 [frames=120] [engine=...]
const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const { SimEngine } = await import(A.engine ? `file://${A.engine}` : '../demo/engine.js');
const scope = A.scope ?? 'c8', seeds = +(A.seeds ?? 3), frames = +(A.frames ?? 120);
const hyp = (v) => Math.hypot(v[0], v[1]), d = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const mean = (v) => v.reduce((s, x) => s + x, 0) / v.length;
for (const scen of (A.scen ?? 'calm,shift60,small,slow').split(',')) for (let seed = 1; seed <= seeds; seed++) {
  const e = new SimEngine({ scopeKey: scope, seed, lang: 'en', seeing: 'wind', mirrorShift: scen === 'shift60' ? 60 : 0 });
  e._live = () => null; // the magnifier's live view is not needed
  // near collimation, as after the first turns: coma 0.5 tolerances
  e.truth = e._startTruth(0.5); e._buildOptics();
  let p1 = 0;
  while (e.workflow.phase === 'measure' && p1 < 60) { e.step(); p1++; }
  let moves = 0, dropped = 0, resets = 0, last = e.focusPos, mirrorTips = 0, lastBad = -1;
  const eC = [], eT = [];
  for (let k = 0; k < frames; k++) {
    if (scen === 'small' && k === 60) e.turnScrew('secondary', 1, 0.5);
    if (scen === 'slow' && k >= 60 && k < 72) e.turnScrew('secondary', 1, 0.25, false);
    const r = e.step();
    if (r.focus !== last) moves++;
    last = r.focus;
    if (!r.stability.accept) dropped++;
    if (r.stability.reset) resets++;
    if (r.tips.some((t) => t.id === 'optics.mirrorShift')) mirrorTips++;
    if (r.meas) {
      const c = d(r.meas.coma, r.truth.coma) / r.tol.coma;
      if (k >= 20) { eC.push(c); if (r.meas.T) eT.push(d(r.meas.T, r.truth.T) / r.tol.T); }
      if (k >= 60 && c > 0.5) lastBad = k;
    }
  }
  console.log(JSON.stringify({ scope, scen, seed, p1, moves: +(100 * moves / frames).toFixed(1), dropped, resets, mirrorTips,
    eC: +mean(eC).toFixed(3), eCmax: +Math.max(...eC).toFixed(2), eT: +mean(eT).toFixed(3), eTmax: +Math.max(...eT).toFixed(2),
    stale: lastBad < 0 ? 0 : lastBad - 59 }));
}
