namespace K7Mix.Core.Spatial;

/// <summary>The few dense real-matrix operations the decoder and rotations need.</summary>
internal static class LinearAlgebra
{
    /// <summary>
    /// The regularised, optionally weighted least-squares inverse of a tall matrix A
    /// (rows × columns): (AᵀWA + λI)⁻¹AᵀW, with λ scaled to AᵀWA's mean diagonal.
    /// </summary>
    public static double[,] PseudoInverse(double[,] a, double relativeLambda, double[]? weights = null)
    {
        var rows = a.GetLength(0);
        var cols = a.GetLength(1);
        var ata = new double[cols, cols];
        for (var i = 0; i < cols; i++)
        {
            for (var j = i; j < cols; j++)
            {
                double s = 0;
                for (var k = 0; k < rows; k++) s += a[k, i] * (weights?[k] ?? 1) * a[k, j];
                ata[i, j] = s;
                ata[j, i] = s;
            }
        }
        double trace = 0;
        for (var i = 0; i < cols; i++) trace += ata[i, i];
        var lambda = relativeLambda * trace / cols;
        for (var i = 0; i < cols; i++) ata[i, i] += lambda;
        var inv = Invert(ata);
        var result = new double[cols, rows];
        for (var i = 0; i < cols; i++)
        {
            for (var k = 0; k < rows; k++)
            {
                double s = 0;
                for (var j = 0; j < cols; j++) s += inv[i, j] * a[k, j];
                result[i, k] = s * (weights?[k] ?? 1);
            }
        }
        return result;
    }

    public static double[,] Multiply(double[,] a, double[,] b)
    {
        var n = a.GetLength(0);
        var m = a.GetLength(1);
        var p = b.GetLength(1);
        if (b.GetLength(0) != m) throw new ArgumentException("Matrix sizes do not match.");
        var c = new double[n, p];
        for (var i = 0; i < n; i++)
        {
            for (var k = 0; k < m; k++)
            {
                var aik = a[i, k];
                if (aik == 0) continue;
                for (var j = 0; j < p; j++) c[i, j] += aik * b[k, j];
            }
        }
        return c;
    }

    /// <summary>Gauss–Jordan inverse with partial pivoting.</summary>
    public static double[,] Invert(double[,] m)
    {
        var n = m.GetLength(0);
        var a = (double[,])m.Clone();
        var inv = new double[n, n];
        for (var i = 0; i < n; i++) inv[i, i] = 1;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++)
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            if (Math.Abs(a[pivot, col]) < 1e-300) throw new InvalidOperationException("Singular matrix.");
            if (pivot != col)
            {
                for (var j = 0; j < n; j++)
                {
                    (a[col, j], a[pivot, j]) = (a[pivot, j], a[col, j]);
                    (inv[col, j], inv[pivot, j]) = (inv[pivot, j], inv[col, j]);
                }
            }
            var d = a[col, col];
            for (var j = 0; j < n; j++)
            {
                a[col, j] /= d;
                inv[col, j] /= d;
            }
            for (var r = 0; r < n; r++)
            {
                if (r == col) continue;
                var f = a[r, col];
                if (f == 0) continue;
                for (var j = 0; j < n; j++)
                {
                    a[r, j] -= f * a[col, j];
                    inv[r, j] -= f * inv[col, j];
                }
            }
        }
        return inv;
    }
}
