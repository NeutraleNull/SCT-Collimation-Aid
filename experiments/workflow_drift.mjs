// Synthetic: the automatic workflow after phase 1 with the shake protection, nobody touches the telescope, the mount
// drifts or the primary sits a little differently after every refocus. Per frame interval and seed 250 frames, the first
// 31 not counted: frames dropped, window restarts that no screw caused, changes of side. With turn=... a secondary screw
// is turned once between two frames (field shift turn arcsec, random direction, frame 40 to 239): missed = no restart
// within the next 10 frames. Star positions only, no rendering.
// Usage: node experiments/workflow_drift.mjs [seeds=10] [dt=3.5,5,8] [turn=0] [exp=longest exposure in s (default: the
// frame interval minus 1.5 s; the mount's motion during it smears the rims)] [demo=path/to/demo (another version of
// workflow.js and stability.js)]
import { RNG } from '../core/random.js';
const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const load = (f) => import(A.demo ? `file://${A.demo}/${f}` : `../demo/${f}`);
const { Workflow } = await load('workflow.js');
const { StabilityMonitor } = await load('stability.js');
const ASP = 206265 * 0.00752 / 2032, W = 3124, H = 2088, tol = { coma: 0.18, T: 0.6e-3 };
const out = [], SEEDS = +(A.seeds ?? 10), TURN = +(A.turn ?? 0);
const scen = [{ n: 'no drift' }, { n: 'drift 0.25', drift: 0.25 }, { n: 'drift 0.5', drift: 0.5 }, { n: 'drift 0.75', drift: 0.75 }, { n: 'PE 20/288', drift: 0.1, pe: 20, per: 288 }, { n: 'PE 10/288', drift: 0.1, pe: 10, per: 288 }, { n: 'PE 20/480', drift: 0.1, pe: 20, per: 480 },
  { n: 'mirror 60 scatter 1', mir: 60, sc: 1 }, { n: 'mirror 60 scatter 2', mir: 60, sc: 2 }];
for (const DT of (A.dt ?? '3.5,5,8').split(',').map(Number)) for (const s of scen) {
  let dropped = 0, resets = 0, moves = 0, frames = 0, rest = 0, missed = 0;
  for (let seed = 1; seed <= SEEDS; seed++) {
    const rng = new RNG(seed), stars = Array.from({ length: 40 }, () => ({ x: 100 + rng.uniform() * (W - 200), y: 100 + rng.uniform() * (H - 200), w: 1 + rng.uniform() * 9 }));
    const mon = new StabilityMonitor(), wf = new Workflow('auto'); wf.start(4);
    const ses = { o: { window: 20 }, f: [], keepSides: false, stability: mon, count(g) { return this.f.filter((x) => Math.sign(x) === g).length; } };
    let focus = 4, scat = 0, prev = null, seen = false;
    const tr = new RNG(1000 + seed), kt = TURN ? 40 + Math.floor(tr.uniform() * 200) : Infinity, dir = 2 * Math.PI * tr.uniform();
    for (let k = 0; k < 250; k++) {
      const t = k * DT; focus = wf.nextFocus(ses, focus);
      if (focus !== prev) { if (s.mir) scat = rng.gauss() * s.sc; if (k > 30) moves++; } prev = focus;
      const EXP = Math.min(DT - 1.5, +(A.exp ?? Infinity)), tm = t + EXP / 2, pos = (u) => [(s.drift ?? 0) * u * 0.8 + (s.pe ?? 0) * Math.sin(2 * Math.PI * u / (s.per ?? 288)), (s.drift ?? 0) * u * 0.6];
      let [ox, oy] = pos(tm); const [ax, ay] = pos(t), [bx, by] = pos(t + EXP);
      if (s.mir) ox += Math.sign(focus) * s.mir / 2 + scat;
      if (k >= kt) { ox += TURN * Math.cos(dir); oy += TURN * Math.sin(dir); }
      ox += rng.gauss() * 0.5; oy += rng.gauss() * 0.5;
      const points = stars.map((q) => ({ x: q.x + ox / ASP + rng.gauss() * 0.15, y: q.y + oy / ASP + rng.gauss() * 0.15, w: q.w }));
      const r = mon.update({ focus, points, smear: 0.1 + 0.15 * Math.abs(rng.gauss()) + 0.4 * Math.hypot(bx - ax, by - ay) / ASP, arcsecPerPx: ASP, time: t });
      if (r.reset && k >= kt && k <= kt + 10) seen = true;
      if (r.reset) ses.f = [];
      if (r.accept) ses.f.push(focus);
      while (ses.f.length > 20) { const a = ses.count(1), b = ses.count(-1); ses.f.splice(!ses.keepSides || a === b ? 0 : Math.max(0, ses.f.findIndex((x) => Math.sign(x) === (a > b ? 1 : -1))), 1); }
      const a = ses.count(1), b = ses.count(-1), n = Math.max(1, a + b), e = 0.03 / Math.sqrt(n) * Math.sqrt(8) / 2, both = a > 0 && b > 0;
      wf.update(ses, { stability: r, stats: { used: 40 }, measMode: both ? 'both' : 'single', tol, meas: both ? { eComa: [e, 0.01], eComaFit: [e, 0.01], eT: [0.1e-3 / Math.sqrt(n) * Math.sqrt(8) / 2, 2e-5] } : null }, focus);
      ses.keepSides = !!wf.keepSides;
      if (k > 30) { frames++; if (!r.accept) dropped++; if (r.reset) resets++; if (ses.keepSides) rest++; }
    }
    if (TURN && !seen) missed++;
  }
  out.push({ DT, n: s.n, droppedPct: +(100 * dropped / frames).toFixed(1), resets: +(resets / SEEDS).toFixed(2), ...(TURN ? { missed: `${missed}/${SEEDS}` } : {}), moves100: +(100 * moves / frames).toFixed(0), restPct: +(100 * rest / frames).toFixed(0) });
}
console.table(out);
