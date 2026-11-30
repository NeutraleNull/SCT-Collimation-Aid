// Shake protection (port of core/stability.js): field-shift voting and the stable/disturbed/settling state machine.
using CollimationSCT.Core.Stability;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class StabilityTests {
    const double Asp = 2.0; // "/px

    static List<StarPoint> Field(int n = 30, int seed = 3) {
        var rng = new Random(seed);
        return Enumerable.Range(0, n).Select(_ => new StarPoint(40 + rng.NextDouble() * 900, 40 + rng.NextDouble() * 600, 1 + rng.NextDouble() * 99)).ToList();
    }

    /// <summary>The field moved by (dx, dy) px plus a little seeing jitter.</summary>
    static List<StarPoint> Moved(List<StarPoint> f, double dx, double dy, int seed) {
        var rng = new Random(seed);
        return f.Select(p => p with { X = p.X + dx + (rng.NextDouble() - 0.5) * 0.3, Y = p.Y + dy + (rng.NextDouble() - 0.5) * 0.3 }).ToList();
    }

    static StabilityFrame Frame(List<StarPoint> pts, double smear = 0.05, double focus = 1.5) => new(focus, pts, smear, Asp);

    [Fact]
    public void SteadySequenceIsAlwaysAccepted() {
        var m = new StabilityMonitor();
        var f = Field();
        for (int i = 0; i < 12; i++) {
            // two focus positions, sub-arcsecond wander, smear at the steady level
            var r = m.Update(Frame(Moved(f, 0.2 * Math.Sin(i), 0.2 * Math.Cos(i), i), 0.04 + 0.01 * (i % 3), i % 2 == 0 ? 1.5 : -1.5));
            Assert.Equal(StabilityState.Stable, r.State);
            Assert.True(r.Accept);
            Assert.False(r.Reset);
            Assert.Null(r.Reason);
            if (i >= 2) Assert.InRange(r.ShiftArcsec.Value, 0, 1.5);
        }
    }

    [Fact]
    public void SmearedFrameIsDroppedThenSettlesWithoutReset() {
        var m = new StabilityMonitor();
        var f = Field();
        for (int i = 0; i < 4; i++) Assert.True(m.Update(Frame(Moved(f, 0, 0, i))).Accept);
        // the telescope is touched: rims smeared in a common direction, field in place
        var d = m.Update(Frame(Moved(f, 0, 0, 10), smear: 0.7));
        Assert.Equal(StabilityState.Disturbed, d.State);
        Assert.Equal("smear", d.Reason);
        Assert.False(d.Accept);
        var s1 = m.Update(Frame(Moved(f, 0, 0, 11)));
        Assert.Equal(StabilityState.Settling, s1.State);
        Assert.Equal(1, s1.Settled);
        Assert.Equal(2, s1.Needed);
        Assert.False(s1.Accept);
        var s2 = m.Update(Frame(Moved(f, 0, 0, 12)));
        Assert.Equal(StabilityState.Stable, s2.State);
        Assert.True(s2.Accept);
        Assert.False(s2.Reset); // same field as before the disturbance: the screws were not turned
    }

    [Fact]
    public void ASteadySmearFromTheStartIsNotAShake() {
        // a strongly comatic field broadens all rims to one side (~0.7 px on an EdgeHD with 15 tolerances of coma): with
        // no accepted frame yet there is no baseline; the first frame is held back, then the steady smear is the baseline
        var m = new StabilityMonitor();
        var f = Field();
        var r = Enumerable.Range(0, 8).Select(i => m.Update(Frame(Moved(f, 0, 0, i), smear: 0.9 + 0.03 * (i % 2)))).ToList();
        Assert.False(r[0].Accept);
        Assert.Equal(StabilityState.Stable, r[2].State);
        Assert.All(r.Skip(2), x => Assert.True(x.Accept));
        Assert.All(r, x => Assert.False(x.Reset));
        // and a real shake on top of it still counts
        var d = m.Update(Frame(Moved(f, 0, 0, 20), smear: 2.2));
        Assert.Equal("smear", d.Reason);
    }

    [Fact]
    public void FieldJumpRestartsTheMeasurement() {
        var m = new StabilityMonitor();
        var f = Field();
        for (int i = 0; i < 4; i++) Assert.True(m.Update(Frame(Moved(f, 0, 0, i))).Accept);
        // a screw was turned: the field jumps by 20" (10 px) and stays there
        var d = m.Update(Frame(Moved(f, 10, 0, 20)));
        Assert.Equal(StabilityState.Disturbed, d.State);
        Assert.Equal("shift", d.Reason);
        Assert.InRange(d.ShiftArcsec.Value, 19, 21);
        Assert.False(d.Accept);
        var s1 = m.Update(Frame(Moved(f, 10, 0, 21)));
        Assert.Equal(StabilityState.Settling, s1.State);
        Assert.False(s1.Accept);
        var s2 = m.Update(Frame(Moved(f, 10, 0, 22)));
        Assert.Equal(StabilityState.Stable, s2.State);
        Assert.True(s2.Accept);
        Assert.True(s2.Reset);
        // afterwards steady again, no second reset
        var s3 = m.Update(Frame(Moved(f, 10, 0, 23)));
        Assert.True(s3.Accept);
        Assert.False(s3.Reset);
    }

    [Fact]
    public void FieldShiftToleratesMissingAndExtraStarsAndLargeShifts() {
        var f = Field(30);
        // 80 px jump, a third of the stars lost, five new ones (e.g. hot pixels, stars entering the field)
        var cur = Moved(f, 80, -35, 7).Where((_, i) => i % 3 != 0).ToList();
        var rng = new Random(9);
        for (int i = 0; i < 5; i++) cur.Add(new StarPoint(rng.NextDouble() * 1000, rng.NextDouble() * 700, 500));
        var s = FieldShift.Compute(f, cur);
        Assert.NotNull(s);
        Assert.Equal(80, s.Dx, 0.3);
        Assert.Equal(-35, s.Dy, 0.3);
        Assert.InRange(s.N, 5, 25);
        // too few stars on one side: no verdict
        Assert.Null(FieldShift.Compute(f, cur.Take(4).ToList()));
        // a completely different field: no consistent shift
        Assert.Null(FieldShift.Compute(f, Field(30, seed: 99)));
    }

    [Fact]
    public void LostFieldCountsAsMovement() {
        var m = new StabilityMonitor();
        Assert.True(m.Update(Frame(Field(30))).Accept);
        var r = m.Update(Frame(Field(30, seed: 42)));
        Assert.Equal(StabilityState.Disturbed, r.State);
        Assert.Equal("shift", r.Reason);
        Assert.Null(r.ShiftArcsec);
    }

    [Fact]
    public void FirstFrameAtAFocusIsAccepted() {
        var m = new StabilityMonitor();
        var r = m.Update(Frame(new List<StarPoint>(), double.NaN));
        Assert.Equal(StabilityState.Stable, r.State);
        Assert.True(r.Accept);
        Assert.Null(r.ShiftArcsec);
    }
}
