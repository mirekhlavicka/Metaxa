using System.Globalization;
using NCalc;
using NCalc.Exceptions;
using NCalc.Factories;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Expressions;

/// <summary>A compiled function of three variables. NaN where it is undefined.</summary>
public delegate double Function3(double x, double y, double z);

/// <summary>The time t of formulas compiled with <see cref="ExpressionCompiler.CompileInTime"/>: set it, then evaluate them.</summary>
public sealed class FormulaClock
{
    public double Time { get; set; }
}

/// <summary>A compiled function of x, y, z at the time of its clock, and whether the formula uses t at all.</summary>
public readonly record struct TimeFunction(Function3 F, bool UsesTime);

/// <summary>A compiled condition of three variables (used inside <c>if(...)</c> and <c>? :</c>).</summary>
internal delegate bool Condition3(double x, double y, double z);

/// <summary>
/// Turns an NCalc formula in x, y, z into a tree of C# closures that work directly with <see cref="double"/>.
/// NCalc only parses the text (into its <see cref="LogicalExpression"/> tree); evaluation never goes through
/// NCalc, so there is no parameter dictionary, no boxing and no per-call allocation. Constant sub-expressions
/// are evaluated once at compile time.
///
/// Supported:
///  - numbers, the variables x, y, z (and the time t with <see cref="CompileInTime"/>) and the constants pi, e
///    (case-insensitive);
///  - + - * / % and ** (power); unary - and +;
///  - comparisons &lt; &lt;= &gt; &gt;= == != , and / &amp;&amp;, or / ||, not / !, used only as conditions of
///    <c>if(cond, a, b)</c> or <c>cond ? a : b</c>;
///  - functions (case-insensitive): abs, sign, sqrt, cbrt, exp, ln, log (1 argument = natural, 2 = base),
///    log10, pow, sin, cos, tan, asin, acos, atan, atan2, sinh, cosh, tanh, floor, ceiling, round, truncate,
///    min, max (2 or more arguments), ieeeremainder, if;
///  - sdf(name, x, y, z): the signed distance to a loaded triangle mesh (negative inside); name is the mesh's name,
///    bare or in quotes; the coordinates may be expressions (sdf(m, x - 0.2, y, z) moves the shape); sdf(name) is
///    sdf(name, x, y, z).
/// <c>^</c> is rejected with a hint, because NCalc reads it as bitwise xor.
/// </summary>
public static partial class ExpressionCompiler
{
    private readonly record struct Compiled(Function3 F, bool IsConstant, double Value);

    // the meshes sdf(...) may name, during one Compile call; whether sdf was used
    [ThreadStatic] private static IReadOnlyDictionary<string, TriangleMeshDistance>? _meshes;
    [ThreadStatic] private static bool _usesSdf;

    // the clock t reads, during one CompileInTime call (null: t is not allowed); whether t was used
    [ThreadStatic] private static FormulaClock? _clock;
    [ThreadStatic] private static bool _usesTime;

    /// <summary>Parses and compiles <paramref name="formula"/>. Throws <see cref="FormatException"/> on errors.</summary>
    /// <param name="meshes">Meshes for <c>sdf(name, ...)</c>, by name (case-insensitive).</param>
    public static Function3 Compile(string formula, IReadOnlyDictionary<string, TriangleMeshDistance>? meshes = null)
        => CompileLeaf(formula, meshes).F;

    /// <summary>
    /// As <see cref="Compile"/>, but the formula may also use the time t: the function reads it from <paramref name="clock"/>
    /// at each evaluation. Formulas without t cost the same as with <see cref="Compile"/>.
    /// </summary>
    public static TimeFunction CompileInTime(string formula, FormulaClock clock, IReadOnlyDictionary<string, TriangleMeshDistance>? meshes = null)
    {
        var (savedClock, savedUses) = (_clock, _usesTime);
        _clock = clock;
        _usesTime = false;
        try
        {
            var f = Compile(formula, meshes);
            return new TimeFunction(f, _usesTime);
        }
        finally
        {
            (_clock, _usesTime) = (savedClock, savedUses);
        }
    }

