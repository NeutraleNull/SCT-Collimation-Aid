// Automatic measuring workflow (drives the focuser), taken over from the RC plugin.
//
//   Phase 1 "measure": the focuser alternates between +d and -d and integrates until the coma and the
//     focal-plane tilt are known to Precision x their tolerance (seeing averages out with ~1/sqrt(time); the scale
//     error of a large coma does not, so it is left out here), with at least MinPerSide and at most MaxPerSide usable
//     frames per side. The maximum counts the frames of phase 1, not the (sliding) measurement window.
//   Phase 2 "adjust": the focuser stays on the side the user started on while the secondary screws are being
//     turned (one side gives the coma directly). Once the telescope has been calm for CalmFrames frames (the
//     user is not touching it), the other side is taken in again ("refining"): the tilt and the astigmatism need
//     both sides. Any disturbance sends the focuser back to the home side.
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
    /// <summary>Phase 1 ends when |eComa| and |eT| are below this fraction of the tolerance.</summary>
    public double Precision { get; init; } = 0.25;
    /// <summary>Calm frames in phase 2 before the other side is taken in again.</summary>
    public int CalmFrames { get; init; } = 3;

    public static readonly WorkflowOptions Default = new();
}

/// <summary>Snapshot for UIs and the HTTP interface. Done/Total: phase-1 progress (only in phase 1).</summary>
public sealed record WorkflowStatus(WorkflowMode Mode, WorkflowPhase Phase, int? Done, int? Total, bool Refining,
                                    double Distance, int Home) {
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
    int _calm;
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
        _calm = 0;
        Refining = false;
        Progress = null;
        _last = 0;
        _seenPlus = _seenMinus = 0;
    }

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
        if (!IsAuto) return focusNow;
        if (Phase == WorkflowPhase.Adjust && !Refining) return At(Home, Distance);
        // both sides: the one with fewer usable frames; on a tie the other side than last time
        int sgn = countPlus == countMinus ? -(_last != 0 ? _last : -Home) : countPlus < countMinus ? 1 : -1;
        return At(sgn, Distance);
    }

    /// <summary>After each frame. <paramref name="r"/>: the session result of that frame; countPlus/Minus: window
    /// counts after it; focus: that frame's position.</summary>
    public void Update(SessionResult r, int countPlus, int countMinus, double focus) {
        if (!IsAuto) return;
        _last = focus < 0 ? -1 : 1;
        var o = _o;
        if (Phase == WorkflowPhase.Measure) {
            // usable frames of phase 1 per side (the window may hold fewer: it slides)
            if (r.Stability?.Accept != false && (r.Stats == null || r.Stats.Used > 0)) { if (focus < 0) _seenMinus++; else _seenPlus++; }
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
            bool enough = Math.Min(countPlus, countMinus) >= o.MinPerSide && both;
            if (enough && (f <= 1 || Math.Min(_seenPlus, _seenMinus) >= o.MaxPerSide)) { Phase = WorkflowPhase.Adjust; Progress = null; _calm = 0; }
            return;
        }
        // phase 2: count calm frames; touching the telescope ends the excursions to the other side
        if (r.Stability is { State: Stability.StabilityState.Stable, Reset: false }) _calm++;
        else _calm = 0;
        Refining = _calm >= o.CalmFrames;
    }

    static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);
    static double Sq(double v) => v * v;

    public WorkflowStatus Status() => new(Mode, Phase, Progress?.Done, Progress?.Total, Refining, Distance, Home);
}
