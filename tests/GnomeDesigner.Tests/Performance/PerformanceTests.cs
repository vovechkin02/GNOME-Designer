using System.Text;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Regression cases for the optimized paths; no machine-dependent timing thresholds.</summary>
internal static class PerformanceTests
{
    public static void CompactHistory()
    {
        var original = new string('x', 100_000) + "😀";
        var source = new SourceDocument("large.ui", original);
        var snapshots = new List<string> { original };
        var random = new Random(249);
        for (var i = 0; i < 80; i++)
        {
            var previous = source.Text;
            var offset = random.Next(1, previous.Length - 2);
            var length = random.Next(0, 3);
            var next = previous.Remove(offset, length).Insert(offset, i % 3 == 0 ? "é" : i.ToString());
            if (next == previous) continue;
            source.Change(next);
            snapshots.Add(next);
        }
        Require(source.HistoryCharacters < 400, "Small edits retained full source snapshots.");
        for (var i = snapshots.Count - 2; i >= 0; i--)
        {
            source.Undo();
            Require(source.Text == snapshots[i], "Undo changed exact text.");
        }
        Require(!source.CanUndo && !source.IsDirty, "Undo did not restore the saved source.");
        for (var i = 1; i < snapshots.Count; i++)
        {
            source.Redo();
            Require(source.Text == snapshots[i], "Redo changed exact text.");
        }
        Require(!source.CanRedo, "Unexpected redo state.");
        source.Undo();
        source.Change("completely replaced\r\n");
        Require(!source.CanRedo, "Abandoned redo branch was retained.");
        source.Undo();
        Require(source.Text == snapshots[^2], "Whole-document undo failed.");
    }