    /// <summary>
    /// Compiles <paramref name="formula"/> and, when it uses sdf(...), also its exact gradient (forward differentiation of
    /// the same tree; for sdf the gradient is (p − q) / d with q the nearest point of the mesh). Formulas without sdf get
    /// no gradient: their leaves keep the numerical derivatives of the mesher. <see cref="CompiledLeaf.IsDistance"/>:
    /// the formula is sdf(name) (or sdf(name, x, y, z)) plus or minus a constant, so |g| is the distance to its zero set.
    /// </summary>
    public static CompiledLeaf CompileLeaf(string formula, IReadOnlyDictionary<string, TriangleMeshDistance>? meshes = null)
    {
        var (savedMeshes, savedUses) = (_meshes, _usesSdf);
        _meshes = meshes;
        _usesSdf = false;
        try
        {
            var tree = ParseTree(formula);
            var f = Number(tree).F;
            if (!_usesSdf) return new CompiledLeaf(f, null, false);
            return new CompiledLeaf(f, Gradient(tree), IsDistance(tree));
        }
        finally
        {
            (_meshes, _usesSdf) = (savedMeshes, savedUses);
        }
    }

    private static LogicalExpression ParseTree(string formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
            throw new FormatException("Empty formula.");

        LogicalExpression tree;
        try
        {
            tree = LogicalExpressionFactory.Create(formula, CultureInfo.InvariantCulture, ExpressionOptions.None, CancellationToken.None);
        }
        catch (NCalcException ex)
        {
            throw new FormatException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is not FormatException)
        {
            throw new FormatException(ex.Message, ex);
        }

        return tree;
    }

    // ------------------------------------------------------------------ numeric expressions

    private static Compiled Constant(double value) => new(Const(value), true, value);

    private static Function3 Const(double value) => (_, _, _) => value;

    private static Compiled Number(LogicalExpression e)
    {
        switch (e)
        {
            case ValueExpression v:
                return v.Type switch
                {
                    NCalc.ValueType.Integer or NCalc.ValueType.Float
                        => Constant(Convert.ToDouble(v.Value, CultureInfo.InvariantCulture)),
                    NCalc.ValueType.Boolean
                        => throw new FormatException("'true' / 'false' can only be used as a condition, e.g. in if(...)."),
                    _ => throw new FormatException($"'{v.Value}' is not a number."),
                };

            case Identifier id:
                return Variable(id.Name);

            case UnaryExpression u:
                {
                    var a = Number(u.Expression);
                    return u.Type switch
                    {
                        UnaryExpressionType.Negate => Fold(a, x => -x, f => (x, y, z) => -f(x, y, z)),
                        UnaryExpressionType.Positive => a,
                        UnaryExpressionType.Not => throw new FormatException("'not' gives a condition, not a number: use it inside if(...)."),
                        _ => throw new FormatException($"Operator '{u.Type}' is not supported."),
                    };
                }

            case BinaryExpression b:
                return Binary(b);

            case TernaryExpression t:
                return If(Condition(t.LeftExpression), Number(t.MiddleExpression), Number(t.RightExpression));

            case Function fn:
                return Call(fn);

            default:
                throw new FormatException($"Unsupported expression '{e}'.");
        }
    }

