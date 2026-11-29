// Regression tests for numerical edge cases found in the code review (each fixed in JS and C#).
using CollimationSCT.Core.Analysis;
using CollimationSCT.Core.Fit;
using CollimationSCT.Core.Optics;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class EdgeCaseTests {
    [Fact]
    public void FlatImageGivesFiniteBackground() {
        // constant cells (mad = 0) used to give mean = 0/0 = NaN and a NaN background everywhere
        int w = 200, h = 150;
        var data = new float[w * h]; Array.Fill(data, 1000f);
        var (bg, sigma) = DonutAnalyzer.EstimateBackground(data, w, h);
        Assert.Equal(1000, bg(10.5, 20.5), 9);
        Assert.Equal(0, sigma);
        var an = DonutAnalyzer.AnalyseFrame(data, w, h);
        Assert.Equal(0, an.Stats.Blobs);
    }

    /// <summary>Frame with one flat-topped donut of the given ADU level on a bright, slightly noisy sky.</summary>
    static float[] DonutOnSky(int w, int h, float sky, float ring) {
        var rng = new Random(1);
        var d = new float[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
            double r = Math.Sqrt((x + 0.5 - 200) * (x + 0.5 - 200) + (y + 0.5 - 150) * (y + 0.5 - 150));
            d[y * w + x] = r >= 10 && r <= 25 ? ring : sky + (float)(20 * (rng.NextDouble() - 0.5));
        }
        return d;
    }

    [Fact]
    public void SaturationIsJudgedOnRawAdu() {
        // 65535 on a 10000 ADU sky is only 55535 above background: the old check (background-subtracted
        // peak > 60000) missed it and measured a clipped donut
        var sat = DonutAnalyzer.AnalyseFrame(DonutOnSky(400, 300, 10000, 65535), 400, 300);
        Assert.Equal(1, sat.Stats.Blobs);
        Assert.Equal(1, sat.Stats.Saturated);
        var ok = DonutAnalyzer.AnalyseFrame(DonutOnSky(400, 300, 10000, 30000), 400, 300);
        Assert.Equal(1, ok.Stats.Blobs);
        Assert.Equal(0, ok.Stats.Saturated);
    }

    [Fact]
    public void DetectReportsRawPeakOnlyWithRawFrame() {
        var data = DonutOnSky(400, 300, 10000, 30000);
        var (img, sigma) = DonutAnalyzer.SubtractBackground(data, 400, 300);
        var withRaw = DonutAnalyzer.Detect(img, 400, 300, sigma, raw: data).Single();
        Assert.Equal(30000, withRaw.RawPeak, 3);
        Assert.InRange(withRaw.Peak, 19000, 21000);
        var noRaw = DonutAnalyzer.Detect(img, 400, 300, sigma).Single();
        Assert.Equal(noRaw.Peak, noRaw.RawPeak);
    }

    [Fact]
    public void OneSideFitWithoutSamplesReturnsNull() {
        var sc = ScopeConfig.Default;
        Assert.Null(FieldFit.FitHoleFieldOneSide(new List<DonutSample>(), sc, FieldFit.TheoryG(sc)));
    }

    [Fact]
    public void AdvisorWithoutDonutsDoesNotPrintNaN() {
        var ctx = new AdvisorContext { N = 8, PixMM = 0.0150, SeeingFwhmPx = 2, FocusNow = 3 };
        // nothing detected at all
        var empty = Advisor.Advise(new[] { new FrameRecord(new FrameStats(), 1.5, 2) }, ctx);
        Assert.Contains(empty, t => t.Area == "Fokus" && t.Level == "warn" && t.Text.StartsWith("Keine Sterne"));
        Assert.DoesNotContain(empty, t => t.Text.Contains("NaN"));
        Assert.DoesNotContain(empty, t => t.Area == "Belichtung" && t.Level == "ok"); // S/N unknown: no verdict
        // stars found but every donut rejected
        var lost = Advisor.Advise(new[] { new FrameRecord(new FrameStats { Blobs = 12, FitFail = 12 }, 1.5, 2) }, ctx);
        var tip = Assert.Single(lost, t => t.Area == "Fokus");
        Assert.StartsWith("Keine auswertbaren Donuts", tip.Text);
        Assert.True(tip.Action?.DefocusMM > 0);
        Assert.DoesNotContain(lost, t => t.Text.Contains("NaN"));
    }

    [Fact]
    public void DesignSeeingScalesTheTolerances() {
        var s = new CollimationSession(ScopeConfig.Default with { Bin = 4 });
        var t2 = s.Tol;
        s.DesignSeeingArcsec = 3; // set after the constructor, as an object initializer does
        Assert.Equal(1.5 * t2.Coma, s.Tol.Coma, 9);
        Assert.Equal(1.5 * t2.Beta, s.Tol.Beta, 12);
        Assert.Equal(1.5 * t2.T, s.Tol.T, 9);
        Assert.Equal(1.0, s.Tol.ComaArcsec, 9);
    }

    [Fact]
    public void SessionWindowIsAtLeastOneFrame() {
        var s = new CollimationSession(ScopeConfig.Default with { Bin = 4 }) { Window = 0 };
        Assert.Equal(1, s.Window);
    }
}
