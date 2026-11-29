// Port of core/optics.js: exact 3D ray tracer of a Schmidt–Cassegrain telescope (SCT) with misalignments: the
// classic SCT (Schmidt plate, spherical primary and secondary), the aplanatic SCT with a conic secondary (Meade ACF
// type) and the SCT with a two-lens corrector group in the primary baffle (Celestron EdgeHD type).
// Used in the plugin for the model Jacobian, the shadow parallax, the design astigmatism and the tolerances.
//
// How it works: a star is a bundle of parallel rays. Each ray is followed through the telescope:
//   1. through the aperture stop (front face of the Schmidt plate), past the secondary holder (the central
//      obstruction), refracted by the plate,
//   2. past the outside of the primary baffle tube to the concave spherical primary, reflected there,
//   3. up to the convex secondary in the centre of the plate, reflected there,
//   4. back down through the primary baffle tube (and the corrector lenses of an EdgeHD) and the rear port,
//   5. to the sensor plane, where its position (mm) and slope are recorded.
//
// Telescope frame (mm): z = optical (tube) axis, nominal primary vertex at the origin, sky towards +z.
// Sensor frame: e_u = +x, e_v = +y for camRot = 0. Pixel: col = W/2 + u/pix, row = H/2 - v/pix. The sensor normal
// points away from the secondary (-z): moving the sensor by +focus along it goes extrafocal.
// Surfaces: z = sag(s), s = x^2 + y^2, sag(s) = c s / (1 + sqrt(1 - (1+K) c^2 s)) + a2 s + a4 s^2 + a6 s^3.
// c > 0: centre of curvature on the +z side. Mirrors reflect, plate and lenses refract (index n behind the surface,
// going -z).
//
// Mechanics (what moves with what):
//   tube:      aperture stop, primary baffle tube, corrector lenses, rear port, camera
//   corrector: Schmidt plate, secondary holder (central obstruction) and the secondary mount
//   secondary: tilts about its pivot (collimation screws), carried by the corrector
//   primary:   slides on the baffle tube for focusing (axial pZ) with play: tilt and decentre
//
// The arithmetic follows the JavaScript operation by operation (same order, Math.hypot as V8 computes it), so the
// two agree to the last few bits; OpticsTests.cs checks that against fixtures exported from the JavaScript.
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace CollimationSCT.Core.Optics;

public sealed record Screws(double Radius, double Pitch, double[] Angles, string[] Labels);

public enum SctType { Classic, Acf, Edge }

/// <summary>Two-lens corrector group in the primary baffle (EdgeHD type), fixed to the baffle tube. Z = vertex of the
/// first lens surface (below the primary vertex), T1, Gap, T2 = thicknesses and air gap going -z, N1, N2 = indices,
/// ClearD = clear diameter, Field = design field radius on the sensor (mm).</summary>
public sealed record LensGroup(double Z, double T1, double Gap, double T2, double N1, double N2, double ClearD, double Field) {
    /// <summary>The JS EDGE_LENS (8"): N-BK7 and F2 at 546 nm, 42 mm design field.</summary>
    public static LensGroup Edge8 { get; } = new(-5, 5, 12, 4, 1.5187, 1.6241, 46, 21);
}

/// <summary>A tube (JS scope object). Defaults are those of the JS C8 (COMMON + C8).</summary>
public sealed record ScopeConfig {
    public string Key { get; init; } = "c8";
    public string Name { get; init; } = "SCT 8\" f/10 (classic)";
    /// <summary>classic (all spherical), acf (conic secondary, aplanatic), edge (corrector lenses).</summary>
    public SctType Type { get; init; } = SctType.Classic;
    /// <summary>Aperture (Schmidt plate clear aperture = stop), mm.</summary>
    public double D { get; init; } = 203.2;
    /// <summary>System focal length, mm.</summary>
    public double F { get; init; } = 2032;
    /// <summary>Primary focal length, mm.</summary>
    public double F1 { get; init; } = 406.4;
    /// <summary>Back focus: primary vertex to focus (paraxial, before the corrector design), mm.</summary>
    public double B { get; init; } = 160;
    /// <summary>Secondary vertex this far below the inner face of the plate.</summary>
    public double SecGap { get; init; } = 12;
    /// <summary>Secondary holder = central obstruction diameter, and how far it sticks out in front of the plate.</summary>
    public double ObsD { get; init; } = 68.6;
    public double ObsLen { get; init; } = 10;
    public double SecD { get; init; } = 60;
    public double PriD { get; init; } = 216;
    public double HoleD { get; init; } = 50;
    /// <summary>Primary baffle tube: clear and outer diameter, front and rear end (z).</summary>
    public double BafID { get; init; } = 40;
    public double BafOD { get; init; } = 46;
    public double BafZ { get; init; } = 120;
    public double BafZ2 { get; init; } = -20;
    /// <summary>Rear opening (visual back thread): diameter and z.</summary>
    public double PortD { get; init; } = 42;
    public double PortZ { get; init; } = -45;
    /// <summary>The secondary tilts about this point above (sky side of) its vertex; the primary about this point
    /// below its vertex (mm).</summary>
    public double SecPivot { get; init; } = 12;
    public double PriPivot { get; init; } = 0;
    /// <summary>Schmidt plate thickness (flat front, aspheric back), index, neutral zone (fraction of the aperture
    /// radius).</summary>
    public double CorrT { get; init; } = 4.0;
    public double CorrN { get; init; } = 1.5187;
    public double Neutral { get; init; } = 0.866;
    /// <summary>Focusing moves the primary.</summary>
    public bool FocusPrimary { get; init; } = true;
    /// <summary>Secondary conic: fixed value (classic, edge) or start of the solve (acf); null = 0.</summary>
    public double? K2 { get; init; }
    /// <summary>Corrector lens group (null unless edge).</summary>
    public LensGroup Lens { get; init; }
    /// <summary>Optional solved EdgeHD design (JS sc.edgeDesign): all its numbers are taken instead of the solve,
    /// only Zc and ZStop are recomputed.</summary>
    public SctDesign EdgeDesign { get; init; }
    public double Pixel { get; init; } = 3.76;
    public int Bin { get; init; } = 2;
    public int Nx { get; init; } = 6248;
    public int Ny { get; init; } = 4176;
    public double CamRot { get; init; } = 0;
    public double Lambda { get; init; } = 550e-6;
    public int SpiderVanes { get; init; } = 0;
    /// <summary>Screw azimuths as they appear in the image (deg from +u towards +v).</summary>
    public Screws SecondaryScrews { get; init; } = new(13, 0.794, new[] { 90.0, -30, -150 }, new[] { "1", "2", "3" });
    public Screws TilterScrews { get; init; } = new(32, 0.5, new[] { 90.0, -30, -150 }, new[] { "I", "II", "III" });

    public double FRatio => F / D;
    /// <summary>Linear central obstruction (secondary holder / aperture).</summary>
    public double Obstruction => ObsD / D;
    /// <summary>The optical prescription (solved once per design-relevant data, cached, thread-safe).</summary>
    [JsonIgnore] public SctDesign Design => SctDesign.For(this);

    static Screws Sec(double radius) => new(radius, 0.794, new[] { 90.0, -30, -150 }, new[] { "1", "2", "3" });

