// Image formation (taken over from the RC project): star field, ray tracing through the telescope, seeing (phase screens from
// turbulence.js), ray splatting, blur and camera noise.
import { makePupil } from './optics.js';
import { fft2, nextPow2 } from './fft.js';
import { RNG } from './random.js';

// Star field fixed on the sky: directions generated over `extra` x the sensor area
export function makeStarField(scope, seed = 3, opts = {}) {
  const o = { n: 40, magMin: 7, magMax: 11, extra: 1.25, minSepPx: 0, ...opts };
  const rng = new RNG(seed);
  const W = scope.width * scope.pixMM / 2 * o.extra, H = scope.height * scope.pixMM / 2 * o.extra;
  const ref = scope.refSystem();
  const sep = o.minSepPx * scope.pixMM;
  const k = 0.45 * Math.LN10; // brighter stars are rarer: N(<m) ~ 10^(0.45 m)
  const stars = [];
  let tries = 0;
  while (stars.length < o.n && tries < o.n * 200) {
    tries++;
    const q = [rng.uniform(-W, W), rng.uniform(-H, H)];
    if (sep > 0 && stars.some((s) => Math.hypot(s.q0[0] - q[0], s.q0[1] - q[1]) < sep)) continue;
    const dir = ref.directionFor(q);
    const u = rng.next();
    const m = Math.log(Math.exp(k * o.magMin) + u * (Math.exp(k * o.magMax) - Math.exp(k * o.magMin))) / k;
    stars.push({ id: stars.length, dir, mag: m, q0: q });
  }
  return stars;
}

export function makeGrid(scope, nx = 5, ny = 4, frac = 0.8, mag = 8) {
  const W = scope.width * scope.pixMM / 2 * frac, H = scope.height * scope.pixMM / 2 * frac;
  const ref = scope.refSystem();
  const stars = [];
  for (let i = 0; i < nx; i++) for (let j = 0; j < ny; j++) {
    const q = [-W + 2 * W * i / (nx - 1), -H + 2 * H * j / (ny - 1)];
    stars.push({ id: stars.length, dir: ref.directionFor(q), mag, q0: q });
  }
  return stars;
}

export const CAMERA_DEFAULT = {
  qe: 0.8, readNoise: 1.5, gain: 1.0, offset: 500, fullWell: 50000, adcMax: 65535,
  skyMag: 19.5, zeroPoint: 1.0e10, // photons / s / m^2 for mag 0 (broad band)
};

// Renderer with ray caches per star (rays only change when the telescope state changes)
export class Renderer {
  constructor(scope, opts = {}) {
    this.scope = scope;
    this.o = { rays: 20000, raysFocus: 3000, ...opts };
    this.cam = { ...CAMERA_DEFAULT, ...(opts.camera ?? {}) };
    // annulus: rays inside the central obstruction never reach the sensor (the baffle shadow moves
    // by a few mm across the field, hence the margin); `fill` = annulus / full aperture area
    const R = scope.sc.D / 2 * 0.9999, r0 = Math.max(0, (scope.sc.obsD ?? scope.sc.secBaffleD) / 2 - 10);
    this.pupil = makePupil(R, this.o.rays, r0);
    this.pupilF = makePupil(R, this.o.raysFocus, r0);
    this.fill = 1 - (r0 / R) ** 2;
    this.cache = new Map();
    this.stateKey = null;
  }

  setScope(scope) {
    this.scope = scope;
    this.cache.clear();
  }

  photonsPerSec(mag) {
    const sc = this.scope.sc;
    const area = Math.PI * (sc.D / 2e3) ** 2; // unobstructed: obstruction removes rays
    return this.cam.zeroPoint * area * this.cam.qe * Math.pow(10, -0.4 * mag);
  }

  skyPerPixel(expTime) {
    const sc = this.scope.sc;
    const pixArc = 206265 * this.scope.pixMM / sc.F;
    const area = Math.PI * (sc.D / 2e3) ** 2 * (1 - this.scope.obstruction ** 2);
    return this.cam.zeroPoint * area * this.cam.qe * Math.pow(10, -0.4 * this.cam.skyMag) * pixArc * pixArc * expTime;
  }

