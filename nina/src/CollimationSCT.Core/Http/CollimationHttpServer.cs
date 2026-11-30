// Small HTTP/1.1 server (no external dependencies, no URL ACL needed) for remote clients such as a
// Touch 'N' Stars page or a phone browser. Transport and routing live in Core (testable on any OS);
// the plugin supplies an ICollimationApiHost that reads and changes its view model on the WPF dispatcher.
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace CollimationSCT.Core.Http;

/// <summary>What the server needs from the plugin. Every member except <see cref="OnUi{T}"/> and the Log
/// methods is only called inside <see cref="OnUi{T}"/>, i.e. on the host's UI thread.</summary>
public interface ICollimationApiHost {
    /// <summary>Runs <paramref name="f"/> on the host's UI thread (plugin: WPF dispatcher).</summary>
    Task<T> OnUi<T>(Func<T> f);
    /// <summary>Plugin version for /info.</summary>
    string Version { get; }
    /// <summary>Language for texts when the request has no (valid) ?lang=: "de" | "en".</summary>
    string DefaultLang { get; }
    /// <summary>Latest state as a JSON-ready, fully materialised object, texts in <paramref name="lang"/>.</summary>
    object Status(string lang);
    object Settings();
    /// <summary>Applies validated settings (names from <see cref="ApiSettings.Names"/>).</summary>
    void ApplySettings(IReadOnlyDictionary<string, double> values);
    void Start();
    void Stop();
    void Reset();
    void Flip();
    void Remeasure();
    /// <summary>Applies the advisor tip with this index; false if there is none.</summary>
    bool ApplyTip(int index);
    /// <summary>Current preview as PNG, null if there is none yet.</summary>
    byte[] PreviewPng();
    void LogInfo(string message);
    void LogWarning(string message);
    void LogError(string message);
    void LogError(Exception ex);
}

/// <summary>Validation of a settings patch (POST /settings).</summary>
public static class ApiSettings {
    /// <summary>Accepted fields. "focusPlan" is the old name of "workflow" (0 automatic, 1 manual).</summary>
    public static readonly string[] Names = {
        "defocusMM", "exposureSeconds", "workflow", "focusPlan", "binning", "manualDefocusMM",
        "focalLengthOverride", "fRatioOverride", "pixelSizeOverride", "reducerFactor",
    };

    /// <summary>Parses a JSON object of numbers. Unknown fields are ignored. Returns an error text for a bad
    /// request (nothing applied), else null.</summary>
    public static string Parse(string body, out Dictionary<string, double> values) {
        values = new Dictionary<string, double>();
        try {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return "JSON-Objekt erwartet";
            foreach (var p in doc.RootElement.EnumerateObject()) {
                if (Array.IndexOf(Names, p.Name) < 0) continue;
                if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out var x) || !double.IsFinite(x)) return $"{p.Name}: Zahl erwartet";
                values[p.Name] = x;
            }
        } catch (JsonException ex) {
            return "ungültiges JSON: " + ex.Message;
        }
        // the new name wins if a client sends both
        if (values.TryGetValue("focusPlan", out var fp)) { values.Remove("focusPlan"); values.TryAdd("workflow", fp); }
        return null;
    }
}

public static class ApiQuery {
    /// <summary>Value of one query parameter (percent-decoded), null if absent.</summary>
    public static string Get(string query, string name) {
        if (string.IsNullOrEmpty(query)) return null;
        foreach (var part in query.Split('&')) {
            int eq = part.IndexOf('=');
            var k = eq < 0 ? part : part[..eq];
            if (!string.Equals(Uri.UnescapeDataString(k.Replace('+', ' ')), name, StringComparison.Ordinal)) continue;
            return eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        return null;
    }

    /// <summary>"de" or "en" from ?lang= (also "de-DE", "en_US"), else <paramref name="fallback"/>.</summary>
    public static string Lang(string query, string fallback) {
        var v = Get(query, "lang")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(v)) return fallback;
        if (v.StartsWith("de", StringComparison.Ordinal)) return "de";
        if (v.StartsWith("en", StringComparison.Ordinal)) return "en";
        return fallback;
    }
}

