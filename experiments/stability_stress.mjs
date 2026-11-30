// Stress test of the shake protection with drift tracking on rendered SCT frames, after the Newton aid's test of the
// same name: rough, realistic handling of the secondary screws, the mount and the sky. Every frame is rendered with
// the secondary at mid-exposure (ray trace of the misaligned C8 + phase-screen seeing), analysed by analyseFrame and
// measured by the demo's CollimationSession (demo/session.js: the JS port of the plugin with the drift-tracking
// monitor). The very same pixels go through the plugin's C# core (nina/tools/CollimationSCT.SimRunner), and the two
// verdicts are compared frame by frame. With old=<path to an earlier demo/stability.js> that monitor judges the same
// frames too (only its verdicts are counted).
//
// What a hand on a real SCT does, modelled here (secondary only, M3 x 0.5 screws: 6.5" of field shift per degree):
//   turn      a screw turns over 1-60 s: the secondary tilts progressively, the field moves during the exposure
//   backlash  after a reversal the first 0.3 deg of screw turn do nothing
//   creep     10 % of a turn arrives late (tau 8 s): springs, pads settle
//   slip      the secondary slips a little later on its own
//   hand      wobble 2-12" while touched, then a damped ring-down (ScreenAtmosphere.kick)
//   push      the mount gives a little when the hand lets go: pointing step
//   sky       mount drift, periodic error, wind gusts, a seeing burst, a cloud
//   mirror    focusing with the primary (automatic workflow): the image sits 60" apart on the two focus sides and
//             every refocus puts the primary back with a scatter (1" rms)
// The mount's pointing at mid-exposure (drift, periodic error, pushes, the primary's side offset) turns the star
// directions, so every donut is traced at the field position it really has (on a classic SCT the field coma changes
// the hole offset by 8 um per mm of field: rendered as image motion only, 50" of drift would fake 0.7 tolerances of
// coma); only the motion during the exposure is image motion.
// Truth: the coma of the current secondary state (linear Jacobian), in tolerances. "Stale": frames in the window taken
// before the secondary moved by more than a quarter tolerance from where it is now.
// Usage: dotnet build -c Release nina/tools/CollimationSCT.SimRunner
//        node experiments/stability_stress.mjs [scen=all|a,b] [wf=auto,manual] [seeds=1] [seed0=1] [cs=1] [old=path]
//        [monitor=path: another StabilityMonitor (a variant) for the session instead of demo/stability.js; cs=0 then]
//        [cadence=3.5: s per frame, of which 1.5 s overhead] [out=results/stress/runs.json]
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';
import { SCTelescope, PRESETS } from '../core/optics.js';
import { Renderer, makeStarField } from '../core/render.js';
import { ScreenAtmosphere } from '../core/turbulence.js';
import { analyseFrame } from '../core/analysis.js';
import { jacobian, tiltFromScrew } from '../core/solver.js';
import { RNG } from '../core/random.js';
import { CollimationSession } from '../demo/session.js';
import { framePoints } from '../demo/stability.js';
import { toCs } from './lib/cs.mjs';

const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const ARC = Math.PI / 180 / 3600;
const CADENCE = +(A.cadence ?? 3.5), EXP = CADENCE - 1.5, D = 4; // as the plugin: 2 s frames + 1.5 s, +-4 mm
const T0 = 90, TAIL = 120;
const MECH = { backlash: 0.3, creep: 0.10, tau: 8 };
const APSC = { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 };