    // the JS presets, built with the same inheritance as the spreads in core/optics.js
    static readonly ScopeConfig C8 = new();
    static readonly ScopeConfig C11 = C8 with {
        Name = "SCT 11\" f/10 (classic)", Key = "c11", D = 279.4, F = 2800, F1 = 558.8, B = 190,
        SecGap = 15, ObsD = 95.3, ObsLen = 12, SecD = 84, PriD = 292, HoleD = 64,
        BafID = 52, BafOD = 58, BafZ = 170, BafZ2 = -25, PortD = 52, PortZ = -55, SecPivot = 14, PriPivot = 0, CorrT = 5.0,
        SecondaryScrews = Sec(16),
    };
    static readonly ScopeConfig Acf8 = C8 with { Name = "SCT 8\" f/10 aplanatic (ACF type)", Key = "acf8", Type = SctType.Acf };
    static readonly ScopeConfig Edge8 = C8 with { Name = "SCT 8\" f/10 EdgeHD type", Key = "edge8", Type = SctType.Edge, Lens = LensGroup.Edge8, BafID = 46, PortD = 48 };
    static readonly ScopeConfig Edge11 = C11 with {
        Name = "SCT 11\" f/10 EdgeHD type", Key = "edge11", Type = SctType.Edge,
        Lens = LensGroup.Edge8 with { Z = -8, T1 = 6, Gap = 15, T2 = 5, ClearD = 56 }, BafID = 56, PortD = 58,
    };
    static readonly ScopeConfig C6 = C8 with {
        Name = "SCT 6\" f/10 (classic)", Key = "c6",
        D = 152.4, F = 1500, F1 = 304.8, B = 140, SecGap = 10, ObsD = 57, ObsLen = 8, SecD = 50, PriD = 162, HoleD = 40,
        BafID = 32, BafOD = 37, BafZ = 90, BafZ2 = -16, PortD = 38, PortZ = -40, SecPivot = 10, CorrT = 3.5,
        SecondaryScrews = Sec(11),
    };
    static readonly ScopeConfig C925 = C8 with {
        Name = "SCT 9.25\" f/10 (classic)", Key = "c925",
        D = 235, F = 2350, F1 = 587.5, B = 175, SecGap = 14, ObsD = 85, ObsLen = 11, SecD = 76, PriD = 247, HoleD = 56,
        BafID = 46, BafOD = 52, BafZ = 150, BafZ2 = -22, PortD = 46, PortZ = -50, SecPivot = 13, CorrT = 4.5,
        SecondaryScrews = Sec(15),
    };
    static readonly ScopeConfig C14 = C11 with {
        Name = "SCT 14\" f/11 (classic)", Key = "c14",
        D = 355.6, F = 3910, F1 = 711.2, B = 230, SecGap = 18, ObsD = 114, ObsLen = 14, SecD = 104, PriD = 370, HoleD = 80,
        BafID = 64, BafOD = 72, BafZ = 210, BafZ2 = -30, PortD = 64, PortZ = -65, SecPivot = 16, CorrT = 6.0,
        SecondaryScrews = Sec(19),
    };
    static readonly ScopeConfig Edge925 = C925 with {
        Name = "SCT 9.25\" f/10 EdgeHD type", Key = "edge925", Type = SctType.Edge,
        Lens = LensGroup.Edge8 with { Z = -6, T1 = 5.5, Gap = 13, T2 = 4.5, ClearD = 52 }, BafID = 52, PortD = 54,
    };
    static readonly ScopeConfig Edge14 = C14 with {
        Name = "SCT 14\" f/11 EdgeHD type", Key = "edge14", Type = SctType.Edge,
        Lens = LensGroup.Edge8 with { Z = -10, T1 = 7, Gap = 18, T2 = 6, ClearD = 68, Field = 26 }, BafID = 68, PortD = 70,
    };
    static readonly ScopeConfig Acf10 = C11 with {
        Name = "SCT 10\" f/10 aplanatic (ACF type)", Key = "acf10", Type = SctType.Acf,
        D = 254, F = 2500, F1 = 508, B = 180, SecGap = 14, ObsD = 92, ObsLen = 11, SecD = 80, PriD = 266, HoleD = 60,
        BafID = 48, BafOD = 54, BafZ = 160, BafZ2 = -24, PortD = 48, PortZ = -52, SecPivot = 13, CorrT = 4.8,
        SecondaryScrews = Sec(15),
    };
    static readonly ScopeConfig Acf12 = C11 with {
        Name = "SCT 12\" f/10 aplanatic (ACF type)", Key = "acf12", Type = SctType.Acf,
        D = 304.8, F = 3048, F1 = 609.6, B = 200, SecGap = 16, ObsD = 104, ObsLen = 13, SecD = 92, PriD = 318, HoleD = 70,
        BafID = 56, BafOD = 62, BafZ = 185, BafZ2 = -27, PortD = 56, PortZ = -58, SecPivot = 15, CorrT = 5.5,
        SecondaryScrews = Sec(17),
    };
    static readonly ScopeConfig Acf14 = C14 with { Name = "SCT 14\" f/10 aplanatic (ACF type)", Key = "acf14", Type = SctType.Acf, F = 3556, B = 220, ObsD = 120 };

    /// <summary>The plugin presets (JS PRESETS), in the JS order.</summary>
    public static IReadOnlyDictionary<string, ScopeConfig> Presets { get; } = new[] {
        C6, C8, C925, C11, C14, Edge8, Edge925, Edge11, Edge14, Acf8, Acf10, Acf12, Acf14,
    }.ToDictionary(s => s.Key);
    /// <summary>The 8" classic (JS C8).</summary>
    public static ScopeConfig Default => C8;
}

/// <summary>Paraxial two-mirror layout (spherical mirrors) from F, f1, b: magnification M, mirror spacing Sep, secondary
/// to primary focus P, secondary to focus Q, vertex radii R1, R2.</summary>
public sealed record SctLayout(double M, double Sep, double P, double Q, double R1, double R2);

/// <summary>Optical prescription: magnification M, mirror spacing Sep (JS d), P, Q (paraxial layout), vertex radii
/// R1, R2, conics K1, K2, plate coefficients A4, A6 (aspheric inner face, a2 = -2 a4 r_neutral^2), image plane ZImg,
/// lens curvatures (EdgeHD type, else null), inner plate face Zc, front face = aperture stop ZStop, rms spot of the
/// EdgeHD solve (um, weighted; else null).</summary>
public sealed class SctDesign {
    public double M { get; internal set; }
    public double Sep { get; internal set; }
    public double P { get; internal set; }
    public double Q { get; internal set; }
    public double R1 { get; internal set; }
    public double R2 { get; internal set; }
    public double K1 { get; internal set; }
    public double K2 { get; internal set; }
    public double A4 { get; internal set; }
    public double A6 { get; internal set; }
    public double ZImg { get; internal set; }
    public double[] LensCurv { get; internal set; }
    public double Zc { get; internal set; }
    public double ZStop { get; internal set; }
    public double? EdgeRms { get; internal set; }

    internal SctDesign() { }
    /// <summary>A design from its numbers (a saved solve, see <see cref="ScopeConfig.EdgeDesign"/>, or the JS numbers).</summary>
    public SctDesign(double m, double sep, double p, double q, double r1, double r2, double k1, double k2, double a4, double a6,
        double zImg, double[] lensCurv, double zc, double zStop, double? edgeRms = null) {
        M = m; Sep = sep; P = p; Q = q; R1 = r1; R2 = r2; K1 = k1; K2 = k2; A4 = a4; A6 = a6; ZImg = zImg;
        LensCurv = lensCurv == null ? null : (double[])lensCurv.Clone();
        Zc = zc; ZStop = zStop; EdgeRms = edgeRms;
    }

    public SctDesign Clone() {
        var d = (SctDesign)MemberwiseClone();
        d.LensCurv = LensCurv == null ? null : (double[])LensCurv.Clone();
        return d;
    }

    static readonly ConcurrentDictionary<string, Lazy<SctDesign>> Cache = new();

    /// <summary>The design of a scope, solved once per design-relevant data and cached (thread-safe: concurrent
    /// callers of the same design wait for one solve).</summary>
    public static SctDesign For(ScopeConfig sc) {
        var key = CacheKey(sc);
        var lazy = Cache.GetOrAdd(key, _ => new Lazy<SctDesign>(() => Solve(sc), LazyThreadSafetyMode.ExecutionAndPublication));
        try { return lazy.Value; } catch { Cache.TryRemove(new KeyValuePair<string, Lazy<SctDesign>>(key, lazy)); throw; }
    }

    /// <summary>Everything the design solve reads. The JS key has the same entries except ObsD (the plate solve
    /// samples the pupil from the obstruction outwards) and the edge design override.</summary>
    internal static string CacheKey(ScopeConfig sc) {
        var b = new StringBuilder();
        void N(double? v) => b.Append(v.HasValue ? v.Value.ToString("R", CultureInfo.InvariantCulture) : "null").Append(',');
        b.Append(sc.Type).Append(',');
        foreach (var v in new[] { sc.D, sc.F, sc.F1, sc.B, sc.CorrT, sc.CorrN, sc.Neutral, sc.SecGap, sc.ObsD }) N(v);
        N(sc.K2);
        var L = sc.Lens;
        if (L == null) b.Append("nolens,");
        else foreach (var v in new[] { L.Z, L.T1, L.Gap, L.T2, L.N1, L.N2, L.ClearD, L.Field }) N(v);
        var e = sc.EdgeDesign;
        if (e != null) {
            b.Append("edge:");
            foreach (var v in new[] { e.M, e.Sep, e.P, e.Q, e.R1, e.R2, e.K1, e.K2, e.A4, e.A6, e.ZImg, e.Zc, e.ZStop }) N(v);
            N(e.EdgeRms);
            foreach (var v in e.LensCurv ?? Array.Empty<double>()) N(v);
        }
        return b.ToString();
    }

    /// <summary>Paraxial two-mirror layout (spherical mirrors) from F, f1, b.</summary>
    public static SctLayout Layout(ScopeConfig sc) {
        double m = sc.F / sc.F1;
        double d = (sc.F - sc.B) / (m + 1);
        double p = sc.F1 - d, q = d + sc.B;
        return new SctLayout(m, d, p, q, 2 * sc.F1, 2 * q / (m - 1));
    }

    /// <summary>Solves the design (uncached; use <see cref="For"/>). The neutral zone gives the plate a weak positive
    /// power that the secondary magnifies (m^2): mirror spacing and secondary radius are re-solved so that the focal
    /// length is F and the focus lies b behind the primary vertex. The sensor rotation is not part of the optics: the
    /// solve runs with CamRot = 0 (the JS solves in the frame of sc.camRot, see the remark at DesignSolver).</summary>
    public static SctDesign Solve(ScopeConfig sc) {
        if (sc.Type == SctType.Edge && sc.Lens == null) throw new ArgumentException("an edge type scope needs a lens group", nameof(sc));
        sc = sc.CamRot == 0 ? sc : sc with { CamRot = 0 };
        var L = Layout(sc);
        var des = new SctDesign {
            M = L.M, Sep = L.Sep, P = L.P, Q = L.Q, R1 = L.R1, R2 = L.R2,
            K1 = 0, K2 = sc.K2 ?? 0, A4 = 0, A6 = 0, ZImg = -sc.B, LensCurv = null,
        };
        des.Zc = L.Sep + sc.SecGap;
        des.ZStop = des.Zc + sc.CorrT;
        var solver = new DesignSolver(sc, des);
        void Plate() {
            if (sc.Type == SctType.Acf) solver.Solve(new[] { DesignSolver.Par.A4, DesignSolver.Par.A6, DesignSolver.Par.K2, DesignSolver.Par.ZImg }, true);
            else solver.Solve(new[] { DesignSolver.Par.A4, DesignSolver.Par.A6, DesignSolver.Par.ZImg }, false);
        }
        var noLens = sc with { Lens = null };
        double[] Miss(double d, double r2) {
            des.Sep = d; des.R2 = r2; des.Zc = d + sc.SecGap; des.ZStop = des.Zc + sc.CorrT;
            Plate();
            var snap = des.Clone(); snap.LensCurv = null;
            var t = new SCTelescope(noLens, MisalignState.Zero, snap);
            return new[] { t.Efl - sc.F, des.ZImg + sc.B };
        }
        for (int it = 0; it < 8; it++) {
            double d = des.Sep, r2 = des.R2;
            var f0 = Miss(d, r2);
            if (SCTelescope.Hypot(f0[0], f0[1]) < 1e-4) break;
            var fd = Miss(d + 0.01, r2); var fr = Miss(d, r2 + 0.01);
            var J = new[] { (fd[0] - f0[0]) / 0.01, (fr[0] - f0[0]) / 0.01, (fd[1] - f0[1]) / 0.01, (fr[1] - f0[1]) / 0.01 };
            var det = J[0] * J[3] - J[1] * J[2];
            double dd = -(J[3] * f0[0] - J[1] * f0[1]) / det, dr = -(-J[2] * f0[0] + J[0] * f0[1]) / det;
            Miss(d + dd, r2 + dr);
        }
        if (sc.Type == SctType.Edge) {
            if (sc.EdgeDesign != null) des.AssignFrom(sc.EdgeDesign);
            else solver.SolveEdge();
            des.Zc = des.Sep + sc.SecGap; des.ZStop = des.Zc + sc.CorrT;
        }
        return des;
    }