/// <summary>
///   GET  /api/sct-collimation/info          plugin and API version
///   GET  /api/sct-collimation/status        latest measurement as JSON (?lang=de|en for the texts)
///   GET  /api/sct-collimation/events        Server-Sent Events, one "result" event per analysed frame / start / stop (?lang=)
///   GET  /api/sct-collimation/preview.png   current preview with donut fits
///   GET  /api/sct-collimation/settings      capture settings
///   POST /api/sct-collimation/settings      {"defocusMM":1.5,"exposureSeconds":2,"workflow":0,"binning":2, ...}
///   POST /api/sct-collimation/start | stop | reset | flip | remeasure
///   POST /api/sct-collimation/tip/{index}   apply the advisor tip with this index
/// Threading: connections are served on thread-pool threads. Everything that reads or changes the host runs
/// through <see cref="ICollimationApiHost.OnUi{T}"/>. <see cref="Publish"/> never blocks: every SSE client has
/// its own small queue and writer, so a stalled client (tablet asleep) cannot hold up the capture loop.
/// Security: binds to all interfaces without authentication (LAN use, like other NINA remote APIs).
/// </summary>
public sealed class CollimationHttpServer {
    /// <summary>1: the first SCT interface (tips with id/params, stability, workflow, remeasure, ?lang=).</summary>
    public const int ApiVersion = 1;
    public const string Prefix = "/api/sct-collimation";
    const int MaxSseClients = 16;
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10); // request head + body
    static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);   // one response or one SSE message
    static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);
    const string Cors = "Access-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                        "Access-Control-Allow-Headers: Content-Type\r\nAccess-Control-Max-Age: 600\r\n";
    static readonly JsonSerializerOptions Json = HttpResponseFormat.JsonOptions();

    sealed class SseClient {
        public SseClient(string lang) { Lang = lang; }
        public readonly string Lang;
        // only the latest results matter: a slow client drops old messages instead of blocking Publish()
        public readonly Channel<string> Queue = Channel.CreateBounded<string>(
            new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    }

    readonly ICollimationApiHost _host;
    readonly object _lock = new();
    readonly List<SseClient> _sse = new(); // guarded by _lock
    TcpListener _listener;                 // guarded by _lock
    CancellationTokenSource _cts;          // guarded by _lock

    public CollimationHttpServer(ICollimationApiHost host) { _host = host; }

    /// <summary>Port the server listens on, null when stopped.</summary>
    public int? Port { get; private set; }

    /// <summary>(Re)starts the server on <paramref name="port"/> (0 = any free port, see <see cref="Port"/>).
    /// <paramref name="address"/>: default all interfaces. Failures are logged, never thrown.</summary>
    public void Start(int port, IPAddress address = null) {
        lock (_lock) {
            StopCore();
            try {
                var listener = new TcpListener(address ?? IPAddress.Any, port);
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _ = AcceptLoop(listener, _cts.Token);
                _host.LogInfo($"SCT-Kollimation: HTTP-Schnittstelle auf Port {Port}");
            } catch (Exception ex) {
                _host.LogError($"SCT-Kollimation: HTTP-Schnittstelle konnte nicht auf Port {port} starten: {ex.Message}");
            }
        }
    }

    public void Stop() { lock (_lock) StopCore(); }

    void StopCore() {
        _cts?.Cancel(); // not disposed: handlers may still hold its token
        _cts = null;
        _listener?.Stop();
        _listener = null;
        Port = null;
        foreach (var c in _sse) c.Queue.Writer.TryComplete();
        _sse.Clear();
    }

    async Task AcceptLoop(TcpListener listener, CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            TcpClient client;
            try {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            } catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException || ct.IsCancellationRequested) {
                break;
            } catch (SocketException ex) {
                // e.g. a connection reset during the handshake: keep serving
                _host.LogWarning($"SCT-Kollimation: Verbindung nicht angenommen: {ex.Message}");
                try { await Task.Delay(100, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                continue;
            } catch (Exception ex) {
                _host.LogError($"SCT-Kollimation: HTTP-Schnittstelle beendet: {ex.Message}");
                break;
            }
            _ = HandleConnection(client, ct);
        }
    }

    /// <summary>Called by the host on its UI thread after each analysed frame and on start / stop.
    /// Builds one message per language that has listeners; never blocks.</summary>
    public void Publish() {
        SseClient[] clients;
        lock (_lock) clients = _sse.ToArray();
        if (clients.Length == 0) return;
        var msgs = new Dictionary<string, string>();
        foreach (var lang in clients.Select(c => c.Lang).Distinct()) {
            try { msgs[lang] = ResultEvent(SnapshotJson(lang)); } catch (Exception ex) { _host.LogError(ex); return; }
        }
        lock (_lock) foreach (var c in _sse) if (msgs.TryGetValue(c.Lang, out var m)) c.Queue.Writer.TryWrite(m);
    }

    async Task HandleConnection(TcpClient client, CancellationToken ct) {
        using var conn = client;
        try {
            client.NoDelay = true;
            var stream = client.GetStream();
            HttpRequest req;
            using (var head = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                head.CancelAfter(RequestTimeout);
                try {
                    req = await HttpRequestParser.ReadAsync(stream, head.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                    await SendJson(stream, new { ok = false, error = "request timeout" }, 408, ct).ConfigureAwait(false);
                    return;
                } catch (HttpParseException ex) {
                    await SendJson(stream, new { ok = false, error = ex.Message }, ex.StatusCode, ct).ConfigureAwait(false);
                    return;
                }
            }
            if (req != null) await Route(stream, req, ct).ConfigureAwait(false);
        } catch (Exception ex) when (IsDisconnect(ex)) {
            // client went away or the server was stopped: nobody to answer
        } catch (Exception ex) {
            _host.LogError(ex);
        }
    }

    static bool IsDisconnect(Exception ex) => ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException;

    Task OnUi(Action a) => _host.OnUi(() => { a(); return true; });
    Task<T> OnUi<T>(Func<T> f) => _host.OnUi(f);

    async Task Route(Stream stream, HttpRequest req, CancellationToken ct) {
        try {
            if (req.Method == "OPTIONS") { await Send(stream, 204, null, Array.Empty<byte>(), ct).ConfigureAwait(false); return; }
            switch (req.Method, req.Path) {
                case ("GET", Prefix + "/info"):
                    await SendJson(stream, new { name = "SCT-Kollimation", apiVersion = ApiVersion, version = _host.Version }, ct: ct).ConfigureAwait(false);
                    return;
                case ("GET", Prefix + "/status"): {
                    var json = await OnUi(() => SnapshotJson(ApiQuery.Lang(req.Query, _host.DefaultLang))).ConfigureAwait(false);
                    await SendUtf8(stream, 200, "application/json; charset=utf-8", json, ct).ConfigureAwait(false);
                    return;
                }
                case ("GET", Prefix + "/settings"):
                    await SendJson(stream, await OnUi(_host.Settings).ConfigureAwait(false), ct: ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/settings"): {
                    // validate first (no profile access off the UI thread), then apply everything on the UI thread
                    var error = ApiSettings.Parse(req.Body, out var values);
                    if (error != null) { await SendJson(stream, new { ok = false, error }, 400, ct).ConfigureAwait(false); return; }
                    var dto = await OnUi(() => { _host.ApplySettings(values); return _host.Settings(); }).ConfigureAwait(false);
                    await SendJson(stream, dto, ct: ct).ConfigureAwait(false);
                    return;
                }
                case ("GET", Prefix + "/preview.png"): {
                    // encoded on the UI thread: WPF imaging objects are only known to be safe there
                    var png = await OnUi(_host.PreviewPng).ConfigureAwait(false);
                    if (png == null) await SendJson(stream, new { ok = false, error = "no preview yet" }, 404, ct).ConfigureAwait(false);
                    else await Send(stream, 200, "image/png", png, ct).ConfigureAwait(false);
                    return;
                }
                case ("GET", Prefix + "/events"):
                    await Events(stream, ApiQuery.Lang(req.Query, _host.DefaultLang), ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/start"):
                    await OnUi(_host.Start).ConfigureAwait(false);
                    await SendOk(stream, ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/stop"):
                    await OnUi(_host.Stop).ConfigureAwait(false);
                    await SendOk(stream, ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/reset"):
                    await OnUi(_host.Reset).ConfigureAwait(false);
                    await SendOk(stream, ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/flip"):
                    await OnUi(_host.Flip).ConfigureAwait(false);
                    await SendOk(stream, ct).ConfigureAwait(false);
                    return;
                case ("POST", Prefix + "/remeasure"):
                    await OnUi(_host.Remeasure).ConfigureAwait(false);
                    await SendOk(stream, ct).ConfigureAwait(false);
                    return;
            }
            const string tipPrefix = Prefix + "/tip/";
            if (req.Method == "POST" && req.Path.StartsWith(tipPrefix, StringComparison.Ordinal) &&
                int.TryParse(req.Path.AsSpan(tipPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var tipIdx)) {
                bool applied = await OnUi(() => _host.ApplyTip(tipIdx)).ConfigureAwait(false);
                if (applied) await SendOk(stream, ct).ConfigureAwait(false);
                else await SendJson(stream, new { ok = false, error = "no such tip" }, 404, ct).ConfigureAwait(false);
                return;
            }
            await SendJson(stream, new { ok = false, error = "not found" }, 404, ct).ConfigureAwait(false);
        } catch (Exception ex) when (!IsDisconnect(ex)) {
            _host.LogError(ex);
            try { await SendJson(stream, new { ok = false, error = ex.Message }, 500, ct).ConfigureAwait(false); } catch (Exception) { /* connection already broken */ }
        }
    }

    /// <summary>UI thread.</summary>
    string SnapshotJson(string lang) => JsonSerializer.Serialize(_host.Status(lang), Json);
    static string ResultEvent(string json) => HttpResponseFormat.ServerSentEvent("result", json);

    async Task Events(Stream stream, string lang, CancellationToken ct) {
        var client = new SseClient(lang);
        // register and queue the current state in one step on the UI thread, where Publish() runs as well:
        // no result can be missed or arrive before the (older) initial snapshot
        bool accepted = await OnUi(() => {
            lock (_lock) {
                if (_sse.Count >= MaxSseClients || _cts == null) return false;
                client.Queue.Writer.TryWrite(ResultEvent(SnapshotJson(lang)));
                _sse.Add(client);
                return true;
            }
        }).ConfigureAwait(false);
        if (!accepted) { await SendJson(stream, new { ok = false, error = "too many event streams" }, 503, ct).ConfigureAwait(false); return; }
        try {
            var head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n" + Cors + "\r\n";
            await WriteWithTimeout(stream, Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
            var reader = client.Queue.Reader;
            while (!ct.IsCancellationRequested) {
                string msg;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                    wait.CancelAfter(KeepAliveInterval);
                    try {
                        if (!await reader.WaitToReadAsync(wait.Token).ConfigureAwait(false)) break; // completed by Stop()
                        if (!reader.TryRead(out msg)) continue;
                    } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                        msg = ": keep-alive\n\n"; // also detects clients that vanished without closing the connection
                    }
                }
                await WriteWithTimeout(stream, Encoding.UTF8.GetBytes(msg), ct).ConfigureAwait(false);
            }
        } finally {
            lock (_lock) _sse.Remove(client);
        }
    }

    static Task SendOk(Stream s, CancellationToken ct) => SendJson(s, new { ok = true }, 200, ct);

    static Task SendJson(Stream s, object o, int code = 200, CancellationToken ct = default) =>
        Send(s, code, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(o, Json), ct);

    static Task SendUtf8(Stream s, int code, string type, string body, CancellationToken ct) => Send(s, code, type, Encoding.UTF8.GetBytes(body), ct);

    static async Task Send(Stream s, int code, string type, byte[] body, CancellationToken ct) {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {code} {HttpResponseFormat.ReasonPhrase(code)}\r\n");
        if (type != null) head.Append("Content-Type: ").Append(type).Append("\r\n");
        if (code != 204) head.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n"); // RFC 9110: none on 204
        head.Append("Cache-Control: no-store\r\nConnection: close\r\n").Append(Cors).Append("\r\n");
        var h = Encoding.ASCII.GetBytes(head.ToString());
        var all = new byte[h.Length + body.Length];
        h.CopyTo(all, 0);
        body.CopyTo(all, h.Length);
        await WriteWithTimeout(s, all, ct).ConfigureAwait(false);
    }

    static async Task WriteWithTimeout(Stream s, ReadOnlyMemory<byte> data, CancellationToken ct) {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(WriteTimeout);
        await s.WriteAsync(data, cts.Token).ConfigureAwait(false);
    }
}
