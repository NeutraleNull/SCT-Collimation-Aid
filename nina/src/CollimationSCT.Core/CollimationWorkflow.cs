// Automatic measuring workflow (drives the focuser), taken over from the RC plugin.
//
//   Phase 1 "measure": the focuser alternates between +d and -d and integrates until the coma and the
//     focal-plane tilt are known to Precision x their tolerance (seeing averages out with ~1/sqrt(time); the scale
//     error of a large coma does not, so it is left out here), with at least MinPerSide and at most MaxPerSide usable
//     frames per side. The maximum counts the frames of phase 1, not the (sliding) measurement window. After MaxFrames
//     frames, usable or not, it ends in any case: with what was measured, or, without a measurement from both sides,
//     as a failure (Failure: the caller stops the run and says why). The focuser never moves on and on.
//   Phase 2 "adjust": the focuser stays on the side the user started on while the secondary screws are being
//     turned (one side gives the coma directly). Once the telescope has been calm for CalmFrames frames (the
//     user is not touching it), the other side is taken in again ("refining"): the tilt and the astigmatism need
//     both sides. When both sides are complete the focuser rests at home (the session keeps the frames of the other
//     side, CollimationSession.KeepSides); every HoldFrames frames the other side is measured anew in one go. Any
//     disturbance sends the focuser back to the home side. Every move of the focuser can shift the primary
//     (moving-mirror focuser), so the rest also spares the measurement.
//   Manual: the user moves the focuser; the workflow does nothing.
// The workflow only decides; the caller moves the focuser and clears the session window on a (re)start.
namespace CollimationSCT.Core;

public enum WorkflowMode { Auto, Manual }

public enum WorkflowPhase { None, Measure, Adjust }

public sealed record WorkflowOptions {
    /// <summary>Usable frames per side before phase 1 may end.</summary>
    public int MinPerSide { get; init; } = 4;
    /// <summary>... and after which it ends in any case (about 80 s at 2 s exposures).</summary>
    public int MaxPerSide { get; init; } = 12;
    /// <summary>Frames of phase 1 in all, dropped and unusable ones too: then it ends or has failed.</summary>
    public int MaxFrames { get; init; } = 48;
    /// <summary>Phase 1 ends when |eComa| and |eT| are below this fraction of the tolerance.</summary>
    public double Precision { get; init; } = 0.25;
    /// <summary>Calm frames in phase 2 before the other side is taken in again.</summary>
    public int CalmFrames { get; init; } = 3;
    /// <summary>Frames at rest in phase 2 before the other side is measured anew (a very slow screw turn is invisible to
    /// the shake protection: without this its frames would stay old for ever).</summary>
    public int HoldFrames { get; init; } = 30;
    /// <summary>Fewer donuts per frame (median): that is why phase 1 failed, whatever the shake protection said.</summary>
    public int MinDonuts { get; init; } = 10;

    public static readonly WorkflowOptions Default = new();
}

/// <summary>Snapshot for UIs and the HTTP interface. Done/Total: phase-1 progress (only in phase 1).</summary>
public sealed record WorkflowStatus(WorkflowMode Mode, WorkflowPhase Phase, int? Done, int? Total, bool Refining,
                                    double Distance, int Home) {
    /// <summary>Phase 1 failed: "donuts" (too few usable ones) or "shake" (the field did not stand still); else null.</summary>
    public string Failure { get; init; }
    public string ModeName => Mode == WorkflowMode.Auto ? "auto" : "manual";
    /// <summary>"measure" | "adjust" | null (manual).</summary>
    public string PhaseName => Phase switch { WorkflowPhase.Measure => "measure", WorkflowPhase.Adjust => "adjust", _ => null };
}

/// <summary>Not thread-safe: use from the measurement loop.</summary>
public sealed class CollimationWorkflow {
    readonly WorkflowOptions _o;