    void AssignFrom(SctDesign e) {
        M = e.M; Sep = e.Sep; P = e.P; Q = e.Q; R1 = e.R1; R2 = e.R2; K1 = e.K1; K2 = e.K2; A4 = e.A4; A6 = e.A6; ZImg = e.ZImg;
        LensCurv = e.LensCurv == null ? null : (double[])e.LensCurv.Clone();
        Zc = e.Zc; ZStop = e.ZStop; EdgeRms = e.EdgeRms;
    }
}

/// <summary>Damped least squares on traced rays for the plate (and the conic / the lenses).
/// Remark on the JS: its residuals are sensor coordinates and its efl is |M[0]| of the plate scale, both in the frame
/// of sc.camRot, so a JS design solved for a rotated camera comes out different (camRot = 30 deg: the solve holds
/// |M[0]| = efl cos 30 at F, d comes out 10.7 mm longer). Its cache key also lacks camRot and obsD, so which design a
/// JS scope gets depends on what was computed first. The port solves with CamRot = 0 and keys on ObsD.</summary>
sealed class DesignSolver {
    internal enum Par { A4, A6, ZImg, K2, C0, C1, C2, C3, D, R2 }
    static readonly double[] Scale = { 1e-9, 1e-14, 1, 0.1, 1e-3, 1e-3, 1e-3, 1e-3, 1, 1 };

    readonly ScopeConfig _sc;
    readonly SctDesign _des;
    public DesignSolver(ScopeConfig sc, SctDesign des) { _sc = sc; _des = des; }

    SCTelescope Tel() => new(_sc, MisalignState.Zero, _des);

    double Get(Par p) => p switch {
        Par.A4 => _des.A4, Par.A6 => _des.A6, Par.ZImg => _des.ZImg, Par.K2 => _des.K2, Par.D => _des.Sep, Par.R2 => _des.R2,
        _ => _des.LensCurv[p - Par.C0],
    };
    void Set(Par p, double v) {
        switch (p) {
            case Par.A4: _des.A4 = v; break;
            case Par.A6: _des.A6 = v; break;
            case Par.ZImg: _des.ZImg = v; break;
            case Par.K2: _des.K2 = v; break;
            case Par.D: _des.Sep = v; break;
            case Par.R2: _des.R2 = v; break;
            default: _des.LensCurv[p - Par.C0] = v; break;
        }
    }

    // transverse errors at the image plane z = zImg: on-axis fan (spherical aberration), coma at a small field angle
    // (ring centroid - chief ray)
    double[] Residuals(bool coma) {
        var t = Tel(); var sc = _sc; double a = sc.D / 2;
        var res = new double[coma ? 16 : 14];
        double eps = sc.ObsD / sc.D;
        var r0 = new[] { 0.0, 0, 1 };
        var o = new double[4];
        for (int i = 0; i < 14; i++) {
            double rho = eps + (1 - eps) * (i + 0.5) / 14;
            Array.Clear(o);
            res[i] = t.TracePupil(rho * a, 0, r0, 0, o) != 0 ? 1 : o[0] * 1e3; // um
        }
        if (coma) {
            double th = 0.25 * Math.PI / 180;
            var u = new[] { 0, Math.Sin(th), Math.Cos(th) };
            var ch = new double[4]; t.TracePupil(0, 0, u, 0, ch);
            int j = 14;
            foreach (var rho in new[] { 1, 0.7 }) {
                double my = 0;
                for (int k = 0; k < 16; k++) {
                    double ph = 2 * Math.PI * k / 16;
                    Array.Clear(o);
                    t.TracePupil(rho * a * Math.Cos(ph), rho * a * Math.Sin(ph), u, 0, o);
                    my += o[1] / 16;
                }
                res[j++] = (my - ch[1]) * 1e3 * 3;
            }
        }
        return res;
    }

    double[][] Jacobian(Par[] names, Func<double[]> residuals) {
        var J = new double[names.Length][];
        for (int j = 0; j < names.Length; j++) {
            var nm = names[j]; double sc = Scale[(int)nm], h = sc * 1e-3, v = Get(nm);
            Set(nm, v + h); var rp = residuals();
            Set(nm, v - h); var rm = residuals();
            Set(nm, v);
            var col = new double[rp.Length];
            for (int i = 0; i < rp.Length; i++) col[i] = (rp[i] - rm[i]) / (2 * h) * sc;
            J[j] = col;
        }
        return J;
    }

    public double Solve(Par[] names, bool coma, int iters = 12) {
        for (int it = 0; it < iters; it++) {
            var r = Residuals(coma);
            var J = Jacobian(names, () => Residuals(coma));
            var dx = LmStep(J, r, 1e-6);
            double ch = 0;
            for (int i = 0; i < names.Length; i++) { Set(names[i], Get(names[i]) + dx[i] * Scale[(int)names[i]]); ch += Math.Abs(dx[i]); }
            if (ch < 1e-7) break;
        }
        var rr = Residuals(coma); double s = 0;
        foreach (var x in rr) s += x * x;
        return Math.Sqrt(s / rr.Length);
    }

    // EdgeHD type: plate (a4, a6), four lens curvatures, mirror spacing d and secondary radius R2 for the smallest spots
    // on a flat sensor over the design field, with the focal length held at F and the focus at b behind the primary
    // vertex (the lens group has power, so the mirrors differ from the classic layout)
    static readonly double[] EdgeFields = { 0, 0.35, 0.6, 0.8, 1.0 };
    const int EdgeRays = 40;

    double[] EdgeResiduals() {
        var des = _des; var sc = _sc;
        des.Zc = des.Sep + sc.SecGap; des.ZStop = des.Zc + sc.CorrT;
        var t = Tel(); double a = sc.D / 2;
        double eps = sc.ObsD / sc.D;
        double Fn = sc.F, hmax = sc.Lens.Field;
        var res = new double[1 + des.LensCurv.Length + EdgeFields.Length * EdgeRays * 2];
        int n = 0;
        res[n++] = (t.Efl - sc.F) * 20;
        foreach (var c in des.LensCurv) res[n++] = Math.Max(0, Math.Abs(c) - 1.0 / 25) * 1e4;
        var rhos = new[] { eps + 0.05, 0.55, 0.75, 0.9, 1.0 };
        var pu = new double[EdgeRays]; var pv = new double[EdgeRays]; var ok = new bool[EdgeRays];
        var o = new double[4];
        foreach (var f in EdgeFields) {
            double th = f * hmax / Fn;
            var u = new[] { 0, Math.Sin(th), Math.Cos(th) };
            int m = 0;
            foreach (var rho in rhos) for (int k = 0; k < 8; k++, m++) {
                double ph = 2 * Math.PI * (k + 0.5) / 8;
                Array.Clear(o);
                ok[m] = t.TracePupil(rho * a * Math.Cos(ph), rho * a * Math.Sin(ph), u, 0, o) == 0;
                pu[m] = o[0]; pv[m] = o[1];
            }
            double sx = 0, sy = 0; int cnt = 0;
            for (int i = 0; i < EdgeRays; i++) if (ok[i]) { sx += pu[i]; cnt++; }
            for (int i = 0; i < EdgeRays; i++) if (ok[i]) sy += pv[i];
            double mx = sx / cnt, my = sy / cnt;
            double w = f == 0 ? 2 : 1;
            for (int i = 0; i < EdgeRays; i++) {
                if (!ok[i]) { res[n++] = 5; res[n++] = 5; continue; }
                res[n++] = (pu[i] - mx) * 1e3 * w; res[n++] = (pv[i] - my) * 1e3 * w;
            }
        }
        return res;
    }

