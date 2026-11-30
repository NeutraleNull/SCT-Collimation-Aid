// Which telescope the optical model describes: one of the presets (commercial tubes, docs/method.md), or a classic /
// aplanatic SCT built from the aperture and focal length N.I.N.A. knows. Port of nothing: the JS study used fixed tubes.
using CollimationSCT.Core.Optics;

namespace CollimationSCT.Core;

public static class ScopeChoice {
    /// <summary>"auto": the classic preset whose aperture is closest to N.I.N.A.'s (within 6 %), else a custom classic
    /// SCT. Preset keys as in <see cref="ScopeConfig.Presets"/>. "custom-classic" / "custom-acf": from N.I.N.A.'s
    /// aperture and focal length, primary f/2, the mechanics scaled from the 8".</summary>
    public const string Auto = "auto", CustomClassic = "custom-classic", CustomAcf = "custom-acf";

    /// <summary>Keys in the order the options page lists them.</summary>
    public static readonly string[] Keys = {
        Auto, "c6", "c8", "c925", "c11", "c14", "edge8", "edge925", "edge11", "edge14", "acf8", "acf10", "acf12", "acf14", CustomClassic, CustomAcf,
    };

    /// <summary>The preset key "auto" stands for, given N.I.N.A.'s aperture (mm; not finite: the 8").</summary>
    public static string AutoKey(double apertureMM) {
        if (!(apertureMM > 0)) return "c8";
        var best = ScopeConfig.Presets.Where(p => p.Value.Type == SctType.Classic)
            .OrderBy(p => Math.Abs(p.Value.D - apertureMM)).First();
        return Math.Abs(best.Value.D / apertureMM - 1) <= 0.06 ? best.Key : CustomClassic;
    }

    /// <summary>The optical model for <paramref name="key"/> (unknown keys: "auto"). Optics: aperture and the telescope's
    /// own focal length (after the reducer factor) from N.I.N.A. or the overrides; only used by the custom choices and
    /// by "auto". Camera: pixel already divided by the reducer factor, binning, full sensor size in unbinned pixels.</summary>
    public static ScopeConfig Build(string key, double apertureMM, double focalLengthMM, double pixelUm, int bin, int nx, int ny,
                                    Screws secondary, Screws tilter, string name = null) {
        if (key == null || !(Keys.Contains(key) || ScopeConfig.Presets.ContainsKey(key))) key = Auto;
        if (key == Auto) key = AutoKey(apertureMM);
        ScopeConfig sc;
        if (ScopeConfig.Presets.TryGetValue(key, out var preset)) sc = preset;
        else sc = Custom(key == CustomAcf ? SctType.Acf : SctType.Classic,
                         apertureMM > 0 ? apertureMM : 203.2, focalLengthMM > 0 ? focalLengthMM : 2032);
        return sc with {
            Name = name ?? sc.Name, Pixel = pixelUm, Bin = bin, Nx = nx, Ny = ny,
            SecondaryScrews = secondary ?? sc.SecondaryScrews, TilterScrews = tilter,
        };
    }

    /// <summary>A classic or aplanatic SCT of aperture D and focal length F: primary f/2 and the mechanics of the 8"
    /// scaled by D / 203.2 (obstruction 34 %, back focus 0.79 D); the design (plate, conic) is solved for it.</summary>
    public static ScopeConfig Custom(SctType type, double d, double f) {
        var c8 = ScopeConfig.Presets["c8"];
        double s = d / c8.D;
        return c8 with {
            Key = type == SctType.Acf ? CustomAcf : CustomClassic,
            Name = FormattableString.Invariant($"SCT {d:0} mm f/{f / d:0.#} ({(type == SctType.Acf ? "aplanatic" : "classic")})"),
            Type = type, D = d, F = f, F1 = 2 * d, B = c8.B * s, SecGap = c8.SecGap * s, ObsD = c8.ObsD * s, ObsLen = c8.ObsLen * s,
            SecD = c8.SecD * s, PriD = c8.PriD * s, HoleD = c8.HoleD * s, BafID = c8.BafID * s, BafOD = c8.BafOD * s,
            BafZ = c8.BafZ * s, BafZ2 = c8.BafZ2 * s, PortD = c8.PortD * s, PortZ = c8.PortZ * s, SecPivot = c8.SecPivot * s,
            CorrT = c8.CorrT * s, K2 = null, Lens = null,
            // the thread as on the presets of that type: Celestron M3 x 0.5 (classic), Meade 32 tpi assumed (aplanatic)
            SecondaryScrews = c8.SecondaryScrews with { Radius = c8.SecondaryScrews.Radius * s, Pitch = type == SctType.Acf ? ScopeConfig.Presets["acf8"].SecondaryScrews.Pitch : c8.SecondaryScrews.Pitch },
        };
    }

    /// <summary>N.I.N.A.'s focal length (telescope itself, after the reducer factor) differs from the model's by more
    /// than 5 %: probably the wrong preset (or the reducer factor is not set).</summary>
    public static bool FocalLengthMismatch(ScopeConfig sc, double focalLengthMM) =>
        focalLengthMM > 0 && Math.Abs(focalLengthMM / sc.F - 1) > 0.05;
}
