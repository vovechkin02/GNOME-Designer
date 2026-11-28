using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Lexicographic specificity, avoiding collisions between large selector counts.</summary>
public readonly record struct CssSpecificity(int Ids, int Classes, int Types) : IComparable<CssSpecificity>
{
    public int CompareTo(CssSpecificity other)
    {
        var ids = Ids.CompareTo(other.Ids);
        if (ids != 0) return ids;
        var classes = Classes.CompareTo(other.Classes);
        return classes != 0 ? classes : Types.CompareTo(other.Types);
    }
    public override string ToString() => $"{Ids},{Classes},{Types}";
}

internal enum CssMatch { No, Yes, Unknown }

/// <summary>Matches a supported GTK selector against a widget-tree approximation of the CSS tree.</summary>
internal sealed class CssSelector
{
    private static readonly Regex Compound = new(@"\G(?<type>[A-Za-z_][\w-]*|\*)?(?<parts>(?:[.#][\w-]+|:[\w-]+(?:\([^()]*\))?)*)", RegexOptions.CultureInvariant);
    private static readonly Regex Part = new(@"[.#][\w-]+|:[\w-]+(?:\([^()]*\))?", RegexOptions.CultureInvariant);
    private static readonly Regex Nth = new(@"^(?<a>[+-]?\d*)n(?<b>[+-]\d+)?$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> States = new(StringComparer.Ordinal) { "hover", "active", "focus", "disabled", "checked", "selected", "backdrop", "link", "visited", "indeterminate", "inconsistent", "focus-visible", "focus-within", "dir(ltr)", "dir(rtl)" };
    private readonly List<(string Type, string[] Parts)> compounds = [];
    private readonly List<char> combinators = [];
    public CssSpecificity Specificity { get; private set; }

    public static CssSelector? Parse(string selector)
    {
        var result = new CssSelector();
        var text = selector.Trim();
        var i = 0;
        var ids = 0; var classes = 0; var types = 0;
        while (i < text.Length)
        {
            var match = Compound.Match(text, i);
            if (!match.Success || match.Length == 0) return null;
            var type = match.Groups["type"].Value;
            var parts = Part.Matches(match.Groups["parts"].Value).Select(p => p.Value).ToArray();
            ids += parts.Count(p => p[0] == '#');
            classes += parts.Count(p => p[0] != '#');
            if (type is not ("" or "*")) types++;
            result.compounds.Add((type, parts));
            i += match.Length;
            var whitespace = false;
            while (i < text.Length && char.IsWhiteSpace(text[i])) { whitespace = true; i++; }
            if (i == text.Length) break;
            if (text[i] is '>' or '+' or '~')
            {
                result.combinators.Add(text[i++]);
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i == text.Length) return null;
            }
            else if (whitespace) result.combinators.Add(' ');
            else return null;
        }
        if (result.compounds.Count == 0 || result.combinators.Count != result.compounds.Count - 1) return null;
        result.Specificity = new(ids, classes, types);
        return result;
    }

    private static CssMatch And(CssMatch a, CssMatch b) => a == CssMatch.No || b == CssMatch.No ? CssMatch.No : a == CssMatch.Unknown || b == CssMatch.Unknown ? CssMatch.Unknown : CssMatch.Yes;
    private static CssMatch Or(CssMatch a, CssMatch b) => a == CssMatch.Yes || b == CssMatch.Yes ? CssMatch.Yes : a == CssMatch.Unknown || b == CssMatch.Unknown ? CssMatch.Unknown : CssMatch.No;
    private static CssMatch Truth(bool value) => value ? CssMatch.Yes : CssMatch.No;

