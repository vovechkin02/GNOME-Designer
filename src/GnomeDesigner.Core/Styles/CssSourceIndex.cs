using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record CssProviderSource(string Path, string Text, int Priority = 800, string? SourcePath = null,
    IReadOnlyDictionary<string, string>? Drafts = null, string? SassRoot = null, bool NativeBase = false);
public sealed record CssLocation(string Path, int Line, int Column, int Offset, int Length);
public sealed record CssSourceRule(CssProviderSource Provider, int ProviderOrder, string Path, string Text, StyleRule Rule, int Order, string ImportChain, bool Conditional);

public sealed record CssNamedColor(CssProviderSource Provider, int ProviderOrder, ThemeTokenOccurrence Definition, int Order);

/// <summary>Captures the loaded entry sheets and local imports in provider/source order.</summary>
public sealed class CssSourceIndex
{
    private static readonly Regex Import = new("^@import\\s+(?:url\\(\\s*(?:(?<q>['\"])(?<url>[^'\"]+)\\k<q>|(?<url>[^)\\s]+))\\s*\\)|(?<q>['\"])(?<url>[^'\"]+)\\k<q>)\\s*(?<tail>.*)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private readonly List<CssSourceRule> rules = [];
    private readonly List<string> warnings = [];
    private int visits;
    private readonly CssParseCache parseCache;
    private readonly CancellationToken cancellation;
    private readonly Dictionary<string, CssSelector?> selectors = new(StringComparer.Ordinal);
    private readonly List<CssNamedColor> namedColors = [];
    public IReadOnlyList<CssNamedColor> NamedColors => namedColors;
    private readonly HashSet<string> namedColorNames = new(StringComparer.Ordinal);
    public IReadOnlyList<string> NamedColorNames => namedColorNames.Order(StringComparer.Ordinal).ToArray();
    private readonly Dictionary<string, string> sources = new(SourcePaths.Comparer);
    public IReadOnlyList<CssSourceRule> Rules => rules;
    public IReadOnlyList<string> Warnings => warnings;
    public IReadOnlyDictionary<string, string> Sources => sources;

    public CssSourceIndex(IEnumerable<CssProviderSource> providers, Func<string, string>? readImport = null, CssParseCache? cache = null, CancellationToken cancellation = default)
    {
        this.cancellation = cancellation;
        parseCache = cache ?? new CssParseCache();
        cancellation.ThrowIfCancellationRequested();
        readImport ??= File.ReadAllText;
        var index = 0;
        foreach (var provider in providers)
        {
            var path = provider.SourcePath ?? provider.Path;
            if (provider.SassRoot != null)
            {
                warnings.Add("Compiled Sass provider has no exact CSS source mapping: " + path);
                index++;
                continue;
            }
            Visit(provider, index++, path, provider.Text, [], false, p => provider.Drafts?.GetValueOrDefault(p) ?? readImport(p));
        }
    }

    private void Visit(CssProviderSource provider, int index, string path, string text, string[] chain, bool conditional, Func<string, string> readImport)
    {
        cancellation.ThrowIfCancellationRequested();
        if (++visits > 4096 || chain.Length >= 32 || rules.Count >= 100000) { warnings.Add("Import/stylesheet inspection limit reached: " + path); return; }
        if (chain.Contains(path, SourcePaths.Comparer)) { warnings.Add("Cyclic import: " + string.Join(" → ", chain.Append(path))); return; }
        if (sources.TryGetValue(path, out var old) && old != text) warnings.Add("Different snapshots of the same path: " + path);
        else sources[path] = text;
        try
        {
            var sheet = parseCache.Parse(path, text);
            var tokens = sheet.Tokens;
            foreach (var token in tokens.Where(o => o.Key.Kind == ThemeTokenKind.GtkColor)) namedColorNames.Add(token.Key.Name);
            var definitions = tokens.Where(o => o.IsDefinition && o.Key.Kind == ThemeTokenKind.GtkColor && o.Context == "Top level");
            var items = sheet.Rules.Select(r => (Offset: r.Start, Rule: (StyleRule?)r, Import: (string?)null, Color: (ThemeTokenOccurrence?)null))
                .Concat(sheet.Imports.Select(i => (i.Offset, Rule: (StyleRule?)null, Import: (string?)i.Statement, Color: (ThemeTokenOccurrence?)null)))
                .Concat(definitions.Select(d => (Offset: d.Start, Rule: (StyleRule?)null, Import: (string?)null, Color: (ThemeTokenOccurrence?)d))).OrderBy(i => i.Offset);
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                if (item.Color is { } color)
                {
                    if (!conditional) namedColors.Add(new(provider, index, color, namedColors.Count));
                    continue;
                }
                if (item.Rule is { } rule)
                {
                    if (rule.Context?.Any(c => c.StartsWith("@keyframes", StringComparison.OrdinalIgnoreCase)) == true) continue;
                    rules.Add(new(provider, index, path, text, rule, rules.Count, string.Join(" → ", chain), conditional || (rule.Context?.Length ?? 0) > 0));
                    continue;
                }
                var match = Import.Match(item.Import ?? "");
                if (!match.Success) { warnings.Add($"Unsupported import at {path}:{Location(path, text, item.Offset, 0).Line}"); continue; }
                var target = match.Groups["url"].Value;
                try
                {
                    if (target.Contains('\\') || target.Contains('#') || target.Contains('?') || !Path.IsPathRooted(path) || OperatingSystem.IsWindows() && target.StartsWith('/')) throw new FormatException("Nonlocal or escaped import.");
                    if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && !uri.IsFile) throw new FormatException("Nonlocal import.");
                    var imported = uri?.IsFile == true ? uri.LocalPath : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, target));
                    if (OperatingSystem.IsWindows() && uri?.IsFile == true && !Path.IsPathFullyQualified(imported)) throw new FormatException("Unmapped file URI.");
                    if (!Path.GetExtension(imported).Equals(".css", StringComparison.OrdinalIgnoreCase)) throw new FormatException("Only CSS imports are indexed.");
                    // The renderer stages the same open-document import snapshots.
                    Visit(provider, index, imported, readImport(imported), [..chain, path], conditional || match.Groups["tail"].Value.Trim().Length > 0, readImport);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException)
                { warnings.Add($"Import {target} in {path}: {error.Message}"); }
            }
        }
        catch (FormatException error) { warnings.Add($"{path}: {error.Message}"); }
    }

    internal CssSelector? Selector(string selector)
    {
        lock (selectors)
        {
            if (!selectors.TryGetValue(selector, out var parsed))
            {
                parsed = CssSelector.Parse(selector);
                selectors.Add(selector, parsed);
            }
            return parsed;
        }
    }

    public static CssLocation Location(string path, string text, int offset, int length)
    {
        var line = 1; var column = 1;
        for (var i = 0; i < offset; i++) { if (text[i] == '\n') { line++; column = 1; } else column++; }
        return new(path, line, column, offset, length);
    }
}
