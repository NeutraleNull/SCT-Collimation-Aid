// Port of core/stability.js: shake protection.
// Touching the telescope (turning a screw, a gust of wind) shakes the image for a few seconds; frames
// taken meanwhile have smeared donuts and would falsify the measurement. A turned screw also moves the
// whole field (a mirror tilted by a shifts the image by ~2a), so a field jump between two steady phases
// means "the mirror was moved": the measurement window must restart, because the older frames describe
// the old state.
//
// The monitor compares each frame with the previous frame taken at the same focuser position
// (intra- and extrafocal donut centres differ by several arcsec, so sides are not compared;
// a reference that is several frames old allows for tracking drift):
//   moving   (field shifted by more than SteadyArcsec, or rims smeared in a common direction)
//                                                                         -> "disturbed", dropped
//   steady after a disturbance                                           -> "settling", dropped
//   SettleFrames steady frames in a row                                  -> "stable", used again;
//     if the field now sits more than JumpArcsec away from where it was before the disturbance,
//     Reset is set and the caller restarts the measurement window.
using System.Globalization;
using CollimationSCT.Core.Analysis;

namespace CollimationSCT.Core.Stability;

public sealed record StabilityOptions {
    /// <summary>Field shift between consecutive frames that still counts as steady ("). Common image motion of
    /// 2 s frames in 2" seeing plus mount jitter: ~1" (up to ~2"); unguided tracking adds a little.</summary>
    public double SteadyArcsec { get; init; } = 3.0;
    /// <summary>Shift vs. the last steady frame that means "mirror moved" -> restart ("). A secondary screw turned by
    /// 1 deg shifts the field by 5-8" (M3 x 0.5 screws, 8"-11" SCT), about a third of a coma tolerance.</summary>
    public double JumpArcsec { get; init; } = 6.0;
    /// <summary>Smear (FrameStats.EdgeSmear, px) counts if this much above the steady baseline ...
    /// Steady frames: ~0.05 px; one 2 s frame while the telescope is touched (8" wobble): ~0.7 px.</summary>
    public double SmearPx { get; init; } = 0.3;
    /// <summary>... and more than this multiple of it.</summary>
    public double SmearFactor { get; init; } = 2;
    /// <summary>The same margin in arcsec: the larger of the two counts (SmearPx was set for 1.4"/px; an SCT at f/10
    /// samples 0.76"/px, where 2" seeing alone smears steady frames by 0.15-0.7 px).</summary>
    public double SmearArcsec { get; init; } = 0.45;
    /// <summary>Steady frames needed after a disturbance before frames count again.</summary>
    public int SettleFrames { get; init; } = 2;
    /// <summary>Allowance per frame of age of the reference (unguided tracking drift, "); added to the steady and
    /// jump thresholds and to the matching tolerance.</summary>
    public double DriftArcsec { get; init; } = 0.5;
    /// <summary>Stars needed to measure a field shift.</summary>
    public int MinMatches { get; init; } = 5;
    /// <summary>Brightest donuts used for matching.</summary>
    public int MaxPoints { get; init; } = 25;

    public static readonly StabilityOptions Default = new();
}

/// <summary>Star position (px) with a brightness weight for picking the brightest stars.</summary>
public readonly record struct StarPoint(double X, double Y, double W);

public sealed record FieldShiftResult(double Dx, double Dy, int N, double Frac);

/// <summary>One frame for <see cref="StabilityMonitor.Update"/>. Smear: FrameStats.EdgeSmear (px, NaN if unknown).</summary>
public sealed record StabilityFrame(double Focus, IReadOnlyList<StarPoint> Points, double Smear, double ArcsecPerPx);

public static class StabilityState {
    public const string Stable = "stable", Disturbed = "disturbed", Settling = "settling";
}

/// <summary>State: stable | disturbed | settling. Reason: "shift" | "smear" | null. ShiftArcsec: shift vs. the
/// previous frame at the same focus (null if not measurable). Accept: use this frame. Reset: restart the window.</summary>
public sealed record StabilityResult(string State, int Settled, int Needed, double? ShiftArcsec, string Reason, bool Reset, bool Accept);

