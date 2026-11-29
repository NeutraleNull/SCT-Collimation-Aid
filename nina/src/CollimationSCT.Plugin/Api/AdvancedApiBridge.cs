using System.Collections;
using System.Reflection;
using CollimationSCT.Core;
using CollimationSCT.Core.Stability;
using NINA.Core.Utility;
using NINA.Plugin.Interfaces;

namespace CollimationSCT.Plugin.Api;

/// <summary>Publishes a compact result of every analysed frame to other software: the WebSocket of the N.I.N.A.
/// Advanced API plugin (<see cref="AdvancedApiBridge"/>) and N.I.N.A.'s message broker (topic
/// <see cref="Topic"/>). Both are optional at runtime and never throw into the measurement loop. UI thread.</summary>
public sealed class ResultBroadcaster {
    public const string Topic = "SctCollimation_Result";
    readonly AdvancedApiBridge _advancedApi = new();
    volatile bool _brokerFailed;
    int _lastBrokerFrame = -1;

    /// <summary>Set by MEF (optional import); null if N.I.N.A. does not export it.</summary>
    public IMessageBroker Broker { get; set; }

    public void Publish(SessionResult r, WorkflowStatus wf, bool running, double focusMM) {
        if (r == null) return;
        _advancedApi.Publish(r.FrameNo, () => Compact(r, wf, running, focusMM, withEvent: true)); // never throws
        if (Broker == null || _brokerFailed || r.FrameNo == _lastBrokerFrame) return;
        _lastBrokerFrame = r.FrameNo;
        try {
            var msg = new CollimationMessage(Topic, Compact(r, wf, running, focusMM, withEvent: false));
            var broker = Broker;
            // off the UI thread: subscribers of other plugins run inside Publish
            Task.Run(() => broker.Publish(msg)).ContinueWith(t => BrokerFailed(t.Exception?.GetBaseException()),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        } catch (Exception ex) {
            BrokerFailed(ex);
        }
    }

    void BrokerFailed(Exception ex) {
        if (_brokerFailed) return;
        _brokerFailed = true;
        Logger.Warning($"SCT-Kollimation: Nachricht an den N.I.N.A.-Message-Broker fehlgeschlagen, Broker wird nicht mehr benutzt: {ex?.Message}");
    }

    static object Num(double v) => double.IsFinite(v) ? v : null;
    static object Num(double? v) => v is double d && double.IsFinite(d) ? d : null;
    static object Vec(double[] v, double scale = 1) => v == null ? null : new object[] { Num(v[0] * scale), Num(v[1] * scale) };
    static object Len(double[] v, double scale = 1) => v == null ? null : Num(Math.Sqrt(v[0] * v[0] + v[1] * v[1]) * scale);

    /// <summary>Small, flat, Newtonsoft- and System.Text.Json-serialisable payload (non-finite numbers as null).
    /// Keys in PascalCase like the Advanced API's own events.</summary>
    public static Hashtable Compact(SessionResult r, WorkflowStatus wf, bool running, double focusMM, bool withEvent) {
        var h = new Hashtable();
        if (withEvent) h["Event"] = AdvancedApiBridge.EventName;
        h["FrameNo"] = r.FrameNo;
        h["Running"] = running;
        h["FocusMM"] = Num(focusMM);
        h["MeasMode"] = r.MeasMode;
        h["ComaUm"] = Vec(r.Coma, 1e3);
        h["ComaLengthUm"] = Len(r.Coma, 1e3);
        h["ComaToleranceUm"] = Num(r.Tol?.Coma * 1e3);
        h["ComaFreePointMM"] = Vec(r.ComaFree);
        h["ComaFreePointLengthMM"] = Len(r.ComaFree);
        h["FieldTiltMrad"] = Vec(r.T, 1e3);
        h["FieldTiltLengthMrad"] = Len(r.T, 1e3);
        h["ToleranceMrad"] = Num(r.Tol?.T * 1e3);
        h["Stability"] = r.Stability?.State;
        h["StabilityReason"] = r.Stability?.Reason;
        h["MeasurementRestarted"] = r.Stability?.Reset ?? false;
        h["Workflow"] = wf?.ModeName;
        h["Phase"] = wf?.PhaseName;
        h["Refining"] = wf?.Refining ?? false;
        h["SideComaDifferenceTol"] = Num(r.SideComaDiffTol);
        h["SecondaryDeg"] = r.Advice?.Secondary.Select(s => Num(s.Deg)).ToArray();
        h["TilterDeg"] = r.Advice?.Tilter?.Select(s => Num(s.Deg)).ToArray();
        h["SecondaryLabels"] = r.Advice?.Secondary.Select(s => s.Label).ToArray();
        h["TilterLabels"] = r.Advice?.Tilter?.Select(s => s.Label).ToArray();
        return h;
    }
}

/// <summary>Message for N.I.N.A.'s <see cref="IMessageBroker"/> (interface of NINA.Plugin 3.2).</summary>
sealed class CollimationMessage : IMessage {
    public CollimationMessage(string topic, object content) {
        Topic = topic; Content = content;
        SentAt = DateTimeOffset.UtcNow;
        Expiration = SentAt + TimeSpan.FromMinutes(1); // a result is stale after a few frames
    }
    public Guid SenderId => PluginSettings.PluginGuid;
    public string Sender => "SCT-Kollimation";
    public DateTimeOffset SentAt { get; }
    public Guid MessageId { get; } = Guid.NewGuid();
    public DateTimeOffset? Expiration { get; }
    public Guid? CorrelationId => null;
    public int Version => 1;
    public IDictionary<string, object> CustomHeaders { get; } = new Dictionary<string, object>();
    public string Topic { get; }
    public object Content { get; }
}

/// <summary>
/// Sends the result as an event on the WebSocket of the N.I.N.A. Advanced API plugin (ninaAPI,
/// https://github.com/christian-photo/ninaAPI), found by reflection at runtime - no compile-time reference.
/// Contract read from the ninaAPI source (main branch, checked 2026-11-28; not tested against a running ninaAPI):
///   class ninaAPI.WebService.V2.WebSocketV2 : EmbedIO WebSocketModule
///     public static bool IsAvailable { get; }               (true while the V2 web socket module exists)
///     public static Task&lt;bool&gt; SendEvent(HttpResponse)  (serialises with Newtonsoft, sends to all clients, no history)
///   class ninaAPI.Utility.HttpResponse { object Response; string Error; int StatusCode = 200; bool Success = true;
///     string Type = TypeAPI }  with const TypeSocket = "Socket"
/// Its own events carry Response = Hashtable { "Event": name, ... }. SendAndAddEvent is NOT used: it appends every
/// event to an unbounded static history (Events / GET /event-history).
/// At most one event per frame, never two in flight; any failure is logged once and disables the bridge.
/// If the plugin is not installed, nothing happens (the lookup is repeated once a minute, since plugins load in
/// any order).
/// </summary>
public sealed class AdvancedApiBridge {
    public const string EventName = "SCT-COLLIMATION-RESULT";
    const string SocketTypeName = "ninaAPI.WebService.V2.WebSocketV2";
    const string ResponseTypeName = "ninaAPI.Utility.HttpResponse";
    static readonly TimeSpan LookupInterval = TimeSpan.FromMinutes(1);

