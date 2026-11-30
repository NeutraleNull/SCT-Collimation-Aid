// Measurement assistant (taken over from the RC plugin, SCT texts): tells the user how to change focus position and
// exposure, and points out what the secondary cannot fix (pinched or astigmatic optics, factory alignment, mirror
// shift, a wrong telescope type or sensor distance).
// Each tip carries a stable Id plus Params (pre-formatted for the language) and Text in the requested
// language (AdvisorContext.Lang, "de" | "en").
// Area stays the German code (Fokus, Messung, Belichtung, Sternfeld, Seeing, Optik): the UIs map it.
using System.Globalization;
using System.Numerics;
using CollimationSCT.Core.Analysis;
using CollimationSCT.Core.Optics;

namespace CollimationSCT.Core;

public sealed record TipAction {
    public double? DefocusMM { get; init; }
    public double? ExpFactor { get; init; }
    public double? Exposure { get; init; }
    public bool Flip { get; init; }
    /// <summary>Button text from the advisor (only for flip, in the tip's language); null = generic "apply".</summary>
    public string Label { get; init; }
}

/// <summary>Tip parameters, already formatted for the tip's language: strings, plus the boolean "outwards".</summary>
public sealed class TipParams : Dictionary<string, object> {
    /// <summary>The value as text ("" if missing).</summary>
    public string S(string key) => TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
    /// <summary>JS truthiness of a parameter: true, or a non-empty string.</summary>
    public bool Is(string key) => TryGetValue(key, out var v) && (v is bool b ? b : v is string s ? s.Length > 0 : v != null);
}

public sealed record AdvisorTip(string Id, string Area, string Level, TipParams Params, string Text, TipAction Action = null);

public sealed class FrameScatter { public double Coma, T, TolComa, TolT; }

/// <summary>Diagnostics from a both-side measurement: constant astigmatism (rim harmonic, mm), field-linear astigmatism
/// (per mm), each with error and tolerance; field coma per mm, its error and that of the design; corner radius and coma
/// tolerance (mm).</summary>
public sealed record OpticsDiag(double[] Gamma, double[] EGamma, double TolGamma, double[] Beta, double[] EBeta, double TolBeta,
                                double KIso, double EK, double KIsoModel, double RCorner, double TolComa);

public sealed class AdvisorContext {
    public double N, PixMM, SeeingFwhmPx = 2;
    public double FocusNow;
    public string MeasMode;
    /// <summary>Coma tolerance (mm).</summary>
    public double TolComa = double.NaN;
    /// <summary>False: manual focusing without a focuser, the sides are not known (coma only).</summary>
    public bool SidesKnown = true;
    public SctType Type = SctType.Classic;
    /// <summary>Both sides: coma difference between the sides (tolerances) and the field shift between them (arcsec).</summary>
    public double? SideComaDiffTol, SideShiftArcsec;
    /// <summary>The telescope focuses by moving its primary (mirror shift possible).</summary>
    public bool FocusPrimary = true;
    /// <summary>Diagnostics for the "optics" tips (null: none).</summary>
    public OpticsDiag Optics;
    public bool NearFocus;
    /// <summary>Optional scatter of the single-frame results (seeing / thermal warning).</summary>
    public FrameScatter FrameScatter;
    /// <summary>"de" or "en" (anything else: "de", like the JS reference).</summary>
    public string Lang = "de";
}

public sealed record FrameRecord(FrameStats Stats, double Focus, double Exposure);

