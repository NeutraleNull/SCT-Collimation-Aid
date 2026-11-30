// Exact 3D ray tracer for a Schmidt–Cassegrain telescope (SCT) with misalignments:
// classic SCT (Schmidt plate, spherical primary and secondary), aplanatic SCT with a conic
// secondary (Meade ACF type) and SCT with a two-lens corrector group in the primary baffle
// (Celestron EdgeHD type). Dependency-free ES module (runs in Node and in the browser).
//
// Telescope frame (mm), as in the RC project:
//   z = optical (tube) axis, nominal primary vertex at the origin, sky towards +z.
//   Light enters going -z through the Schmidt plate (aperture stop), hits the concave primary,
//   goes up to the convex secondary (mounted in the centre of the plate), comes back down through
//   the primary baffle tube (and the corrector lenses), and focuses behind the primary.
// Sensor frame: e_u = +x, e_v = +y for camRot = 0. Pixel: col = W/2 + u/pix, row = H/2 - v/pix.
// The sensor normal points away from the secondary (-z): moving the sensor by +focus along it
// goes extrafocal.
//
// Surfaces: z = sag(s), s = x^2 + y^2,
//   sag(s) = c s / (1 + sqrt(1 - (1+K) c^2 s)) + a2 s + a4 s^2 + a6 s^3
// c > 0: centre of curvature on the +z side (both mirrors of an SCT: concave primary, convex
// secondary). Mirrors reflect, plate and lenses refract (index n behind the surface, going -z).
//
// Mechanics (what moves with what):
//   tube:      aperture stop (front cell), primary baffle tube, corrector lenses, rear port, camera
//   corrector: Schmidt plate, secondary holder (central obstruction) and the secondary mount
//   secondary: tilts about its pivot (collimation screws), carried by the corrector
//   primary:   slides on the baffle tube for focusing (axial pZ) with play: tilt and decentre
// A sphere is only defined by its centre of curvature (CoC): tilting a spherical mirror about any
// point is the same as decentring its CoC. That is why classic SCTs have a single optical degree
// of freedom per mirror (2D), whatever pivot the screws use.

// ---------- small linear algebra ----------
// R = Ry(ay) * Rx(ax), row major
function rotYX(ax, ay) {
  const cx = Math.cos(ax), sx = Math.sin(ax), cy = Math.cos(ay), sy = Math.sin(ay);
  return [cy, sy * sx, sy * cx, 0, cx, -sx, -sy, cy * sx, cy * cx];
}
const mul = (R, v) => [R[0] * v[0] + R[1] * v[1] + R[2] * v[2], R[3] * v[0] + R[4] * v[1] + R[5] * v[2], R[6] * v[0] + R[7] * v[1] + R[8] * v[2]];
const mmul = (A, B) => {
  const C = new Array(9);
  for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) C[3 * i + j] = A[3 * i] * B[j] + A[3 * i + 1] * B[3 + j] + A[3 * i + 2] * B[6 + j];
  return C;
};
const norm = (a) => { const l = Math.hypot(a[0], a[1], a[2]); return [a[0] / l, a[1] / l, a[2] / l]; };

// Rigid pose: local (design) coordinates -> world: p_w = R p + t. Built from rotations about pivots
// plus decentres, applied in order (innermost first).
export class Pose {
  constructor(R = [1, 0, 0, 0, 1, 0, 0, 0, 1], t = [0, 0, 0]) { this.R = R; this.t = t; }
  /** rotation (ax about x, then ay about y) about pivot P, then shift by dec: p -> R(p - P) + P + dec */
  static about(ax, ay, P, dec = [0, 0, 0]) {
    const R = rotYX(ax, ay), RP = mul(R, P);
    return new Pose(R, [P[0] - RP[0] + dec[0], P[1] - RP[1] + dec[1], P[2] - RP[2] + dec[2]]);
  }
  /** this applied after `inner` */
  after(inner) {
    const Rt = mul(this.R, inner.t);
    return new Pose(mmul(this.R, inner.R), [Rt[0] + this.t[0], Rt[1] + this.t[1], Rt[2] + this.t[2]]);
  }
  /** world ray (in place, ray = [px, py, pz, dx, dy, dz]) -> local */
  toLocal(ray) {
    const R = this.R, x = ray[0] - this.t[0], y = ray[1] - this.t[1], z = ray[2] - this.t[2];
    const dx = ray[3], dy = ray[4], dz = ray[5];
    ray[0] = R[0] * x + R[3] * y + R[6] * z; ray[1] = R[1] * x + R[4] * y + R[7] * z; ray[2] = R[2] * x + R[5] * y + R[8] * z;
    ray[3] = R[0] * dx + R[3] * dy + R[6] * dz; ray[4] = R[1] * dx + R[4] * dy + R[7] * dz; ray[5] = R[2] * dx + R[5] * dy + R[8] * dz;
  }
  toWorld(ray) {
    const R = this.R, x = ray[0], y = ray[1], z = ray[2], dx = ray[3], dy = ray[4], dz = ray[5];
    ray[0] = R[0] * x + R[1] * y + R[2] * z + this.t[0]; ray[1] = R[3] * x + R[4] * y + R[5] * z + this.t[1]; ray[2] = R[6] * x + R[7] * y + R[8] * z + this.t[2];
    ray[3] = R[0] * dx + R[1] * dy + R[2] * dz; ray[4] = R[3] * dx + R[4] * dy + R[5] * dz; ray[5] = R[6] * dx + R[7] * dy + R[8] * dz;
  }
  point(p) { const q = mul(this.R, p); return [q[0] + this.t[0], q[1] + this.t[1], q[2] + this.t[2]]; }
}

// ---------- surfaces ----------
// S = {z0 (vertex, local frame), c, K, a2, a4, a6}
function sagD(S, s) {
  let z = 0, dz = 0;
  if (S.c) {
    const k = 1 + (S.K || 0), w = Math.sqrt(1 - k * S.c * S.c * s);
    z = S.c * s / (1 + w); dz = S.c / (2 * w);
  }
  if (S.asph) {
    z += S.a2 * s + S.a4 * s * s + S.a6 * s * s * s;
    dz += S.a2 + 2 * S.a4 * s + 3 * S.a6 * s * s;
  }
  return [z, dz];
}

function prepSurface(S) {
  const o = { z0: 0, c: 0, K: 0, a2: 0, a4: 0, a6: 0, ...S };
  o.asph = !!(o.a2 || o.a4 || o.a6);
  return o;
}