    public void SolveEdge() {
        var des = _des; var sc = _sc;
        // start from the classic layout (plate solved), lens group weak and negative; several starts
        des.ZImg = -sc.B;
        double bA4 = des.A4, bA6 = des.A6, bD = des.Sep, bR2 = des.R2;
        var starts = new[] {
            new[] { 1 / 120.0, -1 / 300.0, -1 / 60.0, -1 / 400.0 }, new[] { 1 / 200.0, 1 / 200.0, -1 / 80.0, 1 / 500.0 },
            new[] { -1 / 100.0, -1 / 60.0, -1 / 300.0, 1 / 100.0 }, new[] { 1 / 60.0, 1 / 300.0, -1 / 50.0, -1 / 150.0 }, new[] { 0.0, 0, 0, 0 },
        };
        var names = new[] { Par.A4, Par.A6, Par.C0, Par.C1, Par.C2, Par.C3, Par.D, Par.R2 };
        double bestRms = double.NaN, a4 = 0, a6 = 0, d = 0, r2 = 0; double[] curv = null;
        foreach (var s in starts) {
            des.A4 = bA4; des.A6 = bA6; des.Sep = bD; des.R2 = bR2; des.LensCurv = (double[])s.Clone();
            var rms = Lm(names, 80);
            if (double.IsFinite(rms) && (curv == null || rms < bestRms)) {
                bestRms = rms; a4 = des.A4; a6 = des.A6; d = des.Sep; r2 = des.R2; curv = (double[])des.LensCurv.Clone();
            }
        }
        if (curv == null) throw new InvalidOperationException($"EdgeHD design of {sc.Key}: no start converged");
        des.A4 = a4; des.A6 = a6; des.Sep = d; des.R2 = r2; des.LensCurv = curv;
        des.EdgeRms = bestRms;
    }

    double Lm(Par[] names, int iters) {
        double Cost() {
            var r = EdgeResiduals(); double s = 0;
            foreach (var x in r) s += double.IsFinite(x) ? x * x : 1e12;
            return s;
        }
        double lam = 1e-2, c = Cost();
        var old = new double[names.Length];
        for (int it = 0; it < iters; it++) {
            var r = EdgeResiduals();
            var J = Jacobian(names, EdgeResiduals);
            bool improved = false;
            for (int tries = 0; tries < 8; tries++) {
                var dx = LmStep(J, r, lam);
                for (int i = 0; i < names.Length; i++) old[i] = Get(names[i]);
                for (int i = 0; i < names.Length; i++) Set(names[i], old[i] + dx[i] * Scale[(int)names[i]]);
                var c2 = Cost();
                if (c2 < c) { c = c2; lam = Math.Max(1e-8, lam / 3); improved = true; break; }
                for (int i = 0; i < names.Length; i++) Set(names[i], old[i]);
                lam *= 4;
            }
            if (!improved) break;
        }
        var rr = EdgeResiduals();
        return Math.Sqrt(c / rr.Length);
    }

    // Levenberg–Marquardt step: J given as columns (J[j][i] = dr_i/dp_j)
    static double[] LmStep(double[][] J, double[] r, double lam) {
        int n = J.Length;
        var A = new double[n][]; var b = new double[n];
        for (int i = 0; i < n; i++) {
            A[i] = new double[n];
            for (int k = 0; k < r.Length; k++) b[i] -= J[i][k] * r[k];
        }
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) {
            double s = 0;
            for (int k = 0; k < r.Length; k++) s += J[i][k] * J[j][k];
            A[i][j] = s;
        }
        for (int i = 0; i < n; i++) A[i][i] *= 1 + lam;
        return LinAlg.Solve(A, b);
    }
}

public sealed record MisalignState {
    /// <summary>Secondary rotation about x / y (rad), about its pivot (collimation screws).</summary>
    public double STiltX { get; init; }
    public double STiltY { get; init; }
    /// <summary>Secondary decentre on the plate (mm).</summary>
    public double SDecX { get; init; }
    public double SDecY { get; init; }
    /// <summary>Primary rotation about x / y (rad), about its pivot (mirror flop / shift).</summary>
    public double PTiltX { get; init; }
    public double PTiltY { get; init; }
    /// <summary>Primary decentre (mm).</summary>
    public double PDecX { get; init; }
    public double PDecY { get; init; }
    /// <summary>Primary axial position (mm, + = towards the secondary): focusing.</summary>
    public double PZ { get; init; }
    /// <summary>Corrector plate decentre (mm), carries the secondary and its holder.</summary>
    public double CDecX { get; init; }
    public double CDecY { get; init; }
    /// <summary>Corrector plate tilt (rad), about the plate centre.</summary>
    public double CTiltX { get; init; }
    public double CTiltY { get; init; }
    /// <summary>Corrector lens group decentre (mm).</summary>
    public double LDecX { get; init; }
    public double LDecY { get; init; }
    /// <summary>Corrector lens group tilt (rad), about its first vertex.</summary>
    public double LTiltX { get; init; }
    public double LTiltY { get; init; }
    /// <summary>Camera tilt (rad), about the sensor centre.</summary>
    public double CamTiltX { get; init; }
    public double CamTiltY { get; init; }
    /// <summary>Sensor decentre (mm).</summary>
    public double CamDecX { get; init; }
    public double CamDecY { get; init; }
    /// <summary>Sensor displacement from the design focus (mm), + = extrafocal.</summary>
    public double Focus { get; init; }

    public static MisalignState Zero { get; } = new();
    /// <summary>The JS key names (ZERO_STATE), in its order.</summary>
    public static IReadOnlyList<string> Keys { get; } = new[] {
        "sTiltX", "sTiltY", "sDecX", "sDecY", "pTiltX", "pTiltY", "pDecX", "pDecY", "pZ", "cDecX", "cDecY", "cTiltX", "cTiltY",
        "lDecX", "lDecY", "lTiltX", "lTiltY", "camTiltX", "camTiltY", "camDecX", "camDecY", "focus",
    };
    /// <summary>Every entry is 0 (as the JS refSystem tests it: NaN is not 0, -0 is).</summary>
    public bool IsZero =>
        STiltX == 0 && STiltY == 0 && SDecX == 0 && SDecY == 0 && PTiltX == 0 && PTiltY == 0 && PDecX == 0 && PDecY == 0 && PZ == 0 &&
        CDecX == 0 && CDecY == 0 && CTiltX == 0 && CTiltY == 0 && LDecX == 0 && LDecY == 0 && LTiltX == 0 && LTiltY == 0 &&
        CamTiltX == 0 && CamTiltY == 0 && CamDecX == 0 && CamDecY == 0 && Focus == 0;

    public double Get(string jsName) => jsName switch {
        "sTiltX" => STiltX, "sTiltY" => STiltY, "sDecX" => SDecX, "sDecY" => SDecY,
        "pTiltX" => PTiltX, "pTiltY" => PTiltY, "pDecX" => PDecX, "pDecY" => PDecY, "pZ" => PZ,
        "cDecX" => CDecX, "cDecY" => CDecY, "cTiltX" => CTiltX, "cTiltY" => CTiltY,
        "lDecX" => LDecX, "lDecY" => LDecY, "lTiltX" => LTiltX, "lTiltY" => LTiltY,
        "camTiltX" => CamTiltX, "camTiltY" => CamTiltY, "camDecX" => CamDecX, "camDecY" => CamDecY, "focus" => Focus,
        _ => throw new ArgumentException($"unknown state key {jsName}", nameof(jsName)),
    };
    public MisalignState With(string jsName, double v) => jsName switch {
        "sTiltX" => this with { STiltX = v }, "sTiltY" => this with { STiltY = v }, "sDecX" => this with { SDecX = v }, "sDecY" => this with { SDecY = v },
        "pTiltX" => this with { PTiltX = v }, "pTiltY" => this with { PTiltY = v }, "pDecX" => this with { PDecX = v }, "pDecY" => this with { PDecY = v },
        "pZ" => this with { PZ = v },
        "cDecX" => this with { CDecX = v }, "cDecY" => this with { CDecY = v }, "cTiltX" => this with { CTiltX = v }, "cTiltY" => this with { CTiltY = v },
        "lDecX" => this with { LDecX = v }, "lDecY" => this with { LDecY = v }, "lTiltX" => this with { LTiltX = v }, "lTiltY" => this with { LTiltY = v },
        "camTiltX" => this with { CamTiltX = v }, "camTiltY" => this with { CamTiltY = v }, "camDecX" => this with { CamDecX = v }, "camDecY" => this with { CamDecY = v },
        "focus" => this with { Focus = v },
        _ => throw new ArgumentException($"unknown state key {jsName}", nameof(jsName)),
    };
}

/// <summary>Pupil sample points (entrance pupil plane, mm); R, R0 = outer and inner radius of a MakePupil.</summary>
public sealed record Pupil(double[] X, double[] Y) {
    public int N => X.Length;
    public double R { get; init; }
    public double R0 { get; init; }
}

/// <summary>Traced star: sensor hits U, V (mm), slopes SU, SV, which rays arrived, chief ray position.</summary>
public sealed record StarTrace(double[] U, double[] V, double[] SU, double[] SV, bool[] Ok, double[] Chief) {
    public int N => U.Length;
}

/// <summary>Plate scale of the aligned system: mm per rad of star direction (2x2 row major) and its inverse.</summary>
public sealed record PlateScaleInfo(double[] M, double[] Minv);

/// <summary>Best-focus surface over the sensor: focus(q) = Piston + Tilt . q + Curv |q|^2 (mm).</summary>
public sealed record FocalSurfaceFit(double Piston, double[] Tilt, double Curv);

/// <summary>Astigmatism field A(q) = alpha q^2 + beta q + gamma (complex as [re, im], q = u + iv, A = rim harmonic
/// a2 + i b2, mm); centre = -beta / (2 alpha).</summary>
public sealed record AstigField(double[] Alpha, double[] Beta, double[] Gamma, double[] Centre);

/// <summary>Geometric donut on one focus side: rim centre, radius, m = 2 rim harmonic, hole offset, hole radius (sensor mm).</summary>
public sealed record GeoSide(double[] C, double R, double[] E2, double[] Hole, double HoleR);
public sealed record GeoDonut(GeoSide Extra, GeoSide Intra);