  _rays(star, focusMode) {
    const key = star.id + (focusMode ? 'F' : 'D');
    let r = this.cache.get(key);
    if (!r) {
      r = this.scope.traceStar(star.dir, focusMode ? this.pupilF : this.pupil);
      this.cache.set(key, r);
    }
    return r;
  }

  // Render one exposure. Returns {data: Float32Array (ADU), W, H, truth: [...]}
  render(stars, atm, opts = {}) {
    const scope = this.scope;
    return this._render(stars, atm, { x0: 0, y0: 0, w: scope.width, h: scope.height }, opts, true);
  }

  /** Render only a window of the sensor (x0, y0, w, h in pixels), e.g. a short live exposure
   *  around one star. Same physics as render(); stars whose donut cannot reach the window are skipped.
   *  opts.convolve = false splats the rays directly (bilinear + a 3x3 [1 2 1] blur) instead of the
   *  FFT convolution: fine when the blur kernel is about a pixel (phase screens, small pixels).
   *  opts.scintillation = false skips the brightness fluctuations (they average to ~2 % in a 2 s
   *  exposure, but cost a third of the ray time). opts.fastNoise: table noise instead of Poisson. */
  renderWindow(stars, atm, win, opts = {}) {
    return this._render(stars, atm, win, opts, false);
  }

