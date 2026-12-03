// Stateful measurement (SCT): collects frames (any focus positions), picks the measurement mode and produces the
// secondary screw advice. Port of core/measure.js (measureField) plus the session logic of the RC plugin: shake
// protection on every frame, a window of recent frames, the advisor tips.
//   both sides in the window: coma (hole field with field coma and quadratic terms), field-linear and constant
//     astigmatism, focal-plane tilt, field curvature; the coma of each side alone (mirror shift shows as a difference);
//     the orientation of the focus sides (a reversed focuser is noticed and corrected)
//   one side: the coma only. The holder sits at the aperture stop, its shadow hardly moves (G ~ 0.001-0.03 against
//     0.23 in an RC): the constant hole offset is the coma, no calibration needed. The tilt needs both sides (one side:
//     up to several tolerances wrong on a classic SCT, study section 4).
//   SidesKnown = false (manual focusing without a focuser): every frame is used as one side, coma only.
// This is the API used by the NINA plugin, its HTTP interface and the tests.
using CollimationSCT.Core.Analysis;
using CollimationSCT.Core.Fit;
using CollimationSCT.Core.Optics;
using CollimationSCT.Core.Solver;
using CollimationSCT.Core.Stability;

namespace CollimationSCT.Core;

public sealed class DonutOverlay { public double X, Y, R, Ix, Iy, Ir; public double[] E2; }

public sealed class SessionResult {
    public int FrameNo, WindowFrames;
    public double Focus;
    /// <summary>"both" | "single" | null (not enough donuts yet).</summary>
    public string MeasMode;
    public FrameStats Stats;
    public List<DonutOverlay> Donuts = new();
    /// <summary>Coma at the sensor centre as the donut hole offset (mm) and its error (with the error floors).</summary>
    public double[] Coma, EComa;
    /// <summary>The part of <see cref="EComa"/> that falls with more frames (fit error and seeing floor, without the
    /// scale error that grows with the coma): what the workflow integrates down.</summary>
    public double[] EComaFit;
    /// <summary>Coma-free point of a classic SCT (mm on the sensor, -coma / k) and its error; null for an aplanat or
    /// when the field coma was not measured significantly.</summary>
    public double[] ComaFree, EComaFree;
    /// <summary>Focal-plane tilt (rad) and its error; both sides only.</summary>
    public double[] T, ET;
    /// <summary>Field-linear astigmatism (rim harmonic per mm, complex) and constant astigmatism (mm); both sides only.</summary>
    public double[] Beta, EBeta, Gamma, EGamma;
    /// <summary>Design astigmatism (rim harmonic per mm^2) and its ratio to the model.</summary>
    public double Alpha;
    public double? AlphaRatio;
    /// <summary>Field coma (hole offset per mm of field) and its error; KIsoModel: that of the selected design.</summary>
    public double KIso, EK, KIsoModel;
    public double Curv, ECurv, CornerDefocusMM;
    public double? FocusMeasured;
    /// <summary>Both sides: the coma of each side alone (extrafocal, intrafocal; mm) and their difference in coma
    /// tolerances (mirror shift between the sides; null if a side had too few donuts).</summary>
    public double[] ComaExtra, ComaIntra;
    public double? SideComaDiffTol;
    /// <summary>Field shift between the latest frames of the two focus sides (arcsec): the image moves when the primary
    /// is moved for focusing (mirror shift). Null until both sides were seen.</summary>
    public double? SideShiftArcsec;
    public Estimate Estimate;
    public Correction Advice;
    /// <summary>Tips in <see cref="CollimationSession.Lang"/>; <see cref="TipsFor"/> for another language.</summary>
    public List<AdvisorTip> Tips = new();
    /// <summary>Tips per language ("de", "en").</summary>
    public Dictionary<string, List<AdvisorTip>> TipsByLang = new();
    public Tolerances Tol;
    /// <summary>Shake protection verdict for this frame (Accept = false: the frame was not added to the window).</summary>
    public StabilityResult Stability;
    /// <summary>Both-side fit: orientation of the focus sides, about +1 (or -1 before the sides were turned round), and
    /// its error.</summary>
    public double? Orientation, EOrientation;
    /// <summary>This frame's both-side fit showed that every frame carried the wrong side: the session turned its
    /// window round (<see cref="CollimationSession.FocusSign"/> is now -1, or +1 again).</summary>
    public bool SidesSwapped;
    /// <summary><see cref="CollimationSession.FocusSign"/> after this frame.</summary>
    public int FocusSign = 1;

