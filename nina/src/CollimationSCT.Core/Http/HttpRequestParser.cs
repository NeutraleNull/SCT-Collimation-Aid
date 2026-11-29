// Transport-independent part of the plugin's small HTTP/1.1 server: reading one request from a
// stream. Lives in Core (no WPF / NINA dependency) so that it can be unit-tested on any OS.
using System.Globalization;
using System.Text;

namespace CollimationSCT.Core.Http;

/// <summary>One parsed request. <see cref="Path"/> is percent-decoded, without query and trailing slash ("/" for the root).</summary>
public sealed record HttpRequest(string Method, string Path, string Query, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>A request that must be answered with an error status (400, 413, 431, 501).</summary>
public sealed class HttpParseException : Exception {
    public int StatusCode { get; }
    public HttpParseException(int statusCode, string message) : base(message) { StatusCode = statusCode; }
}

public static class HttpRequestParser {
    public const int DefaultMaxHeaderBytes = 16 * 1024;
    public const int DefaultMaxBodyBytes = 64 * 1024;
    static readonly byte[] HeaderEnd = "\r\n\r\n"u8.ToArray();

    /// <summary>
    /// Reads one request. Returns null if the peer closed the connection before sending a complete head.
    /// The head is decoded as Latin-1 (RFC 9110), the body as UTF-8 with exactly Content-Length *bytes*.
    /// </summary>
    /// <exception cref="HttpParseException">malformed or oversized request</exception>
    public static async Task<HttpRequest> ReadAsync(Stream stream, CancellationToken ct,
                                                    int maxHeaderBytes = DefaultMaxHeaderBytes, int maxBodyBytes = DefaultMaxBodyBytes) {
        var buf = new byte[Math.Min(4096, maxHeaderBytes + 4)];
        int len = 0, headEnd;
        while ((headEnd = IndexOf(buf, len, HeaderEnd)) < 0) {
            if (len >= maxHeaderBytes) throw new HttpParseException(431, "request head too large");
            if (len == buf.Length) Array.Resize(ref buf, Math.Min(buf.Length * 2, maxHeaderBytes + 4));
            int n = await stream.ReadAsync(buf.AsMemory(len, buf.Length - len), ct).ConfigureAwait(false);
            if (n == 0) return null;
            len += n;
        }
        if (headEnd > maxHeaderBytes) throw new HttpParseException(431, "request head too large");

        var lines = Encoding.Latin1.GetString(buf, 0, headEnd).Split("\r\n");
        int first = 0;
        while (first < lines.Length - 1 && lines[first].Length == 0) first++; // RFC 9112: ignore leading empty lines
        var start = lines[first].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (start.Length < 2 || start.Length > 3) throw new HttpParseException(400, "malformed request line");
        string method = start[0].ToUpperInvariant();
        var (path, query) = SplitTarget(start[1]);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = first + 1; i < lines.Length; i++) {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) throw new HttpParseException(400, "malformed header line");
            string name = lines[i][..colon].Trim(), value = lines[i][(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out var prev) && name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) && prev != value)
                throw new HttpParseException(400, "conflicting Content-Length");
            headers[name] = value;
        }
        if (headers.TryGetValue("Transfer-Encoding", out var te) && !te.Equals("identity", StringComparison.OrdinalIgnoreCase))
            throw new HttpParseException(501, "Transfer-Encoding not supported, send Content-Length");

        long contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var cl) &&
            (!long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength)))
            throw new HttpParseException(400, "invalid Content-Length");
        if (contentLength > maxBodyBytes) throw new HttpParseException(413, "request body too large");

        // body: what was read past the head, then the rest from the stream
        var body = new byte[contentLength];
        int have = Math.Min(len - (headEnd + HeaderEnd.Length), (int)contentLength);
        Array.Copy(buf, headEnd + HeaderEnd.Length, body, 0, have);
        while (have < contentLength) {
            int n = await stream.ReadAsync(body.AsMemory(have, (int)contentLength - have), ct).ConfigureAwait(false);
            if (n == 0) throw new HttpParseException(400, "incomplete request body");
            have += n;
        }
        return new HttpRequest(method, path, query, headers, Encoding.UTF8.GetString(body));
    }

    /// <summary>Request target (origin form "/a/b?x" or absolute form "http://h/a/b?x") -> decoded path, raw query.</summary>
    public static (string Path, string Query) SplitTarget(string target) {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) throw new HttpParseException(400, "malformed request target");
            target = uri.PathAndQuery;
        }
        if (!target.StartsWith('/')) throw new HttpParseException(400, "malformed request target");
        int hash = target.IndexOf('#');
        if (hash >= 0) target = target[..hash];
        int q = target.IndexOf('?');
        string path = q >= 0 ? target[..q] : target, query = q >= 0 ? target[(q + 1)..] : "";
        path = Uri.UnescapeDataString(path).TrimEnd('/');
        return (path.Length == 0 ? "/" : path, query);
    }

    static int IndexOf(byte[] data, int length, byte[] pattern) =>
        data.AsSpan(0, length).IndexOf(pattern);
}
