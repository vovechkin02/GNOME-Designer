using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public enum CascadeStatus { Leading, Overridden, Inherited, ShadowedAncestor, Uncertain, ExplicitInheritance }

public sealed record CascadeDeclaration(CssSourceRule Source, Declaration Declaration, string Selector, CssSpecificity Specificity, int Depth, string Property, string Value, bool Uncertain, bool Shorthand)
{
    public CssLocation Location => CssSourceIndex.Location(Source.Path, Source.Text, Declaration.ValueStart, Declaration.ValueLength);
}
public sealed record CascadeRow(CascadeDeclaration Candidate, CascadeStatus Status, string Explanation);
public sealed record CascadeResult(IReadOnlyList<CascadeRow> Rows, IReadOnlyList<string> Warnings);

/// <summary>Ranks source declarations within explicitly loaded GTK providers; native GTK remains authoritative.</summary>
public static class CssCascade
{
    private static readonly HashSet<string> Inherited = new(StringComparer.Ordinal) { "color", "font-family", "font-size", "font-style", "font-weight", "font-variant", "font-stretch", "font-feature-settings", "font-variation-settings", "letter-spacing", "text-shadow", "-gtk-icon-palette", "-gtk-icon-style", "-gtk-icon-size", "-gtk-icon-shadow", "-gtk-icon-filter", "caret-color", "-gtk-secondary-caret-color" };
    private static readonly string[] Sides = ["top", "right", "bottom", "left"];
    private static readonly string[] Corners = ["top-left", "top-right", "bottom-right", "bottom-left"];
    private static readonly Regex SimpleLength = new(@"^(?:[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[A-Za-z%]+)?|inherit|initial|unset)$", RegexOptions.CultureInvariant);
    private static readonly Regex Importance = new(@"!\s*important\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static CascadeResult Resolve(CssSourceIndex index, IReadOnlyList<CssNode> ancestry, int gtkVersion)
    {
        var warnings = new HashSet<string>(index.Warnings, StringComparer.Ordinal);
        var candidates = new List<CascadeDeclaration>();
        foreach (var source in index.Rules)
        {
            foreach (var selector in SplitSelectors(source.Rule.Selector))
            {
                var parsed = CssSelector.Parse(selector);
                if (parsed == null)
                {
                    warnings.Add($"Unsupported selector: {selector} ({source.Path})");
                    continue;
                }
                for (var depth = 0; depth < ancestry.Count; depth++)
                {
                    var match = parsed.Match(ancestry, depth);
                    if (match == CssMatch.No) continue;
                    foreach (var declaration in source.Rule.Declarations)
                    {
                        var important = Importance.IsMatch(declaration.Value);
                        if (important) warnings.Add($"!important is not modeled as browser CSS precedence: {source.Path}");
                        if (gtkVersion == 3 && declaration.Name.StartsWith("--", StringComparison.Ordinal)) warnings.Add("GTK3 does not support CSS custom properties.");
                        foreach (var (property, value, shorthand, uncertain) in Expand(declaration))
                        {
                            candidates.Add(new(source, declaration, selector, parsed.Specificity, depth, property, value,
                                source.Conditional || match == CssMatch.Unknown || important || uncertain || gtkVersion == 3 && property.StartsWith("--", StringComparison.Ordinal), shorthand));
                        }
                    }
                }
            }
        }
        // A grouped selector uses the greatest matching specificity for a particular declaration.
        var unique = candidates.GroupBy(c => (c.Source.Order, c.Declaration.ValueStart, c.Depth, c.Property))
            .SelectMany(g => g.GroupBy(c => c.Uncertain).Select(m => m.OrderByDescending(c => c.Specificity).First()));
        var rows = new List<CascadeRow>();
        foreach (var group in unique.GroupBy(c => c.Property).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var inherits = Inherited.Contains(group.Key) || gtkVersion == 4 && group.Key.StartsWith("--", StringComparison.Ordinal);
            var nextExplicitDepth = 0;
            var found = false;
            foreach (var level in group.GroupBy(c => c.Depth).OrderBy(g => g.Key))
            {
                // Direct declarations always beat inherited values, even when ancestors have higher specificity.
                var seekParent = inherits || level.Key == nextExplicitDepth;
                var ordered = level.OrderByDescending(c => c.Source.Provider.Priority).ThenByDescending(c => c.Source.ProviderOrder)
                    .ThenByDescending(c => c.Specificity).ThenByDescending(c => c.Source.Order).ThenByDescending(c => c.Declaration.ValueStart).ToArray();
                var winner = ordered.FirstOrDefault(c => !c.Uncertain);
                foreach (var candidate in ordered)
                {
                    CascadeStatus status;
                    string explanation;
                    if (candidate.Uncertain) { status = CascadeStatus.Uncertain; explanation = "Conditional, unsupported or approximate value; not used to establish a winner."; }
                    else if (!seekParent || found) { status = CascadeStatus.ShadowedAncestor; explanation = "Closer declaration or non-inherited property."; }
                    else if (candidate != winner) { status = CascadeStatus.Overridden; explanation = "Lower provider priority/order, specificity or declaration order at this node."; }
                    else if (IsExplicitInheritance(candidate.Value, inherits)) { status = CascadeStatus.ExplicitInheritance; explanation = "Keyword delegates to parent; native value may originate outside loaded sources."; }
                    else { status = level.Key == 0 ? CascadeStatus.Leading : CascadeStatus.Inherited; explanation = level.Key == 0 ? "Leading modeled declaration among loaded providers." : "Nearest modeled ancestor declaration.";
                        if (ordered.TakeWhile(c => c != winner).Any(c => c.Uncertain)) explanation += " A higher-ranked uncertain declaration may override it."; }
                    rows.Add(new(candidate, status, explanation));
                }
                if (winner != null && seekParent && !found)
                {
                    if (IsExplicitInheritance(winner.Value, inherits)) nextExplicitDepth = level.Key + 1;
                    else found = true;
                }
            }
        }
        return new(rows, warnings.Order(StringComparer.Ordinal).ToArray());
    }

    private static bool IsExplicitInheritance(string value, bool inherits) => value.Trim() == "inherit" || inherits && value.Trim() == "unset";

    private static IEnumerable<string> SplitSelectors(string selector)
    {
        var depth = 0; var start = 0;
        for (var i = 0; i < selector.Length; i++)
        {
            if (selector[i] == '(') depth++;
            else if (selector[i] == ')') depth--;
            else if (selector[i] == ',' && depth == 0) { yield return selector[start..i].Trim(); start = i + 1; }
        }
        yield return selector[start..].Trim();
    }

    private static IEnumerable<(string Property, string Value, bool Shorthand, bool Uncertain)> Expand(Declaration declaration)
    {
        var name = declaration.Name;
        var value = declaration.Value;
        string[] targets = name switch
        {
            "margin" or "padding" => Sides.Select(s => name + "-" + s).ToArray(),
            "border-width" or "border-style" or "border-color" => Sides.Select(s => "border-" + s + "-" + name[7..]).ToArray(),
            "border-radius" => Corners.Select(c => "border-" + c + "-radius").ToArray(),
            "border" => Sides.SelectMany(s => new[] { "border-" + s + "-width", "border-" + s + "-style", "border-" + s + "-color" }).ToArray(),
            "border-top" or "border-bottom" or "border-left" or "border-right" => [name + "-width", name + "-style", name + "-color"],
            "background" => ["background-color", "background-image", "background-repeat", "background-position", "background-size", "background-clip", "background-origin"],
            "font" => ["font-family", "font-size", "font-style", "font-weight", "font-variant", "font-stretch"],
            "outline" => ["outline-width", "outline-style", "outline-color"],
            "transition" => ["transition-property", "transition-duration", "transition-delay", "transition-timing-function"],
            "animation" => ["animation-name", "animation-duration", "animation-delay", "animation-timing-function", "animation-iteration-count", "animation-direction", "animation-fill-mode", "animation-play-state"],
            _ => []
        };
        if (targets.Length == 0) { yield return (name, value, false, name == "all"); yield break; }
        var values = Regex.Split(value.Trim(), @"\s+");
        var keyword = value.Trim() is "inherit" or "initial" or "unset";
        var simple = targets.Length == 4 && (name is "margin" or "padding" or "border-width" or "border-radius") && values.Length is >= 1 and <= 4 && values.All(v => SimpleLength.IsMatch(v));
        for (var i = 0; i < targets.Length; i++)
        {
            var at = values.Length switch { 1 => 0, 2 => i % 2, 3 => i == 3 ? 1 : i, _ => i };
            yield return (targets[i], keyword ? value.Trim() : simple ? values[at] : value, true, !keyword && !simple);
        }
    }

    /// <summary>Applies a precise declaration edit only against the inspected source revision.</summary>
    public static void Edit(SourceDocument document, CascadeDeclaration candidate, string value)
    {
        if (!ThemeTokenGraph.PathComparer.Equals(document.Path, candidate.Source.Path) || document.Text != candidate.Source.Text)
            throw new InvalidOperationException("Source changed since inspection; refresh the preview and inspect again.");
        document.EnsureUnchangedOnDisk();
        new Stylesheet(document).Set(candidate.Declaration, value);
    }
}
