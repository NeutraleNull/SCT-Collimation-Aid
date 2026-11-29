// FrameBuffers: the reused working memory of the frame analysis must not change any result, also when the frame
// size changes between frames (binning changed) and when the buffers were released in between.
using CollimationSCT.Core.Analysis;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class BufferReuseTests {
    static void Same(FrameAnalysis a, FrameAnalysis b) {
        Assert.Equal(a.Sigma, b.Sigma);
        Assert.Equal(a.Stats.Blobs, b.Stats.Blobs);
        Assert.Equal(a.Items.Count, b.Items.Count);
        for (int i = 0; i < a.Items.Count; i++) {
            Assert.Equal(a.Items[i].Outer.Cx, b.Items[i].Outer.Cx);
            Assert.Equal(a.Items[i].Outer.R, b.Items[i].Outer.R);
            Assert.Equal(a.Items[i].Outer.ER, b.Items[i].Outer.ER);
            Assert.Equal(a.Items[i].Inner.Cy, b.Items[i].Inner.Cy);
            Assert.Equal(a.Items[i].Edge?.Width, b.Items[i].Edge?.Width);
        }
    }

    /// <summary>The top-left w×h part of a frame.</summary>
    static float[] Crop(float[] d, int W, int w, int h) {
        var c = new float[w * h];
        for (int y = 0; y < h; y++) d.AsSpan(y * W, w).CopyTo(c.AsSpan(y * w, w));
        return c;
    }

    [SkippableFact]
    public void ReusedBuffersGiveTheSameResultAsFreshOnes() {
        Skip.If(SessionTests.FixtureDir() == null, SessionTests.Missing);
        var (_, root) = SessionTests.Load("c8");
        var frames = SessionTests.Frames(root, "both");
        var f0 = frames[0]; var f1 = frames[1];
        var small = Crop(f1.Data, f1.W, 900, 700);
        var buffers = new FrameBuffers();
        // big, small, big again: the arrays sized for the big frame are reused for the small one
        Same(DonutAnalyzer.AnalyseFrame(f0.Data, f0.W, f0.H), DonutAnalyzer.AnalyseFrame(f0.Data, f0.W, f0.H, buffers: buffers));
        var heldBig = buffers.Bytes;
        Same(DonutAnalyzer.AnalyseFrame(small, 900, 700), DonutAnalyzer.AnalyseFrame(small, 900, 700, buffers: buffers));
        // the frame-sized arrays are reused; only the noise sample (about 200 000 pixels) may grow a little
        Assert.InRange(buffers.Bytes, heldBig, heldBig + (1 << 20));
        Same(DonutAnalyzer.AnalyseFrame(f1.Data, f1.W, f1.H), DonutAnalyzer.AnalyseFrame(f1.Data, f1.W, f1.H, buffers: buffers));
        buffers.Release();
        Assert.Equal(0, buffers.Bytes);
        Same(DonutAnalyzer.AnalyseFrame(f0.Data, f0.W, f0.H), DonutAnalyzer.AnalyseFrame(f0.Data, f0.W, f0.H, buffers: buffers));
    }

    [SkippableFact]
    public void SessionReleasesItsBuffers() {
        Skip.If(SessionTests.FixtureDir() == null, SessionTests.Missing);
        var (sc, root) = SessionTests.Load("c8");
        var frames = SessionTests.Frames(root, "both");
        var a = new CollimationSession(sc); var b = new CollimationSession(sc);
        SessionResult ra = null, rb = null;
        for (int i = 0; i < frames.Count; i++) {
            ra = a.AddFrame(frames[i].Data, frames[i].W, frames[i].H, frames[i].Focus, 2);
            if (i == 2) b.ReleaseBuffers(); // a stop in the middle must not change anything
            rb = b.AddFrame(frames[i].Data, frames[i].W, frames[i].H, frames[i].Focus, 2);
        }
        Assert.Equal(ra.Coma, rb.Coma);
        Assert.Equal(ra.T, rb.T);
        Assert.Equal(ra.T, rb.T);
    }
}
