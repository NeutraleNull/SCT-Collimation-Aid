// Image analysis: background, detection, donut fitting (rim, shadow, edge width).
// Pixel convention: pixel (i, j) covers [i, i+1) x [j, j+1); its centre is (i + 0.5, j + 0.5).

// ---------- background ----------
export function estimateBackground(data, W, H, cell = 64) {
  const nx = Math.ceil(W / cell), ny = Math.ceil(H / cell);
  const grid = new Float64Array(nx * ny);
  const buf = [];
  for (let gy = 0; gy < ny; gy++) for (let gx = 0; gx < nx; gx++) {
    buf.length = 0;
    const x0 = gx * cell, y0 = gy * cell, x1 = Math.min(W, x0 + cell), y1 = Math.min(H, y0 + cell);
    for (let y = y0; y < y1; y += 2) for (let x = x0; x < x1; x += 2) buf.push(data[y * W + x]);
    buf.sort((a, b) => a - b);
    // clip the bright tail (stars) once
    const med = buf[buf.length >> 1];
    const mad = buf[Math.floor(buf.length * 0.75)] - buf[Math.floor(buf.length * 0.25)];
    let s = 0, n = 0;
    for (const v of buf) if (v < med + 2 * mad) { s += v; n++; }
    // mode estimate (Pearson): 3 med - 2 mean of clipped values. A flat cell (mad = 0, e.g. a
    // constant border or a clipped region) has no value below the median: fall back to it.
    const mean = n > 0 ? s / n : med;
    grid[gy * nx + gx] = Math.min(med, 3 * med - 2 * mean);
  }
  // median filter the grid 3x3 to kill cells dominated by bright donuts
  const g2 = new Float64Array(nx * ny);
  for (let gy = 0; gy < ny; gy++) for (let gx = 0; gx < nx; gx++) {
    const v = [];
    for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
      const X = gx + dx, Y = gy + dy;
      if (X >= 0 && Y >= 0 && X < nx && Y < ny) v.push(grid[Y * nx + X]);
    }
    v.sort((a, b) => a - b);
    g2[gy * nx + gx] = v[v.length >> 1];
  }
  const bg = (x, y) => {
    const fx = Math.min(Math.max((x - cell / 2) / cell, 0), nx - 1), fy = Math.min(Math.max((y - cell / 2) / cell, 0), ny - 1);
    const ix = Math.min(Math.floor(fx), nx - 2 < 0 ? 0 : nx - 2), iy = Math.min(Math.floor(fy), ny - 2 < 0 ? 0 : ny - 2);
    const tx = nx > 1 ? fx - ix : 0, ty = ny > 1 ? fy - iy : 0;
    const g = (a, b) => g2[Math.min(b, ny - 1) * nx + Math.min(a, nx - 1)];
    return (1 - tx) * (1 - ty) * g(ix, iy) + tx * (1 - ty) * g(ix + 1, iy) + (1 - tx) * ty * g(ix, iy + 1) + tx * ty * g(ix + 1, iy + 1);
  };
  // noise from the background-subtracted samples
  const res = [];
  const step = Math.max(1, Math.floor((W * H) / 200000));
  for (let i = 0; i < W * H; i += step) { const x = i % W, y = (i / W) | 0; res.push(data[i] - bg(x + 0.5, y + 0.5)); }
  res.sort((a, b) => a - b);
  const med = res[res.length >> 1];
  const absd = res.map((v) => Math.abs(v - med)).sort((a, b) => a - b);
  const sigma = 1.4826 * absd[absd.length >> 1];
  return { bg, sigma };
}

export function subtractBackground(data, W, H, cell = 64) {
  const { bg, sigma } = estimateBackground(data, W, H, cell);
  const out = new Float32Array(W * H);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) out[y * W + x] = data[y * W + x] - bg(x + 0.5, y + 0.5);
  return { img: out, sigma };
}

