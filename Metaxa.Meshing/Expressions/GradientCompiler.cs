using NCalc;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Expressions;

/// <summary>A value with its gradient (∂/∂x, ∂/∂y, ∂/∂z).</summary>
public readonly record struct Dual(double V, double X, double Y, double Z)
{
    public static Dual Constant(double v) => new(v, 0, 0, 0);
    public Dual Scale(double c) => new(V * c, X * c, Y * c, Z * c);
    /// <summary>f(this) with f'(this) = <paramref name="derivative"/>: the chain rule.</summary>
    public Dual Chain(double value, double derivative) => new(value, X * derivative, Y * derivative, Z * derivative);
}

/// <summary>A compiled function of three variables with its exact gradient.</summary>
public delegate Dual GradientFunction3(double x, double y, double z);

/// <summary>A compiled leaf: the function, its exact gradient if it has one (formulas with sdf), and whether |g| is a distance.</summary>
public sealed record CompiledLeaf(Function3 F, GradientFunction3? Gradient, bool IsDistance);

public static partial class ExpressionCompiler
{
    // ------------------------------------------------------------------ forward differentiation
    // The same tree as Number, compiled to closures that carry the gradient. Only used for formulas with sdf, where the
    // distance query dominates, so no constant folding or unrolling here; the value agrees with Number up to rounding.

    private static GradientFunction3 Gradient(LogicalExpression e)
    {
        switch (e)
        {
            case ValueExpression v:
                {
                    var c = Dual.Constant(Convert.ToDouble(v.Value, System.Globalization.CultureInfo.InvariantCulture));
                    return (_, _, _) => c;
                }
            case Identifier id:
                switch (id.Name.ToLowerInvariant())
                {
                    case "x": return (x, _, _) => new Dual(x, 1, 0, 0);
                    case "y": return (_, y, _) => new Dual(y, 0, 1, 0);
                    case "z": return (_, _, z) => new Dual(z, 0, 0, 1);
                    case "pi": return (_, _, _) => Dual.Constant(Math.PI);
                    case "t" when _clock is { } clock: return (_, _, _) => Dual.Constant(clock.Time);
                    default: return (_, _, _) => Dual.Constant(Math.E);
                }
            case UnaryExpression u:
                {
                    var a = Gradient(u.Expression);
                    if (u.Type == UnaryExpressionType.Positive) return a;
                    return (x, y, z) => a(x, y, z).Scale(-1);
                }
            case BinaryExpression b:
                {
                    var (l, r) = (Gradient(b.LeftExpression), Gradient(b.RightExpression));
                    return b.Type switch
                    {
                        BinaryExpressionType.Plus => (x, y, z) => Add(l(x, y, z), r(x, y, z), 1),
                        BinaryExpressionType.Minus => (x, y, z) => Add(l(x, y, z), r(x, y, z), -1),
                        BinaryExpressionType.Times => (x, y, z) => Mul(l(x, y, z), r(x, y, z)),
                        BinaryExpressionType.Div => (x, y, z) => Div(l(x, y, z), r(x, y, z)),
                        // a % b = a − trunc(a / b) b
                        BinaryExpressionType.Modulo => (x, y, z) => { var (p, q) = (l(x, y, z), r(x, y, z)); return Add(p, q.Scale(Math.Truncate(p.V / q.V)), -1) with { V = p.V % q.V }; },
                        BinaryExpressionType.Exponentiation => (x, y, z) => Pow(l(x, y, z), r(x, y, z)),
                        _ => throw new FormatException($"Operator '{b.Type}' is not supported."),
                    };
                }
            case TernaryExpression t:
                {
                    var (c, p, q) = (Condition(t.LeftExpression), Gradient(t.MiddleExpression), Gradient(t.RightExpression));
                    return (x, y, z) => c(x, y, z) ? p(x, y, z) : q(x, y, z);
                }
            case Function fn:
                return GradientCall(fn);
            default:
                throw new FormatException($"Unsupported expression '{e}'.");
        }
    }

    private static Dual Add(Dual a, Dual b, double sign) => new(a.V + sign * b.V, a.X + sign * b.X, a.Y + sign * b.Y, a.Z + sign * b.Z);