    public List<AdvisorTip> TipsFor(string lang) =>
        TipsByLang.TryGetValue(AdvisorTexts.Normalize(lang), out var t) ? t : Tips;
}

/// <summary>Not thread-safe: call AddFrame / Reset / ClearWindow / SetScope / ReleaseBuffers from one thread at a time
/// (ReleaseBuffers only between frames, never while AddFrame runs).</summary>
public sealed class CollimationSession {
    /// <summary>|focus| below this (mm) counts as "in focus": no donuts, only the defocus tip.</summary>
    public const double NearFocusMM = 0.5;
    /// <summary>The window is turned round when the orientation is below -this and significant (<see cref="FlipSignif"/>).</summary>
    public const double FlipBelow = 0.5, FlipSignif = 2.5;
    /// <summary>Frames per focus side before the coma of the two sides is compared (mirror-shift check).</summary>
    public const int MinSideFrames = 4;
    static readonly string[] Langs = { "de", "en" };

    public ScopeConfig Scope { get; private set; }

    int _window = 20;
    /// <summary>Number of most recent frames used for the estimate (at least 1).</summary>
    public int Window { get => _window; set => _window = Math.Max(1, value); }
    string _target = "secondary";
    /// <summary>"secondary": coma only; "tilter": also the camera tilter (from both-side windows).</summary>
    public string Target { get => _target; set => _target = value == "tilter" ? "tilter" : "secondary"; }
    /// <summary>How the secondary turns are spread over the screws, and which way tightening moves the secondary.</summary>
    public TurnMode TurnMode { get; set; } = TurnMode.Balanced;
    public bool TightenTowardsSky { get; set; } = true;
    /// <summary>Focal-length factor of a reducer (1 = none). The scope model is the telescope itself; the caller maps the
    /// sensor into its focal plane (pixel / factor). Used for the tilter turns and to leave the field curvature out of
    /// the focus-side check (a reducer-corrector flattens the field).</summary>
    public double ReducerFactor { get; set; } = 1;
    public double SeeingFwhmArcsec { get; set; } = 2.5;
    double _designSeeing = 2;
    /// <summary>Seeing (arcsec) the tolerances are designed for; a change rescales them.</summary>
    public double DesignSeeingArcsec {
        get => _designSeeing;
        set {
            if (!(value > 0) || value == _designSeeing) return;
            _designSeeing = value;
            if (_tol != null) _tol = CollimationSolver.Rescale(_tol, value);
        }
    }
    /// <summary>Language of <see cref="SessionResult.Tips"/> ("de" | "en").</summary>
    public string Lang { get; set; } = "de";

    /// <summary>Shake protection (one per session; compares frames taken at the same focus).</summary>
    public StabilityMonitor Stability { get; } = new();

    /// <summary>The focus side passed to AddFrame is real (focuser). False (manual focusing without a focuser): every
    /// frame is used as one side; only the coma is measured.</summary>
    public bool SidesKnown { get; set; } = true;
    /// <summary>+1, or -1 once a both-side window showed that the sides passed to AddFrame are swapped (focuser
    /// direction reversed). Applied to every later frame of this session.</summary>
    public int FocusSign { get; private set; } = 1;

    ModelJacobian _j; double[] _g; Tolerances _tol; Truth _design;
    /// <summary>Tolerances of the current model (design seeing <see cref="DesignSeeingArcsec"/>).</summary>
    public Tolerances Tol => _tol;
    /// <summary>The aligned design as the ray tracer sees it (field coma, curvature, shadow parallax).</summary>
    public Truth Design => _design;
    public ModelJacobian Jacobian => _j;
    readonly List<(int Id, double Focus, double Exp, List<DonutSample> Samples, FrameStats Stats)> _frames = new();
    int _frameNo;
    /// <summary>Star positions of the latest frame on each side (index 0: extrafocal, 1: intrafocal), for the field
    /// shift between the sides.</summary>
    readonly List<StarPoint>[] _sidePoints = new List<StarPoint>[2];
    double? _sideShift;
    int _lastSide; // side index of the latest usable frame, -1: none
    /// <summary>The coma of each side alone as last compared (see <see cref="KeepSides"/>).</summary>
    (double[] Extra, double[] Intra)? _sideComa;
    /// <summary>Working memory of the frame analysis, reused from frame to frame (see <see cref="FrameBuffers"/>).</summary>
    readonly FrameBuffers _buffers = new();