/// <summary>Ground-truth observables of the (misaligned) system in the sensor frame, measured as the image analysis
/// does (sigma-even / sigma-odd parts of the donut geometry at +-dz):
/// Coma = field-constant coma (sigma-even hole offset at the sensor centre, mm); K, C0 = sigma-even hole field
/// h = K q + C0 (K 2x2 row major), KIso = its isotropic part (radial coma of a classic SCT, ~0 for an aplanat),
/// ComaFree = -C0 / KIso (mm, NaN if |KIso| &lt;= 1e-9); Astig = sigma-odd m = 2 rim harmonic field; T = focal-plane tilt
/// (rad), Focus0 = best-focus piston (mm), Curv = field curvature (1/mm); G, G0 = shadow parallax (sigma-odd hole offset
/// per unit R/a) = G q + G0, H = -G^-1 G0 (mm, NaN if |det G| &lt;= 1e-12); Chief = image of the axial star.</summary>
public sealed record Truth(double[] Coma, double[] C0, double[] K, double KIso, double[] ComaFree, AstigField Astig, double[] T,
    double Focus0, double Curv, double[] H, double[] G, double[] G0, double[] Chief) {
    public double Alpha => Astig.Alpha[0];
    public double[] Beta => Astig.Beta;
    public double[] Gamma => Astig.Gamma;
    public double[] Centre => Astig.Centre;
}

/// <summary>A ray: position and direction (JS: ray = [px, py, pz, dx, dy, dz]).</summary>
public struct Ray {
    public double X, Y, Z, Dx, Dy, Dz;
    public Ray(double x, double y, double z, double dx, double dy, double dz) { X = x; Y = y; Z = z; Dx = dx; Dy = dy; Dz = dz; }
}

/// <summary>Rigid pose: local (design) coordinates -> world: p_w = R p + t. Built from rotations about pivots plus
/// decentres, applied in order (innermost first).</summary>
public sealed class Pose {
    /// <summary>Rotation (3x3 row major) and translation.</summary>
    public double[] R { get; }
    public double[] T { get; }
    // the same numbers as fields: the ray tracer's inner loop (no array bounds checks, fast in Debug builds too)
    readonly double _r0, _r1, _r2, _r3, _r4, _r5, _r6, _r7, _r8, _t0, _t1, _t2;

    public Pose(double[] r = null, double[] t = null) {
        R = r ?? new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }; T = t ?? new double[3];
        _r0 = R[0]; _r1 = R[1]; _r2 = R[2]; _r3 = R[3]; _r4 = R[4]; _r5 = R[5]; _r6 = R[6]; _r7 = R[7]; _r8 = R[8];
        _t0 = T[0]; _t1 = T[1]; _t2 = T[2];
    }

    /// <summary>R = Ry(ay) * Rx(ax), row major.</summary>
    public static double[] RotYX(double ax, double ay) {
        double cx = Math.Cos(ax), sx = Math.Sin(ax), cy = Math.Cos(ay), sy = Math.Sin(ay);
        return new[] { cy, sy * sx, sy * cx, 0, cx, -sx, -sy, cy * sx, cy * cx };
    }
    public static double[] Mul(double[] r, double[] v) => new[] { r[0] * v[0] + r[1] * v[1] + r[2] * v[2], r[3] * v[0] + r[4] * v[1] + r[5] * v[2], r[6] * v[0] + r[7] * v[1] + r[8] * v[2] };
    static double[] MMul(double[] a, double[] b) {
        var c = new double[9];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) c[3 * i + j] = a[3 * i] * b[j] + a[3 * i + 1] * b[3 + j] + a[3 * i + 2] * b[6 + j];
        return c;
    }

    /// <summary>Rotation (ax about x, then ay about y) about pivot P, then shift by dec: p -> R(p - P) + P + dec.</summary>
    public static Pose About(double ax, double ay, double[] p, double[] dec = null) {
        dec ??= new double[3];
        var r = RotYX(ax, ay); var rp = Mul(r, p);
        return new Pose(r, new[] { p[0] - rp[0] + dec[0], p[1] - rp[1] + dec[1], p[2] - rp[2] + dec[2] });
    }
    /// <summary>This applied after <paramref name="inner"/>.</summary>
    public Pose After(Pose inner) {
        var rt = Mul(R, inner.T);
        return new Pose(MMul(R, inner.R), new[] { rt[0] + T[0], rt[1] + T[1], rt[2] + T[2] });
    }
    /// <summary>World ray (in place) -> local.</summary>
    public void ToLocal(ref Ray ray) {
        double x = ray.X - _t0, y = ray.Y - _t1, z = ray.Z - _t2, dx = ray.Dx, dy = ray.Dy, dz = ray.Dz;
        ray.X = _r0 * x + _r3 * y + _r6 * z; ray.Y = _r1 * x + _r4 * y + _r7 * z; ray.Z = _r2 * x + _r5 * y + _r8 * z;
        ray.Dx = _r0 * dx + _r3 * dy + _r6 * dz; ray.Dy = _r1 * dx + _r4 * dy + _r7 * dz; ray.Dz = _r2 * dx + _r5 * dy + _r8 * dz;
    }
    /// <summary>Local ray (in place) -> world.</summary>
    public void ToWorld(ref Ray ray) {
        double x = ray.X, y = ray.Y, z = ray.Z, dx = ray.Dx, dy = ray.Dy, dz = ray.Dz;
        ray.X = _r0 * x + _r1 * y + _r2 * z + _t0; ray.Y = _r3 * x + _r4 * y + _r5 * z + _t1; ray.Z = _r6 * x + _r7 * y + _r8 * z + _t2;
        ray.Dx = _r0 * dx + _r1 * dy + _r2 * dz; ray.Dy = _r3 * dx + _r4 * dy + _r5 * dz; ray.Dz = _r6 * dx + _r7 * dy + _r8 * dz;
    }
    public double[] Point(double[] p) { var q = Mul(R, p); return new[] { q[0] + T[0], q[1] + T[1], q[2] + T[2] }; }
}

public sealed class SCTelescope {
    public ScopeConfig Sc { get; }
    public MisalignState St { get; }
    public SctDesign Design { get; }

    /// <summary>Even asphere: vertex z0 (local frame), curvature c, conic K, a2, a4, a6; for a lens surface the indices
    /// before and behind it (going -z).</summary>
    sealed class Surface {
        public readonly double Z0, C, K, A2, A4, A6, N1, N2;
        public readonly bool Asph;
        public Surface(double z0 = 0, double c = 0, double k = 0, double a2 = 0, double a4 = 0, double a6 = 0, double n1 = 1, double n2 = 1) {
            Z0 = z0; C = c; K = k; A2 = a2; A4 = a4; A6 = a6; N1 = n1; N2 = n2;
            Asph = Truthy(a2) || Truthy(a4) || Truthy(a6);
        }
    }

    Pose _pC, _pS, _pP, _pL;
    Surface _plate0, _plate1, _sec, _prim;
    Surface[] _lens;
    double[] _cP, _cN, _cU, _cV;
    // the scope data the tracer needs, read once (the squares as the JS computes them: (D / 2) ** 2 = (D / 2) * (D / 2))
    double _zStop, _corrN, _stop2, _obs2, _holderZ0, _holderZ1, _bafZ, _bafZ2, _bafOD2, _bafID2, _pri2, _hole2, _sec2, _lens2, _portZ, _port2;
    SCTelescope _ref;
    PlateScaleInfo _ps;

    public SCTelescope(ScopeConfig sc, MisalignState st = null) : this(sc, st, null) { }

    /// <summary>With an explicit design (null: the cached design of <paramref name="sc"/>).</summary>
    public SCTelescope(ScopeConfig sc, MisalignState st, SctDesign design) {
        Sc = sc ?? ScopeConfig.Default;
        St = st ?? MisalignState.Zero;
        Design = design ?? Sc.Design;
        Prepare();
    }

    /// <summary>The same tube and design in another state (JS clone: <c>With(St with { ... })</c>).</summary>
    public SCTelescope With(MisalignState st) => new(Sc, st, Design);

    public double PixMM => Sc.Pixel * Sc.Bin * 1e-3;
    public int Width => Sc.Nx / Sc.Bin;
    public int Height => Sc.Ny / Sc.Bin;
    /// <summary>Linear central obstruction (secondary holder / aperture).</summary>
    public double Obstruction => Sc.ObsD / Sc.D;
    /// <summary>For the renderer (RC naming).</summary>
    public double SecBaffleD => Sc.ObsD;
    /// <summary>Corrector pose (plate, holder, secondary mount) and the holder's end planes in the corrector frame.</summary>
    public Pose CorrectorPose => _pC;
    public double[] HolderZ { get; private set; }

    static bool Truthy(double x) => x != 0 && !double.IsNaN(x);

    /// <summary>Math.hypot as V8 computes it (normalised by the largest value, Kahan sum), to match the JS bits.</summary>
    public static double Hypot(double a, double b) => Hypot3(a, b, 0, 2);
    public static double Hypot(double a, double b, double c) => Hypot3(a, b, c, 3);
    static double Hypot3(double a, double b, double c, int n) {
        bool nan = double.IsNaN(a) || double.IsNaN(b) || (n == 3 && double.IsNaN(c));
        a = double.IsNaN(a) ? 0 : Math.Abs(a); b = double.IsNaN(b) ? 0 : Math.Abs(b); c = n < 3 || double.IsNaN(c) ? 0 : Math.Abs(c);
        double max = Math.Max(a, Math.Max(b, c));
        if (max == double.PositiveInfinity) return double.PositiveInfinity;
        if (nan) return double.NaN;
        if (max == 0) return 0;
        double sum = 0, comp = 0;
        Kahan(a / max, ref sum, ref comp);
        Kahan(b / max, ref sum, ref comp);
        if (n == 3) Kahan(c / max, ref sum, ref comp);
        return Math.Sqrt(sum) * max;
    }
    static void Kahan(double x, ref double sum, ref double comp) {
        double summand = x * x - comp, prelim = sum + summand;
        comp = prelim - sum - summand;
        sum = prelim;
    }
    public static double[] Norm(double[] a) { var l = Hypot(a[0], a[1], a[2]); return new[] { a[0] / l, a[1] / l, a[2] / l }; }

