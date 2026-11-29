// SCT designs, tolerances and sensitivities from the exact ray tracer (no images):
// what the secondary screws do, what the factory errors (primary, corrector plate, lens group)
// and the camera tilt do, what is left when the coma is zeroed with the secondary, and whether
// the field measurement can tell the error sources apart.
// Usage: node experiments/sensitivity.mjs [scope=c8|c11|acf8|edge8|edge11|all] [sensor=apsc|ff|small] [seeing=2]
import { SCTelescope, SCOPES } from '../core/optics.js';
import { jacobian, tolerances, comaCs, observe, tiltFromScrew, eigSym, FACTORY } from '../core/solver.js';

const A = Object.fromEntries(process.argv.slice(2).map((a) => a.split('=')));
const SENSORS = { apsc: { pixel: 3.76, nx: 6248, ny: 4176, bin: 2 }, ff: { pixel: 3.76, nx: 9576, ny: 6388, bin: 3 }, small: { pixel: 3.76, nx: 3008, ny: 3008, bin: 2 } };
const keys = !A.scope || A.scope === 'all' ? Object.keys(SCOPES) : A.scope.split(',');
const seeing = +(A.seeing ?? 2);
const L = (v) => Math.hypot(v[0], v[1]);
const f = (x, d = 2) => (Number.isFinite(x) ? x.toFixed(d) : '–');

