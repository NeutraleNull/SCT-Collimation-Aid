// Does the shake protection tolerate a field that wanders slowly (unguided mount, poor polar alignment, periodic
// error), and does it still see a turned secondary screw? Synthetic star positions, no rendering: only the monitor
// (demo/stability.js, the JS port of the plugin's StabilityMonitor.cs) is tested. After the Newton aid's study of the
// same name, with the SCT's numbers: C8 at 2032 mm, APS-C binned 2x2 (0.76"/px); a secondary screw moves the field by
// 6.5" per degree (experiments/screw_shift.mjs: 3.9-10.3" on the presets). Per scenario 10 minutes of frames (2 s
// exposure + 1.5 s overhead, or 6.5 + 1.5 s with cadence=8), five seeds. Counts dropped frames ("disturbed" /
// "settling") and restarts of the measurement window.
// Automatic workflow: the focus alternates every frame (the monitor compares only frames of the same focus, so its
// reference is 2 frames old); manual: every frame on the same side.
// Assumptions: image motion from seeing 0.5" rms per frame, centroid noise 0.15 px, smear (stats.edgeSmear) =
// 0.1 + 0.15 |N(0,1)| px for a steady frame (rendered SCT frames: 0.1-0.5 px) + 0.4 x motion during the exposure (px).
// A slowly turned screw moves the field smoothly and hardly broadens the rims, so its motion is not added to the smear.
// SCT cases: focusing with the primary (the image sits S apart on the two focus sides, and each refocus puts the
// primary back with a scatter; each side is always approached from the same direction), and mirror flop (the primary
// tips when the tube's altitude changes: a slow creep, or a sudden step).
// "Turned" button: press = {t, mode: 'restart' (keeps the learnt drift as the start value and learns it anew) | 'reset'
// (forgets it)}; counted are the frames dropped in the 60 s after the press (droppedAfterPressPct). A quick small turn
// (touch) is pressed when its wobble is over.
// Usage: node experiments/drift_stability.mjs [monitor=demo/stability.js] [cadence=3.5] [accel=0.0245 (maxDriftAccel, "/s^2)]
//        [hand=2: wobble (") of the hand while it turns a screw slowly; 0 = none] [seeds=5]
import { RNG } from '../core/random.js';