// Intersect the (local-frame) ray with S, move it to the hit point and return the unit normal
// (pointing to +z) in `nrm`, or false. The vertex branch (smallest |z|) of the conic is taken.
function hitSurface(S, ray, nrm) {
  const ox = ray[0], oy = ray[1], oz = ray[2] - S.z0, dx = ray[3], dy = ray[4], dz = ray[5];
  const c = S.c, k = 1 + S.K;
  let t;
  const A = c * (dx * dx + dy * dy + k * dz * dz);
  const B = 2 * (c * (ox * dx + oy * dy + k * oz * dz) - dz);
  const C = c * (ox * ox + oy * oy + k * oz * oz) - 2 * oz;
  if (Math.abs(A) < 1e-14) t = -C / B;
  else {
    const disc = B * B - 4 * A * C;
    if (disc < 0) return false;
    const sq = Math.sqrt(disc);
    const q = -0.5 * (B + (B >= 0 ? sq : -sq));
    const t1 = q / A, t2 = C / q;
    const z1 = oz + t1 * dz, z2 = oz + t2 * dz;
    const ok1 = t1 > 1e-9, ok2 = t2 > 1e-9;
    if (ok1 && ok2) t = Math.abs(z1) < Math.abs(z2) ? t1 : t2;
    else if (ok1) t = t1; else if (ok2) t = t2; else return false;
  }
  if (S.asph) {
    // Newton refinement on the full sag
    for (let it = 0; it < 12; it++) {
      const x = ox + t * dx, y = oy + t * dy, z = oz + t * dz;
      const [sg, sd] = sagD(S, x * x + y * y);
      const g = z - sg, gp = dz - sd * 2 * (x * dx + y * dy);
      const dt = g / gp;
      t -= dt;
      if (Math.abs(dt) < 1e-12) break;
    }
  }
  if (!(t > 1e-9) || !Number.isFinite(t)) return false;
  const x = ox + t * dx, y = oy + t * dy, z = oz + t * dz;
  const [, sd] = sagD(S, x * x + y * y);
  let nx = -2 * x * sd, ny = -2 * y * sd, nz = 1;
  const l = Math.sqrt(nx * nx + ny * ny + nz * nz);
  nrm[0] = nx / l; nrm[1] = ny / l; nrm[2] = nz / l;
  ray[0] = x; ray[1] = y; ray[2] = z + S.z0;
  return true;
}

function reflect(ray, n) {
  const dd = ray[3] * n[0] + ray[4] * n[1] + ray[5] * n[2];
  ray[3] -= 2 * dd * n[0]; ray[4] -= 2 * dd * n[1]; ray[5] -= 2 * dd * n[2];
}

function refract(ray, n, n1, n2) {
  let cx = n[0], cy = n[1], cz = n[2];
  let ci = -(ray[3] * cx + ray[4] * cy + ray[5] * cz);
  if (ci < 0) { cx = -cx; cy = -cy; cz = -cz; ci = -ci; }
  const eta = n1 / n2, k = 1 - eta * eta * (1 - ci * ci);
  if (k < 0) return false;
  const f = eta * ci - Math.sqrt(k);
  ray[3] = eta * ray[3] + f * cx; ray[4] = eta * ray[4] + f * cy; ray[5] = eta * ray[5] + f * cz;
  return true;
}

// ray at plane z = zp (local frame): r^2 relative to (cx, cy); Infinity if parallel
function r2AtPlane(ray, zp, cx = 0, cy = 0) {
  const t = (zp - ray[2]) / ray[5];
  const x = ray[0] + t * ray[3] - cx, y = ray[1] + t * ray[4] - cy;
  return x * x + y * y;
}

// ---------- telescopes ----------
// Nominal layout: D aperture (Schmidt plate clear aperture = stop), F focal length, f1 primary
// focal length, b back focus (primary vertex to focus, paraxial, before the corrector design).
// Mechanical data are typical values for the commercial tubes; the study only needs them to be
// plausible (obstruction, baffle vignetting, screw geometry). Screws: three push-pull screws on
// the secondary holder, angles as they appear in the image (see screwsFromImage in solver.js).
const COMMON = {
  type: 'classic',      // 'classic' (all spherical), 'acf' (conic secondary, aplanatic), 'edge' (corrector lenses)
  corrT: 4.0,           // Schmidt plate thickness (flat front, aspheric back)
  corrN: 1.5187,        // N-BK7 at 546 nm
  neutral: 0.866,       // neutral zone of the plate (fraction of the aperture radius)
  focusPrimary: true,   // focusing moves the primary
  pixel: 3.76, bin: 2, nx: 6248, ny: 4176,
  camRot: 0,
  lambda: 550e-6,
  spiderVanes: 0,
  tilterScrews: { radius: 32, pitch: 0.5, angles: [90, -30, -150], labels: ['I', 'II', 'III'] },
};

