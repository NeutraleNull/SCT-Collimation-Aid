// Physical seeing model: von Karman phase screens (FFT), several layers moving with the wind
// (frozen flow), integrated over the exposure in sub-steps. Rays are deflected geometrically by
// the local phase gradient. This produces wandering, boiling donuts with ragged edges, partial
// averaging that depends on exposure time, and anisoplanatism for high layers.
// Added on top: subharmonics (the large scales that carry the image motion), fine screens
// (1-4 cm, the boiling of short exposures), scintillation from high layers, slowly varying
// seeing strength, and the shake of a telescope that is touched (kick()).
import { fft2 } from './fft.js';
import { RNG } from './random.js';

const ARCSEC = Math.PI / 180 / 3600;
const LAMBDA0 = 500e-9; // m, seeing quoted at 500 nm

// filter(f): optional power filter on the spectrum (f in cycles/m)
function makeScreen(N, delta, r0, L0, rng, filter = null) {
  const re = new Float64Array(N * N), im = new Float64Array(N * N);
  const df = 1 / (N * delta);
  for (let y = 0; y < N; y++) {
    const fy = (y < N / 2 ? y : y - N) * df;
    for (let x = 0; x < N; x++) {
      const fx = (x < N / 2 ? x : x - N) * df;
      const f2 = fx * fx + fy * fy;
      if (f2 === 0) continue;
      let psd = 0.023 * Math.pow(r0, -5 / 3) * Math.pow(f2 + 1 / (L0 * L0), -11 / 6);
      if (filter) psd *= filter(Math.sqrt(f2));
      const a = Math.sqrt(psd) * df;
      re[y * N + x] = a * rng.gauss(); im[y * N + x] = a * rng.gauss();
    }
  }
  fft2(re, im, N, true);
  const phi = new Float32Array(N * N);
  for (let i = 0; i < N * N; i++) phi[i] = re[i] * N * N; // undo the 1/N^2 of the inverse FFT
  return phi;
}

// Subharmonics (Lane et al. 1992): the FFT screen is periodic over N*delta and lacks the
// largest scales, which carry most of the image motion. They are added as analytic plane waves
// with frequencies (n, m) * df / 3^p. Their wavelength is >= 3 N delta >> aperture, so they act as
// a uniform tilt over the pupil and are evaluated once per star and sub-step.
function makeSubharmonics(N, delta, r0, L0, rng, levels = 3) {
  const df = 1 / (N * delta), comps = [];
  for (let p = 1; p <= levels; p++) {
    const dfp = df / 3 ** p;
    for (let n = -1; n <= 1; n++) for (let m = -1; m <= 1; m++) {
      if (n === 0 && m === 0) continue;
      const fx = n * dfp, fy = m * dfp;
      const psd = 0.023 * Math.pow(r0, -5 / 3) * Math.pow(fx * fx + fy * fy + 1 / (L0 * L0), -11 / 6);
      const a = Math.sqrt(psd) * dfp;
      comps.push({ fx, fy, cr: a * rng.gauss(), ci: a * rng.gauss(), a });
    }
  }
  return comps;
}

// Deflection (rad) of a subharmonic set at position (x, y) [m]
function subharmonicTilt(comps, x, y, out) {
  const k = LAMBDA0 / (2 * Math.PI);
  let gx = 0, gy = 0;
  for (const c of comps) {
    const th = 2 * Math.PI * (c.fx * x + c.fy * y);
    const d = -(c.cr * Math.sin(th) + c.ci * Math.cos(th)) * 2 * Math.PI; // d/dtheta of Re[c e^{i th}] * 2 pi
    gx += d * c.fx; gy += d * c.fy;
  }
  out[0] = gx * k; out[1] = gy * k;
}

function gradients(phi, N, delta) {
  const gx = new Float32Array(N * N), gy = new Float32Array(N * N);
  const k = LAMBDA0 / (2 * Math.PI) / (2 * delta); // phase (rad at 500 nm) -> deflection angle (rad)
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const xp = (x + 1) % N, xm = (x - 1 + N) % N, yp = (y + 1) % N, ym = (y - 1 + N) % N;
    gx[y * N + x] = (phi[y * N + xp] - phi[y * N + xm]) * k;
    gy[y * N + x] = (phi[yp * N + x] - phi[ym * N + x]) * k;
  }
  return { gx, gy };
}