    void Prepare() {
        var sc = Sc; var st = St; var des = Design;
        // corrector (plate, holder, secondary mount): about the centre of the plate
        double zcm = des.Zc + sc.CorrT / 2;
        _pC = Pose.About(st.CTiltX, st.CTiltY, new[] { 0, 0, zcm }, new[] { st.CDecX, st.CDecY, 0 });
        double rn = sc.Neutral * sc.D / 2;
        _plate0 = new Surface(z0: des.ZStop);
        _plate1 = new Surface(z0: des.Zc, a2: -2 * des.A4 * (rn * rn), a4: des.A4, a6: des.A6);
        // holder (obstruction): disc from the plate front up by obsLen, in the corrector frame
        HolderZ = new[] { des.ZStop, des.ZStop + sc.ObsLen };
        // secondary: own tilt about its pivot and decentre, carried by the corrector
        var pS = Pose.About(st.STiltX, st.STiltY, new[] { 0, 0, des.Sep + sc.SecPivot }, new[] { st.SDecX, st.SDecY, 0 });
        _pS = _pC.After(pS);
        _sec = new Surface(z0: des.Sep, c: 1 / des.R2, k: des.K2);
        // primary: axial focus position, tilt about its pivot, decentre
        _pP = Pose.About(st.PTiltX, st.PTiltY, new[] { 0, 0, -sc.PriPivot }, new[] { st.PDecX, st.PDecY, st.PZ });
        _prim = new Surface(z0: 0, c: 1 / des.R1, k: des.K1);
        // corrector lenses, fixed to the baffle tube; going -z: air -> n1 -> air -> n2 -> air
        if (sc.Lens != null && des.LensCurv != null) {
            var L = sc.Lens; double z1 = L.Z, z2 = z1 - L.T1, z3 = z2 - L.Gap, z4 = z3 - L.T2;
            _pL = Pose.About(st.LTiltX, st.LTiltY, new[] { 0, 0, z1 }, new[] { st.LDecX, st.LDecY, 0 });
            _lens = new[] {
                new Surface(z0: z1, c: des.LensCurv[0], n1: 1, n2: L.N1),
                new Surface(z0: z2, c: des.LensCurv[1], n1: L.N1, n2: 1),
                new Surface(z0: z3, c: des.LensCurv[2], n1: 1, n2: L.N2),
                new Surface(z0: z4, c: des.LensCurv[3], n1: L.N2, n2: 1),
            };
            double rl = L.ClearD / 2; _lens2 = rl * rl;
        } else _lens = null;
        // camera
        var rc = Pose.RotYX(st.CamTiltX, st.CamTiltY);
        double r = sc.CamRot * Math.PI / 180, cr = Math.Cos(r), sr = Math.Sin(r);
        _cP = new[] { st.CamDecX, st.CamDecY, des.ZImg - st.Focus };
        _cN = Pose.Mul(rc, new[] { 0.0, 0, -1 });
        _cU = Pose.Mul(rc, new[] { cr, sr, 0 });
        _cV = Pose.Mul(rc, new[] { -sr, cr, 0 });
        // apertures
        static double Sq(double diameter) { double h = diameter / 2; return h * h; }
        _zStop = des.ZStop; _corrN = sc.CorrN;
        _stop2 = Sq(sc.D) * (1 + 1e-9);
        _obs2 = Sq(sc.ObsD); _holderZ0 = HolderZ[0]; _holderZ1 = HolderZ[1];
        _bafZ = sc.BafZ; _bafZ2 = sc.BafZ2; _bafOD2 = Sq(sc.BafOD); _bafID2 = Sq(sc.BafID);
        _pri2 = Sq(sc.PriD); _hole2 = Sq(sc.HoleD); _sec2 = Sq(sc.SecD);
        _portZ = sc.PortZ; _port2 = Sq(sc.PortD);
    }

    // ---------- surfaces ----------
    static void SagD(Surface s, double s2, out double z, out double dz) {
        z = 0; dz = 0;
        if (Truthy(s.C)) {
            double k = 1 + (Truthy(s.K) ? s.K : 0), w = Math.Sqrt(1 - k * s.C * s.C * s2);
            z = s.C * s2 / (1 + w); dz = s.C / (2 * w);
        }
        if (s.Asph) {
            z += s.A2 * s2 + s.A4 * s2 * s2 + s.A6 * s2 * s2 * s2;
            dz += s.A2 + 2 * s.A4 * s2 + 3 * s.A6 * s2 * s2;
        }
    }

    /// <summary>Intersect the (local-frame) ray with S, move it to the hit point and return the unit normal (pointing to
    /// +z), or false. The vertex branch (smallest |z|) of the conic is taken, the asphere refined by Newton.</summary>
    static bool HitSurface(Surface s, ref Ray ray, out double nxo, out double nyo, out double nzo) {
        nxo = nyo = nzo = 0;
        double ox = ray.X, oy = ray.Y, oz = ray.Z - s.Z0, dx = ray.Dx, dy = ray.Dy, dz = ray.Dz;
        double c = s.C, k = 1 + s.K;
        double t;
        double A = c * (dx * dx + dy * dy + k * dz * dz);
        double B = 2 * (c * (ox * dx + oy * dy + k * oz * dz) - dz);
        double C = c * (ox * ox + oy * oy + k * oz * oz) - 2 * oz;
        if (Math.Abs(A) < 1e-14) t = -C / B;
        else {
            double disc = B * B - 4 * A * C;
            if (disc < 0) return false;
            double sq = Math.Sqrt(disc);
            double q = -0.5 * (B + (B >= 0 ? sq : -sq));
            double t1 = q / A, t2 = C / q;
            double z1 = oz + t1 * dz, z2 = oz + t2 * dz;
            bool ok1 = t1 > 1e-9, ok2 = t2 > 1e-9;
            if (ok1 && ok2) t = Math.Abs(z1) < Math.Abs(z2) ? t1 : t2;
            else if (ok1) t = t1; else if (ok2) t = t2; else return false;
        }
        if (s.Asph) {
            for (int it = 0; it < 12; it++) {
                double xi = ox + t * dx, yi = oy + t * dy, zi = oz + t * dz;
                SagD(s, xi * xi + yi * yi, out var sg, out var sdi);
                double g = zi - sg, gp = dz - sdi * 2 * (xi * dx + yi * dy);
                double dt = g / gp;
                t -= dt;
                if (Math.Abs(dt) < 1e-12) break;
            }
        }
        if (!(t > 1e-9) || !double.IsFinite(t)) return false;
        double x = ox + t * dx, y = oy + t * dy, z = oz + t * dz;
        SagD(s, x * x + y * y, out _, out var sd);
        double nx = -2 * x * sd, ny = -2 * y * sd, nz = 1;
        double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        nxo = nx / l; nyo = ny / l; nzo = nz / l;
        ray.X = x; ray.Y = y; ray.Z = z + s.Z0;
        return true;
    }

    static void Reflect(ref Ray ray, double nx, double ny, double nz) {
        double dd = ray.Dx * nx + ray.Dy * ny + ray.Dz * nz;
        ray.Dx -= 2 * dd * nx; ray.Dy -= 2 * dd * ny; ray.Dz -= 2 * dd * nz;
    }

    static bool Refract(ref Ray ray, double cx, double cy, double cz, double n1, double n2) {
        double ci = -(ray.Dx * cx + ray.Dy * cy + ray.Dz * cz);
        if (ci < 0) { cx = -cx; cy = -cy; cz = -cz; ci = -ci; }
        double eta = n1 / n2, k = 1 - eta * eta * (1 - ci * ci);
        if (k < 0) return false;
        double f = eta * ci - Math.Sqrt(k);
        ray.Dx = eta * ray.Dx + f * cx; ray.Dy = eta * ray.Dy + f * cy; ray.Dz = eta * ray.Dz + f * cz;
        return true;
    }

    /// <summary>Ray at plane z = zp (local frame): r^2 from the axis.</summary>
    static double R2AtPlane(in Ray ray, double zp) {
        double t = (zp - ray.Z) / ray.Dz;
        double x = ray.X + t * ray.Dx, y = ray.Y + t * ray.Dy;
        return x * x + y * y;
    }

    // ---------- tracing ----------
    /// <summary>Trace one ray. p = start point (above the telescope), d = unit direction (travelling down).
    /// flags: 1 = apply obstruction (holder, outside of the baffle tube, primary hole), 2 = apply vignetting (aperture
    /// stop, mirror edges, baffle tube inside, lenses, rear port). out4: [u, v, du/dn, dv/dn] on the sensor (mm, in-plane
    /// slopes), written only for code 0. Returns 0 ok, else where the ray was lost: 1 obstruction, 2 primary,
    /// 3 secondary, 4 baffle/port, 5 stop/plate/lens. Thread-safe.</summary>
    public int TraceFrom(double[] p, double[] d, int flags, double[] out4) {
        var ray = new Ray(p[0], p[1], p[2], d[0], d[1], d[2]);
        return Trace(ref ray, flags, out4);
    }

    /// <summary>Ray from a star in direction u (unit vector to the star) that would cross the entrance pupil plane (front
    /// face of the plate, z = zStop) at (px, py) if it were not deflected.</summary>
    public int TracePupil(double px, double py, double[] u, int flags, double[] out4) {
        double L = 300 / u[2], z0 = _zStop;
        var ray = new Ray(px + u[0] * L, py + u[1] * L, z0 + u[2] * L, -u[0], -u[1], -u[2]);
        return Trace(ref ray, flags, out4);
    }

