using Metaxa.Meshing.Expressions;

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
}