    private static Compiled Variable(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "x": return new Compiled((x, _, _) => x, false, 0);
            case "y": return new Compiled((_, y, _) => y, false, 0);
            case "z": return new Compiled((_, _, z) => z, false, 0);
            case "pi": return Constant(Math.PI);
            case "e": return Constant(Math.E);
            case "t" when _clock is { } clock:
                _usesTime = true;
                return new Compiled((_, _, _) => clock.Time, false, 0);
            case "t": throw new FormatException("Variable 't' is not allowed here: use x, y and z.");
            default: throw new FormatException($"Unknown variable '{name}': use x, y, z, {(_clock is null ? "" : "t, ")}pi or e.");
        }
    }

    private static Compiled Fold(Compiled a, Func<double, double> op, Func<Function3, Function3> build)
        => a.IsConstant ? Constant(op(a.Value)) : new Compiled(build(a.F), false, 0);

    private static Compiled Fold(Compiled a, Compiled b, Func<double, double, double> op, Func<Function3, Function3, Function3> build)
        => a.IsConstant && b.IsConstant ? Constant(op(a.Value, b.Value)) : new Compiled(build(a.F, b.F), false, 0);

    private static Compiled Binary(BinaryExpression b)
    {
        switch (b.Type)
        {
            case BinaryExpressionType.Plus:
                {
                    var (l, r) = (Number(b.LeftExpression), Number(b.RightExpression));
                    // x + const and const + x are frequent: avoid one delegate call
                    if (r.IsConstant && !l.IsConstant) { var f = l.F; double c = r.Value; return new((x, y, z) => f(x, y, z) + c, false, 0); }
                    if (l.IsConstant && !r.IsConstant) { var f = r.F; double c = l.Value; return new((x, y, z) => c + f(x, y, z), false, 0); }
                    return Fold(l, r, (p, q) => p + q, (f, g) => (x, y, z) => f(x, y, z) + g(x, y, z));
                }
            case BinaryExpressionType.Minus:
                {
                    var (l, r) = (Number(b.LeftExpression), Number(b.RightExpression));
                    if (r.IsConstant && !l.IsConstant) { var f = l.F; double c = r.Value; return new((x, y, z) => f(x, y, z) - c, false, 0); }
                    if (l.IsConstant && !r.IsConstant) { var f = r.F; double c = l.Value; return new((x, y, z) => c - f(x, y, z), false, 0); }
                    return Fold(l, r, (p, q) => p - q, (f, g) => (x, y, z) => f(x, y, z) - g(x, y, z));
                }
            case BinaryExpressionType.Times:
                {
                    var (l, r) = (Number(b.LeftExpression), Number(b.RightExpression));
                    if (r.IsConstant && !l.IsConstant) { var f = l.F; double c = r.Value; return new((x, y, z) => f(x, y, z) * c, false, 0); }
                    if (l.IsConstant && !r.IsConstant) { var f = r.F; double c = l.Value; return new((x, y, z) => c * f(x, y, z), false, 0); }
                    return Fold(l, r, (p, q) => p * q, (f, g) => (x, y, z) => f(x, y, z) * g(x, y, z));
                }
            case BinaryExpressionType.Div:
                {
                    var (l, r) = (Number(b.LeftExpression), Number(b.RightExpression));
                    if (r.IsConstant && !l.IsConstant) { var f = l.F; double c = r.Value; return new((x, y, z) => f(x, y, z) / c, false, 0); }
                    return Fold(l, r, (p, q) => p / q, (f, g) => (x, y, z) => f(x, y, z) / g(x, y, z));
                }
            case BinaryExpressionType.Modulo:
                return Fold(Number(b.LeftExpression), Number(b.RightExpression), (p, q) => p % q, (f, g) => (x, y, z) => f(x, y, z) % g(x, y, z));
            case BinaryExpressionType.Exponentiation:
                return Power(Number(b.LeftExpression), Number(b.RightExpression));
            case BinaryExpressionType.BitwiseXOr:
                throw new FormatException("'^' is not a power here: write pow(a, b) or a ** b.");
            case BinaryExpressionType.And:
            case BinaryExpressionType.Or:
            case BinaryExpressionType.Lesser:
            case BinaryExpressionType.LesserOrEqual:
            case BinaryExpressionType.Greater:
            case BinaryExpressionType.GreaterOrEqual:
            case BinaryExpressionType.Equal:
            case BinaryExpressionType.NotEqual:
                throw new FormatException("A comparison gives a condition, not a number: use it inside if(cond, a, b).");
            default:
                throw new FormatException($"Operator '{b.Type}' is not supported.");
        }
    }

    /// <summary>pow with the common small integer exponents unrolled (x*x is much faster than Math.Pow).</summary>
    private static Compiled Power(Compiled a, Compiled b)
    {
        if (a.IsConstant && b.IsConstant) return Constant(Math.Pow(a.Value, b.Value));
        if (b.IsConstant)
        {
            var f = a.F;
            switch (b.Value)
            {
                case 0: return Constant(1);
                case 1: return a;
                case 2: return new((x, y, z) => { double v = f(x, y, z); return v * v; }, false, 0);
                case 3: return new((x, y, z) => { double v = f(x, y, z); return v * v * v; }, false, 0);
                case 4: return new((x, y, z) => { double v = f(x, y, z); v *= v; return v * v; }, false, 0);
                case 0.5: return new((x, y, z) => Math.Sqrt(f(x, y, z)), false, 0);
                case -1: return new((x, y, z) => 1 / f(x, y, z), false, 0);
                default: { double c = b.Value; return new((x, y, z) => Math.Pow(f(x, y, z), c), false, 0); }
            }
        }
        var (p, q) = (a.F, b.F);
        return new((x, y, z) => Math.Pow(p(x, y, z), q(x, y, z)), false, 0);
    }

    private static Compiled If(Condition3? cond, Compiled a, Compiled b)
    {
        var (f, g) = (a.F, b.F);
        return new((x, y, z) => cond!(x, y, z) ? f(x, y, z) : g(x, y, z), false, 0);
    }

    // ------------------------------------------------------------------ functions

    private static Compiled Call(Function fn)
    {
        string name = fn.Identifier.Name.ToLowerInvariant();
        int n = fn.Parameters.Count;

        if (name == "if")
        {
            Arity(name, n, 3);
            return If(Condition(fn.Parameters[0]), Number(fn.Parameters[1]), Number(fn.Parameters[2]));
        }
        if (name == "sdf") return Sdf(fn);

        var args = new Compiled[n];
        for (int i = 0; i < n; i++) args[i] = Number(fn.Parameters[i]);

        switch (name)
        {
            case "abs": return Unary(name, args, Math.Abs);
            case "sign": return Unary(name, args, v => double.IsNaN(v) ? double.NaN : Math.Sign(v));
            case "sqrt": return Unary(name, args, Math.Sqrt);
            case "cbrt": return Unary(name, args, Math.Cbrt);
            case "exp": return Unary(name, args, Math.Exp);
            case "ln": return Unary(name, args, Math.Log);
            case "log10": return Unary(name, args, Math.Log10);
            case "sin": return Unary(name, args, Math.Sin);
            case "cos": return Unary(name, args, Math.Cos);
            case "tan": return Unary(name, args, Math.Tan);
            case "asin": return Unary(name, args, Math.Asin);
            case "acos": return Unary(name, args, Math.Acos);
            case "atan": return Unary(name, args, Math.Atan);
            case "sinh": return Unary(name, args, Math.Sinh);
            case "cosh": return Unary(name, args, Math.Cosh);
            case "tanh": return Unary(name, args, Math.Tanh);
            case "floor": return Unary(name, args, Math.Floor);
            case "ceiling": return Unary(name, args, Math.Ceiling);
            case "truncate": return Unary(name, args, Math.Truncate);
            case "round":
                if (n == 2) return Binary2(name, args, (v, d) => Math.Round(v, (int)d, MidpointRounding.ToEven));
                return Unary(name, args, Math.Round);
            case "log":
                if (n == 2) return Binary2(name, args, Math.Log);
                return Unary(name, args, Math.Log);
            case "pow": return Arity(name, n, 2) ? Power(args[0], args[1]) : default;
            case "atan2": return Binary2(name, args, Math.Atan2);
            case "ieeeremainder": return Binary2(name, args, Math.IEEERemainder);
            case "min": return Reduce(name, args, Math.Min);
            case "max": return Reduce(name, args, Math.Max);
            default:
                throw new FormatException($"Unknown function '{fn.Identifier.Name}'.");
        }
    }

    private static Compiled Sdf(Function fn)
    {
        var sdf = SdfMesh(fn);
        if (SdfAtPoint(fn)) return new((x, y, z) => sdf.Signed(x, y, z), false, 0);
        var (fx, fy, fz) = (Number(fn.Parameters[1]).F, Number(fn.Parameters[2]).F, Number(fn.Parameters[3]).F);
        return new((x, y, z) => sdf.Signed(fx(x, y, z), fy(x, y, z), fz(x, y, z)), false, 0);
    }

    private static bool IsVariable(LogicalExpression e, string name) => e is Identifier id && string.Equals(id.Name, name, StringComparison.OrdinalIgnoreCase);

    private static TriangleMeshDistance FindMesh(string name)
    {
        if (_meshes is { } meshes)
        {
            if (meshes.TryGetValue(name, out var m)) return m;
            foreach (var (key, value) in meshes)
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) return value;
        }
        throw new FormatException(_meshes is null || _meshes.Count == 0
            ? $"Mesh '{name}' is not loaded (no meshes are loaded)."
            : $"Mesh '{name}' is not loaded: use one of {string.Join(", ", _meshes.Keys)}.");
    }

    private static bool Arity(string name, int n, int expected)
    {
        if (n != expected)
            throw new FormatException($"Function '{name}' needs {expected} argument{(expected == 1 ? "" : "s")}.");
        return true;
    }

    private static Compiled Unary(string name, Compiled[] args, Func<double, double> op)
    {
        Arity(name, args.Length, 1);
        var a = args[0];
        if (a.IsConstant) return Constant(op(a.Value));
        var f = a.F;
        return new((x, y, z) => op(f(x, y, z)), false, 0);
    }

    private static Compiled Binary2(string name, Compiled[] args, Func<double, double, double> op)
    {
        Arity(name, args.Length, 2);
        return Fold(args[0], args[1], op, (f, g) => (x, y, z) => op(f(x, y, z), g(x, y, z)));
    }

    private static Compiled Reduce(string name, Compiled[] args, Func<double, double, double> op)
    {
        if (args.Length < 2) throw new FormatException($"Function '{name}' needs at least 2 arguments.");
        var acc = args[0];
        for (int i = 1; i < args.Length; i++)
            acc = Fold(acc, args[i], op, (f, g) => (x, y, z) => op(f(x, y, z), g(x, y, z)));
        return acc;
    }

    // ------------------------------------------------------------------ conditions

    private static Condition3 Condition(LogicalExpression e)
    {
        switch (e)
        {
            case ValueExpression { Type: NCalc.ValueType.Boolean } v:
                {
                    bool c = (bool)v.Value!;
                    return (_, _, _) => c;
                }
            case UnaryExpression { Type: UnaryExpressionType.Not } u:
                {
                    var c = Condition(u.Expression);
                    return (x, y, z) => !c(x, y, z);
                }
            case BinaryExpression b:
                switch (b.Type)
                {
                    case BinaryExpressionType.And:
                        {
                            var (p, q) = (Condition(b.LeftExpression), Condition(b.RightExpression));
                            return (x, y, z) => p(x, y, z) && q(x, y, z);
                        }
                    case BinaryExpressionType.Or:
                        {
                            var (p, q) = (Condition(b.LeftExpression), Condition(b.RightExpression));
                            return (x, y, z) => p(x, y, z) || q(x, y, z);
                        }
                    case BinaryExpressionType.Lesser: return Compare(b, (p, q) => p < q);
                    case BinaryExpressionType.LesserOrEqual: return Compare(b, (p, q) => p <= q);
                    case BinaryExpressionType.Greater: return Compare(b, (p, q) => p > q);
                    case BinaryExpressionType.GreaterOrEqual: return Compare(b, (p, q) => p >= q);
                    case BinaryExpressionType.Equal: return Compare(b, (p, q) => p == q);
                    case BinaryExpressionType.NotEqual: return Compare(b, (p, q) => p != q);
                }
                break;
        }
        throw new FormatException($"'{e}' is not a condition: use a comparison such as x < 0.");
    }

    private static Condition3 Compare(BinaryExpression b, Func<double, double, bool> op)
    {
        var (f, g) = (Number(b.LeftExpression).F, Number(b.RightExpression).F);
        return (x, y, z) => op(f(x, y, z), g(x, y, z));
    }
}
