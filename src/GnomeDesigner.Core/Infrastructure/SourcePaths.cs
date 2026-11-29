namespace GnomeDesigner.Core;

/// <summary>Provides the existing host-specific source path identity policy independently of theme analysis.</summary>
public static class SourcePaths
{
    /// <summary>Compare paths ordinally, ignoring case on Windows only.</summary>
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
}