/// <summary>DE/EN texts of the assistant.</summary>
public static class AdvisorTexts {
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, Func<TipParams, string>>> All =
        new Dictionary<string, IReadOnlyDictionary<string, Func<TipParams, string>>> {
            ["de"] = new Dictionary<string, Func<TipParams, string>> {
                ["focus.inFocus"] = p => $"Praktisch im Fokus, keine Donuts. Raus- oder reinfahren, etwa auf {p.S("target")}.",
                ["focus.noDonuts"] = p => $"Keine auswertbaren Donuts. Defokus prüfen, etwa {p.S("target")}, und ein Feld mit einzeln stehenden Sternen wählen.",
                ["focus.noStars"] = _ => "Keine Sterne erkannt. Wolken, Belichtung und Fokus prüfen.",
                ["focus.tooSmall"] = p => $"Donuts zu klein (Radius {p.S("radius")} px): {(p.Is("outwards") ? "weiter rausfahren (extrafokal)" : "weiter reinfahren (intrafokal)")}, etwa auf {p.S("target")}.",
                ["focus.tooSmallAny"] = p => $"Donuts zu klein (Radius {p.S("radius")} px): weiter defokussieren, etwa {p.S("target")} vom Fokus.",
                ["focus.overlap"] = p => $"Viele Donuts überlappen oder sind beschnitten ({p.S("loss")} %): {(p.Is("outwards") ? "etwas reinfahren" : "etwas rausfahren")}, etwa auf {p.S("target")}.",
                ["focus.overlapAny"] = p => $"Viele Donuts überlappen oder sind beschnitten ({p.S("loss")} %): etwas weniger defokussieren, etwa {p.S("target")} vom Fokus.",
                ["focus.ok"] = p => $"Defokus passt (Donut-Radius {p.S("radius")} px).",
                ["focus.tooLarge"] = p => $"Donuts größer als nötig (Radius {p.S("radius")} px): {(p.Is("outwards") ? "etwas reinfahren" : "etwas rausfahren")}, etwa {p.S("target")} reicht und lässt mehr Sterne ohne Überlappung zu.",
                ["focus.tooLargeAny"] = p => $"Donuts größer als nötig (Radius {p.S("radius")} px): etwas weniger defokussieren; etwa {p.S("target")} vom Fokus reicht und lässt mehr Sterne ohne Überlappung zu.",
                ["meas.single"] = _ => "Eine Fokusseite: Die Koma wird direkt gemessen, das reicht für den Fangspiegel (der Schatten des Fangspiegelhalters wandert kaum). Bildfeldkippung und Astigmatismus brauchen beide Fokusseiten.",
                ["meas.manual"] = _ => "Ohne Fokussierer kennt das Plugin die Fokusseite nicht und misst nur die Koma – für den Fangspiegel genügt das. Für Bildfeldkippung und Astigmatismus einen Fokussierer in N.I.N.A. verbinden.",
                ["meas.both"] = _ => "Beide Fokusseiten im Messfenster: Koma, Bildfeldkippung und Astigmatismus.",
                ["exp.saturated"] = p => $"{p.S("frac")} % der Donuts sind gesättigt. Kürzer belichten oder Gain senken.",
                ["exp.weak"] = p => $"Auch die helleren Donut-Ringe sind schwach (S/N {p.S("snr")} pro Pixel). Länger belichten, etwa {p.S("exp")} s.",
                ["exp.min"] = p => $"Mindestens {p.S("min")} s belichten, damit sich das Brodeln der Luft ausmittelt.",
                ["exp.ok"] = p => $"Belichtung passt (Ring-S/N {p.S("snr")}, keine Sättigung).",
                ["field.sparse"] = p => $"Nur {p.S("used")} brauchbare Donuts. Ein sternreicheres Feld wählen (Milchstraße, offener Sternhaufen) – wichtig sind Sterne bis in die Ecken.",
                ["seeing.scatter"] = _ => "Die Einzelmessungen streuen stark. Länger mitteln; bleibt die Streuung über Minuten, ist das Teleskop vermutlich noch nicht ausgekühlt (Tubusseeing).",
                ["optics.astig"] = p => $"Über das ganze Feld gleicher Astigmatismus ({p.S("amount")} µm, Toleranz {p.S("tol")} µm). Das ist kein Justierfehler: Meist ist eine Optik verspannt (Haltering der Schmidtplatte zu fest) oder selbst astigmatisch. Der Fangspiegel kann ihn nicht beheben.",
                ["optics.fieldAstig"] = p => $"Astigmatismus, der zum Feldrand hin wächst ({p.S("amount")} µm in der Ecke, Toleranz {p.S("tol")} µm). Er kommt aus der Werksjustierung (Hauptspiegel, Schmidtplatte{(p.Is("edge") ? ", Korrektorlinsen" : "")}), nicht vom Fangspiegel, und lässt sich mit ihm nicht beheben.",
                ["optics.fieldComa"] = p => $"Die Koma zum Feldrand passt nicht zum gewählten Teleskop (gemessen {p.S("amount")} µm in der Ecke, Modell {p.S("model")} µm). Teleskoptyp in den Optionen prüfen (klassisch, ACF, EdgeHD){(p.Is("edge") ? "; beim EdgeHD auch den Sensorabstand (Backfokus)" : "")}. Ein Reducer ändert die Feldkoma ebenfalls.",
                ["optics.mirrorShift"] = p => $"Die beiden Fokusseiten zeigen verschiedene Koma ({p.S("diff")} Toleranzen{(p.Is("shift") ? $", Bildversatz {p.S("shift")}″" : "")}): Der Hauptspiegel kippt beim Fokussieren (Spiegelshift). Spiegel arretieren und mit einem externen Fokussierer messen – oder immer aus derselben Richtung fokussieren (Overshoot im Fokussierer einstellen).",
                ["label.otherSide"] = _ => "Andere Fokusseite",
            },
            ["en"] = new Dictionary<string, Func<TipParams, string>> {
                ["focus.inFocus"] = p => $"Practically in focus, no donuts. Move out or in, to about {p.S("target")}.",
                ["focus.noDonuts"] = p => $"No usable donuts. Check the defocus, about {p.S("target")}, and pick a field with well separated stars.",
                ["focus.noStars"] = _ => "No stars detected. Check clouds, exposure and focus.",
                ["focus.tooSmall"] = p => $"Donuts too small (radius {p.S("radius")} px): {(p.Is("outwards") ? "move further out (extrafocal)" : "move further in (intrafocal)")}, to about {p.S("target")}.",
                ["focus.tooSmallAny"] = p => $"Donuts too small (radius {p.S("radius")} px): defocus further, to about {p.S("target")} from focus.",
                ["focus.overlap"] = p => $"Many donuts overlap or are clipped ({p.S("loss")} %): {(p.Is("outwards") ? "move in a little" : "move out a little")}, to about {p.S("target")}.",
                ["focus.overlapAny"] = p => $"Many donuts overlap or are clipped ({p.S("loss")} %): defocus a little less, to about {p.S("target")} from focus.",
                ["focus.ok"] = p => $"Defocus is fine (donut radius {p.S("radius")} px).",
                ["focus.tooLarge"] = p => $"Donuts larger than needed (radius {p.S("radius")} px): {(p.Is("outwards") ? "move in a little" : "move out a little")}; about {p.S("target")} is enough and leaves more stars without overlap.",
                ["focus.tooLargeAny"] = p => $"Donuts larger than needed (radius {p.S("radius")} px): defocus a little less; about {p.S("target")} from focus is enough and leaves more stars without overlap.",
                ["meas.single"] = _ => "One focus side: the coma is measured directly, which is all the secondary needs (the shadow of the secondary holder hardly moves). Focal-plane tilt and astigmatism need both focus sides.",
                ["meas.manual"] = _ => "Without a focuser the plugin cannot tell the focus sides apart and measures the coma only – enough for the secondary. Connect a focuser in N.I.N.A. for the focal-plane tilt and the astigmatism.",
                ["meas.both"] = _ => "Both focus sides in the measurement window: coma, focal-plane tilt and astigmatism.",
                ["exp.saturated"] = p => $"{p.S("frac")} % of the donuts are saturated. Shorten the exposure or lower the gain.",
                ["exp.weak"] = p => $"Even the brighter donut rings are faint (S/N {p.S("snr")} per pixel). Expose longer, about {p.S("exp")} s.",
                ["exp.min"] = p => $"Expose at least {p.S("min")} s so that the boiling of the air averages out.",
                ["exp.ok"] = p => $"Exposure is fine (ring S/N {p.S("snr")}, no saturation).",
                ["field.sparse"] = p => $"Only {p.S("used")} usable donuts. Pick a richer field (Milky Way, open cluster) – stars out to the corners matter.",
                ["seeing.scatter"] = _ => "The single measurements scatter a lot. Average longer; if the scatter persists for minutes, the telescope has probably not cooled down yet (tube currents).",
                ["optics.astig"] = p => $"The same astigmatism all over the field ({p.S("amount")} µm, tolerance {p.S("tol")} µm). That is not a collimation error: usually an optic is pinched (corrector retaining ring too tight) or astigmatic itself. The secondary cannot remove it.",
                ["optics.fieldAstig"] = p => $"Astigmatism that grows towards the field edge ({p.S("amount")} µm in the corner, tolerance {p.S("tol")} µm). It comes from the factory alignment (primary, corrector plate{(p.Is("edge") ? ", corrector lenses" : "")}), not from the secondary, and the secondary cannot remove it.",
                ["optics.fieldComa"] = p => $"The coma towards the field edge does not match the selected telescope (measured {p.S("amount")} µm in the corner, model {p.S("model")} µm). Check the telescope type in the options (classic, ACF, EdgeHD){(p.Is("edge") ? "; on an EdgeHD also the sensor distance (back focus)" : "")}. A reducer changes the field coma as well.",
                ["optics.mirrorShift"] = p => $"The two focus sides show different coma ({p.S("diff")} tolerances{(p.Is("shift") ? $", image shift {p.S("shift")}″" : "")}): the primary tilts when it is moved for focusing (mirror shift). Lock the mirror and measure with an external focuser – or always focus from the same direction (set an overshoot in the focuser).",
                ["label.otherSide"] = _ => "Other focus side",
            },
        };

