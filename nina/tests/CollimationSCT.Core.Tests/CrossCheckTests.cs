// Cross-check of the C# solver against the JavaScript reference (core/solver.js): Jacobian of the secondary and the
// camera tilt, tolerances, screw turns, screw positions. Fixtures: experiments/export_fixtures.mjs (node).
// The ray tracer itself is checked in OpticsTests.
using System.Text.Json;
using CollimationSCT.Core.Fit;
using CollimationSCT.Core.Solver;
using Xunit;
using Xunit.Abstractions;
using static CollimationSCT.Core.Tests.SessionTests;

namespace CollimationSCT.Core.Tests;

public class CrossCheckTests {
    readonly ITestOutputHelper _out;
    public CrossCheckTests(ITestOutputHelper o) { _out = o; }

    static void Near(double[] exp, double[] act, double tol, string what) {
        for (int i = 0; i < exp.Length; i++) Assert.True(Math.Abs(exp[i] - act[i]) <= tol, $"{what}[{i}]: expected {exp[i]:G8}, got {act[i]:G8} (tol {tol:G3})");
    }
    static void Near(double exp, double act, double tol, string what) => Near(new[] { exp }, new[] { act }, tol, what);
    static double Rel(double[] v, double f) => f * v.Max(Math.Abs);

    [SkippableTheory]
    [InlineData("c8")]
    [InlineData("edge8")]
    public void SolverMatchesJs(string name) {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load(name);
        var o = c.GetProperty("solver");
        // Jacobian: central differences of the traced truth, identical arithmetic up to the iterative focus solves
        var j = CollimationSolver.Jacobian(sc);
        foreach (var col in o.GetProperty("jacobian").EnumerateObject()) {
            foreach (var obs in new[] { "coma", "beta", "gamma", "T", "shift" }) {
                var js = Arr(col.Value.GetProperty(obs));
                Near(js, j.Col(col.Name, obs), Rel(js, 1e-5) + 1e-9, $"J {obs} {col.Name}");
            }
        }
        var jr = o.GetProperty("jacobianRef");
        Near(Arr(jr.GetProperty("coma")), j.RefComa, 1e-9, "J ref coma");
        Near(Arr(jr.GetProperty("T")), j.RefT, 1e-9, "J ref T");
        // the secondary moves the coma, hardly anything else (the study's "coma knob")
        var cs = j.Cols["sTiltX"];
        _out.WriteLine($"{name}: coma per secondary tilt {Math.Sqrt(cs.Coma[0] * cs.Coma[0] + cs.Coma[1] * cs.Coma[1]):F3} mm/rad");
        // tolerances
        foreach (var (key, seeing) in new[] { ("tolerances", 2.0), ("tolerances3", 3.0) }) {
            var jt = o.GetProperty(key);
            var t = CollimationSolver.Tolerances(sc, seeing);
            Near(jt.GetProperty("holePerCs").GetDouble(), t.HolePerCs, 1e-9, "holePerCs");
            Near(jt.GetProperty("coma").GetDouble(), t.Coma, 1e-12, $"{key} coma");
            Near(jt.GetProperty("beta").GetDouble(), t.Beta, 1e-15, $"{key} beta");
            Near(jt.GetProperty("gamma").GetDouble(), t.Gamma, 1e-15, $"{key} gamma");
            Near(jt.GetProperty("T").GetDouble(), t.T, 1e-15, $"{key} T");
            Near(jt.GetProperty("kIso").GetDouble(), t.KIso, 1e-9, $"{key} kIso");
            Near(jt.GetProperty("alpha").GetDouble(), t.Alpha, 1e-12, $"{key} alpha");
            Near(jt.GetProperty("rCorner").GetDouble(), t.RCorner, 1e-12, $"{key} rCorner");
            var cf = jt.GetProperty("comaFree");
            if (cf.ValueKind == JsonValueKind.Null) Assert.True(double.IsPositiveInfinity(t.ComaFree));
            else Near(cf.GetDouble(), t.ComaFree, 1e-6 * cf.GetDouble(), $"{key} comaFree");
            // the rescaled tolerances are the same as the ones computed for that seeing
            var r = CollimationSolver.Rescale(CollimationSolver.Tolerances(sc, 2), seeing);
            Near(t.Coma, r.Coma, 1e-15, "rescaled coma"); Near(t.T, r.T, 1e-15, "rescaled T");
        }
        // screw turns: balanced, with the secondary pulled towards the sky by tightening, and the tilter
        var cor = o.GetProperty("correction");
        var est = cor.GetProperty("est").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble());
        var adv = CollimationSolver.Correction(sc, est, TurnMode.Balanced, tightenTowardsSky: false);
        var jsSec = cor.GetProperty("advice").EnumerateArray().Select(a => a.GetProperty("deg").GetDouble()).ToArray();
        // the study's correction() took "tighten" as moving the secondary towards the primary (push screws)
        Near(jsSec, adv.Secondary.Select(a => a.Deg).ToArray(), 1e-9, "correction secondary (push screws)");
        var pull = CollimationSolver.Correction(sc, est);
        Near(jsSec.Select(v => -v).ToArray(), pull.Secondary.Select(a => a.Deg).ToArray(), 1e-9, "correction secondary (pull screws)");
        Assert.NotNull(pull.Tilter);
        // theory G of the field fits = the model's
        Near(Arr(c.GetProperty("model").GetProperty("G")), FieldFit.TheoryG(sc), 1e-9, "theory G");
    }

    [SkippableFact]
    public void ScrewPositionsMatchJs() {
        Skip.If(FixtureDir() == null, Missing);
        foreach (var s in Root().GetProperty("screwsFromImage").EnumerateArray())
            Near(Arr(s.GetProperty("angles")), CollimationSolver.ScrewsFromImage(s.GetProperty("deg").GetDouble(), s.GetProperty("cw").GetBoolean()), 1e-9, "screwsFromImage");
    }

    [Fact]
    public void TighteningOneScrewTiltsTheSecondaryTowardsIt() {
        // screw 1 at the top of the image: tightening it pulls the secondary towards the sky there
        var sc = Optics.ScopeConfig.Default with { SecondaryScrews = new Optics.Screws(13, 0.794, CollimationSolver.ScrewsFromImage(0), new[] { "1", "2", "3" }) };
        var (ax, ay) = CollimationSolver.TiltFromScrew(sc.SecondaryScrews, 0, 90, CollimationSolver.ScrewSign("secondary"));
        // dz = ax y - ay x: positive at the top screw (x = 0, y = r)
        Assert.True(ax > 0);
        Assert.True(Math.Abs(ay) < 1e-12);
        // and the advice undoes such a tilt: balanced, 90 deg on screw 1 = +60 deg there and -30 deg on the others
        // (plus a piston), so the correction loosens screw 1 by 60 deg and tightens the others by 30 deg
        var adv = CollimationSolver.Correction(sc, new Dictionary<string, double> { ["sTiltX"] = ax, ["sTiltY"] = ay });
        Near(new[] { -60.0, 30, 30 }, adv.Secondary.Select(a => a.Deg).ToArray(), 1e-9, "undo");
    }

    [Fact]
    public void TurnErrorsComeFromTheCovariance() {
        // screws at 90, -30, -150 deg; an isotropic error of the secondary tilt (0.1 mrad) is the same on every screw:
        // 360 / pitch x radius x 0.1 mrad = 0.589 deg
        var sc = Optics.ScopeConfig.Default with { SecondaryScrews = new Optics.Screws(13, 0.794, CollimationSolver.ScrewsFromImage(0), new[] { "1", "2", "3" }) };
        var est = new Estimate { Controls = new[] { "sTiltX", "sTiltY" }, Cov = new[] { new[] { 1e-8, 0 }, new[] { 0, 1e-8 } } };
        est.Est["sTiltX"] = 2e-4; est.Est["sTiltY"] = -1e-4;
        var adv = CollimationSolver.Correction(sc, est.Est);
        CollimationSession.TurnErrors(sc, est, adv, TurnMode.Balanced, true, 1);
        double one = 360 / 0.794 * 13 * 1e-4;
        Near(new[] { one, one, one }, adv.Secondary.Select(a => a.ErrDeg).ToArray(), 1e-9, "balanced turn errors");
        // tighten only: the kept screw does not turn (no error), the others turn by their difference to it (chord sqrt 3)
        var only = CollimationSolver.Correction(sc, est.Est, TurnMode.TightenOnly);
        CollimationSession.TurnErrors(sc, est, only, TurnMode.TightenOnly, true, 1);
        int keep = Enumerable.Range(0, 3).Single(i => Math.Abs(only.Secondary[i].Deg) < 1e-12);
        for (int i = 0; i < 3; i++) Near(i == keep ? 0 : one * Math.Sqrt(3), only.Secondary[i].ErrDeg, 1e-9, $"tighten-only error {i}");
        // a correlated error (only along one axis) shows on the screws in proportion to their lever on that axis
        var axis = new Estimate { Controls = est.Controls, Cov = new[] { new[] { 1e-8, 0 }, new[] { 0, 0.0 } } };
        axis.Est["sTiltX"] = 2e-4; axis.Est["sTiltY"] = -1e-4;
        var a2 = CollimationSolver.Correction(sc, axis.Est);
        CollimationSession.TurnErrors(sc, axis, a2, TurnMode.Balanced, true, 1);
        var angles = sc.SecondaryScrews.Angles;
        Near(angles.Select(d => one * Math.Abs(Math.Sin(d * Math.PI / 180))).ToArray(), a2.Secondary.Select(a => a.ErrDeg).ToArray(), 1e-9, "one-axis turn errors");
    }
}
