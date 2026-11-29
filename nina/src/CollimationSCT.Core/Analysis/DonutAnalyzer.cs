// Port of core/analysis.js (donut mode): finds the defocused stars ("donuts") in a frame and measures each one.
//
// Steps for one frame:
//   1. Background: the sky level is estimated in 64×64-pixel cells (a robust estimate that stars cannot pull up),
//      smoothed and subtracted. Its noise σ sets the detection threshold.
//   2. Detection: on a lightly blurred copy, connected regions brighter than 3σ become candidates ("blobs").
//      Too small, touching the edge, not round enough or saturated ones are dropped.
//   3. Per donut: from its centre, 120 brightness profiles are read outwards. Where a profile falls to half the
//      ring brightness is a point of the outer rim (the image of the primary's edge); where it rises to half
//      on the inside is a point of the hole (the secondary's shadow). A circle (the rim: with a slight
//      ellipticity) is fitted to each set of points; points cut away by vignetting are removed first.
//   4. Result per donut: rim and hole centre and radius with their errors, and the width of the rim edge
//      (a shaking telescope smears it; the shake protection uses that).
//
// Memory: with a FrameBuffers object (one per measurement session) the frame-sized arrays and the per-thread
// working memory (DonutScratch, with the EdgeFitter for the circle fits) are reused from frame to frame.
//
// Pixel convention: pixel (i, j) covers [i, i+1) x [j, j+1); its centre is (i + 0.5, j + 0.5).
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace CollimationSCT.Core.Analysis;

public sealed class Blob {
    public int X0, Y0, X1, Y1, Area;
    /// <summary>Peak: maximum of the background-subtracted image; RawPeak: maximum of the raw ADU frame
    /// (equals Peak when Detect gets no raw frame).</summary>
    public double Flux, Cx, Cy, Peak, RawPeak;
}

public sealed class CircleFit {
    public double Cx, Cy, R, Rms, Ex, Ey, ER;
    /// <summary>Ellipticity of the rim: the cos 2φ and sin 2φ terms of r(φ) (px).</summary>
    public double[] E2 = new double[2];
    public int Used, N;
    public double ClipFrac;
    /// <summary>The m = 2 term (ellipticity, astigmatism) is part of the rim fit.</summary>
    public bool M2;
}

/// <summary>Outer rim sharpness of one donut: median 20 %..80 % edge width (px) and its cos/sin(2a) anisotropy (px).</summary>
public sealed class EdgeWidth {
    public double Width;
    public double[] W2 = new double[2];
}

public sealed class Donut {
    public CircleFit Outer, Inner;
    public double RingLevel;
    public double[] Asym = new double[2];
    public double Flux;
    public Blob Blob;
    /// <summary>Null when fewer than 12 directions gave an edge width.</summary>
    public EdgeWidth Edge;
}

public sealed class FrameStats {
    public int Blobs, Saturated, Shape, FitFail, Used, NGood;
    public double MedR = double.NaN, MedRing = double.NaN, MedEdgeRms = double.NaN, MedRingSNR = double.NaN, P75RingSNR = double.NaN;
    /// <summary>Shake protection: median outer edge width (px) and the magnitude of the field-wide common
    /// direction of edge broadening (px; a shake smears all donuts the same way). NaN without edge data.</summary>
    public double MedEdgeWidth = double.NaN, EdgeSmear = double.NaN;
}

public sealed class FrameAnalysis {
    public List<Donut> Items = new();
    public double Sigma;
    public int W, H;
    public FrameStats Stats = new();
}

/// <summary>Reusable working memory for <see cref="DonutAnalyzer.AnalyseFrame"/>. Frames arrive one after another, so
/// one set serves a whole measurement. Without it every frame allocates three frame-sized float arrays (about
/// 100 MB each at 26 megapixels) that the garbage collector has to reclaim from the large-object heap with full
/// collections. Not thread-safe: one frame at a time. <see cref="Release"/> hands the memory back.</summary>
public sealed class FrameBuffers {
    float[] _image, _blurTemp, _blurred;
    double[] _residuals;
    internal int[] Stack;
    readonly ConcurrentBag<DonutScratch> _scratch = new();

    /// <summary>Bytes held by the frame-sized arrays.</summary>
    public long Bytes => 4L * ((_image?.Length ?? 0) + (_blurTemp?.Length ?? 0) + (_blurred?.Length ?? 0) + (Stack?.Length ?? 0)) + 8L * (_residuals?.Length ?? 0);

