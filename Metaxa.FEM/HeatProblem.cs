namespace Metaxa.FEM;

/// <summary>
/// c ∂u/∂t = ∇·(k ∇u) + f in the domain, u = u0 at the start, with a condition per surface (<see cref="BoundaryCondition"/>);
/// surfaces without one are Neumann 0 (insulated). The source and the conditions' values are formulas in x, y, z and the
/// time t.
/// </summary>
public sealed record HeatProblem
{
    /// <summary>Heat capacity per volume c &gt; 0 (a constant).</summary>
    public double Capacity { get; init; } = 1;

    /// <summary>Conductivity k &gt; 0 (a constant).</summary>
    public double Conductivity { get; init; } = 1;

    /// <summary>The source f(x, y, z, t) as a formula.</summary>
    public string Source { get; init; } = "0";

    /// <summary>The initial value u0(x, y, z) as a formula (without t).</summary>
    public string Initial { get; init; } = "0";

    public IReadOnlyList<BoundaryCondition> Conditions { get; init; } = [];
}

/// <summary>The time interval, its frames and steps, and the linear solver.</summary>
public sealed record HeatSettings
{
    public double StartTime { get; init; }
    public double EndTime { get; init; } = 1;

    /// <summary>The solution is kept at <see cref="Frames"/> + 1 evenly spaced times, the start included.</summary>
    public int Frames { get; init; } = 100;

    /// <summary>Time steps from one frame to the next: more steps make u more accurate in time without more memory.</summary>
    public int StepsPerFrame { get; init; } = 1;

    public Elements Elements { get; init; } = Elements.P1;

    public Preconditioner Preconditioner { get; init; } = Preconditioner.IncompleteCholesky;

    /// <summary>Each step's system is solved until ‖r‖ ≤ tolerance · ‖b‖.</summary>
    public double Tolerance { get; init; } = 1e-8;

    public int MaxIterations { get; init; } = 10_000;

    /// <summary>Throws <see cref="ArgumentException"/> with a text for the user.</summary>
    public void Validate()
    {
        if (!double.IsFinite(StartTime) || !double.IsFinite(EndTime) || !(EndTime > StartTime))
            throw new ArgumentException("The end time must be greater than the start time.");
        if (Frames < 1) throw new ArgumentException("There must be at least 1 frame.");
        if (StepsPerFrame < 1) throw new ArgumentException("There must be at least 1 step per frame.");
    }
}

/// <summary>
/// The solution in time. The solver hands it out with frame 0 and adds the other frames as it computes them
/// (<see cref="ReadyFrames"/>), so they can be shown while it runs and are kept when it is cancelled.
/// </summary>
public sealed class HeatSolution
{
    private readonly float[][] _frames;
    private readonly double[] _min, _max;

    internal HeatSolution(HeatSettings settings)
    {
        Settings = settings;
        _frames = new float[settings.Frames + 1][];
        _min = new double[settings.Frames + 1];
        _max = new double[settings.Frames + 1];
    }

    public HeatSettings Settings { get; }

    /// <summary>Frames computed so far (at least 1), of <see cref="FrameCount"/>.</summary>
    public int ReadyFrames { get; private set; }
    public int FrameCount => _frames.Length;
    public bool IsComplete => ReadyFrames == FrameCount;

    /// <summary>u at the nodes in a computed frame: the vertices, for P2 then the edge nodes. Single precision: for drawing.</summary>
    public float[] Frame(int k) => k < ReadyFrames ? _frames[k] : throw new ArgumentOutOfRangeException(nameof(k));

    public double Time(int k) => Settings.StartTime + (Settings.EndTime - Settings.StartTime) * k / Settings.Frames;

    /// <summary>The smallest and the largest nodal value of a computed frame.</summary>
    public (double Min, double Max) Range(int k) => k < ReadyFrames ? (_min[k], _max[k]) : throw new ArgumentOutOfRangeException(nameof(k));

    /// <summary>The smallest and the largest nodal value over the frames computed so far.</summary>
    public (double Min, double Max) TotalRange { get; private set; } = (double.PositiveInfinity, double.NegativeInfinity);

    /// <summary>u at the nodes in the last computed frame, in double precision.</summary>
    public double[] Last { get; private set; } = [];

    /// <summary>
    /// P2: the positions of the edge nodes (their values follow the vertices in each frame) and the 6 edges of each
    /// tetrahedron, as in <see cref="PoissonSolution"/>; empty for P1.
    /// </summary>
    public double[] EdgeX { get; internal init; } = [];
    public double[] EdgeY { get; internal init; } = [];
    public double[] EdgeZ { get; internal init; } = [];
    public int[] TetEdges { get; internal init; } = [];
    public int CurvedEdges { get; internal init; }
    public int StraightenedEdges { get; internal init; }

    public int Unknowns { get; internal set; }
    public long NonZeros { get; internal set; }

    /// <summary>Time steps done, and the iterations of conjugate gradients over all of them.</summary>
    public int Steps { get; internal set; }
    public long Iterations { get; internal set; }

    /// <summary>Surface labels named in the conditions that the mesh does not have.</summary>
    public IReadOnlyList<string> UnmatchedSurfaces { get; internal set; } = [];

    public double AssemblyMilliseconds { get; internal set; }
    public double SolveMilliseconds { get; internal set; }

    internal void Add(double[] u)
    {
        var frame = new float[u.Length];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int i = 0; i < u.Length; i++)
        {
            frame[i] = (float)u[i];
            min = Math.Min(min, u[i]);
            max = Math.Max(max, u[i]);
        }
        _frames[ReadyFrames] = frame;
        (_min[ReadyFrames], _max[ReadyFrames]) = (min, max);
        TotalRange = (Math.Min(TotalRange.Min, min), Math.Max(TotalRange.Max, max));
        Last = [.. u];
        ReadyFrames++;
    }
}