    /// <summary>"en" for English, else "de" (the JS reference falls back to German).</summary>
    public static string Normalize(string lang) => lang != null && All.ContainsKey(lang) ? lang : "de";

    /// <summary>Number like JS toFixed(digits), with the German decimal comma for "de".</summary>
    public static string Num(string lang, double v, int digits) {
        var s = Fixed(v, digits);
        return lang == "de" ? s.Replace('.', ',') : s;
    }

    /// <summary>JS Number.prototype.toFixed: rounds the exact binary value half up (.NET's "F" format rounds exact
    /// ties to even: 2.5 -> "2", JS "3"), "-" for negative values (also -0.04 -> "-0.0"), none for -0.</summary>
    public static string Fixed(double v, int digits) {
        if (!double.IsFinite(v) || Math.Abs(v) >= 1e21) return v.ToString(CultureInfo.InvariantCulture);
        bool neg = v < 0;
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(v));
        int exp = (int)((bits >> 52) & 0x7FF);
        long man = bits & 0xFFFFFFFFFFFFFL;
        if (exp == 0) exp = 1; else man |= 1L << 52;
        exp -= 1075; // |v| = man * 2^exp exactly
        var scaled = new BigInteger(man) * BigInteger.Pow(10, digits);
        BigInteger n;
        if (exp >= 0) n = scaled << exp;
        else {
            var den = BigInteger.One << -exp;
            n = BigInteger.DivRem(scaled, den, out var rem);
            if (rem * 2 >= den) n += 1; // the larger n on a tie
        }
        var s = n.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        if (digits > 0) s = s[..^digits] + "." + s[^digits..];
        return neg ? "-" + s : s;
    }

    /// <summary>JS String(Math.round(v)).</summary>
    public static string Round(double v) => Fixed(Math.Floor(v + 0.5), 0);
}

