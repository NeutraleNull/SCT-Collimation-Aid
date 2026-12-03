// CollimationSession with simulated SCT frames (experiments/export_fixtures.mjs): the whole pipeline against the JS
// reference (core/measure.js) and against the truth of the ray tracer; shake protection; focus sides swapped;
// manual focusing without a focuser.
using System.Text.Json;
using System.Text.Json.Serialization;
using CollimationSCT.Core.Optics;
using CollimationSCT.Core.Stability;
using Xunit;
using Xunit.Abstractions;

namespace CollimationSCT.Core.Tests;

public class SessionTests {
    readonly ITestOutputHelper _out;
    public SessionTests(ITestOutputHelper o) { _out = o; }

    internal const string Missing = "fixtures missing: run node experiments/export_fixtures.mjs";

    internal static string FixtureDir() {
        var d = AppContext.BaseDirectory;
        while (d != null && !File.Exists(Path.Combine(d, "tests", "fixtures", "fixtures.json"))) d = Path.GetDirectoryName(d);
        return d == null ? null : Path.Combine(d, "tests", "fixtures");
    }

    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    internal static ScopeConfig Scope(JsonElement e) => JsonSerializer.Deserialize<ScopeConfig>(e.GetRawText(), Json);

    internal sealed record Frame(float[] Data, int W, int H, double Focus);

