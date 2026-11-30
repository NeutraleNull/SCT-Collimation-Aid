// Runs the plugin's measurement core (CollimationSession) on frames sent by the JS simulator, for the end-to-end
// Monte Carlo experiments/plugin_mc.mjs. Protocol on stdin: messages of a 4-byte little-endian length and that many
// bytes of UTF-8 JSON; a "frame" message is followed by n uint16 pixels (little endian). Every message is answered
// with one JSON line on stdout.
//   {"cmd":"init", "scope": ScopeConfig (C# names), "session": {target, turnMode, tightenTowardsSky, sidesKnown,
//     seeing, designSeeing, window, reducerFactor}}
//   {"cmd":"frame", "w", "h", "focus" (mm, as the plugin is told), "exp" (s), "n", "time" (s, optional), "f32" (optional:
//     the pixels as float32)} + pixels -> donuts, stability, drift
//   {"cmd":"result"} -> the last SessionResult      {"cmd":"reset"} -> empty window      {"cmd":"quit"}
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CollimationSCT.Core;
using CollimationSCT.Core.Optics;
using CollimationSCT.Core.Solver;

// --advisor-texts: the assistant's texts with {name} placeholders as JSON (for the Touch 'N' Stars locales,
// experiments/tns_locales.mjs). A text with a condition gives two variants: the parameter set ("{name}") and not ("").
if (args.Contains("--advisor-texts")) {
    var keys = new[] { "target", "radius", "outwards", "loss", "frac", "snr", "exp", "min", "used", "amount", "tol", "edge", "model", "diff", "shift" };
    var conds = new Dictionary<string, (string Key, string On, string Off)> { ["outwards"] = ("outwards", "out", "in"), ["edge"] = ("edge", "edge", "plain"), ["shift"] = ("shift", "shift", "plain") };
    TipParams P(string key = null, bool on = true) {
        var p = new TipParams();
        foreach (var k in keys) p[k] = "{" + k + "}";
        if (key != null) p[key] = on ? "{" + key + "}" : "";
        return p;
    }
    var all = new Dictionary<string, object>();
    foreach (var (lang, texts) in AdvisorTexts.All) {
        var o = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var (id, fn) in texts) {
            var variant = conds.Values.FirstOrDefault(c => fn(P(c.Key, true)) != fn(P(c.Key, false)));
            o[id] = variant.Key == null ? fn(P()) : new SortedDictionary<string, string>(StringComparer.Ordinal) { [variant.On] = fn(P(variant.Key, true)), [variant.Off] = fn(P(variant.Key, false)) };
        }
        all[lang] = o;
    }
    Console.WriteLine(JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    return;
}

var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
var outJson = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
var stdin = Console.OpenStandardInput();
var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
CollimationSession session = null;
SessionResult last = null;
float[] data = Array.Empty<float>();
byte[] raw = Array.Empty<byte>();

void ReadExactly(byte[] buf, int n) {
    int off = 0;
    while (off < n) { int k = stdin.Read(buf, off, n - off); if (k <= 0) throw new EndOfStreamException(); off += k; }
}
void Reply(object o) => stdout.WriteLine(JsonSerializer.Serialize(o, outJson));
static double[] V(double[] a) => a == null ? null : a.Select(x => x).ToArray();

