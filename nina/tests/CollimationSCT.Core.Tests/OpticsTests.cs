// Cross-check of the SCT ray tracer port (Optics/SCTelescope.cs) against the JavaScript reference (core/optics.js).
// Fixtures: node experiments/export_optics_fixtures.mjs -> nina/tests/fixtures/optics.json (CI regenerates them).
//
// The port repeats the JS arithmetic operation by operation (Math.hypot as V8 computes it), so most numbers agree to the
// bit: all designs (the EdgeHD Levenberg–Marquardt included), every traced ray, plate scale, imageOf, directionFor.
// What can differ is the last bit of sin, cos and atan2 (V8 and the C runtime use different libm code; CI runs another
// Node than the desktop). Here that shows up in makeRing / makePupil (7e-15 mm) and through them in the donuts and the
// truth (<= 2e-9 of the floors below). To size the bounds the suite was also run against a copy of the port in which a
// third of all sin / cos / atan2 results were moved by one ulp: every bound below holds there with a margin of >= 3.
//
// Every check allows |C# - JS| <= rel * max(|JS|, floor). floor is the size below which a value is rounding noise
// around zero and is compared absolutely (the coma of an aligned tube is ~1e-15 mm; floors are well below what the
// images resolve, e.g. 1 um for hole offsets). The relative bounds:
//   Ray = 1e-9    rays, layout, plate scale, imageOf, directionFor, traceStar: straight-line arithmetic; ulp-level
//                 libm differences stay below 4e-13.
//   Iter = 1e-9   classic and ACF designs (plate, conic, d/R2 Newton): Gauss–Newton steps that stop well inside the
//                 converged region; with the perturbed libm they moved by <= 1.1e-11 (K2).
//   EdgeLm = 1e-6 EdgeHD design: Levenberg–Marquardt with accept/reject decisions (c2 < c) over 5 starts. A last-bit
//                 change in the cost can flip a decision near convergence and stop one step earlier or later, along
//                 the flat valley of the cost: with the perturbed libm the lens curvatures moved by 1.3e-7 relative,
//                 edgeRms by 2.9e-8.
//   Fit = 1e-8    best focus, primaryForDefocus, focal surface, donuts, truth: least-squares and ring fits (atan2),
//                 secant iterations over traced rays; <= 6e-9 with the perturbed libm (gamma, normalised by its floor).
// The tracer is checked with the JS design (from the fixture), so that a design difference does not hide in it; then
// once more end to end with the design the port solves itself (OwnDesignMatchesJsEndToEnd).
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CollimationSCT.Core.Optics;
using Xunit;
using Xunit.Abstractions;

namespace CollimationSCT.Core.Tests;

public class OpticsTests {
    readonly ITestOutputHelper _out;
    public OpticsTests(ITestOutputHelper o) { _out = o; }

    // ---------- fixtures ----------
    static string FixtureFile() {
        var d = AppContext.BaseDirectory;
        while (d != null && !File.Exists(Path.Combine(d, "tests", "fixtures", "optics.json"))) d = Path.GetDirectoryName(d);
        return d == null ? null : Path.Combine(d, "tests", "fixtures", "optics.json");
    }
    static readonly Lazy<JsonElement> Fixture = new(() => JsonDocument.Parse(File.ReadAllText(FixtureFile())).RootElement);
    static JsonElement Root() {
        Skip.If(FixtureFile() == null, "fixtures missing: run node experiments/export_optics_fixtures.mjs");
        return Fixture.Value;
    }

    /// <summary>JSON number, or "NaN" / "Infinity" / "-Infinity" (how the exporter writes non-finite numbers), null = NaN.</summary>
    static double Num(JsonElement e) => e.ValueKind switch {
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.String => double.Parse(e.GetString(), CultureInfo.InvariantCulture),
        JsonValueKind.Null => double.NaN,
        _ => throw new InvalidDataException($"not a number: {e}"),
    };
    static double[] Arr(JsonElement e) => e.EnumerateArray().Select(Num).ToArray();
    static double Num(JsonElement e, string p) => Num(e.GetProperty(p));
    static double[] Arr(JsonElement e, string p) => Arr(e.GetProperty(p));