for (const key of keys) {
  const sc = { ...SCOPES[key], ...SENSORS[A.sensor ?? 'apsc'] };
  const tel = new SCTelescope(sc);
  const des = tel.design;
  const tol = tolerances(sc, seeing);
  const t0 = tel.truth();
  const arc = 206265 / sc.F;
  const rc = tol.rCorner;
  console.log(`\n## ${sc.name} (${A.sensor ?? 'apsc'}, corner r = ${rc.toFixed(1)} mm, ${seeing}" seeing)`);
  console.log(`design: D ${sc.D}, EFL ${tel.efl.toFixed(1)}, f1 ${sc.f1}, back focus ${(-des.zImg).toFixed(1)} mm behind the primary vertex; spacing d ${des.d.toFixed(2)}, R1 ${des.R1.toFixed(1)}, R2 ${des.R2.toFixed(2)}, K2 ${des.K2.toFixed(4)}, secondary magnification ${(tel.efl / sc.f1).toFixed(3)}`);
  console.log(`plate: a4 ${des.a4.toExponential(4)}, a6 ${des.a6.toExponential(3)} (sag a4 (s^2 - 2 r_n^2 s) + a6 s^3, neutral zone ${sc.neutral}), depth of the profile ${(Math.abs(des.a4) * ((sc.D / 2) ** 4 - 2 * (sc.neutral * sc.D / 2) ** 2 * (sc.D / 2) ** 2)).toFixed(3)} mm at the edge${des.lensCurv ? `; lenses R = ${des.lensCurv.map((c) => (1 / c).toFixed(1)).join(' / ')} mm, design rms spot ${des.edgeRms.toFixed(2)} um (weighted, 0–${sc.lens.field} mm)` : ''}`);
  // aligned field aberrations
  const cs = L(comaCs(tel, [0, rc]));
  console.log(`aligned: field coma k ${f(t0.kIso * 1e3, 3)} um hole offset per mm (C_s ${f(cs * 1e3, 1)} um in the corner = tangential ${f(3 * cs * arc, 1)}"), astigmatism alpha ${f(t0.alpha[0] * 1e6, 3)} 1e-6/mm (rim harmonic ${f(t0.alpha[0] * rc * rc * 1e3, 1)} um in the corner), field curvature ${f(t0.curv * rc * rc, 3)} mm corner defocus, shadow parallax G ${f(t0.G[0], 4)} / ${f(t0.G[3], 4)}, obstruction ${(tel.obstruction * 100).toFixed(0)} %`);
  console.log(`tolerances (blur ${f(tol.blur * 1e3, 2)} um): coma hole offset ${f(tol.coma * 1e3, 2)} um (hole/C_s = ${f(tol.holePerCs, 3)}), coma-free point ${f(tol.comaFree, 2)} mm, beta ${f(tol.beta * 1e6, 1)}e-6, gamma ${f(tol.gamma * 1e3, 2)} um, T ${f(tol.T * 1e3, 2)} mrad`);

  // sensitivities per DOF
  const dofs = ['sTiltX', 'sDecX', 'pTiltX', 'pDecX', 'cDecX', 'cTiltX', ...(sc.lens ? ['lDecX', 'lTiltX'] : []), 'camTiltX'];
  const J = jacobian(sc, {}, dofs);
  const unit = (c) => (/Tilt/.test(c) ? 1e-3 : 1); // per mrad / per mm
  const label = { sTiltX: 'secondary tilt (screws)', sDecX: 'secondary decentre', pTiltX: 'primary tilt (about vertex)', pDecX: 'primary decentre', cDecX: 'corrector decentre (with secondary)', cTiltX: 'corrector tilt', lDecX: 'lens group decentre', lTiltX: 'lens group tilt', camTiltX: 'camera tilt' };
  console.log('\n| per 1 mrad / 1 mm | coma [um] | beta [1e-6] | T [mrad] | image shift ["] | coma/tol | beta/tol | T/tol | beta/tol per coma tol | T/tol per coma tol |');
  console.log('|---|---|---|---|---|---|---|---|---|---|');
  for (const c of dofs) {
    const v = J.cols[c], u = unit(c);
    const cm = L(v.coma) * u, be = L(v.beta) * u, T = L(v.T) * u, sh = L(v.shift) * u;
    console.log(`| ${label[c]} ${u === 1 ? '(1 mm)' : '(1 mrad)'} | ${f(cm * 1e3)} | ${f(be * 1e6, 1)} | ${f(T * 1e3, 3)} | ${f(sh * arc, 1)} | ${f(cm / tol.coma)} | ${f(be / tol.beta)} | ${f(T / tol.T)} | ${f((be / tol.beta) / (cm / tol.coma), 3)} | ${f((T / tol.T) / (cm / tol.coma), 3)} |`);
  }

  // screws
  const scr = sc.secondaryScrews;
  const [ax, ay] = tiltFromScrew(scr, 0, 45, -1);
  const Jy = jacobian(sc, {}, ['sTiltY']);
  const scrObs = (k) => [J.cols.sTiltX[k][0] * ax + Jy.cols.sTiltY[k][0] * ay, J.cols.sTiltX[k][1] * ax + Jy.cols.sTiltY[k][1] * ay];
  console.log(`\nscrew ${scr.labels[0]} by 1/8 turn (45 deg; r ${scr.radius} mm, pitch ${scr.pitch} mm, 1 mrad = ${f(360 * scr.radius * 1e-3 / scr.pitch, 1)} deg): tilt ${f(Math.hypot(ax, ay) * 1e3, 3)} mrad -> coma ${f(L(scrObs('coma')) * 1e3)} um (${f(L(scrObs('coma')) / tol.coma)} tol), beta ${f(L(scrObs('beta')) / tol.beta, 3)} tol, T ${f(L(scrObs('T')) / tol.T, 3)} tol, image shift ${f(L(scrObs('shift')) * arc, 1)}"; one coma tolerance = ${f(45 * tol.coma / L(scrObs('coma')), 1)} deg of screw turn`);

  // what a visual check has to see: one coma tolerance as a fraction of the donut radius
  const g3 = tel.geoDonut([0, 0], 3), g1 = tel.geoDonut([0, 0], 1);
  console.log(`one coma tolerance = ${f(tol.coma / g3.extra.R * 100, 1)} % of the donut radius at ±3 mm (R ${f(g3.extra.R * 1e3, 0)} um), ${f(tol.coma / g1.extra.R * 100, 1)} % at ±1 mm`);
  // focus side from the donut sizes alone: corner / centre radius on each side (field curvature)
  const gc = tel.geoDonut([0.8 * tel.width * tel.pixMM / 2, 0.8 * tel.height * tel.pixMM / 2], 3, 48, t0.focus0), g0 = tel.geoDonut([0, 0], 3, 48, t0.focus0);
  console.log(`donut size corner / centre (0.8 of the field, sensor at ±3 mm from the central focus): extra ${f(gc.extra.R / g0.extra.R, 3)}, intra ${f(gc.intra.R / g0.intra.R, 3)}`);

  // equivalences for spheres: secondary tilt about its pivot = decentre by tilt * (R2 - pivot)
  const eqS = (des.R2 - sc.secPivot) * 1e-3;
  const o1 = observe(sc, { sTiltX: 1e-3 }), o2 = observe(sc, { sDecY: -eqS });
  const eqP = (des.R1 + sc.priPivot) * 1e-3;
  const o3 = observe(sc, { pTiltX: 1e-3 }), o4 = observe(sc, { pDecY: -eqP });
  console.log(`sphere check: secondary tilt 1 mrad vs decentre ${f(-eqS, 3)} mm: coma ${f(o1.coma[1] * 1e3, 3)} / ${f(o2.coma[1] * 1e3, 3)} um, T ${f(o1.T[1] * 1e3, 4)} / ${f(o2.T[1] * 1e3, 4)} mrad; primary tilt 1 mrad vs decentre ${f(-eqP, 3)} mm: coma ${f(o3.coma[1] * 1e3, 3)} / ${f(o4.coma[1] * 1e3, 3)} um`);

  // mirror shift: primary decentre that moves the image by 10"
  const pd = J.cols.pDecX, pt = J.cols.pTiltX;
  const comaPerArcD = L(pd.coma) / (L(pd.shift) * arc), comaPerArcT = L(pt.coma) / (L(pt.shift) * arc);
  console.log(`mirror shift: coma per arcsec of image shift: primary decentre ${f(comaPerArcD * 1e3, 3)} um (${f(comaPerArcD / tol.coma, 3)} tol), primary tilt ${f(comaPerArcT * 1e3, 3)} um (${f(comaPerArcT / tol.coma, 3)} tol); 1 coma tolerance = ${f(tol.coma / comaPerArcD, 1)}" of image shift`);

  // residual after zeroing the coma with the secondary, per factory error
  const Jsy = { ...J.cols, ...Jy.cols };
  const S = [[Jsy.sTiltX.coma[0], Jsy.sTiltY.coma[0]], [Jsy.sTiltX.coma[1], Jsy.sTiltY.coma[1]]];
  const det = S[0][0] * S[1][1] - S[0][1] * S[1][0];
  const fix = (cv) => { const x = -(S[1][1] * cv[0] - S[0][1] * cv[1]) / det, y = -(-S[1][0] * cv[0] + S[0][0] * cv[1]) / det; return [x, y]; };
  console.log('\n| factory error, coma zeroed with the secondary | amplitude | coma before [tol] | secondary needed [mrad] | beta after [tol] | T after [tol] | image shift ["] |');
  console.log('|---|---|---|---|---|---|---|');
  const amp = { sTiltX: 1e-3, sDecX: 0.3, pTiltX: 1e-3, pDecX: 0.3, cDecX: 0.3, cTiltX: 1e-3, lDecX: 0.1, lTiltX: 1e-3, camTiltX: 1e-3 };
  for (const c of dofs.filter((x) => x !== 'sTiltX')) {
    const a = amp[c], v = J.cols[c];
    const cv = [v.coma[0] * a, v.coma[1] * a];
    const [sx, sy] = fix(cv);
    const be = [v.beta[0] * a + Jsy.sTiltX.beta[0] * sx + Jsy.sTiltY.beta[0] * sy, v.beta[1] * a + Jsy.sTiltX.beta[1] * sx + Jsy.sTiltY.beta[1] * sy];
    const T = [v.T[0] * a + Jsy.sTiltX.T[0] * sx + Jsy.sTiltY.T[0] * sy, v.T[1] * a + Jsy.sTiltX.T[1] * sx + Jsy.sTiltY.T[1] * sy];
    const sh = [v.shift[0] * a + Jsy.sTiltX.shift[0] * sx + Jsy.sTiltY.shift[0] * sy, v.shift[1] * a + Jsy.sTiltX.shift[1] * sx + Jsy.sTiltY.shift[1] * sy];
    console.log(`| ${label[c]} | ${/Tilt/.test(c) ? `${a * 1e3} mrad` : `${a} mm`} | ${f(L(cv) / tol.coma)} | ${f(Math.hypot(sx, sy) * 1e3, 3)} | ${f(L(be) / tol.beta, 3)} | ${f(L(T) / tol.T, 3)} | ${f(L(sh) * arc, 1)} |`);
  }

  // separability: tolerance-normalised Jacobian, observables (coma, beta, T) x error sources
  const src = ['sTilt', 'pTilt', 'cDec', ...(sc.lens ? ['lDec'] : []), 'camTilt'];
  const Jall = jacobian(sc, {}, src.flatMap((s) => [s + 'X', s + 'Y']));
  const rows = [];
  for (const ob of ['coma', 'beta', 'T']) for (let k = 0; k < 2; k++) rows.push(Jall.controls.map((c) => Jall.cols[c][ob][k] / tol[ob] * amp[c.slice(0, -1) + 'X']));
  const n = Jall.controls.length;
  const AtA = Array.from({ length: n }, (_, i) => Array.from({ length: n }, (__, j) => rows.reduce((s, r) => s + r[i] * r[j], 0)));
  const eg = eigSym(AtA);
  console.log(`\nseparability (columns scaled to the typical amplitude, rows to the tolerance): singular values ${eg.values.map((v) => f(Math.sqrt(Math.max(0, v)), 3)).join(', ')}`);
  for (let i = 0; i < n; i++) {
    if (Math.sqrt(Math.max(0, eg.values[i])) > 0.05 * Math.sqrt(eg.values[0])) continue;
    console.log(`  weak direction ${f(Math.sqrt(Math.max(0, eg.values[i])), 4)}: ${Jall.controls.map((c, j) => `${c} ${f(eg.vectors[i][j], 2)}`).filter((s) => Math.abs(parseFloat(s.split(' ')[1])) > 0.05).join(', ')}`);
  }
}