    public CollimationSession(ScopeConfig scope) { SetScope(scope); }

    /// <summary>Recomputes the optical model (design and Jacobian: well under a second). Call when telescope / camera
    /// settings change. Drops the frames.</summary>
    public void SetScope(ScopeConfig scope) {
        Scope = scope;
        _design = new SCTelescope(scope).ComputeTruth(n: 5);
        _j = CollimationSolver.Jacobian(scope);
        _g = FieldFit.TheoryG(scope);
        _tol = CollimationSolver.Tolerances(scope, 2, _design);
        if (_designSeeing != 2) _tol = CollimationSolver.Rescale(_tol, _designSeeing);
        FocusSign = 1;
        Reset();
    }

    /// <summary>New screw positions (they do not change the optics, only the screw turns): keeps the model.</summary>
    public void SetScrews(Screws secondary, Screws tilter) {
        Scope = Scope with { SecondaryScrews = secondary, TilterScrews = tilter };
    }

    /// <summary>Forget a side flip found earlier (<see cref="FocusSign"/> = 1): a new run, or the focuser direction
    /// setting changed. The window keeps its frames; clear it too when they carry the old sides.</summary>
    public void ResetFocusSign() { FocusSign = 1; }

    /// <summary>Forget all frames and the whole shake-protection history (a new measurement).</summary>
    public void Reset() { ClearWindow(); Stability.Reset(); }

    /// <summary>The user turned a screw: forget the frames and the shake protection's references, keep the learnt drift of
    /// the mount.</summary>
    public void Restart() { ClearWindow(); Stability.Restart(); }

    /// <summary>Forget the frames only (new measurement window, e.g. phase 1 restarted).</summary>
    public void ClearWindow() { _frames.Clear(); _sidePoints[0] = _sidePoints[1] = null; _lastSide = -1; _sideShift = null; _sideComa = null; }

    /// <summary>Automatic workflow at rest on one side (<see cref="CollimationWorkflow.KeepSides"/>): a full window drops
    /// frames of the side with more of them, so that the other side is not pushed out. The sides are of different age
    /// then: the coma of the two sides is not compared anew (an unnoticed slow turn would look like a mirror shift).</summary>
    public bool KeepSides { get; set; }

    /// <summary>Index of the frame that leaves the full window: the oldest one; with <see cref="KeepSides"/> the oldest
    /// one of the side with more frames.</summary>
    int Oldest() {
        if (!KeepSides) return 0;
        int a = _frames.Count(f => Math.Sign(f.Focus) == 1), b = _frames.Count(f => Math.Sign(f.Focus) == -1);
        return a == b ? 0 : Math.Max(0, _frames.FindIndex(f => Math.Sign(f.Focus) == (a > b ? 1 : -1)));
    }

    /// <summary>Hands the frame analysis' working memory back (about three frame-sized float arrays) when no frames are
    /// coming for a while, e.g. after a run stopped. The next frame allocates it again.</summary>
    public void ReleaseBuffers() => _buffers.Release();

    /// <summary>Frames in the window with donut samples on this side of focus (sign +1 or -1).</summary>
    public int AcceptedFrames(int sign) => _frames.Count(f => f.Samples.Count > 0 && Math.Sign(f.Focus) * FocusSign == sign);

    public double PixMM => Scope.Pixel * Scope.Bin * 1e-3;
    double ArcsecPerPx => 206265 * PixMM / Scope.F;