const ARGS = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const { StabilityMonitor } = await import(new URL(ARGS.monitor ? `file://${ARGS.monitor.startsWith('/') ? '' : process.cwd() + '/'}${ARGS.monitor}` : '../demo/stability.js', import.meta.url));
const ASP = 206265 * 0.00752 / 2032; // "/px: 3.76 um pixels, binning 2, 2032 mm
const W = 3124, H = 2088, DT = +(ARGS.cadence ?? 3.5), EXP = DT - 1.5, MIN = 10, DEG = 6.5; // " per degree of a screw
const HAND = +(ARGS.hand ?? 0), SEEDS = +(ARGS.seeds ?? 5);
const smooth = (u) => (u <= 0 ? 0 : u >= 1 ? 1 : u * u * (3 - 2 * u));
function run({ drift = 0, peAmp = 0, pePeriod = 288, auto = true, touch = null, ramp = null, mirror = null, flop = null, press = null, seed = 1 }) {
  const rng = new RNG(seed);
  const stars = Array.from({ length: 40 }, () => ({ x: 100 + rng.uniform() * (W - 200), y: 100 + rng.uniform() * (H - 200), w: 1 + rng.uniform() * 9 }));
  const mon = new StabilityMonitor(ARGS.accel ? { maxDriftAccel: +ARGS.accel } : {});
  // field offset (arcsec) at time t: linear drift along a fixed direction + sinusoidal periodic error in RA
  const pos = (t) => [drift * t * 0.8 + peAmp * Math.sin(2 * Math.PI * t / pePeriod), drift * t * 0.6];
  const rampAt = (t) => (ramp ? ramp.offset * smooth((t - ramp.t) / ramp.dur) : 0); // slowly turned screw, along -y
  // mirror flop: the primary creeps (arcsec per s) or steps by an offset at a time
  const flopAt = (t) => (flop ? (flop.rate ?? 0) * t + (flop.step && t >= flop.t ? flop.step * smooth((t - flop.t) / 0.5) : 0) : 0);
  let dropped = 0, resets = 0, frames = 0, rampSeen = false, flopSeen = false, pressed = false, afterPress = 0, droppedAfterPress = 0;
  for (let t = 0; t < MIN * 60; t += DT) {
    frames++;
    const focus = auto ? (frames % 2 ? 4 : -4) : 4;
    let [ox, oy] = pos(t + EXP / 2);
    const [ax, ay] = pos(t), [bx, by] = pos(t + EXP);
    let motion = Math.hypot(bx - ax, by - ay) / ASP; // px during the exposure
    if (ramp && t + EXP > ramp.t && t < ramp.t + ramp.dur) motion += HAND / ASP; // the hand on the knob shakes the tube
    if (touch && t >= touch.t && t < touch.t + 2 * DT && !touch.gentle) motion += 8 / ASP; // wobble after touching
    if (touch && t >= touch.t) ox += touch.offset; // pointing changed by the touch, or a turned screw
    oy -= rampAt(t + EXP / 2);
    ox += flopAt(t + EXP / 2);
    // primary focusing: +-S/2 between the sides, a new scatter at every refocus (auto: every frame)
    if (mirror) ox += Math.sign(focus) * mirror.shift / 2 + (auto || frames === 1 ? rng.gauss() * mirror.scatter : 0);
    ox += rng.gauss() * 0.5; oy += rng.gauss() * 0.5; // seeing: common image motion
    const points = stars.map((s) => ({ x: s.x + ox / ASP + rng.gauss() * 0.15, y: s.y + oy / ASP + rng.gauss() * 0.15, w: s.w }));
    const smear = 0.1 + 0.15 * Math.abs(rng.gauss()) + 0.4 * motion;
    if (press && !pressed && t >= press.t) { pressed = true; if (press.mode === 'reset') mon.reset(); else mon.restart(); }
    const r = mon.update({ focus, points, smear, arcsecPerPx: ASP, time: t });
    if (pressed && t < press.t + 60) { afterPress++; if (!r.accept) droppedAfterPress++; }
    if (!r.accept) dropped++;
    if (r.reset) resets++;
    if (ramp && t >= ramp.t && t <= ramp.t + ramp.dur + 8 * DT && r.reset) rampSeen = true; // restart during the turn or soon after
    if (flop?.step && t >= flop.t && t <= flop.t + 8 * DT && r.reset) flopSeen = true;
  }
  return { frames, dropped, resets, rampSeen, flopSeen, afterPress, droppedAfterPress };
}
const rows = [];
const scen = [
  ...[0, 0.1, 0.3, 0.5, 0.75, 1.0].map((d) => ({ name: `Drift ${d}"/s`, drift: d })),
  { name: 'PE ±20" / 288 s (+0.1"/s)', drift: 0.1, peAmp: 20, pePeriod: 288 },
  { name: 'PE ±20" / 200 s', peAmp: 20, pePeriod: 200 },
  { name: 'PE ±20" / 120 s', peAmp: 20, pePeriod: 120 },
  { name: 'touched, wobble, offset 0"', touch: { t: 200, offset: 0 } },
  { name: 'touched, wobble, offset 4"', touch: { t: 200, offset: 4 } },
  { name: 'touched, wobble, offset 10"', touch: { t: 200, offset: 10 } },
  // a turned secondary screw: 6.5" per degree on the C8; expected: exactly one restart
  { name: 'drift 0.5"/s + secondary 2° (13")', drift: 0.5, touch: { t: 200, offset: 2 * DEG } },
  { name: 'drift 0.5"/s + secondary 1° gently (6.5")', drift: 0.5, touch: { t: 200, offset: DEG, gentle: true } },
  { name: 'PE ±20"/288 s + secondary 2° (13")', drift: 0.1, peAmp: 20, pePeriod: 288, touch: { t: 200, offset: 2 * DEG } },
  // a screw turned slowly and evenly, without wobble: expected exactly one restart (the secondary moved)
  { name: 'secondary 3° slowly: 20" in 40 s', ramp: { t: 200, dur: 40, offset: 3 * DEG } },
  { name: 'secondary 5° slowly: 33" in 60 s', ramp: { t: 200, dur: 60, offset: 5 * DEG } },
  { name: 'drift 0.5"/s + secondary 3° slowly', drift: 0.5, ramp: { t: 200, dur: 40, offset: 3 * DEG } },
  { name: 'PE ±20"/288 s + secondary 5° slowly', drift: 0.1, peAmp: 20, pePeriod: 288, ramp: { t: 200, dur: 60, offset: 5 * DEG } },
  // SCT: focusing with the primary, mirror flop
  ...[0.5, 1, 2].map((sc) => ({ name: `primary focus, 60" between the sides, scatter ${sc}" rms`, mirror: { shift: 60, scatter: sc } })),
  { name: 'primary focus 60" (scatter 1") + drift 0.5"/s', drift: 0.5, mirror: { shift: 60, scatter: 1 } },
  { name: 'mirror flop: creep 0.05"/s', flop: { rate: 0.05 } },
  { name: 'mirror flop: step 15" at 200 s', flop: { t: 200, step: 15 } },
  // "Turned": after a slow turn that was learnt as drift (pressed one frame after the turn), and with a real drift
  ...['restart', 'reset'].flatMap((mode) => [
    { name: `slow 3° (40 s), then "Turned" (${mode})`, ramp: { t: 200, dur: 40, offset: 3 * DEG }, press: { t: 244, mode } },
    { name: `slow 5° (60 s), then "Turned" (${mode})`, ramp: { t: 200, dur: 60, offset: 5 * DEG }, press: { t: 264, mode } },
    { name: `drift 0.5"/s, "Turned" (${mode})`, drift: 0.5, press: { t: 200, mode } },
    { name: `drift 0.75"/s, "Turned" (${mode})`, drift: 0.75, press: { t: 200, mode } },
    { name: `PE ±20"/288 s, "Turned" (${mode})`, drift: 0.1, peAmp: 20, pePeriod: 288, press: { t: 200, mode } },
    { name: `drift 0.5"/s + slow 3°, then "Turned" (${mode})`, drift: 0.5, ramp: { t: 200, dur: 40, offset: 3 * DEG }, press: { t: 244, mode } },
    // a small quick turn (below the jump threshold or just above it), pressed when the wobble is over
    { name: `secondary 0.5° (3.3"), then "Turned" (${mode})`, touch: { t: 200, offset: 0.5 * DEG }, press: { t: 200 + 2 * DT, mode } },
    { name: `drift 0.5"/s + secondary 0.5°, then "Turned" (${mode})`, drift: 0.5, touch: { t: 200, offset: 0.5 * DEG }, press: { t: 200 + 2 * DT, mode } },
    { name: `drift 0.75"/s + secondary 1°, then "Turned" (${mode})`, drift: 0.75, touch: { t: 200, offset: DEG }, press: { t: 200 + 2 * DT, mode } },
    { name: `PE ±20"/288 s + secondary 1°, then "Turned" (${mode})`, drift: 0.1, peAmp: 20, pePeriod: 288, touch: { t: 200, offset: DEG }, press: { t: 200 + 2 * DT, mode } },
  ]),
];
for (const s of scen) for (const auto of [true, false]) {
  if (s.mirror && !auto) continue; // the sides alternate only in the automatic workflow
  let d = 0, r = 0, f = 0, seen = 0, fseen = 0, ap = 0, dap = 0;
  for (let seed = 1; seed <= SEEDS; seed++) { const x = run({ ...s, auto, seed }); d += x.dropped; r += x.resets; f += x.frames; seen += x.rampSeen ? 1 : 0; fseen += x.flopSeen ? 1 : 0; ap += x.afterPress; dap += x.droppedAfterPress; }
  rows.push({ scenario: s.name, workflow: auto ? 'auto' : 'manual', droppedPct: +(100 * d / f).toFixed(1), restartsPer10min: +(r / SEEDS).toFixed(1),
    ...(s.ramp ? { seen: `${seen}/${SEEDS}` } : s.flop?.step ? { seen: `${fseen}/${SEEDS}` } : {}),
    ...(s.press ? { droppedAfterPressPct: +(100 * dap / ap).toFixed(1) } : {}) });
}
if (ARGS.json) console.log(JSON.stringify(rows)); else console.table(rows);
