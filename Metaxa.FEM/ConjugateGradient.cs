using Metaxa.Meshing;

namespace Metaxa.FEM;

/// <summary>z = M⁻¹ r.</summary>
public interface IPreconditioner
{
    void Apply(double[] r, double[] z);
}

public sealed class IdentityPreconditioner : IPreconditioner
{
    public void Apply(double[] r, double[] z) => Array.Copy(r, z, r.Length);
}

public sealed class JacobiPreconditioner(SparseMatrix a) : IPreconditioner
{
    private readonly double[] _inverse = Enumerable.Range(0, a.N).Select(i => 1 / a.Diagonal(i)).ToArray();

    public void Apply(double[] r, double[] z)
    {
        for (int i = 0; i < r.Length; i++) z[i] = r[i] * _inverse[i];
    }
}

/// <summary>
/// Incomplete Cholesky IC(0): L Lᵀ ≈ A with L on the lower pattern of A. If a pivot is not positive the factorization
/// is repeated with the diagonal raised by a factor 1 + σ (σ = 1e-3, doubled each time; <see cref="Shift"/>).
/// </summary>
public sealed class IncompleteCholesky : IPreconditioner
{
    private readonly int _n;
    private readonly int[] _start;     // row i of L: _start[i] .. _start[i + 1] - 1, columns ascending, the diagonal last
    private readonly int[] _cols;
    private readonly double[] _vals;
    private readonly double[] _work;

    public double Shift { get; }

    public IncompleteCholesky(SparseMatrix a)
    {
        _n = a.N;
        _start = new int[_n + 1];
        for (int i = 0; i < _n; i++)
        {
            int c = 0;
            for (int k = a.RowStart[i]; k < a.RowStart[i + 1]; k++) if (a.Columns[k] <= i) c++;
            _start[i + 1] = _start[i] + c;
        }
        _cols = new int[_start[_n]];
        _vals = new double[_start[_n]];
        _work = new double[_n];
        for (int i = 0, p = 0; i < _n; i++)
            for (int k = a.RowStart[i]; k < a.RowStart[i + 1]; k++)
                if (a.Columns[k] <= i) _cols[p++] = a.Columns[k];

        double shift = 0;
        while (!Factor(a, shift))
            shift = shift == 0 ? 1e-3 : shift * 2;
        Shift = shift;
    }

    private bool Factor(SparseMatrix a, double shift)
    {
        for (int i = 0, p = 0; i < _n; i++)
            for (int k = a.RowStart[i]; k < a.RowStart[i + 1]; k++)
                if (a.Columns[k] <= i)
                    _vals[p++] = a.Columns[k] == i ? a.Values[k] * (1 + shift) : a.Values[k];

        for (int i = 0; i < _n; i++)
        {
            int ri = _start[i], diag = _start[i + 1] - 1;
            for (int p = ri; p < diag; p++)
            {
                // L_ik = (a_ik - Σ_{j<k} L_ij L_kj) / L_kk: sparse dot of the rows i and k up to column k
                int k = _cols[p];
                int q = ri, r = _start[k], rEnd = _start[k + 1] - 1;
                double s = _vals[p];
                while (q < p && r < rEnd)
                {
                    int cq = _cols[q], cr = _cols[r];
                    if (cq == cr) { s -= _vals[q] * _vals[r]; q++; r++; }
                    else if (cq < cr) q++;
                    else r++;
                }
                _vals[p] = s / _vals[rEnd];
            }
            double d = _vals[diag];
            for (int p = ri; p < diag; p++) d -= _vals[p] * _vals[p];
            if (!(d > 1e-14 * Math.Abs(_vals[diag]))) return false;
            _vals[diag] = Math.Sqrt(d);
        }
        return true;
    }

    public void Apply(double[] r, double[] z)
    {
        // L y = r
        for (int i = 0; i < _n; i++)
        {
            double s = r[i];
            int diag = _start[i + 1] - 1;
            for (int p = _start[i]; p < diag; p++) s -= _vals[p] * z[_cols[p]];
            z[i] = s / _vals[diag];
        }
        // Lᵀ z = y, by columns of Lᵀ = rows of L, from the last
        var y = _work;
        Array.Copy(z, y, _n);
        for (int i = _n - 1; i >= 0; i--)
        {
            int diag = _start[i + 1] - 1;
            double zi = y[i] / _vals[diag];
            z[i] = zi;
            for (int p = _start[i]; p < diag; p++) y[_cols[p]] -= _vals[p] * zi;
        }
    }
}

public readonly record struct CgResult(int Iterations, double RelativeResidual, bool Converged);

/// <summary>Preconditioned conjugate gradients for a symmetric positive definite system.</summary>
public static class ConjugateGradient
{
    /// <summary>
    /// Solves A x = b from the start x given. Progress (phase "Solving", fraction from the residual's decrease on a log scale)
    /// every 25 iterations, which is where the UI yields and cancellation is checked. work: 4 arrays of length N to reuse
    /// when many systems are solved.
    /// </summary>
    public static async Task<CgResult> SolveAsync(SparseMatrix a, double[] b, double[] x, IPreconditioner m,
        double tolerance, int maxIterations, MeshProgress? progress = null, CancellationToken ct = default,
        double[][]? work = null)
    {
        int n = a.N;
        var r = work?[0] ?? new double[n];
        var z = work?[1] ?? new double[n];
        var p = work?[2] ?? new double[n];
        var q = work?[3] ?? new double[n];

        double bNorm = Math.Sqrt(Dot(b, b));
        if (bNorm == 0)
        {
            Array.Clear(x);
            return new CgResult(0, 0, true);
        }

        a.Multiply(x, q);
        for (int i = 0; i < n; i++) r[i] = b[i] - q[i];
        double rNorm = Math.Sqrt(Dot(r, r));
        if (rNorm <= tolerance * bNorm) return new CgResult(0, rNorm / bNorm, true);

        m.Apply(r, z);
        Array.Copy(z, p, n);
        double rz = Dot(r, z);
        double logStart = Math.Log(rNorm / bNorm), logGoal = Math.Log(tolerance);

        for (int it = 1; it <= maxIterations; it++)
        {
            a.Multiply(p, q);
            double alpha = rz / Dot(p, q);
            for (int i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * q[i];
            }
            rNorm = Math.Sqrt(Dot(r, r));
            if (rNorm <= tolerance * bNorm) return new CgResult(it, rNorm / bNorm, true);

            m.Apply(r, z);
            double rzNew = Dot(r, z);
            double beta = rzNew / rz;
            rz = rzNew;
            for (int i = 0; i < n; i++) p[i] = z[i] + beta * p[i];

            if (it % 25 == 0)
            {
                ct.ThrowIfCancellationRequested();
                if (progress != null)
                {
                    double f = (Math.Log(rNorm / bNorm) - logStart) / (logGoal - logStart);
                    await progress("Solving", Math.Clamp(f, 0, 1));
                }
            }
        }
        return new CgResult(maxIterations, rNorm / bNorm, false);
    }

    private static double Dot(double[] u, double[] v)
    {
        double s = 0;
        for (int i = 0; i < u.Length; i++) s += u[i] * v[i];
        return s;
    }
}
