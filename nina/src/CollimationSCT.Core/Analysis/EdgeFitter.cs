// Circle and rim fits to the edge points of one donut (port of fitCircle / fitRimFourier / fitRim in core/analysis.js;
// taken over from the Newton collimation aid, with the rim ellipticity fitted from the start for the RC's astigmatism).
//
// Every fit is a small least-squares problem: find the centre and radius (and for the rim a slight ellipticity)
// that bring the circle closest to the measured edge points. Two things make it robust:
// * Outliers (a neighbouring star, a hot pixel) get less weight or none (Tukey's biweight).
// * Vignetting cuts an arc out of the rim: those points lie inside the true rim and are removed step by step.
//
// Memory: an EdgeFitter keeps its working arrays between fits; one lives in each worker thread's DonutScratch,
// so measuring a donut allocates almost nothing. (Heap arrays on purpose: zeroing a small fixed-size stackalloc
// buffer leaves the CPU's AVX state dirty, which made the following Math.Sin/Cos/Atan2 calls 15x slower on an
// Intel Core Ultra.)
namespace CollimationSCT.Core.Analysis;

sealed class EdgeFitter {
    /// <summary>Tukey's biweight: points further than this many robust σ from the circle get no weight at all.</summary>
    const double TukeyC = 4.685;

    // circle fit
    double[] _w = Array.Empty<double>(), _res = Array.Empty<double>(), _absRes = Array.Empty<double>();
    readonly double[] _guess = new double[9], _guessRhs = new double[3];
    readonly double[] _normal = new double[9], _grad = new double[3], _work = new double[9], _step = new double[3], _cov = new double[9];
    // rim model (Fourier)
    double[] _rows = Array.Empty<double>();
    readonly double[] _p = new double[5], _a = new double[25], _b = new double[5], _aWork = new double[25], _aCov = new double[25];
    // vignetting removal
    bool[] _keep = Array.Empty<bool>();
    double[] _ang = Array.Empty<double>(), _rimRes = Array.Empty<double>(), _dif = Array.Empty<double>();
    (double Angle, int Index)[] _order = Array.Empty<(double, int)>();

    /// <summary>The first n elements of a reused array (grown when too short; contents left over from earlier fits).</summary>
    static Span<T> Take<T>(ref T[] a, int n) {
        if (a.Length < n) a = new T[Math.Max(n, 2 * a.Length)];
        return a.AsSpan(0, n);
    }