    static ScopeConfig CaseScope(JsonElement c) {
        var sc = ScopeConfig.Presets[c.GetProperty("preset").GetString()];
        foreach (var p in c.GetProperty("scope").EnumerateObject()) {
            var v = Num(p.Value);
            sc = p.Name switch {
                "pixel" => sc with { Pixel = v }, "bin" => sc with { Bin = (int)v }, "nx" => sc with { Nx = (int)v }, "ny" => sc with { Ny = (int)v },
                "camRot" => sc with { CamRot = v },
                _ => throw new InvalidDataException($"scope override {p.Name} not mapped"),
            };
        }
        return sc;
    }
    static MisalignState CaseState(JsonElement c) {
        var st = MisalignState.Zero;
        foreach (var p in c.GetProperty("state").EnumerateObject()) st = st.With(p.Name, Num(p.Value));
        return st;
    }
    static string CaseName(JsonElement c) => $"{c.GetProperty("preset").GetString()}/{c.GetProperty("name").GetString()}";

    // ---------- comparison with bookkeeping of the largest deviation per quantity ----------
    sealed class Dev { public double Abs, Rel; public string Where; }
    static readonly ConcurrentDictionary<string, Dev> Devs = new();

    /// <summary>|act - exp| &lt;= rel * max(|exp|, floor); NaN only matches NaN.</summary>
    static void Near(string what, double exp, double act, double rel, double floor, string where) {
        if (double.IsNaN(exp) || double.IsNaN(act)) { Assert.True(double.IsNaN(exp) && double.IsNaN(act), $"{where} {what}: expected {exp:R}, got {act:R}"); return; }
        if (double.IsInfinity(exp)) { Assert.Equal(exp, act); return; }
        double d = Math.Abs(act - exp), s = Math.Max(Math.Abs(exp), floor), r = d / s;
        var dev = Devs.GetOrAdd(what, _ => new Dev());
        lock (dev) { dev.Abs = Math.Max(dev.Abs, d); if (r > dev.Rel || dev.Where == null) { dev.Rel = r; dev.Where = where; } }
        Assert.True(r <= rel, $"{where} {what}: expected {exp:R}, got {act:R} (|diff| {d:G3}, relative to max(|exp|, {floor:G3}) {r:G3} > {rel:G3})");
    }
    static void Near(string what, double[] exp, double[] act, double rel, double floor, string where) {
        Assert.True(exp.Length == act.Length, $"{where} {what}: length {act.Length}, expected {exp.Length}");
        for (int i = 0; i < exp.Length; i++) Near(what, exp[i], act[i], rel, floor, $"{where}[{i}]");
    }
    void Report(string prefix) {
        foreach (var (k, v) in Devs.Where(p => p.Key.StartsWith(prefix)).OrderBy(p => p.Key))
            _out.WriteLine($"{k,-28} max |diff| {v.Abs,-10:G3} max normalised {v.Rel,-10:G3} ({v.Where})");
    }

    // relative bounds, see the top
    const double Ray = 1e-9;     // straight-line arithmetic
    const double Iter = 1e-9;    // classic / ACF design solves
    const double EdgeLm = 1e-6;  // EdgeHD Levenberg–Marquardt
    const double Fit = 1e-8;     // fits and iterations over traced rays