    public static void SourceFingerprint()
    {
        var folder = Directory.CreateTempSubdirectory("designer-fingerprint-");
        try
        {
            var path = Path.Combine(folder.FullName, "source.ui");
            var encoding = new UnicodeEncoding(false, true, true);
            File.WriteAllText(path, new string('a', 80_000), encoding);
            var document = SourceDocument.Open(path);
            var original = document.DiskFingerprint;
            Require(ReferenceEquals(original, document.DiskFingerprint), "Fingerprint was recomputed.");
            document.EnsureUnchangedOnDisk();
            var time = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, new string('a', 79_999) + "b", encoding);
            File.SetLastWriteTimeUtc(path, time);
            try
            {
                document.EnsureUnchangedOnDisk();
                throw new Exception("Same-size external modification was missed.");
            }
            catch (IOException) { }
            document.Reload();
            Require(document.DiskFingerprint != original, "Reload left the previous fingerprint.");
            var loaded = document.DiskFingerprint;
            document.Change("new 😀\r\n");
            document.Save();
            Require(document.DiskFingerprint != loaded && File.ReadAllText(path) == document.Text, "Save left stale metadata.");
            Require(File.ReadAllBytes(path).AsSpan().StartsWith(encoding.GetPreamble()), "Source encoding or BOM changed.");
            File.Delete(path);
            try { document.EnsureUnchangedOnDisk(); throw new Exception("Deleted source was missed."); }
            catch (IOException) { }
        }
        finally { folder.Delete(true); }
    }

    public static void IndexedWidgets()
    {
        var source = new SourceDocument("layout.ui", "<interface><object class='GtkBox' id='box'><child><object class='GtkButton' id='first'/></child><child><object class='GtkButton' id='second'/></child></object></interface>");
        var document = new UiDocument(source);
        var old = document.Objects;
        var box = old[0];
        var first = old[1];
        var second = old[2];
        Require(ReferenceEquals(old, document.Objects) && document.KeyOf(second) == "n2", "Stable XML index was rebuilt.");
        first.Parent!.Remove();
        Require(document.KeyOf(first) == "n-1" && document.KeyOf(second) == "n1", "Removal did not invalidate the index.");
        first.Remove();
        box.AddFirst(new XElement("child", first));
        Require(document.KeyOf(first) == "n1" && document.FindKey("n2") == second, "Insertion did not invalidate the index.");
        document.Set(second, "label", "Updated");
        Require(new UiDocument(source).Objects.Count == 3 && source.Text.Contains("Updated"), "Indexed edit did not persist.");
        source.Undo();
        Require(!source.Text.Contains("Updated"), "Indexed edit did not undo.");
    }

    public static void StylesheetCache()
    {
        var source = new SourceDocument("theme.css", "button { color: red; }");
        var sheet = new Stylesheet(source);
        var old = sheet.Rules;
        Require(ReferenceEquals(old, sheet.Rules), "Repeated CSS rule access reparsed the document.");
        sheet.Set(old[0].Declarations[0], "blue");
        Require(sheet.Rules[0].Declarations[0].Value == "blue", "Cached rules survived a source edit.");
        source.Undo();
        Require(sheet.Rules[0].Declarations[0].Value == "red", "Cached rules survived undo.");
    }

    public static void ProviderCache()
    {
        var path = Path.GetFullPath("theme.css");
        var child = Path.GetFullPath("shared.css");
        var entry = "@import 'shared.css'; button { color: red; }";
        var text = "button { color: blue; }";
        var cache = new CssParseCache();
        var reads = 0;
        string Import(string file)
        {
            Require(SourcePaths.Comparer.Equals(file, child), "Unexpected import.");
            reads++;
            return text;
        }
        var first = new CssSourceIndex([new(path, entry, 600)], Import, cache);
        var second = new CssSourceIndex([new(path, entry, 800)], Import, cache);
        Require(cache.Hits == 2 && reads == 2, "Syntax was not reused or the import was not refreshed.");
        Require(first.Rules[0].Provider.Priority == 600 && second.Rules[0].Provider.Priority == 800, "Cached provider metadata was stale.");
        text = "button { color: green; }";
        var third = new CssSourceIndex([new(path, entry, 800)], Import, cache);
        Require(third.Rules[0].Rule.Declarations[0].Value == "green" && reads == 3, "Changed import was cached incorrectly.");
        Require(ReferenceEquals(third.Selector("button"), third.Selector("button")), "Repeated selector parsing was not reused.");
        for (var i = 0; i < 40; i++) _ = new CssSourceIndex([new($"{i}.css", "button {color: red;}")], cache: cache);
        Require(cache.Count <= 32, "CSS cache grew without a bound.");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try { _ = new CssSourceIndex([new(path, entry)], Import, cache, canceled.Token); throw new Exception("Canceled index was created."); }
        catch (OperationCanceledException) { }
    }

    public static void ResourceMatcher()
    {
        var uris = new[] { "/b", "/a", "/a/long", "/a", "/", "/weird'quote", "/xml>thing" };
        var index = new ResourceReferenceIndex(uris);
        var random = new Random(25);
        var snippets = new[] { "'/a'", "\"/a/long\"", ">/b<", "'/a/longer'", " '/weird'quote' ", ">/xml>thing<", "resource:///a", "\"/b\"/a", "'/'", ">/a<" };
        for (var i = 0; i < 50; i++)
        {
            var text = string.Concat(Enumerable.Range(0, 100).Select(_ => snippets[random.Next(snippets.Length)]));
            var expected = uris.Where(uri => uri.Length > 1 && (text.Contains("\"" + uri + "\"", StringComparison.Ordinal) || text.Contains("'" + uri + "'", StringComparison.Ordinal) || text.Contains(">" + uri + "<", StringComparison.Ordinal))).Distinct();
            Require(index.Match(text).SequenceEqual(expected), "Indexed reference matching changed source semantics or ordering.");
        }
    }

    public static void TemplateCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try { _ = PreviewTemplates.Discover([], [], null, false, cancellation: cancellation.Token); throw new Exception("Canceled discovery was accepted."); }
        catch (OperationCanceledException) { }
    }

    public static void CancelActiveRenderer() => CancelActiveRendererAsync().GetAwaiter().GetResult();

    private static async Task CancelActiveRendererAsync()
    {
        var connection = new BlockingConnection();
        var session = new JsonLineRendererSession(() => connection);
        var active = session.RequestAsync<Reply>(new { method = "render" });
        await connection.Reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queued = session.RequestAsync<Reply>(new { method = "capture" });
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        foreach (var request in new[] { active, queued })
        {
            try { _ = await request; throw new Exception("Disposed renderer accepted an outstanding request."); }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }
        Require(connection.HasExited, "Disposal did not close an active connection.");
    }

    private sealed record Reply(string Name);

    private sealed class BlockingReader : TextReader
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            Started.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        }
    }

    private sealed class BlockingConnection : IRendererConnection
    {
        public BlockingReader Reader { get; } = new();
        public bool HasExited { get; private set; }
        public TextReader Output => Reader;
        public TextWriter Input { get; } = new StringWriter();
        public void Dispose() { HasExited = true; Input.Dispose(); Reader.Dispose(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
