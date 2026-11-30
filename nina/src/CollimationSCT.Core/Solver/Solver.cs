// Port of core/solver.js (SCT): observables -> secondary (and camera tilter) -> screw turns.
//   coma:  field-constant coma, as the sigma-even hole offset of a donut at the sensor centre (sensor mm)
//   beta:  field-linear astigmatism (complex, rim harmonic per mm of field): diagnostic, the secondary barely moves it
//   gamma: constant astigmatism (rim harmonic, mm): diagnostic (pinched optics)
//   T:     focal-plane tilt against the sensor (rad): camera tilter (and factory errors)
//   shift: image of the axial star on the sensor (mm): pointing; shows mirror shift
// All of them come from the exact optical model (ray tracer). Frame: the sensor frame (u right, v up in the image);
// the screws are given where they appear in the image.
// The secondary is the only collimation control of an SCT and it is practically a pure coma knob (study, docs/method.md
// section 3): coma -> 0 is the best setting; a field compromise gains nothing. What remains (focal-plane tilt, a little
// astigmatism) comes from the factory alignment and the camera and is reported, not "fixed" with the secondary.
using CollimationSCT.Core.Optics;

namespace CollimationSCT.Core.Solver;

public sealed class JacobianColumn { public double[] Coma, Beta, Gamma, T, Shift; }

public sealed class ModelJacobian {
    public Dictionary<string, JacobianColumn> Cols = new();
    public double[] RefComa, RefBeta, RefGamma, RefT, RefShift;
    public string[] Controls;
    public double[] Col(string c, string obs) => obs switch {
        "coma" => Cols[c].Coma, "beta" => Cols[c].Beta, "gamma" => Cols[c].Gamma, "T" => Cols[c].T, _ => Cols[c].Shift,
    };
    public double[] Ref(string obs) => obs switch { "coma" => RefComa, "beta" => RefBeta, "gamma" => RefGamma, "T" => RefT, _ => RefShift };
}

public sealed class Measurement {
    public double[] Coma, Beta, T, EComa, EBeta, ET;
    public double[] Get(string o) => o switch { "coma" => Coma, "beta" => Beta, _ => T };
    public double[] Err(string o) => o switch { "coma" => EComa, "beta" => EBeta, _ => ET };
}

public sealed class Estimate {
    public Dictionary<string, double> Est = new(), Err = new();
    public string[] Controls;
    /// <summary>Covariance of the controls (rad^2), same order as <see cref="Controls"/>.</summary>
    public double[][] Cov;
}

public sealed record ScrewAdvice(string Label, double AngleDeg, double MM, double Turns, double Deg) {
    public double ErrDeg { get; set; }
    /// <summary>Turns below this (deg) are not worth doing even with a tiny error bar (SCT: 1 coma tolerance is
    /// about 3 deg of a secondary screw with M3 x 0.5 threads).</summary>
    public const double MinUsefulTurnDeg = 0.5;
    /// <summary>A turn within its own error (or below <see cref="MinUsefulTurnDeg"/>): "leave it".</summary>
    public bool IsQuiet => Math.Abs(Deg) <= Math.Max(ErrDeg, MinUsefulTurnDeg);
}

/// <summary>Screw turns of the secondary; Tilter is null unless the estimate includes the camera tilt.</summary>
public sealed class Correction { public List<ScrewAdvice> Secondary = new(), Tilter; }

/// <summary>How the secondary turns are distributed over its three screws.</summary>
public enum TurnMode {
    /// <summary>Sum-free: the screws turn in and out alike, the secondary keeps its distance.</summary>
    Balanced,
    /// <summary>Only tighten: the screw that would be loosened most stays, the other two are tightened. Never loosens
    /// the secondary (it is held by the screws alone on many SCTs); the focus moves a little.</summary>
    TightenOnly,
}

/// <summary>Imaging tolerances (see <see cref="CollimationSolver.Tolerances"/>). Coma (hole offset, mm), Beta (rim
/// harmonic per mm), Gamma (mm), T (rad), ComaFree (mm, the coma-free point of a classic SCT; infinity for an aplanat),
/// Blur (mm), RCorner (mm), Seeing (arcsec), HolePerCs (hole offset per sagittal coma), KIso (field coma of the
/// design, hole offset per mm), Alpha (design astigmatism, rim harmonic per mm^2), N (f-ratio).</summary>
public sealed record Tolerances(double Coma, double Beta, double Gamma, double T, double ComaFree, double Blur, double RCorner,
                                double Seeing, double HolePerCs, double KIso, double Alpha, double N) {
    /// <summary>Coma tolerance as the length of the coma flare in arcsec (a third of the seeing).</summary>
    public double ComaArcsec => Seeing / 3;
    /// <summary>The design has a field coma that matters on this sensor (more than a coma tolerance in the corner): a
    /// classic SCT. Only then is the coma-free point worth showing (an aplanat's lies far off the sensor).</summary>
    public bool HasComaFree => double.IsFinite(ComaFree) && Math.Abs(KIso) * RCorner > Coma;
}