    // ---------- presets and state keys ----------
    [SkippableFact]
    public void PresetsMatchJs() {
        var root = Root();
        var keys = root.GetProperty("presets").EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(keys, ScopeConfig.Presets.Keys.ToArray());
        Assert.Same(ScopeConfig.Presets["c8"], ScopeConfig.Default);
        foreach (var p in root.GetProperty("presets").EnumerateObject()) {
            var sc = ScopeConfig.Presets[p.Name]; var js = p.Value.GetProperty("scope");
            var seen = new HashSet<string>();
            foreach (var f in js.EnumerateObject()) {
                seen.Add(f.Name);
                var v = f.Value; var w = $"{p.Name}.{f.Name}";
                switch (f.Name) {
                    case "key": Assert.Equal(v.GetString(), sc.Key); break;
                    case "name": Assert.Equal(v.GetString(), sc.Name); break;
                    case "type": Assert.Equal(v.GetString(), sc.Type.ToString().ToLowerInvariant()); break;
                    case "focusPrimary": Assert.Equal(v.GetBoolean(), sc.FocusPrimary); break;
                    case "bin": Assert.Equal(v.GetInt32(), sc.Bin); break;
                    case "nx": Assert.Equal(v.GetInt32(), sc.Nx); break;
                    case "ny": Assert.Equal(v.GetInt32(), sc.Ny); break;
                    case "spiderVanes": Assert.Equal(v.GetInt32(), sc.SpiderVanes); break;
                    case "K2": Assert.Equal(Num(v), sc.K2); break;
                    case "lens":
                        Assert.NotNull(sc.Lens);
                        Assert.Equal(new LensGroup(Num(v, "z"), Num(v, "t1"), Num(v, "gap"), Num(v, "t2"), Num(v, "n1"), Num(v, "n2"), Num(v, "clearD"), Num(v, "field")), sc.Lens);
                        Assert.Equal(8, v.EnumerateObject().Count());
                        break;
                    case "secondaryScrews": case "tilterScrews": {
                        var s = f.Name == "secondaryScrews" ? sc.SecondaryScrews : sc.TilterScrews;
                        Assert.Equal(Num(v, "radius"), s.Radius); Assert.Equal(Num(v, "pitch"), s.Pitch);
                        Assert.Equal(Arr(v, "angles"), s.Angles);
                        Assert.Equal(v.GetProperty("labels").EnumerateArray().Select(x => x.GetString()).ToArray(), s.Labels);
                        Assert.Equal(4, v.EnumerateObject().Count());
                        break;
                    }
                    default: Assert.True(ScalarField(sc, f.Name, out var cs), $"JS scope field {w} has no C# counterpart"); Assert.True(Num(v) == cs, $"{w}: JS {Num(v):R}, C# {cs:R}"); break;
                }
            }
            // fields the JS scope does not have keep their neutral C# value
            if (!seen.Contains("lens")) Assert.Null(sc.Lens);
            if (!seen.Contains("K2")) Assert.Null(sc.K2);
            Assert.Null(sc.EdgeDesign);
            Assert.Equal(sc.F / sc.D, sc.FRatio);
            Assert.Equal(sc.ObsD / sc.D, sc.Obstruction);
        }
    }

    static bool ScalarField(ScopeConfig sc, string js, out double v) {
        double? r = js switch {
            "D" => sc.D, "F" => sc.F, "f1" => sc.F1, "b" => sc.B, "secGap" => sc.SecGap, "obsD" => sc.ObsD, "obsLen" => sc.ObsLen,
            "secD" => sc.SecD, "priD" => sc.PriD, "holeD" => sc.HoleD, "bafID" => sc.BafID, "bafOD" => sc.BafOD, "bafZ" => sc.BafZ,
            "bafZ2" => sc.BafZ2, "portD" => sc.PortD, "portZ" => sc.PortZ, "secPivot" => sc.SecPivot, "priPivot" => sc.PriPivot,
            "corrT" => sc.CorrT, "corrN" => sc.CorrN, "neutral" => sc.Neutral, "pixel" => sc.Pixel, "camRot" => sc.CamRot, "lambda" => sc.Lambda,
            _ => null,
        };
        v = r ?? double.NaN;
        return r.HasValue;
    }

    [SkippableFact]
    public void StateKeysMatchJs() {
        var keys = Root().GetProperty("zeroStateKeys").EnumerateArray().Select(k => k.GetString()).ToArray();
        Assert.Equal(keys, MisalignState.Keys.ToArray());
        Assert.True(MisalignState.Zero.IsZero);
        for (int i = 0; i < keys.Length; i++) {
            var st = MisalignState.Zero.With(keys[i], 0.5 + i);
            Assert.False(st.IsZero, keys[i]);
            for (int j = 0; j < keys.Length; j++) Assert.Equal(i == j ? 0.5 + i : 0, st.Get(keys[j]));
            Assert.True(st.With(keys[i], -0.0).IsZero);       // -0 === 0 in the JS test
            Assert.False(st.With(keys[i], double.NaN).IsZero); // NaN !== 0
        }
        Assert.Throws<ArgumentException>(() => MisalignState.Zero.Get("sDz"));
        Assert.Throws<ArgumentException>(() => MisalignState.Zero.With("sDz", 1));
    }