const fumble = [
  { t: 0, dur: 1.5, i: 0, deg: 1.5 }, { t: 3, dur: 1, i: 0, deg: -0.8 }, { t: 6, dur: 1, i: 1, deg: 1.0 },
  { t: 9, dur: 2, i: 2, deg: 2 }, { t: 12.5, dur: 0.6, i: 2, deg: -0.5 },
];
const slow3 = { turns: [{ t: 0, dur: 40, i: 1, deg: 3 }], hands: [{ t: 0, dur: 40, amp: 2 }] };
export const SCENARIOS = {
  ruhe: { label: 'calm (reference)', ev: () => ({}) },
  fein: { label: 'secondary 3° in 2 s', ev: () => ({ turns: [{ t: 0, dur: 2, i: 0, deg: 3 }], hands: [{ t: 0, dur: 3, amp: 8 }] }) },
  grob_zurueck: { label: 'secondary +12°, then −3° back', ev: () => ({
    turns: [{ t: 0, dur: 6, i: 1, deg: 12 }, { t: 12, dur: 2, i: 1, deg: -3 }],
    hands: [{ t: 0, dur: 7, amp: 10 }, { t: 11, dur: 4, amp: 10 }], pushes: [{ t: 15, amp: 3 }] }) },
  gefummel: { label: 'fumbling: three screws ± in 14 s', ev: () => ({ turns: fumble, hands: [{ t: 0, dur: 14, amp: 12 }], pushes: [{ t: 14, amp: 4 }] }) },
  klein: { label: 'secondary 0.3° (below the jump threshold)', ev: () => ({ turns: [{ t: 0, dur: 1, i: 1, deg: 0.3 }], hands: [{ t: 0, dur: 1.5, amp: 3 }] }) },
  nachrutschen: { label: 'secondary 4°, slips 0.5° after 25 s', ev: () => ({
    turns: [{ t: 0, dur: 2, i: 0, deg: 4 }], hands: [{ t: 0, dur: 3, amp: 8 }], slips: [{ t: 25, i: 0, deg: 0.5 }] }) },
  langsam: { label: 'secondary 3° slowly (40 s)', ev: () => slow3 },
  langsam5: { label: 'secondary 5° slowly (60 s)', ev: () => ({ turns: [{ t: 0, dur: 60, i: 2, deg: 5 }], hands: [{ t: 0, dur: 60, amp: 2 }] }) },
  hand_ohne: { label: 'hand on the tube, nothing turned', ev: () => ({ hands: [{ t: 0, dur: 8, amp: 12 }], pushes: [{ t: 8, amp: 6 }] }) },
  verdeckt: { label: 'secondary 2°, the mount gives just against it', ev: () => ({
    turns: [{ t: 0, dur: 2, i: 0, deg: 2 }], hands: [{ t: 0, dur: 3, amp: 8 }], pushes: [{ t: 3, cancel: 0.9 }] }) },
  windboeen: { label: 'wind gusts, nothing turned', ev: (rng) => {
    const hands = []; for (let t = 0; t < 200; t += 15 + 15 * rng.uniform()) hands.push({ t, dur: 1 + rng.uniform(), amp: 3 + 3 * rng.uniform(), tau: 0.8 });
    return { hands, end: 200 };
  } },
  seeing: { label: 'seeing burst ×2 for 40 s', ev: () => ({ seeing: [{ t: 0, dur: 40, f: 2 }] }) },
  wolke: { label: 'cloud: 12 s at 10 % light', ev: () => ({ clouds: [{ t: 0, dur: 12, flux: 0.1 }] }) },
  drift_gefummel: { label: 'drift 0.5″/s + PE ±20″ + fumbling', ev: () => ({ drift: 0.5, pe: { amp: 20, period: 288 }, turns: fumble, hands: [{ t: 0, dur: 14, amp: 12 }], pushes: [{ t: 14, amp: 4 }] }) },
  drift_langsam: { label: 'drift 0.5″/s + secondary 3° slowly', ev: () => ({ ...slow3, drift: 0.5 }) },
  // "Turned" pressed (press: s after the first event): after a slow turn, after a small quick one
  langsam_gedreht: { label: 'secondary 3° slowly (40 s), then "Turned"', ev: () => ({ ...slow3, press: 41 }) },
  drift_langsam_gedreht: { label: 'drift 0.5″/s + secondary 3° slowly, then "Turned"', ev: () => ({ ...slow3, drift: 0.5, press: 41 }) },
  drift_klein_gedreht: { label: 'drift 0.5″/s + secondary 0.3°, then "Turned"', ev: () => ({ drift: 0.5, turns: [{ t: 0, dur: 1, i: 1, deg: 0.3 }], hands: [{ t: 0, dur: 1.5, amp: 3 }], press: 2 }) },
  pe_fein_gedreht: { label: 'PE ±20″ + secondary 1° in 1 s, then "Turned"', ev: () => ({ drift: 0.1, pe: { amp: 20, period: 288 }, turns: [{ t: 0, dur: 1, i: 0, deg: 1 }], hands: [{ t: 0, dur: 1.5, amp: 6 }], press: 3 }) },
  spiegelshift: { label: 'primary focus: 60″ between the sides, 1″ scatter, secondary 3° in 2 s', auto: true, ev: () => ({
    mirror: { shift: 60, scatter: 1 }, turns: [{ t: 0, dur: 2, i: 0, deg: 3 }], hands: [{ t: 0, dur: 3, amp: 8 }] }) },
};