public static class CollimationSolver {
    public static readonly string[] Secondary = { "sTiltX", "sTiltY" };
    public static readonly string[] Camera = { "camTiltX", "camTiltY" };
    public static readonly string[] Obs = { "coma", "beta", "gamma", "T", "shift" };

    /// <summary>Image measurement / geometric hole offset of the coma (simulator calibration, study: pooled ratio
    /// measured / true over the Monte-Carlo runs with the quadratic hole terms: 1.0).</summary>
    public const double ComaCal = 1.0;

    /// <summary>Errors the fit error does not see, added in quadrature to each component of eComa: ComaSys (mm) because
    /// the ground-layer seeing is the same for every star of a frame (the coma error falls with the number of frames,
    /// not of donuts), ComaRel x |coma| because a large coma is measured slightly compressed. Fitted to the study's
    /// image Monte Carlo (60 s, 2", both sides and one side): 0.3-0.4 um + 2-3 % on the 8" tubes, 1 um + 4 % on the 11"
    /// (results/mc, rms error against rms fit error).</summary>
    public const double ComaSys = 0.4e-3, ComaRel = 0.04;

    /// <summary>Which way a positive displacement moves the part at a screw (+1 = towards the sky). Every positive turn
    /// is "tighten" (clockwise). Secondary: tightening pulls the secondary towards the screw head, i.e. towards the sky
    /// (Celestron, Meade, Bob's Knobs); <paramref name="tightenTowardsSky"/> false for push screws. Tilter: tightening
    /// pushes the camera away from the telescope.</summary>
    public static double ScrewSign(string part, bool tightenTowardsSky = true) => part == "secondary" ? (tightenTowardsSky ? 1 : -1) : -1;

    /// <summary>Screw azimuths in the sensor frame (deg from +u towards +v) from the angle of the first screw as it
    /// appears in the image (0 = top, clockwise) and the order of the others (clockwise or anticlockwise in the image).
    /// Hand test: a hand in front of the aperture at a screw shadows the intrafocal donut in the direction of that
    /// screw.</summary>
    public static double[] ScrewsFromImage(double deg, bool cw = true) =>
        Enumerable.Range(0, 3).Select(k => { var a = 90 - (deg + (cw ? 1 : -1) * 120 * k); return ((a % 360) + 540) % 360 - 180; }).ToArray();

    sealed record Observed(double[] Coma, double[] Beta, double[] Gamma, double[] T, double[] Shift, double KIso, double Alpha);

    static Observed Observe(ScopeConfig sc, MisalignState st) {
        var t = new SCTelescope(sc, st).ComputeTruth(n: 5);
        return new Observed(t.Coma, t.Beta, t.Gamma, t.T, new[] { t.Chief[0], t.Chief[1] }, t.KIso, t.Alpha);
    }

    /// <summary>"tilter": secondary and camera tilter; anything else: the secondary alone.</summary>
    public static string[] ControlsFor(string target) => target == "tilter" ? Secondary.Concat(Camera).ToArray() : Secondary;

