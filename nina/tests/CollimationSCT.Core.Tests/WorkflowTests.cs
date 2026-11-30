// Automatic two-phase workflow (taken over from the RC plugin): phase-1 alternation, adaptive end, phase 2 with
// refining, restart and new distance.
using CollimationSCT.Core.Stability;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class WorkflowTests {
    static readonly StabilityResult Stable = new(StabilityState.Stable, 2, 2, 0.5, null, false, true);
    static readonly StabilityResult Shaking = new(StabilityState.Disturbed, 0, 2, 8, "shift", false, false);

    /// <summary>Session result with errors that shrink like 1/sqrt(n) (scale k: 1 = reaches the precision at n = 8).
    /// <paramref name="scale"/>: an error that does not fall with time (the scale error of a large coma), in EComa only.</summary>
    static SessionResult Result(string mode, int n, double k = 1, StabilityResult stab = null, double scale = 0) {
        var fit = mode == null ? null : new[] { k * 0.03 / Math.Sqrt(Math.Max(1, n)) * Math.Sqrt(8) / 2, 0.01 };
        return new() {
            MeasMode = mode, Stability = stab ?? Stable, Tol = new Solver.Tolerances(0.18, 2.3e-4, 1.1e-3, 0.6e-3, 0.7, 0.005, 14, 2, 2.66, -8e-3, 4.5e-5, 10),
            EComa = fit?.Select(e => Math.Sqrt(e * e + scale * scale)).ToArray(), EComaFit = fit,
            ET = mode == null ? null : new[] { k * 0.1e-3 / Math.Sqrt(Math.Max(1, n)) * Math.Sqrt(8) / 2, 2e-5 },
        };
    }

    /// <summary>Drives the workflow like the plugin loop; every frame is accepted unless <paramref name="drop"/> says so.</summary>
    sealed class Loop {
        public readonly CollimationWorkflow Wf = new(WorkflowMode.Auto);
        public readonly List<double> Window = new();
        /// <summary>Frames the window holds (the plugin's sliding window: 20); 0 = unbounded.</summary>
        public int Cap;
        public double Focus;
        public int Plus => Window.Count(f => f > 0);
        public int Minus => Window.Count(f => f < 0);
        public double Step(double k = 1, bool drop = false, StabilityResult stab = null, double scale = 0) {
            Focus = Wf.NextFocus(Plus, Minus, Focus);
            if (!drop) Window.Add(Focus);
            if (Cap > 0 && Window.Count > Cap) Window.RemoveAt(0);
            var mode = Plus > 0 && Minus > 0 ? "both" : Window.Count > 0 ? "single" : null;
            Wf.Update(Result(mode, Plus + Minus, k, stab ?? (drop ? Shaking : Stable), scale), Plus, Minus, Focus);
            return Focus;
        }
    }

    [Fact]
    public void PhaseOneAlternatesBetweenTheSides() {
        var l = new Loop();
        l.Wf.Start(1.5);
        Assert.Equal(WorkflowPhase.Measure, l.Wf.Phase);
        Assert.Equal(new[] { 1.5, -1.5, 1.5, -1.5 }, Enumerable.Range(0, 4).Select(_ => l.Step()));
        // a dropped frame (shaking) on -1.5: that side is behind, so it goes again
        Assert.Equal(1.5, l.Step());
        Assert.Equal(-1.5, l.Step(drop: true));
        Assert.Equal(-1.5, l.Step());
        // tie: the other side than the last frame
        Assert.Equal(1.5, l.Step());
        Assert.Equal(WorkflowPhase.Measure, l.Wf.Phase); // 4 + 3 frames
        Assert.Equal(-1.5, l.Step());                   // 4 + 4, precise enough
        Assert.Equal(new WorkflowStatus(WorkflowMode.Auto, WorkflowPhase.Adjust, null, null, false, 1.5, 1), l.Wf.Status());
    }

    [Fact]
    public void PhaseOneStartsOnTheHomeSideAndKeepsIt() {
        var l = new Loop();
        l.Wf.Start(-1.2);
        Assert.Equal(-1, l.Wf.Home);
        Assert.Equal(-1.2, l.Step());
        for (int i = 0; i < 7; i++) l.Step();
        Assert.Equal(WorkflowPhase.Adjust, l.Wf.Phase);
        Assert.All(Enumerable.Range(0, 3).Select(_ => l.Step(stab: Shaking)), f => Assert.Equal(-1.2, f));
    }

    [Fact]
    public void PhaseOneEndsWhenPreciseEnoughOrAtTheMaximum() {
        var l = new Loop();
        l.Wf.Start(1.5);
        for (int i = 0; i < 7; i++) {
            l.Step();
            Assert.Equal(WorkflowPhase.Measure, l.Wf.Phase);
            Assert.NotNull(l.Wf.Progress);
            Assert.InRange(l.Wf.Progress.Value.Total, 8, 24);
        }
        Assert.Equal((7, 8), l.Wf.Progress);
        l.Step(); // 4 + 4 frames, errors at the precision: done
        Assert.Equal(WorkflowPhase.Adjust, l.Wf.Phase);
        Assert.Null(l.Wf.Progress);

        // ten times the error: never precise enough, phase 1 runs until both sides have the maximum of 12 frames
        var m = new Loop();
        m.Wf.Start(1.5);
        int frames = 0;
        while (m.Wf.Phase == WorkflowPhase.Measure && frames < 40) {
            m.Step(k: 10); frames++;
            if (m.Wf.Phase == WorkflowPhase.Measure && frames >= 2) Assert.Equal(24, m.Wf.Progress.Value.Total);
        }
        Assert.Equal(24, frames);
        Assert.Equal(WorkflowPhase.Adjust, m.Wf.Phase);
    }

    [Fact]
    public void PhaseOneEndsWithTheSlidingWindowAndALargeComa() {
        // the plugin's window holds 20 frames, at most 10 per side: the maximum of 12 per side counts phase-1 frames
        var m = new Loop { Cap = 20 };
        m.Wf.Start(1.5);
        int frames = 0;
        while (m.Wf.Phase == WorkflowPhase.Measure && frames < 60) { m.Step(k: 10); frames++; }
        Assert.Equal(24, frames);
        Assert.Equal(WorkflowPhase.Adjust, m.Wf.Phase);
        // a large coma: its scale error (here 10 x the precision) does not fall with time and must not hold phase 1
        var l = new Loop { Cap = 20 };
        l.Wf.Start(1.5);
        frames = 0;
        while (l.Wf.Phase == WorkflowPhase.Measure && frames < 60) { l.Step(scale: 0.45); frames++; }
        Assert.Equal(8, frames);
    }

    [Fact]
    public void PhaseTwoRefinesTheOtherSideWhileTheTelescopeIsCalm() {
        var l = new Loop();
        l.Wf.Start(1.5);
        for (int i = 0; i < 8; i++) l.Step();
        Assert.Equal(WorkflowPhase.Adjust, l.Wf.Phase);
        // the user turns screws: disturbed frames keep the focuser at home
        Assert.Equal(1.5, l.Step(drop: true));
        Assert.False(l.Wf.Refining);
        // three calm frames, then the other side is taken in again
        for (int i = 0; i < 3; i++) Assert.Equal(1.5, l.Step());
        Assert.True(l.Wf.Refining);
        Assert.True(l.Wf.Status().Refining);
        Assert.Equal(-1.5, l.Step()); // home side has more frames
        // touching the telescope again: straight back home
        l.Step(drop: true);
        Assert.False(l.Wf.Refining);
        Assert.Equal(1.5, l.Step());
        // a jump reset (stable but reset) does not count as calm
        l.Step(stab: Stable with { Reset = true });
        Assert.False(l.Wf.Refining);
    }

    [Fact]
    public void RemeasureAndNewDistanceRestartPhaseOne() {
        var l = new Loop();
        l.Wf.Start(1.5);
        for (int i = 0; i < 8; i++) l.Step();
        Assert.Equal(WorkflowPhase.Adjust, l.Wf.Phase);
        l.Wf.Restart(); // "Neu vermessen": same distance and home side
        l.Window.Clear();
        Assert.Equal(WorkflowPhase.Measure, l.Wf.Phase);
        Assert.Equal(1.5, l.Wf.Distance);
        Assert.Equal(1, l.Wf.Home);
        Assert.Null(l.Wf.Progress);
        Assert.Equal(1.5, l.Step());
        Assert.Equal(-1.5, l.Step());
        // a new distance from the assistant: phase 1 again at that distance, home side kept
        l.Wf.SetDistance(2.2, l.Wf.Home);
        l.Window.Clear();
        Assert.Equal(WorkflowPhase.Measure, l.Wf.Phase);
        Assert.Equal(2.2, l.Wf.Distance);
        Assert.Equal(2.2, l.Step());
        Assert.Equal(-2.2, l.Step());
        // tiny distances are clamped
        l.Wf.Start(0.1);
        Assert.Equal(0.5, l.Wf.Distance);
    }

    [Fact]
    public void ManualModeDoesNothing() {
        var wf = new CollimationWorkflow(WorkflowMode.Manual);
        wf.Start(1.5);
        Assert.Equal(WorkflowPhase.None, wf.Phase);
        Assert.Equal(-0.8, wf.NextFocus(3, 0, -0.8));
        wf.Update(Result("both", 8), 4, 4, -0.8);
        Assert.Equal(WorkflowPhase.None, wf.Phase);
        Assert.Null(wf.Status().PhaseName);
        Assert.Equal("manual", wf.Status().ModeName);
        wf.SetMode(WorkflowMode.Auto, -0.8 * 2);
        Assert.Equal(WorkflowPhase.Measure, wf.Phase);
        Assert.Equal(-1, wf.Home);
    }
}