const smooth = (u) => (u <= 0 ? 0 : u >= 1 ? 1 : u * u * (3 - 2 * u));
const len = (v) => Math.hypot(v[0], v[1]);

/** Everything that moves the secondary or the image, on a time line (absolute s). */
class Hands {
  constructor(sc, base, ev, rng) {
    this.sc = sc; this.base = base; this.ev = ev; this.rng = rng;
    const shift = rng.uniform(0, CADENCE); // random phase of the touch relative to the exposures
    const at = (x) => ({ ...x, t: T0 + shift + x.t });
    this.turns = (ev.turns ?? []).map(at); this.slips = (ev.slips ?? []).map(at);
    this.hands = (ev.hands ?? []).map(at); this.seeingEv = (ev.seeing ?? []).map(at); this.clouds = (ev.clouds ?? []).map(at);
    const ends = [...this.turns.map((x) => x.t + x.dur), ...this.slips.map((x) => x.t), ...this.hands.map((x) => x.t + x.dur),
      ...this.seeingEv.map((x) => x.t + x.dur), ...this.clouds.map((x) => x.t + x.dur), T0 + shift + (ev.end ?? 0)];
    this.firstEvent = T0 + shift;
    this.press = ev.press !== undefined ? T0 + shift + ev.press : null; // "Turned" pressed
    this.lastEvent = Math.max(T0 + shift, ...ends);
    this.tEnd = this.lastEvent + TAIL;
    this._mirrorModel();
    // field shift (mm on the sensor) per rad of secondary tilt, and back to an image-motion angle
    const h = 1e-5, tel = new SCTelescope(sc, base), q0 = tel.imageOf([0, 0, 1]);
    this.Dm = ['sTiltX', 'sTiltY'].map((k) => { const q = new SCTelescope(sc, { ...base, [k]: base[k] + h }).imageOf([0, 0, 1]); return [(q[0] - q0[0]) / h, (q[1] - q0[1]) / h]; });
    this.Minv = tel.plateScale().Minv;
    this.pushes = (ev.pushes ?? []).map(at).map((p) => {
      if (p.cancel) { const f = this.fieldAngle(p.t), f0 = this.fieldAngle(this.firstEvent - 1); return { t: p.t, d: [-(f[0] - f0[0]) * p.cancel, -(f[1] - f0[1]) * p.cancel] }; }
      const a = rng.uniform(0, 2 * Math.PI); return { t: p.t, d: [p.amp * ARC * Math.cos(a), p.amp * ARC * Math.sin(a)] };
    });
    this.sideOffset = [0, 0]; // primary focusing: offset of the current frame's side (rad)
  }

  // effective rotation (deg) of each screw on a 0.02 s grid: backlash + first-order creep + slips
  _mirrorModel() {
    const dt = this.dt = 0.02, n = this.n = Math.ceil(this.tEnd / dt) + 2, { backlash: b, creep: c, tau } = MECH, k1 = 1 - Math.exp(-dt / tau);
    this.eff = [0, 1, 2].map((i) => {
      const turns = this.turns.filter((x) => x.i === i), slips = this.slips.filter((x) => x.i === i), out = new Float64Array(n);
      let p = 0, pr = 0;
      for (let k = 0; k < n; k++) {
        const t = k * dt;
        let s = b / 2; // engaged in the forward direction at the start
        for (const x of turns) s += x.deg * smooth((t - x.t) / x.dur);
        if (s - p > b / 2) p = s - b / 2; else if (p - s > b / 2) p = s + b / 2;
        pr += (p - pr) * k1;
        let slip = 0;
        for (const x of slips) slip += x.deg * smooth((t - x.t) / 0.2);
        out[k] = (1 - c) * p + c * pr + slip;
      }
      return out;
    });
  }