// ---------- detection ----------
function boxBlur(img, W, H, r) {
  const tmp = new Float32Array(W * H), out = new Float32Array(W * H);
  const n = 2 * r + 1;
  for (let y = 0; y < H; y++) {
    let s = 0;
    for (let x = -r; x <= r; x++) s += img[y * W + Math.min(W - 1, Math.max(0, x))];
    for (let x = 0; x < W; x++) {
      tmp[y * W + x] = s / n;
      s += img[y * W + Math.min(W - 1, x + r + 1)] - img[y * W + Math.max(0, x - r)];
    }
  }
  for (let x = 0; x < W; x++) {
    let s = 0;
    for (let y = -r; y <= r; y++) s += tmp[Math.min(H - 1, Math.max(0, y)) * W + x];
    for (let y = 0; y < H; y++) {
      out[y * W + x] = s / n;
      s += tmp[Math.min(H - 1, y + r + 1) * W + x] - tmp[Math.max(0, y - r) * W + x];
    }
  }
  return out;
}

// Returns blobs {x0,y0,x1,y1,area,flux,cx,cy,peak,rawPeak}. `peak` is measured on the
// background-subtracted image; `rawPeak` on opts.raw (the ADU frame) if given, else equals `peak`.
export function detect(img, W, H, sigma, opts = {}) {
  const o = { k: 4, blur: 2, minArea: 12, edge: 4, maxArea: 1e6, raw: null, ...opts };
  const raw = o.raw ?? img;
  const sm = boxBlur(img, W, H, o.blur);
  const thr = o.k * sigma / (2 * o.blur + 1);
  const lab = new Int32Array(W * H).fill(-1);
  const blobs = [];
  const stack = new Int32Array(W * H);
  for (let p = 0; p < W * H; p++) {
    if (sm[p] <= thr || lab[p] !== -1) continue;
    const id = blobs.length;
    let sp = 0; stack[sp++] = p; lab[p] = id;
    const b = { x0: W, y0: H, x1: 0, y1: 0, area: 0, flux: 0, sx: 0, sy: 0, peak: -Infinity, rawPeak: -Infinity };
    while (sp > 0) {
      const q = stack[--sp], x = q % W, y = (q / W) | 0;
      b.area++;
      const v = img[q]; b.flux += v; b.sx += v * (x + 0.5); b.sy += v * (y + 0.5);
      if (v > b.peak) b.peak = v;
      if (raw[q] > b.rawPeak) b.rawPeak = raw[q];
      if (x < b.x0) b.x0 = x; if (x > b.x1) b.x1 = x; if (y < b.y0) b.y0 = y; if (y > b.y1) b.y1 = y;
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
        const X = x + dx, Y = y + dy;
        if (X < 0 || Y < 0 || X >= W || Y >= H) continue;
        const r = Y * W + X;
        if (lab[r] === -1 && sm[r] > thr) { lab[r] = id; stack[sp++] = r; }
      }
    }
    b.cx = b.sx / b.flux; b.cy = b.sy / b.flux;
    blobs.push(b);
  }
  return blobs.filter((b) => b.area >= o.minArea && b.area <= o.maxArea &&
    b.x0 >= o.edge && b.y0 >= o.edge && b.x1 < W - o.edge && b.y1 < H - o.edge);
}

// ---------- helpers ----------
function bilinear(img, W, H, x, y) {
  const xc = x - 0.5, yc = y - 0.5;
  const ix = Math.floor(xc), iy = Math.floor(yc);
  if (ix < 0 || iy < 0 || ix >= W - 1 || iy >= H - 1) return NaN;
  const fx = xc - ix, fy = yc - iy, p = iy * W + ix;
  return (1 - fx) * (1 - fy) * img[p] + fx * (1 - fy) * img[p + 1] + (1 - fx) * fy * img[p + W] + fx * fy * img[p + W + 1];
}