    /// <summary>Trace a ray in place (see <see cref="TraceFrom"/>); out4 may be null.</summary>
    public int Trace(ref Ray ray, int flags, double[] out4) {
        bool obstruct = (flags & 1) != 0, vignette = (flags & 2) != 0;
        double nx, ny, nz;
        // aperture stop: front cell, fixed to the tube
        if (vignette && R2AtPlane(ray, _zStop) > _stop2) return 5;
        // --- corrector frame: holder, plate ---
        _pC.ToLocal(ref ray);
        if (obstruct && (R2AtPlane(ray, _holderZ0) < _obs2 || R2AtPlane(ray, _holderZ1) < _obs2)) return 1;
        if (!HitSurface(_plate0, ref ray, out nx, out ny, out nz) || !Refract(ref ray, nx, ny, nz, 1, _corrN)) return 5;
        if (!HitSurface(_plate1, ref ray, out nx, out ny, out nz) || !Refract(ref ray, nx, ny, nz, _corrN, 1)) return 5;
        _pC.ToWorld(ref ray);
        // baffle tube from the outside (incoming light)
        if (obstruct && R2AtPlane(ray, _bafZ) < _bafOD2) return 1;
        // --- primary ---
        _pP.ToLocal(ref ray);
        if (!HitSurface(_prim, ref ray, out nx, out ny, out nz)) return 2;
        {
            double r2 = ray.X * ray.X + ray.Y * ray.Y;
            if (vignette && r2 > _pri2) return 2;
            if (obstruct && r2 < _hole2) return 1;
        }
        Reflect(ref ray, nx, ny, nz);
        _pP.ToWorld(ref ray);
        // --- secondary ---
        _pS.ToLocal(ref ray);
        if (!HitSurface(_sec, ref ray, out nx, out ny, out nz)) return 3;
        if (vignette && ray.X * ray.X + ray.Y * ray.Y > _sec2) return 3;
        Reflect(ref ray, nx, ny, nz);
        _pS.ToWorld(ref ray);
        if (!(ray.Dz < 0)) return 3;
        // --- baffle tube (inside) ---
        if (vignette && (R2AtPlane(ray, _bafZ) > _bafID2 || R2AtPlane(ray, _bafZ2) > _bafID2)) return 4;
        // --- corrector lenses ---
        if (_lens != null) {
            _pL.ToLocal(ref ray);
            for (int i = 0; i < _lens.Length; i++) {
                var L = _lens[i];
                if (!HitSurface(L, ref ray, out nx, out ny, out nz)) return 5;
                if (vignette && ray.X * ray.X + ray.Y * ray.Y > _lens2) return 5;
                if (!Refract(ref ray, nx, ny, nz, L.N1, L.N2)) return 5;
            }
            _pL.ToWorld(ref ray);
        }
        // --- rear port ---
        if (vignette && R2AtPlane(ray, _portZ) > _port2) return 4;
        // --- sensor ---
        if (out4 == null) return 0;
        var cn = _cN; var cp = _cP; var cu = _cU; var cv = _cV;
        double dn = ray.Dx * cn[0] + ray.Dy * cn[1] + ray.Dz * cn[2];
        double t2 = ((cp[0] - ray.X) * cn[0] + (cp[1] - ray.Y) * cn[1] + (cp[2] - ray.Z) * cn[2]) / dn;
        double hx = ray.X + t2 * ray.Dx - cp[0], hy = ray.Y + t2 * ray.Dy - cp[1], hz = ray.Z + t2 * ray.Dz - cp[2];
        out4[0] = hx * cu[0] + hy * cu[1] + hz * cu[2];
        out4[1] = hx * cv[0] + hy * cv[1] + hz * cv[2];
        double du = ray.Dx * cu[0] + ray.Dy * cu[1] + ray.Dz * cu[2];
        double dv = ray.Dx * cv[0] + ray.Dy * cv[1] + ray.Dz * cv[2];
        out4[2] = du / dn; out4[3] = dv / dn;
        return 0;
    }

    public double[] ImageOf(double[] u) {
        var o = new double[4];
        TracePupil(0, 0, u, 0, o);
        return new[] { o[0], o[1] };
    }

    /// <summary>The aligned system with the same tube and design (this, if aligned).</summary>
    public SCTelescope RefSystem() => _ref ??= St.IsZero ? this : new SCTelescope(Sc, MisalignState.Zero, Design);

    /// <summary>Plate scale of the aligned system (cached).</summary>
    public PlateScaleInfo PlateScale() {
        if (_ps != null) return _ps;
        var rf = RefSystem();
        const double h = 1e-4;
        var q0 = rf.ImageOf(new[] { 0.0, 0, 1 });
        var qx = rf.ImageOf(Norm(new[] { h, 0, 1 }));
        var qy = rf.ImageOf(Norm(new[] { 0, h, 1 }));
        var m = new[] { (qx[0] - q0[0]) / h, (qy[0] - q0[0]) / h, (qx[1] - q0[1]) / h, (qy[1] - q0[1]) / h };
        var det = m[0] * m[3] - m[1] * m[2];
        return _ps = new PlateScaleInfo(m, new[] { m[3] / det, -m[1] / det, -m[2] / det, m[0] / det });
    }

    /// <summary>Effective focal length of the aligned design (mm), as the JS computes it: |M[0]| of the plate scale,
    /// which is F |cos camRot| for a rotated camera.</summary>
    public double Efl => Math.Abs(PlateScale().M[0]);

    /// <summary>Unit direction to the star whose chief ray lands at sensor position q (mm).</summary>
    public double[] DirectionFor(double[] q) {
        var mi = PlateScale().Minv;
        double ax = mi[0] * q[0] + mi[1] * q[1], ay = mi[2] * q[0] + mi[3] * q[1];
        for (int i = 0; i < 8; i++) {
            var qq = ImageOf(Norm(new[] { ax, ay, 1 }));
            double eu = q[0] - qq[0], ev = q[1] - qq[1];
            ax += mi[0] * eu + mi[1] * ev; ay += mi[2] * eu + mi[3] * ev;
            if (Math.Abs(eu) + Math.Abs(ev) < 1e-9) break;
        }
        return Norm(new[] { ax, ay, 1 });
    }

    public StarTrace TraceStar(double[] u, Pupil pupil, int flags = 3) {
        int n = pupil.N;
        var U = new double[n]; var V = new double[n]; var SU = new double[n]; var SV = new double[n]; var ok = new bool[n];
        var o = new double[4];
        for (int i = 0; i < n; i++) {
            if (TracePupil(pupil.X[i], pupil.Y[i], u, flags, o) == 0) { U[i] = o[0]; V[i] = o[1]; SU[i] = o[2]; SV[i] = o[3]; ok[i] = true; }
        }
        return new StarTrace(U, V, SU, SV, ok, ImageOf(u));
    }

    /// <summary>Best-focus offset (focus coordinate, mm) at sensor position q: where the rms spot of a pupil ring is
    /// smallest.</summary>
    public double BestFocusAt(double[] q, Pupil ring = null) {
        var u = DirectionFor(q);
        var r = ring ?? MakeRing(Sc.D / 2 * 0.8, 24);
        var tr = TraceStar(u, r, 0);
        double mu = 0, mv = 0, msu = 0, msv = 0; int n = 0;
        for (int i = 0; i < tr.N; i++) if (tr.Ok[i]) { mu += tr.U[i]; mv += tr.V[i]; msu += tr.SU[i]; msv += tr.SV[i]; n++; }
        mu /= n; mv /= n; msu /= n; msv /= n;
        double num = 0, den = 0;
        for (int i = 0; i < tr.N; i++) if (tr.Ok[i]) {
            double a = tr.U[i] - mu, b = tr.V[i] - mv, c = tr.SU[i] - msu, d = tr.SV[i] - msv;
            num += a * c + b * d; den += c * c + d * d;
        }
        return St.Focus - num / den;
    }

    /// <summary>Primary position pZ (mm) that puts the sensor <paramref name="defocus"/> mm away from best focus at sensor
    /// position q (default: the centre; + = extrafocal), the sensor itself staying where it is.</summary>
    public double PrimaryForDefocus(double defocus, double[] q = null) {
        q ??= new[] { 0.0, 0 };
        double F(double pZ) => With(St with { PZ = pZ }).BestFocusAt(q) - St.Focus + defocus; // = 0 when sensor - best = defocus
        double x0 = St.PZ, f0 = F(x0), x1 = x0 + 0.01, f1 = F(x1);
        for (int i = 0; i < 20 && Math.Abs(f1) > 1e-7; i++) {
            var x2 = x1 - f1 * (x1 - x0) / (f1 - f0);
            x0 = x1; f0 = f1; x1 = x2; f1 = F(x1);
        }
        return x1;
    }

