using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Indexes explicit source files; variant resolution is a candidate set, not a CSS cascade.</summary>
public sealed class ThemeTokenGraph
{
    public static StringComparer PathComparer { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, ThemeTokenFile> files;
    private readonly ThemeTokenScanner[] scanners;
    private readonly ILookup<ThemeTokenKey, ThemeTokenOccurrence> byKey;
    private readonly ILookup<ThemeTokenKey, ThemeTokenOccurrence> byOwner;
    public IReadOnlyList<ThemeTokenFile> Files => files.Values.ToArray();
    public IReadOnlyList<ThemeTokenOccurrence> Occurrences { get; }
    public IReadOnlyList<ThemeImport> Imports { get; }
    public IReadOnlyList<ThemeTokenDiagnostic> Diagnostics { get; }
    public IReadOnlyList<ThemeTokenKey> Keys => byKey.Select(g => g.Key).OrderBy(k => k.Kind).ThenBy(k => k.Name, StringComparer.Ordinal).ToArray();

    public ThemeTokenGraph(IEnumerable<ThemeTokenFile> sources)
    {
        files = sources.ToDictionary(s => s.Path, PathComparer);
        scanners = files.Values.Select(s => new ThemeTokenScanner(s)).ToArray();
        Occurrences = scanners.SelectMany(s => s.Occurrences).ToArray();
        byKey = Occurrences.ToLookup(o => o.Key);
        byOwner = Occurrences.Where(o => o.Owner != null).ToLookup(o => o.Owner!);
        Imports = scanners.SelectMany(s => s.Imports).Select(i => i with { ResolvedPath = ResolveImport(i) }).ToArray();
        Diagnostics = scanners.SelectMany(s => s.Diagnostics).Concat(Imports.Where(i => i.ResolvedPath == null).Select(i => new ThemeTokenDiagnostic(i.Path, i.Line, "Import outside indexed scope or ambiguous: " + i.Target))).ToArray();
    }

    public ThemeVariant VariantOf(string path) => files[path].Variant;
    public bool Included(string path, ThemeVariant variant) => VariantOf(path) == ThemeVariant.Shared || VariantOf(path) == variant;
    public IReadOnlyList<ThemeTokenOccurrence> Find(ThemeTokenKey key) => byKey[key].ToArray();
    public IReadOnlyList<ThemeTokenOccurrence> Definitions(ThemeTokenKey key, ThemeVariant variant) => byKey[key].Where(o => o.IsDefinition && Included(o.Path, variant)).ToArray();
    public IReadOnlyList<ThemeTokenKey> Dependencies(ThemeTokenKey key, ThemeVariant variant) => byOwner[key].Where(o => Included(o.Path, variant)).Select(o => o.Key).Distinct().ToArray();
    public IReadOnlyList<ThemeTokenKey> Dependents(ThemeTokenKey key, ThemeVariant variant) => byKey[key].Where(o => o.Owner != null && Included(o.Path, variant)).Select(o => o.Owner!).Distinct().ToArray();

    /// <summary>Finds transitive dependencies without looping on cyclic aliases.</summary>
    public IReadOnlyList<ThemeTokenKey> Reachable(ThemeTokenKey key, ThemeVariant variant, bool reverse = false)
    {
        var seen = new HashSet<ThemeTokenKey> { key };
        var queue = new Queue<ThemeTokenKey>();
        queue.Enqueue(key);
        while (queue.TryDequeue(out var next))
            foreach (var child in reverse ? Dependents(next, variant) : Dependencies(next, variant))
                if (seen.Add(child)) queue.Enqueue(child);
        seen.Remove(key);
        return seen.OrderBy(k => k.Kind).ThenBy(k => k.Name, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Reports potential cycles, unresolved references and variant gaps without assuming selector precedence.</summary>
    public IReadOnlyList<ThemeTokenDiagnostic> Analyze(ThemeVariant variant)
    {
        var result = new List<ThemeTokenDiagnostic>();
        foreach (var group in byKey)
        {
            var definitions = Definitions(group.Key, variant);
            var references = group.Where(o => !o.IsDefinition && Included(o.Path, variant)).ToArray();
            if (definitions.Count == 0)
                foreach (var reference in references)
                    result.Add(new(reference.Path, reference.Line, $"{variant}: {reference.Key} has no indexed definition" + (reference.HasFallback ? " (fallback present)." : ".")));
            if (definitions.Count > 1)
                result.Add(new(definitions[0].Path, definitions[0].Line, $"{variant}: {group.Key} has {definitions.Count} candidate definitions; scope/cascade determines the actual value."));
            if (definitions.Count > 0 && HasCycle(group.Key, variant))
                result.Add(new(definitions[0].Path, definitions[0].Line, $"{variant}: potential dependency cycle involving {group.Key}."));
        }
        return result;
    }

    public bool HasCycle(ThemeTokenKey key, ThemeVariant variant)
    {
        var seen = new HashSet<ThemeTokenKey>();
        var queue = new Queue<ThemeTokenKey>(Dependencies(key, variant));
        while (queue.TryDequeue(out var next))
        {
            if (next == key) return true;
            if (seen.Add(next)) foreach (var child in Dependencies(next, variant)) queue.Enqueue(child);
        }
        return false;
    }

    private string? ResolveImport(ThemeImport import)
    {
        if (!Path.IsPathRooted(import.Path) || Path.IsPathRooted(import.Target) || import.Target.Contains(':') || import.Target.Contains('?') || import.Target.Contains('#') || import.Target.Contains('\\')) return null;
        try
        {
            var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(import.Path)!, import.Target));
            var candidates = new List<string> { target };
            if (Path.GetExtension(import.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase))
            {
                var directory = Path.GetDirectoryName(target)!;
                var name = Path.GetFileName(target);
                candidates.Add(Path.Combine(directory, "_" + name));
                if (Path.GetExtension(target).Length == 0)
                {
                    candidates.Add(target + ".scss");
                    candidates.Add(Path.Combine(directory, "_" + name + ".scss"));
                    candidates.Add(Path.Combine(target, "index.scss"));
                    candidates.Add(Path.Combine(target, "_index.scss"));
                }
            }
            var matches = candidates.Distinct(PathComparer).Where(files.ContainsKey).ToArray();
            return matches.Length == 1 ? files[matches[0]].Path : null;
        }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    /// <summary>Plans a whole-scope rename of exact definitions and lexical references.</summary>
    public IReadOnlyList<ThemeTokenChange> Rename(ThemeTokenKey key, string newName)
    {
        var replacement = new ThemeTokenKey(key.Kind, newName);
        if (!ValidName(replacement)) throw new ArgumentException("Use a valid unescaped ASCII token name in the same namespace (include -- or $ as applicable).");
        if (key == replacement) return [];
        if (!byKey[key].Any(o => o.IsDefinition)) throw new InvalidOperationException("A token must have an indexed definition before renaming.");
        if (byKey.Contains(replacement)) throw new InvalidOperationException("The replacement name already exists as a definition or reference.");
        if (key.Kind == ThemeTokenKind.SassVariable && Keys.Any(k => k.Kind == key.Kind && k != key && (Canonical(k.Name) == Canonical(key.Name) || Canonical(k.Name) == Canonical(newName))))
            throw new InvalidOperationException("Sass treats hyphens and underscores as equivalent; manual refactoring is required.");
        if (key.Kind == ThemeTokenKind.SassVariable && new[] { ThemeVariant.Light, ThemeVariant.Dark }.Any(v => Definitions(key, v).Count > 1))
            throw new InvalidOperationException("Multiple Sass assignments in a variant require manual refactoring.");
        if (scanners.Any(s => s.UnsafeRename || s.HasUnclassifiedReference(key) || s.HasUnclassifiedReference(replacement)))
            throw new InvalidOperationException("The indexed scope contains unsupported syntax or an unclassified token spelling. Review diagnostics/source or narrow the scope before renaming.");
        if (Imports.Any(i => i.ResolvedPath == null)) throw new InvalidOperationException("Resolve all imports in the indexed scope before renaming.");
        return Plan(byKey[key].Select(o => (o.Path, o.Start, o.Length, newName)));
    }

    private static string Canonical(string name) => name.Replace('_', '-');
    public static bool ValidName(ThemeTokenKey key) => Regex.IsMatch(key.Name, key.Kind switch
    {
        ThemeTokenKind.GtkColor => @"\A[A-Za-z_][A-Za-z0-9_-]*\z",
        ThemeTokenKind.CustomProperty => @"\A--[A-Za-z0-9_-]+\z",
        _ => @"\A\$[A-Za-z_][A-Za-z0-9_-]*\z"
    }, RegexOptions.CultureInvariant);

    /// <summary>Edits explicitly selected definitions, preserving unrelated declarations and source.</summary>
    public IReadOnlyList<ThemeTokenChange> SetValues(IEnumerable<ThemeTokenOccurrence> definitions, string value)
    {
        ValidateValue(value);
        var targets = definitions.Distinct().ToArray();
        if (targets.Length == 0 || targets.Any(o => !o.IsDefinition || !Occurrences.Contains(o))) throw new InvalidOperationException("Select current indexed definitions.");
        if (targets.Any(o => o.Value.Contains("/*", StringComparison.Ordinal) || Regex.IsMatch(o.Value, @"!\s*important\b", RegexOptions.IgnoreCase) ||
            (o.Key.Kind == ThemeTokenKind.SassVariable && (o.Value.Contains("//", StringComparison.Ordinal) || Regex.IsMatch(o.Value, @"!(default|global)\b")))))
            throw new InvalidOperationException("Use the source editor for values containing comments, priority markers or Sass assignment modifiers.");
        return Plan(targets.Select(o => (o.Path, o.ValueStart, o.ValueLength, value)));
    }

    public IReadOnlyList<ThemeTokenChange> Alias(ThemeTokenOccurrence definition, ThemeTokenKey target)
    {
        if (definition.Key.Kind != target.Kind || definition.Key == target || !byKey[target].Any(o => o.IsDefinition)) throw new InvalidOperationException("Choose a different defined token of the same kind.");
        var variants = definition.IsDefinition && VariantOf(definition.Path) == ThemeVariant.Shared ? new[] { ThemeVariant.Light, ThemeVariant.Dark } : new[] { VariantOf(definition.Path) };
        foreach (var variant in variants)
            if (Definitions(target, variant).Count == 0 || Reachable(target, variant).Contains(definition.Key) || HasCycle(target, variant)) throw new InvalidOperationException($"Alias is missing or cyclic in {variant}.");
        return SetValues([definition], target.Kind == ThemeTokenKind.CustomProperty ? $"var({target.Name})" : target.ToString());
    }

    public IReadOnlyList<ThemeTokenChange> Add(string path, ThemeTokenKey key, string value)
    {
        if (!ValidName(key)) throw new ArgumentException("Invalid token name.");
        ValidateValue(value);
        var file = files[path];
        if (scanners.Any(s => s.UnsafeRename && s.Diagnostics.Any(d => PathComparer.Equals(d.Path, path)))) throw new InvalidOperationException("Resolve unsupported syntax in this source before inserting a token.");
        if (key.Kind == ThemeTokenKind.SassVariable && !Path.GetExtension(path).Equals(".scss", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Sass variables require an SCSS file.");
        if (byKey[key].Any(o => o.IsDefinition && (VariantOf(o.Path) == ThemeVariant.Shared || file.Variant == ThemeVariant.Shared || VariantOf(o.Path) == file.Variant))) throw new InvalidOperationException("A definition already exists in the selected variant scope.");
        var newline = file.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var declaration = key.Kind switch
        {
            ThemeTokenKind.GtkColor => $"@define-color {key.Name} {value};",
            ThemeTokenKind.CustomProperty => $":root {{ {key.Name}: {value}; }}",
            _ => $"{key.Name}: {value};"
        };
        // Sass variables must be defined before their users; insert only in files without directives requiring first position.
        if (key.Kind == ThemeTokenKind.SassVariable)
        {
            if (Regex.IsMatch(file.Text, @"@(use|forward|charset)\b")) throw new InvalidOperationException("Use the source editor to add a Sass variable after module directives.");
            return [new(path, file.Text, declaration + newline + file.Text)];
        }
        return [new(path, file.Text, file.Text + newline + declaration + newline)];
    }

    private static void ValidateValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny([';', '{', '}', '\r', '\n']) >= 0 || value.Contains("/*", StringComparison.Ordinal) || value.Contains("*/", StringComparison.Ordinal) || value.Contains("//", StringComparison.Ordinal) || value.Contains('\\') || value.Contains('"') || value.Contains('\''))
            throw new ArgumentException("Use a single simple CSS value or expression; complex values belong in the source editor.");
        var depth = 0;
        foreach (var c in value)
        {
            if (c == '(') depth++;
            if (c == ')' && --depth < 0) throw new ArgumentException("Unbalanced value expression.");
        }
        if (depth != 0) throw new ArgumentException("Unbalanced value expression.");
    }

    private IReadOnlyList<ThemeTokenChange> Plan(IEnumerable<(string Path, int Start, int Length, string Value)> edits)
    {
        var changes = new List<ThemeTokenChange>();
        foreach (var group in edits.GroupBy(e => e.Path, PathComparer))
        {
            var before = files[group.Key].Text;
            var after = before;
            var boundary = before.Length;
            foreach (var edit in group.OrderByDescending(e => e.Start))
            {
                if (edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > boundary) throw new InvalidOperationException("Overlapping or invalid token edits.");
                after = after.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Value);
                boundary = edit.Start;
            }
            if (before != after) changes.Add(new(group.Key, before, after));
        }
        return changes;
    }
}