    private static Dual Mul(Dual a, Dual b) => new(a.V * b.V, a.X * b.V + a.V * b.X, a.Y * b.V + a.V * b.Y, a.Z * b.V + a.V * b.Z);

    private static Dual Div(Dual a, Dual b)
    {
        double v = a.V / b.V, inv = 1 / b.V;
        return new(v, (a.X - v * b.X) * inv, (a.Y - v * b.Y) * inv, (a.Z - v * b.Z) * inv);
    }

    private static Dual Pow(Dual a, Dual b)
    {
        double v = Math.Pow(a.V, b.V);
        if (b.X == 0 && b.Y == 0 && b.Z == 0)       // constant exponent: also for a ≤ 0
            return a.Chain(v, b.V == 0 ? 0 : b.V * Math.Pow(a.V, b.V - 1));
        // a^b = exp(b ln a)
        double ln = Math.Log(a.V), da = b.V * Math.Pow(a.V, b.V - 1);
        return new(v, da * a.X + v * ln * b.X, da * a.Y + v * ln * b.Y, da * a.Z + v * ln * b.Z);
    }

    private static GradientFunction3 GradientCall(Function fn)
    {
        string name = fn.Identifier.Name.ToLowerInvariant();
        if (name == "if")
        {
            var (c, p, q) = (Condition(fn.Parameters[0]), Gradient(fn.Parameters[1]), Gradient(fn.Parameters[2]));
            return (x, y, z) => c(x, y, z) ? p(x, y, z) : q(x, y, z);
        }
        if (name == "sdf") return GradientSdf(fn);

        var args = fn.Parameters.Select(Gradient).ToArray();
        GradientFunction3 Unary(Func<double, double> f, Func<double, double, double> derivative)   // derivative(v, f(v))
        {
            var a = args[0];
            return (x, y, z) => { var d = a(x, y, z); double v = f(d.V); return d.Chain(v, derivative(d.V, v)); };
        }
        GradientFunction3 Flat(Func<double, double> f)      // piecewise constant: zero gradient
        {
            var a = args[0];
            return (x, y, z) => Dual.Constant(f(a(x, y, z).V));
        }
        GradientFunction3 Reduce(Func<double, double, bool> takeRight)
            => (x, y, z) =>
            {
                var best = args[0](x, y, z);
                for (int i = 1; i < args.Length; i++) { var d = args[i](x, y, z); if (takeRight(best.V, d.V)) best = d; }
                return best;
            };

        switch (name)
        {
            case "abs": return Unary(Math.Abs, (v, _) => v < 0 ? -1 : 1);
            case "sign": return Flat(v => double.IsNaN(v) ? double.NaN : Math.Sign(v));
            case "sqrt": return Unary(Math.Sqrt, (_, r) => 0.5 / r);
            case "cbrt": return Unary(Math.Cbrt, (_, r) => 1 / (3 * r * r));
            case "exp": return Unary(Math.Exp, (_, r) => r);
            case "ln": return Unary(Math.Log, (v, _) => 1 / v);
            case "log10": return Unary(Math.Log10, (v, _) => 1 / (v * Math.Log(10)));
            case "sin": return Unary(Math.Sin, (v, _) => Math.Cos(v));
            case "cos": return Unary(Math.Cos, (v, _) => -Math.Sin(v));
            case "tan": return Unary(Math.Tan, (_, r) => 1 + r * r);
            case "asin": return Unary(Math.Asin, (v, _) => 1 / Math.Sqrt(1 - v * v));
            case "acos": return Unary(Math.Acos, (v, _) => -1 / Math.Sqrt(1 - v * v));
            case "atan": return Unary(Math.Atan, (v, _) => 1 / (1 + v * v));
            case "sinh": return Unary(Math.Sinh, (v, _) => Math.Cosh(v));
            case "cosh": return Unary(Math.Cosh, (v, _) => Math.Sinh(v));
            case "tanh": return Unary(Math.Tanh, (_, r) => 1 - r * r);
            case "floor": return Flat(Math.Floor);
            case "ceiling": return Flat(Math.Ceiling);
            case "truncate": return Flat(Math.Truncate);
            case "round":
                if (args.Length == 2) { var (a, n) = (args[0], args[1]); return (x, y, z) => Dual.Constant(Math.Round(a(x, y, z).V, (int)n(x, y, z).V, MidpointRounding.ToEven)); }
                return Flat(Math.Round);
            case "log":
                if (args.Length == 2) { var (a, b) = (args[0], args[1]); return (x, y, z) => Div(Ln(a(x, y, z)), Ln(b(x, y, z))); }
                return Unary(Math.Log, (v, _) => 1 / v);
            case "pow": { var (a, b) = (args[0], args[1]); return (x, y, z) => Pow(a(x, y, z), b(x, y, z)); }
            case "atan2":
                {
                    var (a, b) = (args[0], args[1]);       // atan2(p, q): d = (q dp − p dq) / (p² + q²)
                    return (x, y, z) =>
                    {
                        var (p, q) = (a(x, y, z), b(x, y, z));
                        double inv = 1 / (p.V * p.V + q.V * q.V);
                        return new(Math.Atan2(p.V, q.V), (q.V * p.X - p.V * q.X) * inv, (q.V * p.Y - p.V * q.Y) * inv, (q.V * p.Z - p.V * q.Z) * inv);
                    };
                }
            case "ieeeremainder":
                {
                    var (a, b) = (args[0], args[1]);       // a − round(a / b) b
                    return (x, y, z) => { var (p, q) = (a(x, y, z), b(x, y, z)); return Add(p, q.Scale(Math.Round(p.V / q.V)), -1) with { V = Math.IEEERemainder(p.V, q.V) }; };
                }
            case "min": return Reduce((best, v) => v < best || double.IsNaN(v));
            case "max": return Reduce((best, v) => v > best || double.IsNaN(v));
            default: throw new FormatException($"Unknown function '{fn.Identifier.Name}'.");
        }
    }

