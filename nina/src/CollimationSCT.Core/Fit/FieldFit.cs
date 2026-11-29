// Port of core/fieldfit.js (SCT version, taken over from the RC project): per-donut samples -> field models ->
// coma (field-constant, plus field coma k and quadratic terms), astigmatism field, T (focal-plane tilt), field
// curvature, H / G (holder shadow parallax, small in an SCT). The RC plugin's focus-side reading from the hole slope
// (manual focusing) is left out: G is too small in an SCT.
using CollimationSCT.Core.Analysis;
using CollimationSCT.Core.Optics;

namespace CollimationSCT.Core.Fit;

/// <summary>One measured donut in sensor coordinates (mm). E2: m = 2 harmonic of the rim radius in the sensor frame
/// (null if the rim fit had no m = 2 term), EE its error.</summary>
public sealed record DonutSample(double[] Q, double[] Hole, double R, double ER, double EH, int Sigma, int Frame, double Clip, double[] E2 = null, double EE = 0);

public sealed class HoleFieldResult {
    public double[] G, G0, C0, EC0, H, EH;
    /// <summary>Covariance of the four G parameters (row major u_u, u_v, v_u, v_v), null with G fixed.</summary>
    public double[][] CovG;
    public double KIso, EK;
    public int Used; public double Chi;
}

/// <summary>Sigma-even part of the rim ellipticity (only measurable with both focus sides): Delta = constant
/// (guiding, wind), Eps q^2 + Eta q = vignetting towards the field edge.</summary>
public sealed record EvenEllipticity(double[] Delta, double Eps, double[] Eta);

public sealed class AstigFieldResult {
    public bool Both;
    public double Alpha, EAlpha;
    public double[] Beta, Gamma, EBeta, EGamma, Centre, ECentre;
    public double[][] Nodes;
    public EvenEllipticity Even;
    public int Used; public double Chi;
}

public sealed class OneSideResult {
    public bool Separable;
    public double KIso, EK, RhoBar; public int Sigma;
    public double[] G0, C0, EC0, H, EH, D0, ED0;
    public int Used; public double Chi;
}

public sealed class SizeFieldResult {
    public double[] T, ET; public double Curv, ECurv;
    /// <summary>Sigma-odd size terms (u, v, |q|^2), null when not fitted.</summary>
    public double[] Odd;
    public List<(int Frame, double Focus)> Focus = new();
    public int Used; public double Chi;
}

public static class FieldFit {
    public static double[] PixToSensor(double x, double y, int W, int H, double pixMM) => new[] { (x - W / 2.0) * pixMM, (H / 2.0 - y) * pixMM };

    /// <summary>Convert analysed donuts of one frame. focusMM: + = extrafocal. The pixel frame has y down, so the
    /// sin 2phi part of the rim ellipticity changes sign in the sensor frame.</summary>
    public static List<DonutSample> DonutSamples(FrameAnalysis an, int frameId, double focusMM, double pixMM) {
        int sgn = Math.Sign(focusMM);
        return an.Items.Where(d => d.Inner != null).Select(d => new DonutSample(
            PixToSensor(d.Outer.Cx, d.Outer.Cy, an.W, an.H, pixMM),
            new[] { (d.Inner.Cx - d.Outer.Cx) * pixMM, -(d.Inner.Cy - d.Outer.Cy) * pixMM },
            d.Outer.R * pixMM, d.Outer.ER * pixMM,
            Math.Sqrt(d.Inner.Ex * d.Inner.Ex + d.Inner.Ey * d.Inner.Ey + d.Outer.Ex * d.Outer.Ex + d.Outer.Ey * d.Outer.Ey) * pixMM,
            sgn, frameId, d.Outer.ClipFrac,
            d.Outer.M2 ? new[] { d.Outer.E2[0] * pixMM, -d.Outer.E2[1] * pixMM } : null,
            d.Outer.Rms * Math.Sqrt(2.0 / Math.Max(10, d.Outer.Used)) * pixMM)).ToList();
    }