    // ---------- designs ----------
    [SkippableFact]
    public void LayoutAndDesignsMatchJs() {
        foreach (var p in Root().GetProperty("presets").EnumerateObject()) {
            var sc = ScopeConfig.Presets[p.Name];
            var w = p.Name;
            var jl = p.Value.GetProperty("layout"); var l = SctDesign.Layout(sc);
            Near("layout", new[] { Num(jl, "m"), Num(jl, "d"), Num(jl, "p"), Num(jl, "q"), Num(jl, "R1"), Num(jl, "R2") }, new[] { l.M, l.Sep, l.P, l.Q, l.R1, l.R2 }, Ray, 1, w);
            var jd = p.Value.GetProperty("design"); var d = sc.Design;
            bool edge = sc.Type == SctType.Edge;
            double tol = edge ? EdgeLm : Iter;
            // the paraxial layout values (M, P, Q, R1, K1) are taken over unchanged
            Near("design.M P Q R1 K1", new[] { Num(jd, "m"), Num(jd, "p"), Num(jd, "q"), Num(jd, "R1"), Num(jd, "K1") }, new[] { d.M, d.P, d.Q, d.R1, d.K1 }, Ray, 1, w);
            Near("design.d", Num(jd, "d"), d.Sep, tol, 1, w);
            Near("design.R2", Num(jd, "R2"), d.R2, tol, 1, w);
            Near("design.K2", Num(jd, "K2"), d.K2, tol, 1e-3, w);
            Near("design.a4", Num(jd, "a4"), d.A4, tol, 1e-12, w);   // ~1e-10 .. 1e-9 /mm^3
            Near("design.a6", Num(jd, "a6"), d.A6, tol, 1e-17, w);   // ~1e-15 /mm^5
            Near("design.zImg", Num(jd, "zImg"), d.ZImg, tol, 1, w);
            Near("design.zc zStop", new[] { Num(jd, "zc"), Num(jd, "zStop") }, new[] { d.Zc, d.ZStop }, tol, 1, w);
            if (edge) {
                Near("design.lensCurv", Arr(jd, "lensCurv"), d.LensCurv, EdgeLm, 1e-3, w);
                Near("design.edgeRms", Num(jd, "edgeRms"), d.EdgeRms.Value, EdgeLm, 1, w);
            } else {
                Assert.Equal(JsonValueKind.Null, jd.GetProperty("lensCurv").ValueKind);
                Assert.Null(d.LensCurv);
                Assert.Null(d.EdgeRms);
            }
            _out.WriteLine($"{p.Name,-8} JS design {Num(p.Value, "designMs"),6:F0} ms");
        }
        Report("layout"); Report("design");
    }

    // ---------- tracer (with the JS design) and end to end (with the C# design) ----------
    static readonly ConcurrentDictionary<string, SctDesign> JsDesigns = new();
    /// <summary>The JS design of a preset (from the fixture): tracing with it checks the tracer on its own.</summary>
    static SctDesign JsDesign(string preset) => JsDesigns.GetOrAdd(preset, k => {
        var d = Root().GetProperty("presets").GetProperty(k).GetProperty("design");
        var lc = d.GetProperty("lensCurv"); var rms = d.GetProperty("edgeRms");
        return new SctDesign(Num(d, "m"), Num(d, "d"), Num(d, "p"), Num(d, "q"), Num(d, "R1"), Num(d, "R2"), Num(d, "K1"), Num(d, "K2"),
            Num(d, "a4"), Num(d, "a6"), Num(d, "zImg"), lc.ValueKind == JsonValueKind.Null ? null : Arr(lc), Num(d, "zc"), Num(d, "zStop"),
            rms.ValueKind == JsonValueKind.Null ? null : Num(rms));
    });
    /// <summary>The fixture cases: telescope with the JS design (jsDesign) or with its own (cached) design.</summary>
    static IEnumerable<(JsonElement C, SCTelescope Tel, string W)> Cases(bool jsDesign) =>
        Root().GetProperty("cases").EnumerateArray().Select(c => {
            var sc = CaseScope(c);
            return (c, new SCTelescope(sc, CaseState(c), jsDesign ? JsDesign(sc.Key) : null), CaseName(c));
        }).ToList();