export const C8 = {
  ...COMMON, name: 'SCT 8" f/10 (classic)', key: 'c8',
  D: 203.2, F: 2032, f1: 406.4, b: 160,
  secGap: 12,           // secondary vertex this far below the inner face of the plate
  obsD: 68.6,           // secondary holder = central obstruction (2.7")
  obsLen: 10,           // the holder sticks out this far in front of the plate
  secD: 60, priD: 216, holeD: 50,
  bafID: 40, bafOD: 46, bafZ: 120, bafZ2: -20, // primary baffle tube: clear / outer diameter, front and rear end (z)
  portD: 42, portZ: -45, // rear opening (visual back thread)
  secPivot: 12,         // the secondary tilts about this point above (sky side of) its vertex
  priPivot: 0,          // primary tilt pivot below its vertex (0 = vertex)
  // Celestron: M3 x 0.5 collimation screws on current tubes (celestron.com knowledge base)
  secondaryScrews: { radius: 13, pitch: 0.5, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};

export const C11 = {
  ...COMMON, name: 'SCT 11" f/10 (classic)', key: 'c11',
  D: 279.4, F: 2800, f1: 558.8, b: 190,
  secGap: 15, obsD: 95.3, obsLen: 12, secD: 84, priD: 292, holeD: 64,
  bafID: 52, bafOD: 58, bafZ: 170, bafZ2: -25, portD: 52, portZ: -55,
  secPivot: 14, priPivot: 0, corrT: 5.0,
  secondaryScrews: { radius: 16, pitch: 0.5, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};

// Aplanatic SCT (Meade ACF type): same tube as the C8, conic secondary and plate solved for zero
// spherical aberration and zero coma
// Meade: 32 threads per inch assumed for the secondary screws (not verified)
export const ACF8 = { ...C8, name: 'SCT 8" f/10 aplanatic (ACF type)', key: 'acf8', type: 'acf', secondaryScrews: { ...C8.secondaryScrews, pitch: 0.794 } };

// SCT with a two-lens corrector in the baffle (EdgeHD type): spherical mirrors, plate and lenses
// solved for a flat, coma-free field of 42 mm. The lens group is fixed to the baffle tube.
const EDGE_LENS = {
  z: -5,                // vertex of the first lens surface (z, below the primary vertex)
  t1: 5, gap: 12, t2: 4, n1: 1.5187, n2: 1.6241, // N-BK7, F2 at 546 nm
  clearD: 46, field: 21,  // design field radius on the sensor (mm)
};
export const EDGE8 = { ...C8, name: 'SCT 8" f/10 EdgeHD type', key: 'edge8', type: 'edge', lens: EDGE_LENS, bafID: 46, portD: 48 };
export const EDGE11 = { ...C11, name: 'SCT 11" f/10 EdgeHD type', key: 'edge11', type: 'edge', lens: { ...EDGE_LENS, z: -8, t1: 6, gap: 15, t2: 5, clearD: 56 }, bafID: 56, portD: 58 };

export const SCOPES = { c8: C8, c11: C11, acf8: ACF8, edge8: EDGE8, edge11: EDGE11 };

// Further tubes for the plugin presets. Optical data from the published specifications (aperture,
// focal length, obstruction; primary f/2, the 9.25" f/2.5); the mechanical data are scaled from
// the 8" and 11" and only need to be plausible: the screw advice converges in a few rounds even
// with a 20 % error in the sensitivity.
export const C6 = {
  ...C8, name: 'SCT 6" f/10 (classic)', key: 'c6',
  D: 152.4, F: 1500, f1: 304.8, b: 140, secGap: 10, obsD: 57, obsLen: 8, secD: 50, priD: 162, holeD: 40,
  bafID: 32, bafOD: 37, bafZ: 90, bafZ2: -16, portD: 38, portZ: -40, secPivot: 10, corrT: 3.5,
  secondaryScrews: { radius: 11, pitch: 0.5, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};
export const C925 = {
  ...C8, name: 'SCT 9.25" f/10 (classic)', key: 'c925',
  D: 235, F: 2350, f1: 587.5, b: 175, secGap: 14, obsD: 85, obsLen: 11, secD: 76, priD: 247, holeD: 56,
  bafID: 46, bafOD: 52, bafZ: 150, bafZ2: -22, portD: 46, portZ: -50, secPivot: 13, corrT: 4.5,
  secondaryScrews: { radius: 15, pitch: 0.5, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};
export const C14 = {
  ...C11, name: 'SCT 14" f/11 (classic)', key: 'c14',
  D: 355.6, F: 3910, f1: 711.2, b: 230, secGap: 18, obsD: 114, obsLen: 14, secD: 104, priD: 370, holeD: 80,
  bafID: 64, bafOD: 72, bafZ: 210, bafZ2: -30, portD: 64, portZ: -65, secPivot: 16, corrT: 6.0,
  secondaryScrews: { radius: 19, pitch: 0.5, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};
export const EDGE925 = { ...C925, name: 'SCT 9.25" f/10 EdgeHD type', key: 'edge925', type: 'edge', lens: { ...EDGE_LENS, z: -6, t1: 5.5, gap: 13, t2: 4.5, clearD: 52 }, bafID: 52, portD: 54 };
export const EDGE14 = { ...C14, name: 'SCT 14" f/11 EdgeHD type', key: 'edge14', type: 'edge', lens: { ...EDGE_LENS, z: -10, t1: 7, gap: 18, t2: 6, clearD: 68, field: 26 }, bafID: 68, portD: 70 };
export const ACF10 = {
  ...C11, name: 'SCT 10" f/10 aplanatic (ACF type)', key: 'acf10', type: 'acf',
  D: 254, F: 2500, f1: 508, b: 180, secGap: 14, obsD: 92, obsLen: 11, secD: 80, priD: 266, holeD: 60,
  bafID: 48, bafOD: 54, bafZ: 160, bafZ2: -24, portD: 48, portZ: -52, secPivot: 13, corrT: 4.8,
  secondaryScrews: { radius: 15, pitch: 0.794, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};
export const ACF12 = {
  ...C11, name: 'SCT 12" f/10 aplanatic (ACF type)', key: 'acf12', type: 'acf',
  D: 304.8, F: 3048, f1: 609.6, b: 200, secGap: 16, obsD: 104, obsLen: 13, secD: 92, priD: 318, holeD: 70,
  bafID: 56, bafOD: 62, bafZ: 185, bafZ2: -27, portD: 56, portZ: -58, secPivot: 15, corrT: 5.5,
  secondaryScrews: { radius: 17, pitch: 0.794, angles: [90, -30, -150], labels: ['1', '2', '3'] },
};
export const ACF14 = { ...C14, name: 'SCT 14" f/10 aplanatic (ACF type)', key: 'acf14', type: 'acf', F: 3556, b: 220, obsD: 120, secondaryScrews: { ...C14.secondaryScrews, pitch: 0.794 } };

/** Presets offered by the plugin (the study used c8, c11, acf8, edge8, edge11). */
export const PRESETS = { c6: C6, c8: C8, c925: C925, c11: C11, c14: C14, edge8: EDGE8, edge925: EDGE925, edge11: EDGE11, edge14: EDGE14, acf8: ACF8, acf10: ACF10, acf12: ACF12, acf14: ACF14 };

export const ZERO_STATE = {
  sTiltX: 0, sTiltY: 0,     // secondary rotation about x / y (rad), about its pivot (collimation screws)
  sDecX: 0, sDecY: 0,       // secondary decentre on the plate (mm)
  pTiltX: 0, pTiltY: 0,     // primary rotation about x / y (rad), about its pivot (mirror flop / shift)
  pDecX: 0, pDecY: 0,       // primary decentre (mm)
  pZ: 0,                    // primary axial position (mm, + = towards the secondary): focusing
  cDecX: 0, cDecY: 0,       // corrector plate decentre (mm), carries the secondary and its holder
  cTiltX: 0, cTiltY: 0,     // corrector plate tilt (rad), about the plate centre
  lDecX: 0, lDecY: 0,       // corrector lens group decentre (mm)
  lTiltX: 0, lTiltY: 0,     // corrector lens group tilt (rad), about its first vertex
  camTiltX: 0, camTiltY: 0, // camera tilt (rad), about the sensor centre
  camDecX: 0, camDecY: 0,   // sensor decentre (mm)
  focus: 0,                 // sensor displacement from the design focus (mm), + = extrafocal
};

// ---------- design ----------
const designCache = new Map();

/** Paraxial two-mirror layout (spherical mirrors) from F, f1, b. */
export function layout(sc) {
  const m = sc.F / sc.f1;
  const d = (sc.F - sc.b) / (m + 1);
  const p = sc.f1 - d, q = d + sc.b;
  return { m, d, p, q, R1: 2 * sc.f1, R2: 2 * q / (m - 1) };
}

/** Optical prescription of a scope (cached): plate coefficients, mirrors, lenses, image plane. */
export function design(sc) {
  // The sensor rotation is not part of the optics: the plate scale and the solve residuals are taken in the
  // sensor frame, so the design is solved for camRot = 0. The key holds everything the solve reads.
  if (sc.camRot) sc = { ...sc, camRot: 0 };
  const key = JSON.stringify([sc.type, sc.D, sc.F, sc.f1, sc.b, sc.corrT, sc.corrN, sc.neutral, sc.secGap, sc.obsD, sc.lens, sc.K2 ?? null, sc.lensCurv ?? null, sc.edgeDesign ?? null]);
  if (designCache.has(key)) return designCache.get(key);
  const L = layout(sc);
  const des = { ...L, K1: 0, K2: sc.K2 ?? 0, a4: 0, a6: 0, zImg: -sc.b, lensCurv: null };
  des.zc = L.d + sc.secGap;                  // inner (aspheric) face of the plate
  des.zStop = des.zc + sc.corrT;             // front face = aperture stop = entrance pupil plane
  const solver = new DesignSolver(sc, des);
  const plate = () => (sc.type === 'acf' ? solver.solve(['a4', 'a6', 'K2', 'zImg'], { coma: true }) : solver.solve(['a4', 'a6', 'zImg'], { coma: false }));
  // The neutral zone gives the plate a weak positive power that the secondary magnifies (m^2):
  // mirror spacing d and secondary radius R2 are re-solved so that the focal length is F and the
  // focus lies b behind the primary vertex, as in the commercial tubes.
  const miss = (d, R2) => {
    des.d = d; des.R2 = R2; des.zc = d + sc.secGap; des.zStop = des.zc + sc.corrT;
    plate();
    const t = new SCTelescope({ ...sc, lens: null }, {}, { ...des, lensCurv: null });
    return [t.efl - sc.F, des.zImg + sc.b];
  };
  for (let it = 0; it < 8; it++) {
    const d = des.d, R2 = des.R2, f0 = miss(d, R2);
    if (Math.hypot(f0[0], f0[1]) < 1e-4) break;
    const fd = miss(d + 0.01, R2), fr = miss(d, R2 + 0.01);
    const J = [(fd[0] - f0[0]) / 0.01, (fr[0] - f0[0]) / 0.01, (fd[1] - f0[1]) / 0.01, (fr[1] - f0[1]) / 0.01];
    const det = J[0] * J[3] - J[1] * J[2];
    const dd = -(J[3] * f0[0] - J[1] * f0[1]) / det, dr = -(-J[2] * f0[0] + J[0] * f0[1]) / det;
    miss(d + dd, R2 + dr);
  }
  if (sc.type === 'edge') {
    if (sc.edgeDesign) Object.assign(des, sc.edgeDesign, { lensCurv: [...sc.edgeDesign.lensCurv] });
    else solver.solveEdge();
    des.zc = des.d + sc.secGap; des.zStop = des.zc + sc.corrT;
  }
  designCache.set(key, des);
  return des;
}

// Damped least squares on traced rays for the plate (and the conic / the lenses)
class DesignSolver {
  constructor(sc, des) { this.sc = sc; this.des = des; }

  tel() { return new SCTelescope(this.sc, {}, this.des); }

  // transverse errors at the image plane z = zImg: on-axis fan (spherical aberration), coma at a
  // small field angle (ring centroid - chief ray), and for the edge design the spots over the field
  residuals(opts) {
    const t = this.tel(), sc = this.sc, a = sc.D / 2, out = [];
    const eps = sc.obsD / sc.D;
    const r0 = [0, 0, 1];
    for (let i = 0; i < 14; i++) {
      const rho = eps + (1 - eps) * (i + 0.5) / 14;
      const o = [0, 0, 0, 0];
      if (t.tracePupil(rho * a, 0, r0, 0, o) !== 0) { out.push(1); continue; }
      out.push(o[0] * 1e3); // um
    }
    if (opts.coma) {
      const th = 0.25 * Math.PI / 180, u = [0, Math.sin(th), Math.cos(th)];
      const ch = [0, 0, 0, 0]; t.tracePupil(0, 0, u, 0, ch);
      for (const rho of [1, 0.7]) {
        let my = 0;
        for (let k = 0; k < 16; k++) {
          const ph = 2 * Math.PI * k / 16, o = [0, 0, 0, 0];
          t.tracePupil(rho * a * Math.cos(ph), rho * a * Math.sin(ph), u, 0, o);
          my += o[1] / 16;
        }
        out.push((my - ch[1]) * 1e3 * 3);
      }
    }
    return out;
  }

  get(name) { return name === 'zImg' ? this.des.zImg : name === 'K2' ? this.des.K2 : this.des[name]; }
  set(name, v) { this.des[name] = v; }

  solve(names, opts, iters = 12) {
    const scale = { a4: 1e-9, a6: 1e-14, zImg: 1, K2: 0.1 };
    for (let it = 0; it < iters; it++) {
      const r = this.residuals(opts);
      const J = names.map((nm) => {
        const h = scale[nm] * 1e-3, v = this.get(nm);
        this.set(nm, v + h); const rp = this.residuals(opts);
        this.set(nm, v - h); const rm = this.residuals(opts);
        this.set(nm, v);
        return rp.map((x, i) => (x - rm[i]) / (2 * h) * scale[nm]);
      });
      const dx = lmStep(J, r, 1e-6);
      let ch = 0;
      names.forEach((nm, i) => { this.set(nm, this.get(nm) + dx[i] * scale[nm]); ch += Math.abs(dx[i]); });
      if (ch < 1e-7) break;
    }
    return Math.sqrt(this.residuals(opts).reduce((s, x) => s + x * x, 0) / this.residuals(opts).length);
  }

  // EdgeHD type: plate (a4, a6), four lens curvatures, mirror spacing d and secondary radius R2
  // for the smallest spots on a flat sensor over the design field, with the focal length held at F
  // and the focus at b behind the primary vertex (the lens group has power, so the mirrors differ
  // from the classic layout)
  edgeResiduals() {
    const des = this.des;
    des.zc = des.d + this.sc.secGap; des.zStop = des.zc + this.sc.corrT;
    const t = this.tel(), sc = this.sc, a = sc.D / 2, out = [];
    const eps = sc.obsD / sc.D;
    const Fn = sc.F, hmax = sc.lens.field;
    out.push((t.efl - sc.F) * 20);
    for (const c of des.lensCurv) out.push(Math.max(0, Math.abs(c) - 1 / 25) * 1e4);
    const fields = [0, 0.35, 0.6, 0.8, 1.0];
    for (const f of fields) {
      const th = f * hmax / Fn, u = [0, Math.sin(th), Math.cos(th)];
      const pts = [];
      for (const rho of [eps + 0.05, 0.55, 0.75, 0.9, 1.0]) for (let k = 0; k < 8; k++) {
        const ph = 2 * Math.PI * (k + 0.5) / 8, o = [0, 0, 0, 0];
        if (t.tracePupil(rho * a * Math.cos(ph), rho * a * Math.sin(ph), u, 0, o) !== 0) { pts.push(null); continue; }
        pts.push([o[0], o[1]]);
      }
      const ok = pts.filter(Boolean);
      const mx = ok.reduce((s, p) => s + p[0], 0) / ok.length, my = ok.reduce((s, p) => s + p[1], 0) / ok.length;
      const w = f === 0 ? 2 : 1;
      for (const p of pts) { if (!p) { out.push(5, 5); continue; } out.push((p[0] - mx) * 1e3 * w, (p[1] - my) * 1e3 * w); }
    }
    return out;
  }

  solveEdge() {
    const des = this.des, sc = this.sc;
    // start from the classic layout (plate solved), lens group weak and negative; several starts
    des.zImg = -sc.b;
    const base = { a4: des.a4, a6: des.a6, d: des.d, R2: des.R2 };
    const starts = [[1 / 120, -1 / 300, -1 / 60, -1 / 400], [1 / 200, 1 / 200, -1 / 80, 1 / 500], [-1 / 100, -1 / 60, -1 / 300, 1 / 100], [1 / 60, 1 / 300, -1 / 50, -1 / 150], [0, 0, 0, 0]];
    let best = null;
    for (const s of starts) {
      Object.assign(des, base); des.lensCurv = [...s];
      const rms = this.lm(['a4', 'a6', 'c0', 'c1', 'c2', 'c3', 'd', 'R2'], 80);
      if (Number.isFinite(rms) && (!best || rms < best.rms)) best = { rms, a4: des.a4, a6: des.a6, d: des.d, R2: des.R2, lensCurv: [...des.lensCurv] };
    }
    Object.assign(des, best);
    des.edgeRms = best.rms;
  }

  lm(names, iters) {
    const scale = { a4: 1e-9, a6: 1e-14, zImg: 1, c0: 1e-3, c1: 1e-3, c2: 1e-3, c3: 1e-3, d: 1, R2: 1 };
    const get = (nm) => (nm[0] === 'c' && nm.length === 2 ? this.des.lensCurv[+nm[1]] : this.get(nm));
    const set = (nm, v) => { if (nm[0] === 'c' && nm.length === 2) this.des.lensCurv[+nm[1]] = v; else this.set(nm, v); };
    const cost = () => { const r = this.edgeResiduals(); return r.reduce((s, x) => s + (Number.isFinite(x) ? x * x : 1e12), 0); };
    let lam = 1e-2, c = cost();
    for (let it = 0; it < iters; it++) {
      const r = this.edgeResiduals();
      const J = names.map((nm) => {
        const h = scale[nm] * 1e-3, v = get(nm);
        set(nm, v + h); const rp = this.edgeResiduals();
        set(nm, v - h); const rm = this.edgeResiduals();
        set(nm, v);
        return rp.map((x, i) => (x - rm[i]) / (2 * h) * scale[nm]);
      });
      let improved = false;
      for (let tries = 0; tries < 8; tries++) {
        const dx = lmStep(J, r, lam);
        const old = names.map(get);
        names.forEach((nm, i) => set(nm, old[i] + dx[i] * scale[nm]));
        const c2 = cost();
        if (c2 < c) { c = c2; lam = Math.max(1e-8, lam / 3); improved = true; break; }
        names.forEach((nm, i) => set(nm, old[i]));
        lam *= 4;
      }
      if (!improved) break;
    }
    const r = this.edgeResiduals();
    return Math.sqrt(c / r.length);
  }
}

// Levenberg–Marquardt step: J given as columns (J[j][i] = dr_i/dp_j)
function lmStep(J, r, lam) {
  const n = J.length;
  const A = Array.from({ length: n }, () => new Array(n).fill(0)), b = new Array(n).fill(0);
  for (let i = 0; i < n; i++) {
    for (let k = 0; k < r.length; k++) b[i] -= J[i][k] * r[k];
    for (let j = 0; j < n; j++) { let s = 0; for (let k = 0; k < r.length; k++) s += J[i][k] * J[j][k]; A[i][j] = s; }
  }
  for (let i = 0; i < n; i++) A[i][i] *= 1 + lam;
  return solve(A, b);
}

export class SCTelescope {
  constructor(scope = {}, state = {}, des = null) {
    this.sc = { ...C8, ...scope };
    this.design = des ?? design(this.sc);
    this.setState(state);
  }

  clone(stateOverride = {}) { return new SCTelescope(this.sc, { ...this.st, ...stateOverride }, this.design); }

  setState(state) {
    this.st = { ...ZERO_STATE, ...state };
    this._prepare();
    this._ref = null;
    this._M = null;
  }

  get pixMM() { return this.sc.pixel * this.sc.bin * 1e-3; }
  get width() { return Math.floor(this.sc.nx / this.sc.bin); }
  get height() { return Math.floor(this.sc.ny / this.sc.bin); }
  /** Linear central obstruction (secondary holder / aperture). */
  get obstruction() { return this.sc.obsD / this.sc.D; }
  /** for the renderer (RC naming) */
  get secBaffleD() { return this.sc.obsD; }

  _prepare() {
    const sc = this.sc, st = this.st, des = this.design;
    // corrector (plate, holder, secondary mount): about the centre of the plate
    const zcm = des.zc + sc.corrT / 2;
    this.pC = Pose.about(st.cTiltX, st.cTiltY, [0, 0, zcm], [st.cDecX, st.cDecY, 0]);
    this.plate = [prepSurface({ z0: des.zStop }), prepSurface({ z0: des.zc, a2: -2 * des.a4 * (sc.neutral * sc.D / 2) ** 2, a4: des.a4, a6: des.a6 })];
    // holder (obstruction): disc from the plate front up by obsLen, in the corrector frame
    this.holderZ = [des.zStop, des.zStop + sc.obsLen];
    // secondary: own tilt about its pivot and decentre, carried by the corrector
    const pS = Pose.about(st.sTiltX, st.sTiltY, [0, 0, des.d + sc.secPivot], [st.sDecX, st.sDecY, 0]);
    this.pS = this.pC.after(pS);
    this.sec = prepSurface({ z0: des.d, c: 1 / des.R2, K: des.K2 });
    // primary: axial focus position, tilt about its pivot, decentre
    this.pP = Pose.about(st.pTiltX, st.pTiltY, [0, 0, -sc.priPivot], [st.pDecX, st.pDecY, st.pZ]);
    this.prim = prepSurface({ z0: 0, c: 1 / des.R1, K: des.K1 });
    // corrector lenses, fixed to the baffle tube
    if (sc.lens && des.lensCurv) {
      const L = sc.lens, z1 = L.z, z2 = z1 - L.t1, z3 = z2 - L.gap, z4 = z3 - L.t2;
      this.pL = Pose.about(st.lTiltX, st.lTiltY, [0, 0, z1], [st.lDecX, st.lDecY, 0]);
      // going -z: air -> n1 -> air -> n2 -> air
      this.lens = [
        { S: prepSurface({ z0: z1, c: des.lensCurv[0] }), n1: 1, n2: L.n1 },
        { S: prepSurface({ z0: z2, c: des.lensCurv[1] }), n1: L.n1, n2: 1 },
        { S: prepSurface({ z0: z3, c: des.lensCurv[2] }), n1: 1, n2: L.n2 },
        { S: prepSurface({ z0: z4, c: des.lensCurv[3] }), n1: L.n2, n2: 1 },
      ];
    } else this.lens = null;
    // camera
    const Rc = rotYX(st.camTiltX, st.camTiltY);
    const r = sc.camRot * Math.PI / 180, cr = Math.cos(r), sr = Math.sin(r);
    this.cP = [st.camDecX, st.camDecY, des.zImg - st.focus];
    this.cN = mul(Rc, [0, 0, -1]);
    this.cU = mul(Rc, [cr, sr, 0]);
    this.cV = mul(Rc, [-sr, cr, 0]);
    this._ray = new Float64Array(6);
    this._n = [0, 0, 0];
  }

  // Trace one ray. P = start point (above the telescope), d = unit direction (travelling down).
  // flags: 1 = apply obstruction (holder, outside of the baffle tube, primary hole), 2 = apply
  // vignetting (aperture stop, mirror edges, baffle tube inside, lenses, rear port).
  // out: [u, v, du/dn, dv/dn] on the sensor (mm, in-plane slopes).
  // Returns 0 ok, else where the ray was lost: 1 obstruction, 2 primary, 3 secondary, 4 baffle/port, 5 stop/lens
  traceFrom(P, d, flags, out) {
    const sc = this.sc, des = this.design;
    const ray = this._ray, n = this._n;
    ray[0] = P[0]; ray[1] = P[1]; ray[2] = P[2]; ray[3] = d[0]; ray[4] = d[1]; ray[5] = d[2];
    // aperture stop: front cell, fixed to the tube
    if ((flags & 2) && r2AtPlane(ray, des.zStop) > (sc.D / 2) ** 2 * (1 + 1e-9)) return 5;
    // --- corrector frame: holder, plate ---
    this.pC.toLocal(ray);
    if (flags & 1) {
      const rb2 = (sc.obsD / 2) ** 2;
      for (const z of this.holderZ) if (r2AtPlane(ray, z) < rb2) return 1;
    }
    if (!hitSurface(this.plate[0], ray, n) || !refract(ray, n, 1, sc.corrN)) return 5;
    if (!hitSurface(this.plate[1], ray, n) || !refract(ray, n, sc.corrN, 1)) return 5;
    this.pC.toWorld(ray);
    // baffle tube from the outside (incoming light)
    if ((flags & 1) && r2AtPlane(ray, sc.bafZ) < (sc.bafOD / 2) ** 2) return 1;
    // --- primary ---
    this.pP.toLocal(ray);
    if (!hitSurface(this.prim, ray, n)) return 2;
    {
      const r2 = ray[0] * ray[0] + ray[1] * ray[1];
      if ((flags & 2) && r2 > (sc.priD / 2) ** 2) return 2;
      if ((flags & 1) && r2 < (sc.holeD / 2) ** 2) return 1;
    }
    reflect(ray, n);
    this.pP.toWorld(ray);
    // --- secondary ---
    this.pS.toLocal(ray);
    if (!hitSurface(this.sec, ray, n)) return 3;
    if ((flags & 2) && ray[0] * ray[0] + ray[1] * ray[1] > (sc.secD / 2) ** 2) return 3;
    reflect(ray, n);
    this.pS.toWorld(ray);
    if (!(ray[5] < 0)) return 3;
    // --- baffle tube (inside) ---
    if (flags & 2) {
      const rb2 = (sc.bafID / 2) ** 2;
      if (r2AtPlane(ray, sc.bafZ) > rb2 || r2AtPlane(ray, sc.bafZ2) > rb2) return 4;
    }
    // --- corrector lenses ---
    if (this.lens) {
      this.pL.toLocal(ray);
      const rl2 = (sc.lens.clearD / 2) ** 2;
      for (const L of this.lens) {
        if (!hitSurface(L.S, ray, n)) return 5;
        if ((flags & 2) && ray[0] * ray[0] + ray[1] * ray[1] > rl2) return 5;
        if (!refract(ray, n, L.n1, L.n2)) return 5;
      }
      this.pL.toWorld(ray);
    }
    // --- rear port ---
    if ((flags & 2) && r2AtPlane(ray, sc.portZ) > (sc.portD / 2) ** 2) return 4;
    // --- sensor ---
    const cn = this.cN, cp = this.cP;
    const dn = ray[3] * cn[0] + ray[4] * cn[1] + ray[5] * cn[2];
    const t2 = ((cp[0] - ray[0]) * cn[0] + (cp[1] - ray[1]) * cn[1] + (cp[2] - ray[2]) * cn[2]) / dn;
    const hx = ray[0] + t2 * ray[3] - cp[0], hy = ray[1] + t2 * ray[4] - cp[1], hz = ray[2] + t2 * ray[5] - cp[2];
    out[0] = hx * this.cU[0] + hy * this.cU[1] + hz * this.cU[2];
    out[1] = hx * this.cV[0] + hy * this.cV[1] + hz * this.cV[2];
    const du = ray[3] * this.cU[0] + ray[4] * this.cU[1] + ray[5] * this.cU[2];
    const dv = ray[3] * this.cV[0] + ray[4] * this.cV[1] + ray[5] * this.cV[2];
    out[2] = du / dn; out[3] = dv / dn;
    return 0;
  }

  // Ray from a star in direction u (unit vector to the star) that would cross the entrance pupil
  // plane (front face of the plate, z = zStop) at (px, py) if it were not deflected.
  tracePupil(px, py, u, flags, out) {
    const L = 300 / u[2], z0 = this.design.zStop;
    const P = [px + u[0] * L, py + u[1] * L, z0 + u[2] * L];
    return this.traceFrom(P, [-u[0], -u[1], -u[2]], flags, out);
  }

  imageOf(u) {
    const out = [0, 0, 0, 0];
    this.tracePupil(0, 0, u, 0, out);
    return [out[0], out[1]];
  }

  plateScale() {
    if (this._M) return this._M;
    const ref = this.refSystem();
    const h = 1e-4;
    const q0 = ref.imageOf([0, 0, 1]);
    const qx = ref.imageOf(norm([h, 0, 1]));
    const qy = ref.imageOf(norm([0, h, 1]));
    const M = [(qx[0] - q0[0]) / h, (qy[0] - q0[0]) / h, (qx[1] - q0[1]) / h, (qy[1] - q0[1]) / h];
    const det = M[0] * M[3] - M[1] * M[2];
    this._M = { M, Minv: [M[3] / det, -M[1] / det, -M[2] / det, M[0] / det] };
    return this._M;
  }

  /** Effective focal length of the aligned design (mm), independent of the sensor rotation. */
  get efl() { const M = this.plateScale().M; return Math.sqrt(Math.abs(M[0] * M[3] - M[1] * M[2])); }

  directionFor(q) {
    const { Minv } = this.plateScale();
    let ax = Minv[0] * q[0] + Minv[1] * q[1], ay = Minv[2] * q[0] + Minv[3] * q[1];
    for (let i = 0; i < 8; i++) {
      const qq = this.imageOf(norm([ax, ay, 1]));
      const eu = q[0] - qq[0], ev = q[1] - qq[1];
      ax += Minv[0] * eu + Minv[1] * ev; ay += Minv[2] * eu + Minv[3] * ev;
      if (Math.abs(eu) + Math.abs(ev) < 1e-9) break;
    }
    return norm([ax, ay, 1]);
  }

  refSystem() {
    if (!this._ref) {
      const allZero = Object.keys(ZERO_STATE).every((k) => this.st[k] === 0);
      this._ref = allZero ? this : new SCTelescope(this.sc, {}, this.design);
    }
    return this._ref;
  }

  traceStar(u, pupil, opts = {}) {
    const flags = opts.flags ?? 3;
    const n = pupil.n;
    const U = new Float64Array(n), V = new Float64Array(n), SU = new Float64Array(n), SV = new Float64Array(n);
    const ok = new Uint8Array(n);
    const out = [0, 0, 0, 0];
    for (let i = 0; i < n; i++) {
      const code = this.tracePupil(pupil.x[i], pupil.y[i], u, flags, out);
      if (code === 0) { U[i] = out[0]; V[i] = out[1]; SU[i] = out[2]; SV[i] = out[3]; ok[i] = 1; }
    }
    return { u: U, v: V, su: SU, sv: SV, ok, n, chief: this.imageOf(u) };
  }

  // Best-focus offset (focus coordinate, mm) at sensor position q: where the rms spot of a pupil
  // ring is smallest
  bestFocusAt(q, ring = null) {
    const u = this.directionFor(q);
    const r = ring ?? makeRing(this.sc.D / 2 * 0.8, 24);
    const tr = this.traceStar(u, r, { flags: 0 });
    let mu = 0, mv = 0, msu = 0, msv = 0, n = 0;
    for (let i = 0; i < tr.n; i++) if (tr.ok[i]) { mu += tr.u[i]; mv += tr.v[i]; msu += tr.su[i]; msv += tr.sv[i]; n++; }
    mu /= n; mv /= n; msu /= n; msv /= n;
    let num = 0, den = 0;
    for (let i = 0; i < tr.n; i++) if (tr.ok[i]) {
      const a = tr.u[i] - mu, b = tr.v[i] - mv, c = tr.su[i] - msu, d = tr.sv[i] - msv;
      num += a * c + b * d; den += c * c + d * d;
    }
    return this.st.focus - num / den;
  }

  /** Primary position pZ (mm) that puts the sensor `defocus` mm away from best focus at the sensor
   *  centre (+ = extrafocal), the sensor itself staying where it is. */
  primaryForDefocus(defocus, q = [0, 0]) {
    const f = (pZ) => this.clone({ pZ }).bestFocusAt(q) - this.st.focus + defocus; // = 0 when sensor - best = defocus
    let x0 = this.st.pZ, f0 = f(x0), x1 = x0 + 0.01, f1 = f(x1);
    for (let i = 0; i < 20 && Math.abs(f1) > 1e-7; i++) {
      const x2 = x1 - f1 * (x1 - x0) / (f1 - f0);
      x0 = x1; f0 = f1; x1 = x2; f1 = f(x1);
    }
    return x1;
  }

  focalSurface(frac = 0.8, n = 5) {
    const W = this.width * this.pixMM / 2 * frac, H = this.height * this.pixMM / 2 * frac;
    const ring = makeRing(this.sc.D / 2 * 0.8, 24);
    const rows = [], rhs = [];
    for (let i = 0; i < n; i++) for (let j = 0; j < n; j++) {
      const q = [-W + 2 * W * i / (n - 1), -H + 2 * H * j / (n - 1)];
      rows.push([1, q[0], q[1], q[0] * q[0] + q[1] * q[1]]);
      rhs.push(this.bestFocusAt(q, ring));
    }
    const sol = lstsq(rows, rhs);
    return { piston: sol[0], tilt: [sol[1], sol[2]], curv: sol[3] };
  }

  // Geometric donut of the star imaged at q: outer rim (edge of the aperture stop) and inner edge
  // (shadow of the secondary holder) traced as pupil rings, sensor moved by +-dz about the local
  // best focus. Per focus side: rim centre, radius, m = 2 rim harmonic, hole offset (sensor mm).
  geoDonut(q, dz = 3, nRing = 48, f0 = null) {
    const u = this.directionFor(q);
    const a = this.sc.D / 2;
    const outer = makeRing(a * 0.9995, nRing), inner = makeRing(this.sc.obsD / 2 * 1.0005, nRing);
    // the inner edge: rays grazing the holder (middle of its length), projected along the star
    // direction into the pupil plane
    const zs = this.design.zStop;
    const hc = this.pC.point([0, 0, (this.holderZ[0] + this.holderZ[1]) / 2]);
    for (let i = 0; i < nRing; i++) {
      inner.x[i] += hc[0] - u[0] / u[2] * (hc[2] - zs);
      inner.y[i] += hc[1] - u[1] / u[2] * (hc[2] - zs);
    }
    const fb = f0 ?? this.bestFocusAt(q);
    const res = {};
    for (const s of [1, -1]) {
      const t = this.clone({ focus: fb + s * dz });
      const ro = t.traceStar(u, outer, { flags: 0 }), ri = t.traceStar(u, inner, { flags: 0 });
      const co = ringFit(ro), ci = ringFit(ri);
      res[s > 0 ? 'extra' : 'intra'] = { c: [co.cx, co.cy], R: co.R, e2: co.e2, hole: [ci.cx - co.cx, ci.cy - co.cy], r: ci.R };
    }
    return res;
  }

  // Ground-truth observables of the (misaligned) system in the sensor frame, measured as the image
  // analysis does (sigma-even / sigma-odd parts of the donut geometry at +-dz):
  //   coma:    field-constant coma = sigma-even hole offset of a donut at the sensor centre (mm)
  //   comaK:   field-linear coma, h_even = K q + c0 fitted over the field; k = isotropic part
  //            (radial coma of a classic SCT, zero for an aplanat); comaFree = -c0 / k (mm)
  //   astig:   sigma-odd m = 2 rim harmonic A(q) = alpha q^2 + beta q + gamma (complex)
  //   T:       focal-plane tilt (rad), focus0: best-focus piston, curv: field curvature (1/mm)
  //   H, G:    shadow parallax of the holder (sigma-odd hole offset per unit R/a)
  truth(opts = {}) {
    const o = { frac: 0.8, n: 5, dz: 3, ...opts };
    const fs = this.focalSurface(o.frac, o.n);
    const W = this.width * this.pixMM / 2 * o.frac, H = this.height * this.pixMM / 2 * o.frac;
    const samples = [];
    for (let i = 0; i < o.n; i++) for (let j = 0; j < o.n; j++) {
      const q = [-W + 2 * W * i / (o.n - 1), -H + 2 * H * j / (o.n - 1)];
      const f0 = fs.piston + fs.tilt[0] * q[0] + fs.tilt[1] * q[1] + fs.curv * (q[0] ** 2 + q[1] ** 2);
      samples.push({ q, g: this.geoDonut(q, o.dz, 48, f0) });
    }
    const ast = fitAstig(samples.map((s) => ({ q: s.q, A: [(s.g.extra.e2[0] - s.g.intra.e2[0]) / 2, (s.g.extra.e2[1] - s.g.intra.e2[1]) / 2] })));
    const c = samples[Math.floor(samples.length / 2)].g;
    const coma = [(c.extra.hole[0] + c.intra.hole[0]) / 2, (c.extra.hole[1] + c.intra.hole[1]) / 2];
    // sigma-even hole field: K q + c0 (+ isotropic: k q + c0)
    const rowsK = [], hu = [], hv = [];
    for (const s of samples) {
      rowsK.push([s.q[0], s.q[1], 1]);
      hu.push((s.g.extra.hole[0] + s.g.intra.hole[0]) / 2);
      hv.push((s.g.extra.hole[1] + s.g.intra.hole[1]) / 2);
    }
    const ku = lstsq(rowsK, hu), kv = lstsq(rowsK, hv);
    const K = [ku[0], ku[1], kv[0], kv[1]], kIso = (K[0] + K[3]) / 2;
    const c0 = [ku[2], kv[2]];
    const comaFree = Math.abs(kIso) > 1e-9 ? [-c0[0] / kIso, -c0[1] / kIso] : [NaN, NaN];
    // shadow parallax: sigma-odd hole offset per unit R/a, linear over the field -> H
    const a = this.sc.D / 2;
    const rows = [], ru = [], rv = [];
    for (const s of samples) {
      const rho = (s.g.extra.R + s.g.intra.R) / 2 / a;
      rows.push([s.q[0], s.q[1], 1]);
      ru.push((s.g.extra.hole[0] - s.g.intra.hole[0]) / 2 / rho);
      rv.push((s.g.extra.hole[1] - s.g.intra.hole[1]) / 2 / rho);
    }
    const pu = lstsq(rows, ru), pv = lstsq(rows, rv);
    const G = [pu[0], pu[1], pv[0], pv[1]], g0 = [pu[2], pv[2]];
    const det = G[0] * G[3] - G[1] * G[2];
    const Hs = Math.abs(det) > 1e-12 ? [-(G[3] * g0[0] - G[1] * g0[1]) / det, -(-G[2] * g0[0] + G[0] * g0[1]) / det] : [NaN, NaN];
    return {
      coma, c0, K, kIso, comaFree, astig: ast, alpha: ast.alpha, beta: ast.beta, gamma: ast.gamma, centre: ast.centre,
      T: fs.tilt, focus0: fs.piston, curv: fs.curv, H: Hs, G, g0, chief: this.imageOf([0, 0, 1]),
    };
  }
}

// ---------- helpers (shared with the RC project) ----------
const cmul = (a, b) => [a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0]];
const cdiv = (a, b) => { const d = b[0] * b[0] + b[1] * b[1]; return [(a[0] * b[0] + a[1] * b[1]) / d, (a[1] * b[0] - a[0] * b[1]) / d]; };

// Least-squares fit of the astigmatism field A(q) = alpha q^2 + beta q + gamma, all complex
export function fitAstig(samples, opts = {}) {
  const rows = [], rhs = [], w = [];
  for (const s of samples) {
    const q = s.q, q2 = cmul(q, q);
    rows.push([q2[0], -q2[1], q[0], -q[1], 1, 0]); rhs.push(s.A[0]); w.push(s.w ?? 1);
    rows.push([q2[1], q2[0], q[1], q[0], 0, 1]); rhs.push(s.A[1]); w.push(s.w ?? 1);
  }
  const p = lstsq(rows, rhs, w);
  const alpha = [p[0], p[1]], beta = [p[2], p[3]], gamma = [p[4], p[5]];
  const centre = cdiv(beta, cmul([-2, 0], alpha));
  return { alpha, beta, gamma, centre, cov: opts.cov ? lstsqCov(rows, w) : null };
}

// Circle centre, radius and m = 2 radius harmonic of traced ring points
function ringFit(tr) {
  let cx = 0, cy = 0, n = 0;
  for (let i = 0; i < tr.n; i++) if (tr.ok[i]) { cx += tr.u[i]; cy += tr.v[i]; n++; }
  cx /= n; cy /= n;
  let p = null;
  for (let it = 0; it < 6; it++) {
    const rows = [], rhs = [];
    for (let i = 0; i < tr.n; i++) {
      if (!tr.ok[i]) continue;
      const dx = tr.u[i] - cx, dy = tr.v[i] - cy, ph = Math.atan2(dy, dx);
      rows.push([1, Math.cos(ph), Math.sin(ph), Math.cos(2 * ph), Math.sin(2 * ph)]);
      rhs.push(Math.hypot(dx, dy));
    }
    p = lstsq(rows, rhs);
    cx += p[1]; cy += p[2];
    if (Math.abs(p[1]) + Math.abs(p[2]) < 1e-10) break;
  }
  return { cx, cy, R: p[0], e2: [p[3], p[4]] };
}

export function makeRing(r, n) {
  const x = new Float64Array(n), y = new Float64Array(n);
  for (let i = 0; i < n; i++) { const a = 2 * Math.PI * i / n; x[i] = r * Math.cos(a); y[i] = r * Math.sin(a); }
  return { x, y, n };
}

export function makePupil(R, n, r0 = 0) {
  const x = new Float64Array(n), y = new Float64Array(n);
  const ga = Math.PI * (3 - Math.sqrt(5));
  for (let i = 0; i < n; i++) {
    const r = Math.sqrt(r0 * r0 + (R * R - r0 * r0) * (i + 0.5) / n), a = i * ga;
    x[i] = r * Math.cos(a); y[i] = r * Math.sin(a);
  }
  return { x, y, n, R, r0 };
}

export function lstsq(rows, rhs, weights = null) {
  const m = rows[0].length;
  const A = Array.from({ length: m }, () => new Float64Array(m));
  const b = new Float64Array(m);
  for (let k = 0; k < rows.length; k++) {
    const w = weights ? weights[k] : 1, r = rows[k];
    for (let i = 0; i < m; i++) {
      b[i] += w * r[i] * rhs[k];
      for (let j = 0; j < m; j++) A[i][j] += w * r[i] * r[j];
    }
  }
  return solve(A, b);
}

export function solve(A, b) {
  const n = b.length;
  const M = A.map((r) => Float64Array.from(r)), x = Float64Array.from(b);
  for (let c = 0; c < n; c++) {
    let p = c;
    for (let r = c + 1; r < n; r++) if (Math.abs(M[r][c]) > Math.abs(M[p][c])) p = r;
    [M[c], M[p]] = [M[p], M[c]]; [x[c], x[p]] = [x[p], x[c]];
    const piv = M[c][c];
    if (Math.abs(piv) < 1e-300) continue;
    for (let r = c + 1; r < n; r++) {
      const fct = M[r][c] / piv;
      if (fct === 0) continue;
      for (let k = c; k < n; k++) M[r][k] -= fct * M[c][k];
      x[r] -= fct * x[c];
    }
  }
  for (let c = n - 1; c >= 0; c--) {
    let s = x[c];
    for (let k = c + 1; k < n; k++) s -= M[c][k] * x[k];
    x[c] = s / M[c][c];
  }
  return Array.from(x);
}

export function lstsqCov(rows, weights = null) {
  const m = rows[0].length;
  const A = Array.from({ length: m }, () => new Float64Array(m));
  for (let k = 0; k < rows.length; k++) {
    const w = weights ? weights[k] : 1, r = rows[k];
    for (let i = 0; i < m; i++) for (let j = 0; j < m; j++) A[i][j] += w * r[i] * r[j];
  }
  const inv = [];
  for (let i = 0; i < m; i++) { const e = new Array(m).fill(0); e[i] = 1; inv.push(solve(A, e)); }
  return inv;
}
