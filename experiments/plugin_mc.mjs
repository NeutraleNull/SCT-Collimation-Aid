// End-to-end Monte Carlo of the N.I.N.A. plugin's measurement core: the JS simulator renders the frames, the C#
// CollimationSession (nina/tools/CollimationSCT.SimRunner, the code the plugin runs) measures them and gives the
// screw advice, and the advice is turned on the simulated telescope as a user would turn it. Then the next round.
// What the plugin does not get from the simulator: the truth, the camera rotation (random per trial) and the screw
// positions; those it gets as the user would enter them, from the hand test (traced: a hand in front of the
// aperture at a screw shadows the intrafocal donuts in the direction the plugin is told).
// Build the runner first: dotnet build -c Release nina/tools/CollimationSCT.SimRunner
// Usage: node experiments/plugin_mc.mjs scope=c8 trials=4 seed=1 >> results/plugin/c8.jsonl
//   plan=both (alternating +-defocus, default) | plus | minus (one side)
//   rounds=2 (measure, turn, measure, turn), frames=16 per round, defocus=3, exp=2, seeing=2, wind=3
//   autodefocus=1 (default): in the first round the defocus follows the assistant, as the plugin's automatic workflow
//     does (at most twice, when it differs by more than 20 %; the window starts again); 0 = fixed defocus
//   reversed=1: the focuser is the other way round (the plugin is told extrafocal when it is intrafocal)
//   nofocuser=1: manual defocus without a focuser (the plugin does not know the side; one side, random)
//   focus=primary shift=S: focusing moves the primary, the mirror sits S arcsec of image shift apart on the sides
//   tilter=1: a camera tilter, the plugin's target is the tilter (both screws sets are turned)
//   tightenOnly=1: turn mode "tighten only"
//   turnErr=0.05 (relative) and turnErrDeg=0.3: how exactly the user turns a screw (rms)
// One JSON line per trial and round; summarise with plugin_summary.mjs.
import { spawn } from 'node:child_process';
import { SCTelescope, PRESETS } from '../core/optics.js';
import { Renderer, makeStarField } from '../core/render.js';
import { ScreenAtmosphere } from '../core/turbulence.js';
import { jacobian, estimate, screwsFromImage, tiltFromScrew } from '../core/solver.js';
import { RNG } from '../core/random.js';
import { toCs } from './lib/cs.mjs';

const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const key = A.scope ?? 'c8';
const trials = +(A.trials ?? 4), seed = +(A.seed ?? 1), rounds = +(A.rounds ?? 2), nFrames = +(A.frames ?? 16);
const defocus0 = +(A.defocus ?? 3), exp = +(A.exp ?? 2), overhead = 1.5, autoDefocus = !!+(A.autodefocus ?? 1);
const plan = A.nofocuser ? 'one' : (A.plan ?? 'both');
const reversed = !!+(A.reversed ?? 0), noFocuser = !!+(A.nofocuser ?? 0), withTilter = !!+(A.tilter ?? 0), tightenOnly = !!+(A.tightenOnly ?? 0);
const focusMode = A.focus ?? 'locked', shift = +(A.shift ?? 0);
const turnErr = +(A.turnErr ?? 0.05), turnErrDeg = +(A.turnErrDeg ?? 0.3);
const APSC = { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 };
const TILTER = { radius: 32, pitch: 0.5, labels: ['I', 'II', 'III'] };
const runnerDll = new URL('../nina/tools/CollimationSCT.SimRunner/bin/Release/net8.0/CollimationSCT.SimRunner.dll', import.meta.url).pathname;

// ---- the C# runner: length-prefixed JSON messages (+ raw uint16 pixels), one JSON line back per message ----
const child = spawn('dotnet', [runnerDll], { stdio: ['pipe', 'pipe', 'inherit'], env: { ...process.env, DOTNET_PROCESSOR_COUNT: '1', DOTNET_gcServer: '0', DOTNET_TieredPGO: '0' } });
let buf = '';
const waiting = [];
child.stdout.on('data', (d) => {
  buf += d;
  let i;
  while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); waiting.shift()(JSON.parse(line)); }
});
function send(msg, pixels = null) {
  const j = Buffer.from(JSON.stringify(msg));
  const h = Buffer.alloc(4); h.writeInt32LE(j.length, 0);
  child.stdin.write(h); child.stdin.write(j);
  if (pixels) child.stdin.write(pixels);
  return new Promise((res, rej) => waiting.push((r) => (r.ok === false && r.error ? rej(new Error(r.error)) : res(r))));
}
const toU16 = (fr) => {
  const b = Buffer.alloc(fr.W * fr.H * 2);
  for (let k = 0; k < fr.W * fr.H; k++) b.writeUInt16LE(Math.max(0, Math.min(65535, Math.round(fr.data[k]))), 2 * k);
  return b;
};