  _render(stars, atm, win, opts, full) {
    const sc = this.scope.sc, scope = this.scope;
    const o = { expTime: atm.o.expTime, focusMode: Math.abs(scope.st.focus) < 0.05, noise: true, seed: 11, skyGradient: 0.0, ...opts };
    const W = scope.width, H = scope.height, pix = scope.pixMM;
    const IW = win.w, IH = win.h, X0 = win.x0, Y0 = win.y0;
    const img = new Float64Array(IW * IH);
    const rng = new RNG(o.seed);
    const { M } = scope.plateScale();
    const lam = sc.lambda;
    // blur kernel: Moffat (diffraction + charge diffusion; the seeing is in the ray deflections)
    const plateArc = 206265 * pix / sc.F;
    if (!atm.frame.jitter.length) throw new Error('render(): call atm.next() before the first exposure');
    const diffPx = 1.03 * lam / sc.D * 206265 / plateArc;
    const fwhmPx = Math.sqrt(diffPx * diffPx + 0.5);
    const kernels = new Map();
    const truth = [];
    // how far a star's light can land from its chief ray (donut radius + seeing + shake), px
    const reach = full ? 200 * (1 + Math.abs(scope.st.focus) / pix / 50)
      : Math.abs(scope.st.focus) * sc.D / sc.F / 2 / pix * 1.3 + 6 * fwhmPx + 40;
    for (const star of stars) {
      const rays = this._rays(star, o.focusMode);
      const ch = rays.chief;
      const cx = W / 2 + ch[0] / pix, cy = H / 2 - ch[1] / pix;
      if (cx < X0 - reach || cy < Y0 - reach || cx > X0 + IW + reach || cy > Y0 + IH + reach) continue;
      const n = rays.n;
      const steps = atm.o.steps;
      // ray positions in pixels (one set per sub-step for the phase-screen model)
      const xs = new Float64Array(n * steps), ys = new Float64Array(n * steps);
      const ws = new Float32Array(n * steps); // scintillation brightness per ray
      let minx = Infinity, maxx = -Infinity, miny = Infinity, maxy = -Infinity, nok = 0;
      const pup = o.focusMode ? this.pupilF : this.pupil;
      if (!pup.xm) { pup.xm = pup.x.map((v) => v * 1e-3); pup.ym = pup.y.map((v) => v * 1e-3); }
      const ax = star.dir[0] / star.dir[2], ay = star.dir[1] / star.dir[2];
      const dX = new Float64Array(n), dY = new Float64Array(n), dW = new Float64Array(n);
      for (let k = 0; k < steps; k++) {
        atm.deflectBatch(pup.xm, pup.ym, rays.ok, n, ax, ay, k, dX, dY, o.scintillation === false ? null : dW);
        for (let i = 0; i < n; i++) {
          if (!rays.ok[i]) continue;
          const d0 = dX[i], d1 = dY[i];
          const du = M[0] * d0 + M[1] * d1, dv = M[2] * d0 + M[3] * d1;
          const x = W / 2 + (rays.u[i] + du) / pix, y = H / 2 - (rays.v[i] + dv) / pix;
          const j = k * n + i;
          xs[j] = x; ys[j] = y; ws[j] = o.scintillation === false ? 1 : dW[i]; nok++;
          if (x < minx) minx = x; if (x > maxx) maxx = x; if (y < miny) miny = y; if (y > maxy) maxy = y;
        }
      }
      if (nok === 0) continue;
      const photons = this.photonsPerSec(star.mag) * o.expTime * (o.fluxScale ?? 1);
      const wRay = photons * this.fill / (n * steps);
      if (o.convolve === false) {
        for (let j = 0; j < n * steps; j++) {
          if (!rays.ok[j % n]) continue;
          const xc = xs[j] - 0.5 - X0, yc = ys[j] - 0.5 - Y0;
          const ix = Math.floor(xc), iy = Math.floor(yc), fx = xc - ix, fy = yc - iy;
          if (ix < 0 || iy < 0 || ix >= IW - 1 || iy >= IH - 1) continue;
          const p = iy * IW + ix, wr = ws ? wRay * ws[j] : wRay;
          img[p] += wr * (1 - fx) * (1 - fy); img[p + 1] += wr * fx * (1 - fy);
          img[p + IW] += wr * (1 - fx) * fy; img[p + IW + 1] += wr * fx * fy;
        }
        truth.push({ id: star.id, x: cx, y: cy, mag: star.mag, photons, chief: ch });
        continue;
      }
      const pad = Math.ceil(3 * fwhmPx) + 3;
      const N = nextPow2(Math.max(maxx - minx, maxy - miny) + 2 * pad);
      const x0 = Math.floor((minx + maxx) / 2) - N / 2, y0 = Math.floor((miny + maxy) / 2) - N / 2;
      if (x0 + N <= X0 || y0 + N <= Y0 || x0 >= X0 + IW || y0 >= Y0 + IH) continue;
      const re = new Float64Array(N * N), im = new Float64Array(N * N);
      for (let j = 0; j < n * steps; j++) {
        if (!rays.ok[j % n]) continue;
        const xc = xs[j] - 0.5 - x0, yc = ys[j] - 0.5 - y0;
        const ix = Math.floor(xc), iy = Math.floor(yc), fx = xc - ix, fy = yc - iy;
        if (ix < 0 || iy < 0 || ix >= N - 1 || iy >= N - 1) continue;
        const p = iy * N + ix, wr = ws ? wRay * ws[j] : wRay;
        re[p] += wr * (1 - fx) * (1 - fy); re[p + 1] += wr * fx * (1 - fy);
        re[p + N] += wr * (1 - fx) * fy; re[p + N + 1] += wr * fx * fy;
      }
      let K = kernels.get(N);
      if (!K) { K = moffatKernelFFT(N, fwhmPx, 0, 0); kernels.set(N, K); }
      fft2(re, im, N, false);
      for (let i = 0; i < N * N; i++) {
        const r1 = re[i] * K.re[i] - im[i] * K.im[i], i1 = re[i] * K.im[i] + im[i] * K.re[i];
        re[i] = r1; im[i] = i1;
      }
      fft2(re, im, N, true);
      for (let yy = 0; yy < N; yy++) {
        const Y = y0 + yy - Y0; if (Y < 0 || Y >= IH) continue;
        for (let xx = 0; xx < N; xx++) {
          const X = x0 + xx - X0; if (X < 0 || X >= IW) continue;
          img[Y * IW + X] += re[yy * N + xx];
        }
      }
      truth.push({ id: star.id, x: cx, y: cy, mag: star.mag, photons, chief: ch });
    }
    if (o.convolve === false) blur121(img, IW, IH);
    // sky, noise, digitisation
    const sky = this.skyPerPixel(o.expTime);
    const cam = this.cam;
    const out = new Float32Array(IW * IH);
    if (o.fastNoise) {
      // Gaussian noise read from a shared table at a random offset: for live frames, where
      // drawing a Poisson number per pixel would cost more than the optics
      const G = gaussTable(), off = Math.floor(rng.next() * G.length), rn2 = cam.readNoise * cam.readNoise;
      for (let k = 0; k < IW * IH; k++) {
        const e0 = img[k] + sky;
        const e = Math.min(e0 + Math.sqrt(e0 + rn2) * G[(off + k * 7) % G.length], cam.fullWell);
        out[k] = Math.min(cam.adcMax, Math.max(0, Math.round(e / cam.gain + cam.offset)));
      }
      return { data: out, W: IW, H: IH, x0: X0, y0: Y0, truth, fwhmPx, sky, expTime: o.expTime, focus: scope.st.focus };
    }
    for (let y = 0; y < IH; y++) {
      const gy = 1 + o.skyGradient * ((y + Y0) / H - 0.5);
      for (let x = 0; x < IW; x++) {
        const k = y * IW + x;
        let e = img[k] + sky * gy;
        if (o.noise) e = rng.poisson(e) + cam.readNoise * rng.gauss();
        e = Math.min(e, cam.fullWell);
        out[k] = Math.min(cam.adcMax, Math.max(0, Math.round(e / cam.gain + cam.offset)));
      }
    }
    return full
      ? { data: out, W, H, truth, fwhmPx, sky, expTime: o.expTime, focus: scope.st.focus }
      : { data: out, W: IW, H: IH, x0: X0, y0: Y0, truth, fwhmPx, sky, expTime: o.expTime, focus: scope.st.focus };
  }
}

