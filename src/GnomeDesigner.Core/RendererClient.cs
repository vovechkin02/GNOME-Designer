using System.Diagnostics;
using System.Text.Json;

namespace GnomeDesigner.Core;

public sealed record WidgetProperty(string Name, string Type, string Default, string Description, bool Writable, string[] Choices, string Minimum = "", string Maximum = "", bool ConstructOnly = false);
public sealed record WidgetType(string Name, string Parent, WidgetProperty[] Properties, string NativeOrigin = "");
public sealed record WidgetBounds(string Key, string Type, double X, double Y, double Width, double Height, string[] Classes, string Foreground, string Font, string State, string CssName = "", string? ParentKey = null, string Orientation = "", CssNode[]? Ancestry = null, Dictionary<string, string>? ComputedStyle = null, WidgetAccessibility? Accessibility = null, string NativeOrigin = "", Dictionary<string, string>? NativeValues = null, GridEvidence? GridEvidence = null, NativeLayoutEvidence? LayoutEvidence = null);
public sealed record NativeCssSource(string Property, string Path, int Line, int Column, bool Staged, int EndLine = 0, int EndColumn = 0, string? LineText = null, string? EndLineText = null);
public sealed record NativeCssDump(string Text, NativeCssSource[]? Provenance = null, CssNode[]? Ancestry = null, Dictionary<string, string>? Computed = null, int GtkVersion = 0, NativeCssNode[]? Nodes = null, string NodeWarning = "", Dictionary<string, string>? NamedColors = null, int GtkMinor = 0);
public sealed record RenderFrame(string Png, int Width, int Height, WidgetBounds[] Widgets, string[] Warnings, PreviewQuality? Quality = null);

/// <summary>Serializes requests to an isolated GTK process running in Debian WSL.</summary>
public sealed class RendererClient : IAsyncDisposable
{
    private Process? process;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string distribution;
    private readonly int toolkit;
    private readonly int scale;
    private readonly bool highContrast;
    public event Action<string>? Diagnostic;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public RendererClient(string distribution, int toolkit, int scale = 1, bool highContrast = false)
    {
        this.distribution = distribution;
        this.toolkit = toolkit;
        this.scale = scale is 1 or 2 ? scale : throw new ArgumentOutOfRangeException(nameof(scale));
        this.highContrast = highContrast;
    }

    private Process Start()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "renderers", "gtk_renderer.py");
        var info = new ProcessStartInfo("wsl.exe") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        var screen = scale == 2 ? "3840x2160x24" : "1920x1080x24";
        var command = "script=\"$(wslpath -a \"$1\")\"; exec xvfb-run -a -s \"-screen 0 $3 -nolisten tcp\" env GDK_BACKEND=x11 GDK_SCALE=\"$4\" ADW_DEBUG_HIGH_CONTRAST=\"$5\" /usr/bin/python3 \"$(dirname \"$script\")/private_session.py\" /usr/bin/python3 \"$script\" --gtk \"$2\"";
        foreach (var arg in new[] { "-d", distribution, "--exec", "bash", "-c", command, "gnome-designer", script, toolkit.ToString(), screen, scale.ToString(), highContrast ? "1" : "0" })
            info.ArgumentList.Add(arg);
        var p = Process.Start(info) ?? throw new IOException("Unable to start WSL renderer.");
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Diagnostic?.Invoke(e.Data); };
        p.BeginErrorReadLine();
        return p;
    }

    public async Task<T> RequestAsync<T>(object request, CancellationToken cancellation = default) where T : class
    {
        await gate.WaitAsync(cancellation);
        try
        {
            if (process == null || process.HasExited)
            {
                process?.Dispose();
                process = Start();
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request, Options).AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new IOException("GTK renderer exited. Check WSL and renderer dependencies.");
            using var json = JsonDocument.Parse(line);
            if (json.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException(error.GetString());
            return json.RootElement.GetProperty("result").Deserialize<T>(Options) ?? throw new IOException("Empty renderer response.");
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or JsonException)
        {
            Stop();
            throw;
        }
        finally { gate.Release(); }
    }

    private void Stop()
    {
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
        process.Dispose();
        process = null;
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try { Stop(); }
        finally { gate.Release(); }
    }
}