    sealed record Fit(double[] Sol, double[][] Cov, int Used, double Chi);

    /// <summary>Iteratively clipped weighted least squares. build(sample) -> the sample's rows (row, y, weight);
    /// a sample is dropped when its residual exceeds clip * 1.48 * the median residual of the used samples.</summary>
    static Fit RobustFit(Func<DonutSample, List<(double[] r, double y, double w)>> build, IList<DonutSample> samples, int nPar, double clip = 3.5, int iters = 4) {
        int ns = samples.Count;
        var built = new List<(double[] r, double y, double w)>[ns]; // the rows do not change between iterations
        for (int k = 0; k < ns; k++) built[k] = build(samples[k]);
        // weighted squared residuals of sample k, added to acc row by row
        void Chi2(int k, double[] sol, ref double acc, ref int n) {
            foreach (var (r, y, w) in built[k]) { double p = 0; for (int i = 0; i < nPar; i++) p += r[i] * sol[i]; acc += w * (y - p) * (y - p); n++; }
        }
        var use = new bool[ns]; Array.Fill(use, true);
        var res = new double[ns];
        double[] sol = null; double chi = 1;
        List<double[]> rows = null; List<double> wts = null;
        for (int it = 0; it < iters; it++) {
            rows = new(); var rhs = new List<double>(); wts = new();
            for (int k = 0; k < ns; k++) if (use[k]) foreach (var (r, y, w) in built[k]) { rows.Add(r); rhs.Add(y); wts.Add(w); }
            if (rows.Count < nPar + 2) return null;
            sol = LinAlg.Lstsq(rows, rhs, wts);
            int cnt = 0;
            for (int k = 0; k < ns; k++) { double r2 = 0; Chi2(k, sol, ref r2, ref cnt); res[k] = Math.Sqrt(r2); }
            var ur = res.Where((_, k) => use[k]).OrderBy(v => v).ToList();
            var med = ur.Count > 0 ? ur[ur.Count >> 1] : 1;
            if (!(med > 0)) med = 1; // 0 or NaN, like `|| 1` in the JS reference
            bool changed = false;
            for (int k = 0; k < ns; k++) { var u = res[k] < clip * 1.48 * med; if (u != use[k]) changed = true; use[k] = u; }
            double ss = 0; int n = 0;
            for (int k = 0; k < ns; k++) if (use[k]) Chi2(k, sol, ref ss, ref n);
            chi = ss / Math.Max(1, n - nPar);
            if (!changed) break;
        }
        if (sol.Any(v => !double.IsFinite(v))) return null;
        var cov = LinAlg.LstsqCov(rows, wts).Select(r => r.Select(v => v * chi).ToArray()).ToArray();
        return new Fit(sol, cov, use.Count(u => u), chi);
    }

    static double[] Propagate(double[] a, double[][] cov) => new[] { 0, 1 }.Select(i => {
        double v = 0;
        for (int j = 0; j < 2; j++) for (int k = 0; k < 2; k++) v += a[2 * i + j] * cov[j][k] * a[2 * i + k];
        return Math.Sqrt(Math.Max(v, 0));
    }).ToArray();

    static double[][] Sub2(double[][] cov, int i) => new[] { new[] { cov[i][i], cov[i][i + 1] }, new[] { cov[i + 1][i], cov[i + 1][i + 1] } };
    static double Sd(double[][] cov, int i) => Math.Sqrt(Math.Max(0, cov[i][i]));