  /** Secondary state at time t (tightening pulls it towards the sky). */
  state(t) {
    const x = Math.min(this.n - 1.001, Math.max(0, t / this.dt)), k = Math.floor(x), f = x - k;
    let ax = 0, ay = 0;
    for (let i = 0; i < 3; i++) {
      const deg = this.eff[i][k] * (1 - f) + this.eff[i][k + 1] * f;
      if (deg) { const [x1, y1] = tiltFromScrew(this.sc.secondaryScrews, i, deg, 1); ax += x1; ay += y1; }
    }
    return { ...this.base, sTiltX: this.base.sTiltX + ax, sTiltY: this.base.sTiltY + ay };
  }

  /** Image motion (rad, as ScreenAtmosphere jitter) equivalent to the field shift of the secondary state at t. */
  fieldAngle(t) {
    const st = this.state(t), d = [st.sTiltX - this.base.sTiltX, st.sTiltY - this.base.sTiltY];
    const u = this.Dm[0][0] * d[0] + this.Dm[1][0] * d[1], v = this.Dm[0][1] * d[0] + this.Dm[1][1] * d[1];
    return [this.Minv[0] * u + this.Minv[1] * v, this.Minv[2] * u + this.Minv[3] * v];
  }

  /** Mount pointing (rad): drift, periodic error, pushes, and the primary's offset on this focus side. */
  pointing(t) {
    const ev = this.ev, dr = (ev.drift ?? 0) * ARC, pe = ev.pe ? ev.pe.amp * ARC * Math.sin(2 * Math.PI * t / ev.pe.period) : 0;
    let x = dr * t * 0.8 + pe + this.sideOffset[0], y = dr * t * 0.6 + this.sideOffset[1];
    for (const p of this.pushes) { const s = smooth((t - p.t) / 0.3); x += p.d[0] * s; y += p.d[1] * s; }
    return [x, y];
  }

  seeingFactor(t) { let f = 1; for (const s of this.seeingEv) if (t >= s.t && t < s.t + s.dur) f *= s.f; return f; }
  flux(t) { let f = 1; for (const c of this.clouds) if (t + EXP > c.t && t < c.t + c.dur) f *= c.flux; return f; }

  /** Hook the hands into the simulated atmosphere: wobble, image motion of turns and pointing. */
  install(atm) {
    for (const h of this.hands) atm.kick({ t0: h.t, dur: h.dur, amp: h.amp, tau: h.tau ?? 1.2, freq: h.freq ?? 2.5 });
    const base = atm._disturbance.bind(atm), next = atm.next.bind(atm);
    atm._disturbance = (t) => {
      const [x, y] = base(t), tm = atm.t + atm.o.expTime / 2;
      const p = this.pointing(t), pm = this.pointing(tm), f = this.fieldAngle(t), fm = this.fieldAngle(tm);
      // pointing and secondary state at mid-exposure are in the ray trace (star directions, mirror): only the motion
      // during the exposure is image motion
      return [x + p[0] - pm[0] + f[0] - fm[0], y + p[1] - pm[1] + f[1] - fm[1]];
    };
    atm.next = (dt) => { next(dt); atm.strength *= this.seeingFactor(atm.t + atm.o.expTime / 2); return atm; };
  }
}

/** The plugin's C# core (SimRunner): one JSON line back per message. */
class CsCore {
  constructor(scCs) {
    const dll = new URL('../nina/tools/CollimationSCT.SimRunner/bin/Release/net8.0/CollimationSCT.SimRunner.dll', import.meta.url).pathname;
    this.p = spawn('dotnet', [dll], { stdio: ['pipe', 'pipe', 'inherit'], env: { ...process.env, DOTNET_PROCESSOR_COUNT: '1' } });
    this.buf = ''; this.wait = [];
    this.p.stdout.on('data', (d) => { this.buf += d; let i; while ((i = this.buf.indexOf('\n')) >= 0) { const l = this.buf.slice(0, i); this.buf = this.buf.slice(i + 1); this.wait.shift()(JSON.parse(l)); } });
    this.ready = this.send({ cmd: 'init', scope: scCs, session: { target: 'secondary', seeing: 2.5, window: 20 } });
  }
  send(msg, pixels = null) {
    const j = Buffer.from(JSON.stringify(msg)), h = Buffer.alloc(4); h.writeInt32LE(j.length, 0);
    this.p.stdin.write(h); this.p.stdin.write(j);
    if (pixels) this.p.stdin.write(Buffer.from(pixels.buffer, pixels.byteOffset, pixels.byteLength));
    return new Promise((res) => this.wait.push(res));
  }
  restart() { return this.send({ cmd: 'restart' }); }
  frame(fr, focus, time) { return this.send({ cmd: 'frame', w: fr.W, h: fr.H, focus, exp: EXP, n: fr.W * fr.H, time, f32: true }, fr.data); }
  async close() { await this.send({ cmd: 'quit' }); this.p.stdin.end(); }
}