var head = new byte[4];
while (true) {
    try { ReadExactly(head, 4); } catch (EndOfStreamException) { break; }
    int len = BitConverter.ToInt32(head, 0);
    var mb = new byte[len];
    ReadExactly(mb, len);
    var msg = JsonNode.Parse(mb).AsObject();
    var cmd = (string)msg["cmd"];
    try {
        switch (cmd) {
            case "init": {
                var sc = JsonSerializer.Deserialize<ScopeConfig>(msg["scope"].ToJsonString(), json);
                var o = msg["session"]?.AsObject() ?? new JsonObject();
                double Num(string k, double d) => o[k] is JsonNode n ? (double)n : d;
                session = new CollimationSession(sc) {
                    Target = (string)o["target"] ?? "secondary",
                    TurnMode = (string)o["turnMode"] == "TightenOnly" ? TurnMode.TightenOnly : TurnMode.Balanced,
                    TightenTowardsSky = o["tightenTowardsSky"] is JsonNode t ? (bool)t : true,
                    SidesKnown = o["sidesKnown"] is JsonNode s ? (bool)s : true,
                    SeeingFwhmArcsec = Num("seeing", 2.5),
                    Window = (int)Num("window", 20),
                    ReducerFactor = Num("reducerFactor", 1),
                    Lang = "en",
                };
                session.DesignSeeingArcsec = Num("designSeeing", 2);
                last = null;
                Reply(new { ok = true, tolComa = session.Tol.Coma, tolT = session.Tol.T, tolBeta = session.Tol.Beta, kIsoModel = session.Tol.KIso });
                break;
            }
            case "frame": {
                int w = (int)msg["w"], h = (int)msg["h"], n = (int)msg["n"];
                bool f32 = msg["f32"] is JsonNode fn && (bool)fn;
                int bytes = (f32 ? 4 : 2) * n;
                if (raw.Length < bytes) raw = new byte[bytes];
                ReadExactly(raw, bytes);
                if (data.Length != n) data = new float[n];
                if (f32) Buffer.BlockCopy(raw, 0, data, 0, bytes);
                else for (int i = 0; i < n; i++) data[i] = raw[2 * i] | (raw[2 * i + 1] << 8);
                double? time = msg["time"] is JsonNode tn ? (double)tn : null;
                last = session.AddFrame(data, w, h, (double)msg["focus"], (double)msg["exp"], time);
                // the assistant's defocus advice, as the automatic workflow of the plugin applies it (CollimationVM)
                var ft = last.TipsFor("en").FirstOrDefault(t => t.Id is "focus.tooSmall" or "focus.overlap" or "focus.tooLarge" && t.Action?.DefocusMM is double);
                Reply(new { ok = true, donuts = last.Stats.Used, window = last.WindowFrames, stability = last.Stability?.State, reset = last.Stability?.Reset ?? false, mode = last.MeasMode,
                            defocusAdvice = ft?.Action?.DefocusMM, medR = last.Stats.MedR, reason = last.Stability?.Reason,
                            accept = last.Stability?.Accept ?? false, shift = last.Stability?.ShiftArcsec, smear = last.Stats.EdgeSmear,
                            drift = last.Stability?.DriftArcsecPerFrame ?? 0 });
                break;
            }
            case "reset": session.Reset(); last = null; Reply(new { ok = true }); break;
            case "restart": session.Restart(); last = null; Reply(new { ok = true }); break;
            case "result": {
                var r = last;
                if (r == null) { Reply(new { ok = false }); break; }
                object Adv(List<ScrewAdvice> a) => a?.Select(x => new { x.Label, x.Deg, x.ErrDeg, x.MM, quiet = x.IsQuiet }).ToList();
                Reply(new {
                    ok = true, r.MeasMode, r.WindowFrames, coma = V(r.Coma), eComa = V(r.EComa), comaFree = V(r.ComaFree), eComaFree = V(r.EComaFree),
                    tilt = V(r.T), eTilt = V(r.ET), beta = V(r.Beta), eBeta = V(r.EBeta), gamma = V(r.Gamma), r.KIso, r.EK, r.KIsoModel, r.Curv,
                    r.Orientation, r.EOrientation, r.SidesSwapped, r.FocusSign, r.SideComaDiffTol, r.SideShiftArcsec,
                    comaExtra = V(r.ComaExtra), comaIntra = V(r.ComaIntra),
                    tol = new { r.Tol.Coma, tilt = r.Tol.T, r.Tol.Beta, r.Tol.Gamma, r.Tol.ComaFree },
                    est = r.Estimate?.Est, estErr = r.Estimate?.Err,
                    secondary = Adv(r.Advice?.Secondary), tilter = Adv(r.Advice?.Tilter),
                    tips = r.TipsFor("en").Select(t => t.Id).ToList(),
                    stability = r.Stability?.State,
                });
                break;
            }
            case "quit": Reply(new { ok = true }); return;
            default: Reply(new { ok = false, error = $"unknown command {cmd}" }); break;
        }
    } catch (Exception e) {
        Reply(new { ok = false, error = e.ToString() });
    }
}
