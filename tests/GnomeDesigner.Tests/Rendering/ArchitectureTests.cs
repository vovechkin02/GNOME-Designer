using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Exercises extracted infrastructure without launching Windows or WSL processes.</summary>
internal static class ArchitectureTests
{
    private sealed class Connection(string responses) : IRendererConnection
    {
        public bool HasExited { get; private set; }
        public TextReader Output { get; } = new StringReader(responses);
        public TextWriter Input { get; } = new StringWriter();

        public void Dispose()
        {
            HasExited = true;
            Output.Dispose();
            Input.Dispose();
        }
    }

    private sealed record Reply(string Name);

    public static void RendererEnvelope() => RendererEnvelopeAsync().GetAwaiter().GetResult();

    private static async Task RendererEnvelopeAsync()
    {
        var connection = new Connection("{\"result\":{\"name\":\"GTK\"}}\n{\"error\":\"invalid CSS\"}\n{\"result\":{\"name\":\"second\"}}\n");
        var starts = 0;
        await using var session = new JsonLineRendererSession(() => { starts++; return connection; });
        Require((await session.RequestAsync<Reply>(new { Method = "catalog" })).Name == "GTK", "Response DTO was not decoded.");
        try
        {
            await session.RequestAsync<Reply>(new { method = "render" });
            throw new Exception("Native error was ignored.");
        }
        catch (InvalidOperationException error) when (error.Message == "invalid CSS")
        {
        }
        Require((await session.RequestAsync<Reply>(new { method = "capture" })).Name == "second", "Native error poisoned transport.");
        Require(starts == 1 && !connection.HasExited, "Valid native errors restarted the session.");
        Require(connection.Input.ToString()!.Contains("{\"method\":\"catalog\"}"), "Request casing changed.");
    }

    public static void RendererRecovery() => RendererRecoveryAsync().GetAwaiter().GetResult();

    private static async Task RendererRecoveryAsync()
    {
        var malformed = new Connection("{\"unexpected\":true}\n");
        var eof = new Connection("");
        var healthy = new Connection("{\"result\":{\"name\":\"recovered\"}}\n");
        var connections = new Queue<Connection>([malformed, eof, healthy]);
        await using var session = new JsonLineRendererSession(() => connections.Dequeue());
        try
        {
            await session.RequestAsync<Reply>(new { method = "catalog" });
            throw new Exception("Malformed envelope accepted.");
        }
        catch (System.Text.Json.JsonException)
        {
        }
        Require(malformed.HasExited, "Malformed connection was retained.");
        try
        {
            await session.RequestAsync<Reply>(new { method = "catalog" });
            throw new Exception("EOF accepted.");
        }
        catch (IOException)
        {
        }
        Require(eof.HasExited, "EOF connection was retained.");
        Require((await session.RequestAsync<Reply>(new { method = "catalog" })).Name == "recovered", "Connection did not recover.");
    }

    public static void RendererDisposal() => RendererDisposalAsync().GetAwaiter().GetResult();

    private static async Task RendererDisposalAsync()
    {
        var starts = 0;
        var connection = new Connection("{\"result\":{\"name\":\"GTK\"}}\n");
        var session = new JsonLineRendererSession(() => { starts++; return connection; });
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            await session.RequestAsync<Reply>(new { method = "catalog" }, canceled.Token);
            throw new Exception("Cancellation was ignored.");
        }
        catch (OperationCanceledException)
        {
        }
        Require(starts == 0, "Canceled request started WSL.");
        await session.RequestAsync<Reply>(new { method = "catalog" });
        await session.DisposeAsync();
        await session.DisposeAsync();
        Require(connection.HasExited, "Disposal did not close connection.");
        try
        {
            await session.RequestAsync<Reply>(new { method = "capture" });
            throw new Exception("Disposed session accepted a new request.");
        }
        catch (ObjectDisposedException)
        {
        }
        Require(starts == 1, "Disposed session relaunched WSL.");
    }

    public static void WslArguments()
    {
        var path = "C:\\a b\\a&b.svg";
        var start = WslProcessFactory.Create("Debian Test", "bash", ["-c", "fixed", "name", path], redirectInput: true, utf8Input: true);
        Require(start.ArgumentList.SequenceEqual(new[] { "-d", "Debian Test", "--exec", "bash", "-c", "fixed", "name", path }), "Arguments were not passed independently.");
        Require(!start.UseShellExecute && start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError, "Invalid WSL stream settings.");
        Require(start.StandardInputEncoding?.GetPreamble().Length == 0, "Unexpected input BOM.");
    }

    public static void DocumentMementos()
    {
        var doc = new SourceDocument("example.ui", "a");
        var changes = 0;
        doc.Changed += (_, _) => changes++;
        doc.Change("a");
        doc.Change("b");
        doc.Change("c");
        doc.Undo();
        Require(doc.Text == "b" && doc.CanRedo, "Undo snapshot lost.");
        doc.Change("d");
        Require(!doc.CanRedo, "Abandoned redo branch retained.");
        doc.Undo();
        doc.Undo();
        doc.Undo();
        Require(doc.Text == "a" && !doc.IsDirty && changes == 6, "Document notifications or history changed.");
    }

    public static void AtomicReplacement()
    {
        var folder = Directory.CreateTempSubdirectory("gnome-designer-test-");
        try
        {
            var path = Path.Combine(folder.FullName, "source.txt");
            AtomicFile.WriteBytes(path, [0xef, 0xbb, 0xbf, 0x61]);
            Require(File.ReadAllBytes(path).SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf, 0x61 }), "Explicit byte encoding changed.");
            AtomicFile.WriteText(path, "replacement");
            Require(File.ReadAllText(path) == "replacement" && folder.GetFiles().Length == 1, "Replacement leaked a temporary file.");
            try
            {
                AtomicFile.WriteText(folder.FullName, "blocked");
                throw new Exception("Directory replacement unexpectedly succeeded.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
            Require(Directory.Exists(folder.FullName), "Failed replacement damaged target.");
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