// Circle fit for the outer rim of a donut. Vignetting only ever cuts light away, so clipped
// edge points lie *inside* the true circle. Points clearly inside are rejected (asymmetric).
// Rim model in polar coordinates around (cx, cy):
//   r(phi) = R + a2 cos 2phi + b2 sin 2phi        (centre absorbs the first harmonic)
// The m=2 term (ellipticity from astigmatism / seeing) matters when only part of the rim is
// usable: a circle fitted to part of an ellipse has a biased radius.
export function fitRimFourier(xs, ys, keep, c0, m2 = true) {
  let cx = c0.cx, cy = c0.cy;
  let p = null, rms = 0, used = 0, cov = null;
  const basis = (ph) => (m2 ? [1, Math.cos(ph), Math.sin(ph), Math.cos(2 * ph), Math.sin(2 * ph)] : [1, Math.cos(ph), Math.sin(ph)]);
  for (let it = 0; it < 12; it++) {
    const rows = [], rhs = [];
    for (let i = 0; i < xs.length; i++) {
      if (!keep[i]) continue;
      const dx = xs[i] - cx, dy = ys[i] - cy;
      rows.push(basis(Math.atan2(dy, dx)));
      rhs.push(Math.hypot(dx, dy));
    }
    used = rows.length;
    if (used < (m2 ? 10 : 6)) return null;
    p = lsq(rows, rhs);
    cx += p[1]; cy += p[2];
    // residual scatter of this fit (also the error scale if the centre does not converge)
    let ss = 0;
    rows.forEach((r, k) => { let v = 0; r.forEach((a, j) => { v += a * p[j]; }); ss += (rhs[k] - v) ** 2; });
    rms = Math.sqrt(ss / Math.max(1, used - p.length));
    if (Math.abs(p[1]) + Math.abs(p[2]) < 1e-5) {
      cov = lsqCovSmall(rows);
      break;
    }
  }
  if (!cov) {
    // not converged in 12 steps: covariance at the final centre, scatter of the last fit
    const rows = [];
    for (let i = 0; i < xs.length; i++) if (keep[i]) rows.push(basis(Math.atan2(ys[i] - cy, xs[i] - cx)));
    cov = lsqCovSmall(rows);
  }
  return { cx, cy, R: p[0], e2: m2 ? [p[3], p[4]] : [0, 0], rms, ex: rms * Math.sqrt(cov[1][1]), ey: rms * Math.sqrt(cov[2][2]), eR: rms * Math.sqrt(cov[0][0]), used, n: xs.length };
}

function lsq(rows, rhs) {
  const m = rows[0].length;
  const A = Array.from({ length: m }, () => new Array(m).fill(0)), b = new Array(m).fill(0);
  rows.forEach((r, k) => { for (let i = 0; i < m; i++) { b[i] += r[i] * rhs[k]; for (let j = 0; j < m; j++) A[i][j] += r[i] * r[j]; } });
  return gauss(A, b);
}
function lsqCovSmall(rows) {
  const m = rows[0].length;
  const A = Array.from({ length: m }, () => new Array(m).fill(0));
  rows.forEach((r) => { for (let i = 0; i < m; i++) for (let j = 0; j < m; j++) A[i][j] += r[i] * r[j]; });
  const cols = [];
  for (let i = 0; i < m; i++) cols.push(gauss(A.map((r) => r.slice()), Array.from({ length: m }, (_, j) => (i === j ? 1 : 0))));
  return Array.from({ length: m }, (_, r) => Array.from({ length: m }, (_, c) => cols[c][r]));
}
function gauss(A, b) {
  const n = b.length;
  const M = A.map((r, i) => [...r, b[i]]);
  for (let c = 0; c < n; c++) {
    let p = c; for (let r = c + 1; r < n; r++) if (Math.abs(M[r][c]) > Math.abs(M[p][c])) p = r;
    [M[c], M[p]] = [M[p], M[c]];
    if (Math.abs(M[c][c]) < 1e-300) continue;
    for (let r = c + 1; r < n; r++) { const f = M[r][c] / M[c][c]; for (let k = c; k <= n; k++) M[r][k] -= f * M[c][k]; }
  }
  const x = new Array(n).fill(0);
  for (let c = n - 1; c >= 0; c--) { let s = M[c][n]; for (let k = c + 1; k < n; k++) s -= M[c][k] * x[k]; x[c] = s / M[c][c]; }
  return x;
}

