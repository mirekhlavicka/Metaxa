using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing;

/// <summary>
/// A domain in 3D given by inequalities combined with <c>and</c> / <c>or</c> / <c>not</c> and brackets, e.g.
/// <c>(x*x + y*y + z*z &lt; 1 and z &lt; 0.5) or abs(x) &lt; 0.2</c>. <c>not</c> (or <c>!</c>) binds stronger than
/// <c>and</c>, <c>and</c> (<c>&amp;&amp;</c>) stronger than <c>or</c> (<c>||</c>).
///
/// <c>not</c> adds no node to the tree: it is pushed down to the leaves while parsing (De Morgan: <c>and</c> ↔ <c>or</c>),
/// and a leaf only changes its direction (<c>&lt;</c> ↔ <c>&gt;</c>), so it keeps its function and its surface. Where a
/// leaf is undefined (NaN) the point stays outside either way: <c>not</c> is the complement within the region where the
/// formulas are defined.
///
/// Every inequality <c>L &lt; R</c> becomes a "leaf" function g = (L) - (R); the inequality holds where g &lt; 0.
/// <c>L &gt; R</c> uses the same leaf, negated (it holds where g &gt; 0). <c>&lt;=</c> / <c>&gt;=</c> are the same as
/// <c>&lt;</c> / <c>&gt;</c>. Identical leaves are shared, so g = 0 is one surface no matter how often it is used.
/// Leaves are NCalc formulas in x, y, z, compiled by <see cref="ExpressionCompiler"/>.
/// </summary>
public sealed class DomainExpression
{
    /// <summary>Leaves are bits 0..57 of a 64-bit mask in the mesher; bits 58..63 are the faces of the box.</summary>
    public const int MaxLeaves = 58;

    private readonly Node _root;
    private readonly Function3[] _leaves;
    private readonly GradientFunction3?[] _gradients;
    private readonly bool[] _distance;
    private readonly string[] _labels;

    private DomainExpression(Node root, CompiledLeaf[] leaves, string[] labels)
    {
        _root = root;
        _leaves = leaves.Select(l => l.F).ToArray();
        _gradients = leaves.Select(l => l.Gradient).ToArray();
        _distance = leaves.Select(l => l.IsDistance).ToArray();
        _labels = labels;
    }

    public int LeafCount => _leaves.Length;

    /// <summary>g_k(x, y, z). NaN where it is undefined.</summary>
    public double EvaluateLeaf(int k, double x, double y, double z) => _leaves[k](x, y, z);

    /// <summary>The compiled leaf function g_k.</summary>
    public Function3 Leaf(int k) => _leaves[k];

    /// <summary>Has g_k an exact gradient (a formula with sdf)? Others are differentiated numerically by the mesher.</summary>
    public bool HasGradient(int k) => _gradients[k] is not null;

    /// <summary>g_k and its exact gradient in one evaluation (only where <see cref="HasGradient"/>).</summary>
    public Dual EvaluateLeafGradient(int k, double x, double y, double z) => _gradients[k]!(x, y, z);

    /// <summary>Is |g_k| the distance to its surface (sdf of a mesh plus a constant)?</summary>
    public bool IsDistanceLeaf(int k) => _distance[k];

    /// <summary>The surface g_k = 0 as the user wrote it, e.g. "x*x + y*y + z*z = 1".</summary>
    public string LeafLabel(int k) => _labels[k];

    /// <summary>
    /// Evaluates the logical tree. <paramref name="category"/>[k] is the sign of g_k on the region being tested:
    /// -1 (g &lt; 0), +1 (g &gt; 0) or 2 (undefined: such a region is never inside).
    /// </summary>
    public bool IsInside(ReadOnlySpan<sbyte> category) => _root.Evaluate(category);

    /// <summary>
    /// Three-valued classification of a region (e.g. a tetrahedron). <paramref name="state"/>[k] is -1 when g_k &lt; 0 on the
    /// whole region, +1 when g_k &gt; 0, 0 when unknown (the surface may pass through it). Returns +1 (inside), -1 (outside)
    /// or 0 (undecided); <paramref name="relevant"/> gets the leaves on which the answer depends. A leaf below an "or" with an
    /// inside child, or below an "and" with an outside child, does not matter there and is not in the mask.
    /// </summary>
    public int Classify(ReadOnlySpan<sbyte> state, out ulong relevant) => _root.Classify(state, out relevant);