    /// <param name="focusMM">focus of this frame (mm, + = extrafocal) as the caller sees it (with
    /// <see cref="SidesKnown"/> false only its size is used)</param>
    /// <param name="timeS">start of the exposure (s, any steady clock), for the shake protection's drift limit; null: the
    /// frames are taken as <see cref="StabilityOptions.FrameSeconds"/> apart</param>
    public SessionResult AddFrame(float[] data, int width, int height, double focusMM, double exposureS, double? timeS = null) {
        bool nearFocus = Math.Abs(focusMM) < NearFocusMM;
        var an = DonutAnalyzer.AnalyseFrame(data, width, height, buffers: _buffers);
        double fc = SidesKnown ? focusMM : Math.Abs(focusMM);
        var res = new SessionResult { FrameNo = _frameNo + 1, Focus = fc, Stats = an.Stats, Tol = _tol, KIsoModel = _design.KIso };
        foreach (var d in an.Items) res.Donuts.Add(new DonutOverlay { X = d.Outer.Cx, Y = d.Outer.Cy, R = d.Outer.R, Ix = d.Inner.Cx, Iy = d.Inner.Cy, Ir = d.Inner.R, E2 = d.Outer.M2 ? d.Outer.E2 : null });
        // shake protection: drop frames while the telescope moves; restart when the field jumped. Keyed by the
        // caller's focus: it does not change when FocusSign flips.
        var points = FieldShift.FramePoints(an);
        var stab = Stability.Update(new StabilityFrame(fc, points, an.Stats.EdgeSmear, ArcsecPerPx) { Time = timeS ?? double.NaN });
        if (stab.Reset) ClearWindow();
        double f = fc * FocusSign;
        var samples = nearFocus || !stab.Accept ? new List<DonutSample>() : FieldFit.DonutSamples(an, _frameNo, f, PixMM);
        if (stab.Accept) {
            _frames.Add((_frameNo, f, exposureS, samples, an.Stats));
            // field shift against the latest frame of the other side (mirror shift when the primary focuses): only right
            // after the change of sides. Later (the focuser rests on one side) the mount's drift would count as a shift
            if (SidesKnown && !nearFocus && samples.Count > 0) {
                int me = f > 0 ? 0 : 1;
                var other = _sidePoints[1 - me];
                if (other != null && _lastSide == 1 - me && SideShift(other, points, width, height) is double sh) _sideShift = sh * ArcsecPerPx;
                _sidePoints[me] = points;
                _lastSide = me;
            }
        }
        res.Stability = stab;
        _frameNo++;
        while (_frames.Count > Window) _frames.RemoveAt(Oldest());
        res.WindowFrames = _frames.Count;
        Evaluate(res);
        // the both-side fit shows that every frame carried the wrong side: turn the window round and fit again
        if (SidesKnown && res.Orientation is double o && o < -FlipBelow && res.EOrientation is double eo && -o > FlipSignif * eo) {
            FocusSign = -FocusSign;
            for (int i = 0; i < _frames.Count; i++) {
                var fr = _frames[i];
                _frames[i] = (fr.Id, -fr.Focus, fr.Exp, fr.Samples.Select(x => x with { Sigma = -x.Sigma }).ToList(), fr.Stats);
            }
            (_sidePoints[0], _sidePoints[1]) = (_sidePoints[1], _sidePoints[0]);
            if (_lastSide >= 0) _lastSide = 1 - _lastSide;
            _sideComa = null;
            Evaluate(res);
            res.SidesSwapped = true;
        }
        res.FocusSign = FocusSign;
        // tips about the defocus: on the physical side (the user reads "move in / out"); their DefocusMM carries that
        // sign too, callers use its size
        double fPhys = fc * FocusSign;
        var recent = _frames.Where(x => x.Focus == fPhys).TakeLast(4).Select(x => new FrameRecord(x.Stats, x.Focus, x.Exp)).ToList();
        foreach (var lang in Langs) {
            res.TipsByLang[lang] = Advisor.Advise(recent, new AdvisorContext {
                N = Scope.F / Scope.D, PixMM = PixMM, SeeingFwhmPx = SeeingFwhmArcsec / ArcsecPerPx,
                FocusNow = fPhys, MeasMode = res.MeasMode, TolComa = _tol.Coma, NearFocus = nearFocus, SidesKnown = SidesKnown,
                Lang = lang, Type = Scope.Type,
                Optics = res.MeasMode == "both" && res.Gamma != null
                    ? new OpticsDiag(res.Gamma, res.EGamma, _tol.Gamma, res.Beta, res.EBeta, _tol.Beta, res.KIso, res.EK, res.KIsoModel, _tol.RCorner, _tol.Coma)
                    : null,
                SideComaDiffTol = res.SideComaDiffTol, SideShiftArcsec = res.SideShiftArcsec, FocusPrimary = Scope.FocusPrimary,
            });
        }
        res.Tips = res.TipsFor(Lang);
        return res;
    }

