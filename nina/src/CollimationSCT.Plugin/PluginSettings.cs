using System.ComponentModel;
using System.Runtime.CompilerServices;
using CollimationSCT.Core;
using CollimationSCT.Core.Optics;
using NINA.Profile;
using NINA.Profile.Interfaces;

namespace CollimationSCT.Plugin;

/// <summary>Per-profile plugin settings (stored in the active NINA profile under the plugin GUID).
/// The plugin manifest (options page) and the dock panel each hold an instance; a change made through one
/// is announced by all of them, so both views and the capture loop see it.</summary>
public sealed class PluginSettings : INotifyPropertyChanged {
    public static readonly Guid PluginGuid = Guid.Parse("7e5792c6-1206-4d2c-bf25-5dde13580b58");
    // Both instances live as long as N.I.N.A. (MEF singletons), so the static subscription does not leak.
    static event Action<string> SettingChanged;
    readonly IProfileService _profile;
    readonly PluginOptionsAccessor _acc;

    public PluginSettings(IProfileService profile) {
        _profile = profile;
        _acc = new PluginOptionsAccessor(profile, PluginGuid);
        profile.ProfileChanged += (_, _) => { UpdateLanguage(); Raise(null); };
        // N.I.N.A. raises LocaleChanged when the UI language is changed in the options
        profile.LocaleChanged += (_, _) => UpdateLanguage();
        SettingChanged += Raise;
        Strings.Instance.LanguageChanged += () => { Raise(nameof(NinaOpticsText)); Raise(nameof(ScopeChoices)); Raise(nameof(ScopeModelText)); };
        UpdateLanguage();
    }

    /// <summary>Plugin language = N.I.N.A.'s UI language (German if "de", else English).</summary>
    void UpdateLanguage() {
        try {
            Strings.Instance.SetLanguage(_profile.ActiveProfile?.ApplicationSettings?.Language);
        } catch (Exception ex) {
            NINA.Core.Utility.Logger.Warning($"SCT-Kollimation: Sprache nicht lesbar: {ex.Message}");
        }
    }

    /// <summary>UI texts for XAML bindings ({Binding S[key]}).</summary>
    public Strings S => Strings.Instance;

