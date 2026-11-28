using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace GnomeDesigner.WinForms;

/// <summary>Runs the fixed VM preview bridge in the selected WSL distribution.</summary>
internal sealed class VmPreviewClient(string distribution, string uri, string domainUuid)
{
    public string DomainUuid { get; } = domainUuid;

    /// <summary>Send a single request and return an independent JSON result.</summary>
    public async Task<JsonElement> RequestAsync(string operation, string? css = null)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "renderers", "vm-preview", "bridge.py");
        var info = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var argument in new[] { "-d", distribution, "--exec", "bash", "-c", "exec /usr/bin/python3 \"$(wslpath -a \"$1\")\"", "gnome-designer-vm", script })
            info.ArgumentList.Add(argument);
        string? encoded = null;
        if (css != null)
        {
            var bytes = Encoding.UTF8.GetBytes(css);
            if (bytes.Length > 4 * 1024 * 1024) throw new InvalidOperationException("CSS exceeds the 4 MiB guest limit.");
            encoded = Convert.ToBase64String(bytes);
        }
        var request = JsonSerializer.Serialize(new { uri, domainUuid = DomainUuid, operation, css = encoded });
        using var process = Process.Start(info) ?? throw new IOException("Unable to launch VM preview bridge.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(operation == "apply" ? 240 : 150));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.StandardInput.WriteAsync(request.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var text = await stdout;
            var diagnostic = await stderr;
            if (text.Length == 0) throw new IOException("VM bridge: " + diagnostic);
            using var response = JsonDocument.Parse(text);
            if (response.RootElement.TryGetProperty("error", out var error)) throw new IOException(error.GetString());
            if (process.ExitCode != 0) throw new IOException("VM bridge failed: " + diagnostic);
            var result = response.RootElement.GetProperty("result");
            if (!result.TryGetProperty("domainUuid", out var actual) || !string.Equals(actual.GetString(), DomainUuid, StringComparison.OrdinalIgnoreCase))
                throw new IOException("VM bridge returned a different domain UUID.");
            return result.Clone();
        }
        catch
        {
            if (!process.HasExited) try { process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            throw;
        }
    }
}
