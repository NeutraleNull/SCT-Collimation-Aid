// How far does the star field move when a secondary screw is turned, and how much does that change the coma?
// Exact ray trace, per screw and 1 deg of turn (only that screw moves, the others stay), for every preset with its
// screw pitch (Celestron M3 x 0.5, Meade 0.794 mm assumed). Field shift: image of the on-axis star (arcsec on the sky,
// px at 3.76 um / binning 2). The shake protection restarts the measurement window at a shift of more than 6"
// (JumpArcsec) and drops a frame at more than 3" (SteadyArcsec) against the previous frame of the same focus.
// Usage: node experiments/screw_shift.mjs
import { SCTelescope, PRESETS } from '../core/optics.js';
import { tiltFromScrew, tolerances } from '../core/solver.js';

const APSC = { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 };
const rows = [];
for (const [key, p] of Object.entries(PRESETS)) {
  const sc = { ...p, ...APSC }, scr = sc.secondaryScrews, tol = tolerances(sc, 2);
  const ref = new SCTelescope(sc, {}), q0 = ref.imageOf([0, 0, 1]), c0 = ref.truth().coma;
  let shift = 0, coma = 0;
  for (let i = 0; i < 3; i++) {
    const [ax, ay] = tiltFromScrew(scr, i, 1, 1); // 1 deg, tightening = towards the sky
    const t = new SCTelescope(sc, { sTiltX: ax, sTiltY: ay }), q = t.imageOf([0, 0, 1]), c = t.truth().coma;
    shift += Math.hypot(q[0] - q0[0], q[1] - q0[1]) / 3; coma += Math.hypot(c[0] - c0[0], c[1] - c0[1]) / 3;
  }
  const arc = shift / sc.F * 206265;
  rows.push({ scope: key, pitch: scr.pitch, radius: scr.radius, shiftArcsecPerDeg: +arc.toFixed(1), shiftPxPerDeg: +(shift / (sc.pixel * sc.bin * 1e-3)).toFixed(1),
    comaTolPerDeg: +(coma / tol.coma).toFixed(2), degForJump6: +(6 / arc).toFixed(2), degPerComaTol: +(tol.coma / coma).toFixed(1), arcsecPerComaTol: +(arc * tol.coma / coma).toFixed(0) });
}
console.table(rows);
