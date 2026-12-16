using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;

namespace Metaxa.FEM;

/// <summary>Errors of a P1 function against an exact solution (for tests and experiments, not for the UI).</summary>
public static class ErrorNorms
{
    // Keast's 11-point rule, exact for degree 4 (weights per unit volume; one negative weight)
    private static readonly (double W, double A, double B, double C, double D)[] Rule = Build();

    private static (double, double, double, double, double)[] Build()
    {
        var r = new List<(double, double, double, double, double)> { (-0.0789333333333333, 0.25, 0.25, 0.25, 0.25) };
        const double a1 = 0.0714285714285714, b1 = 0.785714285714286, w1 = 0.0457333333333333;
        r.Add((w1, b1, a1, a1, a1)); r.Add((w1, a1, b1, a1, a1)); r.Add((w1, a1, a1, b1, a1)); r.Add((w1, a1, a1, a1, b1));
        const double a2 = 0.399403576166799, b2 = 0.100596423833201, w2 = 0.149333333333333;
        foreach (var (i, j) in new[] { (0, 1), (0, 2), (0, 3), (1, 2), (1, 3), (2, 3) })
        {
            var l = new double[4];
            for (int k = 0; k < 4; k++) l[k] = k == i || k == j ? a2 : b2;
            r.Add((w2, l[0], l[1], l[2], l[3]));
        }
        // weights as fractions of the volume: they sum to 1
        return [.. r];
    }

    /// <summary>‖u − u_h‖ in L² over the mesh (the mesh domain, not the exact one).</summary>
    public static double L2(TetMesh mesh, double[] uh, Function3 exact)
    {
        double sum = 0;
        var t4 = mesh.Tetrahedra;
        for (int t = 0; t < t4.Length; t += 4)
        {
            int a = t4[t], b = t4[t + 1], c = t4[t + 2], d = t4[t + 3];
            double vol = PoissonSolver.TetVolume(mesh, a, b, c, d);
            foreach (var (w, la, lb, lc, ld) in Rule)
            {
                double x = la * mesh.X[a] + lb * mesh.X[b] + lc * mesh.X[c] + ld * mesh.X[d];
                double y = la * mesh.Y[a] + lb * mesh.Y[b] + lc * mesh.Y[c] + ld * mesh.Y[d];
                double z = la * mesh.Z[a] + lb * mesh.Z[b] + lc * mesh.Z[c] + ld * mesh.Z[d];
                double e = exact(x, y, z) - (la * uh[a] + lb * uh[b] + lc * uh[c] + ld * uh[d]);
                sum += w * vol * e * e;
            }
        }
        return Math.Sqrt(sum);
    }

    /// <summary>|u − u_h| in the H¹ seminorm, ‖∇u − ∇u_h‖ in L², with the exact gradient given.</summary>
    public static double H1Semi(TetMesh mesh, double[] uh, Function3 dx, Function3 dy, Function3 dz)
    {
        double sum = 0;
        var t4 = mesh.Tetrahedra;
        for (int t = 0; t < t4.Length; t += 4)
        {
            int p0 = t4[t], p1 = t4[t + 1], p2 = t4[t + 2], p3 = t4[t + 3];
            double x0 = mesh.X[p0], y0 = mesh.Y[p0], z0 = mesh.Z[p0];
            double e1x = mesh.X[p1] - x0, e1y = mesh.Y[p1] - y0, e1z = mesh.Z[p1] - z0;
            double e2x = mesh.X[p2] - x0, e2y = mesh.Y[p2] - y0, e2z = mesh.Z[p2] - z0;
            double e3x = mesh.X[p3] - x0, e3y = mesh.Y[p3] - y0, e3z = mesh.Z[p3] - z0;
            double c1x = e2y * e3z - e2z * e3y, c1y = e2z * e3x - e2x * e3z, c1z = e2x * e3y - e2y * e3x;
            double c2x = e3y * e1z - e3z * e1y, c2y = e3z * e1x - e3x * e1z, c2z = e3x * e1y - e3y * e1x;
            double c3x = e1y * e2z - e1z * e2y, c3y = e1z * e2x - e1x * e2z, c3z = e1x * e2y - e1y * e2x;
            double det = e1x * c1x + e1y * c1y + e1z * c1z;
            double d1 = uh[p1] - uh[p0], d2 = uh[p2] - uh[p0], d3 = uh[p3] - uh[p0];
            double gx = (d1 * c1x + d2 * c2x + d3 * c3x) / det;
            double gy = (d1 * c1y + d2 * c2y + d3 * c3y) / det;
            double gz = (d1 * c1z + d2 * c2z + d3 * c3z) / det;
            double vol = det / 6;
            foreach (var (w, la, lb, lc, ld) in Rule)
            {
                double x = la * x0 + lb * mesh.X[p1] + lc * mesh.X[p2] + ld * mesh.X[p3];
                double y = la * y0 + lb * mesh.Y[p1] + lc * mesh.Y[p2] + ld * mesh.Y[p3];
                double z = la * z0 + lb * mesh.Z[p1] + lc * mesh.Z[p2] + ld * mesh.Z[p3];
                double ex = dx(x, y, z) - gx, ey = dy(x, y, z) - gy, ez = dz(x, y, z) - gz;
                sum += w * vol * (ex * ex + ey * ey + ez * ez);
            }
        }
        return Math.Sqrt(sum);
    }