let GAUSS_TABLE = null;
function gaussTable() {
  if (!GAUSS_TABLE) { const r = new RNG(271828); GAUSS_TABLE = new Float32Array(1 << 18).map(() => r.gauss()); }
  return GAUSS_TABLE;
}

// separable [1 2 1] / 4 blur in place (sigma ~0.7 px)
function blur121(img, W, H) {
  const row = new Float64Array(Math.max(W, H));
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) row[x] = img[y * W + x];
    for (let x = 0; x < W; x++) img[y * W + x] = (row[Math.max(0, x - 1)] + 2 * row[x] + row[Math.min(W - 1, x + 1)]) / 4;
  }
  for (let x = 0; x < W; x++) {
    for (let y = 0; y < H; y++) row[y] = img[y * W + x];
    for (let y = 0; y < H; y++) img[y * W + x] = (row[Math.max(0, y - 1)] + 2 * row[y] + row[Math.min(H - 1, y + 1)]) / 4;
  }
}

function moffatKernelFFT(N, fwhm, e, theta, beta = 4.765) {
  const alpha = fwhm / (2 * Math.sqrt(Math.pow(2, 1 / beta) - 1));
  const re = new Float64Array(N * N), im = new Float64Array(N * N);
  const c = Math.cos(theta), s = Math.sin(theta);
  const qa = 1 + e / 2, qb = 1 - e / 2;
  let sum = 0;
  for (let y = 0; y < N; y++) {
    const dy = y < N / 2 ? y : y - N;
    for (let x = 0; x < N; x++) {
      const dx = x < N / 2 ? x : x - N;
      const xr = (c * dx + s * dy) / qa, yr = (-s * dx + c * dy) / qb;
      const v = Math.pow(1 + (xr * xr + yr * yr) / (alpha * alpha), -beta);
      re[y * N + x] = v; sum += v;
    }
  }
  for (let i = 0; i < N * N; i++) re[i] /= sum;
  fft2(re, im, N, false);
  return { re, im };
}
