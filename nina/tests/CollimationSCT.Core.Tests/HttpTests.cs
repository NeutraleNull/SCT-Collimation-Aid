// Request parsing and response formatting of the plugin's HTTP interface (transport-independent parts in Core).
using System.Text;
using System.Text.Json;
using CollimationSCT.Core.Http;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class HttpRequestParserTests {
    /// <summary>Delivers the bytes in chunks of a fixed size, like a slow TCP connection.</summary>
    sealed class TrickleStream : Stream {
        readonly byte[] _data; readonly int _chunk; int _pos;
        public TrickleStream(byte[] data, int chunk) { _data = data; _chunk = chunk; }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) {
            int n = Math.Min(Math.Min(buffer.Length, _chunk), _data.Length - _pos);
            _data.AsSpan(_pos, n).CopyTo(buffer); _pos += n;
            return n;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ValueTask.FromResult(Read(buffer.Span));
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    static Task<HttpRequest> Parse(string raw, int chunk = 4096, int maxHead = HttpRequestParser.DefaultMaxHeaderBytes, int maxBody = HttpRequestParser.DefaultMaxBodyBytes) =>
        HttpRequestParser.ReadAsync(new TrickleStream(Encoding.UTF8.GetBytes(raw), chunk), CancellationToken.None, maxHead, maxBody);

    static async Task<int> StatusOf(Task<HttpRequest> t) => (await Assert.ThrowsAsync<HttpParseException>(() => t)).StatusCode;

    [Fact]
    public async Task GetWithQueryAndTrailingSlash() {
        var r = await Parse("GET /api/sct-collimation/preview.png/?f=12 HTTP/1.1\r\nHost: nina:1891\r\n\r\n");
        Assert.Equal("GET", r.Method);
        Assert.Equal("/api/sct-collimation/preview.png", r.Path);
        Assert.Equal("f=12", r.Query);
        Assert.Equal("nina:1891", r.Headers["host"]); // header names are case-insensitive
        Assert.Equal("", r.Body);
    }

    [Theory]
    [InlineData(1)]    // byte by byte: head and body split across many reads
    [InlineData(7)]
    [InlineData(4096)] // head and body in one read
    public async Task Utf8BodyIsReadByByteCount(int chunk) {
        var body = "{\"note\":\"Größe – µm\"}";
        int bytes = Encoding.UTF8.GetByteCount(body);
        Assert.True(bytes > body.Length); // the case that broke the old char-counting reader
        var r = await Parse($"POST /api/sct-collimation/settings HTTP/1.1\r\ncontent-length: {bytes}\r\nContent-Type: application/json\r\n\r\n{body}", chunk);
        Assert.Equal("POST", r.Method);
        Assert.Equal(body, r.Body);
    }

    [Fact]
    public async Task BytesAfterTheBodyAreIgnored() {
        var r = await Parse("POST /x HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}GET /y HTTP/1.1\r\n\r\n");
        Assert.Equal("{}", r.Body);
    }

    [Fact]
    public async Task AbsoluteFormPercentEncodingAndLeadingEmptyLine() {
        var r = await Parse("\r\nget http://nina:1891/api/sct-collimation/tip/%31?x=1#frag HTTP/1.1\r\n\r\n");
        Assert.Equal("GET", r.Method);
        Assert.Equal("/api/sct-collimation/tip/1", r.Path);
        Assert.Equal("x=1", r.Query);
    }

    [Fact]
    public async Task RootPathStaysSlash() => Assert.Equal("/", (await Parse("GET / HTTP/1.1\r\n\r\n")).Path);

    [Fact]
    public async Task ClosedBeforeCompleteHeadGivesNull() {
        Assert.Null(await Parse(""));
        Assert.Null(await Parse("GET /api/sct-collimation/status HTTP/1.1\r\nHost: x\r\n"));
    }

    [Theory]
    [InlineData("GET\r\n\r\n")]                                   // no target
    [InlineData("GET /a HTTP/1.1 extra\r\n\r\n")]                 // too many parts
    [InlineData("GET a/b HTTP/1.1\r\n\r\n")]                      // not origin form
    [InlineData("GET /a HTTP/1.1\r\nno colon here\r\n\r\n")]      // malformed header
    [InlineData("POST /a HTTP/1.1\r\nContent-Length: -5\r\n\r\n")]
    [InlineData("POST /a HTTP/1.1\r\nContent-Length: 12abc\r\n\r\n")]
    [InlineData("POST /a HTTP/1.1\r\nContent-Length: 2\r\nContent-Length: 3\r\n\r\n{}")]
    [InlineData("POST /a HTTP/1.1\r\nContent-Length: 10\r\n\r\n{}")]  // body ends early
    public async Task MalformedRequestsAreBadRequest(string raw) => Assert.Equal(400, await StatusOf(Parse(raw)));

    [Fact]
    public async Task OversizedBodyIs413WithoutReadingIt() =>
        Assert.Equal(413, await StatusOf(Parse("POST /a HTTP/1.1\r\nContent-Length: 2000000000\r\n\r\n", maxBody: 1024)));

    [Fact]
    public async Task OversizedHeadIs431() =>
        Assert.Equal(431, await StatusOf(Parse("GET /a HTTP/1.1\r\nX-Pad: " + new string('a', 5000) + "\r\n\r\n", chunk: 512, maxHead: 1024)));

    [Fact]
    public async Task ReadsFromRealSocketWithSplitWrites() {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try {
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var body = "{\"defocusMM\":1.5,\"note\":\"Öffnung\"}";
            var raw = Encoding.UTF8.GetBytes($"POST /api/sct-collimation/settings HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
            var client = Task.Run(async () => {
                using var c = new System.Net.Sockets.TcpClient { NoDelay = true };
                await c.ConnectAsync(System.Net.IPAddress.Loopback, port);
                var s = c.GetStream();
                // split inside the head terminator and inside a multi-byte character of the body
                foreach (var (from, to) in new[] { (0, 20), (20, raw.Length - body.Length - 2), (raw.Length - body.Length - 2, raw.Length - 4), (raw.Length - 4, raw.Length) }) {
                    await s.WriteAsync(raw.AsMemory(from, to - from));
                    await Task.Delay(20);
                }
                await Task.Delay(200);
            });
            using var server = await listener.AcceptTcpClientAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var r = await HttpRequestParser.ReadAsync(server.GetStream(), cts.Token);
            Assert.Equal("/api/sct-collimation/settings", r.Path);
            Assert.Equal(body, r.Body);
            await client;
        } finally {
            listener.Stop();
        }
    }

    [Fact]
    public async Task ChunkedTransferEncodingIsRejected() =>
        Assert.Equal(501, await StatusOf(Parse("POST /a HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n2\r\n{}\r\n0\r\n\r\n")));
}

public class HttpResponseFormatTests {
    [Fact]
    public void NonFiniteNumbersBecomeNull() {
        var json = JsonSerializer.Serialize(new { a = double.NaN, b = (double?)double.PositiveInfinity, c = (double?)null, d = 1.5, e = new[] { 2.0, double.NaN } },
                                            HttpResponseFormat.JsonOptions());
        Assert.Equal("{\"a\":null,\"b\":null,\"c\":null,\"d\":1.5,\"e\":[2,null]}", json);
    }

    [Fact]
    public void JsonUsesCamelCase() =>
        Assert.Equal("{\"medianRadiusPx\":3}", JsonSerializer.Serialize(new { MedianRadiusPx = 3 }, HttpResponseFormat.JsonOptions()));

    [Fact]
    public void ServerSentEventSplitsLines() {
        Assert.Equal("event: result\ndata: {\"a\":1}\n\n", HttpResponseFormat.ServerSentEvent("result", "{\"a\":1}"));
        Assert.Equal("data: a\ndata: b\ndata: c\n\n", HttpResponseFormat.ServerSentEvent(null, "a\r\nb\nc"));
    }

    [Theory]
    [InlineData(200, "OK")]
    [InlineData(204, "No Content")]
    [InlineData(400, "Bad Request")]
    [InlineData(413, "Content Too Large")]
    [InlineData(500, "Internal Server Error")]
    public void ReasonPhrases(int code, string reason) => Assert.Equal(reason, HttpResponseFormat.ReasonPhrase(code));
}
