using System.Text.Json;

namespace GnomeDesigner.Core;

/// <summary>Persists local workspace preferences separately from source repositories.</summary>
public sealed class WorkspaceSettings
{
    public DesignRules Rules { get; set; } = new();
    public Dictionary<string, int> Splitters { get; set; } = new();
    public string Distribution { get; set; } = "Debian";
    public int Toolkit { get; set; }
    public int Scheme { get; set; }
    public string Width { get; set; } = "800";
    public string Height { get; set; } = "600";
    public int PreviewScale { get; set; } = 1;
    public int PreviewTextScale { get; set; } = 100;
    public bool PreviewHighContrast { get; set; }
    public DockLayout? Docking { get; set; }
    public Dictionary<string, string> DockLocations { get; set; } = new();
    public bool FilterPreviewByTokenVariant { get; set; }
    public Dictionary<string, int> PreviewProviderPriorities { get; set; } = new(ThemeTokenGraph.PathComparer);
    public Dictionary<string, ThemeVariant> TokenVariants { get; set; } = new(ThemeTokenGraph.PathComparer);
    public Dictionary<string, int[]> Floating { get; set; } = new();

    public static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GNOME-Designer", "workspace.json");

    public static WorkspaceSettings Load()
    {
        if (!File.Exists(PathName)) return new();
        var settings = JsonSerializer.Deserialize<WorkspaceSettings>(File.ReadAllText(PathName)) ?? new();
        settings.PreviewProviderPriorities = new(settings.PreviewProviderPriorities.Where(p => p.Value is >= 1 and <= 1000).ToDictionary(p => p.Key, p => p.Value), ThemeTokenGraph.PathComparer);
        settings.TokenVariants = new(settings.TokenVariants, ThemeTokenGraph.PathComparer);
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        var temporary = PathName + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, PathName, true);
    }
}