    /// <summary>Circle through edge points: an algebraic first guess, then Gauss-Newton steps on the distances in which
    /// points far off the circle count less or not at all.</summary>
    public CircleFit Circle(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, int iters = 8) {
        int n = xs.Length;
        if (n < 5) return null;
        // first guess (Kåsa): x² + y² = 2cx·x + 2cy·y + (R² − cx² − cy²) is linear in its three unknowns
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sz = 0, sxz = 0, syz = 0;
        for (int i = 0; i < n; i++) {
            double x = xs[i], y = ys[i], z = x * x + y * y;
            sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y; sz += z; sxz += x * z; syz += y * z;
        }
        Span<double> a0 = _guess, s = _guessRhs;
        a0[0] = sxx; a0[1] = sxy; a0[2] = sx; a0[3] = sxy; a0[4] = syy; a0[5] = sy; a0[6] = sx; a0[7] = sy; a0[8] = n;
        s[0] = sxz; s[1] = syz; s[2] = sz;
        LinAlg.SolveInPlace(a0, s, 3);
        double cx = s[0] / 2, cy = s[1] / 2, R = Math.Sqrt(s[2] + cx * cx + cy * cy);
        Span<double> w = Take(ref _w, n), res = Take(ref _res, n), ar = Take(ref _absRes, n);
        w.Fill(1.0);
        Span<double> N = _normal, g = _grad, work = _work, st = _step;
        int used = n;
        for (int it = 0; it < iters; it++) {
            for (int i = 0; i < n; i++) { res[i] = Math.Sqrt((xs[i] - cx) * (xs[i] - cx) + (ys[i] - cy) * (ys[i] - cy)) - R; ar[i] = Math.Abs(res[i]); }
            var mad = Math.Max(1e-3, Statistics.MadToSigma * Statistics.UpperMedian(ar));
            var c = TukeyC * mad;
            used = 0;
            for (int i = 0; i < n; i++) {
                // Tukey's biweight (1 − u²)²: full weight on the circle, none beyond c (t * t is correctly rounded on
                // every platform; Math.Pow is slow here and not always correctly rounded, so it differs between C runtimes)
                var u = res[i] / c; var t = 1 - u * u;
                w[i] = Math.Abs(u) < 1 ? t * t : 0;
                if (w[i] > 0) used++;
            }
            g.Clear();
            CircleNormal(xs, ys, w, cx, cy, R, N, g, out _, out _);
            N.CopyTo(work);
            st[0] = -g[0]; st[1] = -g[1]; st[2] = -g[2];
            LinAlg.SolveInPlace(work, st, 3);
            cx += st[0]; cy += st[1]; R += st[2];
            if (Math.Abs(st[0]) + Math.Abs(st[1]) + Math.Abs(st[2]) < 1e-5) break;
        }
        g.Clear();
        CircleNormal(xs, ys, w, cx, cy, R, N, g, out double sw, out double ss);
        var s2 = ss / Math.Max(1, sw - 3); // residual variance
        Span<double> cov = _cov;
        LinAlg.InvertInPlace(N, cov, 3);
        return new CircleFit { Cx = cx, Cy = cy, R = R, Rms = Math.Sqrt(s2), Ex = Math.Sqrt(s2 * cov[0]), Ey = Math.Sqrt(s2 * cov[4]), ER = Math.Sqrt(s2 * cov[8]), Used = used, N = n };
    }

    /// <summary>Gauss-Newton normal matrix N (3×3, cleared first) and gradient g (accumulated) of the weighted
    /// residuals d − R, with J = (−dx/d, −dy/d, −1).</summary>
    static void CircleNormal(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, ReadOnlySpan<double> w, double cx, double cy, double R,
                             Span<double> N, Span<double> g, out double sw, out double ss) {
        N.Clear();
        double sumW = 0, sumSq = 0;
        for (int i = 0; i < xs.Length; i++) {
            double wi = w[i];
            if (wi == 0) continue;
            double dx = xs[i] - cx, dy = ys[i] - cy, d = Math.Sqrt(dx * dx + dy * dy);
            if (d == 0) d = 1e-9;
            double j0 = -dx / d, j1 = -dy / d, j2 = -1, r = d - R;
            g[0] += wi * j0 * r; g[1] += wi * j1 * r; g[2] += wi * j2 * r;
            N[0] += wi * j0 * j0; N[1] += wi * j0 * j1; N[2] += wi * j0 * j2;
            N[3] += wi * j1 * j0; N[4] += wi * j1 * j1; N[5] += wi * j1 * j2;
            N[6] += wi * j2 * j0; N[7] += wi * j2 * j1; N[8] += wi * j2 * j2;
            sumW += wi; sumSq += wi * r * r;
        }
        sw = sumW; ss = sumSq;
    }

