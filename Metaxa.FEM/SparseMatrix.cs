namespace Metaxa.FEM;

/// <summary>
/// A square sparse matrix in compressed rows (CSR), both triangles stored, columns sorted in each row.
/// The pattern is fixed when it is made; values are added with <see cref="Add"/>.
/// </summary>
public sealed class SparseMatrix
{
    public int N { get; }
    public int[] RowStart { get; }
    public int[] Columns { get; }
    public double[] Values { get; }

    public SparseMatrix(int n, int[] rowStart, int[] columns)
    {
        N = n;
        RowStart = rowStart;
        Columns = columns;
        Values = new double[columns.Length];
    }

    public long NonZeros => Columns.Length;

    /// <summary>
    /// The pattern of the graph given by its edges (i, j) (each once, i ≠ j), plus the diagonal.
    /// </summary>
    public static SparseMatrix FromEdges(int n, List<long> edges)
    {
        // both directions as keys row * n + column, plus the diagonal; sort and drop duplicates
        var keys = new long[edges.Count * 2 + n];
        int c = 0;
        foreach (long e in edges)
        {
            long i = e >> 32, j = e & 0xffffffff;
            keys[c++] = i * n + j;
            keys[c++] = j * n + i;
        }
        for (long i = 0; i < n; i++) keys[c++] = i * n + i;
        Array.Sort(keys);
        int unique = 0;
        for (int k = 0; k < keys.Length; k++)
            if (k == 0 || keys[k] != keys[k - 1]) keys[unique++] = keys[k];

        var rowStart = new int[n + 1];
        var columns = new int[unique];
        for (int k = 0; k < unique; k++)
        {
            int row = (int)(keys[k] / n);
            columns[k] = (int)(keys[k] % n);
            rowStart[row + 1]++;
        }
        for (int i = 0; i < n; i++) rowStart[i + 1] += rowStart[i];
        return new SparseMatrix(n, rowStart, columns);
    }

    /// <summary>Position of (i, j) in <see cref="Values"/>, or -1 if it is not in the pattern.</summary>
    public int Find(int i, int j)
    {
        int k = Array.BinarySearch(Columns, RowStart[i], RowStart[i + 1] - RowStart[i], j);
        return k >= 0 ? k : -1;
    }

    public void Add(int i, int j, double value)
    {
        int k = Find(i, j);
        if (k < 0) throw new InvalidOperationException($"({i}, {j}) is not in the pattern.");
        Values[k] += value;
    }

    public double Diagonal(int i) => Values[Find(i, i)];

    /// <summary>y = A x.</summary>
    public void Multiply(double[] x, double[] y)
    {
        var rs = RowStart; var cols = Columns; var vals = Values;
        for (int i = 0; i < N; i++)
        {
            double s = 0;
            for (int k = rs[i]; k < rs[i + 1]; k++) s += vals[k] * x[cols[k]];
            y[i] = s;
        }
    }
}