    public WorkflowMode Mode { get; private set; }
    public WorkflowPhase Phase { get; private set; }
    /// <summary>Defocus distance d (mm, positive, at least 0.5).</summary>
    public double Distance { get; private set; }
    /// <summary>Side phase 2 stays on (+1 extrafocal, -1 intrafocal).</summary>
    public int Home { get; private set; } = 1;
    /// <summary>Phase 2: the telescope is calm, the other side is measured again.</summary>
    public bool Refining { get; private set; }
    /// <summary>Phase-1 progress, null outside phase 1 (and before the first frame of phase 1).</summary>
    public (int Done, int Total)? Progress { get; private set; }
    /// <summary>Phase 1 failed (<see cref="WorkflowStatus.Failure"/>): the caller stops the run.</summary>
    public string Failure { get; private set; }
    /// <summary>Phase 2, both sides complete: the focuser rests at home, the session keeps the other side's frames.</summary>
    public bool KeepSides => IsAuto && Phase == WorkflowPhase.Adjust && _refined;
    /// <summary>Frames the session's window holds.</summary>
    public int Window { get; set; } = 20;
    /// <summary>Phase 1: frames so far, frames dropped by the shake protection, median of the donuts per frame.</summary>
    public int Frames { get; private set; }
    public int Dropped { get; private set; }
    public int MedianDonuts { get; private set; }
    readonly List<int> _donuts = new();
    // phase 2: calm frames, frames of this refinement, frames at rest, frames still to take on the other side
    int _calm, _tries, _hold, _renewLeft;
    bool _refined; // both sides complete, the focuser rests at home
    int _last; // side of the last frame (0 = none yet)
    int _seenPlus, _seenMinus; // usable frames per side since the start of phase 1

    public CollimationWorkflow(WorkflowMode mode = WorkflowMode.Auto, WorkflowOptions options = null) {
        _o = options ?? WorkflowOptions.Default;
        Mode = mode;
        Start(2);
    }

    public WorkflowOptions Options => _o;
    public bool IsAuto => Mode == WorkflowMode.Auto;

    /// <summary>(Re)starts phase 1 around the focuser position <paramref name="focusNow"/> (mm from focus): distance
    /// = |focusNow| (at least 0.5 mm), home side = its sign. The caller clears the session window.</summary>
    public void Start(double focusNow) {
        Phase = IsAuto ? WorkflowPhase.Measure : WorkflowPhase.None;
        Distance = Math.Max(0.5, Math.Abs(double.IsFinite(focusNow) ? focusNow : 0));
        Home = focusNow < 0 ? -1 : 1; // phase 2 stays on the side the user started on
        Turned();
        Progress = null;
        _last = 0;
        _seenPlus = _seenMinus = 0;
        Frames = 0; Dropped = 0; MedianDonuts = 0; _donuts.Clear();
        Failure = null;
    }

    /// <summary>Usable frames per side after which a side is complete: the window holds no more.</summary>
    int PerSide => Math.Max(1, Math.Min(_o.MaxPerSide, Window / 2));

    /// <summary>"Neu vermessen": phase 1 at the same distance, same home side.</summary>
    public void Restart() => Start(Home * Distance);

    /// <summary>Auto/manual. Restarts phase 1 around <paramref name="focusNow"/>; the caller clears the window.</summary>
    public void SetMode(WorkflowMode mode, double focusNow) { Mode = mode; Start(focusNow); }

    /// <summary>New measuring distance (assistant action): phase 1 again on the side of <paramref name="focusNow"/>.</summary>
    public void SetDistance(double d, double focusNow) => Start((focusNow < 0 ? -1 : 1) * d);

    static double At(int sgn, double dist) => Math.Floor(sgn * dist * 100 + 0.5) / 100; // JS Math.round(x * 100) / 100

    /// <summary>Focuser position for the next frame (mm); <paramref name="focusNow"/> unchanged in manual mode.
    /// <paramref name="countPlus"/>/<paramref name="countMinus"/>: frames with donut samples per side in the window.</summary>
    public double NextFocus(int countPlus, int countMinus, double focusNow) {
        if (!IsAuto || Failure != null) return focusNow;
        if (Phase == WorkflowPhase.Adjust && !Refining) return At(Home, Distance);
        if (Phase == WorkflowPhase.Adjust && _renewLeft > 0) return At(-Home, Distance);
        // both sides: the one with fewer usable frames; on a tie the other side than last time
        int sgn = countPlus == countMinus ? -(_last != 0 ? _last : -Home) : countPlus < countMinus ? 1 : -1;
        return At(sgn, Distance);
    }