    /// <summary>Rim model r(φ) = R + a2 cos 2φ + b2 sin 2φ around (cx, cy) through the kept points; the centre absorbs
    /// the first harmonic (cos φ, sin φ). <paramref name="m2"/>: with the ellipticity terms.</summary>
    public CircleFit RimFourier(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, ReadOnlySpan<bool> keep, CircleFit c0, bool m2) {
        int m = m2 ? 5 : 3;
        double cx = c0.Cx, cy = c0.Cy;
        Span<double> rows = Take(ref _rows, 6 * xs.Length);
        Span<double> p = _p, a = _a, b = _b, work = _aWork, cov = _aCov;
        double rms = 0; int used = 0; bool haveCov = false;
        for (int it = 0; it < 12; it++) {
            used = RimRows(xs, ys, keep, cx, cy, m2, rows);
            if (used < (m2 ? 10 : 6)) return null;
            RimNormal(rows, used, m, a, b);
            a[..(m * m)].CopyTo(work); b[..m].CopyTo(p);
            LinAlg.SolveInPlace(work, p, m);
            cx += p[1]; cy += p[2];
            // residual scatter of this fit (also the error scale if the centre does not converge)
            double ss = 0;
            for (int k = 0; k < used; k++) {
                var row = rows.Slice(k * (m + 1), m + 1);
                double v = 0; for (int j = 0; j < m; j++) v += row[j] * p[j];
                ss += (row[m] - v) * (row[m] - v);
            }
            rms = Math.Sqrt(ss / Math.Max(1, used - m));
            if (Math.Abs(p[1]) + Math.Abs(p[2]) < 1e-5) {
                LinAlg.InvertInPlace(a, cov, m);
                haveCov = true;
                break;
            }
        }
        if (!haveCov) {
            // not converged in 12 steps: covariance at the final centre, scatter of the last fit
            RimNormal(rows, RimRows(xs, ys, keep, cx, cy, m2, rows), m, a, Span<double>.Empty);
            LinAlg.InvertInPlace(a, cov, m);
        }
        return new CircleFit {
            Cx = cx, Cy = cy, R = p[0], E2 = m2 ? new[] { p[3], p[4] } : new double[2], Rms = rms,
            Ex = rms * Math.Sqrt(cov[1 * m + 1]), Ey = rms * Math.Sqrt(cov[2 * m + 2]), ER = rms * Math.Sqrt(cov[0]), Used = used, N = xs.Length,
        };
    }

    /// <summary>Design rows (1, cos φ, sin φ[, cos 2φ, sin 2φ]) with the radius as right-hand side, one per kept point,
    /// row k at rows[k * (m + 1)]. Returns the number of rows.</summary>
    static int RimRows(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, ReadOnlySpan<bool> keep, double cx, double cy, bool m2, Span<double> rows) {
        int m = m2 ? 5 : 3, k = 0;
        for (int i = 0; i < xs.Length; i++) {
            if (!keep[i]) continue;
            double dx = xs[i] - cx, dy = ys[i] - cy, r = Math.Sqrt(dx * dx + dy * dy), ph = Math.Atan2(dy, dx);
            var row = rows.Slice(k++ * (m + 1), m + 1);
            row[0] = 1; row[1] = Math.Cos(ph); row[2] = Math.Sin(ph);
            if (m2) { row[3] = Math.Cos(2 * ph); row[4] = Math.Sin(2 * ph); }
            row[m] = r;
        }
        return k;
    }

    /// <summary>Normal matrix a (m×m) and, unless <paramref name="b"/> is empty, right-hand side b of the first
    /// <paramref name="count"/> design rows.</summary>
    static void RimNormal(ReadOnlySpan<double> rows, int count, int m, Span<double> a, Span<double> b) {
        a[..(m * m)].Clear();
        if (!b.IsEmpty) b[..m].Clear();
        for (int k = 0; k < count; k++) {
            var row = rows.Slice(k * (m + 1), m + 1);
            for (int i = 0; i < m; i++) for (int j = 0; j < m; j++) a[i * m + j] += row[i] * row[j];
            if (!b.IsEmpty) for (int i = 0; i < m; i++) b[i] += row[i] * row[m];
        }
    }

    /// <summary>Order by angle, ties by index (a stable sort by angle).</summary>
    readonly struct ByAngle : IComparer<(double Angle, int Index)> {
        public int Compare((double Angle, int Index) p, (double Angle, int Index) q) {
            int o = p.Angle.CompareTo(q.Angle);
            return o != 0 ? o : p.Index.CompareTo(q.Index);
        }
    }