// derivatives of the deflection field (rad/m): dxx = d(gx)/dx, dyy = d(gy)/dy, dxy = mean of the cross terms
function hessian(gx, gy, N, delta) {
  const dxx = new Float32Array(N * N), dxy = new Float32Array(N * N), dyy = new Float32Array(N * N);
  const k = 1 / (2 * delta);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const xp = (x + 1) % N, xm = (x - 1 + N) % N, yp = (y + 1) % N, ym = (y - 1 + N) % N, i = y * N + x;
    dxx[i] = (gx[y * N + xp] - gx[y * N + xm]) * k;
    dyy[i] = (gy[yp * N + x] - gy[ym * N + x]) * k;
    dxy[i] = ((gx[yp * N + x] - gx[ym * N + x]) + (gy[y * N + xp] - gy[y * N + xm])) * k / 2;
  }
  return { dxx, dxy, dyy };
}

export class ScreenAtmosphere {
  constructor(opts = {}, seed = 7) {
    this.kind = 'screen';
    this.o = {
      seeing: 2.0, expTime: 2, L0: 25, N: 512, steps: 40, mountJitter: 0.35, tubeR0: Infinity,
      // seeing is not constant: log-normal fluctuation of the strength, correlation time [s]
      seeingVar: 0.15, seeingTau: 40,
      // fine-structure screens for layers with `fine: true` (pixel [m], size, Fresnel scale [m])
      fineDelta: 0.004, fineN: 512, fresnel: 0.012,
      // amplitude of the fine screens relative to Kolmogorov. The coarse screens are calibrated
      // alone (they set the image motion: 0.58" rms per axis for D 200 mm, 2", L0 25 m; theory
      // 0.57"); 0.75 brings the boiling inside the pupil to ~0.63" rms and the geometric
      // long-exposure FWHM to ~2.0" (without fine screens: 0.53" and 1.86")
      fineGain: 0.75,
      // scintillation: light deflected in a layer at height h reaches the mirror displaced by
      // h * angle, so the illumination of the pupil - and with it the brightness inside a
      // defocused donut - fluctuates (geometric optics: I = 1 / det(1 + h * d(angle)/dp)).
      scintillation: true,
      layers: [
        { h: 0, frac: 0.6, v: 3, dir: 0.4, delta: 0.02, fine: true },
        { h: 8000, frac: 0.4, v: 20, dir: 1.9, delta: 0.04 },
      ],
      ...opts,
    };
    this.rng = new RNG(seed);
    const r0 = 0.98 * LAMBDA0 / (this.o.seeing * ARCSEC);
    this.r0 = r0;
    this.layers = this.o.layers.map((L) => {
      const r0i = r0 * Math.pow(L.frac, -3 / 5);
      const phi = makeScreen(this.o.N, L.delta, r0i, this.o.L0, this.rng);
      const sub = makeSubharmonics(this.o.N, L.delta, r0i, this.o.L0, this.rng);
      return { ...L, ...gradients(phi, this.o.N, L.delta), sub, vx: L.v * Math.cos(L.dir), vy: L.v * Math.sin(L.dir) };
    });
    // Fine structure (scales of ~1-4 cm) that the coarse screen cannot hold: this is what makes a
    // defocused star boil in short exposures. Power filter = what the coarse gradient misses
    // (central difference + Nyquist), damped below the Fresnel scale of a defocused image (~1.2 cm:
    // sqrt(lambda f^2 / defocus) at f = 750 mm, 2 mm), where geometric optics overstates the contrast.
    for (const L of this.o.layers) {
      if (!L.fine) continue;
      const r0i = r0 * Math.pow(L.frac, -3 / 5), dF = this.o.fineDelta, nyq = 0.5 / L.delta;
      const filter = (f) => {
        const u = 2 * Math.PI * f * L.delta, g = f < nyq ? Math.sin(u) / u : 0;
        return (1 - g * g) * Math.exp(-2 * (f * this.o.fresnel) ** 2);
      };
      const phi = makeScreen(this.o.fineN, dF, r0i, this.o.L0, this.rng, filter);
      this.layers.push({ h: L.h, frac: 0, v: L.v, delta: dF, N: this.o.fineN, ...gradients(phi, this.o.fineN, dF), vx: L.v * Math.cos(L.dir), vy: L.v * Math.sin(L.dir), fineOf: L });
    }
    for (const L of this.layers) if (L.h > 0 && !L.fineOf) Object.assign(L, hessian(L.gx, L.gy, this.o.N, L.delta));
    if (Number.isFinite(this.o.tubeR0)) {
      const delta = 0.01;
      const phi = makeScreen(this.o.N, delta, this.o.tubeR0, 1.0, this.rng);
      const tv = this.o.tubeV ?? 0.25; // a warm-mirror plume is nearly static: use ~0.05 m/s
      this.layers.push({ h: 0, frac: 0, v: tv, delta, ...gradients(phi, this.o.N, delta), vx: tv * Math.cos(2.7), vy: tv * Math.sin(2.7), tube: true });
    }
    // calibrate: the geometric long-exposure FWHM of the atmospheric layers must equal the seeing
    // (screen gradients + subharmonic tilt, per axis)
    let v = 0;
    const kk = LAMBDA0 / (2 * Math.PI);
    for (const L of this.layers) {
      if (L.tube || L.fineOf) continue;
      let s = 0;
      for (let i = 0; i < L.gx.length; i += 7) s += L.gx[i] ** 2 + L.gy[i] ** 2;
      v += s / Math.ceil(L.gx.length / 7) / 2;
      for (const c of L.sub ?? []) v += (kk * 2 * Math.PI * c.a) ** 2 * (c.fx ** 2 + c.fy ** 2) / 2;
    }
    this.scale = (0.98 * LAMBDA0 / r0) / (2.3548 * Math.sqrt(v));
    this.t = 0;
    this.strength = 1;       // current seeing factor (log-normal, slowly varying)
    this.disturbances = [];  // telescope touched: damped oscillation
    this.frame = { jitter: [] };
  }