    private static Dual Ln(Dual a) => a.Chain(Math.Log(a.V), 1 / a.V);

    private static GradientFunction3 GradientSdf(Function fn)
    {
        var sdf = SdfMesh(fn);
        if (SdfAtPoint(fn))
            return (x, y, z) => { double d = sdf.SignedGradient(x, y, z, out double gx, out double gy, out double gz); return new Dual(d, gx, gy, gz); };
        var (fx, fy, fz) = (Gradient(fn.Parameters[1]), Gradient(fn.Parameters[2]), Gradient(fn.Parameters[3]));
        return (x, y, z) =>
        {
            var (px, py, pz) = (fx(x, y, z), fy(x, y, z), fz(x, y, z));
            double d = sdf.SignedGradient(px.V, py.V, pz.V, out double gx, out double gy, out double gz);
            // chain rule: ∇d(p(x)) = Σ ∂d/∂p_i ∇p_i
            return new Dual(d, gx * px.X + gy * py.X + gz * pz.X, gx * px.Y + gy * py.Y + gz * pz.Y, gx * px.Z + gy * py.Z + gz * pz.Z);
        };
    }

    /// <summary>
    /// sdf(name), or sdf of a rigid motion of the point (shift, rotation: sdf(m, x - 0.2, y, z),
    /// sdf(m, cos(0.5)*x - sin(0.5)*y, sin(0.5)*x + cos(0.5)*y, z)), plus or minus constants (and negated): |g| is the
    /// distance to g = 0.
    /// </summary>
    private static bool IsDistance(LogicalExpression e) => e switch
    {
        Function fn when fn.Identifier.Name.Equals("sdf", StringComparison.OrdinalIgnoreCase) => SdfAtPoint(fn) || IsRigidMotion(fn),
        UnaryExpression u => IsDistance(u.Expression),
        BinaryExpression { Type: BinaryExpressionType.Plus or BinaryExpressionType.Minus } b
            => IsDistance(b.LeftExpression) && IsConstant(b.RightExpression) || IsConstant(b.LeftExpression) && IsDistance(b.RightExpression),
        _ => false,
    };