// Vignetting only ever cuts light away: a clipped part of the rim is a chord lying *inside*
// the true rim. Strategy: repeatedly remove the most-inside edge points (with a small angular
// guard band) until the remaining points scatter like noise around the rim model.
// m2Start: fit the ellipticity (m = 2) from the start. An RC has strong astigmatism in the field
// corners (rim ellipticity of a pixel and more); a circle would call the ends of the minor axis
// "vignetted" and cut them away, which takes most of the astigmatism out of the fit.
export function fitRim(xs, ys, guardDeg = 6, maxRemove = 0.6, m2Start = true) {
  const n = xs.length;
  const keep = new Array(n).fill(true);
  const c0 = fitCircle(xs, ys);
  if (!c0) return null;
  let useM2 = m2Start;
  let c = fitRimFourier(xs, ys, keep, c0, useM2);
  if (!c) { useM2 = false; c = fitRimFourier(xs, ys, keep, c0, false); }
  if (!c) return null;
  const g = guardDeg * Math.PI / 180;
  const model = (i) => {
    const ph = Math.atan2(ys[i] - c.cy, xs[i] - c.cx);
    return Math.hypot(xs[i] - c.cx, ys[i] - c.cy) - (c.R + c.e2[0] * Math.cos(2 * ph) + c.e2[1] * Math.sin(2 * ph));
  };
  for (let it = 0; it < 60; it++) {
    const idx = [];
    for (let i = 0; i < n; i++) if (keep[i]) idx.push(i);
    const res = new Map(idx.map((i) => [i, model(i)]));
    const ang = (i) => Math.atan2(ys[i] - c.cy, xs[i] - c.cx);
    const ord = idx.slice().sort((i, j) => ang(i) - ang(j));
    const dif = [];
    for (let k = 1; k < ord.length; k++) dif.push(Math.abs(res.get(ord[k]) - res.get(ord[k - 1])));
    dif.sort((a, b) => a - b);
    const scale = Math.max(0.02, dif.length ? 1.4826 * dif[dif.length >> 1] / Math.SQRT2 : 0.1);
    let worst = -1, wr = Infinity;
    for (const i of idx) if (res.get(i) < wr) { wr = res.get(i); worst = i; }
    if (wr > -Math.max(3.5 * scale, 0.08)) {
      if (!useM2) { useM2 = true; const c2 = fitRimFourier(xs, ys, keep, c, true); if (c2) c = c2; continue; }
      break;
    }
    const aw = ang(worst);
    for (const i of idx) {
      const d = Math.abs(Math.atan2(Math.sin(ang(i) - aw), Math.cos(ang(i) - aw)));
      if (d < g || i === worst) keep[i] = false;
    }
    if (keep.filter(Boolean).length < (1 - maxRemove) * n) { c.clipFrac = 1; c.m2 = useM2; return c; }
    const c2 = fitRimFourier(xs, ys, keep, c, useM2);
    if (!c2) break;
    c = c2;
  }
  c.clipFrac = 1 - keep.filter(Boolean).length / n;
  c.m2 = useM2; // the m = 2 term (ellipticity, astigmatism) is part of this fit
  return c;
}

