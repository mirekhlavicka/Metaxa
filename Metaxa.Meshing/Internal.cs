using System.Runtime.CompilerServices;

namespace Metaxa.Meshing;

/// <summary>
/// Hashing for 64-bit keys made of two 32-bit ids ((long)a &lt;&lt; 32 | b): edges.
/// The default long hash is a ^ b, which collides massively for such keys; this one mixes the bits first.
/// </summary>
internal sealed class PairKey : IEqualityComparer<long>
{
    public static readonly PairKey Comparer = new();

    public bool Equals(long a, long b) => a == b;

    public int GetHashCode(long key)
    {
        ulong h = (ulong)key * 0x9E3779B97F4A7C15UL;   // Fibonacci hashing: the high bits depend on all bits
        return (int)(h >> 32);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Edge(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
}

/// <summary>A triangle (three vertex ids, sorted) as a dictionary key.</summary>
internal readonly struct FaceKey : IEquatable<FaceKey>
{
    private readonly int _a, _b, _c;

    public FaceKey(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        _a = a; _b = b; _c = c;
    }

    public bool Equals(FaceKey o) => _a == o._a && _b == o._b && _c == o._c;
    public override bool Equals(object? obj) => obj is FaceKey o && Equals(o);

    public override int GetHashCode()
    {
        ulong h = (uint)_a * 0x9E3779B97F4A7C15UL;
        h = (h ^ (uint)_b) * 0xC2B2AE3D27D4EB4FUL;
        h = (h ^ (uint)_c) * 0x165667B19E3779F9UL;
        return (int)(h >> 32);
    }
}

/// <summary>Growable array with direct access to its storage (a List without the bounds checks on Add).</summary>
internal sealed class GrowList<T>(int capacity = 16)
{
    public T[] Items = new T[Math.Max(capacity, 4)];
    public int Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(T item)
    {
        if (Count == Items.Length) Array.Resize(ref Items, Items.Length * 2);
        Items[Count++] = item;
    }

    public Span<T> AsSpan() => Items.AsSpan(0, Count);
    public T[] ToArray() => Items.AsSpan(0, Count).ToArray();
}

/// <summary>"Items around each vertex" in compressed form: List[Start[v] .. Start[v+1]).</summary>
internal readonly struct Adjacency(int[] start, int[] list)
{
    public readonly int[] Start = start;
    public readonly int[] List = list;

    public ReadOnlySpan<int> Of(int v) => List.AsSpan(Start[v], Start[v + 1] - Start[v]);

    /// <summary>Tetrahedra around each vertex.</summary>
    public static Adjacency VertexTets(ReadOnlySpan<int> tets, int vertexCount)
    {
        var start = new int[vertexCount + 1];
        foreach (int v in tets) start[v + 1]++;
        for (int v = 0; v < vertexCount; v++) start[v + 1] += start[v];
        var fill = (int[])start.Clone();
        var list = new int[tets.Length];
        for (int i = 0; i < tets.Length; i++) list[fill[tets[i]]++] = i >> 2;
        return new Adjacency(start, list);
    }

    /// <summary>Vertices connected to each vertex by an edge (built from the tetrahedra around it).</summary>
    public static Adjacency VertexNeighbours(ReadOnlySpan<int> tets, Adjacency vertexTets, int vertexCount)
    {
        var start = new int[vertexCount + 1];
        var list = new GrowList<int>(vertexCount * 15);
        var seen = new HashSet<int>();
        for (int v = 0; v < vertexCount; v++)
        {
            seen.Clear();
            foreach (int t in vertexTets.Of(v))
                for (int c = 0; c < 4; c++)
                {
                    int w = tets[t * 4 + c];
                    if (w != v && seen.Add(w)) list.Add(w);
                }
            start[v + 1] = list.Count;
        }
        return new Adjacency(start, list.ToArray());
    }
}