    /// <summary>Both focus sides: h = sigma (R/a)(G q + g0) + k q + c0 (+ quadratic terms). G: parallax of the holder
    /// shadow (free, or fixed to theory; small in an SCT, the holder sits at the aperture stop), k: field-linear coma
    /// (8 um per mm on a classic SCT, about zero on an aplanat), c0: coma at the sensor centre.
    /// quad: sigma-even quadratic field terms (u^2, uv, v^2 per component): the large field coma of a classic SCT is
    /// measured slightly compressed at the field edge, and misalignment adds field-quadratic coma; both would bias c0
    /// without them (study: coma error 0.41 -> 0.19 tolerances on a classic 8").</summary>
    public static HoleFieldResult FitHoleField(IList<DonutSample> samples, ScopeConfig sc, double[] fixG = null, bool isoK = true, double floor = 0.4e-3, bool quad = true) {
        double a = sc.D / 2;
        bool freeG = fixG == null;
        int n = 0, iG = -1, iK = -1;
        if (freeG) { iG = n; n += 4; }
        int ig0 = n; n += 2;
        if (isoK) iK = n++;
        int ic0 = n; n += 2;
        int iQ = -1;
        if (quad) { iQ = n; n += 6; }
        List<(double[], double, double)> Build(DonutSample s) {
            var sr = s.Sigma * s.R / a;
            var w = 1 / (s.EH * s.EH + floor * floor);
            var outp = new List<(double[], double, double)>();
            for (int c = 0; c < 2; c++) {
                var r = new double[n]; var y = s.Hole[c];
                if (freeG) { r[iG + 2 * c] = sr * s.Q[0]; r[iG + 2 * c + 1] = sr * s.Q[1]; } else y -= sr * (fixG[2 * c] * s.Q[0] + fixG[2 * c + 1] * s.Q[1]);
                r[ig0 + c] = sr;
                if (isoK) r[iK] = s.Q[c];
                r[ic0 + c] = 1;
                if (quad) { r[iQ + 3 * c] = s.Q[0] * s.Q[0]; r[iQ + 3 * c + 1] = s.Q[0] * s.Q[1]; r[iQ + 3 * c + 2] = s.Q[1] * s.Q[1]; }
                outp.Add((r, y, w));
            }
            return outp;
        }
        var fit = RobustFit(Build, samples, n);
        if (fit == null) return null;
        var p = fit.Sol;
        var G = freeG ? p[iG..(iG + 4)] : fixG;
        var g0 = new[] { p[ig0], p[ig0 + 1] };
        var gi = LinAlg.Inv2(G);
        return new HoleFieldResult {
            G = G, G0 = g0, C0 = new[] { p[ic0], p[ic0 + 1] }, Used = fit.Used, Chi = fit.Chi,
            H = LinAlg.Mv(gi, g0).Select(v => -v).ToArray(), EH = Propagate(gi, Sub2(fit.Cov, ig0)),
            EC0 = new[] { Sd(fit.Cov, ic0), Sd(fit.Cov, ic0 + 1) },
            KIso = isoK ? p[iK] : 0, EK = isoK ? Sd(fit.Cov, iK) : 0,
            CovG = freeG ? Enumerable.Range(0, 4).Select(i => Enumerable.Range(0, 4).Select(k => fit.Cov[iG + i][iG + k]).ToArray()).ToArray() : null,
        };
    }