    /// <summary>A screw was turned and the window cleared: phase 2 starts over on the home side (phase 1 just goes on).</summary>
    public void Turned() {
        _calm = 0;
        Refining = _refined = false;
        _tries = _hold = _renewLeft = 0;
    }

    /// <summary>After each frame. <paramref name="r"/>: the session result of that frame; countPlus/Minus: window
    /// counts after it; focus: that frame's position.</summary>
    public void Update(SessionResult r, int countPlus, int countMinus, double focus) {
        if (!IsAuto || Failure != null) return;
        _last = focus < 0 ? -1 : 1;
        if (Phase == WorkflowPhase.Measure) UpdateMeasure(r, countPlus, countMinus, focus);
        else UpdateAdjust(r, Home > 0 ? countPlus : countMinus, Home > 0 ? countMinus : countPlus);
    }

    void UpdateMeasure(SessionResult r, int countPlus, int countMinus, double focus) {
        var o = _o;
        int min = Math.Min(o.MinPerSide, PerSide);
        bool accepted = r.Stability?.Accept != false;
        Frames++;
        if (!accepted) Dropped++;
        _donuts.Add(r.Stats?.Used ?? 0);
        // usable frames of phase 1 per side (the window may hold fewer: it slides)
        if (accepted && (r.Stats == null || r.Stats.Used > 0)) { if (focus < 0) _seenMinus++; else _seenPlus++; }
        int n = countPlus + countMinus, seen = _seenPlus + _seenMinus;
        bool both = r.MeasMode == "both";
        // statistical errors (fit and seeing floor; the scale error of a large coma does not fall with time)
        double E(double[] e) => e != null ? Hyp(e[0], e[1]) : double.PositiveInfinity;
        var tol = r.Tol;
        // frames still needed: errors fall with 1/sqrt(n)
        double f = both && tol != null
            ? Math.Max(1, Math.Max(Sq(E(r.EComaFit ?? r.EComa) / (o.Precision * tol.Coma)), Sq(E(r.ET) / (o.Precision * tol.T))))
            : double.PositiveInfinity;
        double need = n * f; // NaN for n = 0 (JS shows NaN there; here the minimum)
        int total = (int)Math.Min(2 * o.MaxPerSide, Math.Max(2 * o.MinPerSide, double.IsNaN(need) ? 0 : Math.Ceiling(need)));
        Progress = (Math.Min(seen, total), total);
        bool enough = Math.Min(countPlus, countMinus) >= min && both, over = Frames >= o.MaxFrames;
        if (enough && (f <= 1 || Math.Min(_seenPlus, _seenMinus) >= o.MaxPerSide || over)) { Phase = WorkflowPhase.Adjust; Progress = null; _calm = 0; }
        else if (over) {
            // plenty of donuts, but many frames dropped (each gust also restarts the window): the field did not stand still
            MedianDonuts = _donuts.OrderBy(v => v).ElementAt(_donuts.Count >> 1);
            Failure = MedianDonuts >= o.MinDonuts && 4 * Dropped > Frames ? "shake" : "donuts";
        }
    }

    /// <param name="home">usable frames on the home side</param>
    /// <param name="other">... and on the other side</param>
    void UpdateAdjust(SessionResult r, int home, int other) {
        var o = _o;
        int full = PerSide, min = Math.Min(o.MinPerSide, full);
        // count calm frames; touching the telescope ends the rest and the excursions to the other side
        if (r.Stability is not { State: Stability.StabilityState.Stable, Reset: false }) { Turned(); return; }
        if (++_calm < o.CalmFrames) return;
        if (!_refined) {
            // take in the other side until both are complete (or it does not work: rest anyway)
            Refining = Math.Min(home, other) < full && _tries++ < 2 * full;
            if (!Refining) { _refined = true; _hold = 0; }
        } else if (_renewLeft > 0) {
            if (--_renewLeft == 0) {
                Refining = false;
                _hold = 0;
                // a cloud during the renewal: its empty frames have pushed the good ones out
                if (other < min) { _refined = false; _tries = 0; }
            }
        } else if (++_hold >= o.HoldFrames) {
            _renewLeft = Math.Max(min, other);
            Refining = true;
        }
    }

    static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);
    static double Sq(double v) => v * v;

    public WorkflowStatus Status() => new(Mode, Phase, Progress?.Done, Progress?.Total, Refining, Distance, Home) { Failure = Failure };
}
