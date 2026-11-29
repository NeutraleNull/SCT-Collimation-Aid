namespace CollimationSCT.Core;

/// <summary>Where a value used by the optical model comes from.</summary>
public enum ValueSource { Nina, Camera, Override, Default }

/// <summary>Focal length, f-ratio, aperture and pixel size actually used by the model, with their sources.</summary>
public sealed record OpticsValues(
    double FocalLengthMM, ValueSource FocalLengthSource,
    double FRatio, ValueSource FRatioSource,
    double ApertureMM,
    double PixelSizeUm, ValueSource PixelSizeSource,
    double ReducerFactor) {

    /// <summary>
    /// Resolves the model values. N.I.N.A. values are used unless an override (&gt; 0) is set.
    /// NINA's profile normally holds the *system* focal length (incl. a reducer factor); the SCT model needs the
    /// telescope itself: F = f_system / reducerFactor, aperture D = f_system / N_system.
    /// Overrides are taken as the telescope's own values.
    /// </summary>
    public static OpticsValues Resolve(double ninaFocalLength, double ninaFRatio, double cameraPixelUm,
                                       double focalLengthOverride = 0, double fRatioOverride = 0,
                                       double pixelSizeOverride = 0, double reducerFactor = 1.0) {
        static bool Ok(double v) => double.IsFinite(v) && v > 0;
        double factor = Ok(reducerFactor) ? reducerFactor : 1.0;

        // aperture from NINA (system f / system N is the same for mirror and system)
        double? ninaAperture = Ok(ninaFocalLength) && Ok(ninaFRatio) ? ninaFocalLength / ninaFRatio : null;

        double f; ValueSource fs;
        if (Ok(focalLengthOverride)) { f = focalLengthOverride; fs = ValueSource.Override; }
        else if (Ok(ninaFocalLength)) { f = ninaFocalLength / factor; fs = ValueSource.Nina; }
        else { f = 2032; fs = ValueSource.Default; }

        double n; ValueSource ns;
        if (Ok(fRatioOverride)) { n = fRatioOverride; ns = ValueSource.Override; }
        else if (ninaAperture is double d0) { n = f / d0; ns = ValueSource.Nina; }
        else { n = 10; ns = ValueSource.Default; }

        double pix; ValueSource ps;
        if (Ok(pixelSizeOverride)) { pix = pixelSizeOverride; ps = ValueSource.Override; }
        else if (Ok(cameraPixelUm)) { pix = cameraPixelUm; ps = ValueSource.Camera; }
        else { pix = 3.76; ps = ValueSource.Default; }

        return new OpticsValues(f, fs, n, ns, f / n, pix, ps, factor);
    }

    public static string SourceText(ValueSource s, string lang = "de") => lang == "en"
        ? s switch {
            ValueSource.Nina => "N.I.N.A. profile",
            ValueSource.Camera => "camera driver",
            ValueSource.Override => "overridden",
            _ => "default – please set",
        }
        : s switch {
            ValueSource.Nina => "NINA-Profil",
            ValueSource.Camera => "Kameratreiber",
            ValueSource.Override => "überschrieben",
            _ => "Standardwert – bitte setzen",
        };

    /// <summary>One line for the dock panel, "de" (decimal comma) or "en".</summary>
    public string Describe(string lang = "de") {
        bool en = lang == "en";
        var c = en ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        return $"f = {FocalLengthMM.ToString("0", c)} mm ({SourceText(FocalLengthSource, lang)}), " +
               $"f/{FRatio.ToString("0.00", c)} ({SourceText(FRatioSource, lang)}), D = {ApertureMM.ToString("0", c)} mm, " +
               $"{(en ? "pixel" : "Pixel")} {PixelSizeUm.ToString("0.00", c)} µm ({SourceText(PixelSizeSource, lang)})" +
               (Math.Abs(ReducerFactor - 1) > 1e-6 ? $", {(en ? "reducer factor" : "Reducer-Faktor")} {ReducerFactor.ToString("0.00", c)}" : "");
    }

    public bool UsesDefaults => FocalLengthSource == ValueSource.Default || FRatioSource == ValueSource.Default || PixelSizeSource == ValueSource.Default;
}
