namespace GnomeDesigner.Core;

/// <summary>Bounded, exact-content cache for reusable CSS syntax, never provider order or import results.</summary>
public sealed class CssParseCache
{
    private const int CharacterLimit = 2_000_000;
    private const int EntryLimit = 32;
    private readonly Dictionary<string, ParsedSheet> entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> recent = new();
    private int characters;
    internal int Hits { get; private set; }
    internal int Count => entries.Count;

    internal ParsedSheet Parse(string path, string text)
    {
        // A cache instance belongs to one render coordinator. Lock to support isolated background work.
        lock (entries)
        {
            if (entries.TryGetValue(path, out var existing) && existing.Text == text)
            {
                RemoveRecent(path);
                recent.AddLast(path);
                Hits++;
                return existing;
            }
            var sheet = new Stylesheet(new SourceDocument(path, text));
            var parsed = new ParsedSheet(text, sheet.Rules.ToArray(), sheet.TopLevelImports.ToArray(),
                new ThemeTokenScanner(new ThemeTokenFile(path, text)).Occurrences.ToArray());
            Remove(path);
            if (text.Length > CharacterLimit) return parsed;
            while (entries.Count >= EntryLimit || characters + text.Length > CharacterLimit)
                Remove(recent.First!.Value);
            entries.Add(path, parsed);
            recent.AddLast(path);
            characters += text.Length;
            return parsed;
        }
    }

    private void Remove(string path)
    {
        if (!entries.Remove(path, out var existing)) return;
        characters -= existing.Text.Length;
        RemoveRecent(path);
    }

    private void RemoveRecent(string path)
    {
        recent.Remove(path);
    }

    internal sealed record ParsedSheet(string Text, StyleRule[] Rules, (int Offset, string Statement)[] Imports, ThemeTokenOccurrence[] Tokens);
}