  /** Someone touches the telescope (e.g. turning a screw): wobble while the hand is on it,
   *  then a damped oscillation. amp in arcsec, times in s (default: starts right now). */
  kick({ t0 = this.t + this.o.expTime, dur = 2.5, amp = 8, tau = 1.2, freq = 2.5 } = {}) {
    const a = this.rng.uniform(0, Math.PI);
    this.disturbances.push({ t0, dur, amp: amp * ARCSEC, tau, freq, dir: [Math.cos(a), Math.sin(a)], phase: this.rng.uniform(0, 2 * Math.PI) });
  }

  // displacement (rad) caused by disturbances at time t
  _disturbance(t) {
    let x = 0, y = 0;
    for (const d of this.disturbances) {
      const dt = t - d.t0;
      if (dt < 0) continue;
      // while touched: irregular wobble (two frequencies); afterwards: damped ring-down
      const env = dt < d.dur ? 1 : Math.exp(-(dt - d.dur) / d.tau);
      if (env < 1e-3) continue;
      const w = Math.sin(2 * Math.PI * d.freq * dt + d.phase) + (dt < d.dur ? 0.6 * Math.sin(2 * Math.PI * 0.7 * dt + 2 * d.phase) : 0);
      x += d.amp * env * w * d.dir[0];
      y += d.amp * env * w * d.dir[1] + (dt < d.dur ? 0.4 * d.amp * Math.sin(2 * Math.PI * 1.3 * dt) : 0);
    }
    this.disturbances = this.disturbances.filter((d) => t - d.t0 - d.dur < 10 * d.tau);
    return [x, y];
  }

  /** True while a disturbance noticeably moves the image during [t, t + dur]. */
  disturbedDuring(t, dur) {
    return this.disturbances.some((d) => t + dur > d.t0 && t < d.t0 + d.dur + 4 * d.tau);
  }

  next(dt = null) {
    dt = dt ?? this.o.expTime + 0.5;
    this.t += dt;
    // seeing strength: AR(1) in log space
    const rho = Math.exp(-dt / this.o.seeingTau);
    this._lnS = rho * (this._lnS ?? 0) + Math.sqrt(1 - rho * rho) * this.o.seeingVar * this.rng.gauss();
    this.strength = Math.exp(this._lnS);
    this.frame = { jitter: this._jitterPath(this.t, this.o.expTime, this.o.steps) };
    return this;
  }

  // mount / wind-shake jitter (random walk, centred) plus touch disturbances for one exposure
  _jitterPath(t0, expTime, n) {
    const j = this.o.mountJitter * ARCSEC;
    let x = 0, y = 0;
    const path = [];
    for (let k = 0; k < n; k++) { x += this.rng.gauss() * j / Math.sqrt(n) * 2; y += this.rng.gauss() * j / Math.sqrt(n) * 2; path.push([x, y]); }
    const mx = path.reduce((s, p) => s + p[0], 0) / n, my = path.reduce((s, p) => s + p[1], 0) / n;
    const off = [this.rng.gauss() * j, this.rng.gauss() * j];
    return path.map((p, k) => {
      const d = this._disturbance(t0 + (k + 0.5) / n * expTime);
      return [p[0] - mx + off[0] + d[0], p[1] - my + off[1] + d[1]];
    });
  }

