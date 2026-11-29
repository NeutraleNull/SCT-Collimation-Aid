// Robust statistics: medians and spreads that a few outliers (a hot pixel, a clipped donut) cannot pull away.
namespace CollimationSCT.Core;

public static class Statistics {
    /// <summary>Median absolute deviation (MAD) → standard deviation: for normally distributed noise the MAD is
    /// 0.6745 σ, so σ ≈ 1.4826 · MAD.</summary>
    public const double MadToSigma = 1.4826;

    /// <summary>The k-th smallest value (0-based), i.e. sorted[k], without sorting everything; reorders
    /// <paramref name="a"/>. Quickselect (O(n)) for NaN-free data, a full sort otherwise (NaN orders first, as in
    /// Array.Sort).</summary>
    public static double Select(Span<double> a, int k) {
        foreach (var v in a) if (double.IsNaN(v)) { a.Sort(); return a[k]; }
        int lo = 0, hi = a.Length - 1, budget = 64;
        while (hi > lo) {
            if (--budget < 0) { a.Slice(lo, hi - lo + 1).Sort(); return a[k]; } // degenerate pivots: bounded worst case
            int mid = lo + ((hi - lo) >> 1);
            double x = a[lo], y = a[mid], z = a[hi];
            double pivot = x < y ? (y < z ? y : x < z ? z : x) : (x < z ? x : y < z ? z : y); // median of three
            int i = lo, j = hi;
            while (i <= j) {
                while (a[i] < pivot) i++;
                while (a[j] > pivot) j--;
                if (i <= j) { (a[i], a[j]) = (a[j], a[i]); i++; j--; }
            }
            // a[lo..j] <= pivot <= a[i..hi], everything in between equals the pivot
            if (k <= j) hi = j; else if (k >= i) lo = i; else return a[k];
        }
        return a[k];
    }

    /// <summary>sorted[n / 2]: the median for an odd count, the upper of the two middle values for an even count
    /// (as the JS reference takes it); reorders <paramref name="a"/>. NaN for no data.</summary>
    public static double UpperMedian(Span<double> a) => a.Length == 0 ? double.NaN : Select(a, a.Length >> 1);
}