const hyp = (v) => Math.hypot(v[0], v[1]);
const d2 = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const r4 = (v) => (v == null ? null : Array.isArray(v) ? v.map((x) => +x.toPrecision(4)) : +v.toPrecision(4));
const wrap = (deg) => ((deg % 360) + 360) % 360;

/** Hand test: image angle (deg from the top of the image, clockwise) of the shadow of a hand in front of the
 * aperture at azimuth phi (tube frame), in an intrafocal donut on the axis. */
function handAngle(tel, phi, focus0, defocus) {
  const t = tel.clone({ focus: focus0 - defocus });
  const a = 0.9 * tel.sc.D / 2, c = [0, 0, 0, 0], p = [0, 0, 0, 0];
  t.tracePupil(0, 0, [0, 0, 1], 0, c);
  t.tracePupil(a * Math.cos(phi), a * Math.sin(phi), [0, 0, 1], 0, p);
  return wrap(Math.atan2(p[0] - c[0], p[1] - c[1]) * 180 / Math.PI);
}
/** Plate tilt (tube frame) from turns at three screws on a circle (azimuths in the tube frame), positive = the
 * screw moves the plate towards +z (the sky). Least squares through dz = ax y - ay x + piston. */
function tiltFromTurns(radius, pitch, azDeg, degs, sign) {
  let ax = 0, ay = 0;
  const scr = { radius, pitch, angles: azDeg };
  degs.forEach((d, i) => { const [x, y] = tiltFromScrew(scr, i, d, sign); ax += x; ay += y; });
  return [ax, ay];
}

const rng = new RNG(seed * 7919 + 101);
const u = (a) => rng.uniform(-a, a);
const gauss = () => rng.gauss();