// Robust circle fit (algebraic start + Gauss-Newton with Tukey reweighting)
export function fitCircle(xs, ys, iters = 8) {
  const n = xs.length;
  if (n < 5) return null;
  // Kasa
  let sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sz = 0, sxz = 0, syz = 0;
  for (let i = 0; i < n; i++) {
    const x = xs[i], y = ys[i], z = x * x + y * y;
    sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y; sz += z; sxz += x * z; syz += y * z;
  }
  const A = [[sxx, sxy, sx], [sxy, syy, sy], [sx, sy, n]], b = [sxz, syz, sz];
  const s = solve3(A, b);
  let cx = s[0] / 2, cy = s[1] / 2, R = Math.sqrt(s[2] + cx * cx + cy * cy);
  const w = new Float64Array(n).fill(1);
  let used = n;
  for (let it = 0; it < iters; it++) {
    // residuals and robust weights
    const res = new Float64Array(n);
    for (let i = 0; i < n; i++) res[i] = Math.hypot(xs[i] - cx, ys[i] - cy) - R;
    const ar = Array.from(res, Math.abs).sort((a, b) => a - b);
    const mad = Math.max(1e-3, 1.4826 * ar[n >> 1]);
    const c = 4.685 * mad;
    used = 0;
    for (let i = 0; i < n; i++) { const u = res[i] / c, t = 1 - u * u; w[i] = Math.abs(u) < 1 ? t * t : 0; if (w[i] > 0) used++; } // Tukey's biweight (t * t: correctly rounded everywhere, like the C# port)
    // Gauss-Newton step
    const N = [[0, 0, 0], [0, 0, 0], [0, 0, 0]], g = [0, 0, 0];
    for (let i = 0; i < n; i++) {
      if (!w[i]) continue;
      const dx = xs[i] - cx, dy = ys[i] - cy, d = Math.hypot(dx, dy) || 1e-9;
      const J = [-dx / d, -dy / d, -1];
      const r = d - R;
      for (let a = 0; a < 3; a++) { g[a] += w[i] * J[a] * r; for (let bb = 0; bb < 3; bb++) N[a][bb] += w[i] * J[a] * J[bb]; }
    }
    const st = solve3(N, g.map((v) => -v));
    cx += st[0]; cy += st[1]; R += st[2];
    if (Math.abs(st[0]) + Math.abs(st[1]) + Math.abs(st[2]) < 1e-5) break;
  }
  // parameter errors
  const N = [[0, 0, 0], [0, 0, 0], [0, 0, 0]];
  let sw = 0, ss = 0;
  for (let i = 0; i < n; i++) {
    if (!w[i]) continue;
    const dx = xs[i] - cx, dy = ys[i] - cy, d = Math.hypot(dx, dy) || 1e-9;
    const J = [-dx / d, -dy / d, -1], r = d - R;
    for (let a = 0; a < 3; a++) for (let bb = 0; bb < 3; bb++) N[a][bb] += w[i] * J[a] * J[bb];
    sw += w[i]; ss += w[i] * r * r;
  }
  const s2 = ss / Math.max(1, sw - 3);
  const cov = inv3(N);
  return { cx, cy, R, rms: Math.sqrt(s2), ex: Math.sqrt(s2 * cov[0][0]), ey: Math.sqrt(s2 * cov[1][1]), eR: Math.sqrt(s2 * cov[2][2]), used, n };
}

function solve3(A, b) {
  const M = A.map((r, i) => [...r, b[i]]);
  for (let c = 0; c < 3; c++) {
    let p = c; for (let r = c + 1; r < 3; r++) if (Math.abs(M[r][c]) > Math.abs(M[p][c])) p = r;
    [M[c], M[p]] = [M[p], M[c]];
    for (let r = c + 1; r < 3; r++) { const f = M[r][c] / M[c][c]; for (let k = c; k < 4; k++) M[r][k] -= f * M[c][k]; }
  }
  const x = [0, 0, 0];
  for (let c = 2; c >= 0; c--) { let s = M[c][3]; for (let k = c + 1; k < 3; k++) s -= M[c][k] * x[k]; x[c] = s / M[c][c]; }
  return x;
}
function inv3(A) {
  const cols = [0, 1, 2].map((i) => solve3(A, [0, 1, 2].map((j) => (i === j ? 1 : 0))));
  return [0, 1, 2].map((r) => [0, 1, 2].map((c) => cols[c][r]));
}