    public void Release() { _image = _blurTemp = _blurred = null; _residuals = null; Stack = null; _scratch.Clear(); }

    // every element is written before it is read, so the arrays need not be cleared
    internal float[] Image(int n) => Fit(ref _image, n);
    internal float[] BlurTemp(int n) => Fit(ref _blurTemp, n);
    internal float[] Blurred(int n) => Fit(ref _blurred, n);
    internal double[] Residuals(int n) => Fit(ref _residuals, n);
    static T[] Fit<T>(ref T[] a, int n) {
        var cur = a; // read once
        return cur != null && cur.Length >= n ? cur : a = GC.AllocateUninitializedArray<T>(n);
    }

    internal DonutScratch RentScratch() => _scratch.TryTake(out var s) ? s : new DonutScratch();
    /// <summary>Back into the pool; working memory that one unusually large blob blew up is not kept for the whole run.</summary>
    internal void ReturnScratch(DonutScratch s) { s.TrimLarge(); _scratch.Add(s); }
}

/// <summary>Working memory for measuring donuts, one per worker thread, reused from donut to donut.</summary>
sealed class DonutScratch {
    public float[] Stamp = Array.Empty<float>(), BlurTemp = Array.Empty<float>(), Blurred = Array.Empty<float>();
    public double[] Profile = Array.Empty<double>(), Sorted = Array.Empty<double>();
    public readonly EdgeFitter Fitter = new();
    public readonly List<double> OuterX = new(), OuterY = new(), InnerX = new(), InnerY = new(), EdgeAngle = new(), EdgeWidth = new(), Peaks = new();
    public static T[] AtLeast<T>(ref T[] a, int n) => a.Length >= n ? a : a = new T[n];

    /// <summary>Stamps above this many pixels (about 4 MB per array) are not kept between frames.</summary>
    const int KeepPixels = 1 << 20;
    public void TrimLarge() {
        if (Stamp.Length > KeepPixels) Stamp = Array.Empty<float>();
        if (BlurTemp.Length > KeepPixels) BlurTemp = Array.Empty<float>();
        if (Blurred.Length > KeepPixels) Blurred = Array.Empty<float>();
    }
}

public static class DonutAnalyzer {
    /// <summary>Frames from this size on use the thread pool for the pixel passes and the donut fits (results are
    /// identical: every row / column block / donut is computed independently and written to its own slot).</summary>
    const long ParallelMinPixels = 1 << 19;
    /// <summary>Threads for one frame (1: everything on the calling thread). Default: all cores but one, at most 8
    /// (N.I.N.A. keeps running beside it; more threads gain little).</summary>
    public static int MaxThreads { get; set; } = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
    static ParallelOptions Par => new() { MaxDegreeOfParallelism = Math.Max(1, MaxThreads) };

    // ---- detection and selection ----
    /// <summary>A blob is a connected region brighter than this many noise σ (on the blurred copy).</summary>
    const double DetectSigma = 3;
    /// <summary>Radius of the box blur before detection (px) and the smallest blob that counts (px²).</summary>
    const int DetectBlur = 2, MinBlobArea = 60;
    /// <summary>Round enough to be a donut: bounding box at most this elongated, and filled at least this much.</summary>
    const double MaxAspect = 1.35, MinFill = 0.55;
    // ---- one donut ----
    /// <summary>Brightness profiles per donut, read outwards from its centre.</summary>
    const int Directions = 120;
    /// <summary>Rim and hole edges are where a profile crosses this fraction of its ring brightness.</summary>
    const double EdgeLevel = 0.5;
    /// <summary>Step along a profile (px).</summary>
    const double ProfileStep = 0.2;
    /// <summary>Medians of up to this many values are taken in stack memory.</summary>
    const int StackValues = 512;

    // ---------- background ----------
    public static (Func<double, double, double> Bg, double Sigma) EstimateBackground(float[] data, int W, int H, int cell = 64) {
        var (bg, sigma) = Background(data, W, H, cell, null);
        return (bg.At, sigma);
    }