  /** A short exposure inside the current time line (live view): same screens, own time window.
   *  Returns an object the renderer can use like this atmosphere. */
  window(tStart, expTime, steps = 3) {
    const w = Object.create(this);
    w.t = tStart;
    w.o = { ...this.o, expTime, steps };
    w.frame = { jitter: this._jitterPath(tStart, expTime, steps) };
    return w;
  }

  // Batch version: deflections for all rays of one star in sub-step k (much faster).
  // outW (optional): relative brightness of each ray from scintillation (mean ~1).
  deflectBatch(px, py, ok, n, ax, ay, k, outX, outY, outW = null) {
    const N0 = this.o.N, tt = this.t + (k + 0.5) / this.o.steps * this.o.expTime;
    let jx = this.frame.jitter[k][0], jy = this.frame.jitter[k][1];
    const st = [0, 0];
    for (const L of this.layers) {
      if (!L.sub) continue;
      subharmonicTilt(L.sub, L.vx * tt + ax * L.h, L.vy * tt + ay * L.h, st);
      jx += this.scale * this.strength * st[0]; jy += this.scale * this.strength * st[1];
    }
    for (let i = 0; i < n; i++) { outX[i] = jx; outY[i] = jy; }
    if (outW) outW.fill(1);
    for (const L of this.layers) {
      const s = (L.tube ? 1 : L.fineOf ? this.o.fineGain : this.scale) * this.strength, inv = 1 / L.delta, N = L.N ?? N0;
      const ox = (L.vx * tt + ax * L.h) * inv, oy = (L.vy * tt + ay * L.h) * inv;
      const gx = L.gx, gy = L.gy;
      for (let i = 0; i < n; i++) {
        if (!ok[i]) continue;
        const X = px[i] * inv + ox, Y = py[i] * inv + oy;
        const ix = Math.floor(X), iy = Math.floor(Y), fx = X - ix, fy = Y - iy;
        const x0 = ((ix % N) + N) % N, y0 = ((iy % N) + N) % N, x1 = x0 + 1 === N ? 0 : x0 + 1, y1 = y0 + 1 === N ? 0 : y0 + 1;
        const a = y0 * N + x0, b = y0 * N + x1, c = y1 * N + x0, d = y1 * N + x1;
        const w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
        outX[i] += s * (gx[a] * w00 + gx[b] * w10 + gx[c] * w01 + gx[d] * w11);
        outY[i] += s * (gy[a] * w00 + gy[b] * w10 + gy[c] * w01 + gy[d] * w11);
      }
      if (outW && L.dxx && this.o.scintillation) {
        // the pattern drifts with the wind during the sub-step: its contrast averages down by
        // sqrt(feature size / drift), feature size ~ Fresnel scale sqrt(lambda h)
        const tau = this.o.expTime / this.o.steps, ell = Math.max(Math.sqrt(LAMBDA0 * L.h), 2 * L.delta);
        const cAvg = Math.min(1, Math.sqrt(ell / Math.max(1e-9, L.v * tau)));
        const hs = L.h * s, dxx = L.dxx, dxy = L.dxy, dyy = L.dyy;
        for (let i = 0; i < n; i++) {
          if (!ok[i]) continue;
          const X = px[i] * inv + ox, Y = py[i] * inv + oy;
          const ix = Math.floor(X), iy = Math.floor(Y), fx = X - ix, fy = Y - iy;
          const x0 = ((ix % N) + N) % N, y0 = ((iy % N) + N) % N, x1 = x0 + 1 === N ? 0 : x0 + 1, y1 = y0 + 1 === N ? 0 : y0 + 1;
          const a = y0 * N + x0, b = y0 * N + x1, c = y1 * N + x0, d = y1 * N + x1;
          const w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
          const hxx = dxx[a] * w00 + dxx[b] * w10 + dxx[c] * w01 + dxx[d] * w11;
          const hxy = dxy[a] * w00 + dxy[b] * w10 + dxy[c] * w01 + dxy[d] * w11;
          const hyy = dyy[a] * w00 + dyy[b] * w10 + dyy[c] * w01 + dyy[d] * w11;
          // light arriving at p left the layer at p - h*angle: intensity = 1 / det(1 + h * dangle/dp)
          const det = (1 + hs * hxx) * (1 + hs * hyy) - hs * hs * hxy * hxy;
          const inst = 1 / Math.max(0.3, det); // no caustics in this approximation
          outW[i] *= 1 + (inst - 1) * cAvg;
        }
      }
    }
  }
}