    public event PropertyChangedEventHandler PropertyChanged;
    void Raise(string name) {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        // the line under the telescope choice depends on the choice, the optics values and the reducer
        if (name is nameof(ScopeModel) or nameof(FocalLengthOverride) or nameof(FocalRatioOverride) or nameof(ReducerFactor))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ScopeModelText)));
    }
    static void Changed(string name) => SettingChanged?.Invoke(name);
    double D(double def, [CallerMemberName] string n = null) => _acc.GetValueDouble(n, def);
    void SetD(double v, [CallerMemberName] string n = null) { _acc.SetValueDouble(n, v); Changed(n); }
    int I(int def, [CallerMemberName] string n = null) => _acc.GetValueInt32(n, def);
    void SetI(int v, [CallerMemberName] string n = null) { _acc.SetValueInt32(n, v); Changed(n); }
    bool B(bool def, [CallerMemberName] string n = null) => _acc.GetValueBoolean(n, def);
    void SetB(bool v, [CallerMemberName] string n = null) { _acc.SetValueBoolean(n, v); Changed(n); }

    // ---- optics: taken from N.I.N.A. (profile / camera driver), each value can be overridden (0 = N.I.N.A.) ----
    /// <summary>Focal length of the telescope itself in mm; 0 = from the NINA profile (divided by the reducer factor).
    /// Only the custom telescope choices use it; for a preset it is checked against the preset.</summary>
    public double FocalLengthOverride { get => D(0); set => SetD(value); }
    /// <summary>f-ratio of the telescope itself; 0 = from the NINA profile.</summary>
    public double FocalRatioOverride { get => D(0); set => SetD(value); }
    /// <summary>Camera pixel size in µm (unbinned); 0 = from the camera driver.</summary>
    public double PixelSizeOverride { get => D(0); set => SetD(value); }
    /// <summary>Focal length factor of a reducer (1.0 = none, e.g. 0.63 or 0.7). NINA's profile normally holds the system
    /// focal length. Approximation: the reducer is a pure scale (its own aberrations are not modelled; the field coma it
    /// changes is measured).</summary>
    public double ReducerFactor { get => D(1.0); set => SetD(value); }
    /// <summary>For display on the options page.</summary>
    public string NinaOpticsText {
        get {
            var S = Strings.Instance;
            var tel = _profile.ActiveProfile?.TelescopeSettings;
            if (tel == null) return S["noProfile"];
            var c = S.Culture;
            return S.F("ninaOptics", tel.Name,
                tel.FocalLength > 0 ? tel.FocalLength.ToString("0", c) + " mm" : S["notSet"],
                tel.FocalRatio > 0 ? "f/" + tel.FocalRatio.ToString("0.0#", c) : S["notSet"]);
        }
    }

    /// <summary>Values actually used: NINA unless overridden.</summary>
    public OpticsValues ResolveOptics(double cameraPixelUm) {
        var tel = _profile.ActiveProfile.TelescopeSettings;
        return OpticsValues.Resolve(tel.FocalLength, tel.FocalRatio, cameraPixelUm,
            FocalLengthOverride, FocalRatioOverride, PixelSizeOverride, ReducerFactor);
    }

    // ---- telescope: preset or custom (see ScopeChoice) ----
    /// <summary>Key of the telescope model: "auto", a preset ("c8", "edge11", "acf10", ...) or "custom-classic" /
    /// "custom-acf" (from N.I.N.A.'s aperture and focal length).</summary>
    public string ScopeModel {
        get { var v = _acc.GetValueString(nameof(ScopeModel), ScopeChoice.Auto); return ScopeChoice.Keys.Contains(v) ? v : ScopeChoice.Auto; }
        set { _acc.SetValueString(nameof(ScopeModel), value ?? ScopeChoice.Auto); Changed(nameof(ScopeModel)); }
    }
    public sealed record ScopeItem(string Key, string Name);
    /// <summary>Entries of the telescope list in the plugin language.</summary>
    public IReadOnlyList<ScopeItem> ScopeChoices => ScopeChoice.Keys.Select(k => new ScopeItem(k, Strings.Instance["scope." + k])).ToList();

    /// <summary>Aperture and focal length N.I.N.A. (or the overrides) give for the telescope itself; NaN if unknown.</summary>
    (double D, double F) NinaTelescope() {
        var tel = _profile.ActiveProfile?.TelescopeSettings;
        if (tel == null) return (double.NaN, double.NaN);
        var o = OpticsValues.Resolve(tel.FocalLength, tel.FocalRatio, 0, FocalLengthOverride, FocalRatioOverride, 0, ReducerFactor);
        return o.FocalLengthSource == ValueSource.Default ? (double.NaN, double.NaN) : (o.ApertureMM, o.FocalLengthMM);
    }

    /// <summary>The model the choice stands for, in words (options page), with a warning if N.I.N.A.'s focal length does
    /// not fit it.</summary>
    public string ScopeModelText {
        get {
            var S = Strings.Instance; var c = S.Culture;
            try {
                var (d, f) = NinaTelescope();
                var sc = ScopeChoice.Build(ScopeModel, d, f, 3.76, 1, 6248, 4176, null, null);
                var text = S.F("scopeUsed", S["scope." + sc.Key], sc.D.ToString("0", c), sc.F.ToString("0", c), S["type." + sc.Type]);
                if (ScopeChoice.FocalLengthMismatch(sc, f)) text += " " + S.F("scopeMismatch", f.ToString("0", c));
                return text;
            } catch (Exception ex) { return ex.Message; }
        }
    }

    // ---- collimation screws, positions as they appear in the image (0 = top, clockwise) ----
    /// <summary>Radius of the secondary screw circle (mm); 0 = that of the telescope model.</summary>
    public double SecondaryScrewRadius { get => D(0); set => SetD(value); }
    /// <summary>Thread pitch of the secondary screws (mm per turn); 0 = that of the telescope model (Celestron M3: 0.5,
    /// 32 threads per inch: 0.794, assumed for Meade).</summary>
    public double SecondaryScrewPitch { get => D(0); set => SetD(value); }
    public double SecondaryScrewAngle1 { get => D(0); set => SetD(value); }
    public bool SecondaryScrewsClockwise { get => B(true); set => SetB(value); }
    /// <summary>Tightening a secondary screw pulls the secondary towards the screw head, i.e. towards the sky (Celestron,
    /// Meade, Bob's Knobs). False for push screws.</summary>
    public bool TightenTowardsSky { get => B(true); set => SetB(value); }
    /// <summary>Only tighten (two screws turn, the third stays): the secondary is never loosened.</summary>
    public bool TightenOnly { get => B(false); set => SetB(value); }
    /// <summary>A camera tilter (tilt adapter with three push-pull screws) is fitted: the solver uses it for the
    /// focal-plane tilt (both focus sides needed). Without one the tilt is only reported.</summary>
    public bool HasTilter { get => B(false); set => SetB(value); }
    public double TilterScrewRadius { get => D(32); set => SetD(value); }
    public double TilterScrewPitch { get => D(0.5); set => SetD(value); }
    public double TilterScrewAngleI { get => D(0); set => SetD(value); }
    public bool TilterScrewsClockwise { get => B(true); set => SetB(value); }

    // ---- measurement ----
    /// <summary>Defocus distance (mm). 4 mm: on the 8" tubes the coma error is less than half of that at 3 mm (study,
    /// plugin-in-the-loop test); the assistant moves the larger tubes further out by itself.</summary>
    public double DefocusMM { get => D(4.0); set => SetD(value); }
    public double ExposureSeconds { get => D(2); set => SetD(value); }
    /// <summary>Largest binning offered (the camera may allow less: the capture then uses its maximum).</summary>
    public const int MaxBinning = 4;
    /// <summary>Binning of the measurement frames, 1..4. 2×2 is the setting the measurement was studied with in simulation.</summary>
    public int Binning {
        get => Math.Clamp(I(2), 1, MaxBinning);
        set { SetI(Math.Clamp(value, 1, MaxBinning)); Raise(nameof(Binning)); Raise(nameof(BinningIndex)); }
    }
    /// <summary>For the options page: 0 = 1×1 … 3 = 4×4.</summary>
    public int BinningIndex { get => Binning - 1; set => Binning = value + 1; }
    /// <summary>0 = automatic two-phase workflow (the plugin drives the focuser: phase 1 alternates intra/extra around the
    /// focus position, phase 2 stays on one side); 1 = manual (the user moves the focuser).</summary>
    public int Workflow { get => I(0); set => SetI(value); }
    /// <summary>Focuser position of best focus (steps); set from the current position when starting.</summary>
    public int FocusZeroPosition { get => I(0); set => SetI(value); }
    /// <summary>Focuser step size (µm of defocus per step) learned from the donut sizes in the last run; 0 = unknown.</summary>
    public double LearnedStepUm { get => D(0); set => SetD(value); }
    /// <summary>Increasing focuser steps move the camera outwards (extrafocal).</summary>
    public bool StepsIncreaseOutwards { get => B(true); set => SetB(value); }
    /// <summary>Without focuser: the defocus the user has set by hand (mm, + = extrafocal).</summary>
    public double ManualDefocusMM { get => D(4.0); set => SetD(value); }
    public double SeeingArcsec { get => D(2.5); set => SetD(value); }
    public double DesignSeeingArcsec { get => D(2); set => SetD(value); }
    public bool ShowFramesInNina { get => B(true); set => SetB(value); }
    public int WindowFrames { get => I(20); set => SetI(value); }

    // ---- remote interface (Touch 'N' Stars, browsers); the Newton plugin uses 1890 ----
    public bool ApiEnabled { get => B(true); set => SetB(value); }
    public int ApiPort { get => I(1892); set => SetI(value); }

    /// <summary>"tilter" or "secondary" (see <see cref="HasTilter"/>).</summary>
    public string Target => HasTilter ? "tilter" : "secondary";

    static Screws ScrewSet(double radius, double pitch, double angle, bool cw, string[] labels) =>
        new(radius, pitch, CollimationSCT.Core.Solver.CollimationSolver.ScrewsFromImage(angle, cw), labels);
    /// <summary>Secondary screws; a radius or pitch of 0 (or less) takes that of the telescope model.</summary>
    public Screws SecondaryScrewsFor(Screws model) => ScrewSet(SecondaryScrewRadius > 0 ? SecondaryScrewRadius : model.Radius,
        SecondaryScrewPitch > 0 ? SecondaryScrewPitch : model.Pitch, SecondaryScrewAngle1, SecondaryScrewsClockwise, new[] { "1", "2", "3" });
    /// <summary>Tilter screws; a radius or pitch of 0 (or less) takes the default (32 mm, 0.5 mm).</summary>
    public Screws TilterScrews => ScrewSet(TilterScrewRadius > 0 ? TilterScrewRadius : 32, TilterScrewPitch > 0 ? TilterScrewPitch : 0.5, TilterScrewAngleI, TilterScrewsClockwise, new[] { "I", "II", "III" });

    /// <summary>Builds the optical model: the chosen telescope (preset, or custom from the N.I.N.A. values / overrides) with
    /// this camera and these screws. A reducer is modelled as a pure scale: the sensor is mapped into the telescope's own
    /// focal plane (pixel / factor).</summary>
    public ScopeConfig ToScope(OpticsValues optics, int bin, int width, int height) {
        var factor = optics.ReducerFactor > 0 ? optics.ReducerFactor : 1;
        bool known = optics.FocalLengthSource != ValueSource.Default;
        var sc = ScopeChoice.Build(ScopeModel, known ? optics.ApertureMM : double.NaN, known ? optics.FocalLengthMM : double.NaN,
                                   optics.PixelSizeUm / factor, bin, width * bin, height * bin, null, TilterScrews,
                                   _profile.ActiveProfile?.TelescopeSettings?.Name is { Length: > 0 } n ? n : null);
        return sc with { SecondaryScrews = SecondaryScrewsFor(sc.SecondaryScrews) };
    }
}
