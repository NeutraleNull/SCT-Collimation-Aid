// Figure for docs/method.md: simulated extrafocal donuts (+3 mm, 0.8" seeing, bin 2) at the
// sensor centre, half way out and in the APS-C corner (0.9 of the half diagonal), for
//   row 1: classic C8, aligned
//   row 2: classic C8, collimated on a star 1 mm from the centre (centred-donut method off centre)
//   row 3: EdgeHD type 8", aligned
//   row 4: EdgeHD type 8", secondary off by 1 coma tolerance
// Usage: node experiments/figures.mjs  -> docs/images/donuts.png
import { SCTelescope, SCOPES } from '../core/optics.js';
import { Renderer } from '../core/render.js';
import { ScreenAtmosphere } from '../core/turbulence.js';
import { jacobian, tolerances } from '../core/solver.js';
import { writePNG, stretch, mosaic } from './lib/png.mjs';

const size = 72;
const tiles = [];
const atmo = () => new ScreenAtmosphere({ seeing: 0.8, expTime: 2, steps: 16, layers: [{ h: 0, frac: 1, v: 3, dir: 0.4, delta: 0.02, fine: true }] }, 5);
function row(sc, state) {
  const tel = new SCTelescope(sc, state);
  const t = tel.truth();
  const rc = Math.hypot(tel.width, tel.height) / 2 * tel.pixMM * 0.9, ang = Math.atan2(tel.height, tel.width);
  const qs = [[0, 0], [rc / 2 * Math.cos(ang), rc / 2 * Math.sin(ang)], [rc * Math.cos(ang), rc * Math.sin(ang)]];
  const stars = qs.map((q, i) => ({ id: i, dir: tel.directionFor(q), mag: 8, q0: q }));
  const r = new Renderer(tel.clone({ focus: t.focus0 + 3 }), { rays: 30000 });
  const atm = atmo(); atm.next(2);
  for (const s of stars) {
    const ch = r.scope.imageOf(s.dir);
    const cx = tel.width / 2 + ch[0] / tel.pixMM, cy = tel.height / 2 - ch[1] / tel.pixMM;
    const win = { x0: Math.round(cx - size / 2), y0: Math.round(cy - size / 2), w: size, h: size };
    const fr = r.renderWindow([s], atm, win, { seed: 3, scintillation: false, noise: false });
    tiles.push(stretch(fr.data, size, size, { gamma: 0.6 }));
  }
}
const c8 = SCOPES.c8, e8 = SCOPES.edge8;
row(c8, {});
{
  // secondary set so that the donut of a star 1 mm from the centre is concentric: coma k q
  const k = new SCTelescope(c8).truth().kIso, J = jacobian(c8, {}, ['sTiltX', 'sTiltY']);
  const want = [-k * 1, 0]; // coma at the centre that makes c0 + k q = 0 at q = (1, 0)
  const a = J.cols.sTiltX.coma, b = J.cols.sTiltY.coma, det = a[0] * b[1] - a[1] * b[0];
  row(c8, { sTiltX: (want[0] * b[1] - want[1] * b[0]) / det, sTiltY: (a[0] * want[1] - a[1] * want[0]) / det });
}
row(e8, {});
{
  const tol = tolerances(e8), J = jacobian(e8, {}, ['sTiltX']);
  row(e8, { sTiltX: tol.coma / Math.hypot(...J.cols.sTiltX.coma) });
}
const m = mosaic(tiles, size, 3, 3);
writePNG(new URL('../docs/images/donuts.png', import.meta.url).pathname, m.W, m.H, m.data);
console.log('docs/images/donuts.png', m.W, 'x', m.H);