// ---------- donut measurement ----------
// Measures outer rim circle, inner (obstruction) circle and ring brightness asymmetry.
export function measureDonut(img, W, H, blob, opts = {}) {
  const o = { nAng: 120, level: 0.5, smooth: 1, ...opts };
  let cx = blob.cx, cy = blob.cy;
  let R0 = ((blob.x1 - blob.x0) + (blob.y1 - blob.y0)) / 4 + 0.5;
  const R0init = R0;
  if (R0 < 5) return null;
  // smoothed local stamp for edge finding
  const pad = Math.ceil(R0 * 0.5) + 6;
  const sx0 = Math.max(0, blob.x0 - pad), sy0 = Math.max(0, blob.y0 - pad);
  const sx1 = Math.min(W - 1, blob.x1 + pad), sy1 = Math.min(H - 1, blob.y1 + pad);
  const sw = sx1 - sx0 + 1, sh = sy1 - sy0 + 1;
  let st = new Float32Array(sw * sh);
  for (let y = 0; y < sh; y++) for (let x = 0; x < sw; x++) st[y * sw + x] = img[(sy0 + y) * W + sx0 + x];
  if (o.smooth > 0) st = boxBlur(st, sw, sh, o.smooth);
  const at = (x, y) => bilinear(st, sw, sh, x - sx0, y - sy0);

  let outer = null, inner = null, ringLevel = 0, asym = [0, 0], wa = [], wv = [];
  for (let pass = 0; pass < 3; pass++) {
    const ox = [], oy = [], ix = [], iy = [];
    wa = []; wv = []; // outer edge width (20 %..80 % of the ring peak) per direction
    const rmax = R0 * 1.35 + 4, dr = 0.2;
    const nS = Math.ceil(rmax / dr);
    const prof = new Float64Array(nS);
    const peaks = [];
    for (let k = 0; k < o.nAng; k++) {
      const a = 2 * Math.PI * (k + 0.5) / o.nAng, ca = Math.cos(a), sa = Math.sin(a);
      let pmax = -Infinity, imax = 0;
      for (let i = 0; i < nS; i++) {
        const v = at(cx + i * dr * ca, cy + i * dr * sa);
        prof[i] = Number.isNaN(v) ? 0 : v;
        if (prof[i] > pmax) { pmax = prof[i]; imax = i; }
      }
      if (pmax <= 0) continue;
      peaks.push(pmax);
      const lv = o.level * pmax;
      // outer edge: from outside inwards
      const crossOut = (l) => {
        for (let i = nS - 1; i > imax; i--) {
          if (prof[i - 1] >= l && prof[i] < l) return (i - 1 + (prof[i - 1] - l) / (prof[i - 1] - prof[i])) * dr;
        }
        return NaN;
      };
      const r = crossOut(lv);
      if (Number.isFinite(r)) { ox.push(cx + r * ca); oy.push(cy + r * sa); }
      // edge width: a shaking telescope smears the rim along the direction of motion
      const w = crossOut(0.2 * pmax) - crossOut(0.8 * pmax);
      if (Number.isFinite(w)) { wa.push(a); wv.push(w); }
      // inner edge: from the centre outwards (only if the centre is dark)
      if (prof[0] < lv) {
        for (let i = 0; i < imax; i++) {
          if (prof[i] < lv && prof[i + 1] >= lv) {
            const r = (i + (lv - prof[i]) / (prof[i + 1] - prof[i])) * dr;
            ix.push(cx + r * ca); iy.push(cy + r * sa);
            break;
          }
        }
      }
    }
    outer = fitRim(ox, oy);
    if (!outer || !Number.isFinite(outer.R) || outer.R < 3 || outer.R > 2 * R0init ||
        Math.hypot(outer.cx - blob.cx, outer.cy - blob.cy) > R0init) return null;
    inner = ix.length > 12 ? fitCircle(ix, iy) : null;
    if (inner && (!Number.isFinite(inner.R) || inner.R <= 0 || inner.R > outer.R ||
        Math.hypot(inner.cx - outer.cx, inner.cy - outer.cy) > outer.R)) inner = null;
    // recentre on the inner circle for the radial sampling (holes are small and need radial rays)
    const nx = inner ? (inner.cx + outer.cx) / 2 : outer.cx, ny = inner ? (inner.cy + outer.cy) / 2 : outer.cy;
    const moved = Math.hypot(nx - cx, ny - cy);
    cx = nx; cy = ny; R0 = outer.R;
    peaks.sort((a, b) => a - b);
    ringLevel = peaks.length ? peaks[peaks.length >> 1] : 0;
    if (moved < 0.02) break;
  }
  // brightness asymmetry of the ring (first Fourier harmonic of the mean ring intensity)
  if (inner) {
    const r1 = inner.R + 0.35 * (outer.R - inner.R), r2 = inner.R + 0.75 * (outer.R - inner.R);
    let a0 = 0, a1 = 0, b1 = 0, n = 0;
    for (let k = 0; k < 90; k++) {
      const a = 2 * Math.PI * (k + 0.5) / 90;
      let s = 0, m = 0;
      for (let r = r1; r <= r2; r += 0.5) { const v = bilinear(img, W, H, outer.cx + r * Math.cos(a), outer.cy + r * Math.sin(a)); if (!Number.isNaN(v)) { s += v; m++; } }
      if (!m) continue;
      s /= m; a0 += s; a1 += s * Math.cos(a); b1 += s * Math.sin(a); n++;
    }
    if (a0 > 0) asym = [2 * a1 / a0, 2 * b1 / a0];
  }
  return { outer, inner, ringLevel, asym, flux: blob.flux, edge: edgeWidth(wa, wv) };
}

