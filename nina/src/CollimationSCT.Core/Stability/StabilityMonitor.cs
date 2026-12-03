// Port of core/stability.js: shake protection.
// Touching the telescope (turning a screw, a gust of wind) shakes the image for a few seconds; frames
// taken meanwhile have smeared donuts and would falsify the measurement. A turned screw also moves the
// whole field (on an SCT a secondary screw turned by 1 deg shifts it by 4-10"), so a field jump between two steady
// phases means "the mirror was moved": the measurement window must restart, because the older frames describe
// the old state. Taken over from the Newton plugin (drift tracking in seconds, 2026-11-30); SCT additions: the smear
// margin also in arcsec, the smear baseline from the other focus positions and, before any frame was accepted, from the
// last frames, and Restart() for "Turned" keeps the smear baseline (the Newton plugin clears it).
//
// The monitor compares each frame with the previous frame taken at the same focuser position
// (intra- and extrafocal donut centres differ by several arcsec, so sides are not compared).
// The field may wander slowly (unguided tracking, polar alignment error, periodic error of the
// mount): its velocity (" per second) is learnt from the recent frames (median), and every
// comparison is made against where the field should be by now, not where it was. A turned screw is a
// sudden jump (4-10" per degree of a secondary screw), a drifting mount a smooth motion (well below 1" per second). Once the
// drift is established it may change only slowly: a mount accelerates slowly, a slowly turned screw does
// not. The drift itself, its limits and the prediction are per second (the frame interval in N.I.N.A. is 3.5-8 s);
// the seeing jitter and the field jump of a turned screw do not depend on it and stay per comparison or frame:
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
    /// 1 deg shifts the field by 4-10" (M3 x 0.5 screws, 6"-14" SCT; experiments/screw_shift.mjs), about a third of a
    /// coma tolerance; smaller turns are left to the "Turned" button.</summary>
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
    /// <summary>Allowance per frame of age of the reference beyond one frame (") for what the learnt velocity does not
    /// explain; added to the steady and jump thresholds and to the matching tolerance. It stays per frame: the velocity
    /// error comes from the seeing jitter of the samples, so the prediction error grows with the number of frames, not
    /// with the seconds (per second it would also raise the jump threshold at long frame intervals: at 8 s per frame a
    /// 0.75 deg turn went unnoticed in 4 of 5 synthetic runs).</summary>
    public double DriftArcsec { get; init; } = 0.5;
    /// <summary>Largest field velocity taken as drift ("/s; 3" per frame at 3.5 s per frame); a faster steady motion is
    /// not a mount.</summary>
    public double MaxDriftArcsecPerS { get; init; } = 3 / 3.5;
    /// <summary>A focus position that was left for more frames than this: its references are compared along the field
    /// motion measured meanwhile on the other side, not along the present velocity (the automatic workflow rests on one side
    /// for a while).</summary>
    public int StaleFrames { get; init; } = 6;
    /// <summary>Recent frames whose shifts give the drift velocity (median: one jump or wobble does not count).</summary>
    public int DriftFrames { get; init; } = 5;
    /// <summary>Largest change of the learnt drift once it is established, as an acceleration of the field ("/s²; the first
    /// DriftFrames updates after Reset are free, a mount drifting from the start must be learnt at once). A mount
    /// accelerates the field slowly: periodic error ±20" over 288 s by up to 0.0095"/s², polar-alignment drift not at all.
    /// A screw turned slowly (a few degrees over 40-60 s) does ~10x faster (5 deg of the primary in 60 s: 0.09"/s²);
    /// without the limit it is learnt as drift within three frames and no restart follows (0.3" per frame per frame at
    /// 3.5 s per frame).</summary>
    public double MaxDriftAccel { get; init; } = 0.3 / (3.5 * 3.5);
    /// <summary>Frame interval the per-comparison thresholds (SteadyArcsec, JumpArcsec) were set for, and assumed when the
    /// frames carry no time (<see cref="StabilityFrame.Time"/>), s.</summary>
    public double FrameSeconds { get; init; } = 3.5;
    /// <summary>Stars needed to measure a field shift; a frame with fewer is never used as a reference.</summary>
    public int MinMatches { get; init; } = 5;
    /// <summary>Brightest donuts used for matching.</summary>
    public int MaxPoints { get; init; } = 25;

    public static readonly StabilityOptions Default = new();
}

/// <summary>Star position (px) with a brightness weight for picking the brightest stars.</summary>
public readonly record struct StarPoint(double X, double Y, double W);