    /// <summary>‖u − u_h‖ in L² for a solution of any element type (P2 over its own, possibly curved, elements).</summary>
    public static double L2(TetMesh mesh, PoissonSolution sol, Function3 exact)
    {
        if (sol.Elements == Elements.P1) return L2(mesh, sol.U, exact);
        double sum = 0;
        P2Integrate(mesh, sol, (w, x, y, z, u, ux, uy, uz) => { double e = exact(x, y, z) - u; sum += w * e * e; });
        return Math.Sqrt(sum);
    }

    /// <summary>|u − u_h| in the H¹ seminorm for a solution of any element type.</summary>
    public static double H1Semi(TetMesh mesh, PoissonSolution sol, Function3 dx, Function3 dy, Function3 dz)
    {
        if (sol.Elements == Elements.P1) return H1Semi(mesh, sol.U, dx, dy, dz);
        double sum = 0;
        P2Integrate(mesh, sol, (w, x, y, z, u, ux, uy, uz) =>
        {
            double ex = dx(x, y, z) - ux, ey = dy(x, y, z) - uy, ez = dz(x, y, z) - uz;
            sum += w * (ex * ex + ey * ey + ez * ez);
        });
        return Math.Sqrt(sum);
    }

    private delegate void Sample(double w, double x, double y, double z, double u, double ux, double uy, double uz);

    /// <summary>Visits the Keast points of every P2 element: weight × det J, physical point, u_h and ∇u_h there.</summary>
    private static void P2Integrate(TetMesh mesh, PoissonSolution sol, Sample sample)
    {
        int nv = mesh.VertexCount;
        var px = new double[10]; var py = new double[10]; var pz = new double[10]; var pu = new double[10];
        var n = new double[10]; var dxi = new double[10]; var deta = new double[10]; var dzeta = new double[10];
        var gx = new double[10]; var gy = new double[10]; var gz = new double[10];
        var tets = mesh.Tetrahedra;
        for (int t = 0; t < mesh.TetrahedronCount; t++)
        {
            for (int i = 0; i < 4; i++)
            {
                int v = tets[t * 4 + i];
                px[i] = mesh.X[v]; py[i] = mesh.Y[v]; pz[i] = mesh.Z[v]; pu[i] = sol.U[v];
            }
            for (int k = 0; k < 6; k++)
            {
                int e = sol.TetEdges[t * 6 + k];
                px[4 + k] = sol.EdgeX[e]; py[4 + k] = sol.EdgeY[e]; pz[4 + k] = sol.EdgeZ[e]; pu[4 + k] = sol.EdgeU[e];
            }
            foreach (var q in P2Element.Tet11)
            {
                P2Element.TetShape(q.L0, q.L1, q.L2, q.L3, n, dxi, deta, dzeta);
                double det = P2Element.TetMap(px, py, pz, dxi, deta, dzeta, gx, gy, gz);
                double x = 0, y = 0, z = 0, u = 0, ux = 0, uy = 0, uz = 0;
                for (int i = 0; i < 10; i++)
                {
                    x += n[i] * px[i]; y += n[i] * py[i]; z += n[i] * pz[i]; u += n[i] * pu[i];
                    ux += gx[i] * pu[i]; uy += gy[i] * pu[i]; uz += gz[i] * pu[i];
                }
                sample(q.W * det / 6, x, y, z, u, ux, uy, uz);
            }
        }
    }
}
