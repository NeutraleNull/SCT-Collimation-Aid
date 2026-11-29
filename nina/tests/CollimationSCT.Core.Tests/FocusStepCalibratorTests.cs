using CollimationSCT.Core;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class FocusStepCalibratorTests {
    // a focuser with 2.5 µm per step; donuts become measurable from 0.3 mm (120 steps)
    const double TrueStepUm = 2.5;
    static double? Measure(int steps) {
        double mm = Math.Abs(steps) * TrueStepUm / 1000;
        return mm >= FocusStepCalibrator.MinDefocusMM ? Math.Sign(steps) * mm : null;
    }

    [Fact]
    public void ProbesByDoublingUntilDonutsAreMeasurable() {
        var c = new FocusStepCalibrator(probeSteps: 25, maxSteps: 25 * 64, fallbackStepUm: 1);
        var seen = new List<int>();
        while (!c.Calibrated && !c.Failed) {
            int s = c.ProbeOffset;
            seen.Add(s);
            c.Observe(s, Measure(s));
        }
        Assert.Equal(new[] { 25, 50, 100, 200 }, seen);
        Assert.True(c.Calibrated);
        Assert.Equal(TrueStepUm, c.StepUm, 6);
        Assert.Equal(600, c.StepsFor(1.5));
        Assert.Equal(-600, c.StepsFor(-1.5));
    }

    [Fact]
    public void FallsBackToTheDriverValueBeforeCalibration() {
        var c = new FocusStepCalibrator(10, 640, fallbackStepUm: 4);
        Assert.False(c.Calibrated);
        Assert.Equal(4, c.StepUm);
        Assert.Equal(1.0, c.MMFor(250), 6);
    }

    [Fact]
    public void GivesUpAtMaxStepsWithoutDonuts() {
        var c = new FocusStepCalibrator(10, 80, 1);
        for (int i = 0; i < 10 && !c.Failed; i++) c.Observe(c.ProbeOffset, null);
        Assert.True(c.Failed);
        Assert.False(c.Calibrated);
        Assert.Equal(80, c.ProbeOffset);
    }

    [Fact]
    public void MedianIgnoresSingleOutliers() {
        var c = new FocusStepCalibrator(100, 6400, 1);
        foreach (var m in new[] { 0.5, 0.5, 2.0, 0.5, 0.49 }) c.Observe(200, m); // one bad frame (backlash, smear)
        Assert.Equal(2.5, c.StepUm, 6);
    }

    [Fact]
    public void StepsStayWithinTheProbingLimitWhenTheFocuserDoesNotRespond() {
        var c = new FocusStepCalibrator(25, 25 * 64, 1);
        c.Observe(25, 1.47);
        int steps = 25;
        for (int i = 0; i < 30; i++) { steps = c.StepsFor(2.0); c.Observe(steps, 1.47); } // donuts never grow
        Assert.InRange(Math.Abs(steps), 1, 25 * 64);
    }

    [Fact]
    public void RememberedStepSizeIsUsedAndConfirmedOrDropped() {
        var c = new FocusStepCalibrator(25, 1600, 1);
        c.Seed(2.5);
        Assert.True(c.Calibrated);
        Assert.False(c.Confirmed);
        Assert.Equal(600, c.StepsFor(1.5)); // straight to the target, no probing
        c.Observe(600, 1.49);               // agrees: kept
        Assert.True(c.Confirmed);
        Assert.InRange(c.StepUm, 2.45, 2.55);

        var d = new FocusStepCalibrator(25, 1600, 1);
        d.Seed(2.5);
        d.Observe(600, 0.6);                // another focuser: 1 um/step, remembered value dropped
        Assert.Equal(1.0, d.StepUm, 6);
    }

    [Fact]
    public void DefocusFromRadius() {
        // R = 13 px at 11.28 µm, f/5: 2 N R pix = 1.47 mm
        Assert.Equal(1.4664, FocusStepCalibrator.DefocusFromRadius(13, 5, 0.01128)!.Value, 4);
        Assert.Null(FocusStepCalibrator.DefocusFromRadius(double.NaN, 5, 0.01128));
    }
}
