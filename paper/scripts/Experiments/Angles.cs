// E: mesh angles against the angles of the input geometry (notes/implementation-since-draft.md, "Quality theory for
// several leaves", section 5). Where two surfaces meet along a curve at the interior angle theta, the tetrahedra around a
// boundary edge on that curve share theta, so no conforming mesh has all dihedral angles above it; at a corner the
// boundary triangles on one surface share the angle phi between its two curves. This experiment measures, per example:
//   - the input: theta at every curve edge from the leaf gradients (exact surfaces), phi at every corner and surface;
//   - the mesh: its smallest dihedral angle near the curves and elsewhere, its boundary triangle angles at the corners
//     and elsewhere.
// Outputs: data/angles.csv (one row per example, mode and resolution), data/angle_edges.csv (one row per curve edge).
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Metaxa.Meshing;

static class AnglesExperiment
{
    sealed record Domain(string Name, MeshSettings Settings, string Source);

    public static async Task RunAsync(string dataDir, string examplesDir, IEnumerable<(string Name, string Constraints, int Divisions, double XMin, double XMax)> cases)
    {
        var domains = Domains(examplesDir, cases);
        var rows = new Csv("case", "source", "mode", "divisions", "h", "curve_edges", "corners", "unresolved_corners",
            "theta_min", "theta_h_min", "theta_max", "reflex_edges",
            "dih_min", "dih_min_curve", "dih_min_rest", "dih_at_curve_min", "ratio_min",
            "phi_min", "tri_min", "tri_min_corner", "tri_min_rest", "q_min", "q_min_curve", "q_min_rest", "ms");
        var edges = new Csv("case", "mode", "divisions", "theta", "theta_h", "tets", "dih_at_edge_min", "dih_tets_min");
        foreach (var d in domains)
        {
            foreach (bool quality in new[] { false, true })
            {
                var s = d.Settings with { QualityMesh = quality };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                TetMesh m;
                try { m = await TetMesher.BuildAsync(s); }
                catch (Exception e) { Console.WriteLine($"angles: {d.Name}: {e.Message}"); continue; }
                double ms = sw.Elapsed.TotalMilliseconds;
                var r = Measure(m);
                string mode = quality ? "quality" : "fast";
                double h = (s.XMax - s.XMin) / s.DivisionsX;
                rows.Row(d.Name, d.Source, mode, s.DivisionsX, h, r.CurveEdges, r.Corners, r.UnresolvedCorners,
                    r.ThetaMin, r.ThetaHMin, r.ThetaMax, r.Reflex,
                    r.DihMin, r.DihMinCurve, r.DihMinRest, r.DihAtCurveMin, r.RatioMin,
                    r.PhiMin, r.TriMin, r.TriMinCorner, r.TriMinRest, r.QMin, r.QMinCurve, r.QMinRest, ms);
                foreach (var e in r.Edges) edges.Row(d.Name, mode, s.DivisionsX, e.Theta, e.ThetaH, e.Tets, e.DihAtEdge, e.DihTets);
                Console.WriteLine($"angles: {d.Name} {mode}: theta min {r.ThetaMin:F1}, mesh dih min {r.DihMin:F1} " +
                                  $"(curve {r.DihMinCurve:F1}, rest {r.DihMinRest:F1}), phi min {r.PhiMin:F1}, tri min {r.TriMin:F1}");
            }
        }
        rows.Save(Path.Combine(dataDir, "angles.csv"));
        edges.Save(Path.Combine(dataDir, "angle_edges.csv"));
    }

