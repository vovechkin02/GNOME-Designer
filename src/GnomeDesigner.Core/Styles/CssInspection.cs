using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record StyleCandidate(string Path, string Selector, string Property, string Value, int Specificity, int Order, string Context = "", bool Inherited = false);
public sealed record CssNode(string Name, string Id, string[] Classes, string[] States, int Position = 0, int SiblingCount = 0, CssNode[]? PreviousSiblings = null, bool ExtendedStates = false);

/// <summary>Matches supported selectors against the native widget ancestry, not the private CSS node tree.</summary>
public static class CssInspection
{
    private static readonly Regex Simple = new(@"^(?<type>[a-zA-Z][\w-]*|\*)?(?<parts>(?:[.#:][\w-]+)*)$", RegexOptions.Compiled);
    private static readonly Regex Part = new(@"[.#:][\w-]+", RegexOptions.Compiled);
    private static readonly Regex Compound = new(@"[^\s>]+|>", RegexOptions.Compiled);
    private static readonly HashSet<string> Inherited = new(StringComparer.Ordinal) { "color", "font-family", "font-size", "font-style", "font-weight", "font-variant", "letter-spacing", "text-shadow", "-gtk-icon-palette" };

    public static IReadOnlyList<StyleCandidate> Find(IEnumerable<SourceDocument> sheets, string nodeName, string id, IEnumerable<string> classes, IEnumerable<string> states)
        => Find(sheets, [new(nodeName, id, classes.ToArray(), states.ToArray())]);

    /// <summary>Returns direct and potentially inherited declarations; conditional rules remain explicitly marked.</summary>
    public static IReadOnlyList<StyleCandidate> Find(IEnumerable<SourceDocument> sheets, IReadOnlyList<CssNode> ancestry)
    {
        var result = new List<StyleCandidate>();
        var order = 0;
        if (ancestry.Count == 0) return result;
        foreach (var sheet in sheets)
        {
            foreach (var rule in new Stylesheet(sheet).Rules)
            {
                if (rule.Context?.Any(c => c.StartsWith("@keyframes", StringComparison.OrdinalIgnoreCase)) == true) continue;
                foreach (var selector in rule.Selector.Split(','))
                {
                    var context = string.Join(" / ", rule.Context ?? []);
                    if (Matches(selector, ancestry, 0, out var specificity))
                    {
                        foreach (var declaration in rule.Declarations)
                            result.Add(new(sheet.Path, selector.Trim(), declaration.Name, declaration.Value, specificity, order++, context));
                    }
                    else
                    {
                        for (var i = 1; i < ancestry.Count; i++)
                        {
                            if (!Matches(selector, ancestry, i, out specificity)) continue;
                            foreach (var declaration in rule.Declarations.Where(d => Inherited.Contains(d.Name) || d.Name.StartsWith("--")))
                                result.Add(new(sheet.Path, selector.Trim(), declaration.Name, declaration.Value, specificity, order++, context, true));
                            break;
                        }
                    }
                }
            }
        }
        return result.OrderBy(c => c.Property).ThenBy(c => c.Inherited).ThenBy(c => c.Context.Length > 0).ThenByDescending(c => c.Specificity).ThenByDescending(c => c.Order).ToArray();
    }

    private static bool Matches(string selector, IReadOnlyList<CssNode> ancestry, int start, out int specificity)
    {
        specificity = 0;
        var parts = Compound.Matches(selector.Trim()).Select(m => m.Value).ToArray();
        if (parts.Length == 0 || parts[0] == ">" || parts[^1] == ">" || parts.Zip(parts.Skip(1)).Any(p => p.First == ">" && p.Second == ">")) return false;
        foreach (var part in parts.Where(p => p != ">"))
        {
            var match = Simple.Match(part);
            if (!match.Success || part.Length == 0) return false;
            var type = match.Groups["type"].Value;
            var tokens = Part.Matches(match.Groups["parts"].Value).Select(p => p.Value).ToArray();
            specificity += tokens.Count(p => p[0] == '#') * 10000 + tokens.Count(p => p[0] != '#') * 100 + (type is "" or "*" ? 0 : 1);
        }
        bool MatchAt(int partIndex, int nodeIndex)
        {
            if (nodeIndex >= ancestry.Count || !MatchesSimple(parts[partIndex], ancestry[nodeIndex])) return false;
            if (partIndex == 0) return true;
            if (parts[partIndex - 1] == ">") return MatchAt(partIndex - 2, nodeIndex + 1);
            for (var i = nodeIndex + 1; i < ancestry.Count; i++)
                if (MatchAt(partIndex - 1, i)) return true;
            return false;
        }
        return MatchAt(parts.Length - 1, start);
    }

    private static bool MatchesSimple(string selector, CssNode node)
    {
        var match = Simple.Match(selector);
        var type = match.Groups["type"].Value;
        if (type != "" && type != "*" && type != node.Name) return false;
        return Part.Matches(match.Groups["parts"].Value).All(p => p.Value[0] switch
        {
            '#' => p.Value[1..] == node.Id,
            '.' => node.Classes.Contains(p.Value[1..], StringComparer.Ordinal),
            _ => node.States.Contains(p.Value[1..], StringComparer.Ordinal)
        });
    }

    public static IReadOnlyList<string> References(IEnumerable<SourceDocument> sheets, string token)
    {
        var expression = token.StartsWith("--") ? @"var\(\s*" + Regex.Escape(token) + @"(?![\w-])" : @"@" + Regex.Escape(token) + @"(?![\w-])";
        return sheets.SelectMany(sheet => new Stylesheet(sheet).Rules.SelectMany(rule => rule.Declarations.Where(d => Regex.IsMatch(d.Value, expression)).Select(d => $"{sheet.Path}: {rule.Selector} → {d.Name}"))).ToArray();
    }
}
