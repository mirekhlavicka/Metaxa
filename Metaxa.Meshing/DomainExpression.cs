using Metaxa.Meshing.Expressions;

namespace Metaxa.Meshing;

/// <summary>
/// A domain in 3D given by inequalities combined with <c>and</c> / <c>or</c> and brackets, e.g.
/// <c>(x*x + y*y + z*z &lt; 1 and z &lt; 0.5) or abs(x) &lt; 0.2</c>. <c>and</c> binds stronger than <c>or</c>.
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
    private readonly string[] _labels;

    private DomainExpression(Node root, Function3[] leaves, string[] labels)
    {
        _root = root;
        _leaves = leaves;
        _labels = labels;
    }

    public int LeafCount => _leaves.Length;

    /// <summary>g_k(x, y, z). NaN where it is undefined.</summary>
    public double EvaluateLeaf(int k, double x, double y, double z) => _leaves[k](x, y, z);

    /// <summary>The compiled leaf function g_k.</summary>
    public Function3 Leaf(int k) => _leaves[k];

    /// <summary>The surface g_k = 0 as the user wrote it, e.g. "x*x + y*y + z*z = 1".</summary>
    public string LeafLabel(int k) => _labels[k];

    /// <summary>
    /// Evaluates the logical tree. <paramref name="category"/>[k] is the sign of g_k on the region being tested:
    /// -1 (g &lt; 0), +1 (g &gt; 0) or 2 (undefined: such a region is never inside).
    /// </summary>
    public bool IsInside(ReadOnlySpan<sbyte> category) => _root.Evaluate(category);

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

    /// <summary>Parses the text. Throws <see cref="FormatException"/> with a readable message on errors.</summary>
    public static DomainExpression Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("No inequality given.");
        CheckBrackets(text);

        var leafTexts = new List<string>();
        var leafKeys = new List<string>();
        var leafLabels = new List<string>();
        var root = ParseNode(text, leafTexts, leafKeys, leafLabels);

        if (leafTexts.Count > MaxLeaves)
            throw new FormatException($"At most {MaxLeaves} different inequalities are supported.");

        var leaves = new Function3[leafTexts.Count];
        for (int i = 0; i < leaves.Length; i++)
        {
            try
            {
                leaves[i] = ExpressionCompiler.Compile(leafTexts[i]);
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
            throw new FormatException("Empty condition: check 'and' / 'or' and the brackets.");

        var parts = SplitTopLevel(s, "or", "||");
        if (parts.Count > 1)
            return new OrNode(parts.Select(p => ParseNode(p, leafTexts, leafKeys, leafLabels)).ToArray());

        parts = SplitTopLevel(s, "and", "&&");
        if (parts.Count > 1)
            return new AndNode(parts.Select(p => ParseNode(p, leafTexts, leafKeys, leafLabels)).ToArray());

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
    }

    private sealed class LeafNode(int index, bool greater) : Node
    {
        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            int c = category[index];
            return greater ? c == 1 : c == -1;
        }
    }

    private sealed class AndNode(Node[] children) : Node
    {
        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            foreach (var child in children)
                if (!child.Evaluate(category)) return false;
            return true;
        }
    }

    private sealed class OrNode(Node[] children) : Node
    {
        public override bool Evaluate(ReadOnlySpan<sbyte> category)
        {
            foreach (var child in children)
                if (child.Evaluate(category)) return true;
            return false;
        }
    }
}
