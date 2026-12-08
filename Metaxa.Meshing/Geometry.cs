namespace Metaxa.Meshing;

/// <summary>Small geometric helpers for tetrahedra.</summary>
public static class Geometry
{
    /// <summary>6 × signed volume of (a, b, c, d): (b - a) · ((c - a) × (d - a)). Positive = positively oriented.</summary>
    public static double Volume6(
        double ax, double ay, double az, double bx, double by, double bz,
        double cx, double cy, double cz, double dx, double dy, double dz)
    {
        double ux = bx - ax, uy = by - ay, uz = bz - az;
        double vx = cx - ax, vy = cy - ay, vz = cz - az;
        double wx = dx - ax, wy = dy - ay, wz = dz - az;
        return ux * (vy * wz - vz * wy) - uy * (vx * wz - vz * wx) + uz * (vx * wy - vy * wx);
    }

    /// <summary>
    /// Mean ratio quality 12·(3V)^(2/3) / Σ l²: 1 for the regular tetrahedron, → 0 for degenerate ones,
    /// -1 for inverted (or flat) ones.
    /// </summary>
    public static double MeanRatio(
        double ax, double ay, double az, double bx, double by, double bz,
        double cx, double cy, double cz, double dx, double dy, double dz)
    {
        double vol6 = Volume6(ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz);
        if (!(vol6 > 0)) return -1;
        double sum = Sq(ax - bx) + Sq(ay - by) + Sq(az - bz)
                   + Sq(ax - cx) + Sq(ay - cy) + Sq(az - cz)
                   + Sq(ax - dx) + Sq(ay - dy) + Sq(az - dz)
                   + Sq(bx - cx) + Sq(by - cy) + Sq(bz - cz)
                   + Sq(bx - dx) + Sq(by - dy) + Sq(bz - dz)
                   + Sq(cx - dx) + Sq(cy - dy) + Sq(cz - dz);
        double t = 0.5 * vol6;                    // 3V
        return 12 * Math.Cbrt(t * t) / sum;
    }

    /// <summary>Dihedral angle (radians) at edge p-q of the tetrahedron whose other vertices are r and s.</summary>
    public static double Dihedral(
        double px, double py, double pz, double qx, double qy, double qz,
        double rx, double ry, double rz, double sx, double sy, double sz)
    {
        double ex = qx - px, ey = qy - py, ez = qz - pz;
        double ee = ex * ex + ey * ey + ez * ez;
        double ux = rx - px, uy = ry - py, uz = rz - pz;
        double wx = sx - px, wy = sy - py, wz = sz - pz;
        double cu = (ux * ex + uy * ey + uz * ez) / ee, cw = (wx * ex + wy * ey + wz * ez) / ee;
        ux -= cu * ex; uy -= cu * ey; uz -= cu * ez;     // parts perpendicular to the edge
        wx -= cw * ex; wy -= cw * ey; wz -= cw * ez;
        double nu = Math.Sqrt(ux * ux + uy * uy + uz * uz), nw = Math.Sqrt(wx * wx + wy * wy + wz * wz);
        if (!(nu > 0 && nw > 0)) return 0;
        return Math.Acos(Math.Clamp((ux * wx + uy * wy + uz * wz) / (nu * nw), -1, 1));
    }

    private static double Sq(double v) => v * v;
}
