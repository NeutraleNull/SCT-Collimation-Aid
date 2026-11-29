// Seeded PRNG (xoshiro128**) with Gaussian and Poisson helpers.
export class RNG {
  constructor(seed = 1) {
    let s = seed >>> 0 || 1;
    const sm = () => {
      s = (s + 0x9e3779b9) >>> 0;
      let z = s;
      z = Math.imul(z ^ (z >>> 16), 0x85ebca6b);
      z = Math.imul(z ^ (z >>> 13), 0xc2b2ae35);
      return (z ^ (z >>> 16)) >>> 0;
    };
    this.a = sm(); this.b = sm(); this.c = sm(); this.d = sm();
    this._g = null;
  }
  u32() {
    const m = Math.imul(this.b, 5);
    const res = Math.imul((m << 7) | (m >>> 25), 9) >>> 0;
    const t = this.b << 9;
    this.c ^= this.a; this.d ^= this.b; this.b ^= this.c; this.a ^= this.d; this.c ^= t;
    this.d = (this.d << 11) | (this.d >>> 21);
    return res;
  }
  next() { return (this.u32() + 0.5) / 4294967296; }
  uniform(a = 0, b = 1) { return a + (b - a) * this.next(); }
  gauss() {
    if (this._g !== null) { const g = this._g; this._g = null; return g; }
    const u = this.next(), v = this.next();
    const r = Math.sqrt(-2 * Math.log(u)), t = 2 * Math.PI * v;
    this._g = r * Math.sin(t);
    return r * Math.cos(t);
  }
  poisson(lam) {
    if (lam <= 0) return 0;
    if (lam > 30) return Math.max(0, Math.round(lam + Math.sqrt(lam) * this.gauss()));
    const L = Math.exp(-lam); let k = 0, p = 1;
    do { k++; p *= this.next(); } while (p > L);
    return k - 1;
  }
}