    internal static JsonElement Root() => JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir(), "fixtures.json"))).RootElement;

    /// <summary>Scope and fixture entry of one case ("c8", "edge8").</summary>
    internal static (ScopeConfig Scope, JsonElement Case) Load(string name) {
        var c = Root().GetProperty("cases").GetProperty(name);
        return (Scope(c.GetProperty("scope")), c);
    }

    internal static List<Frame> Frames(JsonElement c, string scenario) =>
        c.GetProperty("scenarios").GetProperty(scenario).GetProperty("frames").EnumerateArray().Select(fr => {
            int w = fr.GetProperty("W").GetInt32(), h = fr.GetProperty("H").GetInt32();
            var raw = File.ReadAllBytes(Path.Combine(FixtureDir(), fr.GetProperty("file").GetString()));
            var data = new float[w * h];
            for (int i = 0; i < w * h; i++) data[i] = BitConverter.ToUInt16(raw, 2 * i);
            return new Frame(data, w, h, fr.GetProperty("focus").GetDouble());
        }).ToList();

    internal static double[] Arr(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();
    static double Hyp(double[] a, double[] b) => Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2));
    static void Near(double[] exp, double[] act, double tol, string what) {
        for (int i = 0; i < exp.Length; i++) Assert.True(Math.Abs(exp[i] - act[i]) <= tol, $"{what}[{i}]: expected {exp[i]:G6}, got {act[i]:G6} (tol {tol:G3})");
    }
    static void Near(double exp, double act, double tol, string what) => Near(new[] { exp }, new[] { act }, tol, what);

    /// <summary>The whole field moved by dx pixels (what a bumped telescope does), edge filled with sky.</summary>
    static Frame Shifted(Frame f, int dx) {
        var sky = f.Data.OrderBy(v => v).ElementAt(f.Data.Length / 2);
        var d = new float[f.Data.Length];
        for (int y = 0; y < f.H; y++) for (int x = 0; x < f.W; x++) d[y * f.W + x] = x - dx >= 0 && x - dx < f.W ? f.Data[y * f.W + x - dx] : sky;
        return f with { Data = d };
    }

    SessionResult Run(CollimationSession s, JsonElement c, string scenario, double focusSign = 1) {
        SessionResult r = null;
        var frames = c.GetProperty("scenarios").GetProperty(scenario).GetProperty("frames").EnumerateArray().ToList();
        var data = Frames(c, scenario);
        for (int i = 0; i < data.Count; i++) {
            r = s.AddFrame(data[i].Data, data[i].W, data[i].H, focusSign * data[i].Focus, 2);
            int jsN = frames[i].GetProperty("jsDonuts").GetInt32();
            _out.WriteLine($"frame {i} focus {data[i].Focus}: donuts C# {r.Stats.Used} / JS {jsN}, samples JS {frames[i].GetProperty("jsSamples").GetInt32()}");
            Assert.InRange(r.Stats.Used, jsN - 2, jsN + 2);
        }
        return r;
    }

    [SkippableTheory]
    [InlineData("c8", "both")]
    [InlineData("c8", "single")]
    [InlineData("edge8", "both")]
    public void PipelineMatchesJsAndTruth(string name, string scenario) {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load(name);
        var s = new CollimationSession(sc) { SeeingFwhmArcsec = 2, Target = "tilter" };
        var r = Run(s, c, scenario);
        var sce = c.GetProperty("scenarios").GetProperty(scenario);
        var js = sce.GetProperty("js");
        var truth = c.GetProperty("truth");
        _out.WriteLine($"{name} {scenario}: mode {r.MeasMode}, coma {r.Coma[0] * 1e3:F3},{r.Coma[1] * 1e3:F3} um (JS {string.Join(",", Arr(js.GetProperty("coma")).Select(v => (v * 1e3).ToString("F3")))}, truth {string.Join(",", Arr(truth.GetProperty("coma")).Select(v => (v * 1e3).ToString("F3")))}), tolerance {r.Tol.Coma * 1e3:F2} um");
        Assert.Equal(StabilityState.Stable, r.Stability.State); // steady simulated frames are all used
        Assert.Equal(sce.GetProperty("frames").GetArrayLength(), r.WindowFrames);
        Assert.Equal(js.GetProperty("mode").GetString() == "both" ? "both" : "single", r.MeasMode);
        // the port: the same donuts, the same fits (differences only from donuts at the detection threshold)
        Near(Arr(js.GetProperty("coma")), r.Coma, 0.05 * r.Tol.Coma, "coma vs JS");
        Near(js.GetProperty("kIso").GetDouble(), r.KIso, 0.05 * Math.Max(Math.Abs(r.KIsoModel), 1e-3), "field coma vs JS");
        // and the physics: coma within a fraction of its tolerance of the truth
        Near(Arr(truth.GetProperty("coma")), r.Coma, 0.3 * r.Tol.Coma, "coma vs truth");
        Assert.NotNull(r.Advice);
        Assert.Equal(3, r.Advice.Secondary.Count);
        Assert.NotEmpty(r.Tips);
        if (scenario == "both") {
            Near(Arr(js.GetProperty("T")), r.T, 0.03 * r.Tol.T, "T vs JS");
            Near(Arr(js.GetProperty("beta")), r.Beta, 0.03 * r.Tol.Beta, "beta vs JS");
            Near(Arr(js.GetProperty("gamma")), r.Gamma, 0.03 * r.Tol.Gamma, "gamma vs JS");
            Near(js.GetProperty("curv").GetDouble(), r.Curv, 2e-5, "curvature vs JS");
            Near(Arr(truth.GetProperty("T")), r.T, 0.3 * r.Tol.T, "T vs truth");
            // the sides were given right: the orientation check agrees, nothing is turned round
            _out.WriteLine($"orientation {r.Orientation:F2} ± {r.EOrientation:F2}, sides differ by {r.SideComaDiffTol:F2} tol, shift {r.SideShiftArcsec:F1}\"");
            Assert.False(r.SidesSwapped);
            Assert.Equal(1, r.FocusSign);
            Assert.True(r.Orientation > 0.5, $"orientation {r.Orientation}");
            // locked mirror: both sides alone see the same coma (no mirror shift), the field did not move
            Near(Arr(sce.GetProperty("extra").GetProperty("coma")), r.ComaExtra, 0.05 * r.Tol.Coma, "extrafocal coma vs JS");
            Near(Arr(sce.GetProperty("intra").GetProperty("coma")), r.ComaIntra, 0.05 * r.Tol.Coma, "intrafocal coma vs JS");
            Assert.True(r.SideComaDiffTol < Advisor.MirrorShiftTol);
            // the sides are compared only from four frames per side on (fewer scatter by up to a tolerance)
            var early = new CollimationSession(sc) { SeeingFwhmArcsec = 2 };
            var fr = Frames(c, scenario);
            SessionResult e = null;
            for (int i = 0; i < 6; i++) e = early.AddFrame(fr[i].Data, fr[i].W, fr[i].H, fr[i].Focus, 2);
            Assert.Equal("both", e.MeasMode);
            Assert.Null(e.SideComaDiffTol);
            Assert.True(r.SideShiftArcsec < 2);
            Assert.DoesNotContain(r.TipsFor("en"), t => t.Id == "optics.mirrorShift");
            // with a tilter, the estimate includes the camera
            Assert.NotNull(r.Advice.Tilter);
            Assert.Contains(r.TipsFor("en"), t => t.Id == "meas.both");
        } else {
            // one side: coma only, no tilt (unreliable on a classic SCT), no tilter turns
            Assert.Null(r.T);
            Assert.Null(r.Advice.Tilter);
            Assert.Contains(r.TipsFor("de"), t => t.Id == "meas.single");
        }
        // classic SCT: the coma-free point; aplanat / Edge: none
        if (sc.Type == SctType.Classic) {
            Assert.NotNull(r.ComaFree);
            var free = Arr(truth.GetProperty("comaFree"));
            _out.WriteLine($"coma-free point {r.ComaFree[0]:F3},{r.ComaFree[1]:F3} mm (truth {free[0]:F3},{free[1]:F3}), tolerance {r.Tol.ComaFree:F2} mm");
            Assert.True(Hyp(free, r.ComaFree) < 0.3 * r.Tol.ComaFree);
        } else Assert.Null(r.ComaFree);
    }

    [SkippableTheory]
    [InlineData("c8")]
    [InlineData("edge8")]
    public void SwappedFocusSidesAreTurnedRound(string name) {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load(name);
        var s = new CollimationSession(sc) { SeeingFwhmArcsec = 2 };
        // a focuser whose steps go inwards: every frame carries the wrong side
        bool swapped = false; SessionResult r = null;
        foreach (var f in Frames(c, "both")) { r = s.AddFrame(f.Data, f.W, f.H, -f.Focus, 2); swapped |= r.SidesSwapped; }
        _out.WriteLine($"{name}: swapped {swapped}, focus sign {r.FocusSign}, orientation {r.Orientation:F2} ± {r.EOrientation:F2}");
        Assert.True(swapped);
        Assert.Equal(-1, s.FocusSign);
        var js = c.GetProperty("scenarios").GetProperty("both").GetProperty("js");
        Near(Arr(js.GetProperty("T")), r.T, 0.03 * r.Tol.T, "T after turning round");
        Near(Arr(js.GetProperty("coma")), r.Coma, 0.05 * r.Tol.Coma, "coma after turning round");
    }

    [SkippableFact]
    public void WithoutFocuserOnlyTheComaIsMeasured() {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load("c8");
        // manual focusing: the plugin does not know the sides; both sides come in as "+3 mm"
        var s = new CollimationSession(sc) { SeeingFwhmArcsec = 2, SidesKnown = false, Target = "tilter" };
        SessionResult r = null;
        foreach (var f in Frames(c, "both")) r = s.AddFrame(f.Data, f.W, f.H, Math.Abs(f.Focus), 2);
        Assert.Equal("single", r.MeasMode);
        Assert.Null(r.T);
        Assert.Null(r.Advice.Tilter);
        Assert.False(r.SidesSwapped);
        Near(Arr(c.GetProperty("truth").GetProperty("coma")), r.Coma, 0.3 * r.Tol.Coma, "coma vs truth");
        Assert.Contains(r.TipsFor("en"), t => t.Id == "meas.manual");
    }

    /// <summary>Automatic workflow at rest on one side: with KeepSides the frames of the other side stay in the full window,
    /// and the coma of the two sides (of different age now) is not compared anew.</summary>
    [SkippableTheory]
    [InlineData(true, "both")]
    [InlineData(false, "single")]
    public void KeepSidesKeepsTheOtherSideInAFullWindow(bool keep, string mode) {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load("c8");
        var both = Frames(c, "both");
        var s = new CollimationSession(sc) { Window = both.Count };
        SessionResult r = null;
        foreach (var f in both) r = s.AddFrame(f.Data, f.W, f.H, f.Focus, 2);
        int other = s.AcceptedFrames(-1);
        Assert.True(other > 0 && s.AcceptedFrames(1) > 0);
        Assert.NotNull(r.SideComaDiffTol);
        var before = r.SideComaDiffTol;
        s.KeepSides = keep;
        var homeFrame = both.Last(f => f.Focus > 0);
        for (int i = 0; i < 2 * both.Count; i++) r = s.AddFrame(homeFrame.Data, homeFrame.W, homeFrame.H, homeFrame.Focus, 2);
        Assert.Equal(mode, r.MeasMode);
        Assert.Equal(keep ? other : 0, s.AcceptedFrames(-1));
        Assert.Equal(both.Count, r.WindowFrames);
        Assert.Equal(keep ? before : null, r.SideComaDiffTol);
    }

    /// <summary>The focuser rests on one side while the mount drifts (1.5" per frame): the field shift between the sides
    /// is taken right after a change of sides only, else the drift would look like a mirror shift.</summary>
    [SkippableFact]
    public void DriftAtRestIsNoMirrorShift() {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load("c8");
        var both = Frames(c, "both");
        var s = new CollimationSession(sc);
        SessionResult r = null;
        foreach (var f in both) r = s.AddFrame(f.Data, f.W, f.H, f.Focus, 2);
        Assert.InRange(r.SideShiftArcsec.Value, 0, 2);
        var homeFrame = both.Last(f => f.Focus > 0);
        for (int i = 1; i <= 6; i++) {
            var f = Shifted(homeFrame, 2 * i);
            r = s.AddFrame(f.Data, f.W, f.H, f.Focus, 2);
            Assert.True(r.Stability.Accept);
        }
        Assert.InRange(r.SideShiftArcsec.Value, 0, 2);
    }

    [SkippableFact]
    public void ShakenFramesAreDroppedAndAFieldJumpRestartsTheWindow() {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load("c8");
        var s = new CollimationSession(sc) { SeeingFwhmArcsec = 2 };
        var frames = Frames(c, "single");
        SessionResult r = null;
        foreach (var f in frames) r = s.AddFrame(f.Data, f.W, f.H, f.Focus, 2);
        Assert.Equal(4, r.WindowFrames);
        Assert.Equal("single", r.MeasMode);
        // the telescope is bumped: the field jumps by ~15" and stays there
        double asp = 206265 * s.PixMM / sc.F;
        int dx = (int)Math.Ceiling(15 / asp);
        var steps = new[] { 1, 2, 3, 0 }.Select(i => s.AddFrame(Shifted(frames[i], dx).Data, frames[i].W, frames[i].H, frames[i].Focus, 2)).ToList();
        foreach (var x in steps) _out.WriteLine($"{x.Stability.State} shift {x.Stability.ShiftArcsec:F1}\" reset {x.Stability.Reset} window {x.WindowFrames}");
        Assert.Equal(StabilityState.Disturbed, steps[0].Stability.State);
        Assert.Equal("shift", steps[0].Stability.Reason);
        Assert.False(steps[0].Stability.Accept);
        Assert.Equal(4, steps[0].WindowFrames); // not added
        Assert.Equal(StabilityState.Settling, steps[1].Stability.State);
        Assert.Equal(4, steps[1].WindowFrames);
        Assert.Equal(StabilityState.Stable, steps[2].Stability.State);
        Assert.True(steps[2].Stability.Reset);
        Assert.Equal(1, steps[2].WindowFrames); // the old frames describe the old secondary position
        Assert.False(steps[3].Stability.Reset);
        Assert.Equal(2, steps[3].WindowFrames);
        Assert.NotEmpty(steps[0].TipsFor("en"));
    }

    [SkippableFact]
    public void TurnModesAndScrewDirection() {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, c) = Load("c8");
        var s = new CollimationSession(sc) { SeeingFwhmArcsec = 2 };
        var r = Run(s, c, "single");
        var bal = r.Advice.Secondary.Select(a => a.Deg).ToArray();
        Assert.True(Math.Abs(bal.Sum()) < 1e-9); // balanced: sum-free
        s.ClearWindow(); s.TurnMode = Solver.TurnMode.TightenOnly;
        r = Run(s, c, "single");
        var tight = r.Advice.Secondary.Select(a => a.Deg).ToArray();
        Assert.True(tight.Min() > -1e-9 && Math.Abs(tight.Min()) < 1e-9); // one screw stays, the others tighten
        for (int i = 0; i < 3; i++) Near(bal[i] - bal.Min(), tight[i], 1e-9, "tighten only = balanced shifted");
        // push screws: every turn the other way round
        s.ClearWindow(); s.TurnMode = Solver.TurnMode.Balanced; s.TightenTowardsSky = false;
        r = Run(s, c, "single");
        Near(bal.Select(v => -v).ToArray(), r.Advice.Secondary.Select(a => a.Deg).ToArray(), 1e-9, "push screws");
    }

    [SkippableFact]
    public void DesignSeeingRescalesTheTolerances() {
        Skip.If(FixtureDir() == null, Missing);
        var (sc, _) = Load("c8");
        var s = new CollimationSession(sc);
        var t2 = s.Tol;
        s.DesignSeeingArcsec = 3;
        Near(1.5 * t2.Coma, s.Tol.Coma, 1e-15, "coma tolerance");
        Near(1.5 * t2.T, s.Tol.T, 1e-15, "T tolerance");
        Near(1.5 * t2.ComaFree, s.Tol.ComaFree, 1e-12, "coma-free tolerance");
        Assert.Equal(t2.HolePerCs, s.Tol.HolePerCs);
    }
}