    MethodInfo _send;
    PropertyInfo _isAvailable;
    Type _responseType;
    string _socketType = "Socket";
    DateTime _nextLookup = DateTime.MinValue;
    int _lastFrame = -1;
    volatile bool _disabled;
    int _inFlight;

    /// <summary>UI thread. <paramref name="payload"/> is only built when an event is actually sent.</summary>
    public void Publish(int frameNo, Func<Hashtable> payload) {
        if (_disabled || frameNo == _lastFrame) return;
        try {
            if (_send == null) {
                if (DateTime.UtcNow < _nextLookup) return;
                _nextLookup = DateTime.UtcNow + LookupInterval;
                if (!Resolve()) return;
            }
            if (_isAvailable != null && _isAvailable.GetValue(null) is false) return; // Advanced API installed, server not running
            if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0) return;        // previous event still being sent
            _lastFrame = frameNo;
            var resp = Activator.CreateInstance(_responseType);
            Set(resp, "Type", _socketType);
            Set(resp, "Response", payload());
            Set(resp, "Success", true);
            Set(resp, "StatusCode", 200);
            var send = _send;
            // off the UI thread: SendEvent writes to every connected socket
            _ = Task.Run(async () => {
                try {
                    if (send.Invoke(null, new[] { resp }) is Task t) await t.ConfigureAwait(false);
                } catch (Exception ex) {
                    Fail(ex is TargetInvocationException { InnerException: { } inner } ? inner : ex);
                } finally {
                    Interlocked.Exchange(ref _inFlight, 0);
                }
            });
        } catch (Exception ex) {
            Interlocked.Exchange(ref _inFlight, 0);
            Fail(ex);
        }
    }

    static void Set(object o, string name, object value) {
        var p = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (p != null && p.CanWrite) { p.SetValue(o, value); return; }
        var f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
        if (f != null) { f.SetValue(o, value); return; }
        if (name is "Type" or "Response") throw new MissingMemberException(o.GetType().FullName, name);
    }

    /// <summary>Finds the ninaAPI types among the loaded assemblies. False if the plugin is not loaded.</summary>
    bool Resolve() {
        Type socket = null, response = null;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) {
            if (asm.IsDynamic) continue;
            try {
                socket ??= asm.GetType(SocketTypeName, false);
                response ??= asm.GetType(ResponseTypeName, false);
            } catch (Exception) {
                continue; // an unrelated assembly that cannot be inspected: skip it, do not disable the bridge
            }
            if (socket != null && response != null) break;
        }
        if (socket == null) return false;
        if (response == null) { Fail(new TypeLoadException($"{ResponseTypeName} nicht gefunden")); return false; }
        var send = socket.GetMethod("SendEvent", BindingFlags.Public | BindingFlags.Static, null, new[] { response }, null);
        if (send == null) { Fail(new MissingMethodException(SocketTypeName, "SendEvent(HttpResponse)")); return false; }
        if (response.GetConstructor(Type.EmptyTypes) == null) { Fail(new MissingMethodException(ResponseTypeName, ".ctor()")); return false; }
        _isAvailable = socket.GetProperty("IsAvailable", BindingFlags.Public | BindingFlags.Static);
        if (_isAvailable?.PropertyType != typeof(bool)) _isAvailable = null;
        if (response.GetField("TypeSocket", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is string ts) _socketType = ts;
        _responseType = response;
        _send = send;
        Logger.Info($"SCT-Kollimation: Advanced API gefunden ({socket.Assembly.GetName().Version}), sende Ereignis {EventName} je Bild");
        return true;
    }

    void Fail(Exception ex) {
        if (_disabled) return;
        _disabled = true;
        Logger.Warning($"SCT-Kollimation: Advanced-API-Brücke abgeschaltet: {ex?.GetType().Name}: {ex?.Message}");
    }
}
