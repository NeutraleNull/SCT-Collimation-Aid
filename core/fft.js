// Minimal radix-2 complex FFT (in place) and 2D helpers.
const twiddleCache = new Map();
function twiddles(n) {
  let t = twiddleCache.get(n);
  if (!t) {
    t = { c: new Float64Array(n / 2), s: new Float64Array(n / 2) };
    for (let i = 0; i < n / 2; i++) { t.c[i] = Math.cos(-2 * Math.PI * i / n); t.s[i] = Math.sin(-2 * Math.PI * i / n); }
    twiddleCache.set(n, t);
  }
  return t;
}

export function fft1(re, im, inverse = false, off = 0, stride = 1, n = re.length) {
  // bit reversal
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) {
      const a = off + i * stride, b = off + j * stride;
      let t = re[a]; re[a] = re[b]; re[b] = t;
      t = im[a]; im[a] = im[b]; im[b] = t;
    }
  }
  const tw = twiddles(n);
  const sgn = inverse ? -1 : 1;
  for (let len = 2; len <= n; len <<= 1) {
    const half = len >> 1, step = n / len;
    for (let i = 0; i < n; i += len) {
      for (let k = 0; k < half; k++) {
        const wr = tw.c[k * step], wi = sgn * tw.s[k * step];
        const a = off + (i + k) * stride, b = off + (i + k + half) * stride;
        const xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
        re[b] = re[a] - xr; im[b] = im[a] - xi;
        re[a] += xr; im[a] += xi;
      }
    }
  }
  if (inverse) for (let i = 0; i < n; i++) { re[off + i * stride] /= n; im[off + i * stride] /= n; }
}

export function fft2(re, im, N, inverse = false) {
  for (let r = 0; r < N; r++) fft1(re, im, inverse, r * N, 1, N);
  for (let c = 0; c < N; c++) fft1(re, im, inverse, c, N, N);
}

export const nextPow2 = (x) => { let n = 1; while (n < x) n <<= 1; return n; };