public sealed record FieldShiftResult(double Dx, double Dy, int N, double Frac);

/// <summary>One frame for <see cref="StabilityMonitor.Update"/>. Smear: FrameStats.EdgeSmear (px, NaN if unknown).</summary>
public sealed record StabilityFrame(double Focus, IReadOnlyList<StarPoint> Points, double Smear, double ArcsecPerPx) {
    /// <summary>Start of the exposure (s, any steady clock) for the drift limit; NaN: the frames are taken as
    /// <see cref="StabilityOptions.FrameSeconds"/> apart.</summary>
    public double Time { get; init; } = double.NaN;
}

public static class StabilityState {
    public const string Stable = "stable", Disturbed = "disturbed", Settling = "settling";
}

/// <summary>State: stable | disturbed | settling. Reason: "shift" | "smear" | null. ShiftArcsec: shift vs. the
/// previous frame at the same focus (null if not measurable). Accept: use this frame. Reset: restart the window.</summary>
public sealed record StabilityResult(string State, int Settled, int Needed, double? ShiftArcsec, string Reason, bool Reset, bool Accept) {
    /// <summary>Learnt field drift (" per frame) after this frame.</summary>
    public double DriftArcsecPerFrame { get; init; }
}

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
    readonly record struct Vec2(double X, double Y) {
        public static readonly Vec2 Zero = new(0, 0);
        public double Length => Math.Sqrt(X * X + Y * Y);
    }

    /// <summary>Star positions of one frame, its number and its time (s; for the drift prediction and allowance), the way of
    /// the field up to then and its unmeasured steps.</summary>
    readonly record struct Ref(IReadOnlyList<StarPoint> Points, int N, double T, Vec2 Path, int Blind);

    readonly StabilityOptions _o;
    readonly Dictionary<string, Ref> _last = new();          // focus key -> latest frame at that focus
    readonly Dictionary<string, Ref> _anchor = new();        // focus key -> latest frame that was used
    readonly Dictionary<string, List<double>> _base = new(); // focus key -> smear values of recent steady frames
    readonly List<double> _raw = new();                      // smear of the last frames, accepted or not
    int _n;                                                  // frame counter
    int _settled;
    bool _disturbed, _jump;
    readonly List<Vec2> _velSamples = new();                // field velocity ("/s) of recent unsmeared frames
    Vec2 _vel;                                               // field drift ("/s): median of _velSamples, rate-limited
    int _velCount;                                           // drift updates since Reset or Restart
    double _velT, _now;                                      // time of the last drift update and of this frame (s)
    readonly List<double> _times = new();                    // times of the recent frames (s): the frame interval
    Vec2 _path;                                              // way of the field so far ("): measured from frame to frame where possible, else velocity
    int _blind;                                              // frame steps of the path that were not measured (other focus, disturbed)
    readonly Dictionary<string, int> _seen = new();          // focus key -> number of its latest frame
    readonly Dictionary<string, int> _back = new();          // focus key -> number of its first frame after it was left for a while

    public StabilityMonitor(StabilityOptions options = null) {
        _o = options ?? StabilityOptions.Default;
        Reset();
    }

    public StabilityOptions Options => _o;

    /// <summary>The user turned a screw ("Turned"): as after a detected jump, every reference shows the field before, so
    /// the references go. The mount's drift goes on: the learnt drift stays as the start value of the prediction and is
    /// learnt anew from the next frames, without the acceleration limit (as after <see cref="Reset"/>), so a slow turn
    /// that was taken for drift is forgotten after three frames (as in the Newton plugin). The smear baseline stays (the
    /// telescope's own; without it the first frame was judged against 0.05 px and dropped). Synthetic test:
    /// experiments/drift_stability.mjs. <see cref="Reset"/> forgets everything (a new measurement).</summary>
    public void Restart() {
        _last.Clear(); _anchor.Clear();
        _settled = _o.SettleFrames;
        _disturbed = false; _jump = false;
        _velSamples.Clear(); _velCount = 0;
    }

    public void Reset() {
        _last.Clear(); _anchor.Clear(); _base.Clear(); _raw.Clear();
        _n = 0;
        _settled = _o.SettleFrames;
        _disturbed = false; _jump = false;
        _velSamples.Clear(); _vel = Vec2.Zero;
        _velCount = 0; _velT = 0; _now = 0; _times.Clear();
        _path = Vec2.Zero; _blind = 0; _seen.Clear(); _back.Clear();
    }

    /// <summary>Frame interval (s): median of the recent intervals; FrameSeconds while there are none.</summary>
    double FrameInterval() {
        if (_times.Count < 2) return _o.FrameSeconds;
        var d = new List<double>(_times.Count - 1);
        for (int i = 1; i < _times.Count; i++) d.Add(_times[i] - _times[i - 1]);
        d.Sort();
        return Math.Max(1e-3, d[d.Count >> 1]);
    }

    /// <summary>Drift = component-wise median of the recent velocity samples (at least 3; with fewer the drift stays: zero
    /// after Reset, the learnt one after Restart), limited to MaxDriftArcsecPerS: a mount drifts smoothly, while a turned
    /// screw or a touch gives single outliers that the median ignores.
    /// After the first DriftFrames updates it may change by at most MaxDriftAccel x (time since the last update).</summary>
    void UpdateVelocity(double T) {
        var prev = _vel;
        if (_velSamples.Count >= 3) {
            double Med(Func<Vec2, double> f) => _velSamples.Select(f).OrderBy(v => v).ElementAt(_velSamples.Count >> 1);
            var v = new Vec2(Med(p => p.X), Med(p => p.Y));
            double len = v.Length, max = _o.MaxDriftArcsecPerS;
            _vel = len > max ? new Vec2(v.X * max / len, v.Y * max / len) : v;
        }
        if (++_velCount > _o.DriftFrames) {
            double a = _o.MaxDriftAccel * Math.Max(T, _now - _velT), dx = _vel.X - prev.X, dy = _vel.Y - prev.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d > a) _vel = new Vec2(prev.X + dx * a / d, prev.Y + dy * a / d);
        }
        _velT = _now;
    }

    public StabilityResult Update(StabilityFrame frame) {
        var o = _o;
        string key = frame.Focus.ToString("F2", CultureInfo.InvariantCulture);
        double asp = frame.ArcsecPerPx;
        int n = ++_n;
        double before = _now, now = _now = double.IsFinite(frame.Time) ? frame.Time : n * o.FrameSeconds;
        _times.Add(now);
        if (_times.Count > 6) _times.RemoveAt(0);
        double T = FrameInterval();
        double tolPx = Math.Max(1.5, 1.2 * o.SteadyArcsec / asp);
        double? ToArc(FieldShiftResult s) => s == null ? null : Math.Sqrt(s.Dx * s.Dx + s.Dy * s.Dy) * asp;
        // references from before this position was left for a while: the way of the field was measured on the other side
        if (_seen.TryGetValue(key, out int lastSeen) && n - lastSeen > o.StaleFrames) _back[key] = n;
        int back = _back.GetValueOrDefault(key);
        bool Stale(Ref r) => r.N < back;
        double Drift(Ref r) => o.DriftArcsec * Math.Max(0, Stale(r) ? _blind - r.Blind : n - r.N - 1);
        double dt = n > 1 ? now - before : 0;
        // shift expected since the reference ("): along the measured way, or along the velocity
        Vec2 Expected(Ref r) => Stale(r) ? new Vec2(_path.X - r.Path.X + _vel.X * dt, _path.Y - r.Path.Y + _vel.Y * dt) : new Vec2(_vel.X * (now - r.T), _vel.Y * (now - r.T));
        double Residual(FieldShiftResult s, Ref r) { var e = Expected(r); return new Vec2(s.Dx * asp - e.X, s.Dy * asp - e.Y).Length; }
        // while the drift is not established the residual is the raw shift: at longer frame intervals than FrameSeconds a
        // drift up to MaxDriftArcsecPerS moves the field further per frame, so that much more may be learnt
        double Learning(Ref r) => _velCount < o.DriftFrames ? o.MaxDriftArcsecPerS * Math.Max(0, now - r.T - (n - r.N) * o.FrameSeconds) : 0;
        // after Restart the prediction uses the drift learnt before the press until three new samples are in. It may be
        // wrong (a slow turn taken for drift, or a periodic error that went on meanwhile), so a shift that fits no drift at
        // all fits too; otherwise its samples would never be learnt and every frame dropped. After Reset the drift is
        // zero until then: both are the same
        double Fit(FieldShiftResult s, Ref r) => _velSamples.Count < 3 ? Math.Min(Residual(s, r), new Vec2(s.Dx * asp, s.Dy * asp).Length) : Residual(s, r);
        bool hasPrev = _last.TryGetValue(key, out var prevRef);
        var prev = hasPrev ? prevRef.Points : null;
        var sPrev = prev != null ? FieldShift.Compute(prev, frame.Points, tolPx + Drift(prevRef) / asp, o.MinMatches, o.MaxPoints) : null;
        var shiftArcsec = ToArc(sPrev);
        // smear baseline of steady frames at this focus (median of the last 6); the first frame at a new focus is judged
        // against the frames of the other focus positions (the seeing smears both sides alike). Before any frame was
        // accepted there is no baseline: then the smear of the last frames is taken. A smear that stays the same is the
        // telescope's own (a strongly comatic field broadens all rims to one side, ~0.7 px on an EdgeHD with 15 tolerances
        // of coma), not a shake; with a fixed guess of 0.05 px such a field was rejected for ever.
        double Med(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToList(); return a.Count > 0 ? a[a.Count >> 1] : double.NaN; }
        double bas = _base.TryGetValue(key, out var bl) && bl.Count > 0 ? Med(bl)
                   : _base.Count > 0 ? Med(_base.Values.SelectMany(x => x))
                   : _raw.Count > 0 ? Med(_raw) : 0.05;
        if (!double.IsFinite(bas)) bas = 0.05;
        if (double.IsFinite(frame.Smear)) { _raw.Add(frame.Smear); if (_raw.Count > 3) _raw.RemoveAt(0); }
        double smearMargin = Math.Max(o.SmearPx, o.SmearArcsec / asp);
        bool smear = double.IsFinite(frame.Smear) && frame.Smear > bas + smearMargin && frame.Smear > o.SmearFactor * bas;
        // learn the drift from this frame's shift, then judge the frame against it. Not from smeared frames, and not from
        // a jump (a turned screw): only shifts within the jump threshold of the current prediction can be drift
        // (an old reference says nothing about the present velocity)
        if (sPrev != null && !smear && !Stale(prevRef) && Fit(sPrev, prevRef) <= o.JumpArcsec + Drift(prevRef) + Learning(prevRef)) {
            double age = Math.Max(1e-3, now - prevRef.T);
            _velSamples.Add(new Vec2(sPrev.Dx * asp / age, sPrev.Dy * asp / age));
            if (_velSamples.Count > o.DriftFrames) _velSamples.RemoveAt(0);
            UpdateVelocity(T);
        }
        // no consistent shift although both frames have stars: the field changed completely
        bool lost = prev != null && sPrev == null && prev.Count >= o.MinMatches && frame.Points.Count >= o.MinMatches;
        bool moving = smear || lost || (sPrev != null && Fit(sPrev, prevRef) > o.SteadyArcsec + Drift(prevRef));
        // a frame with too few stars (cloud) cannot be compared with: the older reference stays
        bool enoughStars = frame.Points.Count >= o.MinMatches;
        // the way of the field: only what calm frames show (a turned screw must stay visible as a jump)
        if (sPrev != null && prevRef.N == n - 1 && !moving && !_disturbed) _path = new Vec2(_path.X + sPrev.Dx * asp, _path.Y + sPrev.Dy * asp);
        else { _path = new Vec2(_path.X + _vel.X * dt, _path.Y + _vel.Y * dt); _blind++; }
        _seen[key] = n;
        var here = new Ref(frame.Points, n, now, _path, _blind);
        if (enoughStars) _last[key] = here;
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
                if (sA == null || Fit(sA, anc) > o.JumpArcsec + Drift(anc)) _jump = true;
            }
            if (_settled >= o.SettleFrames) {
                state = StabilityState.Stable; accept = true; reset = _jump;
                _disturbed = false; _jump = false;
                if (reset) {
                    // every older reference shows the field before the mirror moved (the mount's drift goes on)
                    _anchor.Clear(); _base.Clear(); _last.Clear();
                    if (enoughStars) _last[key] = here;
                }
            } else state = StabilityState.Settling;
        } else {
            state = StabilityState.Stable; accept = true;
        }
        if (accept) {
            if (enoughStars) _anchor[key] = here;
            if (double.IsFinite(frame.Smear)) {
                if (!_base.TryGetValue(key, out var b)) _base[key] = b = new List<double>();
                b.Add(frame.Smear);
                if (b.Count > 6) b.RemoveAt(0);
            }
        }
        return new StabilityResult(state, Math.Min(_settled, o.SettleFrames), o.SettleFrames, shiftArcsec, reason, reset, accept) { DriftArcsecPerFrame = _vel.Length * T };
    }
}
