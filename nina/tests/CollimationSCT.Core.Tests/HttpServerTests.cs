// The HTTP interface end to end over a loopback connection, with a fake plugin host.
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using CollimationSCT.Core.Http;
using CollimationSCT.Core.Optics;
using Xunit;

namespace CollimationSCT.Core.Tests;

public sealed class HttpServerTests : IDisposable {
    /// <summary>Plugin stand-in: "UI thread" = inline; records the commands.</summary>
    sealed class FakeHost : ICollimationApiHost {
        public SessionResult Result;
        public int Starts, Stops, Resets, Flips, Remeasures;
        public readonly List<int> Tips = new();
        public readonly Dictionary<string, double> Applied = new();
        public readonly List<string> Errors = new();
        public string DefaultLang { get; set; } = "de";
        public string Version => "9.9.9";
        public Task<T> OnUi<T>(Func<T> f) {
            try { return Task.FromResult(f()); } catch (Exception ex) { return Task.FromException<T>(ex); }
        }
        public object Status(string lang) => ApiStatus.Build(new ApiStatusInput {
            Running = true, StatusText = lang == "en" ? "Measuring" : "Messung läuft", FocusMM = 1.5, Result = Result,
            Workflow = new WorkflowStatus(WorkflowMode.Auto, WorkflowPhase.Measure, 3, 8, false, 1.5, 1),
            FlipAllowed = false,
        }, lang);
        public object Settings() => new { workflow = Applied.TryGetValue("workflow", out var w) ? w : 0 };
        public void ApplySettings(IReadOnlyDictionary<string, double> values) { foreach (var kv in values) Applied[kv.Key] = kv.Value; }
        public void Start() => Starts++;
        public void Stop() => Stops++;
        public void Reset() => Resets++;
        public void Flip() => Flips++;
        public void Remeasure() => Remeasures++;
        public bool ApplyTip(int index) { if (index >= (Result?.Tips.Count ?? 0)) return false; Tips.Add(index); return true; }
        public byte[] PreviewPng() => null;
        public void LogInfo(string message) { }
        public void LogWarning(string message) { }
        public void LogError(string message) => Errors.Add(message);
        public void LogError(Exception ex) => Errors.Add(ex.ToString());
    }

    readonly FakeHost _host = new();
    readonly CollimationHttpServer _server;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly string _base;

    public HttpServerTests() {
        // a real session result: empty sky -> "no stars" tip in both languages
        var sc = ScopeConfig.Default with { Bin = 4 };
        var s = new CollimationSession(sc);
        int w = sc.Nx / sc.Bin, h = sc.Ny / sc.Bin;
        var rng = new Random(5);
        var sky = new float[w * h];
        for (int i = 0; i < sky.Length; i++) sky[i] = (float)(530 + 9 * (rng.NextDouble() - 0.5));
        _host.Result = s.AddFrame(sky, w, h, 1.5, 2);
        _server = new CollimationHttpServer(_host);
        _server.Start(0, IPAddress.Loopback);
        Assert.NotNull(_server.Port);
        _base = $"http://127.0.0.1:{_server.Port}/api/sct-collimation";
    }

    public void Dispose() { _server.Stop(); _http.Dispose(); }

    async Task<JsonElement> GetJson(string path) {
        var resp = await _http.GetAsync(_base + path);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement;
    }

    Task<HttpResponseMessage> Post(string path, string body = "") =>
        _http.PostAsync(_base + path, new StringContent(body, Encoding.UTF8, "application/json"));

    [Fact]
    public async Task StatusTipsFollowTheLangParameter() {
        var en = await GetJson("/status?lang=en");
        Assert.Equal("en", en.GetProperty("lang").GetString());
        Assert.Equal(1, en.GetProperty("apiVersion").GetInt32());
        var tip = en.GetProperty("tips")[0];
        Assert.Equal("focus.noStars", tip.GetProperty("id").GetString());
        Assert.Equal("Fokus", tip.GetProperty("area").GetString());
        Assert.Equal("No stars detected. Check clouds, exposure and focus.", tip.GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Object, tip.GetProperty("params").ValueKind);
        Assert.Equal("Measuring", en.GetProperty("status").GetString());
        // default: the plugin language
        var de = await GetJson("/status");
        Assert.Equal("Keine Sterne erkannt. Wolken, Belichtung und Fokus prüfen.", de.GetProperty("tips")[0].GetProperty("text").GetString());
        // unknown language: plugin language too
        Assert.Equal("de", (await GetJson("/status?lang=fr")).GetProperty("lang").GetString());
        Assert.Equal("en", (await GetJson("/status?x=1&lang=en-US")).GetProperty("lang").GetString());
    }