    static (BgGrid Grid, double Sigma) Background(float[] data, int W, int H, int cell, FrameBuffers buffers) {
        int nx = (W + cell - 1) / cell, ny = (H + cell - 1) / cell;
        var grid = new double[nx * ny];
        int sampleCount = ((cell + 1) / 2) * ((cell + 1) / 2);
        void CellRow(int gy) {
            // every second pixel of every second row; sorting the floats gives the same order as sorting them as doubles
            Span<float> buf = sampleCount <= 4096 ? stackalloc float[sampleCount] : new float[sampleCount];
            for (int gx = 0; gx < nx; gx++) {
                int x0 = gx * cell, y0 = gy * cell, x1 = Math.Min(W, x0 + cell), y1 = Math.Min(H, y0 + cell), cnt = 0;
                for (int y = y0; y < y1; y += 2) for (int x = x0; x < x1; x += 2) buf[cnt++] = data[y * W + x];
                var v = buf[..cnt];
                v.Sort();
                double med = v[cnt >> 1];
                double mad = (double)v[(int)(cnt * 0.75)] - v[(int)(cnt * 0.25)];
                double s = 0; int n = 0;
                foreach (double x in v) if (x < med + 2 * mad) { s += x; n++; }
                // mode estimate (Pearson): 3 med - 2 mean of the clipped values; a flat cell (mad = 0) has none below the median
                var mean = n > 0 ? s / n : med;
                grid[gy * nx + gx] = Math.Min(med, 3 * med - 2 * mean);
            }
        }
        if ((long)W * H < ParallelMinPixels) for (int gy = 0; gy < ny; gy++) CellRow(gy);
        else Parallel.For(0, ny, Par, CellRow);
        // 3×3 median of the cells: one cell with a big star or a satellite trail does not show
        var g2 = new double[nx * ny];
        Span<double> tmp = new double[9]; // a Span: tmp[..m] below must be a slice, not a copy
        for (int gy = 0; gy < ny; gy++) for (int gx = 0; gx < nx; gx++) {
            int m = 0;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) {
                int X = gx + dx, Y = gy + dy;
                if (X >= 0 && Y >= 0 && X < nx && Y < ny) tmp[m++] = grid[Y * nx + X];
            }
            tmp[..m].Sort();
            g2[gy * nx + gx] = tmp[m >> 1];
        }
        var bg = new BgGrid(g2, nx, ny, cell);
        // noise: robust spread (MAD) of about 200 000 sky-subtracted pixels spread over the frame
        int step = Math.Max(1, W * H / 200000), nRes = (W * H + step - 1) / step;
        var res = (buffers?.Residuals(nRes) ?? new double[nRes]).AsSpan(0, nRes);
        for (int i = 0, k = 0; i < W * H; i += step, k++) { int y = i / W, x = i - y * W; res[k] = data[i] - bg.At(x + 0.5, y + 0.5); }
        var md = Statistics.UpperMedian(res);
        for (int k = 0; k < res.Length; k++) res[k] = Math.Abs(res[k] - md);
        return (bg, Statistics.MadToSigma * Statistics.UpperMedian(res));
    }

    /// <summary>Bilinear interpolation of the cell-median grid (cell centres at (i + 0.5) * cell).</summary>
    sealed class BgGrid {
        readonly double[] _g; readonly int _nx, _ny, _cell;
        public BgGrid(double[] g, int nx, int ny, int cell) { _g = g; _nx = nx; _ny = ny; _cell = cell; }

        double Fx(double x, int n) => Math.Min(Math.Max((x - _cell / 2.0) / _cell, 0), n - 1);
        int Ix(double f, int n) => Math.Min((int)Math.Floor(f), Math.Max(n - 2, 0));

        public double At(double x, double y) {
            int nx = _nx, ny = _ny;
            double fx = Fx(x, nx), fy = Fx(y, ny);
            int ix = Ix(fx, nx), iy = Ix(fy, ny);
            double tx = nx > 1 ? fx - ix : 0, ty = ny > 1 ? fy - iy : 0;
            double G(int a, int b) => _g[Math.Min(b, ny - 1) * nx + Math.Min(a, nx - 1)];
            return (1 - tx) * (1 - ty) * G(ix, iy) + tx * (1 - ty) * G(ix + 1, iy) + (1 - tx) * ty * G(ix, iy + 1) + tx * ty * G(ix + 1, iy + 1);
        }

        /// <summary>outp = data - background, row by row. Same arithmetic as <see cref="At"/> per pixel (bit-identical),
        /// with the column terms tabulated once per frame.</summary>
        public void Subtract(float[] data, float[] outp, int W, int H) {
            int nx = _nx, ny = _ny;
            var c0 = new int[W]; var c1 = new int[W]; var tx = new double[W];
            for (int x = 0; x < W; x++) {
                double fx = Fx(x + 0.5, nx); int ix = Ix(fx, nx);
                tx[x] = nx > 1 ? fx - ix : 0; c0[x] = Math.Min(ix, nx - 1); c1[x] = Math.Min(ix + 1, nx - 1);
            }
            void Row(int y) {
                double fy = Fx(y + 0.5, ny); int iy = Ix(fy, ny);
                double ty = ny > 1 ? fy - iy : 0, uy = 1 - ty;
                var g = _g; int r0 = Math.Min(iy, ny - 1) * nx, r1 = Math.Min(iy + 1, ny - 1) * nx, o = y * W;
                for (int x = 0; x < W; x++) {
                    double t = tx[x], u = 1 - t; int a = c0[x], b = c1[x];
                    outp[o + x] = (float)(data[o + x] - (u * uy * g[r0 + a] + t * uy * g[r0 + b] + u * ty * g[r1 + a] + t * ty * g[r1 + b]));
                }
            }
            if ((long)W * H < ParallelMinPixels) for (int y = 0; y < H; y++) Row(y);
            else Parallel.For(0, H, Par, Row);
        }
    }

    public static (float[] Img, double Sigma) SubtractBackground(float[] data, int W, int H, int cell = 64) => SubtractBackground(data, W, H, cell, null);

    /// <summary>With <paramref name="buffers"/> the result goes into its reused image array (longer than W·H is possible).</summary>
    static (float[] Img, double Sigma) SubtractBackground(float[] data, int W, int H, int cell, FrameBuffers buffers) {
        var (bg, sigma) = Background(data, W, H, cell, buffers);
        var outp = buffers?.Image(W * H) ?? new float[W * H];
        // exact per-pixel evaluation (interpolating per block would be faster but changes the numerics vs. the JS reference)
        bg.Subtract(data, outp, W, H);
        return (outp, sigma);
    }

    // ---------- detection ----------
    public static float[] BoxBlur(float[] img, int W, int H, int r) => BoxBlur(img, W, H, r, new float[W * H], new float[W * H]);

    /// <summary>Mean over a (2r+1)×(2r+1) box, into <paramref name="outp"/> (<paramref name="tmp"/>: scratch); both at least W·H long.</summary>
    static float[] BoxBlur(float[] img, int W, int H, int r, float[] tmp, float[] outp) {
        int n = 2 * r + 1;
        // horizontal running sum per row
        void RowPass(int y) {
            int o = y * W;
            double s = 0;
            for (int x = -r; x <= r; x++) s += img[o + Math.Min(W - 1, Math.Max(0, x))];
            for (int x = 0; x < W; x++) {
                tmp[o + x] = (float)(s / n);
                s += img[o + Math.Min(W - 1, x + r + 1)] - img[o + Math.Max(0, x - r)];
            }
        }
        // vertical running sums, one accumulator per column, walking down the rows (cache-friendly; per column the
        // same sequence of operations as a column-by-column walk, so the result is bit-identical)
        const int Block = 512;
        void ColumnPass(int blk) {
            int x0 = blk * Block, x1 = Math.Min(W, x0 + Block);
            var acc = new double[x1 - x0];
            for (int y = -r; y <= r; y++) { int o = Math.Min(H - 1, Math.Max(0, y)) * W; for (int x = x0; x < x1; x++) acc[x - x0] += tmp[o + x]; }
            for (int y = 0; y < H; y++) {
                int o = y * W, add = Math.Min(H - 1, y + r + 1) * W, sub = Math.Max(0, y - r) * W;
                for (int x = x0; x < x1; x++) {
                    ref double a = ref acc[x - x0];
                    outp[o + x] = (float)(a / n);
                    a += tmp[add + x] - tmp[sub + x];
                }
            }
        }
        int blocks = (W + Block - 1) / Block;
        if ((long)W * H < ParallelMinPixels) { for (int y = 0; y < H; y++) RowPass(y); for (int b = 0; b < blocks; b++) ColumnPass(b); }
        else { Parallel.For(0, H, Par, RowPass); Parallel.For(0, blocks, Par, ColumnPass); }
        return outp;
    }

    /// <summary>Connected regions above k sigma (on a box-blurred copy). <paramref name="raw"/>: optional ADU frame for Blob.RawPeak.</summary>
    public static List<Blob> Detect(float[] img, int W, int H, double sigma, double k = DetectSigma, int blur = DetectBlur, int minArea = MinBlobArea, int edge = 4,
                                    int maxArea = 1_000_000, float[] raw = null) => Detect(img, W, H, sigma, k, blur, minArea, edge, maxArea, raw, null);

    static List<Blob> Detect(float[] img, int W, int H, double sigma, double k, int blur, int minArea, int edge, int maxArea, float[] raw, FrameBuffers buffers) {
        raw ??= img;
        var thr = k * sigma / (2 * blur + 1);
        var blobs = new List<Blob>();
        if (double.IsNaN(thr)) return blobs; // NaN sigma: every pixel would become a blob of its own
        var sm = buffers == null ? BoxBlur(img, W, H, blur) : BoxBlur(img, W, H, blur, buffers.BlurTemp(W * H), buffers.Blurred(W * H));
        // flood fill; a labelled pixel is set to -inf in sm: below any threshold, so it is neither a seed nor pushed again
        var stack = buffers?.Stack ?? new int[Math.Min(W * H, 1 << 16)];
        for (int p = 0; p < W * H; p++) {
            if (sm[p] <= thr) continue;
            int sp = 0;
            stack[sp++] = p; sm[p] = float.NegativeInfinity;
            var b = new Blob { X0 = W, Y0 = H, X1 = 0, Y1 = 0, Peak = double.NegativeInfinity, RawPeak = double.NegativeInfinity };
            double sx = 0, sy = 0;
            while (sp > 0) {
                int q = stack[--sp], y = q / W, x = q - y * W;
                b.Area++;
                double v = img[q]; b.Flux += v; sx += v * (x + 0.5); sy += v * (y + 0.5);
                if (v > b.Peak) b.Peak = v;
                if (raw[q] > b.RawPeak) b.RawPeak = raw[q];
                if (x < b.X0) b.X0 = x; if (x > b.X1) b.X1 = x; if (y < b.Y0) b.Y0 = y; if (y > b.Y1) b.Y1 = y;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) {
                    int X = x + dx, Y = y + dy;
                    if (X < 0 || Y < 0 || X >= W || Y >= H) continue;
                    int rr = Y * W + X;
                    if (sm[rr] > thr) {
                        sm[rr] = float.NegativeInfinity;
                        if (sp == stack.Length) Array.Resize(ref stack, (int)Math.Min((long)W * H, 2L * stack.Length));
                        stack[sp++] = rr;
                    }
                }
            }
            b.Cx = sx / b.Flux; b.Cy = sy / b.Flux;
            if (b.Area >= minArea && b.Area <= maxArea && b.X0 >= edge && b.Y0 >= edge && b.X1 < W - edge && b.Y1 < H - edge) blobs.Add(b);
        }
        if (buffers != null) buffers.Stack = stack;
        return blobs;
    }

    static double Bilinear(float[] img, int W, int H, double x, double y) {
        double xc = x - 0.5, yc = y - 0.5;
        int ix = (int)Math.Floor(xc), iy = (int)Math.Floor(yc);
        if (ix < 0 || iy < 0 || ix >= W - 1 || iy >= H - 1) return double.NaN;
        double fx = xc - ix, fy = yc - iy; int p = iy * W + ix;
        return (1 - fx) * (1 - fy) * img[p] + fx * (1 - fy) * img[p + 1] + (1 - fx) * fy * img[p + W] + fx * fy * img[p + W + 1];
    }

    // ---------- circle fits (see EdgeFitter) ----------
    static ReadOnlySpan<double> Values(IList<double> v) => v switch {
        double[] a => a,
        List<double> l => CollectionsMarshal.AsSpan(l),
        _ => v.ToArray(),
    };

    /// <summary>Circle through edge points, robust against outliers (see <see cref="EdgeFitter.Circle"/>).</summary>
    public static CircleFit FitCircle(IList<double> xs, IList<double> ys, int iters = 8) => new EdgeFitter().Circle(Values(xs), Values(ys), iters);

    /// <summary>Rim model r(φ) = R + a2 cos 2φ + b2 sin 2φ around (cx, cy); the centre absorbs the first harmonic.</summary>
    public static CircleFit FitRimFourier(IList<double> xs, IList<double> ys, bool[] keep, CircleFit c0, bool m2) =>
        new EdgeFitter().RimFourier(Values(xs), Values(ys), keep, c0, m2);

    /// <summary>Rim of a donut that vignetting may have cut (see <see cref="EdgeFitter.Rim"/>; m2Start: with the
    /// ellipticity from the start, as the RC's astigmatism needs).</summary>
    public static CircleFit FitRim(IList<double> xs, IList<double> ys, double guardDeg = 6, double maxRemove = 0.6, bool m2Start = true) =>
        new EdgeFitter().Rim(Values(xs), Values(ys), guardDeg, maxRemove, m2Start);

    // ---------- donut measurement ----------
    public static Donut MeasureDonut(float[] img, int W, int H, Blob blob, int nAng = Directions, double level = EdgeLevel, int smooth = 1) =>
        MeasureDonut(img, W, H, blob, new DonutScratch(), nAng, level, smooth);

    static Donut MeasureDonut(float[] img, int W, int H, Blob blob, DonutScratch scratch, int nAng = Directions, double level = EdgeLevel, int smooth = 1) {
        double cx = blob.Cx, cy = blob.Cy;
        double R0 = ((blob.X1 - blob.X0) + (blob.Y1 - blob.Y0)) / 4.0 + 0.5;
        double R0init = R0;
        if (R0 < 5) return null;
        // a lightly smoothed copy of the donut's surroundings
        int pad = (int)Math.Ceiling(R0 * 0.5) + 6;
        int sx0 = Math.Max(0, blob.X0 - pad), sy0 = Math.Max(0, blob.Y0 - pad);
        int sx1 = Math.Min(W - 1, blob.X1 + pad), sy1 = Math.Min(H - 1, blob.Y1 + pad);
        int sw = sx1 - sx0 + 1, sh = sy1 - sy0 + 1;
        var st = DonutScratch.AtLeast(ref scratch.Stamp, sw * sh);
        for (int y = 0; y < sh; y++) img.AsSpan((sy0 + y) * W + sx0, sw).CopyTo(st.AsSpan(y * sw, sw));
        if (smooth > 0) st = BoxBlur(st, sw, sh, smooth, DonutScratch.AtLeast(ref scratch.BlurTemp, sw * sh), DonutScratch.AtLeast(ref scratch.Blurred, sw * sh));
        double At(double x, double y) => Bilinear(st, sw, sh, x - sx0, y - sy0);

        CircleFit outer = null, inner = null; double ringLevel = 0;
        List<double> ox = scratch.OuterX, oy = scratch.OuterY, ix = scratch.InnerX, iy = scratch.InnerY;
        List<double> wa = scratch.EdgeAngle, wv = scratch.EdgeWidth, peaks = scratch.Peaks;
        // up to three passes: re-centre on the fitted circles and read the profiles again
        for (int pass = 0; pass < 3; pass++) {
            ox.Clear(); oy.Clear(); ix.Clear(); iy.Clear(); peaks.Clear();
            wa.Clear(); wv.Clear(); // outer edge width (20 %..80 % of the ring peak) per direction
            double rmax = R0 * 1.35 + 4, dr = ProfileStep;
            int nS = (int)Math.Ceiling(rmax / dr);
            var prof = DonutScratch.AtLeast(ref scratch.Profile, nS);
            for (int k = 0; k < nAng; k++) {
                double a = 2 * Math.PI * (k + 0.5) / nAng, ca = Math.Cos(a), sa = Math.Sin(a);
                double pmax = double.NegativeInfinity; int imax = 0;
                for (int i = 0; i < nS; i++) {
                    var v = At(cx + i * dr * ca, cy + i * dr * sa);
                    prof[i] = double.IsNaN(v) ? 0 : v;
                    if (prof[i] > pmax) { pmax = prof[i]; imax = i; }
                }
                if (pmax <= 0) continue;
                peaks.Add(pmax);
                var lv = level * pmax;
                // outer edge: from outside inwards
                double CrossOut(double l) {
                    for (int i = nS - 1; i > imax; i--)
                        if (prof[i - 1] >= l && prof[i] < l) return (i - 1 + (prof[i - 1] - l) / (prof[i - 1] - prof[i])) * dr;
                    return double.NaN;
                }
                var ro = CrossOut(lv);
                if (double.IsFinite(ro)) { ox.Add(cx + ro * ca); oy.Add(cy + ro * sa); }
                // edge width: a shaking telescope smears the rim along the direction of motion
                var w = CrossOut(0.2 * pmax) - CrossOut(0.8 * pmax);
                if (double.IsFinite(w)) { wa.Add(a); wv.Add(w); }
                // hole edge: from the centre outwards, where the profile rises through the level
                if (prof[0] < lv) {
                    for (int i = 0; i < imax; i++) {
                        if (prof[i] < lv && prof[i + 1] >= lv) {
                            var r = (i + (lv - prof[i]) / (prof[i + 1] - prof[i])) * dr;
                            ix.Add(cx + r * ca); iy.Add(cy + r * sa);
                            break;
                        }
                    }
                }
            }
            outer = scratch.Fitter.Rim(CollectionsMarshal.AsSpan(ox), CollectionsMarshal.AsSpan(oy));
            if (outer == null || !double.IsFinite(outer.R) || outer.R < 3 || outer.R > 2 * R0init ||
                Math.Sqrt((outer.Cx - blob.Cx) * (outer.Cx - blob.Cx) + (outer.Cy - blob.Cy) * (outer.Cy - blob.Cy)) > R0init) return null;
            inner = ix.Count > 12 ? scratch.Fitter.Circle(CollectionsMarshal.AsSpan(ix), CollectionsMarshal.AsSpan(iy)) : null;
            if (inner != null && (!double.IsFinite(inner.R) || inner.R <= 0 || inner.R > outer.R ||
                Math.Sqrt((inner.Cx - outer.Cx) * (inner.Cx - outer.Cx) + (inner.Cy - outer.Cy) * (inner.Cy - outer.Cy)) > outer.R)) inner = null;
            double nx = inner != null ? (inner.Cx + outer.Cx) / 2 : outer.Cx, ny = inner != null ? (inner.Cy + outer.Cy) / 2 : outer.Cy;
            var moved = Math.Sqrt((nx - cx) * (nx - cx) + (ny - cy) * (ny - cy));
            cx = nx; cy = ny; R0 = outer.R;
            peaks.Sort();
            ringLevel = peaks.Count > 0 ? peaks[peaks.Count >> 1] : 0;
            if (moved < 0.02) break;
        }
        // brightness asymmetry of the ring (first harmonic of the mean ring brightness around the donut)
        var asym = new double[2];
        if (inner != null) {
            double r1 = inner.R + 0.35 * (outer.R - inner.R), r2 = inner.R + 0.75 * (outer.R - inner.R);
            double a0 = 0, a1 = 0, b1 = 0;
            for (int k = 0; k < 90; k++) {
                var a = 2 * Math.PI * (k + 0.5) / 90;
                double s = 0; int m = 0;
                for (var r = r1; r <= r2; r += 0.5) { var v = Bilinear(img, W, H, outer.Cx + r * Math.Cos(a), outer.Cy + r * Math.Sin(a)); if (!double.IsNaN(v)) { s += v; m++; } }
                if (m == 0) continue;
                s /= m; a0 += s; a1 += s * Math.Cos(a); b1 += s * Math.Sin(a);
            }
            if (a0 > 0) asym = new[] { 2 * a1 / a0, 2 * b1 / a0 };
        }
        return new Donut { Outer = outer, Inner = inner, RingLevel = ringLevel, Asym = asym, Flux = blob.Flux, Blob = blob, Edge = EdgeWidthOf(wa, wv, DonutScratch.AtLeast(ref scratch.Sorted, wv.Count)) };
    }

    /// <summary>Median outer-edge width and its cos/sin(2a) anisotropy (px) from the per-direction widths
    /// <paramref name="wv"/> at angles <paramref name="wa"/> (rad). Clipped or vignetted directions give
    /// outliers and are dropped. Null with fewer than 12 directions.</summary>
    public static EdgeWidth EdgeWidthOf(IReadOnlyList<double> wa, IReadOnlyList<double> wv) => EdgeWidthOf(wa, wv, new double[wv.Count]);

    /// <param name="buf">scratch, at least wv.Count long</param>
    static EdgeWidth EdgeWidthOf(IReadOnlyList<double> wa, IReadOnlyList<double> wv, double[] buf) {
        if (wv.Count < 12) return null;
        var sorted = buf.AsSpan(0, wv.Count);
        for (int k = 0; k < wv.Count; k++) sorted[k] = wv[k];
        var med = Statistics.UpperMedian(sorted);
        double c = 0, s = 0; int n = 0;
        for (int k = 0; k < wv.Count; k++) {
            if (wv[k] > 3 * med + 1) continue;
            c += wv[k] * Math.Cos(2 * wa[k]); s += wv[k] * Math.Sin(2 * wa[k]); n++;
        }
        return n < 12 ? null : new EdgeWidth { Width = med, W2 = new[] { 2 * c / n, 2 * s / n } };
    }

    /// <summary>Median of the finite values of <paramref name="f"/> over <paramref name="items"/> (sorted[n/2]); NaN if none.</summary>
    static double FiniteMedian<T>(List<T> items, Func<T, double> f) {
        Span<double> v = items.Count <= StackValues ? stackalloc double[items.Count] : new double[items.Count];
        int n = 0;
        foreach (var it in items) { var x = f(it); if (double.IsFinite(x)) v[n++] = x; }
        return Statistics.UpperMedian(v[..n]);
    }

    /// <summary>Full donut measurement of one frame (data in ADU). A blob counts as saturated when its raw peak
    /// exceeds <paramref name="satADU"/> (raw, not background-subtracted: a bright sky must not hide clipped stars).
    /// <paramref name="buffers"/>: reused working memory (see <see cref="FrameBuffers"/>); null allocates per frame.</summary>
    public static FrameAnalysis AnalyseFrame(float[] data, int W, int H, double satADU = 60000, double maxClip = 0.6, FrameBuffers buffers = null) {
        if (data == null || W <= 0 || H <= 0 || data.Length < (long)W * H) return new FrameAnalysis { W = W, H = H, Sigma = double.NaN };
        var (img, sigma) = SubtractBackground(data, W, H, 64, buffers);
        var blobs = Detect(img, W, H, sigma, DetectSigma, DetectBlur, MinBlobArea, 4, 1_000_000, data, buffers);
        var fa = new FrameAnalysis { Sigma = sigma, W = W, H = H };
        var st = fa.Stats;
        st.Blobs = blobs.Count;
        var cand = new List<Blob>();
        foreach (var b in blobs) {
            if (b.RawPeak > satADU) { st.Saturated++; continue; }
            int bw = b.X1 - b.X0 + 1, bh = b.Y1 - b.Y0 + 1;
            if (bw / (double)bh > MaxAspect || bh / (double)bw > MaxAspect) { st.Shape++; continue; }
            var fill = b.Area / (Math.PI * bw * bh / 4); // fraction of the inscribed ellipse that is lit
            if (fill < MinFill) { st.Shape++; continue; }
            cand.Add(b);
        }
        // donuts are independent: measured in parallel, collected in blob order (same result as one by one)
        var meas = new Donut[cand.Count];
        DonutScratch Rent() => buffers?.RentScratch() ?? new DonutScratch();
        void Return(DonutScratch s) => buffers?.ReturnScratch(s);
        if (cand.Count < 8) {
            var scratch = Rent();
            for (int i = 0; i < cand.Count; i++) meas[i] = MeasureDonut(img, W, H, cand[i], scratch);
            Return(scratch);
        } else Parallel.For(0, cand.Count, Par, Rent, (i, _, scratch) => { meas[i] = MeasureDonut(img, W, H, cand[i], scratch); return scratch; }, Return);
        foreach (var d in meas) {
            if (d != null && d.Inner != null && d.Outer.ClipFrac < maxClip) fa.Items.Add(d);
            else st.FitFail++;
        }
        st.MedR = FiniteMedian(fa.Items, d => d.Outer.R);
        st.MedRing = FiniteMedian(fa.Items, d => d.RingLevel);
        st.MedEdgeRms = FiniteMedian(fa.Items, d => d.Outer.Rms);
        // rim sharpness for the shake protection: median edge width and the field-wide common
        // direction of edge broadening (a shake smears all donuts the same way)
        var ew = fa.Items.Select(d => d.Edge).Where(e => e != null).ToList();
        if (ew.Count > 0) {
            st.MedEdgeWidth = FiniteMedian(ew, e => e.Width);
            double m0 = FiniteMedian(ew, e => e.W2[0]), m1 = FiniteMedian(ew, e => e.W2[1]);
            st.EdgeSmear = Math.Sqrt(m0 * m0 + m1 * m1);
        }
        st.MedRingSNR = FiniteMedian(fa.Items, d => d.RingLevel / sigma);
        var snrs = fa.Items.Select(d => d.RingLevel / sigma).OrderBy(v => v).ToList();
        st.P75RingSNR = snrs.Count > 0 ? snrs[(int)(snrs.Count * 0.75)] : double.NaN;
        st.NGood = snrs.Count(v => v >= 5);
        st.Used = fa.Items.Count;
        return fa;
    }
}
