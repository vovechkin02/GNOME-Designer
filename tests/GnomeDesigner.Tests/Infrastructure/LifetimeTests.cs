using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Regression coverage for history retention, resource ownership and disposal boundaries.</summary>
internal static class LifetimeTests
{
    public static void HistoryRetention()
    {
        var history = new DocumentHistory(maxEntries: 3, maxCharacters: 100);
        var current = "";
        foreach (var character in "abcde")
        {
            var next = current + character;
            history.Record(current, next);
            current = next;
        }
        Require(history.WasTrimmed && history.RetainedCharacters == 3, "Oldest history was not evicted.");
        for (var i = 0; i < 3; i++) current = history.Undo(current)!;
        Require(current == "ab" && !history.CanUndo && history.CanRedo, "Eviction broke the remaining undo chain.");
        current = history.Redo(current)!;
        Require(current == "abc", "Redo did not restore the correct edit.");
        history.Record(current, current + "X");
        Require(!history.CanRedo && history.RetainedCharacters == 2, "Abandoned redo payload was retained.");
        history.Clear();
        Require(!history.WasTrimmed && history.RetainedCharacters == 0, "Reload did not reset history accounting.");
    }

    public static void OversizedHistoryBoundary()
    {
        var history = new DocumentHistory(10, 5);
        history.Record("a", "ab");
        history.Record("ab", "ab123456");
        Require(!history.CanUndo && !history.CanRedo && history.WasTrimmed && history.RetainedCharacters == 0, "Oversized edit left an invalid older undo chain.");
        history.Record("ab123456", "ab123456x");
        Require(history.Undo("ab123456x") == "ab123456", "History cannot restart after an oversized edit.");
        var budget = new DocumentHistory(100, 4);
        budget.Record("", "abc");
        budget.Record("abc", "abcde");
        Require(budget.RetainedCharacters == 2 && budget.Undo("abcde") == "abc" && !budget.CanUndo, "Character budget did not remove a complete oldest edit.");
    }

    public static void ResourceGenerationOwnership()
    {
        var root = Directory.CreateTempSubdirectory("designer-generations-");
        try
        {
            var unrelated = Directory.CreateDirectory(Path.Combine(root.FullName, "unrelated"));
            var cache = new ResourceGenerationCache(root.FullName);
            var old = cache.Create();
            cache.Publish(old);
            var failed = cache.Create();
            Require(cache.Collect(failed).Length == 0 && !Directory.Exists(failed) && Directory.Exists(old), "Failed compilation removed the active generation.");
            var next = cache.Create();
            cache.Publish(next);
            Require(cache.HasRetired && Directory.Exists(old), "Publishing deleted a generation before consumers released it.");
            Require(cache.Collect().Length == 0 && !Directory.Exists(old) && Directory.Exists(next), "Idle collection removed the wrong generation.");
            cache.RetireCurrent();
            Require(cache.Collect().Length == 0 && !Directory.Exists(next) && unrelated.Exists && !cache.HasRetired, "Cleanup escaped generation ownership.");
        }
        finally { root.Delete(true); }
    }

    public static void BoundedDiagnosticText()
    {
        Require(BoundedDiagnostics.LimitMessage(new string('x', 100_000)).Length < 8300, "Oversized diagnostic not limited.");
        var text = "old line\nnew line\n";
        Require(text[BoundedDiagnostics.TrimPrefix(text, 9)..] == "new line\n", "Complete-line trim failed.");
        var unicode = "a😀z";
        Require(unicode[BoundedDiagnostics.TrimPrefix(unicode, 2)..] == "z", "Trim split a surrogate pair.");
    }

    public static void ToolkitLayoutStrategies()
    {
        var node = new XElement("object");
        var wrapper = new XElement("child", node);
        var legacy = ChildLayoutStrategy.ForToolkit(true);
        var modern = ChildLayoutStrategy.ForToolkit(false);
        Require(legacy.Owner(node, wrapper) == wrapper && legacy.WrapperName == "packing" && legacy.GridNames[0] == "left-attach", "GTK3 layout ownership changed.");
        Require(modern.Owner(node, wrapper) == node && modern.WrapperName == "layout" && modern.GridNames[0] == "column", "GTK4 layout ownership changed.");
        foreach (var strategy in new[] { legacy, modern })
        {
            var values = new Dictionary<string, string>();
            strategy.WriteFixed((name, value) => values.Add(name, value), -14, 32);
            Require(strategy.ReadFixed(name => values.GetValueOrDefault(name), out var x, out var y) && x == -14 && y == 32, "Fixed coordinate round trip changed.");
        }
        Require(!modern.ReadFixed(_ => "rotate(30deg)", out _, out _), "Complex transforms became editable.");
    }

    public static void ConcurrentRendererShutdown() => ShutdownAsync().GetAwaiter().GetResult();

    private static async Task ShutdownAsync()
    {
        var connection = new BlockingConnection();
        var session = new JsonLineRendererSession(() => connection);
        var active = session.RequestAsync<Reply>(new { method = "render" });
        await connection.Reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queued = Enumerable.Range(0, 20).Select(_ => session.RequestAsync<Reply>(new { method = "capture" })).ToArray();
        var first = session.DisposeAsync().AsTask();
        var second = session.DisposeAsync().AsTask();
        Require(ReferenceEquals(first, second), "Disposal did not share a single shutdown task.");
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        foreach (var request in queued.Append(active))
        {
            try { _ = await request; throw new InvalidOperationException("Outstanding request unexpectedly succeeded."); }
            catch (OperationCanceledException) { }
        }
        Require(connection.Disposals == 1, "Connection was not released exactly once.");
    }

    public static void RendererCleanupFailure() => CleanupFailureAsync().GetAwaiter().GetResult();

    private static async Task CleanupFailureAsync()
    {
        var starts = 0;
        var session = new JsonLineRendererSession(() => { starts++; return new FailingConnection(); });
        try
        {
            await session.RequestAsync<Reply>(new { method = "render" });
            throw new InvalidOperationException("Broken connection was accepted.");
        }
        catch (IOException) { }
        try
        {
            await session.RequestAsync<Reply>(new { method = "capture" });
            throw new InvalidOperationException("Failed cleanup permitted a new worker.");
        }
        catch (IOException) { }
        try
        {
            await session.DisposeAsync();
            throw new InvalidOperationException("Shutdown concealed a cleanup failure.");
        }
        catch (IOException) { }
        Require(starts == 1, "Failed cleanup permitted a new worker.");
    }

    private sealed class FailingConnection : IRendererConnection
    {
        public bool HasExited => false;
        public TextReader Output { get; } = new StringReader("");
        public TextWriter Input { get; } = new StringWriter();
        public void Dispose()
        {
            Output.Dispose();
            Input.Dispose();
            throw new IOException("Simulated process shutdown failure.");
        }
    }

    private sealed record Reply(string Name);

    private sealed class BlockingReader : TextReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        }
    }

    private sealed class BlockingConnection : IRendererConnection
    {
        public BlockingReader Reader { get; } = new();
        public int Disposals { get; private set; }
        public bool HasExited => Disposals != 0;
        public TextReader Output => Reader;
        public TextWriter Input { get; } = new StringWriter();
        public void Dispose()
        {
            Disposals++;
            Input.Dispose();
            Reader.Dispose();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