for (let trial = 0; trial < trials; trial++) {
  const camRot = rng.uniform(0, 360);
  const sc = { ...PRESETS[key], ...APSC, camRot };
  const scDesign = { ...PRESETS[key], ...APSC, camRot: 0 };
  // physical screws: screw 1 at a random azimuth, the order either way round (tube frame, seen from the sky)
  const phi0 = rng.uniform(0, 360), dir = rng.next() < 0.5 ? 1 : -1;
  const az = [0, 1, 2].map((k) => wrap(phi0 + dir * 120 * k));
  const ss = sc.secondaryScrews;
  // the tilter is fixed to the camera: its screws as they appear in the image
  const tilt0 = rng.uniform(0, 360);
  const tilterImage = { ...TILTER, angles: screwsFromImage(tilt0, true) };
  // factory errors and the state to collimate (as in budget_mc.mjs)
  const mis = {
    cDecX: u(0.3), cDecY: u(0.3), pTiltX: u(1e-3), pTiltY: u(1e-3), sDecX: u(0.3), sDecY: u(0.3),
    ...(sc.lens ? { lDecX: u(0.1), lDecY: u(0.1), lTiltX: u(1e-3), lTiltY: u(1e-3) } : {}),
    sTiltX: u(0.6e-3), sTiltY: u(0.6e-3), camTiltX: u(1.5e-3), camTiltY: u(1.5e-3), camDecX: u(0.5), camDecY: u(0.5),
  };
  const start = new SCTelescope(sc, mis);
  const Jsec = jacobian(sc, {}, ['sTiltX', 'sTiltY']);
  const t0 = start.truth();
  // hand test: what the user enters
  const hand = az.map((a) => handAngle(start, a * Math.PI / 180, t0.focus0, defocus0));
  let defocus = defocus0, defocusChanges = 0;
  const cw = wrap(hand[1] - hand[0]) < 180;
  // the hand test against the geometry: screw 1's azimuth in the sensor frame vs the one the plugin is given (deg)
  const handCheck = ((wrap(az[0] - camRot) - screwsFromImage(hand[0], cw)[0]) % 360 + 540) % 360 - 180;
  const csScope = toCs({ ...scDesign, secondaryScrews: { ...ss, angles: screwsFromImage(hand[0], cw) }, tilterScrews: withTilter ? tilterImage : null });
  const init = await send({ cmd: 'init', scope: csScope, session: { target: withTilter ? 'tilter' : 'secondary', turnMode: tightenOnly ? 'TightenOnly' : 'Balanced', tightenTowardsSky: true, sidesKnown: !noFocuser, seeing: 2.5, designSeeing: 2, window: 20 } });
  const tol = { coma: init.tolComa, T: init.tolT, beta: init.tolBeta };
  // a mirror shift between the sides: primary tilt per arcsec of image shift
  const Jp = focusMode === 'primary' ? jacobian(sc, {}, ['pTiltX']) : null;
  const tiltPerArc = Jp ? 1 / (hyp(Jp.cols.pTiltX.shift) * 206265 / sc.F) : 0;
  const phiShift = rng.uniform(0, 2 * Math.PI);
  const oneSide = noFocuser ? (rng.next() < 0.5 ? 1 : -1) : plan === 'minus' ? -1 : 1;
  const atm = new ScreenAtmosphere({
    seeing: +(A.seeing ?? 2), expTime: exp, steps: Math.round(Math.min(40, Math.max(12, 12 * exp))),
    layers: [{ h: 0, frac: 0.6, v: +(A.wind ?? 3), dir: 0.4, delta: 0.02, fine: true }, { h: 8000, frac: 0.4, v: 20, dir: 1.9, delta: 0.04 }],
  }, seed * 1000 + trial);

  for (let round = 0; round < rounds; round++) {
    const tel = new SCTelescope(sc, mis);
    const truth = tel.truth();
    const stateOf = (s) => {
      const f = focusMode === 'primary' && plan === 'both' ? s * shift / 2 * tiltPerArc : 0;
      const st = { ...mis, pTiltX: mis.pTiltX + f * Math.cos(phiShift), pTiltY: mis.pTiltY + f * Math.sin(phiShift) };
      if (focusMode === 'primary') return { ...st, focus: truth.focus0, pZ: new SCTelescope(sc, { ...st, focus: truth.focus0 }).primaryForDefocus(s * defocus) };
      return { ...st, focus: truth.focus0 + s * defocus };
    };
    // the star field: the user picks one with stars that do not overlap at the defocus used
    const starsFor = (d) => makeStarField(tel, seed * 100 + trial * 10 + round, { n: 90, magMin: 6.5, magMax: 11.5, minSepPx: 2 * d / (2 * sc.F / sc.D) / tel.pixMM + 12 });
    let stars = starsFor(defocus);
    const rend = new Map();
    await send({ cmd: 'reset' });
    let donuts = 0, rendered = 0;
    for (let i = 0; i < nFrames; i++) {
      const s = plan === 'both' ? (i % 2 === 0 ? 1 : -1) : oneSide;
      if (!rend.has(s)) rend.set(s, new Renderer(tel.clone(stateOf(s)), { rays: 4000 }));
      atm.next(exp + overhead);
      const fr = rend.get(s).render(stars, atm, { seed: seed * 1e5 + trial * 1000 + round * 100 + rendered++, scintillation: false, focusMode: false });
      const told = noFocuser ? defocus : (reversed ? -1 : 1) * s * defocus;
      const r = await send({ cmd: 'frame', w: fr.W, h: fr.H, focus: told, exp, n: fr.W * fr.H }, toU16(fr));
      donuts += r.donuts;
      // automatic workflow (focuser, both sides; phase 1 = first round): the assistant's defocus is taken, the window
      // starts again
      if (autoDefocus && plan === 'both' && round === 0 && defocusChanges < 2 && r.defocusAdvice != null) {
        const d = Math.round(Math.abs(r.defocusAdvice) * 10) / 10;
        if (d >= 0.5 && Math.abs(d - defocus) > 0.2 * defocus) {
          defocus = d; defocusChanges++;
          stars = starsFor(defocus); rend.clear(); donuts = 0; i = -1;
          await send({ cmd: 'reset' });
        }
      }
    }
    const r = await send({ cmd: 'result' });
    const err = (m, t, tl) => (m && t ? d2(m, t) / tl : null);
    const out = {
      scope: key, type: sc.type, plan, reversed, noFocuser, tilter: withTilter, tightenOnly, focus: focusMode, shift, defocus: defocus0, seeing: +(A.seeing ?? 2), wind: +(A.wind ?? 3), trial, seed, round,
      camRot: r4(camRot), hand: r4(hand), cw, handCheck: r4(handCheck), frames: nFrames, framesRendered: rendered, defocusUsed: defocus, defocusChanges, donutsPerFrame: r4(donuts / nFrames), mode: r.measMode, windowFrames: r.windowFrames,
      start: { coma: hyp(truth.coma) / tol.coma, T: hyp(truth.T) / tol.T, beta: hyp(truth.beta) / tol.beta },
      errComa: err(r.coma, truth.coma, tol.coma), errComaUm: r.coma ? d2(r.coma, truth.coma) * 1e3 : null, eComaTol: r.eComa ? hyp(r.eComa) / tol.coma : null,
      errT: err(r.tilt, truth.T, tol.T), errBeta: err(r.beta, truth.beta, tol.beta),
      errFree: r.comaFree && Number.isFinite(truth.comaFree[0]) ? d2(r.comaFree, truth.comaFree) : null, tolFree: r.tol.comaFree,
      sidesSwapped: r.sidesSwapped, focusSign: r.focusSign, orientation: r4(r.orientation), eOrientation: r4(r.eOrientation),
      sideComaDiffTol: r4(r.sideComaDiffTol), sideShiftArcsec: r4(r.sideShiftArcsec), tips: r.tips,
      measComa: r4(r.coma?.map((v) => v * 1e3)), trueComa: r4(truth.coma.map((v) => v * 1e3)), measT: r4(r.tilt?.map((v) => v * 1e3)), trueT: r4(truth.T.map((v) => v * 1e3)),
      advice: r.secondary?.map((a) => r4(a.deg)), adviceTilter: r.tilter?.map((a) => r4(a.deg)),
    };
    // the user turns the screws as advised, with an error; the secondary and (target tilter) the tilter
    const turned = (adv) => adv.map((a) => a.deg * (1 + turnErr * gauss()) + turnErrDeg * gauss());
    // the screws turned exactly as advised (the plugin's own share of the result)
    if (r.secondary) {
      const [ax, ay] = tiltFromTurns(ss.radius, ss.pitch, az, r.secondary.map((a) => a.deg), 1);
      const ex = new SCTelescope(sc, { ...mis, sTiltX: mis.sTiltX + ax, sTiltY: mis.sTiltY + ay }).truth();
      out.afterExact = { coma: hyp(ex.coma) / tol.coma };
    }
    if (r.secondary) {
      const [ax, ay] = tiltFromTurns(ss.radius, ss.pitch, az, turned(r.secondary), 1);
      mis.sTiltX += ax; mis.sTiltY += ay;
    }
    if (r.tilter) {
      // tilter screws in the sensor frame (sign as the plugin's tilter), then into the tube frame (camera rotation)
      const [bx, by] = tiltFromTurns(TILTER.radius, TILTER.pitch, tilterImage.angles, turned(r.tilter), -1);
      const c = Math.cos(camRot * Math.PI / 180), s = Math.sin(camRot * Math.PI / 180);
      mis.camTiltX += bx * c - by * s; mis.camTiltY += bx * s + by * c;
    }
    const after = new SCTelescope(sc, mis).truth();
    out.after = { coma: hyp(after.coma) / tol.coma, T: hyp(after.T) / tol.T, beta: hyp(after.beta) / tol.beta };
    // what the secondary could do at best: coma exactly zeroed (the remaining T and beta are not its)
    const e = estimate(Jsec, { coma: after.coma, eComa: [1e-4, 1e-4] }).est;
    const best = new SCTelescope(sc, { ...mis, sTiltX: mis.sTiltX - e.sTiltX, sTiltY: mis.sTiltY - e.sTiltY }).truth();
    out.bestT = hyp(best.T) / tol.T; out.bestBeta = hyp(best.beta) / tol.beta;
    console.log(JSON.stringify(out));
  }
}
await send({ cmd: 'quit' });
child.stdin.end();