    /// <summary>
    /// Astigmatism field from the rim ellipticity e2 of every donut (complex, sensor frame, q = u + iv):
    ///   e2 = sigma (alpha q^2 + beta q + gamma) + delta + eps q^2 + eta q
    /// The astigmatism part turns by 90 deg between intra- and extrafocal (sigma-odd); the rest does not and is only
    /// separable with both sides (guiding, wind; vignetting towards the field edge). alpha: real design astigmatism,
    /// beta: field-linear astigmatism of a misalignment, gamma: constant astigmatism (pinched / astigmatic mirror).
    /// centre = -beta / (2 alpha); the zeros lie at centre +- sqrt(centre^2 - gamma / alpha).
    /// One side: <paramref name="even"/> (calibrated from a both-side window) is subtracted; alpha best fixed too.
    /// </summary>
    public static AstigFieldResult FitAstigField(IList<DonutSample> samples, double floor = 0.3e-3, double? fixAlpha = null, EvenEllipticity even = null) {
        var use = samples.Where(s => s.E2 != null).ToList();
        if (use.Count < 12) return null;
        bool both = use.Select(s => Math.Sign(s.Sigma)).Distinct().Count() == 2;
        bool freeA = fixAlpha == null;
        int iA = 0, iB = freeA ? 1 : 0, iG = iB + 2, iD = iG + 2, iE = iD + 2, iH = iE + 1, n = both ? iH + 2 : iD;
        var ev = !both ? even : null;
        List<(double[], double, double)> Build(DonutSample s) {
            int sg = Math.Sign(s.Sigma); double u = s.Q[0], v = s.Q[1];
            double[] q2 = { u * u - v * v, 2 * u * v };
            var w = 1 / (s.EE * s.EE + floor * floor);
            var outp = new List<(double[], double, double)>(2);
            for (int c = 0; c < 2; c++) {
                var r = new double[n]; var y = s.E2[c];
                if (freeA) r[iA] = sg * q2[c]; else y -= sg * fixAlpha.Value * q2[c];
                r[iB] = sg * (c == 0 ? u : v); r[iB + 1] = sg * (c == 0 ? -v : u);
                r[iG + c] = sg;
                if (both) {
                    r[iD + c] = 1; r[iE] = q2[c];
                    r[iH] = c == 0 ? u : v; r[iH + 1] = c == 0 ? -v : u;
                } else if (ev != null) y -= ev.Delta[c] + ev.Eps * q2[c] + (c == 0 ? ev.Eta[0] * u - ev.Eta[1] * v : ev.Eta[0] * v + ev.Eta[1] * u);
                outp.Add((r, y, w));
            }
            return outp;
        }
        var fit = RobustFit(Build, use, n);
        if (fit == null) return null;
        var p = fit.Sol; var cv = fit.Cov;
        double alpha = freeA ? p[iA] : fixAlpha.Value;
        var beta = new[] { p[iB], p[iB + 1] }; var gamma = new[] { p[iG], p[iG + 1] };
        var centre = new[] { -beta[0] / (2 * alpha), -beta[1] / (2 * alpha) };
        var eCentre = new double[2];
        for (int i = 0; i < 2; i++) {
            var g = new double[n];
            g[iB + i] = -1 / (2 * alpha);
            if (freeA) g[iA] = beta[i] / (2 * alpha * alpha);
            double vv = 0;
            for (int a = 0; a < n; a++) for (int b = 0; b < n; b++) vv += g[a] * cv[a][b] * g[b];
            eCentre[i] = Math.Sqrt(Math.Max(0, vv));
        }
        return new AstigFieldResult {
            Both = both, Alpha = alpha, EAlpha = freeA ? Sd(cv, iA) : 0, Beta = beta, Gamma = gamma,
            EBeta = new[] { Sd(cv, iB), Sd(cv, iB + 1) }, EGamma = new[] { Sd(cv, iG), Sd(cv, iG + 1) },
            Centre = centre, ECentre = eCentre, Used = fit.Used, Chi = fit.Chi,
            Even = both ? new EvenEllipticity(new[] { p[iD], p[iD + 1] }, p[iE], new[] { p[iH], p[iH + 1] }) : null,
            Nodes = AstigNodes(alpha, beta, gamma),
        };
    }

    /// <summary>The two zeros of alpha q^2 + beta q + gamma (complex, alpha real).</summary>
    public static double[][] AstigNodes(double alpha, double[] beta, double[] gamma) {
        double cx = -beta[0] / (2 * alpha), cy = -beta[1] / (2 * alpha);
        double sx = cx * cx - cy * cy - gamma[0] / alpha, sy = 2 * cx * cy - gamma[1] / alpha;
        double m = Math.Sqrt(sx * sx + sy * sy), ph = Math.Atan2(sy, sx) / 2;
        double rx = Math.Sqrt(m) * Math.Cos(ph), ry = Math.Sqrt(m) * Math.Sin(ph);
        return new[] { new[] { cx + rx, cy + ry }, new[] { cx - rx, cy - ry } };
    }