    [SkippableFact]
    public void RaysMatchJs() {
        foreach (var (c, tel, w) in Cases(true)) CheckRays(c, tel, w, 1, "");
        Report("ray");
    }
    [SkippableFact]
    public void ImagingMatchesJs() {
        foreach (var (c, tel, w) in Cases(true)) CheckImaging(c, tel, w, 1, "");
        foreach (var q in new[] { "plateScale", "efl", "imageOf", "directionFor", "bestFocusAt", "primaryForDefocus", "focalSurface", "traceStar" }) Report(q);
    }
    [SkippableFact]
    public void GeoDonutMatchesJs() {
        foreach (var (c, tel, w) in Cases(true)) CheckGeoDonut(c, tel, w, 1, "");
        Report("geoDonut");
    }
    [SkippableFact]
    public void TruthMatchesJs() {
        foreach (var (c, tel, w) in Cases(true)) CheckTruth(c, tel, w, 1, "");
        Report("truth");
    }

    /// <summary>Everything again through the public path, each telescope with the design the port solves itself.
    /// Classic and ACF designs agree to Iter, so the bounds stay. The EdgeHD design may differ by up to EdgeLm (see the
    /// top), and everything traced through it follows: with the perturbed libm (lens curvatures off by 1.3e-7) rays moved
    /// by <= 1.5e-8, donut and truth quantities by <= 5e-7 of their scale. The bounds are widened by EdgeLm / Ray = 1e3
    /// there (rays 1e-6, fits 1e-5).</summary>
    [SkippableFact]
    public void OwnDesignMatchesJsEndToEnd() {
        foreach (var (c, tel, w) in Cases(false)) {
            bool edge = tel.Sc.Type == SctType.Edge;
            double k = edge ? EdgeLm / Ray : 1; var p = edge ? "own.edge." : "own.";
            CheckRays(c, tel, w, k, p); CheckImaging(c, tel, w, k, p); CheckGeoDonut(c, tel, w, k, p); CheckTruth(c, tel, w, k, p);
        }
        Report("own.");
    }

    static void CheckRays(JsonElement c, SCTelescope tel, string w, double k, string p) {
        int lost = 0;
        foreach (var r in c.GetProperty("rays").EnumerateArray()) {
            var o = new double[4]; int flags = r.GetProperty("flags").GetInt32(), js = r.GetProperty("code").GetInt32();
            int code = tel.TracePupil(Num(r, "px"), Num(r, "py"), Arr(r, "u"), flags, o);
            var wr = $"{w} ray ({Num(r, "px"):G4}, {Num(r, "py"):G4}) u ({Arr(r, "u")[0]:G3}, {Arr(r, "u")[1]:G3}) flags {flags}";
            Assert.True(js == code, $"{wr}: code {code}, JS {js}");
            if (code == 0) CompareOut(Arr(r, "out"), o, wr, k, p); else { Assert.Equal(new double[4], o); lost++; }
        }
        Assert.True(lost > 0, $"{w}: no lost ray among the probes");
        foreach (var r in c.GetProperty("traceFrom").EnumerateArray()) {
            var o = new double[4];
            int code = tel.TraceFrom(Arr(r, "p"), Arr(r, "d"), r.GetProperty("flags").GetInt32(), o);
            Assert.Equal(r.GetProperty("code").GetInt32(), code);
            if (code == 0) CompareOut(Arr(r, "out"), o, w + " traceFrom", k, p);
        }
    }

    static void CompareOut(double[] js, double[] o, string w, double k, string p) {
        Near(p + "ray u v", js[..2], o[..2], Ray * k, 1, w);          // mm on the sensor
        Near(p + "ray slopes", js[2..], o[2..], Ray * k, 0.01, w);   // du/dn, dv/dn: up to ~0.1 at f/10 with field
    }