    /// <summary>Resolution sweep of some examples (by name): the same measures at several cell sizes.</summary>
    public static async Task SweepAsync(string dataDir, string examplesDir, string[] names, double[] factors)
    {
        var rows = new Csv("case", "mode", "divisions", "h", "theta_min", "dih_min", "dih_min_curve", "dih_min_rest",
            "dih_at_curve_min", "ratio_min", "phi_min", "tri_min", "tri_min_corner", "q_min");
        var all = Domains(examplesDir, []);
        foreach (string name in names)
        {
            var d = all.FirstOrDefault(x => x.Name == name);
            if (d is null) { Console.WriteLine($"angle sweep: no example {name}"); continue; }
            foreach (double f in factors)
                foreach (bool quality in new[] { false, true })
                {
                    var s = d.Settings with
                    {
                        DivisionsX = Math.Max(2, (int)Math.Round(d.Settings.DivisionsX * f)),
                        DivisionsY = Math.Max(2, (int)Math.Round(d.Settings.DivisionsY * f)),
                        DivisionsZ = Math.Max(2, (int)Math.Round(d.Settings.DivisionsZ * f)),
                        QualityMesh = quality,
                    };
                    var r = Measure(await TetMesher.BuildAsync(s));
                    rows.Row(name, quality ? "quality" : "fast", s.DivisionsX, (s.XMax - s.XMin) / s.DivisionsX, r.ThetaMin, r.DihMin,
                        r.DihMinCurve, r.DihMinRest, r.DihAtCurveMin, r.RatioMin, r.PhiMin, r.TriMin, r.TriMinCorner, r.QMin);
                    Console.WriteLine($"angle sweep: {name} {s.DivisionsX} {(quality ? "quality" : "fast")}: theta {r.ThetaMin:F1}, " +
                                      $"dih {r.DihMin:F1} (curve {r.DihMinCurve:F1}, rest {r.DihMinRest:F1})");
                }
        }
        rows.Save(Path.Combine(dataDir, "angle_sweep.csv"));
    }

    /// <summary>
    /// Controlled wedges: a ball of radius 0.9 cut by two planes through a line parallel to y (moved off the grid) at the
    /// interior angle theta; above 180 degrees the union of the two half-spaces (a re-entrant edge).
    /// </summary>
    public static async Task WedgesAsync(string dataDir, double[] thetas, int[] divisions)
    {
        var rows = new Csv("theta", "divisions", "mode", "theta_min", "theta_max", "curve_edges", "dih_min", "dih_min_curve",
            "dih_min_rest", "dih_at_curve_min", "ratio_min", "phi_min", "unresolved_corners", "tri_min", "tri_min_corner",
            "tri_min_rest", "q_min", "q_min_curve", "q_min_rest");
        const double x0 = 0.0131, z0 = -0.0217;
        foreach (double theta in thetas)
        {
            double t = (theta > 180 ? 360 - theta : theta) * Math.PI / 180;
            string sn = Math.Sin(t).ToString("R", CultureInfo.InvariantCulture), cs = Math.Cos(t).ToString("R", CultureInfo.InvariantCulture);
            string a = $"z > {z0.ToString(CultureInfo.InvariantCulture)}";
            string b = $"-{sn}*(x - {x0.ToString(CultureInfo.InvariantCulture)}) + {cs}*(z + {(-z0).ToString(CultureInfo.InvariantCulture)}) < 0";
            string constraints = theta > 180
                ? $"x*x + y*y + z*z < 0.81 and ({a} or {b})"
                : $"x*x + y*y + z*z < 0.81 and {a} and {b}";
            foreach (int n in divisions)
                foreach (bool quality in new[] { false, true })
                {
                    var s = new MeshSettings { DivisionsX = n, DivisionsY = n, DivisionsZ = n, Constraints = constraints, QualityMesh = quality };
                    var r = Measure(await TetMesher.BuildAsync(s));
                    rows.Row(theta, n, quality ? "quality" : "fast", r.ThetaMin, r.ThetaMax, r.CurveEdges, r.DihMin, r.DihMinCurve,
                        r.DihMinRest, r.DihAtCurveMin, r.RatioMin, r.PhiMin, r.UnresolvedCorners, r.TriMin, r.TriMinCorner,
                        r.TriMinRest, r.QMin, r.QMinCurve, r.QMinRest);
                    Console.WriteLine($"wedge {theta,5:F1} {n} {(quality ? "quality" : "fast   ")}: measured theta {r.ThetaMin:F1}..{r.ThetaMax:F1}, " +
                                      $"dih {r.DihMin:F1} (curve {r.DihMinCurve:F1}, rest {r.DihMinRest:F1}), phi {r.PhiMin:F1}, tri {r.TriMin:F1}, q {r.QMin:F3}");
                }
        }
        rows.Save(Path.Combine(dataDir, "angle_wedges.csv"));
    }