    private static bool IsConstant(LogicalExpression e) => e switch
    {
        ValueExpression => true,
        Identifier id => id.Name.ToLowerInvariant() is "pi" or "e",
        UnaryExpression u => IsConstant(u.Expression),
        BinaryExpression b => IsConstant(b.LeftExpression) && IsConstant(b.RightExpression),
        Function f => f.Parameters.All(IsConstant),
        TernaryExpression => false,
        _ => false,
    };

    /// <summary>
    /// Are the coordinates of sdf(name, a, b, c) a rigid motion p ↦ Q p + t (Q orthogonal), so that the distance stays a
    /// distance? The arguments may only use arithmetic in x, y, z and functions of constants (no if, no functions of the
    /// variables); then they must be the same affine map with an orthogonal matrix at several points. Anything else
    /// (e.g. rounded coefficients) is simply not a distance leaf: correct, only without the shortcuts.
    /// </summary>
    private static bool IsRigidMotion(Function fn)
    {
        if (fn.Parameters.Count != 4) return false;
        for (int i = 1; i < 4; i++) if (!IsArithmetic(fn.Parameters[i])) return false;
        var args = new[] { Gradient(fn.Parameters[1]), Gradient(fn.Parameters[2]), Gradient(fn.Parameters[3]) };
        (double X, double Y, double Z)[] points = [(0, 0, 0), (0.37, -1.3, 2.1), (-2.2, 0.9, -0.4), (1.7, 2.5, -1.9), (-0.6, -2.4, 1.1), (3.1, -0.7, 0.3)];
        var q = new Dual[3];
        for (int i = 0; i < 3; i++) q[i] = args[i](0, 0, 0);
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                double dot = q[i].X * q[j].X + q[i].Y * q[j].Y + q[i].Z * q[j].Z;      // rows of Q: orthonormal
                if (!(Math.Abs(dot - (i == j ? 1 : 0)) < 1e-12)) return false;
            }
        foreach (var (x, y, z) in points)
            for (int i = 0; i < 3; i++)
            {
                var d = args[i](x, y, z);
                double affine = q[i].V + q[i].X * x + q[i].Y * y + q[i].Z * z;
                if (!(Math.Abs(d.X - q[i].X) < 1e-12 && Math.Abs(d.Y - q[i].Y) < 1e-12 && Math.Abs(d.Z - q[i].Z) < 1e-12
                      && Math.Abs(d.V - affine) < 1e-12 * (1 + Math.Abs(affine)))) return false;
            }
        return true;
    }

    /// <summary>Only + − × ÷, numbers, x, y, z and constant sub-expressions (a rational function of x, y, z).</summary>
    private static bool IsArithmetic(LogicalExpression e) => IsConstant(e) || e switch
    {
        Identifier id => id.Name.ToLowerInvariant() is "x" or "y" or "z",
        UnaryExpression { Type: UnaryExpressionType.Negate or UnaryExpressionType.Positive } u => IsArithmetic(u.Expression),
        BinaryExpression { Type: BinaryExpressionType.Plus or BinaryExpressionType.Minus or BinaryExpressionType.Times or BinaryExpressionType.Div } b
            => IsArithmetic(b.LeftExpression) && IsArithmetic(b.RightExpression),
        _ => false,
    };

    /// <summary>The mesh named by the first argument of sdf (arity checked).</summary>
    private static TriangleMeshDistance SdfMesh(Function fn)
    {
        int n = fn.Parameters.Count;
        if (n != 1 && n != 4) throw new FormatException("Function 'sdf' needs 1 argument (the mesh) or 4 (the mesh, x, y, z).");
        string meshName = fn.Parameters[0] switch
        {
            Identifier id => id.Name,
            ValueExpression { Type: NCalc.ValueType.String } v => (string)v.Value!,
            _ => throw new FormatException("The first argument of 'sdf' is the name of a mesh."),
        };
        _usesSdf = true;
        return FindMesh(meshName);
    }

    /// <summary>sdf(name) or sdf(name, x, y, z): evaluated at the point itself.</summary>
    private static bool SdfAtPoint(Function fn)
        => fn.Parameters.Count == 1 || IsVariable(fn.Parameters[1], "x") && IsVariable(fn.Parameters[2], "y") && IsVariable(fn.Parameters[3], "z");
}
