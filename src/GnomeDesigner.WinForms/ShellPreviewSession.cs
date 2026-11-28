using System.Diagnostics;
using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Owns one isolated WSL session and its private, temporary file transport.</summary>
internal sealed class ShellPreviewSession : IDisposable
{
    private readonly string folder;
    private readonly Process process;
    private int styleRevision;
    private int sceneRevision;
    private long inputSequence;
    private readonly Queue<object> inputQueue = new();
    private bool disposed;
    private string? lastText;
    private DateTime lastFrameWrite;
    public bool HasExited => process.HasExited;
    public int Revision => styleRevision;
    public string SourcePath { get; }

    public ShellPreviewSession(string distribution, string sourcePath, string text, string[] extensions, Action<string> diagnostic)
    {
        SourcePath = sourcePath;
        folder = Path.Combine(Path.GetTempPath(), "gnome-designer-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "owner"), Path.GetFileName(folder));
            Heartbeat();
            UpdateStyle(text);
            SelectScene("desktop");
            Write("extensions.json", extensions);
            var script = Path.Combine(AppContext.BaseDirectory, "renderers", "shell-preview", "launch-integrated.sh");
            var info = new ProcessStartInfo("wsl.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[] { "-d", distribution, "--exec", "bash", "-c", "exec bash \"$(wslpath -a \"$1\")\" \"$(wslpath -a \"$2\")\" \"$(wslpath -a \"$3\")\"", "gnome-designer-shell", script, sourcePath, folder })
                info.ArgumentList.Add(argument);
            process = Process.Start(info) ?? throw new IOException("Unable to start nested GNOME Shell.");
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) diagnostic(e.Data); };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) diagnostic(e.Data); };
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
        }
        catch
        {
            Directory.Delete(folder, true);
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

    public void UpdateStyle(string text, bool force = false)
    {
        if (!force && lastText == text) return;
        if (text.Length > 4_000_000) throw new InvalidOperationException("Shell preview stylesheet exceeds the 4 MB text limit.");
        Write("style.json", new { revision = styleRevision + 1, text });
        styleRevision++;
        lastText = text;
    }

    public void SelectScene(string scene) => Write("scene.json", new { revision = ++sceneRevision, scene });

    public void SendPointer(string kind, double x = 0, double y = 0, int button = 0)
    {
        inputQueue.Enqueue(new { sequence = ++inputSequence, kind, x, y, button, created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        while (inputQueue.Count > 64) inputQueue.Dequeue();
        Write("input.json", inputQueue.ToArray());
    }

    public async Task<ShellFrame?> ReadFrameAsync()
    {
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

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { File.WriteAllText(Path.Combine(folder, "stop"), "stop"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        // Do not block the UI; the supervisor terminates its own process group and also observes a heartbeat timeout.
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
            finally
            {
                process.Dispose();
                try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        });
    }
}
