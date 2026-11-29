using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Portable visual preview settings. Executable extension and native-control trust is never imported.</summary>
public sealed record NamedPreviewProfile(string Distribution, int Toolkit, int Scheme, string Width, string Height, int Scale, int TextScale, bool HighContrast, bool Rtl, string[] Styles, string[] ResourceBundles, bool LoadFonts, bool LoadIcons, string IconTheme)
{
    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl)) throw new FormatException("Use a profile name of 1–80 printable characters.");
    }

    public void Validate(string root)
    {
        if (string.IsNullOrWhiteSpace(Distribution) || Distribution.Length > 100 || Distribution.Any(char.IsControl) || Toolkit is not (0 or 1) || Scheme is not (0 or 1) || Scale is not (1 or 2) || TextScale is < 100 or > 200 || IconTheme == null || IconTheme.Length > 256 || IconTheme.Any(char.IsControl)) throw new FormatException("Invalid preview settings.");
        foreach (var size in new[] { Width, Height })
            if (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > 4096) throw new FormatException("Preview dimensions must be 1–4096 logical pixels.");
        ValidateFiles(root, Styles, [".css", ".scss"]);
        ValidateFiles(root, ResourceBundles, [".gresource"]);
    }

    private static void ValidateFiles(string root, string[] paths, string[] extensions)
    {
        if (paths == null || paths.Length > 256) throw new FormatException("Invalid preview file list.");
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':') || path.Split('/', '\\').Contains("..") || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) throw new FormatException("Preview files must be repository-relative and have a supported extension.");
            var resolved = ProjectResources.LocalPath(root, path);
            if (!File.Exists(resolved)) throw new FileNotFoundException("Preview file is missing.", path);
        }
    }

    public static NamedPreviewProfile Capture(DesignerProject project) => new(project.Distribution, project.Toolkit, project.Scheme, project.Width, project.Height, project.Scale, project.TextScale, project.HighContrast, project.Rtl, project.Styles.ToArray(), project.ResourceBundles.ToArray(), project.LoadFonts, project.LoadIcons, project.IconTheme);

    public void Apply(DesignerProject project, string root)
    {
        Validate(root);
        project.Distribution = Distribution; project.Toolkit = Toolkit; project.Scheme = Scheme;
        project.Width = Width; project.Height = Height; project.Scale = Scale; project.TextScale = TextScale;
        project.HighContrast = HighContrast; project.Rtl = Rtl; project.Styles = Styles.ToArray(); project.ResourceBundles = ResourceBundles.ToArray();
        project.LoadFonts = LoadFonts; project.LoadIcons = LoadIcons; project.IconTheme = IconTheme;
    }
}

/// <summary>Trusted configuration saved locally; portable profiles contain none of these fields.</summary>
public sealed class ProjectNativeConfiguration
{
    public NativeControl[] Controls { get; set; } = [];
    public Dictionary<string, string> Adapters { get; set; } = new();
    public string[] ShellExtensions { get; set; } = [];
    public bool Samples { get; set; }

    public void Validate()
    {
        if (Controls == null || Adapters == null || ShellExtensions == null || Adapters.Count > 256 || ShellExtensions.Length > 8) throw new FormatException("Invalid native preview configuration.");
        NativeControl.Validate(Controls);
        foreach (var pair in Adapters)
            if (!Regex.IsMatch(pair.Key, @"\A[A-Za-z][A-Za-z0-9_]{0,127}\z") || pair.Value == null || !Regex.IsMatch(pair.Value, @"\A[A-Za-z][A-Za-z0-9_]{0,127}\z")) throw new FormatException("Invalid design adapter type.");
        foreach (var path in ShellExtensions)
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(Path.Combine(path, "metadata.json")) || !File.Exists(Path.Combine(path, "extension.js"))) throw new FormatException("Saved Shell extension is missing: " + path);
    }
}