public static class FieldShift {
    /// <summary>Field shift between two lists of star positions (px): the displacement that most star pairs
    /// agree on (vote over all pairs; robust to large jumps, missing and extra stars). Null if no consistent
    /// shift was found.</summary>
    public static FieldShiftResult Compute(IReadOnlyList<StarPoint> prev, IReadOnlyList<StarPoint> cur, double tolPx = 2.5,
                                           int minMatches = 5, int maxPoints = 25) {
        // stable sort, like JS Array.prototype.sort
        static StarPoint[] Top(IReadOnlyList<StarPoint> a, int n) => a.OrderByDescending(p => p.W).Take(n).ToArray();
        var A = Top(prev, maxPoints); var B = Top(cur, maxPoints);
        if (A.Length < minMatches || B.Length < minMatches) return null;
        var dx = new double[A.Length * B.Length]; var dy = new double[dx.Length];
        int m = 0;
        foreach (var a in A) foreach (var b in B) { dx[m] = b.X - a.X; dy[m] = b.Y - a.Y; m++; }
        double t2 = tolPx * tolPx;
        int best = -1, bi = -1;
        for (int i = 0; i < m; i++) {
            int n = 0;
            for (int j = 0; j < m; j++) { double ex = dx[j] - dx[i], ey = dy[j] - dy[i]; if (ex * ex + ey * ey < t2) n++; }
            if (n > best) { best = n; bi = i; }
        }
        // refine: mean of the supporting displacements
        double sx = 0, sy = 0; int k = 0;
        for (int j = 0; j < m; j++) {
            double ex = dx[j] - dx[bi], ey = dy[j] - dy[bi];
            if (ex * ex + ey * ey < t2) { sx += dx[j]; sy += dy[j]; k++; }
        }
        double frac = k / (double)Math.Min(A.Length, B.Length);
        if (k < minMatches || frac < 0.4) return null;
        return new FieldShiftResult(sx / k, sy / k, k, frac);
    }

    /// <summary>Star positions for <see cref="Compute"/> from an analysed frame (outer rim centres,
    /// weighted by ring level x R^2).</summary>
    public static List<StarPoint> FramePoints(FrameAnalysis an) =>
        an.Items.Select(d => new StarPoint(d.Outer.Cx, d.Outer.Cy, d.RingLevel * d.Outer.R * d.Outer.R)).ToList();
}

/// <summary>Not thread-safe (used by <see cref="CollimationSession"/> from one thread at a time).</summary>
public sealed class StabilityMonitor {
    /// <summary>Star positions of one frame and its number (for the age-dependent drift allowance).</summary>
    readonly record struct Ref(IReadOnlyList<StarPoint> Points, int N);

    readonly StabilityOptions _o;
    readonly Dictionary<string, Ref> _last = new();          // focus key -> latest frame at that focus
    readonly Dictionary<string, Ref> _anchor = new();        // focus key -> latest frame that was used
    readonly Dictionary<string, List<double>> _base = new(); // focus key -> smear values of recent steady frames
    readonly List<double> _raw = new();                      // smear of the last frames, accepted or not
    int _n;                                                  // frame counter
    int _settled;
    bool _disturbed, _jump;

    public StabilityMonitor(StabilityOptions options = null) {
        _o = options ?? StabilityOptions.Default;
        Reset();
    }

    public StabilityOptions Options => _o;

    public void Reset() {
        _last.Clear(); _anchor.Clear(); _base.Clear(); _raw.Clear();
        _n = 0;
        _settled = _o.SettleFrames;
        _disturbed = false; _jump = false;
    }