    public FocalSurfaceFit FocalSurface(double frac = 0.8, int n = 5) {
        double W = Width * PixMM / 2 * frac, H = Height * PixMM / 2 * frac;
        var ring = MakeRing(Sc.D / 2 * 0.8, 24);
        var rows = new List<double[]>(); var rhs = new List<double>();
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) {
            var q = new[] { -W + 2 * W * i / (n - 1), -H + 2 * H * j / (n - 1) };
            rows.Add(new[] { 1, q[0], q[1], q[0] * q[0] + q[1] * q[1] });
            rhs.Add(BestFocusAt(q, ring));
        }
        var s = LinAlg.Lstsq(rows, rhs);
        return new FocalSurfaceFit(s[0], new[] { s[1], s[2] }, s[3]);
    }

    /// <summary>Geometric donut of the star imaged at q: outer rim (edge of the aperture stop) and inner edge (shadow of
    /// the secondary holder) traced as pupil rings, sensor moved by +-dz about the local best focus f0 (null: computed).</summary>
    public GeoDonut GeoDonut(double[] q, double dz = 3, int nRing = 48, double? f0 = null) {
        var u = DirectionFor(q);
        double a = Sc.D / 2;
        var outer = MakeRing(a * 0.9995, nRing); var inner = MakeRing(Sc.ObsD / 2 * 1.0005, nRing);
        // the inner edge: rays grazing the holder (middle of its length), projected along the star direction into the
        // pupil plane
        double zs = Design.ZStop;
        var hc = _pC.Point(new[] { 0, 0, (HolderZ[0] + HolderZ[1]) / 2 });
        for (int i = 0; i < nRing; i++) {
            inner.X[i] += hc[0] - u[0] / u[2] * (hc[2] - zs);
            inner.Y[i] += hc[1] - u[1] / u[2] * (hc[2] - zs);
        }
        double fb = f0 ?? BestFocusAt(q);
        GeoSide Side(int s) {
            var t = With(St with { Focus = fb + s * dz });
            var co = RingFit(t.TraceStar(u, outer, 0)); var ci = RingFit(t.TraceStar(u, inner, 0));
            return new GeoSide(new[] { co.Cx, co.Cy }, co.R, co.E2, new[] { ci.Cx - co.Cx, ci.Cy - co.Cy }, ci.R);
        }
        var extra = Side(1);
        return new GeoDonut(extra, Side(-1));
    }

    /// <summary>Ground-truth observables of the (misaligned) system (see <see cref="Truth"/>): n x n field points over
    /// frac of the sensor, donuts at +-dz about the fitted focal surface.</summary>
    public Truth ComputeTruth(int n = 5, double frac = 0.8, double dz = 3) {
        var fs = FocalSurface(frac, n);
        double W = Width * PixMM / 2 * frac, H = Height * PixMM / 2 * frac;
        var qs = new List<double[]>(); var gs = new List<GeoDonut>();
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) {
            var q = new[] { -W + 2 * W * i / (n - 1), -H + 2 * H * j / (n - 1) };
            double f0 = fs.Piston + fs.Tilt[0] * q[0] + fs.Tilt[1] * q[1] + fs.Curv * (q[0] * q[0] + q[1] * q[1]);
            qs.Add(q); gs.Add(GeoDonut(q, dz, 48, f0));
        }
        var ast = FitAstig(qs.Select((q, k) => (q, new[] { (gs[k].Extra.E2[0] - gs[k].Intra.E2[0]) / 2, (gs[k].Extra.E2[1] - gs[k].Intra.E2[1]) / 2 }, 1.0)).ToList());
        var c = gs[qs.Count / 2];
        var coma = new[] { (c.Extra.Hole[0] + c.Intra.Hole[0]) / 2, (c.Extra.Hole[1] + c.Intra.Hole[1]) / 2 };
        // sigma-even hole field: K q + c0 (+ isotropic: k q + c0)
        var rowsK = new List<double[]>(); var hu = new List<double>(); var hv = new List<double>();
        for (int k = 0; k < qs.Count; k++) {
            var g = gs[k];
            rowsK.Add(new[] { qs[k][0], qs[k][1], 1 });
            hu.Add((g.Extra.Hole[0] + g.Intra.Hole[0]) / 2);
            hv.Add((g.Extra.Hole[1] + g.Intra.Hole[1]) / 2);
        }
        var ku = LinAlg.Lstsq(rowsK, hu); var kv = LinAlg.Lstsq(rowsK, hv);
        var K = new[] { ku[0], ku[1], kv[0], kv[1] }; var kIso = (K[0] + K[3]) / 2;
        var c0 = new[] { ku[2], kv[2] };
        var comaFree = Math.Abs(kIso) > 1e-9 ? new[] { -c0[0] / kIso, -c0[1] / kIso } : new[] { double.NaN, double.NaN };
        // shadow parallax: sigma-odd hole offset per unit R/a, linear over the field -> H
        double a = Sc.D / 2;
        var rows = new List<double[]>(); var ru = new List<double>(); var rv = new List<double>();
        for (int k = 0; k < qs.Count; k++) {
            var g = gs[k]; var rho = (g.Extra.R + g.Intra.R) / 2 / a;
            rows.Add(new[] { qs[k][0], qs[k][1], 1 });
            ru.Add((g.Extra.Hole[0] - g.Intra.Hole[0]) / 2 / rho);
            rv.Add((g.Extra.Hole[1] - g.Intra.Hole[1]) / 2 / rho);
        }
        var pu = LinAlg.Lstsq(rows, ru); var pv = LinAlg.Lstsq(rows, rv);
        var G = new[] { pu[0], pu[1], pv[0], pv[1] }; var g0 = new[] { pu[2], pv[2] };
        var det = G[0] * G[3] - G[1] * G[2];
        var hs = Math.Abs(det) > 1e-12 ? new[] { -(G[3] * g0[0] - G[1] * g0[1]) / det, -(-G[2] * g0[0] + G[0] * g0[1]) / det } : new[] { double.NaN, double.NaN };
        return new Truth(coma, c0, K, kIso, comaFree, ast, fs.Tilt, fs.Piston, fs.Curv, hs, G, g0, ImageOf(new[] { 0.0, 0, 1 }));
    }

    // ---------- helpers (shared with the RC project) ----------
    static double[] CMul(double[] a, double[] b) => new[] { a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0] };
    static double[] CDiv(double[] a, double[] b) { var d = b[0] * b[0] + b[1] * b[1]; return new[] { (a[0] * b[0] + a[1] * b[1]) / d, (a[1] * b[0] - a[0] * b[1]) / d }; }

    /// <summary>Least-squares fit of the astigmatism field A(q) = alpha q^2 + beta q + gamma (all complex) to
    /// (q, A, weight) samples.</summary>
    public static AstigField FitAstig(IList<(double[] Q, double[] A, double W)> samples) => FitAstig(samples, false, out _);
    /// <summary>As <see cref="FitAstig(IList{ValueTuple{double[], double[], double}})"/>, with the parameter covariance (inverse
    /// normal matrix, 6x6 over [alpha re, alpha im, beta re, beta im, gamma re, gamma im]).</summary>
    public static AstigField FitAstig(IList<(double[] Q, double[] A, double W)> samples, out double[][] cov) => FitAstig(samples, true, out cov);

    static AstigField FitAstig(IList<(double[] Q, double[] A, double W)> samples, bool withCov, out double[][] cov) {
        var rows = new List<double[]>(); var rhs = new List<double>(); var w = new List<double>();
        foreach (var (q, A, ww) in samples) {
            var q2 = CMul(q, q);
            rows.Add(new[] { q2[0], -q2[1], q[0], -q[1], 1, 0 }); rhs.Add(A[0]); w.Add(ww);
            rows.Add(new[] { q2[1], q2[0], q[1], q[0], 0, 1 }); rhs.Add(A[1]); w.Add(ww);
        }
        var p = LinAlg.Lstsq(rows, rhs, w);
        double[] alpha = { p[0], p[1] }, beta = { p[2], p[3] }, gamma = { p[4], p[5] };
        var centre = CDiv(beta, CMul(new[] { -2.0, 0 }, alpha));
        cov = withCov ? LinAlg.LstsqCov(rows, w) : null;
        return new AstigField(alpha, beta, gamma, centre);
    }

    /// <summary>Circle centre, radius and m = 2 radius harmonic of traced ring points (rim model of the image analysis).</summary>
    public static (double Cx, double Cy, double R, double[] E2) RingFit(StarTrace tr) {
        double cx = 0, cy = 0; int n = 0;
        for (int i = 0; i < tr.N; i++) if (tr.Ok[i]) { cx += tr.U[i]; cy += tr.V[i]; n++; }
        cx /= n; cy /= n;
        double[] p = null;
        for (int it = 0; it < 6; it++) {
            var rows = new List<double[]>(); var rhs = new List<double>();
            for (int i = 0; i < tr.N; i++) {
                if (!tr.Ok[i]) continue;
                double dx = tr.U[i] - cx, dy = tr.V[i] - cy, ph = Math.Atan2(dy, dx);
                rows.Add(new[] { 1, Math.Cos(ph), Math.Sin(ph), Math.Cos(2 * ph), Math.Sin(2 * ph) });
                rhs.Add(Hypot(dx, dy));
            }
            p = LinAlg.Lstsq(rows, rhs);
            cx += p[1]; cy += p[2];
            if (Math.Abs(p[1]) + Math.Abs(p[2]) < 1e-10) break;
        }
        return (cx, cy, p[0], new[] { p[3], p[4] });
    }

    public static Pupil MakeRing(double r, int n) {
        var x = new double[n]; var y = new double[n];
        for (int i = 0; i < n; i++) { var a = 2 * Math.PI * i / n; x[i] = r * Math.Cos(a); y[i] = r * Math.Sin(a); }
        return new Pupil(x, y) { R = r, R0 = r };
    }

    /// <summary>n points evenly over the annulus r0..R (Fibonacci / golden-angle spiral).</summary>
    public static Pupil MakePupil(double R, int n, double r0 = 0) {
        var x = new double[n]; var y = new double[n];
        var ga = Math.PI * (3 - Math.Sqrt(5));
        for (int i = 0; i < n; i++) {
            double r = Math.Sqrt(r0 * r0 + (R * R - r0 * r0) * (i + 0.5) / n), a = i * ga;
            x[i] = r * Math.Cos(a); y[i] = r * Math.Sin(a);
        }
        return new Pupil(x, y) { R = R, R0 = r0 };
    }
}
