using System.Security.Cryptography;
using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Local, per-repository preview preferences. No application build scripts are executed.</summary>
public sealed class DesignerProject
{
    public ProjectNativeConfiguration Native { get; set; } = new();
    public Dictionary<string, NamedPreviewProfile> NamedPreviews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Rtl { get; set; }
    public Dictionary<string, string> ShellRoleSelectors { get; set; } = new(StringComparer.Ordinal);
    public ThemeProject Theme { get; set; } = new();
    public DesignRules? DesignPolicy { get; set; }
    public string Distribution { get; set; } = "Debian";
    public GallerySampleData GalleryData { get; set; } = new();
    public int Toolkit { get; set; }
    public int Scheme { get; set; }
    public string Width { get; set; } = "800";
    public string Height { get; set; } = "600";
    public int Scale { get; set; } = 1;
    public int TextScale { get; set; } = 100;
    public bool HighContrast { get; set; }
    public bool AutoResources { get; set; }
    public bool LoadFonts { get; set; }
    public bool LoadIcons { get; set; }
    public string IconTheme { get; set; } = "";
    public string[] Styles { get; set; } = [];
    public string[] ResourceBundles { get; set; } = [];
    public Dictionary<string, string[]> SourceDirectories { get; set; } = new();
    public bool ExpandTemplates { get; set; } = true;
    public Dictionary<string, DesignPreview> DesignPreviews { get; set; } = new();
    public string[] ExcludedManifests { get; set; } = [];

    public static string LocalDirectory(string root) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GNOME-Designer", "projects", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant()))));
    public static DesignerProject Load(string root) => ProjectStorage.Read<DesignerProject>(Path.Combine(LocalDirectory(root), "profile.json")) ?? new();
    public void Save(string root) => ProjectStorage.Write(Path.Combine(LocalDirectory(root), "profile.json"), this);
}

