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
    public bool QualityMesh { get; set; }

    /// <summary>Set by a rejected build, cleared when that input is edited.</summary>
    public FieldError? FieldError { get; set; }

    public void Apply(Example ex)
    {
        ExampleName = ex.Name;
        Constraints = ex.Constraints;
        for (int a = 0; a < 3; a++)
        {
            Min[a] = -ex.Half;
            Max[a] = ex.Half;
            Divisions[a] = ex.Divisions;
        }
        FieldError = null;
    }

    public void ClearError(SettingsField field)
    {
        if (FieldError?.Field == field) FieldError = null;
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
        };
    }
}
