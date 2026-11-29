using System.Diagnostics;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Opt-in Release-mode workloads; compare legacy algorithms with optimized core paths.</summary>
internal static class PerformanceBenchmarks
{
    public static int Run()
    {
        Console.WriteLine("GNOME-Designer core performance (elapsed milliseconds; current-thread allocated bytes)");
        Console.WriteLine("Diagnostic only: no machine-dependent pass/fail thresholds.");
        var xml = "<interface><object class='GtkBox'>" + string.Concat(Enumerable.Range(0, 1500)
            .Select(i => $"<child><object class='GtkButton' id='button{i}'/></child>")) + "</object></interface>";
        var tree = UiDocument.Parse(xml);
        var nodes = tree.Descendants().Where(UiDocument.IsObject).ToArray();
        var indexed = new UiDocument(new SourceDocument("large.ui", xml));
        Compare("Widget key lookup (1501 objects)",
            () => nodes.Sum(node => tree.Descendants().Where(UiDocument.IsObject).ToList().IndexOf(node)),
            () => indexed.Objects.Sum(node => int.Parse(indexed.KeyOf(node).AsSpan(1))));

        var uris = Enumerable.Range(0, 2000).Select(i => $"/com/majoris/icons/icon-{i}.svg").ToArray();
        var source = string.Concat(Enumerable.Range(0, 2000).Select(i => $"<property name='resource'>{uris[i % 200]}</property>\n"));
        var matcher = new ResourceReferenceIndex(uris);
        Compare("Resource references (2000 URIs)",
            () => uris.Count(uri => source.Contains("\"" + uri + "\"", StringComparison.Ordinal) || source.Contains("'" + uri + "'", StringComparison.Ordinal) || source.Contains(">" + uri + "<", StringComparison.Ordinal)),
            () => matcher.Match(source).Count());

        var css = string.Concat(Enumerable.Range(0, 500).Select(i => $"button.variant-{i} {{color: #6366f1; padding: 4px 8px;}}\n"));
        CssProviderSource[] providers = [new("theme.css", css)];
        var cache = new CssParseCache();
        Compare("CSS index (500 rules, 12 generations)",
            () => Enumerable.Range(0, 12).Sum(_ => new CssSourceIndex(providers).Rules.Count),
            () => Enumerable.Range(0, 12).Sum(_ => new CssSourceIndex(providers, cache: cache).Rules.Count));

        var document = new SourceDocument("large.ui", new string('x', 250_000));
        long fullSnapshotCharacters = 0;
        for (var i = 0; i < 100; i++)
        {
            fullSnapshotCharacters += document.Text.Length;
            document.Change(document.Text.Insert(1000 + i, "a"));
        }
        Console.WriteLine($"Undo retained text payload: legacy {fullSnapshotCharacters:N0} chars; delta {document.HistoryCharacters:N0} chars (excludes object overhead and live source).");
        return 0;
    }

    private static void Compare(string name, Func<int> baseline, Func<int> optimized)
    {
        // Warm the JIT and caches outside the measured interval.
        if (baseline() != optimized()) throw new InvalidOperationException(name + ": mismatched results.");
        var before = Measure(baseline);
        var after = Measure(optimized);
        if (before.Result != after.Result) throw new InvalidOperationException(name + ": mismatched results.");
        Console.WriteLine($"{name}: legacy {before.Milliseconds:F2} ms / {before.Bytes:N0} B; optimized {after.Milliseconds:F2} ms / {after.Bytes:N0} B.");
    }

    private static (int Result, double Milliseconds, long Bytes) Measure(Func<int> action)
    {
        var allocation = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var result = action();
        return (result, Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocation);
    }
}