    static void CheckImaging(JsonElement c, SCTelescope tel, string w, double k, string p) {
        var sc = tel.Sc;
        var ps = tel.PlateScale(); var jps = c.GetProperty("plateScale");
        Near(p + "plateScale.M", Arr(jps, "M"), ps.M, Ray * k, sc.F, w);
        Near(p + "plateScale.Minv", Arr(jps, "Minv"), ps.Minv, Ray * k, 1 / sc.F, w);
        Near(p + "efl", Num(c, "efl"), tel.Efl, Ray * k, 1, w);
        foreach (var e in c.GetProperty("imageOf").EnumerateArray()) Near(p + "imageOf", Arr(e, "q"), tel.ImageOf(Arr(e, "u")), Ray * k, 1, w);
        foreach (var e in c.GetProperty("directionFor").EnumerateArray()) Near(p + "directionFor", Arr(e, "u"), tel.DirectionFor(Arr(e, "q")), Ray * k, 1e-3, w);
        foreach (var e in c.GetProperty("bestFocusAt").EnumerateArray()) Near(p + "bestFocusAt", Num(e, "f"), tel.BestFocusAt(Arr(e, "q")), Fit * k, 1, w);
        foreach (var e in c.GetProperty("primaryForDefocus").EnumerateArray())
            Near(p + "primaryForDefocus", Num(e, "pZ"), tel.PrimaryForDefocus(Num(e, "defocus"), Arr(e, "q")), Fit * k, 1, w);
        var fs = tel.FocalSurface(); var jfs = c.GetProperty("focalSurface");
        Near(p + "focalSurface.piston", Num(jfs, "piston"), fs.Piston, Fit * k, 1, w);
        Near(p + "focalSurface.tilt", Arr(jfs, "tilt"), fs.Tilt, Fit * k, 1e-4, w);   // rad
        Near(p + "focalSurface.curv", Num(jfs, "curv"), fs.Curv, Fit * k, 1e-4, w);   // 1/mm
        var jts = c.GetProperty("traceStar"); var pu = jts.GetProperty("pupil");
        var pupil = SCTelescope.MakePupil(Num(pu, "R"), pu.GetProperty("n").GetInt32(), Num(pu, "r0"));
        var ts = tel.TraceStar(Arr(jts, "dir"), pupil, jts.GetProperty("flags").GetInt32());
        Assert.Equal(Arr(jts, "ok").Select(x => x != 0).ToArray(), ts.Ok);
        Near(p + "traceStar u v", Arr(jts, "u").Concat(Arr(jts, "v")).ToArray(), ts.U.Concat(ts.V).ToArray(), Ray * k, 1, w);
        Near(p + "traceStar slopes", Arr(jts, "su").Concat(Arr(jts, "sv")).ToArray(), ts.SU.Concat(ts.SV).ToArray(), Ray * k, 0.01, w);
        Near(p + "traceStar chief", Arr(jts, "chief"), ts.Chief, Ray * k, 1, w);
    }

    // ring fits of traced rims about the local best focus: fit level
    static void CheckGeoDonut(JsonElement c, SCTelescope tel, string w, double k, string p) {
        var jg = c.GetProperty("geoDonut");
        var g = tel.GeoDonut(Arr(jg, "q"));
        foreach (var (side, gs) in new[] { ("extra", g.Extra), ("intra", g.Intra) }) {
            var js = jg.GetProperty(side); var ws = $"{w} {side}";
            Near(p + "geoDonut.c", Arr(js, "c"), gs.C, Fit * k, 1, ws);           // mm
            Near(p + "geoDonut.R", Num(js, "R"), gs.R, Fit * k, 1, ws);
            Near(p + "geoDonut.e2", Arr(js, "e2"), gs.E2, Fit * k, 1e-3, ws);     // rim harmonic, mm: 1 um matters
            Near(p + "geoDonut.hole", Arr(js, "hole"), gs.Hole, Fit * k, 1e-3, ws);
            Near(p + "geoDonut.r", Num(js, "r"), gs.HoleR, Fit * k, 1, ws);
        }
    }

