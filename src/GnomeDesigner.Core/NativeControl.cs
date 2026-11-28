namespace GnomeDesigner.Core;

/// <summary>Explicit opt-in GI namespace and concrete visual classes installed in the preview environment.</summary>
public sealed record NativeControl(string Namespace, string Version, string[] Classes, int Toolkit = 4)
{
    public static void Validate(IEnumerable<NativeControl> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Toolkit is not (3 or 4) || string.IsNullOrWhiteSpace(entry.Namespace) || string.IsNullOrWhiteSpace(entry.Version) || entry.Classes == null || entry.Classes.Length == 0 || entry.Classes.Any(string.IsNullOrWhiteSpace))
                throw new FormatException("Each native control entry needs a toolkit (3 or 4), namespace, version and class list.");
        }
    }
}
