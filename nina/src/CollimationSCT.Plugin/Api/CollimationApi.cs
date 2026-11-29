using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CollimationSCT.Core;
using CollimationSCT.Core.Http;
using NINA.Core.Utility;

namespace CollimationSCT.Plugin.Api;

/// <summary>Plugin side of the HTTP interface: connects the transport-independent <see cref="CollimationHttpServer"/>
/// (Core, routes and SSE documented there) to the view model. Everything that reads or changes the view model or the
/// settings runs on the WPF dispatcher (<see cref="OnUi{T}"/>).</summary>
public sealed class CollimationApi : ICollimationApiHost {
    readonly CollimationVM _vm;
    readonly CollimationHttpServer _server;

    public CollimationApi(CollimationVM vm) {
        _vm = vm;
        _server = new CollimationHttpServer(this);
    }

    /// <summary>Port the server listens on, null when stopped.</summary>
    public int? Port => _server.Port;
    /// <summary>(Re)starts the server. Failures are logged, never thrown.</summary>
    public void Start(int port) => _server.Start(port);
    public void Stop() => _server.Stop();
    /// <summary>Called by the view model on the UI thread after each analysed frame and on start / stop. Never blocks.</summary>
    public void Publish() => _server.Publish();

    static Dispatcher Ui() => Application.Current?.Dispatcher ?? throw new InvalidOperationException("N.I.N.A. wird beendet");
    public Task<T> OnUi<T>(Func<T> f) => Ui().InvokeAsync(f).Task;

    public string Version => typeof(CollimationApi).Assembly.GetName().Version?.ToString();
    public string DefaultLang => Strings.Instance.Lang;

    public object Status(string lang) => ApiStatus.Build(new ApiStatusInput {
        Running = _vm.IsRunning, StatusText = _vm.StatusIn(lang), FocusMM = _vm.CurrentFocusMM,
        Result = _vm.LastResult, Optics = _vm.Optics,
        Target = _vm.Settings.Target,
        ScopeFocalLengthMM = _vm.CurrentScope?.F ?? 2032, ScopeType = _vm.CurrentScope?.Type.ToString().ToLowerInvariant(), ScopeName = _vm.CurrentScope?.Name,
        Workflow = _vm.WorkflowState ?? new WorkflowStatus(_vm.Settings.Workflow == 0 ? WorkflowMode.Auto : WorkflowMode.Manual,
                                                          _vm.Settings.Workflow == 0 ? WorkflowPhase.Measure : WorkflowPhase.None,
                                                          null, null, false, Math.Max(0.5, _vm.Settings.DefocusMM), 1),
        RecentReset = _vm.RecentReset,
        FlipAllowed = !_vm.AutoActive,
    }, lang);

    /// <summary>Capture settings for the remote client. UI thread.</summary>
    public object Settings() {
        var s = _vm.Settings;
        return new {
            defocusMM = s.DefocusMM, exposureSeconds = s.ExposureSeconds,
            // 0 = automatic two-phase workflow, 1 = manual; focusPlan is the old name (same values)
            workflow = s.Workflow,
            binning = s.Binning, manualDefocusMM = s.ManualDefocusMM,
            // 0 = value from N.I.N.A. (profile / camera driver)
            focalLengthOverride = s.FocalLengthOverride, fRatioOverride = s.FocalRatioOverride, pixelSizeOverride = s.PixelSizeOverride, reducerFactor = s.ReducerFactor,
        };
    }

    /// <summary>Applies a validated settings patch (UI thread).</summary>
    public void ApplySettings(IReadOnlyDictionary<string, double> v) {
        var s = _vm.Settings;
        if (v.TryGetValue("defocusMM", out var d)) s.DefocusMM = Math.Clamp(d, CollimationSession.NearFocusMM, 10);
        if (v.TryGetValue("exposureSeconds", out var e)) s.ExposureSeconds = Math.Clamp(e, 0.1, 60);
        if (v.TryGetValue("workflow", out var f)) s.Workflow = f == 1 ? 1 : 0;
        if (v.TryGetValue("binning", out var b)) s.Binning = (int)Math.Clamp(Math.Round(b), 1, 4);
        if (v.TryGetValue("manualDefocusMM", out var m)) s.ManualDefocusMM = Math.Clamp(m, -10, 10);
        if (v.TryGetValue("focalLengthOverride", out var fl)) s.FocalLengthOverride = Math.Max(0, fl);
        if (v.TryGetValue("fRatioOverride", out var fr)) s.FocalRatioOverride = Math.Max(0, fr);
        if (v.TryGetValue("pixelSizeOverride", out var px)) s.PixelSizeOverride = Math.Max(0, px);
        if (v.TryGetValue("reducerFactor", out var cf) && cf > 0) s.ReducerFactor = Math.Clamp(cf, 0.3, 3);
    }

    void ICollimationApiHost.Start() { _ = _vm.Start(interactive: false); }
    void ICollimationApiHost.Stop() => _vm.Stop();
    public void Reset() => _vm.RequestReset();
    public void Flip() => _vm.RequestFlip();
    public void Remeasure() => _vm.RequestRemeasure();

    public bool ApplyTip(int index) {
        var tips = _vm.LastResult?.TipsFor(Strings.Instance.Lang);
        if (tips == null || index < 0 || index >= tips.Count) return false;
        _vm.ApplyTip(tips[index]);
        return true;
    }

    public byte[] PreviewPng() {
        var img = _vm.Preview;
        if (img == null) return null;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public void LogInfo(string message) => Logger.Info(message);
    public void LogWarning(string message) => Logger.Warning(message);
    public void LogError(string message) => Logger.Error(message);
    public void LogError(Exception ex) => Logger.Error(ex);
}