    /// <summary>Vignetting cuts light away: clipped rim points lie inside. Remove the most-inside points
    /// (with a small angular guard band) until the rest scatters like noise around the rim model.
    /// <paramref name="m2Start"/>: fit the ellipticity (m = 2) from the start. An RC has strong astigmatism in the field
    /// corners (rim ellipticity of a pixel and more); a circle would call the ends of the minor axis "vignetted" and cut
    /// them away, which takes most of the astigmatism out of the fit.</summary>
    public CircleFit Rim(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, double guardDeg = 6, double maxRemove = 0.6, bool m2Start = true) {
        int n = xs.Length;
        Span<bool> keep = Take(ref _keep, n);
        keep.Fill(true);
        var c0 = Circle(xs, ys);
        if (c0 == null) return null;
        bool useM2 = m2Start;
        var c = RimFourier(xs, ys, keep, c0, useM2);
        if (c == null) { useM2 = false; c = RimFourier(xs, ys, keep, c0, false); }
        if (c == null) return null;
        double guard = guardDeg * Math.PI / 180;
        int kept = n;
        // per kept point and pass: polar angle around the current centre and residual against the rim model
        Span<double> ang = Take(ref _ang, n), res = Take(ref _rimRes, n), dif = Take(ref _dif, n);
        Span<(double Angle, int Index)> order = Take(ref _order, n);
        for (int it = 0; it < 60; it++) {
            int m = 0;
            for (int i = 0; i < n; i++) {
                if (!keep[i]) continue;
                double dx = xs[i] - c.Cx, dy = ys[i] - c.Cy, ph = Math.Atan2(dy, dx);
                ang[i] = ph;
                res[i] = Math.Sqrt(dx * dx + dy * dy) - (c.R + c.E2[0] * Math.Cos(2 * ph) + c.E2[1] * Math.Sin(2 * ph));
                order[m++] = (ph, i);
            }
            var keptPts = order[..m];
            // the point furthest inside (first one in index order on ties)
            int worst = -1; double wr = double.PositiveInfinity;
            foreach (var (_, i) in keptPts) if (res[i] < wr) { wr = res[i]; worst = i; }
            if (worst < 0) break; // no comparable residual (NaN points): keep the current fit
            // noise of the residuals from neighbour differences around the rim (a smooth clipped arc does not count)
            keptPts.Sort(default(ByAngle));
            for (int k = 1; k < m; k++) dif[k - 1] = Math.Abs(res[keptPts[k].Index] - res[keptPts[k - 1].Index]);
            var dv = dif[..Math.Max(0, m - 1)];
            var scale = Math.Max(0.02, dv.Length > 0 ? Statistics.MadToSigma * Statistics.UpperMedian(dv) / Math.Sqrt(2) : 0.1);
            if (wr > -Math.Max(3.5 * scale, 0.08)) {
                // nothing clearly cut away any more: allow the ellipticity once, then stop
                if (!useM2) { useM2 = true; var c2m = RimFourier(xs, ys, keep, c, true); if (c2m != null) c = c2m; continue; }
                break;
            }
            var aw = ang[worst];
            foreach (var (_, i) in keptPts) {
                var d = Math.Abs(Math.Atan2(Math.Sin(ang[i] - aw), Math.Cos(ang[i] - aw)));
                if (d < guard || i == worst) { keep[i] = false; kept--; }
            }
            if (kept < (1 - maxRemove) * n) { c.ClipFrac = 1; c.M2 = useM2; return c; }
            var c2 = RimFourier(xs, ys, keep, c, useM2);
            if (c2 == null) break;
            c = c2;
        }
        c.ClipFrac = 1 - kept / (double)n;
        c.M2 = useM2;
        return c;
    }
}