    public StabilityResult Update(StabilityFrame frame) {
        var o = _o;
        string key = frame.Focus.ToString("F2", CultureInfo.InvariantCulture);
        double asp = frame.ArcsecPerPx;
        int n = ++_n;
        double tolPx = Math.Max(1.5, 1.2 * o.SteadyArcsec / asp);
        double? ToArc(FieldShiftResult s) => s == null ? null : Math.Sqrt(s.Dx * s.Dx + s.Dy * s.Dy) * asp;
        double Drift(Ref r) => o.DriftArcsec * Math.Max(0, n - r.N - 1);
        bool hasPrev = _last.TryGetValue(key, out var prevRef);
        var prev = hasPrev ? prevRef.Points : null;
        var sPrev = prev != null ? FieldShift.Compute(prev, frame.Points, tolPx + Drift(prevRef) / asp, o.MinMatches, o.MaxPoints) : null;
        var shiftArcsec = ToArc(sPrev);
        // smear baseline of steady frames at this focus (median of the last 6); the first frame at a new focus is judged
        // against the frames of the other focus positions (the seeing smears both sides alike)
        double Med(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToList(); return a.Count > 0 ? a[a.Count >> 1] : double.NaN; }
        // Before any frame was accepted there is no baseline: then the smear of the last frames is taken. A smear that stays
        // the same is the telescope's own (a strongly comatic field broadens all rims to one side, ~0.7 px on an EdgeHD with
        // 15 tolerances of coma), not a shake; with a fixed guess of 0.05 px such a field was rejected for ever.
        double bas = _base.TryGetValue(key, out var bl) && bl.Count > 0 ? Med(bl)
                   : _base.Count > 0 ? Med(_base.Values.SelectMany(x => x))
                   : _raw.Count > 0 ? Med(_raw) : 0.05;
        if (!double.IsFinite(bas)) bas = 0.05;
        if (double.IsFinite(frame.Smear)) { _raw.Add(frame.Smear); if (_raw.Count > 3) _raw.RemoveAt(0); }
        double smearMargin = Math.Max(o.SmearPx, o.SmearArcsec / asp);
        bool smear = double.IsFinite(frame.Smear) && frame.Smear > bas + smearMargin && frame.Smear > o.SmearFactor * bas;
        // no consistent shift although both frames have stars: the field changed completely
        bool lost = prev != null && sPrev == null && prev.Count >= o.MinMatches && frame.Points.Count >= o.MinMatches;
        bool moving = smear || lost || (shiftArcsec is double sa && sa > o.SteadyArcsec + Drift(prevRef));
        _last[key] = new Ref(frame.Points, n);
        string state, reason = null;
        bool accept = false, reset = false;
        if (moving) {
            state = StabilityState.Disturbed; reason = smear ? "smear" : "shift";
            _disturbed = true; _settled = 0;
        } else if (_disturbed) {
            _settled++;
            // compare with where the field was before the disturbance (same focus)
            if (_anchor.TryGetValue(key, out var anc)) {
                var sA = FieldShift.Compute(anc.Points, frame.Points, Math.Max(tolPx, 3) + Drift(anc) / asp, o.MinMatches, o.MaxPoints);
                if (sA == null || ToArc(sA) > o.JumpArcsec + Drift(anc)) _jump = true;
            }
            if (_settled >= o.SettleFrames) {
                state = StabilityState.Stable; accept = true; reset = _jump;
                _disturbed = false; _jump = false;
                if (reset) {
                    // every older reference shows the field before the mirror moved
                    _anchor.Clear(); _base.Clear(); _last.Clear(); _last[key] = new Ref(frame.Points, n);
                }
            } else state = StabilityState.Settling;
        } else {
            state = StabilityState.Stable; accept = true;
        }
        if (accept) {
            _anchor[key] = new Ref(frame.Points, n);
            if (double.IsFinite(frame.Smear)) {
                if (!_base.TryGetValue(key, out var b)) _base[key] = b = new List<double>();
                b.Add(frame.Smear);
                if (b.Count > 6) b.RemoveAt(0);
            }
        }
        return new StabilityResult(state, Math.Min(_settled, o.SettleFrames), o.SettleFrames, shiftArcsec, reason, reset, accept);
    }
}