// Median outer-edge width and its cos/sin(2a) anisotropy (px). Clipped or vignetted
// directions give outliers and are dropped.
function edgeWidth(wa, wv) {
  if (wv.length < 12) return null;
  const med = [...wv].sort((a, b) => a - b)[wv.length >> 1];
  let c = 0, s = 0, n = 0;
  for (let k = 0; k < wv.length; k++) {
    if (wv[k] > 3 * med + 1) continue;
    c += wv[k] * Math.cos(2 * wa[k]); s += wv[k] * Math.sin(2 * wa[k]); n++;
  }
  return n < 12 ? null : { width: med, w2: [2 * c / n, 2 * s / n] };
}


// Run the full measurement on one frame
// opts.satADU: raw ADU level above which a blob counts as saturated (compared with the raw frame,
// not the background-subtracted one, so a bright sky does not hide clipped stars)
export function analyseFrame(frame, opts = {}) {
  const { data, W, H } = frame;
  const o = { satADU: 60000, ...opts };
  const { img, sigma } = subtractBackground(data, W, H);
  const blobs = detect(img, W, H, sigma, { k: 3, blur: 2, minArea: 60, raw: data });
  const out = [];
  const stats = { blobs: blobs.length, saturated: 0, shape: 0, fitFail: 0 };
  for (const b of blobs) {
    if (b.rawPeak > o.satADU) { stats.saturated++; continue; }
    const bw = b.x1 - b.x0 + 1, bh = b.y1 - b.y0 + 1;
    if (bw / bh > 1.35 || bh / bw > 1.35) { stats.shape++; continue; } // merged / clipped blobs
    const fill = b.area / (Math.PI * bw * bh / 4);
    if (fill < 0.55) { stats.shape++; continue; }
    const d = measureDonut(img, W, H, b);
    if (d && d.inner && d.outer.clipFrac < (o.maxClip ?? 0.6)) out.push({ ...d, blob: b });
    else stats.fitFail++;
  }
  const med = (a) => { const v = a.filter(Number.isFinite).sort((x, y) => x - y); return v.length ? v[v.length >> 1] : NaN; };
  stats.medR = med(out.map((d) => d.outer.R));
  stats.medRing = med(out.map((d) => d.ringLevel));
  stats.medEdgeRms = med(out.map((d) => d.outer.rms));
  // rim sharpness for the shake protection: median edge width and the field-wide common
  // direction of edge broadening (a shake smears all donuts the same way)
  const ew = out.map((d) => d.edge).filter(Boolean);
  if (ew.length) {
    stats.medEdgeWidth = med(ew.map((e) => e.width));
    stats.edgeSmear = Math.hypot(med(ew.map((e) => e.w2[0])), med(ew.map((e) => e.w2[1])));
  }
  stats.medRingSNR = med(out.map((d) => d.ringLevel / sigma));
  const snrs = out.map((d) => d.ringLevel / sigma).sort((a, b) => a - b);
  stats.p75RingSNR = snrs.length ? snrs[Math.floor(snrs.length * 0.75)] : NaN;
  stats.nGood = snrs.filter((v) => v >= 5).length;
  stats.used = out.length;
  return { items: out, sigma, W, H, stats };
}
