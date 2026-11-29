using System.Diagnostics;

namespace GnomeDesigner.Core;

/// <summary>Adapts a WSL child process to the renderer line transport.</summary>
internal sealed class WslRendererConnection : IRendererConnection
{
    private readonly Process process;

    public bool HasExited => process.HasExited;
    public TextReader Output => process.StandardOutput;
    public TextWriter Input => process.StandardInput;

    public WslRendererConnection(string distribution, int toolkit, int scale, bool highContrast, Action<string> diagnostic)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "renderers", "gtk_renderer.py");
        var screen = scale == 2 ? "3840x2160x24" : "1920x1080x24";
        var command = "script=\"$(wslpath -a \"$1\")\"; exec xvfb-run -a -s \"-screen 0 $3 -nolisten tcp\" env GDK_BACKEND=x11 GDK_SCALE=\"$4\" ADW_DEBUG_HIGH_CONTRAST=\"$5\" /usr/bin/python3 \"$(dirname \"$script\")/private_session.py\" /usr/bin/python3 \"$script\" --gtk \"$2\"";
        var info = WslProcessFactory.Create(distribution, "bash",
            ["-c", command, "gnome-designer", script, toolkit.ToString(), screen, scale.ToString(), highContrast ? "1" : "0"],
            redirectInput: true);
        process = Process.Start(info) ?? throw new IOException("Unable to start WSL renderer.");
        try
        {
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    diagnostic(e.Data);
            };
            process.BeginErrorReadLine();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Request normal EOF cleanup, escalating to process-tree termination after a bounded grace period.</summary>
    public void Dispose()
    {
        try
        {
            if (!process.HasExited)
            {
                try { process.StandardInput.BaseStream.Close(); }
                catch (IOException) { }
                if (!process.WaitForExit(4000))
                {
                    process.Kill(true);
                    if (!process.WaitForExit(4000)) throw new IOException("Renderer process did not terminate.");
                }
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
        catch (System.ComponentModel.Win32Exception) when (process.HasExited)
        {
        }
        finally
        {
            try { process.StandardInput.Dispose(); } catch (IOException) { } catch (ObjectDisposedException) { }
            process.StandardOutput.Dispose();
            process.Dispose();
        }
    }
}