/** One run: a scenario, a workflow, a seed. Returns the per-frame trace. */
export async function run(name, wf, seed, { cs = true, oldMonitor = null, monitor = null } = {}) {
  const rng = new RNG(1000 * seed + 17), u = (a) => rng.uniform(-a, a);
  const sc = { ...PRESETS.c8, ...APSC };
  // a nearly collimated C8 with small factory errors (coma about 1-2 tolerances), as when the last turns are made
  const base = { cDecX: u(0.15), cDecY: u(0.15), pTiltX: u(0.5e-3), pTiltY: u(0.5e-3), sDecX: u(0.15), sDecY: u(0.15),
    sTiltX: u(0.1e-3), sTiltY: u(0.1e-3), camTiltX: u(1e-3), camTiltY: u(1e-3) };
  const ev = SCENARIOS[name].ev(rng), H = new Hands(sc, base, ev, rng);
  const tel0 = new SCTelescope(sc, base), t0 = tel0.truth();
  const J = jacobian(sc, base, ['sTiltX', 'sTiltY']);
  const session = new CollimationSession(sc, { seeing: 2.5 });
  if (monitor) session.stability = new monitor();
  const tol = session.model.tol;
  const comaOf = (st) => [0, 1].map((k) => t0.coma[k] + J.cols.sTiltX.coma[k] * (st.sTiltX - base.sTiltX) + J.cols.sTiltY.coma[k] * (st.sTiltY - base.sTiltY));
  const stars = makeStarField(tel0, 50 + seed, { n: 90, magMin: 6.5, magMax: 11.5, minSepPx: 2 * D / (2 * sc.F / sc.D) / tel0.pixMM + 12 });
  const atm = new ScreenAtmosphere({ seeing: 2, expTime: EXP, steps: 24,
    layers: [{ h: 0, frac: 0.6, v: 3, dir: 0.4, delta: 0.02, fine: true }, { h: 8000, frac: 0.4, v: 20, dir: 1.9, delta: 0.04 }] }, 100 + seed);
  H.install(atm);
  const core = cs ? new CsCore(toCs({ ...sc, camRot: 0 })) : null;
  if (core) await core.ready;
  const old = oldMonitor ? new oldMonitor() : null;
  const asp = 206265 * tel0.pixMM / sc.F;
  const rend = new Map(), frameComa = new Map(), rows = [];
  let pressed = false;
  for (let k = 0; ; k++) {
    const side = wf === 'auto' ? (k % 2 === 0 ? 1 : -1) : 1, focus = side * D;
    H.sideOffset = ev.mirror ? [(side * ev.mirror.shift / 2 + rng.gauss() * ev.mirror.scatter) * ARC, 0] : [0, 0];
    atm.next(CADENCE);
    const tMid = atm.t + EXP / 2;
    if (tMid > H.tEnd) break;
    const st = H.state(tMid);
    const key = `${side}|${st.sTiltX.toExponential(5)}|${st.sTiltY.toExponential(5)}`;
    if (!rend.has(key)) { if (rend.size > 8) rend.clear(); rend.set(key, new Renderer(new SCTelescope(sc, { ...st, focus: t0.focus0 + focus }), { rays: 3000 })); }
    // the stars where the mount points them at mid-exposure (new ids: traced afresh)
    const pm = H.pointing(tMid), moved = pm[0] !== 0 || pm[1] !== 0;
    const starsNow = moved ? stars.map((s) => { const d = [s.dir[0] / s.dir[2] + pm[0], s.dir[1] / s.dir[2] + pm[1], 1], l = Math.hypot(...d); return { ...s, id: `${s.id}@${k}`, dir: d.map((v) => v / l) }; }) : stars;
    if (moved) rend.get(key).cache.clear();
    const fr = rend.get(key).render(starsNow, atm, { seed: 1000 + k + 100000 * seed, expTime: EXP, scintillation: false, focusMode: false, fluxScale: H.flux(atm.t) });
    for (let i = 0; i < fr.data.length; i++) { const v = Math.round(fr.data[i]); fr.data[i] = v < 0 ? 0 : v > 65535 ? 65535 : v; }
    const now = comaOf(st);
    frameComa.set(k, now);
    const an = analyseFrame(fr);
    if (H.press !== null && !pressed && atm.t >= H.press) { // "Turned": JS session, old monitor and C# core alike
      pressed = true; session.reset('refs'); old?.restart?.(); if (core) await core.restart();
    }
    const window0 = session.frames.map((f) => f.id);
    const m = session.addFrame(an, { id: k, focus, exp: EXP, pixMM: tel0.pixMM, time: atm.t });
    const o = old ? old.update({ focus, points: framePoints(an), smear: an.stats.edgeSmear, arcsecPerPx: asp, time: atm.t }) : null;
    const c = core ? await core.frame(fr, focus, atm.t) : null;
    const dC = (a, b) => len([a[0] - b[0], a[1] - b[1]]) / tol.coma;
    const stale = session.frames.filter((f) => dC(frameComa.get(f.id), now) > 0.25).length;
    rows.push({
      k, t: +tMid.toFixed(2), focus, state: m.stability.state, accept: m.accepted, reset: m.stability.reset, reason: m.stability.reason,
      shift: m.stability.shiftArcsec, drift: m.stability.driftArcsecPerFrame, smear: an.stats.edgeSmear, donuts: an.items.length,
      win: session.frames.length, stale, resetDiscards: m.stability.reset ? Math.max(0, ...window0.map((id) => dC(frameComa.get(id), now))) : null,
      eC: m.meas ? dC(m.meas.coma, now) : null, moved: k > 0 ? dC(now, frameComa.get(k - 1)) : 0,
      old: o ? { state: o.state, accept: o.accept, reset: o.reset } : null,
      cs: c ? { state: c.stability, accept: c.accept, reset: c.reset, drift: c.drift } : null,
    });
  }
  if (core) await core.close();
  return { name, wf, seed, tol: tol.coma, firstEvent: H.firstEvent, lastEvent: H.lastEvent, press: H.press, rows };
}