    /// <summary>Jacobian d(obs)/d(controls) by central differences of the exact optical model (angles per rad).</summary>
    public static ModelJacobian Jacobian(ScopeConfig sc, MisalignState state = null, string[] controls = null, double h = 2e-4) {
        state ??= MisalignState.Zero;
        controls ??= Secondary.Concat(Camera).ToArray();
        var j = new ModelJacobian { Controls = controls };
        // the columns are independent ray traces: compute them in parallel (results identical to the serial run)
        var cols = new JacobianColumn[controls.Length];
        Parallel.For(0, controls.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 6) }, i => {
            var c = controls[i];
            var p = Observe(sc, state.With(c, state.Get(c) + h));
            var m = Observe(sc, state.With(c, state.Get(c) - h));
            double[] D(double[] a, double[] b) => new[] { (a[0] - b[0]) / (2 * h), (a[1] - b[1]) / (2 * h) };
            cols[i] = new JacobianColumn { Coma = D(p.Coma, m.Coma), Beta = D(p.Beta, m.Beta), Gamma = D(p.Gamma, m.Gamma), T = D(p.T, m.T), Shift = D(p.Shift, m.Shift) };
        });
        for (int i = 0; i < controls.Length; i++) j.Cols[controls[i]] = cols[i];
        var r = Observe(sc, state);
        j.RefComa = r.Coma; j.RefBeta = r.Beta; j.RefGamma = r.Gamma; j.RefT = r.T; j.RefShift = r.Shift;
        return j;
    }

    static Estimate SolveWeighted(string[] controls, List<double[]> rows, List<double> rhs, List<double> w) {
        int m = controls.Length;
        var a = new double[m][]; for (int i = 0; i < m; i++) a[i] = new double[m];
        var b = new double[m];
        for (int k = 0; k < rows.Count; k++) for (int i = 0; i < m; i++) { b[i] += w[k] * rows[k][i] * rhs[k]; for (int jj = 0; jj < m; jj++) a[i][jj] += w[k] * rows[k][i] * rows[k][jj]; }
        var x = LinAlg.Solve(a, b);
        var cov = LinAlg.Inverse(a);
        var e = new Estimate { Controls = controls, Cov = cov };
        for (int i = 0; i < m; i++) { e.Est[controls[i]] = x[i]; e.Err[controls[i]] = Math.Sqrt(Math.Max(0, cov[i][i])); }
        return e;
    }

    /// <summary>Secondary (and tilter) setting that reproduces the measured observables (target "coma" of the study):
    /// the coma alone fixes the secondary; with the target "tilter" (and a measured T) the camera tilt is estimated
    /// as well. Weights are the measurement errors. Without a T the tilter is left out.</summary>
    public static Estimate Estimate(ModelJacobian j, Measurement meas, string target = "secondary") {
        bool tilter = target == "tilter" && meas.T != null;
        var controls = ControlsFor(tilter ? "tilter" : "secondary");
        var rows = new List<double[]>(); var rhs = new List<double>(); var w = new List<double>();
        foreach (var o in tilter ? new[] { "coma", "T" } : new[] { "coma" }) {
            var val = meas.Get(o);
            if (val == null) continue;
            for (int k = 0; k < 2; k++) {
                rows.Add(controls.Select(c => j.Col(c, o)[k]).ToArray());
                rhs.Add(val[k] - j.Ref(o)[k]);
                var e = meas.Err(o)?[k] ?? 1e-4;
                w.Add(1 / (e * e));
            }
        }
        return SolveWeighted(controls, rows, rhs, w);
    }

    /// <summary>Plate tilt -> axial displacement at each screw (rotation Ry(ay)Rx(ax): dz = ax*y - ay*x), times
    /// <paramref name="sign"/> (see <see cref="ScrewSign"/>). Piston-free unless a screw is fixed.</summary>
    public static double[] ScrewDisplacements(Screws s, double ax, double ay, double sign = 1, int? fixedScrew = null) {
        var d = s.Angles.Select(deg => { var a = deg * Math.PI / 180; return sign * (ax * s.Radius * Math.Sin(a) - ay * s.Radius * Math.Cos(a)); }).ToArray();
        var p = fixedScrew is int f ? d[f] : d.Average();
        return d.Select(v => v - p).ToArray();
    }

    /// <summary>Correction (undo the estimated tilts) as screw turns. Positive = tighten. The tilter only when the
    /// estimate contains the camera tilt. <paramref name="reducerFactor"/>: the model works in the telescope's own focal
    /// plane (a reducer is a pure scale m, the sensor mapped by pixel / m); a camera tilt there is the physical tilt
    /// behind the reducer divided by m (lateral scale m, axial m^2), so the tilter turns by m x the model tilt.</summary>
    public static Correction Correction(ScopeConfig sc, IReadOnlyDictionary<string, double> est, TurnMode mode = TurnMode.Balanced, bool tightenTowardsSky = true, double reducerFactor = 1) {
        double G(string k) => est.TryGetValue(k, out var v) ? v : 0;
        double sign = ScrewSign("secondary", tightenTowardsSky);
        var ds = ScrewDisplacements(sc.SecondaryScrews, -G("sTiltX"), -G("sTiltY"), sign);
        // only tighten: keep the screw that would be loosened most, the others turn by the difference
        if (mode == TurnMode.TightenOnly) { var min = ds.Min(); ds = ds.Select(v => v - min).ToArray(); }
        List<ScrewAdvice> Mk(Screws s, double[] d) => d.Select((mm, i) => new ScrewAdvice(s.Labels[i], s.Angles[i], mm, mm / s.Pitch, 360 * mm / s.Pitch)).ToList();
        var c = new Correction { Secondary = Mk(sc.SecondaryScrews, ds) };
        if (est.ContainsKey("camTiltX") && sc.TilterScrews != null)
            c.Tilter = Mk(sc.TilterScrews, ScrewDisplacements(sc.TilterScrews, -G("camTiltX") * reducerFactor, -G("camTiltY") * reducerFactor, ScrewSign("tilter")));
        return c;
    }

    /// <summary>Plane tilt caused by turning one screw by deg (positive = tighten), inverse of ScrewDisplacements.</summary>
    public static (double Ax, double Ay) TiltFromScrew(Screws s, int idx, double deg, double sign = 1) {
        var dz = s.Angles.Select((_, i) => i == idx ? deg / 360 * s.Pitch : 0).ToArray();
        var rows = s.Angles.Select(a => { var r = a * Math.PI / 180; return new[] { sign * s.Radius * Math.Sin(r), -sign * s.Radius * Math.Cos(r), 1 }; }).ToArray();
        var x = LinAlg.Solve(rows, dz);
        return (x[0], x[1]);
    }

    /// <summary>Sagittal coma C_s (vector, mm) of the star at q at its best focus: half the offset of the centroid of the
    /// rim ring from the chief ray.</summary>
    public static double[] ComaCs(SCTelescope scope, double[] q = null) {
        q ??= new[] { 0.0, 0.0 };
        var u = scope.DirectionFor(q);
        double a = scope.Sc.D / 2;
        var t = scope.With(scope.St with { Focus = scope.BestFocusAt(q) });
        var ch = t.ImageOf(u);
        var o = new double[4];
        double mx = 0, my = 0;
        for (int k = 0; k < 64; k++) {
            double ph = 2 * Math.PI * k / 64;
            t.TracePupil(a * Math.Cos(ph), a * Math.Sin(ph), u, 0, o);
            mx += o[0] / 64; my += o[1] / 64;
        }
        return new[] { (mx - ch[0]) / 2, (my - ch[1]) / 2 };
    }

    /// <summary>Imaging tolerances for a design seeing (arcsec): an aberration may blur a star by at most a third of the
    /// seeing FWHM (blur b, mm on the sensor).
    ///   coma:  tangential length 3 C_s &lt;= b; the hole offset of a donut is HolePerCs x C_s (traced, about 3 (1 - eps^2))
    ///   beta:  added astigmatism in the corner |beta| r_corner (rim harmonic) &lt;= b / 2
    ///   gamma: constant astigmatism |gamma| &lt;= b / 2
    ///   T:     corner defocus T r_corner / N &lt;= b
    /// For a classic SCT the coma tolerance also limits the coma-free point: |c0 / k|.
    /// <paramref name="design"/>: the aligned truth if already known (saves a trace).</summary>
    public static Tolerances Tolerances(ScopeConfig sc, double designSeeing = 2, Truth design = null) {
        double n = sc.F / sc.D;
        double blur = designSeeing / 206265 * sc.F / 3;
        double rc = Math.Sqrt(sc.Nx * (double)sc.Nx + sc.Ny * (double)sc.Ny) / 2 * sc.Pixel * 1e-3;
        // hole offset per sagittal coma, from a small secondary tilt (theory 3 (1 - eps^2) for small coma)
        var mis = new SCTelescope(sc, MisalignState.Zero with { STiltX = 3e-4 });
        double holePerCs = Math.Abs(mis.ComputeTruth(n: 3).Coma[1] / ComaCs(mis)[1]);
        var t0 = design ?? new SCTelescope(sc).ComputeTruth(n: 5);
        double coma = holePerCs * blur / 3;
        return new Tolerances(coma, blur / 2 / rc, blur / 2, blur * n / rc,
            Math.Abs(t0.KIso) > 1e-4 ? coma / Math.Abs(t0.KIso) : double.PositiveInfinity,
            blur, rc, designSeeing, holePerCs, t0.KIso, t0.Alpha, n);
    }

    /// <summary>Same tolerances for another design seeing (they scale with the blur; no new trace).</summary>
    public static Tolerances Rescale(Tolerances t, double designSeeing) {
        double f = designSeeing / t.Seeing;
        return t with {
            Coma = t.Coma * f, Beta = t.Beta * f, Gamma = t.Gamma * f, T = t.T * f, ComaFree = t.ComaFree * f, Blur = t.Blur * f, Seeing = designSeeing,
        };
    }
}