    /// <summary>sigma R 2N = focus_frame + s_u u + s_v v + c2 |q|^2 (+ sigma (o_u u + o_v v + o_2 |q|^2));
    /// T = -(s_u, s_v) (best-focus surface tilt).
    /// SCT: the donut size is |distance from focus| times a scale that varies over the field (cone angle: radially, and
    /// linearly when misaligned). That part flips sign with the focus side; with both sides it is fitted (sigma-odd
    /// terms, <paramref name="odd"/> = null: whenever both sides are present) so that it cannot leak into T and the
    /// curvature when the two sides cover the field differently.</summary>
    public static SizeFieldResult FitSizeField(IList<DonutSample> samples, ScopeConfig sc, double floor = 0.3e-3, bool curvature = true, bool? odd = null) {
        var n2 = 2 * sc.F / sc.D;
        var frames = samples.Select(s => s.Frame).Distinct().ToList();
        bool useOdd = odd ?? samples.Select(s => Math.Sign(s.Sigma)).Distinct().Count() == 2;
        int iOdd = frames.Count + (curvature ? 3 : 2);
        int nf = frames.Count, n = iOdd + (useOdd ? 3 : 0);
        List<(double[], double, double)> Build(DonutSample s) {
            var r = new double[n];
            r[frames.IndexOf(s.Frame)] = 1;
            r[nf] = s.Q[0]; r[nf + 1] = s.Q[1];
            double q2 = s.Q[0] * s.Q[0] + s.Q[1] * s.Q[1];
            if (curvature) r[nf + 2] = q2;
            if (useOdd) { int sg = Math.Sign(s.Sigma); r[iOdd] = sg * s.Q[0]; r[iOdd + 1] = sg * s.Q[1]; r[iOdd + 2] = sg * q2; }
            var e = s.ER * n2;
            return new() { (r, s.Sigma * s.R * n2, 1 / (e * e + floor * n2 * floor * n2)) };
        }
        var fit = RobustFit(Build, samples, n);
        if (fit == null) return null;
        var p = fit.Sol;
        var res = new SizeFieldResult {
            T = new[] { -p[nf], -p[nf + 1] }, ET = new[] { Math.Sqrt(Math.Max(0, fit.Cov[nf][nf])), Math.Sqrt(Math.Max(0, fit.Cov[nf + 1][nf + 1])) },
            Curv = curvature ? p[nf + 2] : 0, ECurv = curvature ? Math.Sqrt(Math.Max(0, fit.Cov[nf + 2][nf + 2])) : 0, Used = fit.Used, Chi = fit.Chi,
            Odd = useOdd ? p[iOdd..(iOdd + 3)] : null,
        };
        for (int i = 0; i < nf; i++) res.Focus.Add((frames[i], p[i]));
        return res;
    }

    /// <summary>Theoretical parallax matrix of the holder shadow, h_geo = sigma (R/a)(G q + g0), from the ray tracer.</summary>
    public static double[] TheoryG(ScopeConfig sc) => new SCTelescope(sc).ComputeTruth(n: 3).G;

