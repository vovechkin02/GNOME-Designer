using System.Text.Json;

namespace GnomeDesigner.Core;

/// <summary>Persists local project metadata using complete file replacements.</summary>
public static class ProjectStorage
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static T? Read<T>(string path) where T : class => File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteText(path, JsonSerializer.Serialize(value, Options));
    }
}

