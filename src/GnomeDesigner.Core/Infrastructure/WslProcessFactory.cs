using System.Diagnostics;
using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Builds WSL process descriptions without interpolating command arguments into a shell string.</summary>
public static class WslProcessFactory
{
    /// <summary>Create a redirected, noninteractive WSL process with independently passed arguments.</summary>
    public static ProcessStartInfo Create(string distribution, string command, IEnumerable<string> arguments,
        bool redirectInput = false, bool utf8Input = false)
    {
        var info = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput
        };
        if (redirectInput && utf8Input)
            info.StandardInputEncoding = new UTF8Encoding(false);
        foreach (var argument in new[] { "-d", distribution, "--exec", command }.Concat(arguments))
            info.ArgumentList.Add(argument);
        return info;
    }
}