public static class Advisor {
    public const double MinRadiusFwhm = 6, MinRadiusPx = 15, MaxLossFrac = 0.35, MinRingSNR = 4, GoodRingSNR = 10, MaxSatFrac = 0.05, MinExposure = 2;
    public const int MinDonuts = 15;
    /// <summary>Coma difference between the focus sides (tolerances) above which mirror shift is reported. Each side
    /// alone measures the coma to about 0.1-0.2 tolerances (study, 60 s), the difference to about 0.25; a mirror shift of
    /// 20" / 60" between the sides changes the coma by 0.33 / 0.88 tolerances (8" classic, study section 4).</summary>
    public const double MirrorShiftTol = 0.75;

    static double Med(IEnumerable<double> v) { var s = v.Where(double.IsFinite).OrderBy(x => x).ToList(); return s.Count > 0 ? s[s.Count >> 1] : double.NaN; }

    public static List<AdvisorTip> Advise(IList<FrameRecord> frames, AdvisorContext ctx) {
        var lang = AdvisorTexts.Normalize(ctx.Lang);
        var T = AdvisorTexts.All[lang];
        string Num(double v, int d) => AdvisorTexts.Num(lang, v, d);
        var tips = new List<AdvisorTip>();
        void Say(string id, string area, string level, TipParams p = null, TipAction a = null) {
            p ??= new TipParams();
            if (a is { Flip: true }) a = a with { Label = T["label.otherSide"](p) };
            tips.Add(new AdvisorTip(id, area, level, p, T[id](p), a));
        }

        double rMin = Math.Max(MinRadiusPx, MinRadiusFwhm * (ctx.SeeingFwhmPx > 0 ? ctx.SeeingFwhmPx : 2));
        double MmFor(double rPx) => 2 * ctx.N * rPx * ctx.PixMM;
        int side = double.IsNaN(ctx.FocusNow) || ctx.FocusNow == 0 ? 1 : Math.Sign(ctx.FocusNow);
        bool outwards = side > 0;
        // without a focuser the side is not known: no direction, no sign, and nothing the plugin could apply itself
        bool sided = ctx.SidesKnown;
        string Fmt(double mm) => (sided ? (side > 0 ? "+" : "−") : "") + Num(mm, 1) + " mm";
        string Dir(string id) => sided ? id : id + "Any";
        TipParams Side(TipParams p) { if (sided) p["outwards"] = outwards; return p; }
        TipAction Defocus(double mm) => sided ? new TipAction { DefocusMM = mm } : null;

        if (ctx.NearFocus) {
            var t = MmFor(rMin * 1.4);
            Say("focus.inFocus", "Fokus", "warn", new TipParams { ["target"] = Fmt(t) }, Defocus(t));
            return tips;
        }
        // deviation from JS: without any frame (all dropped by the shake protection) there is nothing to judge
        if (frames.Count == 0) return tips;
        double R = Med(frames.Select(f => f.Stats.MedR)), snr = Med(frames.Select(f => f.Stats.P75RingSNR));
        double used = Med(frames.Select(f => (double)f.Stats.Used)), blobs = Med(frames.Select(f => (double)f.Stats.Blobs));
        double sat = Med(frames.Select(f => (double)f.Stats.Saturated));
        double exp = Med(frames.Select(f => f.Exposure)), defocus = Math.Abs(Med(frames.Select(f => f.Focus)));

        // fraction of detected blobs lost to overlaps, clipping or failed fits (median over frames)
        var losses = frames.Where(f => f.Stats.Blobs > 0).Select(f => Math.Min(1.0, (f.Stats.Shape + f.Stats.FitFail + f.Stats.Saturated) / (double)f.Stats.Blobs)).OrderBy(x => x).ToList();
        var loss = losses.Count > 0 ? losses[losses.Count >> 1] : 0;
        if (!double.IsFinite(R)) {
            // no donut measured in these frames: radius and S/N are unknown
            if (blobs > 0) {
                var t = MmFor(rMin * 1.4);
                Say("focus.noDonuts", "Fokus", "warn", new TipParams { ["target"] = Fmt(t) }, Defocus(t));
            } else Say("focus.noStars", "Fokus", "warn");
        } else if (R < rMin) {
            var t = MmFor(rMin * 1.2);
            Say(Dir("focus.tooSmall"), "Fokus", "warn", Side(new TipParams { ["radius"] = AdvisorTexts.Fixed(R, 0), ["target"] = Fmt(t) }), Defocus(t));
        } else if (loss > MaxLossFrac || used < MinDonuts) {
            if (R > 1.8 * rMin) {
                var t = Math.Max(MmFor(rMin * 1.2), defocus * 0.7);
                Say(Dir("focus.overlap"), "Fokus", "warn", Side(new TipParams { ["loss"] = AdvisorTexts.Round(loss * 100), ["target"] = Fmt(t) }), Defocus(t));
            } else Say("focus.ok", "Fokus", "ok", new TipParams { ["radius"] = AdvisorTexts.Fixed(R, 0) });
        } else if (R > 2.5 * rMin) {
            // simulation (f/3.75, 2" seeing): radius 44 px gave a 3x worse tilt than 18-27 px
            var t = MmFor(rMin * 1.6);
            Say(Dir("focus.tooLarge"), "Fokus", "info", Side(new TipParams { ["radius"] = AdvisorTexts.Fixed(R, 0), ["target"] = Fmt(t) }), Defocus(t));
        } else Say("focus.ok", "Fokus", "ok", new TipParams { ["radius"] = AdvisorTexts.Fixed(R, 0) });

        // ---- measurement mode (which focus positions have been measured) ----
        if (ctx.MeasMode == "single" && !ctx.SidesKnown) Say("meas.manual", "Messung", "info");
        else if (ctx.MeasMode == "single") Say("meas.single", "Messung", "info", null, new TipAction { Flip = true });
        else if (ctx.MeasMode == "both") Say("meas.both", "Messung", "ok");

        // ---- exposure ----
        var satFrac = blobs > 0 ? sat / blobs : 0;
        if (satFrac > MaxSatFrac) Say("exp.saturated", "Belichtung", "warn", new TipParams { ["frac"] = AdvisorTexts.Round(satFrac * 100) }, new TipAction { ExpFactor = 0.6 });
        else if (snr < MinRingSNR) {
            var f = Math.Min(4, Math.Pow(GoodRingSNR / snr, 2));
            Say("exp.weak", "Belichtung", "warn", new TipParams { ["snr"] = Num(snr, 1), ["exp"] = AdvisorTexts.Fixed(exp * f, 0) }, new TipAction { ExpFactor = f });
        } else if (exp < MinExposure) Say("exp.min", "Belichtung", "info", new TipParams { ["min"] = MinExposure.ToString(CultureInfo.InvariantCulture) }, new TipAction { Exposure = MinExposure });
        else if (double.IsFinite(snr)) Say("exp.ok", "Belichtung", "ok", new TipParams { ["snr"] = Num(snr, 1) }); // without donuts the ring S/N is unknown: no verdict

        // ---- star field ----
        if (used < MinDonuts && R >= rMin && snr >= MinRingSNR)
            Say("field.sparse", "Sternfeld", "warn", new TipParams { ["used"] = AdvisorTexts.Round(used) });

        // ---- seeing / thermal ----
        if (ctx.FrameScatter is { } fs && (fs.Coma > 2 * fs.TolComa || fs.T > 2 * fs.TolT)) Say("seeing.scatter", "Seeing", "warn");
        // mirror shift: the primary tilts when it is moved between the focus sides
        if (ctx.MeasMode == "both" && ctx.SideComaDiffTol is double dt && dt > MirrorShiftTol) {
            var sh = ctx.SideShiftArcsec;
            Say("optics.mirrorShift", "Optik", "warn", new TipParams {
                ["diff"] = Num(dt, 1), ["shift"] = sh is double v && v >= 5 ? AdvisorTexts.Round(v) : "",
            });
        }
        // what the secondary cannot fix (both focus sides only: from one side the astigmatism mixes with seeing and
        // guiding elongation)
        if (ctx.Optics is { } op && ctx.MeasMode == "both") {
            static double H(double[] v) => Math.Sqrt(v[0] * v[0] + v[1] * v[1]);
            bool edge = ctx.Type == SctType.Edge;
            double g = H(op.Gamma), eg = H(op.EGamma);
            if (g > op.TolGamma && g > 4 * eg) Say("optics.astig", "Optik", "warn", new TipParams { ["amount"] = Num(g * 1e3, 1), ["tol"] = Num(op.TolGamma * 1e3, 1) });
            double b = H(op.Beta) * op.RCorner, eb = H(op.EBeta) * op.RCorner, tb = op.TolBeta * op.RCorner;
            if (b > tb && b > 4 * eb) Say("optics.fieldAstig", "Optik", "info", new TipParams { ["amount"] = Num(b * 1e3, 1), ["tol"] = Num(tb * 1e3, 1), ["edge"] = edge });
            double dk = Math.Abs(op.KIso - op.KIsoModel) * op.RCorner;
            if (dk > 2 * op.TolComa && dk > 4 * op.EK * op.RCorner)
                Say("optics.fieldComa", "Optik", "info", new TipParams {
                    ["amount"] = Num(Math.Abs(op.KIso) * op.RCorner * 1e3, 0), ["model"] = Num(Math.Abs(op.KIsoModel) * op.RCorner * 1e3, 0), ["edge"] = edge,
                });
        }
        return tips;
    }
}
