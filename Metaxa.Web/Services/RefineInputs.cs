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
    /// Clip plane View: its unit normal, towards the camera as it was when taken (fixed afterwards, so the cut can be
    /// looked at from the side). Kept is the side away from the camera, so the near half is removed.
    /// </summary>
    public double[]? ViewNormal { get; set; }

    /// <summary>
    /// The clip shows the exact plane (the polygons where it cuts the tetrahedra, exact levels of a P1 function; the surface
    /// clipped on the GPU) instead of the tetrahedra on the kept side (the default: shows the mesh inside).
    /// </summary>
    public bool ExactCut { get; set; }
    public ColorMode ColorMode { get; set; } = ColorMode.Surface;
    public bool Wireframe { get; set; } = true;

    /// <summary>Smooth shading with the exact surface normals; off by default (flat shading shows the triangles).</summary>
    public bool Smooth { get; set; }

    /// <summary>Smooth shading: strength of a white Blinn-Phong highlight, 0 (matte) .. 1 (as ParaView's Specular).</summary>
    public double Gloss { get; set; } = 0.3;

    /// <summary>Feature curves (where two surfaces meet) as thick lines; off by default.</summary>
    public bool FeatureCurves { get; set; }

    /// <summary>Levels of g / solution u in continuous colours instead of 16 levels; off by default.</summary>
    public bool Continuous { get; set; }

    /// <summary>Contour lines between the levels of the function (colour mode Function); off by default.</summary>
    public bool Contours { get; set; }

    /// <summary>The colour range of a solution u.</summary>
    public ColorRange Range { get; set; } = ColorRange.All;

    /// <summary>The range set by hand (<see cref="ColorRange.Manual"/>); values outside get the end colours.</summary>
    public double RangeLow { get; set; }
    public double RangeHigh { get; set; } = 1;

    /// <summary>With a P2 solution shown: the wireframe also draws the 4 triangles each face is drawn as (off: only the mesh edges).</summary>
    public bool SubTriangles { get; set; }

    /// <summary>The probe: hovering (or tapping) the model shows the value under the cursor; off by default.</summary>
    public bool Probe { get; set; }

    /// <summary>Isosurfaces of the drawn function (levels of g, solution u); off by default.</summary>
    public bool Isosurfaces { get; set; }

    /// <summary>Several evenly spaced levels instead of the one at <see cref="IsoFraction"/>.</summary>
    public bool IsoMany { get; set; }

    /// <summary>The single level, as a fraction of the function's range (0 = min, 1 = max).</summary>
    public double IsoFraction { get; set; } = 0.5;

    /// <summary>The number of evenly spaced levels (min + k (max − min) / (n + 1), k = 1..n).</summary>
    public int IsoCount { get; set; } = 3;

    /// <summary>The model's boundary while isosurfaces are shown.</summary>
    public IsoBoundary IsoBoundary { get; set; } = IsoBoundary.Transparent;

    /// <summary>The isosurface levels as values in [low, high].</summary>
    public double[] IsoLevels(double low, double high) => IsoMany
        ? [.. Enumerable.Range(1, IsoCount).Select(k => low + k * (high - low) / (IsoCount + 1))]
        : [low + IsoFraction * (high - low)];
}

/// <summary>
/// How the model's boundary is drawn while isosurfaces are shown: transparent or hidden in the UI. Solid is only the
/// drawing without isosurfaces: a solid boundary would hide them, also with a clip plane (they lie in the kept part,
/// behind the cut), so the UI does not offer it (the user, 2026-12-22).
/// </summary>
public enum IsoBoundary { Solid, Transparent, Hidden }

/// <summary>
/// The range the colours of a solution cover: all its values (heat: over all frames, so a colour means the same at every
/// time), the frame shown (heat only), or set by hand (also to compare solutions).
/// </summary>
public enum ColorRange { All, Frame, Manual }

public static class Fmt
{
    /// <summary>3 decimals, or a dash for no value.</summary>
    public static string F3(double? v) => v is double d ? d.ToString("F3", CultureInfo.InvariantCulture) : "–";
}