    static void CheckTruth(JsonElement c, SCTelescope tel, string w, double k, string p) {
        var t = tel.ComputeTruth(); var js = c.GetProperty("truth"); double f = Fit * k;
        // floors: the size below which a quantity is rounding noise (aligned tubes) and is compared absolutely
        Near(p + "truth.coma", Arr(js, "coma"), t.Coma, f, 1e-3, w);          // mm hole offset; 1 um matters
        Near(p + "truth.c0", Arr(js, "c0"), t.C0, f, 1e-3, w);
        Near(p + "truth.K", Arr(js, "K"), t.K, f, 1e-4, w);                   // hole offset per mm, ~1e-2 classic, ~1e-4 aplanat
        Near(p + "truth.kIso", Num(js, "kIso"), t.KIso, f, 1e-4, w);
        Near(p + "truth.comaFree", Arr(js, "comaFree"), t.ComaFree, f, 1, w); // mm on the sensor
        var ja = js.GetProperty("astig");
        Near(p + "truth.alpha", Arr(ja, "alpha"), t.Astig.Alpha, f, 1e-7, w); // 1/mm, ~1e-6
        Near(p + "truth.beta", Arr(ja, "beta"), t.Beta, f, 1e-6, w);
        Near(p + "truth.gamma", Arr(ja, "gamma"), t.Gamma, f, 1e-5, w);       // mm, 2e-7 .. 2e-5 misaligned; 10 nm is far below what the images resolve
        Near(p + "truth.centre", Arr(ja, "centre"), t.Centre, f, 1, w);       // mm
        Assert.Equal(t.Astig.Alpha[0], t.Alpha); Assert.Same(t.Astig.Centre, t.Centre);
        Near(p + "truth.T", Arr(js, "T"), t.T, f, 1e-5, w);                   // rad
        Near(p + "truth.focus0", Num(js, "focus0"), t.Focus0, f, 1e-2, w);    // mm
        Near(p + "truth.curv", Num(js, "curv"), t.Curv, f, 1e-5, w);          // 1/mm
        Near(p + "truth.H", Arr(js, "H"), t.H, f, 1, w);                      // mm
        Near(p + "truth.G", Arr(js, "G"), t.G, f, 1e-3, w);                   // 1e-3 .. 4e-2 on the diagonal
        Near(p + "truth.g0", Arr(js, "g0"), t.G0, f, 1e-3, w);                // mm per unit R/a; 2e-3 .. 0.3 misaligned
        Near(p + "truth.chief", Arr(js, "chief"), t.Chief, Ray * k, 1, w);
    }

    // ---------- helpers ----------
    [SkippableFact]
    public void HelpersMatchJs() {
        var root = Root();
        var fa = root.GetProperty("fitAstig");
        var samples = fa.GetProperty("samples").EnumerateArray().Select(s => (Arr(s, "q"), Arr(s, "A"), Num(s, "w"))).ToList();
        var f = SCTelescope.FitAstig(samples, out var cov);
        Near("fitAstig", Arr(fa, "alpha").Concat(Arr(fa, "beta")).Concat(Arr(fa, "gamma")).Concat(Arr(fa, "centre")).ToArray(),
            f.Alpha.Concat(f.Beta).Concat(f.Gamma).Concat(f.Centre).ToArray(), Ray, 1e-6, "synthetic");
        var jc = fa.GetProperty("cov").EnumerateArray().Select(Arr).ToArray();
        for (int i = 0; i < jc.Length; i++) Near("fitAstig.cov", jc[i], cov[i], Ray, 1e-12, $"row {i}");
        var plain = SCTelescope.FitAstig(samples); // without the covariance: the same fit
        Assert.Equal(f.Alpha.Concat(f.Beta).Concat(f.Gamma).Concat(f.Centre), plain.Alpha.Concat(plain.Beta).Concat(plain.Gamma).Concat(plain.Centre));
        var jr = root.GetProperty("makeRing"); var ring = SCTelescope.MakeRing(Num(jr, "r"), jr.GetProperty("n").GetInt32());
        Near("makeRing", Arr(jr, "x").Concat(Arr(jr, "y")).ToArray(), ring.X.Concat(ring.Y).ToArray(), Ray, 1, "ring");
        var jp = root.GetProperty("makePupil"); var pupil = SCTelescope.MakePupil(Num(jp, "R"), jp.GetProperty("n").GetInt32(), Num(jp, "r0"));
        Near("makePupil", Arr(jp, "x").Concat(Arr(jp, "y")).ToArray(), pupil.X.Concat(pupil.Y).ToArray(), Ray, 1, "pupil");
        Assert.Equal(Num(jp, "R"), pupil.R); Assert.Equal(Num(jp, "r0"), pupil.R0);
        Report("fitAstig"); Report("make");
    }