    /// <summary>Is the point inside? A leaf value of exactly 0 counts as outside (+1), NaN as undefined.</summary>
    public bool IsInside(double x, double y, double z)
    {
        Span<sbyte> cat = stackalloc sbyte[_leaves.Length];
        for (int k = 0; k < _leaves.Length; k++)
        {
            double v = _leaves[k](x, y, z);
            cat[k] = double.IsNaN(v) ? (sbyte)2 : v < 0 ? (sbyte)-1 : (sbyte)1;
        }
        return _root.Evaluate(cat);
    }

    /// <summary>
    /// A signed estimate of the distance from a point to the domain, positive outside, from signed leaf estimates
    /// <paramref name="leafOutside"/>[k] = g_k / |∇g_k| (the leaf's own sign): "and" takes
    /// the largest, "or" the smallest, as in constructive solid geometry. NaN where a leaf is undefined.
    /// </summary>
    public double OutsideDistance(ReadOnlySpan<double> leafOutside) => _root.Outside(leafOutside);

    /// <summary>Parses the text. Throws <see cref="FormatException"/> with a readable message on errors.</summary>
    /// <param name="meshes">Meshes for <c>sdf(name, ...)</c> (see <see cref="ExpressionCompiler"/>).</param>
    public static DomainExpression Parse(string text, IReadOnlyDictionary<string, TriangleMeshDistance>? meshes = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("No inequality given.");
        CheckBrackets(text);

        var leafTexts = new List<string>();
        var leafKeys = new List<string>();
        var leafLabels = new List<string>();
        var root = ParseNode(text, leafTexts, leafKeys, leafLabels);

        if (leafTexts.Count > MaxLeaves)
            throw new FormatException($"At most {MaxLeaves} different inequalities are supported.");

        var leaves = new CompiledLeaf[leafTexts.Count];
        for (int i = 0; i < leaves.Length; i++)
        {
            try
            {
                leaves[i] = ExpressionCompiler.CompileLeaf(leafTexts[i], meshes);
            }
            catch (FormatException ex)
            {
                throw new FormatException($"'{leafTexts[i]}': {ex.Message}", ex);
            }
        }
        return new DomainExpression(root, leaves, leafLabels.ToArray());
    }

    // ------------------------------------------------------------------ parser

    private static Node ParseNode(string s, List<string> leafTexts, List<string> leafKeys, List<string> leafLabels)
    {
        s = s.Trim();
        if (s.Length == 0)
            throw new FormatException("Empty condition: check 'and' / 'or' / 'not' and the brackets.");

        var parts = SplitTopLevel(s, "or", "||");
        if (parts.Count > 1)
            return new OrNode(parts.Select(p => ParseNode(p, leafTexts, leafKeys, leafLabels)).ToArray());

        parts = SplitTopLevel(s, "and", "&&");
        if (parts.Count > 1)
            return new AndNode(parts.Select(p => ParseNode(p, leafTexts, leafKeys, leafLabels)).ToArray());

        if (NegationLength(s) is int n and > 0)
        {
            string rest = s[n..];
            if (rest.Trim().Length == 0) throw new FormatException($"'{s}': nothing to negate after '{s[..n].Trim()}'.");
            return ParseNode(rest, leafTexts, leafKeys, leafLabels).Negate();
        }

        var comparisons = FindComparisons(s);
        if (comparisons.Count == 0)
        {
            if (IsWrapped(s)) return ParseNode(s[1..^1], leafTexts, leafKeys, leafLabels);
            throw new FormatException($"'{s}' is not an inequality: use < or >.");
        }
        if (comparisons.Count > 1)
            throw new FormatException($"'{s}': only one < or > per inequality (write a < x and x < b).");

        var (pos, len, greater) = comparisons[0];
        string left = s[..pos].Trim(), right = s[(pos + len)..].Trim();
        if (left.Length == 0 || right.Length == 0)
            throw new FormatException($"'{s}': both sides of the inequality are needed.");

        return ParseComparison(left, right, greater, leafTexts, leafKeys, leafLabels);
    }

