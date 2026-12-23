using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>What a FEM tool's adaptation of the mesh to its data left: for "back" and the panel's texts.</summary>
public sealed class FemAdaptState
{
    /// <summary>The mesh before this tool's first adaptation ("back"), or null.</summary>
    public TetMesh? Before { get; set; }

    /// <summary>The last check, for the current mesh.</summary>
    public AdaptReport? Report { get; set; }

    /// <summary>What the last adaptation did.</summary>
    public string? Info { get; set; }

    /// <summary>Another tool changed the mesh: going back past its work would undo it.</summary>
    public void ForgetMesh() => (Before, Report) = (null, null);

    public void Clear() => (Before, Report, Info) = (null, null, null);
}