    public CssMatch Match(IReadOnlyList<CssNode> ancestry, int depth)
    {
        CssMatch Visit(int index, int level, CssNode node)
        {
            var local = MatchCompound(compounds[index], node, level == ancestry.Count - 1);
            if (local == CssMatch.No || index == 0) return local;
            var relation = combinators[index - 1];
            if (relation == '>') return And(local, level + 1 < ancestry.Count ? Visit(index - 1, level + 1, ancestry[level + 1]) : CssMatch.No);
            if (relation == ' ')
            {
                var found = CssMatch.No;
                for (var p = level + 1; p < ancestry.Count; p++) found = Or(found, Visit(index - 1, p, ancestry[p]));
                return And(local, found);
            }
            if (node.PreviousSiblings == null) return And(local, CssMatch.Unknown);
            var siblings = node.PreviousSiblings;
            var siblingMatch = CssMatch.No;
            for (var s = siblings.Length - 1; s >= 0; s--)
            {
                siblingMatch = Or(siblingMatch, Visit(index - 1, level, siblings[s] with { PreviousSiblings = siblings[..s] }));
                if (relation == '+') break;
            }
            return And(local, siblingMatch);
        }
        return Visit(compounds.Count - 1, depth, ancestry[depth]);
    }

    private static CssMatch MatchCompound((string Type, string[] Parts) compound, CssNode node, bool root)
    {
        if (compound.Type is not ("" or "*") && compound.Type != node.Name) return CssMatch.No;
        var match = CssMatch.Yes;
        foreach (var token in compound.Parts)
        {
            var name = token[1..];
            var test = token[0] switch
            {
                '#' => Truth(node.Id == name),
                '.' => Truth(node.Classes.Contains(name, StringComparer.Ordinal)),
                _ => MatchPseudo(name, node, root)
            };
            match = And(match, test);
        }
        return match;
    }

    private static CssMatch MatchPseudo(string name, CssNode node, bool root)
    {
        if (name == "root") return Truth(root);
        if (States.Contains(name))
        {
            if ((name is "focus-visible" or "focus-within") && !node.ExtendedStates) return CssMatch.Unknown;
            return Truth(node.States.Contains(name == "inconsistent" ? "indeterminate" : name, StringComparer.Ordinal));
        }
        if (name == "not" || name.StartsWith("not(", StringComparison.Ordinal))
            return CssMatch.Unknown; // GTK versions differ; do not apply browser specificity rules.
        var position = node.Position;
        var count = node.SiblingCount;
        if (name == "first-child") return position > 0 ? Truth(position == 1) : CssMatch.Unknown;
        if (name == "last-child") return count > 0 && position > 0 ? Truth(position == count) : CssMatch.Unknown;
        if (name == "only-child") return count > 0 ? Truth(count == 1) : CssMatch.Unknown;
        var fromEnd = name.StartsWith("nth-last-child(", StringComparison.Ordinal);
        if (fromEnd || name.StartsWith("nth-child(", StringComparison.Ordinal))
        {
            if (position <= 0 || (fromEnd && count <= 0)) return CssMatch.Unknown;
            var expression = string.Concat(name[(name.IndexOf('(') + 1)..^1].Where(c => !char.IsWhiteSpace(c)));
            return MatchNth(expression, fromEnd ? count - position + 1 : position);
        }
        return CssMatch.Unknown;
    }

    private static CssMatch MatchNth(string expression, int position)
    {
        if (expression == "odd") return Truth(position % 2 == 1);
        if (expression == "even") return Truth(position % 2 == 0);
        if (int.TryParse(expression, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exact)) return Truth(position == exact);
        var match = Nth.Match(expression);
        if (!match.Success) return CssMatch.Unknown;
        var aText = match.Groups["a"].Value;
        var bText = match.Groups["b"].Value;
        if (!int.TryParse(aText is "" or "+" ? "1" : aText == "-" ? "-1" : aText, out var a) || !int.TryParse(bText.Length == 0 ? "0" : bText, out var b)) return CssMatch.Unknown;
        var delta = (long)position - b;
        return Truth(a == 0 ? delta == 0 : delta % a == 0 && delta / a >= 0);
    }
}
