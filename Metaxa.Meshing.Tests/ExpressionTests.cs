using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Tests;

public class ExpressionTests
{
    /// <summary>The compiled closures give the same values as NCalc's own evaluation.</summary>
    [Theory]
    [InlineData("x*x + y*y + z*z - 1")]
    [InlineData("sin(x)*cos(y) + pow(z, 3) - 2*x/3")]
    [InlineData("if(x < 0 && y > 0, abs(x), sqrt(y*y+1)) % 0.7")]
    [InlineData("max(x, max(y, z)) - min(1, 2) + log(2, 10) + ln(3) + Exp(z) + x ** 2")]
    [InlineData("-(x - y) * z / 4")]
    [InlineData("pow(x, 4) + pow(y, 0.5) + pow(z, -1)")]
    public void Compiled_matches_NCalc(string formula)
    {
        var compiled = ExpressionCompiler.Compile(formula);
        var reference = new NCalc.Expression(formula, NCalc.ExpressionOptions.IgnoreCaseAtBuiltInFunctions);
        var rnd = new Random(1);
        for (int i = 0; i < 200; i++)
        {
            double x = rnd.NextDouble() * 4 - 2, y = rnd.NextDouble() * 4 - 2, z = rnd.NextDouble() * 4 - 2;
            reference.Parameters["x"] = x; reference.Parameters["y"] = y; reference.Parameters["z"] = z;
            double expected;
            try { expected = Convert.ToDouble(reference.Evaluate()); } catch (Exception) { expected = double.NaN; }
            double actual = compiled(x, y, z);
            if (double.IsNaN(expected) || double.IsInfinity(expected)) continue;
            Assert.Equal(expected, actual, 1e-12 * Math.Max(1, Math.Abs(expected)));
        }
    }

    [Theory]
    [InlineData("pi", Math.PI)]
    [InlineData("e", Math.E)]
    [InlineData("sinh(1) + cosh(1)", 2.718281828459045)]       // e
    [InlineData("tanh(0) + cbrt(27)", 3)]
    [InlineData("cbrt(-8)", -2)]
    [InlineData("atan2(1, 1) * 4", Math.PI)]
    [InlineData("1 > 0 ? 5 : 6", 5)]
    [InlineData("min(3, 1, 2) + max(3, 1, 2)", 4)]
    [InlineData("log10(1000) + log(8, 2)", 6)]
    public void Constants_and_functions(string formula, double expected)
    {
        Assert.Equal(expected, ExpressionCompiler.Compile(formula)(0.3, 0.2, 0.1), 1e-12);
    }

    [Fact]
    public void Undefined_values_are_NaN()
    {
        Assert.True(double.IsNaN(ExpressionCompiler.Compile("sqrt(x)")(-1, 0, 0)));
        Assert.True(double.IsNaN(ExpressionCompiler.Compile("ln(x)")(-1, 0, 0)));
    }

    [Theory]
    [InlineData("x^2")]          // ^ is xor in NCalc: rejected with a hint
    [InlineData("foo(x)")]       // unknown function
    [InlineData("x < 1")]        // a comparison outside if / ?:
    [InlineData("w + 1")]        // unknown variable
    [InlineData("sin(x, y)")]    // wrong number of arguments
    [InlineData("x * (y + ")]    // syntax error
    public void Bad_formulas_are_rejected(string formula)
    {
        Assert.Throws<FormatException>(() => ExpressionCompiler.Compile(formula));
    }

    [Fact]
    public void Domain_tree_and_or_not()
    {
        var d = DomainExpression.Parse("x*x + y*y + z*z < 1 and z < 0.5 or x > 2");
        Assert.True(d.IsInside(0, 0, 0));
        Assert.False(d.IsInside(0, 0, 0.7));      // cut off by z < 0.5
        Assert.False(d.IsInside(1.5, 0, 0));      // outside the sphere
        Assert.True(d.IsInside(3, 0, 0));         // the "or" part
    }

    [Fact]
    public void Identical_inequalities_share_one_leaf()
    {
        var d = DomainExpression.Parse("x*x + y*y < 1 and z < 0.5 or x*x + y*y < 1 and z > 0.7");
        Assert.Equal(3, d.LeafCount);             // x*x + y*y < 1 once, z < 0.5, z > 0.7
    }

