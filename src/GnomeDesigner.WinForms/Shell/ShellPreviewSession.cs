using System.Diagnostics;
using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Owns one isolated WSL session and its private, temporary file transport.</summary>
internal sealed class ShellPreviewSession : IAsyncDisposable
{
    private readonly string folder;
    private readonly Process process;
    private int styleRevision;
    private int sceneRevision;
    private int layoutRevision;
    private int desktopLayoutRevision;
    private readonly Dictionary<string, string> layoutExtensions = new(StringComparer.OrdinalIgnoreCase);
    private string styleMode = "overlay";
    public string StyleMode => styleMode;
    private long inputSequence;
    private readonly Queue<object> inputQueue = new();
    private bool disposed;
    private Task? shutdown;
    private string? lastText;
    private string? lastDrafts;
    private int lastAssetRevision;
    private DateTime lastFrameWrite;
    public bool HasExited => disposed || process.HasExited;
    public int Revision => styleRevision;
    public string SourcePath { get; }

    public ShellPreviewSession(string distribution, string sourcePath, string text, string[] extensions, Action<string> diagnostic, IReadOnlyDictionary<string, string>? drafts = null, string? sassRoot = null)
    {
        SourcePath = sourcePath;
        foreach (var extension in extensions)
        {
            if (!File.Exists(Path.Combine(extension, DesktopLayoutContract.FileName))) continue;
            try { layoutExtensions[Path.GetFullPath(extension)] = DesktopLayoutContract.ExtensionUuid(extension); }
            catch (Exception error) { diagnostic("Desktop layout contract: " + error.Message); }
        }
        folder = Path.Combine(Path.GetTempPath(), "gnome-designer-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Process? started = null;
        try
        {
            File.WriteAllText(Path.Combine(folder, "owner"), Path.GetFileName(folder));
            Heartbeat();
            UpdateStyle(text, drafts: drafts, sassRoot: sassRoot);
            SelectScene("desktop");
            Write("extensions.json", extensions);
            var script = Path.Combine(AppContext.BaseDirectory, "renderers", "shell-preview", "launch-integrated.sh");
            var info = WslProcessFactory.Create(distribution, "bash",
                ["-c", "exec bash \"$(wslpath -a \"$1\")\" \"$(wslpath -a \"$2\")\" \"$(wslpath -a \"$3\")\"", "gnome-designer-shell", script, sourcePath, folder]);
            process = started = Process.Start(info) ?? throw new IOException("Unable to start nested GNOME Shell.");
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) diagnostic(e.Data); };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) diagnostic(e.Data); };
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
        }
        catch
        {
            try
            {
                if (started != null)
                {
                    File.WriteAllText(Path.Combine(folder, "stop"), "stop");
                    if (!started.WaitForExit(4000)) { started.Kill(true); started.WaitForExit(4000); }
                }
                if (started == null || started.HasExited) Directory.Delete(folder, true);
            }
            catch (Exception error) { diagnostic("Shell startup cleanup: " + error.Message); }
            finally { started?.Dispose(); }
            throw;
        }
    }

    private void Write(string name, object value)
    {
        var target = Path.Combine(folder, name);
        var temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value));
        File.Move(temporary, target, true);
    }

    public void Heartbeat() => File.WriteAllText(Path.Combine(folder, "heartbeat"), "active");

    public void UpdateStyle(string text, bool force = false, IReadOnlyDictionary<string, string>? drafts = null, string? sassRoot = null, int assetRevision = 0)
    {
        var signature = JsonSerializer.Serialize(new { drafts, sassRoot });
        if (!force && lastText == text && lastDrafts == signature && lastAssetRevision == assetRevision) return;
        if (text.Length > 4_000_000) throw new InvalidOperationException("Shell preview stylesheet exceeds the 4 MB text limit.");
        Write("style.json", new { revision = styleRevision + 1, text, mode = styleMode, drafts, sassRoot });
        styleRevision++;
        lastText = text;
        lastDrafts = signature;
        lastAssetRevision = assetRevision;
    }

    public void SetStyleMode(string mode, string text, IReadOnlyDictionary<string, string>? drafts = null, string? sassRoot = null)
    {
        if (mode is not ("base" or "overlay")) throw new ArgumentException("Unknown Shell theme mode.");
        var previous = styleMode;
        styleMode = mode;
        try { UpdateStyle(text, true, drafts, sassRoot); }
        catch { styleMode = previous; throw; }
    }

    public void SelectScene(string scene, string selector = "", string title = "", string body = "") =>
        Write("scene.json", new { revision = ++sceneRevision, scene, selector, title, body });

    public void PreviewAlignment(string selector, string horizontal, string vertical) =>
        Write("layout.json", new { revision = ++layoutRevision, selector, horizontal, vertical });

    public void ResetAlignment() => Write("layout.json", new { revision = ++layoutRevision, reset = true });

    /// <summary>Send a validated visual configuration only to an extension selected at session startup.</summary>
    public int PreviewDesktopLayout(string extensionPath, string uuid, string text)
    {
        if (disposed || HasExited || !layoutExtensions.TryGetValue(Path.GetFullPath(extensionPath), out var startupUuid) || startupUuid != uuid)
            throw new InvalidOperationException("Restart the Shell preview with this trusted extension first.");
        if (!DesktopLayoutContract.IsUuid(uuid) || DesktopLayoutContract.ExtensionUuid(extensionPath) != uuid)
            throw new InvalidOperationException("The extension identity changed.");
        var normalized = DesktopLayoutContract.Serialize(DesktopLayoutContract.Parse(text));
        using var document = JsonDocument.Parse(normalized);
        var revision = ++desktopLayoutRevision;
        Write($"desktop-layout-request-{uuid}.json", new { revision, document = document.RootElement });
        return revision;
    }

    /// <summary>Read acknowledgement from the cooperating extension, not from the screenshot.</summary>
    public string DesktopLayoutStatus(string uuid, int revision)
    {
        if (!DesktopLayoutContract.IsUuid(uuid)) throw new ArgumentException("Invalid extension identity.");
        var path = Path.Combine(folder, $"desktop-layout-status-{uuid}.json");
        if (!File.Exists(path)) return "Waiting for cooperating extension…";
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 65536) throw new IOException("Layout response is too large.");
        using var result = JsonDocument.Parse(stream);
        var root = result.RootElement;
        if (root.GetProperty("revision").GetInt32() != revision) return "Waiting for current revision…";
        return (root.GetProperty("applied").GetBoolean() ? "Accepted: " : "Rejected: ") + root.GetProperty("message").GetString();
    }

    public void SendKey(string kind, string key, string text)
    {
        inputQueue.Enqueue(new { sequence = ++inputSequence, kind, key, text, created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        FlushInput();
    }


    public void SendPointer(string kind, double x = 0, double y = 0, int button = 0)
    {
        inputQueue.Enqueue(new { sequence = ++inputSequence, kind, x, y, button, created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        FlushInput();
    }

    private void FlushInput()
    {
        while (inputQueue.Count > 64) inputQueue.Dequeue();
        Write("input.json", inputQueue.ToArray());
    }

    public async Task<ShellFrame?> ReadFrameAsync()
    {
        if (disposed) return null;
        var file = new FileInfo(Path.Combine(folder, "frame.json"));
        if (!file.Exists || file.LastWriteTimeUtc == lastFrameWrite) return null;
        if (file.Length > 64 * 1024 * 1024) throw new IOException("Shell frame exceeds the transport limit.");
        var stamp = file.LastWriteTimeUtc;
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, true);
        using var reader = new StreamReader(stream);
        var json = await reader.ReadToEndAsync().ConfigureAwait(false);
        var frame = await Task.Run(() => ShellFrame.Parse(json)).ConfigureAwait(false);
        lastFrameWrite = stamp;
        return frame;
    }

    public ValueTask DisposeAsync()
    {
        if (shutdown != null) return new ValueTask(shutdown);
        disposed = true;
        try { File.WriteAllText(Path.Combine(folder, "stop"), "stop"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        shutdown = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill(true);
                    using var forced = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    await process.WaitForExitAsync(forced.Token).ConfigureAwait(false);
                }
            }
            finally
            {
                var exited = process.HasExited;
                process.Dispose();
                if (exited)
                {
                    try { Directory.Delete(folder, true); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new IOException("Shell preview cache cleanup failed: " + folder, error); }
                }
            }
        });
        return new ValueTask(shutdown);
    }
}
