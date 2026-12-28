using System.Globalization;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

public enum SettingsField { Box, Divisions, Constraints }

/// <summary>An input the build rejected, shown next to that input.</summary>
public sealed record FieldError(SettingsField Field, string Message);

/// <summary>
/// The Domain panel's inputs. <see cref="MeshSettings"/> is an init-only record, so the form edits this class and
/// <see cref="ToSettings"/> makes the settings of a build. Axis 0, 1, 2 = x, y, z.
/// </summary>
public sealed class DomainInputs
{
    public double[] Min { get; } = [-1, -1, -1];
    public double[] Max { get; } = [1, 1, 1];
    public int[] Divisions { get; } = [16, 16, 16];
    public string Constraints { get; set; } = Examples.All[0].Constraints;
    public string ExampleName { get; set; } = Examples.All[0].Name;

    /// <summary>The name of the user's file these inputs were opened from, or null.</summary>
    public string? FileName { get; set; }

    /// <summary>The FEM panel advises the curvature refinement before solving (<see cref="Example.RefineFirst"/>).</summary>
    public bool RefineFirst { get; set; }
    public bool QualityMesh { get; set; }

    /// <summary>Reveal features smaller than a cell (refines the background mesh before cutting), with its sub-options.</summary>
    public bool RevealSmallFeatures { get; set; }
    public int RevealHalvings { get; set; } = 2;
    public bool RevealCurvature { get; set; }

    /// <summary>Meshes for sdf(name) are moved and scaled to the cube [-1, 1]³ (their proportions kept).</summary>
    public bool ScaleMeshes { get; set; } = true;

    /// <summary>
    /// Inside / outside of the meshes by the winding number (robust for overlapping or self-intersecting parts and
    /// inner shells; slower). Off by default.
    /// </summary>
    public bool WindingMeshes { get; set; }

    /// <summary>The mesh chosen in the Meshes section (for its information and "Box from mesh").</summary>
    public string MeshName { get; set; } = MeshLibrary.DefaultName;

    /// <summary>Set by a rejected build, cleared when that input is edited.</summary>
    public FieldError? FieldError { get; set; }

    public void Apply(Example ex)
    {
        ExampleName = ex.Name;
        FileName = null;
        RefineFirst = ex.RefineFirst;
        Constraints = ex.Constraints;
        if (ex.Reveal) RevealSmallFeatures = true;      // the example needs it; other examples leave the choice alone
        if (ex.Halvings > 0) RevealHalvings = ex.Halvings;
        if (ex.Curvature) RevealCurvature = true;
        if (ex.Quality) QualityMesh = true;
        if (ex.Mesh is { } mesh) { ScaleMeshes = ex.ScaleMeshes; MeshName = mesh; WindingMeshes = ex.Winding; }   // examples are written for the fitted mesh
        for (int a = 0; a < 3; a++)
        {
            Min[a] = ex.Min[a];
            Max[a] = ex.Max[a];
            Divisions[a] = ex.Divisions[a];
        }
        FieldError = null;
    }

    public void ClearError(SettingsField field)
    {
        if (FieldError?.Field == field) FieldError = null;
    }

    /// <summary>
    /// The box around the mesh with a margin of 5 % of its longest side; the longest axis keeps the largest of the current
    /// divisions and the others get (nearly) cubic cells.
    /// </summary>
    public void SetBoxAround(LoadedMesh mesh)
    {
        var (lo, hi) = (mesh.Sdf.Min, mesh.Sdf.Max);
        double[] min = [lo.X, lo.Y, lo.Z], max = [hi.X, hi.Y, hi.Z];
        double size = Math.Max(max[0] - min[0], Math.Max(max[1] - min[1], max[2] - min[2])), margin = 0.05 * size;
        double h = (size + 2 * margin) / Math.Max(1, Divisions.Max());
        for (int a = 0; a < 3; a++)
        {
            Min[a] = Nice(min[a] - margin, size);
            Max[a] = Nice(max[a] + margin, size);
            Divisions[a] = Math.Max(1, (int)Math.Round((Max[a] - Min[a]) / h));
        }
        FieldError = null;
    }

    /// <summary>Rounded to 3 significant digits of the size (readable box inputs).</summary>
    private static double Nice(double v, double size)
    {
        int e = (int)Math.Floor(Math.Log10(size)) - 2;
        if (e < 0) return Math.Round(v, Math.Min(15, -e));       // decimal digits: no 32.300000000000004
        double step = Math.Pow(10, e);
        return Math.Round(v / step) * step;
    }

    /// <summary>Sets the y and z divisions so that the cells are (nearly) cubes, like x.</summary>
    public void MakeCellsCubic()
    {
        if (!(Max[0] > Min[0]) || Divisions[0] < 1) return;
        double h = (Max[0] - Min[0]) / Divisions[0];
        for (int a = 1; a < 3; a++) Divisions[a] = Math.Max(1, (int)Math.Round((Max[a] - Min[a]) / h));
        ClearError(SettingsField.Divisions);
    }

    public string DivisionsNote => $"{Divisions[0]}×{Divisions[1]}×{Divisions[2]}";

    public string CellInfo
    {
        get
        {
            for (int a = 0; a < 3; a++)
                if (!(Max[a] > Min[a]) || Divisions[a] < 1) return "";
            var inv = CultureInfo.InvariantCulture;
            string Cell(int a) => ((Max[a] - Min[a]) / Divisions[a]).ToString("G3", inv);
            long tets = (long)Divisions[0] * Divisions[1] * Divisions[2] * 12;
            return $"Cell {Cell(0)} × {Cell(1)} × {Cell(2)}, about {tets:N0} background tetrahedra.";
        }
    }

    /// <summary>The settings of a build, or null with <see cref="FieldError"/> set when an input is wrong.</summary>
    public MeshSettings? ToSettings()
    {
        FieldError = null;
        if (!(Min[0] < Max[0] && Min[1] < Max[1] && Min[2] < Max[2]))
        {
            FieldError = new(SettingsField.Box, "Every interval must have min < max.");
            return null;
        }
        if (Divisions.Any(n => n < 1) || (long)Divisions[0] * Divisions[1] * Divisions[2] > 2_000_000)
        {
            FieldError = new(SettingsField.Divisions, "Divisions must be at least 1, and at most 2 000 000 cells in total.");
            return null;
        }
        return new MeshSettings
        {
            XMin = Min[0], XMax = Max[0], YMin = Min[1], YMax = Max[1], ZMin = Min[2], ZMax = Max[2],
            DivisionsX = Divisions[0], DivisionsY = Divisions[1], DivisionsZ = Divisions[2],
            Constraints = Constraints ?? "",
            QualityMesh = QualityMesh,
            RevealSmallFeatures = RevealSmallFeatures,
            RevealHalvings = Math.Clamp(RevealHalvings, 1, 4),
            RevealCurvature = RevealCurvature,
        };
    }
}
