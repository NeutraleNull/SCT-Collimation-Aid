// Transport-independent helpers for the plugin's HTTP responses: status lines, Server-Sent Events
// framing and JSON that never fails on NaN.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CollimationSCT.Core.Http;

public static class HttpResponseFormat {
    public static string ReasonPhrase(int code) => code switch {
        200 => "OK", 204 => "No Content",
        400 => "Bad Request", 404 => "Not Found", 405 => "Method Not Allowed", 408 => "Request Timeout",
        413 => "Content Too Large", 431 => "Request Header Fields Too Large",
        500 => "Internal Server Error", 501 => "Not Implemented", 503 => "Service Unavailable",
        _ => "Unknown",
    };

    /// <summary>One SSE message. Every line of <paramref name="data"/> gets its own "data:" field, so
    /// line breaks cannot end the event early.</summary>
    public static string ServerSentEvent(string eventName, string data) {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(eventName)) sb.Append("event: ").Append(eventName).Append('\n');
        foreach (var line in data.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')) sb.Append("data: ").Append(line).Append('\n');
        return sb.Append('\n').ToString();
    }

    /// <summary>Options for the API: camelCase, compact, NaN/Infinity written as null (System.Text.Json
    /// would throw on them, e.g. the median donut radius of a frame without donuts).</summary>
    public static JsonSerializerOptions JsonOptions() => new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new FiniteDoubleJsonConverter() },
    };
}

/// <summary>Writes non-finite doubles as JSON null (also for double?, which wraps this converter).</summary>
public sealed class FiniteDoubleJsonConverter : JsonConverter<double> {
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? double.NaN : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) {
        if (double.IsFinite(value)) writer.WriteNumberValue(value);
        else writer.WriteNullValue();
    }
}
