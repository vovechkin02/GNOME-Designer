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
    private static readonly HashSet<string> BorderStyles = new(StringComparer.Ordinal) { "none", "hidden", "solid", "dotted", "dashed", "double", "groove", "ridge", "inset", "outset" };
    private static readonly Regex Importance = new(@"!\s*important\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static CascadeResult Resolve(CssSourceIndex index, IReadOnlyList<CssNode> ancestry, int gtkVersion, int gtkMinor = 18)
    {
        var warnings = new HashSet<string>(index.Warnings, StringComparer.Ordinal);
        var candidates = new List<CascadeDeclaration>();
        var expansions = new Dictionary<Declaration, (string Property, string Value, bool Shorthand, bool Uncertain)[]>();
        foreach (var source in index.Rules)
        {
            foreach (var selector in SplitSelectors(source.Rule.Selector))
            {
                var parsed = index.Selector(selector);
                if (parsed == null)
                {
                    warnings.Add($"Unsupported selector: {selector} ({source.Path})");
                    continue;
                }
                for (var depth = 0; depth < ancestry.Count; depth++)
                {
                    var match = parsed.Match(ancestry, depth, gtkVersion);
                    if (match == CssMatch.No) continue;
                    foreach (var declaration in source.Rule.Declarations)
                    {
                        var important = Importance.IsMatch(declaration.Value);
                        if (important) warnings.Add($"!important is not modeled as browser CSS precedence: {source.Path}");
                        if ((gtkVersion == 3 || gtkMinor < 16) && declaration.Name.StartsWith("--", StringComparison.Ordinal)) warnings.Add("This GTK version does not support CSS custom properties.");
                        if (!expansions.TryGetValue(declaration, out var expanded))
                            expansions.Add(declaration, expanded = Expand(declaration).ToArray());
                        foreach (var (property, value, shorthand, uncertain) in expanded)
                        {
                            candidates.Add(new(source, declaration, selector, parsed.Specificity, depth, property, value,
                                source.Conditional || match == CssMatch.Unknown || important || uncertain || (gtkVersion == 3 || gtkMinor < 16) && (property.StartsWith("--", StringComparison.Ordinal) || value.Contains("var(", StringComparison.Ordinal)), shorthand));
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
            "border" => [.. Sides.SelectMany(s => new[] { "border-" + s + "-width", "border-" + s + "-style", "border-" + s + "-color" }), "border-image-source", "border-image-slice", "border-image-width", "border-image-repeat"],
            "border-image" => ["border-image-source", "border-image-slice", "border-image-width", "border-image-repeat"],
            "text-decoration" => ["text-decoration-line", "text-decoration-style", "text-decoration-color"],
            "border-top" or "border-bottom" or "border-left" or "border-right" => [name + "-width", name + "-style", name + "-color"],
            "background" => ["background-color", "background-image", "background-repeat", "background-position", "background-size", "background-clip", "background-origin"],
            "font" => ["font-family", "font-size", "font-style", "font-weight", "font-variant", "font-stretch"],
            "outline" => ["outline-width", "outline-style", "outline-color"],
            "transition" => ["transition-property", "transition-duration", "transition-delay", "transition-timing-function"],
            "animation" => ["animation-name", "animation-duration", "animation-delay", "animation-timing-function", "animation-iteration-count", "animation-direction", "animation-fill-mode", "animation-play-state"],
            _ => []
        };
        if (targets.Length == 0) { yield return (name, value, false, name == "all"); yield break; }
        var values = CssValueSyntax.Split(value);
        var keyword = value.Trim() is "inherit" or "initial" or "unset";
        var expanded = keyword ? targets.Select(_ => value.Trim()).ToArray() : ExpandSupported(name, value, values, targets.Length);
        for (var i = 0; i < targets.Length; i++)
            yield return (targets[i], expanded == null ? value : expanded[i], true, expanded == null);
    }

    private static string[]? ExpandSupported(string name, string value, string[]? values, int count)
    {
        if (values == null || values.Length == 0) return null;
        bool Length(string v) => SimpleLength.IsMatch(v) && v is not ("inherit" or "initial" or "unset");
        if (name == "border-radius")
        {
            var axes = CssValueSyntax.Split(value, '/');
            if (axes == null || axes.Length is < 1 or > 2) return null;
            var horizontal = CssValueSyntax.Split(axes[0]);
            var vertical = axes.Length == 1 ? horizontal : CssValueSyntax.Split(axes[1]);
            if (horizontal == null || vertical == null || horizontal.Length is < 1 or > 4 || vertical.Length is < 1 or > 4 || !horizontal.All(Length) || !vertical.All(Length)) return null;
            var h = CssValueSyntax.Four(horizontal);
            var v = CssValueSyntax.Four(vertical);
            return h.Zip(v, (a, b) => a == b ? a : a + " " + b).ToArray();
        }
        if (values.Length <= 4 && (name switch
        {
            "margin" or "padding" or "border-width" => values.All(Length),
            "border-color" => values.All(CssValueSyntax.IsColor),
            "border-style" => values.All(BorderStyles.Contains),
            _ => false
        })) return CssValueSyntax.Four(values);
        if (name is "border" or "border-top" or "border-right" or "border-bottom" or "border-left" or "outline")
        {
            string? width = null, style = null, color = null;
            foreach (var token in values)
            {
                if (Length(token) && width == null) width = token;
                else if (BorderStyles.Contains(token) && style == null) style = token;
                else if (CssValueSyntax.IsColor(token) && color == null) color = token;
                else return null;
            }
            // Omitted longhands reset to their GTK initial values, not a guessed pixel value.
            var sides = Enumerable.Range(0, name == "border" ? 4 : 1).SelectMany(_ => new[] { width ?? "initial", style ?? "initial", color ?? "initial" });
            return name == "border" ? [.. sides, "initial", "initial", "initial", "initial"] : sides.ToArray();
        }
        if (name == "text-decoration")
        {
            string? line = null, style = null, color = null;
            foreach (var token in values)
            {
                if ((token is "none" or "underline" or "overline" or "line-through") && line == null) line = token;
                else if ((token is "solid" or "double" or "dotted" or "dashed" or "wavy") && style == null) style = token;
                else if (CssValueSyntax.IsColor(token) && color == null) color = token;
                else return null;
            }
            return [line ?? "initial", style ?? "initial", color ?? "initial"];
        }
        if (name == "transition")
        {
            var groups = CssValueSyntax.Split(value, ',');
            if (groups == null || groups.Length == 0) return null;
            var properties = new List<string>(); var durations = new List<string>();
            var delays = new List<string>(); var timing = new List<string>();
            foreach (var group in groups)
            {
                var tokens = CssValueSyntax.Split(group);
                if (tokens == null || tokens.Length == 0) return null;
                string? property = null, duration = null, delay = null, curve = null;
                foreach (var token in tokens)
                {
                    if (Regex.IsMatch(token, @"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:ms|s)\z"))
                    {
                        if (duration == null && !token.StartsWith('-')) duration = token;
                        else if (duration != null && delay == null) delay = token;
                        else return null;
                    }
                    else if ((token is "linear" or "ease" or "ease-in" or "ease-out" or "ease-in-out" or "step-start" or "step-end") || Regex.IsMatch(token, @"\A(?:cubic-bezier|steps)\(.+\)\z"))
                    {
                        if (curve != null) return null;
                        curve = token;
                    }
                    else if (Regex.IsMatch(token, @"\A[A-Za-z_][\w-]*\z") && property == null && token is not ("initial" or "inherit" or "unset")) property = token;
                    else return null;
                }
                properties.Add(property ?? "all"); durations.Add(duration ?? "0s"); delays.Add(delay ?? "0s"); timing.Add(curve ?? "ease");
            }
            return new[] { properties, durations, delays, timing }.Select(list => string.Join(", ", list)).ToArray();
        }
        if (name == "background" && values.Length == 1 && CssValueSyntax.IsColor(values[0]))
            return [values[0], .. Enumerable.Repeat("initial", count - 1)];
        return null;
    }

    /// <summary>Applies a precise declaration edit only against the inspected source revision.</summary>
    public static void Edit(SourceDocument document, CascadeDeclaration candidate, string value)
    {
        if (!SourcePaths.Comparer.Equals(document.Path, candidate.Source.Path) || document.Text != candidate.Source.Text)
            throw new InvalidOperationException("Source changed since inspection; refresh the preview and inspect again.");
        document.EnsureUnchangedOnDisk();
        new Stylesheet(document).Set(candidate.Declaration, value);
    }
}