    /// <summary>
    /// The inequality left &lt; right (or &gt; when <paramref name="greater"/>). A side that is a call of min, max or abs is
    /// split into separate inequalities, so the edges where their arguments meet stay sharp (each argument is its own
    /// surface) instead of being rounded off:
    ///   min(f, g) &lt; h ⇔ f &lt; h or g &lt; h        min(f, g) &gt; h ⇔ f &gt; h and g &gt; h
    ///   max(f, g) &lt; h ⇔ f &lt; h and g &lt; h       max(f, g) &gt; h ⇔ f &gt; h or g &gt; h
    ///   abs(f) &lt; h ⇔ f &lt; h and -f &lt; h          abs(f) &gt; h ⇔ f &gt; h or -f &gt; h
    /// This is repeated for nested calls (min(abs(x), y) &lt; 1 ...). Elsewhere (abs(x) + y &lt; 1) the function stays inside
    /// the leaf and its edge is rounded.
    /// </summary>
    private static Node ParseComparison(string left, string right, bool greater,
        List<string> leafTexts, List<string> leafKeys, List<string> leafLabels)
    {
        if (!TrySplitCall(left, out string name, out var args) && TrySplitCall(right, out name, out args))
        {
            (left, right) = (right, left);
            greater = !greater;
        }
        if (args is not null)
        {
            var parts = name == "abs"
                ? new[] { ParseComparison(args[0], right, greater, leafTexts, leafKeys, leafLabels),
                          ParseComparison($"-({args[0]})", right, greater, leafTexts, leafKeys, leafLabels) }
                : args.Select(a => ParseComparison(a, right, greater, leafTexts, leafKeys, leafLabels)).ToArray();

            // "and" where every part must hold: max <, min >, abs <; "or" otherwise
            bool all = name == "max" ? !greater : name == "min" ? greater : !greater;
            return all ? new AndNode(parts) : new OrNode(parts);
        }

        string g = right == "0" ? left : $"({left}) - ({right})";
        string key = new string(g.Where(c => !char.IsWhiteSpace(c)).ToArray());

        int index = leafKeys.IndexOf(key);
        if (index < 0)
        {
            index = leafKeys.Count;
            leafKeys.Add(key);
            leafTexts.Add(g);
            leafLabels.Add($"{left} = {right}");
        }
        return new LeafNode(index, greater);
    }

    /// <summary>
    /// Is <paramref name="s"/> (apart from enclosing brackets) a single call of min / max (2 or more arguments) or abs
    /// (1 argument)? Gives the lower-case name and the argument texts.
    /// </summary>
    private static bool TrySplitCall(string s, out string name, out string[]? args)
    {
        name = "";
        args = null;
        s = s.Trim();
        while (IsWrapped(s)) s = s[1..^1].Trim();

        int open = s.IndexOf('(');
        if (open <= 0 || s[^1] != ')') return false;
        string id = s[..open].Trim().ToLowerInvariant();
        if (id != "min" && id != "max" && id != "abs") return false;
        if (!IsWrapped(s[open..])) return false;                 // the call must cover the whole side

        var list = new List<string>();
        int depth = 0, start = open + 1;
        for (int i = open + 1; i < s.Length - 1; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0) { list.Add(s[start..i].Trim()); start = i + 1; }
        }
        list.Add(s[start..^1].Trim());
        if (list.Any(a => a.Length == 0)) return false;
        if (id == "abs" ? list.Count != 1 : list.Count < 2) return false;