    [Fact]
    public async Task StatusCarriesStabilityAndWorkflow() {
        var st = await GetJson("/status?lang=en");
        var stab = st.GetProperty("stability");
        Assert.Equal("stable", stab.GetProperty("state").GetString());
        Assert.True(stab.GetProperty("accepted").GetBoolean());
        var wf = st.GetProperty("workflow");
        Assert.Equal("auto", wf.GetProperty("mode").GetString());
        Assert.Equal("measure", wf.GetProperty("phase").GetString());
        Assert.Equal(3, wf.GetProperty("progress").GetProperty("done").GetInt32());
        Assert.Equal(8, wf.GetProperty("progress").GetProperty("total").GetInt32());
        Assert.Equal(1.5, wf.GetProperty("distanceMM").GetDouble(), 9);
        Assert.False(wf.GetProperty("refining").GetBoolean());
        Assert.Equal(JsonValueKind.Null, wf.GetProperty("failure").ValueKind);
        var failed = JsonSerializer.SerializeToElement(ApiStatus.Workflow(new WorkflowStatus(WorkflowMode.Auto, WorkflowPhase.Measure, 3, 8, false, 1.5, 1) { Failure = "donuts" }));
        Assert.Equal("donuts", failed.GetProperty("failure").GetString());
        // no donuts: NaN statistics must not break the JSON
        Assert.Equal(JsonValueKind.Null, st.GetProperty("stats").GetProperty("edgeSmearPx").ValueKind);
    }

    [Fact]
    public async Task RemeasureAndTheOtherCommandsReachTheHost() {
        foreach (var cmd in new[] { "/remeasure", "/start", "/stop", "/reset", "/flip" }) {
            var resp = await Post(cmd);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.True(JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("ok").GetBoolean());
        }
        Assert.Equal((1, 1, 1, 1, 1), (_host.Remeasures, _host.Starts, _host.Stops, _host.Resets, _host.Flips));
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(_base + "/remeasure")).StatusCode); // POST only
    }

    [Fact]
    public async Task SettingsAcceptWorkflowAndTheOldFocusPlanName() {
        var ok = await Post("/settings", "{\"workflow\":1,\"defocusMM\":1.2,\"unknown\":5}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(1, _host.Applied["workflow"]);
        Assert.Equal(1.2, _host.Applied["defocusMM"]);
        Assert.False(_host.Applied.ContainsKey("unknown"));
        _host.Applied.Clear();
        Assert.Equal(HttpStatusCode.OK, (await Post("/settings", "{\"focusPlan\":1}")).StatusCode);
        Assert.Equal(1, _host.Applied["workflow"]);
        Assert.False(_host.Applied.ContainsKey("focusPlan"));
        _host.Applied.Clear();
        var bad = await Post("/settings", "{\"workflow\":\"manual\",\"defocusMM\":2}");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Empty(_host.Applied); // nothing applied from a bad request
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("/settings", "[1]")).StatusCode);
    }

    [Fact]
    public async Task TipsAreAppliedByIndex() {
        Assert.Equal(HttpStatusCode.OK, (await Post("/tip/0")).StatusCode);
        Assert.Equal(new[] { 0 }, _host.Tips);
        Assert.Equal(HttpStatusCode.NotFound, (await Post("/tip/7")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post("/tip/x")).StatusCode);
    }

    [Fact]
    public async Task EventsUseTheRequestedLanguage() {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var resp = await _http.GetAsync(_base + "/events?lang=en", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal("text/event-stream", resp.Content.Headers.ContentType?.MediaType);
        using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
        var first = await NextEvent(stream, cts.Token);
        Assert.StartsWith("event: result\n", first);
        Assert.Contains("No stars detected", first);
        // a German client at the same time gets German texts from the same Publish()
        using var respDe = await _http.GetAsync(_base + "/events", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        using var streamDe = await respDe.Content.ReadAsStreamAsync(cts.Token);
        Assert.Contains("Keine Sterne erkannt", await NextEvent(streamDe, cts.Token));
        _server.Publish();
        var second = await NextEvent(stream, cts.Token);
        Assert.Contains("No stars detected", second);
        Assert.DoesNotContain("Keine Sterne", second);
        Assert.Contains("Keine Sterne erkannt", await NextEvent(streamDe, cts.Token));
    }

    /// <summary>Reads one SSE message (up to the blank line) byte by byte.</summary>
    static async Task<string> NextEvent(Stream s, CancellationToken ct) {
        var bytes = new List<byte>(); var one = new byte[1];
        while (true) {
            if (await s.ReadAsync(one, ct) == 0) break;
            bytes.Add(one[0]);
            int n = bytes.Count;
            if (n >= 2 && bytes[n - 1] == (byte)'\n' && bytes[n - 2] == (byte)'\n') break;
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [Fact]
    public async Task UnknownRoutesAndOptions() {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(_base + "/nothing")).StatusCode);
        var opt = await _http.SendAsync(new HttpRequestMessage(HttpMethod.Options, _base + "/status"));
        Assert.Equal(HttpStatusCode.NoContent, opt.StatusCode);
        Assert.Equal("*", opt.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var info = await GetJson("/info");
        Assert.Equal("9.9.9", info.GetProperty("version").GetString());
        Assert.Empty(_host.Errors);
    }
}