    // ------------------------------------------------------------------------------------------ the domains

    static List<Domain> Domains(string examplesDir, IEnumerable<(string Name, string Constraints, int Divisions, double XMin, double XMax)> cases)
    {
        var list = new List<Domain>();
        var seen = new HashSet<string>();
        static string Key(string c) => string.Concat(c.Where(ch => !char.IsWhiteSpace(ch)));
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(examplesDir, "index.json")), options);
        foreach (var file in index.RootElement.EnumerateArray())
        {
            var e = JsonDocument.Parse(File.ReadAllText(Path.Combine(examplesDir, file.GetString()!)), options).RootElement;
            string? Str(string p) => e.TryGetProperty(p, out var v) ? v.GetString() : null;
            double? Num(string p) => e.TryGetProperty(p, out var v) ? v.GetDouble() : null;
            bool Flag(string p) => e.TryGetProperty(p, out var v) && v.GetBoolean();
            string constraints = Str("constraints") ?? "";
            // triangle meshes: their creases are not features (only curves between leaves are); whole box: no curves of leaves
            if (e.TryGetProperty("mesh", out _) || constraints.Contains("sdf(") || string.IsNullOrWhiteSpace(constraints)) continue;
            if (!seen.Add(Key(constraints))) continue;
            double[] min = [-1, -1, -1], max = [1, 1, 1];
            if (Num("half") is { } half) { min = [-half, -half, -half]; max = [half, half, half]; }
            if (e.TryGetProperty("min", out var mn)) { min = [.. mn.EnumerateArray().Select(v => v.GetDouble())]; max = [.. e.GetProperty("max").EnumerateArray().Select(v => v.GetDouble())]; }
            int[] div;
            if (Num("cellSize") is { } cell) div = [.. Enumerable.Range(0, 3).Select(a => Math.Max(1, (int)Math.Round((max[a] - min[a]) / cell)))];
            else { int n = (int)(Num("divisions") ?? 16); div = [n, n, n]; }
            int halvings = (int)(Num("halvings") ?? 0);
            var s = new MeshSettings
            {
                XMin = min[0], XMax = max[0], YMin = min[1], YMax = max[1], ZMin = min[2], ZMax = max[2],
                DivisionsX = div[0], DivisionsY = div[1], DivisionsZ = div[2], Constraints = constraints,
                RevealSmallFeatures = Flag("reveal"), RevealCurvature = Flag("curvature"),
                RevealHalvings = halvings > 0 ? halvings : 2,
            };
            list.Add(new Domain(Str("name")!, s, "example"));
        }
        foreach (var c in cases)
        {
            if (string.IsNullOrWhiteSpace(c.Constraints) || !seen.Add(Key(c.Constraints))) continue;
            list.Add(new Domain(c.Name, new MeshSettings
            {
                XMin = c.XMin, XMax = c.XMax, YMin = c.XMin, YMax = c.XMax, ZMin = c.XMin, ZMax = c.XMax,
                DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions, Constraints = c.Constraints,
            }, "test"));
        }
        return list;
    }

    // ------------------------------------------------------------------------------------------ the measures

    sealed record EdgeRow(double Theta, double ThetaH, int Tets, double DihAtEdge, double DihTets);

    sealed class Result
    {
        public int CurveEdges, Corners, Reflex, UnresolvedCorners;
        public double ThetaMin = double.NaN, ThetaHMin = double.NaN, ThetaMax = double.NaN;
        public double DihMin = 180, DihMinCurve = double.NaN, DihMinRest = double.NaN, DihAtCurveMin = double.NaN, RatioMin = double.NaN;
        public double PhiMin = double.NaN, TriMin = 180, TriMinCorner = double.NaN, TriMinRest = double.NaN;
        public double QMin = 1, QMinCurve = double.NaN, QMinRest = double.NaN;
        public List<EdgeRow> Edges = [];
    }

    static double Min(double a, double b) => double.IsNaN(a) ? b : Math.Min(a, b);
    static double Max(double a, double b) => double.IsNaN(a) ? b : Math.Max(a, b);
    const double Deg = 180 / Math.PI;

    static Vector3D P(TetMesh m, int v) => new(m.X[v], m.Y[v], m.Z[v]);

    /// <summary>Angle at a of the triangle a, b, c (radians).</summary>
    static double Angle(Vector3D a, Vector3D b, Vector3D c) => Vector3D.Angle(b - a, c - a);

    /// <summary>Dihedral angle of the tetrahedron a, b, c, d at its edge a-b (radians).</summary>
    static double Dihedral(Vector3D a, Vector3D b, Vector3D c, Vector3D d)
    {
        var e = (b - a).Unit();
        var u = c - a; u -= e * u.Dot(e);
        var w = d - a; w -= e * w.Dot(e);
        return Vector3D.Angle(u, w);
    }

    static readonly int[][] EdgeOfTet = [[0, 1, 2, 3], [0, 2, 1, 3], [0, 3, 1, 2], [1, 2, 0, 3], [1, 3, 0, 2], [2, 3, 0, 1]];

    static Result Measure(TetMesh m)
    {
        var s = m.Settings;
        var domain = DomainExpression.Parse(s.Constraints, s.Meshes);
        double scale = Math.Max(s.XMax - s.XMin, Math.Max(s.YMax - s.YMin, s.ZMax - s.ZMin));
        var r = new Result();
        int nt = m.TetrahedronCount, nf = m.BoundaryFaceCount, nv = m.VertexCount;

        // the unit gradient of surface k at p (leaves: exact gradient or central differences; box faces: the axis)
        Vector3D Normal(int k, Vector3D p)
        {
            if (k >= TetMesh.BoxXMin)
            {
                int a = (k - TetMesh.BoxXMin) / 2;
                return new Vector3D(a == 0 ? 1 : 0, a == 1 ? 1 : 0, a == 2 ? 1 : 0);
            }
            if (domain.HasGradient(k))
            {
                var g = domain.EvaluateLeafGradient(k, p.X, p.Y, p.Z);
                return new Vector3D(g.X, g.Y, g.Z).Unit();
            }
            double d = 1e-6 * scale;
            double F(double x, double y, double z) => domain.EvaluateLeaf(k, x, y, z);
            return new Vector3D(F(p.X + d, p.Y, p.Z) - F(p.X - d, p.Y, p.Z), F(p.X, p.Y + d, p.Z) - F(p.X, p.Y - d, p.Z),
                F(p.X, p.Y, p.Z + d) - F(p.X, p.Y, p.Z - d)).Unit();
        }

        // boundary faces: outward normals (area-weighted) summed per (vertex, surface), boundary edges with their faces
        var faceNormal = new Dictionary<(int, int), Vector3D>();
        var edgeFaces = new Dictionary<(int, int), List<int>>();
        static (int, int) E(int a, int b) => a < b ? (a, b) : (b, a);
        for (int f = 0; f < nf; f++)
        {
            int a = m.BoundaryFaces[3 * f], b = m.BoundaryFaces[3 * f + 1], c = m.BoundaryFaces[3 * f + 2];
            int sf = m.FaceSurface[f];
            var n = (P(m, b) - P(m, a)).Cross(P(m, c) - P(m, a));
            foreach (int v in new[] { a, b, c })
                if (sf >= 0) faceNormal[(v, sf)] = faceNormal.GetValueOrDefault((v, sf)) + n;
            foreach (var e in new[] { E(a, b), E(b, c), E(c, a) })
            {
                if (!edgeFaces.TryGetValue(e, out var l)) edgeFaces[e] = l = [];
                l.Add(f);
            }
        }
        // the outward unit normal of surface k at vertex v: the gradient, signed like the mesh faces of k at v
        Vector3D? Outward(int v, int k)
        {
            if (!faceNormal.TryGetValue((v, k), out var fnormal)) return null;
            var n = Normal(k, P(m, v));
            if (double.IsNaN(n.X)) return null;
            return n.Dot(fnormal) >= 0 ? n : -n;
        }

        // tetrahedra around each edge; per tetrahedron its smallest dihedral angle and quality
        var edgeTets = new Dictionary<(int, int), List<int>>();
        var tetMinDih = new double[nt];
        for (int t = 0; t < nt; t++)
        {
            double mn = double.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                var q = EdgeOfTet[i];
                int a = m.Tetrahedra[4 * t + q[0]], b = m.Tetrahedra[4 * t + q[1]];
                double dih = Dihedral(P(m, a), P(m, b), P(m, m.Tetrahedra[4 * t + q[2]]), P(m, m.Tetrahedra[4 * t + q[3]])) * Deg;
                mn = Math.Min(mn, dih);
                var e = E(a, b);
                if (edgeFaces.ContainsKey(e))
                {
                    if (!edgeTets.TryGetValue(e, out var l)) edgeTets[e] = l = [];
                    l.Add(t);
                }
            }
            tetMinDih[t] = mn;
        }

        // curve edges: boundary edges between faces of two different surfaces
        var nearCurve = new bool[nt];
        var curveVertex = new bool[nv];
        foreach (var (e, faces) in edgeFaces)
        {
            if (faces.Count != 2) continue;
            int s1 = m.FaceSurface[faces[0]], s2 = m.FaceSurface[faces[1]];
            if (s1 < 0 || s2 < 0 || s1 == s2) continue;
            var tets = edgeTets[e];
            double thetaH = 0, dihAt = double.MaxValue, dihTets = double.MaxValue;
            foreach (int t in tets)
            {
                int ia = -1, ib = -1;
                for (int i = 0; i < 4; i++) { int v = m.Tetrahedra[4 * t + i]; if (v == e.Item1) ia = i; else if (v == e.Item2) ib = i; }
                int[] rest = [.. Enumerable.Range(0, 4).Where(i => i != ia && i != ib)];
                double dih = Dihedral(P(m, e.Item1), P(m, e.Item2), P(m, m.Tetrahedra[4 * t + rest[0]]), P(m, m.Tetrahedra[4 * t + rest[1]])) * Deg;
                thetaH += dih;
                dihAt = Math.Min(dihAt, dih);
                dihTets = Math.Min(dihTets, tetMinDih[t]);
                nearCurve[t] = true;
            }
            curveVertex[e.Item1] = curveVertex[e.Item2] = true;
            // exact interior angle: pi - angle between the outward normals, at each end; reflex (> 180) as the mesh says
            double theta = double.NaN;
            foreach (int v in new[] { e.Item1, e.Item2 })
            {
                var n1 = Outward(v, s1); var n2 = Outward(v, s2);
                if (n1 is null || n2 is null) continue;
                double convex = 180 - Vector3D.Angle(n1.Value, n2.Value) * Deg;
                theta = Min(theta, thetaH > 180 ? 360 - convex : convex);
            }
            if (double.IsNaN(theta)) continue;
            r.CurveEdges++;
            if (thetaH > 180) r.Reflex++;
            r.ThetaMin = Min(r.ThetaMin, theta);
            r.ThetaMax = Max(r.ThetaMax, theta);
            r.ThetaHMin = Min(r.ThetaHMin, thetaH);
            r.DihAtCurveMin = Min(r.DihAtCurveMin, dihAt);
            if (theta < 180) r.RatioMin = Min(r.RatioMin, dihTets / theta);
            r.Edges.Add(new EdgeRow(theta, thetaH, tets.Count, dihAt, dihTets));
        }

        // tetrahedra: near a curve (a curve vertex among its vertices) or not
        for (int t = 0; t < nt; t++)
        {
            bool near = nearCurve[t];
            for (int i = 0; i < 4 && !near; i++) near = curveVertex[m.Tetrahedra[4 * t + i]];
            double q = m.Quality(t);
            r.DihMin = Math.Min(r.DihMin, tetMinDih[t]);
            r.QMin = Math.Min(r.QMin, q);
            if (near) { r.DihMinCurve = Min(r.DihMinCurve, tetMinDih[t]); r.QMinCurve = Min(r.QMinCurve, q); }
            else { r.DihMinRest = Min(r.DihMinRest, tetMinDih[t]); r.QMinRest = Min(r.QMinRest, q); }
        }

        // corners: vertices with 3 or more surfaces on their faces; phi between the two curves of each surface there
        var vertexSurfaces = new Dictionary<int, HashSet<int>>();
        foreach (var (v, k) in faceNormal.Keys)
        {
            if (!vertexSurfaces.TryGetValue(v, out var set)) vertexSurfaces[v] = set = [];
            set.Add(k);
        }
        var corner = new bool[nv];
        foreach (var (v, set) in vertexSurfaces) corner[v] = set.Count >= 3;
        // the curve edges at each corner: direction and the two surfaces
        var cornerCurves = new Dictionary<int, List<(Vector3D Dir, int S1, int S2)>>();
        foreach (var (e, faces) in edgeFaces)
        {
            if (faces.Count != 2) continue;
            int s1 = m.FaceSurface[faces[0]], s2 = m.FaceSurface[faces[1]];
            if (s1 < 0 || s2 < 0 || s1 == s2) continue;
            foreach (var (c, o) in new[] { (e.Item1, e.Item2), (e.Item2, e.Item1) })
                if (corner[c])
                {
                    if (!cornerCurves.TryGetValue(c, out var l)) cornerCurves[c] = l = [];
                    l.Add((P(m, o) - P(m, c), s1, s2));
                }
        }
        // boundary triangle angles per (vertex, surface) and the smallest angles
        var angleSum = new Dictionary<(int, int), double>();
        for (int f = 0; f < nf; f++)
        {
            int sf = m.FaceSurface[f];
            for (int i = 0; i < 3; i++)
            {
                int a = m.BoundaryFaces[3 * f + i], b = m.BoundaryFaces[3 * f + (i + 1) % 3], c = m.BoundaryFaces[3 * f + (i + 2) % 3];
                double ang = Angle(P(m, a), P(m, b), P(m, c)) * Deg;
                r.TriMin = Math.Min(r.TriMin, ang);
                if (sf >= 0) angleSum[(a, sf)] = angleSum.GetValueOrDefault((a, sf)) + ang;
                if (corner[a]) r.TriMinCorner = Min(r.TriMinCorner, ang);
                else if (!corner[b] && !corner[c]) r.TriMinRest = Min(r.TriMinRest, ang);
            }
        }
        foreach (var (c, curves) in cornerCurves)
        {
            r.Corners++;
            foreach (int k in vertexSurfaces[c])
            {
                // the curves on surface k at this corner: exact tangent n_k x n_other, oriented like the mesh edge
                var on = curves.Where(q => q.S1 == k || q.S2 == k).ToList();
                if (on.Count != 2) continue;
                // two edges of one curve: a curve piece between this corner and the next is shorter than an edge and was
                // skipped by the mesh (under-resolved input, assumption A3), so there is no angle to measure here
                if (Math.Min(on[0].S1, on[0].S2) == Math.Min(on[1].S1, on[1].S2) && Math.Max(on[0].S1, on[0].S2) == Math.Max(on[1].S1, on[1].S2))
                { r.UnresolvedCorners++; continue; }
                var tangents = new List<Vector3D>();
                foreach (var q in on)
                {
                    var n1 = Outward(c, q.S1); var n2 = Outward(c, q.S2);
                    if (n1 is null || n2 is null) break;
                    var t = n1.Value.Cross(n2.Value);
                    if (t.Length() < 1e-9) break;      // tangent surfaces: no curve direction
                    t = t.Unit();
                    tangents.Add(t.Dot(q.Dir) >= 0 ? t : -t);
                }
                if (tangents.Count != 2) continue;
                double phi = Vector3D.Angle(tangents[0], tangents[1]) * Deg;
                if (angleSum.GetValueOrDefault((c, k)) > 180) phi = 360 - phi;
                r.PhiMin = Min(r.PhiMin, phi);
            }
        }
        return r;
    }
}

/// <summary>A small 3D vector in double precision.</summary>
readonly record struct Vector3D(double X, double Y, double Z)
{
    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3D operator -(Vector3D a) => new(-a.X, -a.Y, -a.Z);
    public static Vector3D operator *(Vector3D a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public double Dot(Vector3D b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vector3D Cross(Vector3D b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length() => Math.Sqrt(Dot(this));
    public Vector3D Unit() => this * (1 / Length());
    /// <summary>Angle between two vectors (radians), accurate also near 0 and pi.</summary>
    public static double Angle(Vector3D a, Vector3D b) => Math.Atan2(a.Cross(b).Length(), a.Dot(b));
}
