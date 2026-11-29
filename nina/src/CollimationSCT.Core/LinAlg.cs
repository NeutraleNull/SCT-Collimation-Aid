// Small dense linear algebra for the least-squares fits.
//
// Every fit in this project has a handful of unknowns (3 to about 14) and solves its "normal equations"
// N·x = b, where N collects how strongly the unknowns influence the measurements. That is done by Gaussian
// elimination with partial pivoting (the row with the largest entry is used first, which keeps rounding errors
// small).
//
// Matrices are stored row by row in one flat span: entry (row r, column c) of an n×n matrix is m[r * n + c].
// Up to StackLimit unknowns the work happens in stack memory, so solving allocates nothing on the heap.
namespace CollimationSCT.Core;

public static class LinAlg {
    /// <summary>Systems up to this many unknowns are solved in stack memory.</summary>
    const int StackLimit = 16;

    /// <summary>Solves a·x = b. <paramref name="a"/> and <paramref name="b"/> stay unchanged.</summary>
    public static double[] Solve(double[][] a, double[] b) {
        int n = b.Length;
        Span<double> m = n <= StackLimit ? stackalloc double[n * n] : new double[n * n];
        CopyRows(a, m, n);
        var x = (double[])b.Clone();
        SolveInPlace(m, x, n, 1);
        return x;
    }

    /// <summary>Solves a·x = b in place: <paramref name="a"/> (n×n, row by row) is used up, <paramref name="b"/>
    /// holds x afterwards.</summary>
    public static void SolveInPlace(Span<double> a, Span<double> b, int n) => SolveInPlace(a, b, n, 1);

    /// <summary>Row i of <paramref name="inv"/> = the solution of a·x = e_i, i.e. the transpose of a⁻¹ (n×n, row by row);
    /// <paramref name="a"/> is used up. For the symmetric normal matrices of the fits that is a⁻¹ itself: the parameter
    /// covariance (up to the noise scale).</summary>
    public static void InvertInPlace(Span<double> a, Span<double> inv, int n) {
        Span<double> x = n <= StackLimit ? stackalloc double[n * n] : new double[n * n];
        x.Clear();
        for (int i = 0; i < n; i++) x[i * n + i] = 1;
        SolveInPlace(a, x, n, n);
        // column j of x solves a·x = e_j; row i of the result is the solution for e_i (the same for symmetric a)
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) inv[i * n + j] = x[j * n + i];
    }

    /// <summary>Inverse of a (row i = the solution of a·x = e_i).</summary>
    public static double[][] Inverse(double[][] a) {
        int n = a.Length;
        Span<double> m = n <= StackLimit ? stackalloc double[n * n] : new double[n * n];
        Span<double> inv = n <= StackLimit ? stackalloc double[n * n] : new double[n * n];
        CopyRows(a, m, n);
        InvertInPlace(m, inv, n);
        var res = new double[n][];
        for (int i = 0; i < n; i++) res[i] = inv.Slice(i * n, n).ToArray();
        return res;
    }

    /// <summary>Gaussian elimination with partial pivoting for k right-hand sides at once: <paramref name="b"/> is n×k
    /// (row by row) and holds the k solutions as its columns afterwards.</summary>
    static void SolveInPlace(Span<double> a, Span<double> b, int n, int k) {
        for (int c = 0; c < n; c++) {
            // pivot: the row with the largest entry in this column
            int p = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(a[r * n + c]) > Math.Abs(a[p * n + c])) p = r;
            if (p != c) { SwapRows(a, n, c, p); SwapRows(b, k, c, p); }
            var piv = a[c * n + c];
            if (Math.Abs(piv) < 1e-300) continue; // singular: this unknown is not determined
            // remove this column from the rows below
            for (int r = c + 1; r < n; r++) {
                var f = a[r * n + c] / piv;
                if (f == 0) continue;
                for (int j = c; j < n; j++) a[r * n + j] -= f * a[c * n + j];
                for (int j = 0; j < k; j++) b[r * k + j] -= f * b[c * k + j];
            }
        }
        // back substitution, from the last unknown up
        for (int c = n - 1; c >= 0; c--) {
            for (int j = 0; j < k; j++) {
                var s = b[c * k + j];
                for (int i = c + 1; i < n; i++) s -= a[c * n + i] * b[i * k + j];
                b[c * k + j] = s / a[c * n + c];
            }
        }
    }

    static void SwapRows(Span<double> m, int width, int r1, int r2) {
        Span<double> a = m.Slice(r1 * width, width), b = m.Slice(r2 * width, width);
        for (int i = 0; i < width; i++) (a[i], b[i]) = (b[i], a[i]);
    }

    static void CopyRows(double[][] a, Span<double> m, int n) {
        for (int r = 0; r < n; r++) a[r].AsSpan(0, n).CopyTo(m.Slice(r * n, n));
    }

    /// <summary>Normal matrix Σ w·r·rᵀ of the equations <paramref name="rows"/> (weights <paramref name="w"/>, null: 1).</summary>
    public static double[][] Normal(IReadOnlyList<double[]> rows, IReadOnlyList<double> w, out int m) {
        m = rows[0].Length;
        var a = new double[m][];
        for (int i = 0; i < m; i++) a[i] = new double[m];
        for (int k = 0; k < rows.Count; k++) {
            var ww = w == null ? 1 : w[k]; var r = rows[k];
            for (int i = 0; i < m; i++) for (int j = 0; j < m; j++) a[i][j] += ww * r[i] * r[j];
        }
        return a;
    }

    /// <summary>Weighted least squares: the x that minimises Σ w·(r·x − rhs)².</summary>
    public static double[] Lstsq(IReadOnlyList<double[]> rows, IReadOnlyList<double> rhs, IReadOnlyList<double> w = null) {
        var a = Normal(rows, w, out int m);
        var b = new double[m];
        for (int k = 0; k < rows.Count; k++) {
            var ww = w == null ? 1 : w[k];
            for (int i = 0; i < m; i++) b[i] += ww * rows[k][i] * rhs[k];
        }
        return Solve(a, b);
    }

    /// <summary>Inverse of the normal matrix: the parameter covariance up to the noise scale.</summary>
    public static double[][] LstsqCov(IReadOnlyList<double[]> rows, IReadOnlyList<double> w = null) => Inverse(Normal(rows, w, out _));

    /// <summary>Inverse of a 2×2 matrix given row by row (m0 m1; m2 m3).</summary>
    public static double[] Inv2(double[] m) { var d = m[0] * m[3] - m[1] * m[2]; return new[] { m[3] / d, -m[1] / d, -m[2] / d, m[0] / d }; }
    /// <summary>2×2 matrix (row by row) times a 2-vector.</summary>
    public static double[] Mv(double[] m, double[] v) => new[] { m[0] * v[0] + m[1] * v[1], m[2] * v[0] + m[3] * v[1] };
}
