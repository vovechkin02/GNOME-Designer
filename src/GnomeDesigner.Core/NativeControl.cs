using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Explicit opt-in native visual classes installed in the preview environment.</summary>
public sealed record NativeControl(string Namespace, string Version, string[] Classes, int Toolkit = 4, string? Backend = null)
{
    /// <summary>Validate GI identities and the fixed Toolbar C ABI before starting a worker.</summary>
    public static void Validate(IEnumerable<NativeControl> entries)
    {
        var list = entries.ToArray();
        if (list.Length > 64) throw new FormatException("At most 64 native control entries are supported.");
        var versions = new Dictionary<(int, string), (string, string)>();
        var classes = new HashSet<(int, string, string)>();
        foreach (var entry in list)
        {
            if (entry == null || entry.Toolkit is not (3 or 4) || !Matches(entry.Namespace, @"\A[A-Za-z][A-Za-z0-9]*\z") || !Matches(entry.Version, @"\A[0-9]+(\.[0-9]+)*\z") || entry.Classes == null || entry.Classes.Length is < 1 or > 128 || entry.Classes.Any(name => !Matches(name, @"\A[A-Za-z][A-Za-z0-9_]*\z")))
                throw new FormatException("Each native control entry needs a valid toolkit, namespace, version and class list.");
            var backend = string.IsNullOrEmpty(entry.Backend) ? "gi" : entry.Backend;
            if (backend == "toolbar-abi")
            {
                if (entry.Toolkit != 4 || entry.Namespace != "MajorisUi" || entry.Version != "0" || entry.Classes.Any(name => name is not ("Toolbar" or "ToolbarGroup")))
                    throw new FormatException("Toolbar ABI accepts only MajorisUi 0 GTK4 Toolbar and ToolbarGroup.");
            }
            else if (backend != "gi") throw new FormatException("Unknown native control backend.");
            var key = (entry.Toolkit, entry.Namespace);
            var identity = (entry.Version, backend);
            if (versions.TryGetValue(key, out var previous) && previous != identity) throw new FormatException("Conflicting native namespace versions.");
            versions[key] = identity;
            foreach (var name in entry.Classes)
                if (!classes.Add((entry.Toolkit, entry.Namespace, name))) throw new FormatException("Duplicate native control class.");
        }
    }

    private static bool Matches(string? value, string pattern) => value != null && Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant);
}
