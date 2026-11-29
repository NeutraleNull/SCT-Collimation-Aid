using CollimationSCT.Core;
using CollimationSCT.Core.Optics;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class RobustnessTests {
    static float[] Noise(int w, int h, int seed) {
        var rng = new Random(seed); var d = new float[w * h];
        for (int i = 0; i < d.Length; i++) d[i] = (float)(500 + 30 + Math.Sqrt(30) * (rng.NextDouble() * 2 - 1) * 1.7);
        return d;
    }

    [Fact]
    public void EmptySkyDoesNotThrowAndAsksForStars() {
        var sc = ScopeConfig.Default with { Bin = 4 };
        var s = new CollimationSession(sc);
        int w = sc.Nx / sc.Bin, h = sc.Ny / sc.Bin;
        SessionResult r = null;
        for (int i = 0; i < 3; i++) r = s.AddFrame(Noise(w, h, i), w, h, i % 2 == 0 ? 3 : -3, 2);
        Assert.Null(r.Coma);
        Assert.Null(r.Advice);
        Assert.Equal(0, r.Stats.Used);
    }

    [Fact]
    public void NearFocusGivesDefocusTip() {
        var sc = ScopeConfig.Default with { Bin = 4 };
        var s = new CollimationSession(sc);
        int w = sc.Nx / sc.Bin, h = sc.Ny / sc.Bin;
        var r = s.AddFrame(Noise(w, h, 9), w, h, 0.05, 2);
        Assert.Contains(r.Tips, t => t.Area == "Fokus" && t.Level == "warn" && t.Action?.DefocusMM > 0.5);
    }

    [Fact]
    public void ScrewTurnRoundTrip() {
        var sc = ScopeConfig.Default;
        var (ax, ay) = Solver.CollimationSolver.TiltFromScrew(sc.SecondaryScrews, 1, 30, Solver.CollimationSolver.ScrewSign("secondary"));
        var back = Solver.CollimationSolver.Correction(sc, new Dictionary<string, double> { ["sTiltX"] = -ax, ["sTiltY"] = -ay });
        // undoing a negative tilt = turning the same screw by +30 deg (piston-free share removed)
        var expected = Solver.CollimationSolver.ScrewDisplacements(sc.SecondaryScrews, ax, ay, Solver.CollimationSolver.ScrewSign("secondary"));
        for (int i = 0; i < 3; i++) Assert.Equal(expected[i] / sc.SecondaryScrews.Pitch * 360, back.Secondary[i].Deg, 6);
    }
}