    /// <summary>All frames on one side of focus, G fixed to theory. Two distances separate g0 and c0;
    /// with one distance only d0 = sigma*rho*g0 + c0 is measurable.</summary>
    /// <remarks>SCT: called with <paramref name="minRhoRatio"/> = infinity (never separable: G is too small to separate
    /// g0 from c0, and d0 is the coma within a few percent of a tolerance) and <paramref name="quad"/>.</remarks>
    public static OneSideResult FitHoleFieldOneSide(IList<DonutSample> samples, ScopeConfig sc, double[] G, double floor = 0.4e-3, double minRhoRatio = double.PositiveInfinity, bool quad = true) {
        if (samples.Count == 0) return null; // the percentile lookups below need data (JS: robustFit returns null)
        double a = sc.D / 2;
        var rhos = samples.Select(s => s.R / a).OrderBy(v => v).ToList();
        double r10 = rhos[(int)(rhos.Count * 0.1)], r90 = rhos[(int)(rhos.Count * 0.9)];
        bool separable = r90 / r10 >= minRhoRatio;
        int n0 = separable ? 5 : 3, n = n0 + (quad ? 6 : 0);
        List<(double[], double, double)> Build(DonutSample s) {
            var sr = s.Sigma * s.R / a;
            var w = 1 / (s.EH * s.EH + floor * floor);
            var outp = new List<(double[], double, double)>();
            for (int c = 0; c < 2; c++) {
                var r = new double[n];
                var y = s.Hole[c] - sr * (G[2 * c] * s.Q[0] + G[2 * c + 1] * s.Q[1]);
                r[0] = s.Q[c];
                if (separable) { r[1 + c] = sr; r[3 + c] = 1; } else r[1 + c] = 1;
                if (quad) { r[n0 + 3 * c] = s.Q[0] * s.Q[0]; r[n0 + 3 * c + 1] = s.Q[0] * s.Q[1]; r[n0 + 3 * c + 2] = s.Q[1] * s.Q[1]; }
                outp.Add((r, y, w));
            }
            return outp;
        }
        var fit = RobustFit(Build, samples, n);
        if (fit == null) return null;
        var p = fit.Sol; var cv = fit.Cov;
        var res = new OneSideResult {
            Separable = separable, KIso = p[0], EK = Math.Sqrt(Math.Max(0, cv[0][0])), Used = fit.Used, Chi = fit.Chi,
            Sigma = Math.Sign(samples[0].Sigma), RhoBar = samples.Average(s => s.R / a),
        };
        if (separable) {
            res.G0 = new[] { p[1], p[2] }; res.C0 = new[] { p[3], p[4] };
            res.EC0 = new[] { Math.Sqrt(Math.Max(0, cv[3][3])), Math.Sqrt(Math.Max(0, cv[4][4])) };
            var gi = LinAlg.Inv2(G);
            res.H = LinAlg.Mv(gi, res.G0).Select(v => -v).ToArray();
            res.EH = Propagate(gi, new[] { new[] { cv[1][1], cv[1][2] }, new[] { cv[2][1], cv[2][2] } });
        } else {
            res.D0 = new[] { p[1], p[2] };
            res.ED0 = new[] { Math.Sqrt(Math.Max(0, cv[1][1])), Math.Sqrt(Math.Max(0, cv[2][2])) };
        }
        return res;
    }
    // ---- Orientation of the focus sides (focuser direction check) ----
    // With both sides in the window, a wrong focus sign on every frame flips the sigma-odd terms: the holder shadow
    // parallax G (EdgeHD type: |G| ~ 0.03) and the field curvature of the size fit (classic and aplanatic SCT).

    static double DotG(double[] A, double[] G) { double t = 0; for (int i = 0; i < 4; i++) t += A[i] * G[i]; return t; }

    /// <summary>Error of &lt;A, G&gt;/|G|^2 from the covariance of A.</summary>
    static double ProjErr(double[][] cov, double[] G) {
        double v = 0;
        for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) v += G[i] * cov[i][j] * G[j];
        return Math.Sqrt(Math.Max(0, v)) / DotG(G, G);
    }

    /// <summary>Orientation of the focus sides from a both-side hole fit (free G): &lt;G_fit, G&gt;/|G|^2 is +1, or -1
    /// if every frame carried the wrong side (defocused inwards first, focuser direction reversed).</summary>
    public static double FocusOrientation(double[] gFit, double[] g) => DotG(gFit, g) / DotG(g, g);

    /// <summary>Error of <see cref="FocusOrientation"/> from the covariance of the fitted G.</summary>
    public static double FocusOrientationErr(double[][] covG, double[] g) => covG == null ? double.PositiveInfinity : ProjErr(covG, g);
}