        name = id;
        args = list.ToArray();
        return true;
    }

    /// <summary>
    /// The length of a leading negation: "!" (not "!=") or the word "not" (not the start of a longer name such as
    /// "nothing"); 0 if there is none. A "!" inside brackets, such as in if(!(x &lt; 0), ...), is NCalc's and stays.
    /// </summary>
    private static int NegationLength(string s)
    {
        if (s.StartsWith('!')) return s.Length > 1 && s[1] == '=' ? 0 : 1;
        if (s.Length > 3 && string.Compare(s, 0, "not", 0, 3, StringComparison.OrdinalIgnoreCase) == 0 && !IsIdentifierChar(s[3]))
            return 3;
        return 0;
    }

    /// <summary>Splits at the operator (a word like "and", or a symbol like "&amp;&amp;") outside brackets.</summary>
    private static List<string> SplitTopLevel(string s, string word, string symbol)
    {
        var parts = new List<string>();
        int depth = 0, last = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') { depth++; continue; }
            if (c == ')') { depth--; continue; }
            if (depth != 0) continue;

            int len = 0;
            if (string.CompareOrdinal(s, i, symbol, 0, symbol.Length) == 0)
                len = symbol.Length;
            else if (string.Compare(s, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
                     && (i == 0 || !IsIdentifierChar(s[i - 1]))
                     && (i + word.Length == s.Length || !IsIdentifierChar(s[i + word.Length])))
                len = word.Length;

            if (len == 0) continue;
            parts.Add(s[last..i]);
            last = i + len;
            i += len - 1;
        }
        parts.Add(s[last..]);
        return parts;
    }

    private static List<(int Pos, int Len, bool Greater)> FindComparisons(string s)
    {
        var result = new List<(int, int, bool)>();
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') { depth++; continue; }
            if (c == ')') { depth--; continue; }
            if (depth != 0) continue;

            if (c == '=' || (c == '!' && i + 1 < s.Length && s[i + 1] == '='))
                throw new FormatException($"'{s}': use < or > (equalities do not define a region).");
            if (c != '<' && c != '>') continue;

            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (next == '<' || next == '>')
                throw new FormatException($"'{s}': '{c}{next}' is not supported, use < or >.");

            int len = next == '=' ? 2 : 1;
            result.Add((i, len, c == '>'));
            i += len - 1;
        }
        return result;
    }

    /// <summary>"( ... )" where the first bracket closes at the very end.</summary>
    private static bool IsWrapped(string s)
    {
        if (s.Length < 2 || s[0] != '(' || s[^1] != ')') return false;
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && --depth == 0) return i == s.Length - 1;
        }
        return false;
    }

    private static void CheckBrackets(string s)
    {
        int depth = 0;
        foreach (char c in s)
        {
            if (c == '(') depth++;
            else if (c == ')' && --depth < 0) throw new FormatException("A ')' has no matching '('.");
        }
        if (depth != 0) throw new FormatException("A '(' is not closed.");
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    // ------------------------------------------------------------------ tree

    private abstract class Node
    {
        public abstract bool Evaluate(ReadOnlySpan<sbyte> category);

        /// <summary>Three-valued: +1 inside, -1 outside, 0 undecided; <paramref name="relevant"/> = leaves that decide it.</summary>
        public abstract int Classify(ReadOnlySpan<sbyte> state, out ulong relevant);

        /// <summary>The negation, without a new kind of node: De Morgan down to the leaves, which flip their direction.</summary>
        public abstract Node Negate();

        /// <summary>Signed distance estimate to the region of this node, positive outside (see <see cref="OutsideDistance"/>).</summary>
        public abstract double Outside(ReadOnlySpan<double> leafOutside);
    }

    private sealed class LeafNode(int index, bool greater) : Node
    {
        public override Node Negate() => new LeafNode(index, !greater);

        // leafOutside[k] is positive outside "g < 0"; a "g > 0" leaf is outside where it is negative
        public override double Outside(ReadOnlySpan<double> leafOutside) => greater ? -leafOutside[index] : leafOutside[index];

        public override int Classify(ReadOnlySpan<sbyte> state, out ulong relevant)
        {
            int s = state[index];
            if (s == 0) { relevant = 1UL << index; return 0; }
            relevant = 0;
            return (greater ? s == 1 : s == -1) ? 1 : -1;
        }

        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            int c = category[index];
            return greater ? c == 1 : c == -1;
        }
    }

    private sealed class AndNode(Node[] children) : Node
    {
        public override Node Negate() => new OrNode(children.Select(c => c.Negate()).ToArray());

        public override double Outside(ReadOnlySpan<double> leafOutside)
        {
            double d = double.NegativeInfinity;
            foreach (var child in children) d = Math.Max(d, child.Outside(leafOutside));   // NaN propagates
            return d;
        }

        public override int Classify(ReadOnlySpan<sbyte> state, out ulong relevant)
        {
            ulong mask = 0;
            bool undecided = false;
            foreach (var child in children)
            {
                int c = child.Classify(state, out ulong m);
                if (c < 0) { relevant = 0; return -1; }       // one child outside: the "and" is outside
                if (c == 0) { undecided = true; mask |= m; }
            }
            relevant = mask;
            return undecided ? 0 : 1;
        }

        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            foreach (var child in children)
                if (!child.Evaluate(category)) return false;
            return true;
        }
    }

    private sealed class OrNode(Node[] children) : Node
    {
        public override Node Negate() => new AndNode(children.Select(c => c.Negate()).ToArray());

        public override double Outside(ReadOnlySpan<double> leafOutside)
        {
            double d = double.PositiveInfinity;
            foreach (var child in children) d = Math.Min(d, child.Outside(leafOutside));
            return d;
        }

        public override int Classify(ReadOnlySpan<sbyte> state, out ulong relevant)
        {
            ulong mask = 0;
            bool undecided = false;
            foreach (var child in children)
            {
                int c = child.Classify(state, out ulong m);
                if (c > 0) { relevant = 0; return 1; }        // one child inside: the "or" is inside
                if (c == 0) { undecided = true; mask |= m; }
            }
            relevant = mask;
            return undecided ? 0 : -1;
        }

        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            foreach (var child in children)
                if (child.Evaluate(category)) return true;
            return false;
        }
    }
}