if (process.argv[1] && import.meta.url.endsWith(process.argv[1].split('/').pop())) {
  const names = !A.scen || A.scen === 'all' ? Object.keys(SCENARIOS) : A.scen.split(',');
  const wfs = (A.wf ?? 'auto,manual').split(','), seeds = +(A.seeds ?? 1), seed0 = +(A.seed0 ?? 1), cs = A.cs !== '0';
  const oldMonitor = A.old ? (await import(new URL(`file://${A.old}`))).StabilityMonitor : null;
  const monitor = A.monitor ? (await import(new URL(`file://${A.monitor}`))).StabilityMonitor : null;
  const out = A.out ?? new URL('../results/stress/runs.json', import.meta.url).pathname;
  mkdirSync(dirname(out), { recursive: true });
  const runs = [];
  for (const name of names) for (let s = seed0; s < seed0 + seeds; s++) for (const wf of wfs) {
    if (SCENARIOS[name].auto && wf !== 'auto') continue;
    const t0 = Date.now(), r = await run(name, wf, s, { cs: cs && !monitor, oldMonitor, monitor });
    runs.push(r);
    const acc = r.rows.filter((x) => x.t >= r.firstEvent);
    const mism = r.rows.filter((x) => x.cs && (x.cs.accept !== x.accept || x.cs.reset !== x.reset || x.cs.state !== x.state)).length;
    console.log(`${name} ${wf} seed ${s}: ${r.rows.length} frames, ${(Date.now() - t0) / 1000 | 0} s; after the touch dropped ${acc.filter((x) => !x.accept).length}/${acc.length}`
      + `${acc[0]?.old ? ` (old ${acc.filter((x) => !x.old.accept).length})` : ''}, restarts ${acc.filter((x) => x.reset).length}${acc[0]?.old ? ` (old ${acc.filter((x) => x.old.reset).length})` : ''},`
      + ` stale accepted ${acc.filter((x) => x.stale && x.accept).length}, max eC ${Math.max(0, ...acc.filter((x) => x.accept).map((x) => x.eC ?? 0)).toFixed(2)}, C#/JS differ in ${mism} frames`);
    writeFileSync(out, JSON.stringify(runs));
  }
}