    // ---------- design cache ----------
    [Fact]
    public void DesignCacheIsPerDesignDataAndThreadSafe() {
        // a design nobody else asks for: concurrent callers get the one instance
        var sc = ScopeConfig.Presets["c8"] with { CorrN = 1.52 };
        var got = new SctDesign[8];
        Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => got[i] = sc.Design);
        Assert.All(got, d => Assert.Same(got[0], d));
        // sensor and mechanics outside the optics share it, the obstruction (sampled by the plate solve) does not
        Assert.Same(got[0], (sc with { Pixel = 5.94, Bin = 1, Nx = 6000, Ny = 4000, CamRot = 30, BafID = 41, Key = "x" }).Design);
        Assert.NotSame(got[0], (sc with { ObsD = 70 }).Design);
        // the solve ignores the camera rotation (the JS solves in the rotated sensor frame, see DesignSolver)
        var rot = SctDesign.Solve(sc with { CamRot = 30 });
        Assert.Equal(got[0].Sep, rot.Sep); Assert.Equal(got[0].A4, rot.A4);
        Assert.Throws<ArgumentException>(() => SctDesign.Solve(sc with { Type = SctType.Edge, Lens = null }));
    }

    [Fact]
    public void EdgeDesignOverrideIsTaken() {
        var sc = ScopeConfig.Presets["edge8"];
        var given = sc.Design.Clone();
        var d = (sc with { EdgeDesign = given }).Design;
        Assert.NotSame(sc.Design, d);
        Assert.Equal(given.LensCurv, d.LensCurv); Assert.NotSame(given.LensCurv, d.LensCurv);
        Assert.Equal(given.A4, d.A4); Assert.Equal(given.Sep, d.Sep); Assert.Equal(given.EdgeRms, d.EdgeRms);
    }

    // ---------- timing ----------
    [Fact]
    public void EdgeDesignSolveIsFastEnough() {
        var sc = ScopeConfig.Presets["edge8"];
        var sw = Stopwatch.StartNew();
        var d = SctDesign.Solve(sc); // uncached
        var ms = sw.Elapsed.TotalMilliseconds;
        _out.WriteLine($"edge8 design solve {ms:F0} ms (JS ~600 ms)");
        foreach (var k in new[] { "c8", "acf8" }) {
            sw.Restart(); SctDesign.Solve(ScopeConfig.Presets[k]);
            _out.WriteLine($"{k} design solve {sw.Elapsed.TotalMilliseconds:F1} ms");
        }
        Assert.True(ms < 3000, $"edge8 design took {ms:F0} ms");
        // deterministic: the cached design is the same solve
        Assert.Equal(sc.Design.LensCurv, d.LensCurv); Assert.Equal(sc.Design.EdgeRms, d.EdgeRms);
    }

    [Fact]
    public void ComputeTruthIsFastEnough() {
        foreach (var (key, st) in new[] { ("c8", MisalignState.Zero), ("edge8", MisalignState.Zero with { STiltX = 3e-4, PZ = 0.1 }) }) {
            var tel = new SCTelescope(ScopeConfig.Presets[key], st);
            _ = tel.Design; // design solve outside the timing
            var sw = Stopwatch.StartNew();
            var t = tel.ComputeTruth();
            var ms = sw.Elapsed.TotalMilliseconds;
            _out.WriteLine($"{key} ComputeTruth {ms:F1} ms");
            Assert.True(double.IsFinite(t.Focus0));
            Assert.True(ms < 1000, $"{key} ComputeTruth took {ms:F0} ms");
        }
    }
}
