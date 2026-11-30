// Measurement assistant: stable tip ids, DE/EN texts, number formats, the SCT diagnostics.
using CollimationSCT.Core.Analysis;
using CollimationSCT.Core.Optics;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class AdvisorTests {
    static FrameRecord Frame(double medR = 22, int used = 30, double snr = 9.24, int saturated = 0, double focus = 1.5, double exp = 2) =>
        new(new FrameStats { Blobs = 40, Shape = 2, FitFail = 1, Saturated = saturated, Used = used, MedR = medR, P75RingSNR = snr }, focus, exp);

    static AdvisorContext Ctx(string lang, string measMode = null, bool sidesKnown = true, double focus = 1.5) => new() {
        N = 10, PixMM = 0.00752, SeeingFwhmPx = 2.6, FocusNow = focus, MeasMode = measMode, TolComa = 5.8e-3, SidesKnown = sidesKnown, Lang = lang,
    };

    static List<AdvisorTip> Advise(string lang, string measMode = null, bool sidesKnown = true, params FrameRecord[] frames) =>
        Advisor.Advise(frames.Length > 0 ? frames : new[] { Frame(), Frame(22.3), Frame(22.6) }, Ctx(lang, measMode, sidesKnown));

    [Fact]
    public void TipIdsAreStableAndLanguageIndependent() {
        var de = Advise("de", "single");
        var en = Advise("en", "single");
        Assert.Equal(new[] { "focus.ok", "meas.single", "exp.ok" }, de.Select(t => t.Id));
        Assert.Equal(de.Select(t => t.Id), en.Select(t => t.Id));
        // the area stays the German code in both languages (the UIs map it)
        Assert.Equal(new[] { "Fokus", "Messung", "Belichtung" }, en.Select(t => t.Area));
        Assert.Equal(de.Select(t => t.Level), en.Select(t => t.Level));
        Assert.Equal(new[] { "focus.tooSmall" }, Advise("de", null, true, Frame(8)).Where(t => t.Area == "Fokus").Select(t => t.Id));
        Assert.Equal("exp.saturated", Advise("en", null, true, Frame(saturated: 5)).Single(t => t.Area == "Belichtung").Id);
    }

    [Fact]
    public void GermanAndEnglishTextsDifferAndUseTheirDecimalSeparator() {
        var de = Advise("de", "single");
        var en = Advise("en", "single");
        for (int i = 0; i < de.Count; i++) Assert.NotEqual(de[i].Text, en[i].Text);
        var expDe = de.Single(t => t.Id == "exp.ok");
        var expEn = en.Single(t => t.Id == "exp.ok");
        Assert.Equal("Belichtung passt (Ring-S/N 9,2, keine Sättigung).", expDe.Text);
        Assert.Equal("Exposure is fine (ring S/N 9.2, no saturation).", expEn.Text);
        Assert.Equal("9,2", expDe.Params["snr"]);
        Assert.Equal("9.2", expEn.Params["snr"]);
        var mDe = de.Single(t => t.Id == "meas.single");
        var mEn = en.Single(t => t.Id == "meas.single");
        Assert.Contains("Koma wird direkt gemessen", mDe.Text);
        Assert.Contains("coma is measured directly", mEn.Text);
        // the flip action label comes from label.otherSide in the tip's language
        Assert.Equal("Andere Fokusseite", mDe.Action.Label);
        Assert.Equal("Other focus side", mEn.Action.Label);
        // intrafocal targets use a real minus sign
        var small = Advisor.Advise(new[] { Frame(8, focus: -1.5) }, Ctx("en", focus: -1.5)).Single(t => t.Id == "focus.tooSmall");
        Assert.Equal(false, small.Params["outwards"]);
        Assert.StartsWith("−", (string)small.Params["target"]);
        Assert.Contains("move further in (intrafocal)", small.Text);
    }

    [Fact]
    public void WithoutFocuserTheManualTipReplacesTheSideTip() {
        foreach (var lang in new[] { "de", "en" }) {
            var t = Assert.Single(Advise(lang, "single", sidesKnown: false), x => x.Area == "Messung");
            Assert.Equal("meas.manual", t.Id);
            Assert.Null(t.Action); // no "other side": the side does not matter
        }
        Assert.Contains(Advise("de", "single"), t => t.Id == "meas.single" && t.Action.Flip);
        Assert.Contains(Advise("de", "both"), t => t.Id == "meas.both");
    }

    [Fact]
    public void WithoutFocuserTheDefocusTipsNameNoDirection() {
        // the side is not known: no "move in / out", no sign on the target, nothing the plugin could apply itself
        foreach (var (medR, used, id) in new[] { (8.0, 30, "focus.tooSmallAny"), (60.0, 30, "focus.tooLargeAny"), (50.0, 5, "focus.overlapAny") }) {
            foreach (var lang in new[] { "de", "en" }) {
                var t = Advise(lang, "single", false, Frame(medR, used: used), Frame(medR, used: used)).Single(x => x.Area == "Fokus");
                Assert.Equal(id, t.Id);
                Assert.False(t.Params.ContainsKey("outwards"));
                Assert.DoesNotMatch("^[+−-]", (string)t.Params["target"]);
                Assert.Null(t.Action);
                Assert.DoesNotContain(lang == "de" ? "fokal" : "focal)", t.Text);
            }
        }
        // with a focuser the same donuts give the directed tip with an action
        var sided = Advise("en", "single", true, Frame(8), Frame(8)).Single(x => x.Area == "Fokus");
        Assert.Equal("focus.tooSmall", sided.Id);
        Assert.NotNull(sided.Action?.DefocusMM);
    }

    static OpticsDiag Diag(double gamma = 0, double beta = 0, double kIso = -8e-3, double kModel = -8e-3) =>
        new(new[] { gamma, 0.0 }, new[] { 1e-4, 1e-4 }, 1.1e-3, new[] { beta, 0.0 }, new[] { 2e-6, 2e-6 }, 2.3e-4, kIso, 2e-5, kModel, 14.1, 5.8e-3);

    static List<AdvisorTip> AdviseBoth(string lang, OpticsDiag d, double? sideDiff = null, double? shift = null, SctType type = SctType.Classic) {
        var ctx = Ctx(lang, "both");
        ctx.Optics = d; ctx.SideComaDiffTol = sideDiff; ctx.SideShiftArcsec = shift; ctx.Type = type;
        return Advisor.Advise(new[] { Frame(), Frame(22.3) }, ctx);
    }

    [Fact]
    public void SctDiagnostics() {
        // all within tolerance, field coma as designed: no optics tip
        Assert.DoesNotContain(AdviseBoth("en", Diag()), t => t.Area == "Optik");
        // pinched optics
        Assert.Contains(AdviseBoth("en", Diag(gamma: 2e-3)), t => t.Id == "optics.astig" && t.Level == "warn");
        // astigmatism growing towards the edge: factory alignment; the Edge text names the corrector lenses
        var fa = AdviseBoth("de", Diag(beta: 5e-4), type: SctType.Edge).Single(t => t.Id == "optics.fieldAstig");
        Assert.Contains("Korrektorlinsen", fa.Text);
        Assert.DoesNotContain("Korrektorlinsen", AdviseBoth("de", Diag(beta: 5e-4)).Single(t => t.Id == "optics.fieldAstig").Text);
        // field coma that does not fit the model: wrong type (e.g. EdgeHD measured with the classic preset)
        var fc = AdviseBoth("en", Diag(kIso: -1e-4)).Single(t => t.Id == "optics.fieldComa");
        Assert.Equal("1", fc.Params["amount"]); Assert.Equal("113", fc.Params["model"]);
        // mirror shift: the sides differ by more than the threshold
        Assert.DoesNotContain(AdviseBoth("en", Diag(), sideDiff: 0.5, shift: 3), t => t.Id == "optics.mirrorShift");
        var ms = AdviseBoth("en", Diag(), sideDiff: 1.2, shift: 64).Single(t => t.Id == "optics.mirrorShift");
        Assert.Equal("warn", ms.Level);
        Assert.Contains("1.2 tolerances, image shift 64″", ms.Text);
        Assert.DoesNotContain("image shift", AdviseBoth("en", Diag(), sideDiff: 1.2, shift: 2).Single(t => t.Id == "optics.mirrorShift").Text);
    }

    [Fact]
    public void EveryTextExistsInBothLanguages() {
        var de = AdvisorTexts.All["de"]; var en = AdvisorTexts.All["en"];
        Assert.Equal(de.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));
        var p = new TipParams { ["target"] = "x", ["radius"] = "1", ["loss"] = "1", ["tol"] = "1", ["frac"] = "1", ["amount"] = "1", ["model"] = "1",
                                ["diff"] = "1", ["shift"] = "1", ["snr"] = "1", ["exp"] = "1", ["min"] = "1", ["used"] = "1", ["outwards"] = true, ["edge"] = true };
        foreach (var k in de.Keys) Assert.NotEqual(de[k](p), en[k](p));
        Assert.Equal("de", AdvisorTexts.Normalize("fr"));
    }

    [Fact]
    public void NumberFormattingFollowsJsToFixed() {
        Assert.Equal("0,0", AdvisorTexts.Num("de", -0.0, 1));
        Assert.Equal("-0.0", AdvisorTexts.Num("en", -0.04, 1));
        Assert.Equal("2.35", AdvisorTexts.Num("en", 2.345, 2)); // binary value slightly above 2.345
        // exact binary ties round half up like JS (the .NET "F" format would give "0.12" and "2")
        Assert.Equal("0.13", AdvisorTexts.Fixed(0.125, 2));
        Assert.Equal("3", AdvisorTexts.Fixed(2.5, 0));
        Assert.Equal("-3", AdvisorTexts.Fixed(-2.5, 0));
        Assert.Equal("1.00", AdvisorTexts.Fixed(1.005, 2));
        Assert.Equal("1234567.9", AdvisorTexts.Fixed(1234567.89, 1));
        Assert.Equal("0.000", AdvisorTexts.Fixed(1e-300, 3));
        Assert.Equal("3", AdvisorTexts.Round(2.5));
        Assert.Equal("-2", AdvisorTexts.Round(-2.5));
    }
}
