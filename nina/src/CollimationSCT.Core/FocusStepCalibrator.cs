namespace CollimationSCT.Core;

/// <summary>
/// Learns how much defocus one focuser step makes, from the donut sizes the steps produce. Many drivers
/// report no or a wrong step size, so the plugin does not trust it blindly:
/// <list type="number">
/// <item>Probe: start at <c>probeSteps</c> from focus (half of N.I.N.A.'s autofocus step size) and double
/// until donuts are measurable, at most up to <c>maxSteps</c>.</item>
/// <item>Then µm per step = measured defocus / steps, refined with every later frame (median of the last
/// few, robust against single bad frames and focuser backlash).</item>
/// </list>
/// Offsets are in "outward" steps from the focus position (positive = extrafocal).
/// </summary>
public sealed class FocusStepCalibrator {
    /// <summary>Below this defocus (mm) a donut is too small to measure its size reliably.</summary>
    public const double MinDefocusMM = 0.3;
    const int Keep = 8;

    readonly List<double> _ratios = new();
    double? _seed; // step size remembered from an earlier run, not yet confirmed by a frame
    readonly int _maxSteps;
    readonly double _fallbackStepUm;

    /// <param name="probeSteps">first probe distance in steps (≥ 1)</param>
    /// <param name="maxSteps">probing gives up beyond this distance in steps</param>
    /// <param name="fallbackStepUm">step size used before / without a calibration (driver value or default)</param>
    public FocusStepCalibrator(int probeSteps, int maxSteps, double fallbackStepUm) {
        ProbeOffset = Math.Max(1, probeSteps);
        _maxSteps = Math.Max(ProbeOffset, maxSteps);
        _fallbackStepUm = fallbackStepUm > 0 ? fallbackStepUm : 1;
    }

    /// <summary>
    /// Start from a step size learned in an earlier run (stored per profile): the first frames go straight to the
    /// wanted defocus. The first measured frame confirms it; if it differs by more than <c>factor</c> (another
    /// focuser, changed gear), the remembered value is dropped and the estimate starts from the new frames.
    /// </summary>
    public void Seed(double stepUm) {
        if (!(stepUm > 0) || !double.IsFinite(stepUm)) return;
        _ratios.Clear();
        _ratios.Add(stepUm);
        _seed = stepUm;
    }

    /// <summary>The current estimate is based on measured frames (not only on a remembered value).</summary>
    public bool Confirmed => Calibrated && _seed == null;

    /// <summary>Distance in steps for the next probe frame.</summary>
    public int ProbeOffset { get; private set; }

    /// <summary>At least one frame with measurable donuts at a known step offset.</summary>
    public bool Calibrated => _ratios.Count > 0;

    /// <summary>Probing reached <c>maxSteps</c> without measurable donuts (check focus, sky, exposure).</summary>
    public bool Failed { get; private set; }

    /// <summary>Learned µm of defocus per step (median of the recent frames), else the fallback.</summary>
    public double StepUm {
        get {
            if (_ratios.Count == 0) return _fallbackStepUm;
            var s = _ratios.OrderBy(v => v).ToArray();
            return s.Length % 2 == 1 ? s[s.Length / 2] : 0.5 * (s[s.Length / 2 - 1] + s[s.Length / 2]);
        }
    }

    /// <summary>Steps for a defocus in mm (sign kept), never beyond the probing limit: if the focuser does not
    /// respond (stuck, slipping) the measured donuts stay small and the estimate would otherwise run away.</summary>
    public int StepsFor(double defocusMM) =>
        Math.Clamp((int)Math.Round(defocusMM * 1000 / StepUm), -_maxSteps, _maxSteps);

    /// <summary>Defocus in mm for an offset in steps.</summary>
    public double MMFor(int offsetSteps) => offsetSteps * StepUm / 1000;

    /// <summary>
    /// One analysed frame: <paramref name="offsetSteps"/> from focus, <paramref name="measuredDefocusMM"/> from the
    /// donut sizes (null or tiny: no usable donuts).
    /// </summary>
    public void Observe(int offsetSteps, double? measuredDefocusMM) {
        bool usable = measuredDefocusMM is double m && double.IsFinite(m) && Math.Abs(m) >= MinDefocusMM && offsetSteps != 0;
        if (!usable) {
            if (Calibrated || Failed) return;
            if (ProbeOffset >= _maxSteps) { Failed = true; return; }
            ProbeOffset = Math.Min(_maxSteps, ProbeOffset * 2);
            return;
        }
        double ratio = Math.Abs(measuredDefocusMM!.Value) * 1000 / Math.Abs(offsetSteps);
        if (_seed is double seed) {
            // first measured frame after a remembered value: keep it only if it agrees
            if (ratio > 1.5 * seed || ratio < seed / 1.5) _ratios.Clear();
            _seed = null;
        }
        _ratios.Add(ratio);
        if (_ratios.Count > Keep) _ratios.RemoveAt(0);
    }

    /// <summary>Defocus (mm) from the median donut radius (px): σ R 2N = defocus.</summary>
    public static double? DefocusFromRadius(double medianRadiusPx, double fRatio, double pixMM) =>
        double.IsFinite(medianRadiusPx) && medianRadiusPx > 0 ? 2 * fRatio * medianRadiusPx * pixMM : null;
}
