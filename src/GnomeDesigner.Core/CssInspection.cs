using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record StyleCandidate(string Path, string Selector, string Property, string Value, int Specificity, int Order);

/// <summary>Finds candidate declarations for simple widget selectors. Native GTK remains authoritative.</summary>
public static class CssInspection
{
    private static readonly Regex Simple = new(@"^(?<type>[a-zA-Z][\w-]*|\*)?(?<parts>(?:[.#:][\w-]+)*)$", RegexOptions.Compiled);
    private static readonly Regex Part = new(@"[.#:][\w-]+", RegexOptions.Compiled);

    public static IReadOnlyList<StyleCandidate> Find(IEnumerable<SourceDocument> sheets, string nodeName, string id, IEnumerable<string> classes, IEnumerable<string> states)
    {
        var result = new List<StyleCandidate>();
        var classSet = classes.ToHashSet(StringComparer.Ordinal);
        var stateSet = states.ToHashSet(StringComparer.Ordinal);
        var order = 0;
        foreach (var sheet in sheets)
        {
            foreach (var rule in new Stylesheet(sheet).Rules)
            {
                foreach (var selector in rule.Selector.Split(','))
                {
                    var match = Simple.Match(selector.Trim());
                    if (!match.Success) continue;
                    var type = match.Groups["type"].Value;
                    if (type != "" && type != "*" && type != nodeName) continue;
                    var parts = Part.Matches(match.Groups["parts"].Value).Select(p => p.Value).ToArray();
                    if (parts.Any(p => p[0] switch { '#' => p[1..] != id, '.' => !classSet.Contains(p[1..]), _ => !stateSet.Contains(p[1..]) })) continue;
                    var specificity = parts.Count(p => p[0] == '#') * 10000 + parts.Count(p => p[0] != '#') * 100 + (type is "" or "*" ? 0 : 1);
                    foreach (var declaration in rule.Declarations) result.Add(new(sheet.Path, selector.Trim(), declaration.Name, declaration.Value, specificity, order++));
                }
            }
        }
        return result.OrderBy(c => c.Property).ThenByDescending(c => c.Specificity).ThenByDescending(c => c.Order).ToArray();
    }

    public static IReadOnlyList<string> References(IEnumerable<SourceDocument> sheets, string token)
    {
        var expression = token.StartsWith("--") ? @"var\(\s*" + Regex.Escape(token) + @"(?![\w-])" : @"@" + Regex.Escape(token) + @"(?![\w-])";
        return sheets.SelectMany(sheet => new Stylesheet(sheet).Rules.SelectMany(rule => rule.Declarations.Where(d => Regex.IsMatch(d.Value, expression)).Select(d => $"{sheet.Path}: {rule.Selector} → {d.Name}"))).ToArray();
    }
}
