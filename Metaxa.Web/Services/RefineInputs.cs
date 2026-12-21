using System.Globalization;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>The Refine panel's inputs; <see cref="ToSettings"/> makes the library's <see cref="RefineSettings"/>.</summary>
public sealed class RefineInputs
{
    public double Tolerance { get; set; } = 0.03;
    public int Rounds { get; set; } = 2;
    public double MinEdgeFraction { get; set; } = 0.25;

    public RefineSettings ToSettings() => new() { Tolerance = Tolerance, Rounds = Rounds, MinEdgeFraction = MinEdgeFraction };

    /// <summary>The tolerance as the angle the surface normal turns along one edge (about 8·δ/L), in degrees.</summary>
    public string ToleranceAngle => (8 * Tolerance * 180 / Math.PI).ToString("F0", CultureInfo.InvariantCulture);
}

/// <summary>How the mesh is drawn (View panel).</summary>
public sealed class ViewOptions
{
    public ClipAxis ClipAxis { get; set; } = ClipAxis.None;
    public double Clip { get; set; } = 0.5;
    public bool ClipFlip { get; set; }

    /// <summary>
    /// The clip shows the exact plane (the polygons where it cuts the tetrahedra, exact levels of a P1 function; the surface
    /// clipped on the GPU) instead of the tetrahedra on the kept side (the default: shows the mesh inside).
    /// </summary>
    public bool ExactCut { get; set; }
    public ColorMode ColorMode { get; set; } = ColorMode.Surface;
    public bool Wireframe { get; set; } = true;

    /// <summary>Contour lines between the levels of the function (colour mode Function); off by default.</summary>
    public bool Contours { get; set; }

    /// <summary>With a P2 solution shown: the wireframe also draws the 4 triangles each face is drawn as (off: only the mesh edges).</summary>
    public bool SubTriangles { get; set; }
}

public static class Fmt
{
    /// <summary>3 decimals, or a dash for no value.</summary>
    public static string F3(double? v) => v is double d ? d.ToString("F3", CultureInfo.InvariantCulture) : "–";
}