    static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);

    /// <summary>Field shift (px) at the sensor centre between a frame of one focus side and one of the other. The
    /// donuts of the two sides are not at the same places: the chief rays are not parallel to the axis, so the field
    /// is scaled by about 1 +- defocus / (exit pupil distance), 1-2 % at +-3 mm. A pure translation (FieldShift) does
    /// not fit; this finds the pairs with a generous vote, then fits scale and translation about the sensor centre.
    /// Null without at least 6 matched stars.</summary>
    internal static double? SideShift(IReadOnlyList<StarPoint> a, IReadOnlyList<StarPoint> b, int width, int height) {
        double cx = width / 2.0, cy = height / 2.0, rmax = Math.Sqrt(cx * cx + cy * cy);
        double tol = 3 + 0.03 * rmax;
        var sh = FieldShift.Compute(a, b, tolPx: tol);
        if (sh == null) return null;
        var A = a.OrderByDescending(p => p.W).Take(40).ToList();
        var pairs = new List<(double ax, double ay, double bx, double by)>();
        foreach (var p in A) {
            StarPoint? best = null; double bd = tol * tol;
            foreach (var q in b) {
                double dx = q.X - p.X - sh.Dx, dy = q.Y - p.Y - sh.Dy, d2 = dx * dx + dy * dy;
                if (d2 < bd) { bd = d2; best = q; }
            }
            if (best is StarPoint m) pairs.Add((p.X - cx, p.Y - cy, m.X - cx, m.Y - cy));
        }
        double[] Fit(List<(double ax, double ay, double bx, double by)> ps) {
            // b = s a + t: unknowns s, tx, ty
            var rows = new List<double[]>(); var rhs = new List<double>();
            foreach (var (ax, ay, bx, by) in ps) { rows.Add(new[] { ax, 1, 0 }); rhs.Add(bx); rows.Add(new[] { ay, 0, 1 }); rhs.Add(by); }
            return LinAlg.Lstsq(rows, rhs);
        }
        if (pairs.Count < 6) return null;
        var x = Fit(pairs);
        // one robust pass: drop pairs more than 2 px off the fit
        var keep = pairs.Where(p => Hyp(p.bx - x[0] * p.ax - x[1], p.by - x[0] * p.ay - x[2]) < 2).ToList();
        if (keep.Count < 6) return null;
        x = Fit(keep);
        return double.IsFinite(x[1]) && double.IsFinite(x[2]) ? Hyp(x[1], x[2]) : null;
    }

    /// <summary>Coma error per component: fit error, seeing floor and scale error (see <see cref="CollimationSolver.ComaSys"/>).</summary>
    static double[] ComaErr(double[] e, double[] c) {
        double rel = CollimationSolver.ComaRel * Hyp(c[0], c[1]) / CollimationSolver.ComaCal;
        return e.Select(v => Math.Max(Math.Sqrt(Sq(v / CollimationSolver.ComaCal) + Sq(CollimationSolver.ComaSys) + rel * rel), 0.05e-3)).ToArray();
    }
    /// <summary>The error of each screw turn (deg) from the covariance of the estimate: the turns are linear in the
    /// controls, turn i = g_i . controls, so sigma_i^2 = g_i' Cov g_i. "Tighten only" keeps one screw (the one the
    /// balanced correction loosens most) and turns the others by their difference to it.</summary>
    public static void TurnErrors(ScopeConfig scope, Estimate est, Correction adv, TurnMode mode, bool towardsSky, double reducer) {
        var ctl = est.Controls; var cov = est.Cov;
        if (ctl == null || cov == null) return;
        // the turns per unit of each control (balanced; the secondary turns do not depend on the camera and vice versa)
        var unit = ctl.Select(c => CollimationSolver.Correction(scope, ctl.ToDictionary(k => k, k => k == c ? 1.0 : 0.0), TurnMode.Balanced, towardsSky, reducer)).ToArray();
        int? keep = null;
        if (mode == TurnMode.TightenOnly) {
            var bal = CollimationSolver.Correction(scope, est.Est, TurnMode.Balanced, towardsSky, reducer).Secondary;
            keep = Enumerable.Range(0, bal.Count).MinBy(i => bal[i].Deg);
        }
        double Sigma(Func<Correction, List<ScrewAdvice>> part, int i, int? fixedScrew) {
            double G(int a) { var l = part(unit[a]); return l == null ? 0 : l[i].Deg - (fixedScrew is int k ? l[k].Deg : 0); }
            double v = 0;
            for (int a = 0; a < ctl.Length; a++) for (int b = 0; b < ctl.Length; b++) v += G(a) * cov[a][b] * G(b);
            return Math.Sqrt(Math.Max(v, 0));
        }
        for (int i = 0; i < adv.Secondary.Count; i++) adv.Secondary[i].ErrDeg = Sigma(c => c.Secondary, i, keep);
        if (adv.Tilter != null) for (int i = 0; i < adv.Tilter.Count; i++) adv.Tilter[i].ErrDeg = Sigma(c => c.Tilter, i, null);
    }

    /// <summary>Coma error without the scale error (see <see cref="SessionResult.EComaFit"/>).</summary>
    static double[] ComaErrFit(double[] e) =>
        e.Select(v => Math.Max(Math.Sqrt(Sq(v / CollimationSolver.ComaCal) + Sq(CollimationSolver.ComaSys)), 0.05e-3)).ToArray();
    static double Sq(double v) => v * v;

    /// <summary>Fits the window (session orientation) and fills the measurement part of <paramref name="res"/>.</summary>
    void Evaluate(SessionResult res) {
        res.MeasMode = null; res.Coma = res.EComa = res.EComaFit = res.ComaFree = res.EComaFree = res.T = res.ET = null;
        res.Beta = res.EBeta = res.Gamma = res.EGamma = null; res.AlphaRatio = null; res.FocusMeasured = null;
        res.ComaExtra = res.ComaIntra = null; res.SideComaDiffTol = null; res.Orientation = res.EOrientation = null;
        res.Estimate = null; res.Advice = null; res.SideShiftArcsec = _sideShift;
        var all = _frames.SelectMany(f => f.Samples).ToList();
        if (all.Count <= 20) return;
        int sides = _frames.Where(f => f.Samples.Count > 0).Select(f => Math.Sign(f.Focus)).Distinct().Count();
        var sf = FieldFit.FitSizeField(all, Scope);
        if (sf == null) return;
        double kIso, eK;
        if (sides == 2) {
            var hf = FieldFit.FitHoleField(all, Scope);
            var af = FieldFit.FitAstigField(all);
            if (hf == null || af == null) return;
            res.MeasMode = "both";
            res.Coma = hf.C0.Select(v => v / CollimationSolver.ComaCal).ToArray();
            res.EComa = ComaErr(hf.EC0, hf.C0);
            res.EComaFit = ComaErrFit(hf.EC0);
            kIso = hf.KIso; eK = hf.EK;
            res.T = sf.T; res.ET = sf.ET.Select(e => Math.Max(e, 2e-5)).ToArray();
            res.Curv = sf.Curv; res.ECurv = sf.ECurv;
            res.CornerDefocusMM = -sf.Curv * _tol.RCorner * _tol.RCorner;
            res.Beta = af.Beta; res.EBeta = af.EBeta; res.Gamma = af.Gamma; res.EGamma = af.EGamma;
            res.Alpha = af.Alpha; res.AlphaRatio = _tol.Alpha != 0 ? af.Alpha / _tol.Alpha : null;
            (res.Orientation, res.EOrientation) = Orientation(hf, sf);
            // the coma of each side alone: they differ when the primary moved between the sides (mirror shift). Not at
            // rest: the sides are of different age then
            if (!KeepSides || _sideComa == null) {
                OneSideComa(1, out var extra);
                OneSideComa(-1, out var intra);
                _sideComa = (extra, intra);
            }
            (res.ComaExtra, res.ComaIntra) = _sideComa.Value;
            if (res.ComaExtra != null && res.ComaIntra != null)
                res.SideComaDiffTol = Hyp(res.ComaExtra[0] - res.ComaIntra[0], res.ComaExtra[1] - res.ComaIntra[1]) / _tol.Coma;
        } else {
            var hf = FieldFit.FitHoleFieldOneSide(all, Scope, _g);
            if (hf == null) return;
            res.MeasMode = "single";
            res.Coma = hf.D0.Select(v => v / CollimationSolver.ComaCal).ToArray();
            res.EComa = ComaErr(hf.ED0, hf.D0);
            res.EComaFit = ComaErrFit(hf.ED0);
            kIso = hf.KIso; eK = hf.EK;
        }
        res.KIso = kIso; res.EK = eK;
        // coma-free point of a classic SCT: where the field coma cancels the coma at the centre
        if (_tol.HasComaFree && Math.Abs(kIso) > 4 * eK) {
            res.ComaFree = res.Coma.Select(c => -c / kIso).ToArray();
            res.EComaFree = res.EComa.Select((e, i) => Hyp(e / kIso, res.ComaFree[i] * eK / kIso)).ToArray();
        }
        if (sf.Focus.Count > 0) res.FocusMeasured = sf.Focus[^1].Focus * FocusSign;
        var meas = new Measurement { Coma = res.Coma, EComa = res.EComa, T = res.T, ET = res.ET };
        var est = CollimationSolver.Estimate(_j, meas, Target);
        res.Estimate = est;
        res.Advice = CollimationSolver.Correction(Scope, est.Est, TurnMode, TightenTowardsSky, ReducerFactor);
        TurnErrors(Scope, est, res.Advice, TurnMode, TightenTowardsSky, ReducerFactor);

        void OneSideComa(int sign, out double[] coma) {
            coma = null;
            var frames = _frames.Where(fr => fr.Samples.Count > 0 && Math.Sign(fr.Focus) == sign).ToList();
            // a side from one or two frames scatters by up to a tolerance (ground-layer seeing moves all holes of a frame
            // together): compare the sides only from MinSideFrames on, else the mirror-shift check warns falsely
            if (frames.Count < MinSideFrames) return;
            var one = frames.SelectMany(fr => fr.Samples).ToList();
            if (one.Count <= 20) return;
            var fo = FieldFit.FitHoleFieldOneSide(one, Scope, _g);
            if (fo != null) coma = fo.D0.Select(v => v / CollimationSolver.ComaCal).ToArray();
        }
    }

    /// <summary>Orientation of the focus sides (+1 right, -1 every frame on the wrong side) and its error, from the two
    /// sigma-odd signatures the design predicts: the holder shadow parallax G and the field curvature. Each is used
    /// with its own error; null when neither is measurable (a weak signature, e.g. G of an aplanat).</summary>
    (double?, double?) Orientation(HoleFieldResult hf, SizeFieldResult sf) {
        double sw = 0, swx = 0;
        double gg = _g.Sum(v => v * v);
        if (gg > 1e-8 && hf.CovG != null) {
            double o = FieldFit.FocusOrientation(hf.G, _g), e = FieldFit.FocusOrientationErr(hf.CovG, _g);
            if (double.IsFinite(o) && e > 0 && double.IsFinite(e)) { sw += 1 / (e * e); swx += o / (e * e); }
        }
        // the size fit's quadratic term is the defocus offset of the donuts, minus the focal-surface curvature
        if (Math.Abs(ReducerFactor - 1) < 1e-6 && Math.Abs(_design.Curv) > 1e-6 && sf.ECurv > 0) {
            double o = -sf.Curv / _design.Curv, e = sf.ECurv / Math.Abs(_design.Curv);
            if (double.IsFinite(o) && double.IsFinite(e)) { sw += 1 / (e * e); swx += o / (e * e); }
        }
        if (sw <= 0) return (null, null);
        return (swx / sw, 1 / Math.Sqrt(sw));
    }
}