    [Fact]
    public void Leaf_value_is_left_minus_right()
    {
        var d = DomainExpression.Parse("x + y < z * 2");
        Assert.Equal(1, d.LeafCount);
        Assert.Equal(1 + 2 - 3 * 2, d.EvaluateLeaf(0, 1, 2, 3), 1e-15);
    }

    [Fact]
    public void Greater_than_keeps_left_minus_right_and_is_inside_where_positive()
    {
        var d = DomainExpression.Parse("x > 1");
        Assert.Equal(1, d.EvaluateLeaf(0, 2, 0, 0), 1e-15);   // g = x - 1
        Assert.True(d.IsInside(2, 0, 0));
        Assert.False(d.IsInside(0, 0, 0));
    }

    [Theory]
    [InlineData("abs(z) < 0.7", 2)]
    [InlineData("max(abs(x), abs(y), abs(z)) < 0.5", 6)]
    [InlineData("min(x*x + y*y - 0.5, z) < 0", 2)]
    [InlineData("0.3 > abs(x - y)", 2)]
    [InlineData("abs(x) + y < 1", 1)]                       // not a whole side: stays one leaf
    [InlineData("((abs(z))) < 0.7", 2)]                     // brackets around the call are fine
    public void Min_max_abs_become_separate_leaves(string text, int leaves)
    {
        Assert.Equal(leaves, DomainExpression.Parse(text).LeafCount);
    }

    /// <summary>The rewritten tree describes the same set as the original inequality.</summary>
    [Theory]
    [InlineData("abs(z) < 0.7", "abs(z) - 0.7", false)]
    [InlineData("abs(z) > 0.7", "abs(z) - 0.7", true)]
    [InlineData("max(abs(x), abs(y), abs(z)) < 0.5", "max(abs(x), max(abs(y), abs(z))) - 0.5", false)]
    [InlineData("min(x*x + y*y - 0.5, z) > -0.2", "min(x*x + y*y - 0.5, z) + 0.2", true)]
    [InlineData("min(abs(x - 0.3), y) < 0.2", "min(abs(x - 0.3), y) - 0.2", false)]
    [InlineData("0.4 < max(x, -y)", "max(x, -y) - 0.4", true)]
    [InlineData("abs(abs(x) - 0.5) < 0.2", "abs(abs(x) - 0.5) - 0.2", false)]
    public void Rewrite_keeps_the_domain(string text, string g, bool greater)
    {
        var d = DomainExpression.Parse(text);
        var f = ExpressionCompiler.Compile(g);
        var rnd = new Random(3);
        for (int i = 0; i < 2000; i++)
        {
            double x = rnd.NextDouble() * 2 - 1, y = rnd.NextDouble() * 2 - 1, z = rnd.NextDouble() * 2 - 1;
            double v = f(x, y, z);
            if (Math.Abs(v) < 1e-12) continue;
            Assert.Equal(greater ? v > 0 : v < 0, d.IsInside(x, y, z));
        }
    }

    /// <summary>not / ! (De Morgan down to the leaves) describes the same set as the text written without it.</summary>
    [Theory]
    [InlineData("not x*x + y*y + z*z < 0.5", "x*x + y*y + z*z > 0.5")]
    [InlineData("!(x < 0.2 and y > -0.1)", "x > 0.2 or y < -0.1")]
    [InlineData("not (x < 0.2 or y > -0.1) or z > 0.5", "x > 0.2 and y < -0.1 or z > 0.5")]
    [InlineData("x < 0.5 and not y < 0 and z < 0.3", "x < 0.5 and y > 0 and z < 0.3")]          // not binds stronger than and
    [InlineData("not x < 0 or y < 0 and not z < 0", "x > 0 or y < 0 and z > 0")]
    [InlineData("!!(x < 0.3)", "x < 0.3")]
    [InlineData("not not x < 0.3", "x < 0.3")]
    [InlineData("NOT(x<0.1)", "x > 0.1")]
    [InlineData("! (x < 0.1 && !(y < 0.2 || z > 0))", "x > 0.1 || y < 0.2 || z > 0")]
    [InlineData("not max(abs(x), abs(y), abs(z)) < 0.5", "max(abs(x), abs(y), abs(z)) > 0.5")]
    [InlineData("(not x < 0) and y < 0", "x > 0 and y < 0")]
    [InlineData("if(!(x < 0), x, -x) < 0.5", "abs(x) < 0.5")]                                     // a ! inside a formula is NCalc's
    public void Not_matches_the_rewritten_domain(string withNot, string rewritten)
    {
        var a = DomainExpression.Parse(withNot);
        var b = DomainExpression.Parse(rewritten);
        var rnd = new Random(5);
        for (int i = 0; i < 4000; i++)
        {
            double x = rnd.NextDouble() * 2 - 1, y = rnd.NextDouble() * 2 - 1, z = rnd.NextDouble() * 2 - 1;
            bool onSurface = false;
            for (int k = 0; k < b.LeafCount; k++) onSurface |= Math.Abs(b.EvaluateLeaf(k, x, y, z)) < 1e-9;
            if (!onSurface) Assert.Equal(b.IsInside(x, y, z), a.IsInside(x, y, z));
        }
    }

