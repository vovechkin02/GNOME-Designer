using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record CssValueResult(string? Value, string Explanation);

/// <summary>Resolves simple source aliases at the declaring node; never claims native computation.</summary>
public sealed class CssValueResolver(CssSourceIndex index, CascadeResult cascade, int gtkVersion, int gtkMinor = 18)
{
    private readonly ILookup<string, CascadeDeclaration> declarations = cascade.Rows.Select(r => r.Candidate).ToLookup(c => c.Property, StringComparer.Ordinal);

    public CssValueResult Resolve(CascadeDeclaration candidate)
    {
        if (candidate.Uncertain) return new(null, "Uncertain declaration; no modeled resolution.");
        return ResolveValue(candidate.Value, candidate.Property, candidate.Depth, [], 0);
    }

    private CssValueResult ResolveValue(string expression, string property, int depth, HashSet<string> visiting, int steps)
    {
        if (steps >= 64) return new(null, "Resolution limit reached.");
        var value = expression.Trim();
        if (Regex.IsMatch(value, @"\A@[A-Za-z_][\w-]*\z"))
        {
            var name = value[1..];
            if (!visiting.Add("@" + name)) return new(null, "Cyclic named color: " + value);
            try
            {
                var definition = index.NamedColors.Where(c => c.Definition.Key.Name == name)
                    .OrderByDescending(c => c.Provider.Priority).ThenByDescending(c => c.ProviderOrder).ThenByDescending(c => c.Order).FirstOrDefault();
                if (definition == null) return new(null, "Named color outside indexed sources: " + value);
                var result = ResolveValue(definition.Definition.Value, property, depth, visiting, steps + 1);
                return result with { Explanation = $"{value} at {definition.Definition.Path}:{definition.Definition.Line} → {result.Explanation}" };
            }
            finally { visiting.Remove("@" + name); }
        }
        if (value.StartsWith("var(", StringComparison.Ordinal) && value.EndsWith(')'))
        {
            if (gtkVersion != 4 || gtkMinor < 16) return new(null, "Custom properties require GTK 4.16 or newer.");
            var parts = CssValueSyntax.Split(value[4..^1], ',');
            if (parts == null || parts.Length == 0 || !Regex.IsMatch(parts[0], @"\A--[\w-]+\z")) return new(null, "Unsupported var() expression.");
            var name = parts[0];
            var (definition, uncertain) = Find(name, depth);
            if (uncertain) return new(null, "Uncertain custom property precedence: " + name);
            if (definition == null)
            {
                if (parts.Length < 2) return new(null, "No indexed custom property: " + name);
                var fallback = ResolveValue(string.Join(",", parts.Skip(1)), property, depth, visiting, steps + 1);
                return fallback with { Explanation = $"Fallback for unindexed {name} (external providers may define it) → {fallback.Explanation}" };
            }
            var key = $"{definition.Depth}:{name}";
            if (!visiting.Add(key)) return new(null, "Cyclic custom property: " + name);
            try
            {
                if (definition.Value.Trim() == "initial")
                {
                    if (parts.Length < 2) return new(null, "Custom property resets to its invalid initial value.");
                    return ResolveValue(string.Join(",", parts.Skip(1)), property, depth, visiting, steps + 1);
                }
                // Inherited custom properties substitute variables at their own declaring node.
                var result = ResolveValue(definition.Value, name, definition.Depth, visiting, steps + 1);
                if (result.Value?.Equals("currentColor", StringComparison.OrdinalIgnoreCase) == true && !property.StartsWith("--", StringComparison.Ordinal))
                    result = ResolveValue(result.Value, property, depth, visiting, steps + 1);
                return result with { Explanation = $"{name} at {definition.Location.Path}:{definition.Location.Line} (depth {definition.Depth}) → {result.Explanation}" };
            }
            finally { visiting.Remove(key); }
        }
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase) && !property.StartsWith("--", StringComparison.Ordinal))
        {
            var (definition, uncertain) = Find("color", depth + (property == "color" ? 1 : 0));
            if (uncertain || definition == null) return new(null, "currentColor requires native or unindexed inherited color.");
            var key = $"{definition.Depth}:color";
            if (!visiting.Add(key)) return new(null, "Cyclic currentColor reference.");
            try
            {
                var result = ResolveValue(definition.Value, "color", definition.Depth, visiting, steps + 1);
                return result with { Explanation = $"currentColor at {definition.Location.Path}:{definition.Location.Line} → {result.Explanation}" };
            }
            finally { visiting.Remove(key); }
        }
        if (value.Contains('(') || value.Contains('@') || value.Contains('\\') || value is "initial" or "inherit" or "unset")
            return new(null, "Expression or reset requires native value evaluation.");
        if (value.Length == 0) return new(null, "Empty expression.");
        return new(value, "Source expression after supported alias substitution; units and grammar are not computed.");
    }

    private (CascadeDeclaration? Definition, bool Uncertain) Find(string name, int depth)
    {
        foreach (var level in declarations[name].Where(c => c.Depth >= depth).GroupBy(c => c.Depth).OrderBy(g => g.Key))
        {
            var ordered = level.OrderByDescending(c => c.Source.Provider.Priority).ThenByDescending(c => c.Source.ProviderOrder)
                .ThenByDescending(c => c.Specificity).ThenByDescending(c => c.Source.Order).ThenByDescending(c => c.Declaration.ValueStart).ToArray();
            if (ordered[0].Uncertain) return (null, true);
            var winner = ordered[0];
            if (winner.Value.Trim() is "inherit" or "unset") continue;
            return (winner, false);
        }
        return (null, false);
    }
}