    [Fact]
    public void Not_keeps_the_leaf_and_its_surface()
    {
        var d = DomainExpression.Parse("x*x + y*y < 0.5 and z < 0 or not x*x + y*y < 0.5 and z > 0.3");
        Assert.Equal(3, d.LeafCount);                       // the cylinder once, not also its negation
        Assert.Equal("x*x + y*y = 0.5", d.LeafLabel(0));
        Assert.Equal(-0.5, d.EvaluateLeaf(0, 0, 0, 0), 1e-15);   // g itself is not negated
    }

    [Fact]
    public void Not_is_the_complement_where_the_formula_is_defined()
    {
        var d = DomainExpression.Parse("not sqrt(x) < 0.5");
        Assert.True(d.IsInside(0.5, 0, 0));                 // sqrt = 0.71
        Assert.False(d.IsInside(0.1, 0, 0));                // sqrt = 0.32
        Assert.False(d.IsInside(-0.5, 0, 0));               // undefined: outside, with or without not
        Assert.False(DomainExpression.Parse("sqrt(x) < 0.5").IsInside(-0.5, 0, 0));
    }

    [Theory]
    [InlineData("not")]
    [InlineData("x < 1 and !")]
    [InlineData("not (x < 1) and")]
    [InlineData("x != 1")]
    [InlineData("!x")]
    public void Bad_negations_are_rejected(string text)
    {
        Assert.Throws<FormatException>(() => DomainExpression.Parse(text));
    }

    [Fact]
    public void Formulas_in_time_read_the_clock()
    {
        var clock = new FormulaClock();
        var (f, usesTime) = ExpressionCompiler.CompileInTime("x + 2*T + if(t > 1, 10, 0)", clock);
        Assert.True(usesTime);
        Assert.Equal(0.5, f(0.5, 0, 0));
        clock.Time = 2;
        Assert.Equal(14.5, f(0.5, 0, 0));                   // the same function, later

        var (g, usesTimeToo) = ExpressionCompiler.CompileInTime("x*y - pi", clock);
        Assert.False(usesTimeToo);
        Assert.Equal(ExpressionCompiler.Compile("x*y - pi")(0.3, 0.7, 0), g(0.3, 0.7, 0));

        // a moving mesh
        var ball = TriangleMeshes.Sphere(0.5, 2);
        var meshes = new Dictionary<string, TriangleMeshDistance> { ["ball"] = new(ball.Vertices, ball.Triangles) };
        var (moving, _) = ExpressionCompiler.CompileInTime("sdf(ball, x - t, y, z)", clock, meshes);
        Assert.Equal(meshes["ball"].Signed(0.1, 0.2, 0.3), moving(2.1, 0.2, 0.3), 1e-14);
    }

    [Fact]
    public void Time_is_rejected_without_a_clock()
    {
        Assert.Throws<FormatException>(() => ExpressionCompiler.CompileInTime("x + q", new FormulaClock()));
        // also after a formula with a clock, and after one that failed
        Assert.Contains("'t' is not allowed", Assert.Throws<FormatException>(() => ExpressionCompiler.Compile("x + t")).Message);
        Assert.Throws<FormatException>(() => DomainExpression.Parse("x < t"));
    }
}
