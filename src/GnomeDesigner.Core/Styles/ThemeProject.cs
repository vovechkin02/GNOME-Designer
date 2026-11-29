namespace GnomeDesigner.Core;

public enum ThemeEngine { SharedGtk, Gtk3, Gtk4, Shell, Gdm }
public enum ThemeEntryMode { Reference, Overlay, NativeBase }

public sealed record ThemePackage(string Path, string Name, ThemeSheet[] Sheets);

/// <summary>Explicit, repository-relative stylesheet assignment and ordered preview entry.</summary>
public sealed record ThemeSheet(string Path, ThemeEngine Engine, ThemeVariant Variant = ThemeVariant.Shared,
    ThemeEntryMode Mode = ThemeEntryMode.Reference, int Priority = 800);

/// <summary>Persistent theme configuration. Discovery suggestions are never activated without confirmation.</summary>
public sealed class ThemeProject
{
    public bool Enabled { get; set; }
    public string Gtk3Theme { get; set; } = "";
    public string Gtk4Theme { get; set; } = "";
    public ThemeSheet[] Sheets { get; set; } = [];

    public static bool IsStylesheet(string path) => Path.GetExtension(path).ToLowerInvariant() is ".css" or ".scss" or ".sass";

    public static ThemeEngine GuessEngine(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        if (parts.Any(p => p.Equals("gdm", StringComparison.OrdinalIgnoreCase) || p.StartsWith("gdm-", StringComparison.OrdinalIgnoreCase) || p.StartsWith("gdm.", StringComparison.OrdinalIgnoreCase))) return ThemeEngine.Gdm;
        if (parts.Any(p => p.Equals("gnome-shell", StringComparison.OrdinalIgnoreCase) || p.StartsWith("gnome-shell.", StringComparison.OrdinalIgnoreCase) || p.StartsWith("gnome-shell-", StringComparison.OrdinalIgnoreCase) || p.StartsWith("shell-preview", StringComparison.OrdinalIgnoreCase))) return ThemeEngine.Shell;
        if (parts.Any(p => p.StartsWith("gtk-3", StringComparison.OrdinalIgnoreCase) || p.Equals("gtk3", StringComparison.OrdinalIgnoreCase))) return ThemeEngine.Gtk3;
        if (parts.Any(p => p.StartsWith("gtk-4", StringComparison.OrdinalIgnoreCase) || p.Equals("gtk4", StringComparison.OrdinalIgnoreCase) || p.Equals("libadwaita", StringComparison.OrdinalIgnoreCase))) return ThemeEngine.Gtk4;
        return ThemeEngine.SharedGtk;
    }

    /// <summary>Suggest conventional theme entries; partials and ambiguous sources remain references.</summary>
    public static ThemeSheet[] Discover(string root, IEnumerable<string> files)
    {
        var paths = files.Where(IsStylesheet).Select(file => Path.GetRelativePath(root, file)).Order(SourcePaths.Comparer).ToArray();
        var available = paths.ToHashSet(SourcePaths.Comparer);
        return paths.Select(path =>
        {
            var engine = GuessEngine(path);
            var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            var variant = name.EndsWith("-dark") ? ThemeVariant.Dark : name.EndsWith("-light") ? ThemeVariant.Light : ThemeVariant.Shared;
            var entry = (engine is ThemeEngine.Gtk3 or ThemeEngine.Gtk4) && (name is "gtk" or "gtk-dark" or "gtk-light");
            var shell = (engine is ThemeEngine.Shell or ThemeEngine.Gdm) && (name is "gnome-shell" or "gnome-shell-dark" or "gdm" or "gdm-dark");
            // Do not activate both a Sass source and its generated CSS counterpart.
            var css = Path.GetExtension(path).Equals(".css", StringComparison.OrdinalIgnoreCase);
            var hasGenerated = !css && available.Contains(Path.ChangeExtension(path, ".css"));
            var mode = hasGenerated ? ThemeEntryMode.Reference : entry ? ThemeEntryMode.NativeBase : shell ? ThemeEntryMode.Overlay : ThemeEntryMode.Reference;
            return new ThemeSheet(path, engine, variant, mode, mode == ThemeEntryMode.NativeBase ? 200 : 800);
        }).ToArray();
    }

    /// <summary>Group conventional toolkit entry points by their theme package directory.</summary>
    public static ThemePackage[] Packages(string root, IEnumerable<ThemeSheet> sheets)
    {
        var entries = sheets.Where(s => s.Mode != ThemeEntryMode.Reference).ToArray();
        string PackagePath(ThemeSheet sheet)
        {
            var parts = sheet.Path.Replace('\\', '/').Split('/');
            var index = Array.FindIndex(parts, p => p.StartsWith("gtk-3", StringComparison.OrdinalIgnoreCase) || p.StartsWith("gtk-4", StringComparison.OrdinalIgnoreCase) || p.Equals("gnome-shell", StringComparison.OrdinalIgnoreCase) || p.Equals("gdm", StringComparison.OrdinalIgnoreCase));
            return index < 0 ? Path.GetDirectoryName(sheet.Path) ?? "." : index == 0 ? "." : string.Join(Path.DirectorySeparatorChar.ToString(), parts.Take(index));
        }
        return entries.GroupBy(PackagePath, SourcePaths.Comparer).Select(group =>
        {
            var directory = ProjectResources.LocalPath(root, group.Key);
            var name = Path.GetFileName(directory);
            var manifest = Path.Combine(directory, "index.theme");
            if (File.Exists(manifest))
            {
                try { var title = File.ReadLines(manifest).FirstOrDefault(line => line.StartsWith("Name=", StringComparison.Ordinal)); if (title != null) name = title[5..].Trim(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return new ThemePackage(group.Key, name, group.ToArray());
        }).OrderBy(p => p.Path, SourcePaths.Comparer).ToArray();
    }

    public static bool Matches(ThemeEngine engine, int toolkit) => engine == ThemeEngine.SharedGtk || engine == (toolkit == 3 ? ThemeEngine.Gtk3 : ThemeEngine.Gtk4);
    public ThemeSheet? Assignment(string root, string path) => !Path.IsPathRooted(path) ? null : Sheets.FirstOrDefault(s => SourcePaths.Comparer.Equals(ProjectResources.LocalPath(root, s.Path), path));
    public string Installed(int toolkit) => toolkit == 3 ? Gtk3Theme : Gtk4Theme;

    public ThemeSheet[] Entries(int toolkit, bool dark)
    {
        var variant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var entries = Sheets.Where(s => Matches(s.Engine, toolkit) && s.Mode != ThemeEntryMode.Reference && (s.Variant == ThemeVariant.Shared || s.Variant == variant)).ToArray();
        var bases = entries.Where(s => s.Mode == ThemeEntryMode.NativeBase).ToArray();
        var selected = bases.FirstOrDefault(s => s.Variant == variant) ?? bases.FirstOrDefault();
        return entries.Where(s => s.Mode != ThemeEntryMode.NativeBase || s == selected).OrderBy(s => s.Mode == ThemeEntryMode.NativeBase ? 0 : 1).ToArray();
    }

    /// <summary>Validate paths, provider modes and unique base entries before saving a profile.</summary>
    public string[] Validate(string root)
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(SourcePaths.Comparer);
        foreach (var s in Sheets)
        {
            try
            {
                var path = ProjectResources.LocalPath(root, s.Path);
                if (!seen.Add(path)) errors.Add("Duplicate assignment: " + s.Path);
                if (!IsStylesheet(path) || !File.Exists(path)) errors.Add("Missing or invalid stylesheet: " + s.Path);
                if (s.Priority is < 1 or > 1000) errors.Add("Priority must be 1–1000: " + s.Path);
                if (!Enum.IsDefined(s.Engine) || !Enum.IsDefined(s.Variant) || !Enum.IsDefined(s.Mode)) errors.Add("Invalid assignment: " + s.Path);
                if (s.Mode == ThemeEntryMode.NativeBase && (s.Engine is ThemeEngine.SharedGtk or ThemeEngine.Shell or ThemeEngine.Gdm)) errors.Add("Native base requires a specific GTK toolkit: " + s.Path);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { errors.Add(s.Path + ": " + error.Message); }
        }
        foreach (var group in Sheets.Where(s => s.Mode == ThemeEntryMode.NativeBase).GroupBy(s => (s.Engine, s.Variant)))
            if (group.Count() > 1) errors.Add("Multiple native bases for " + group.Key);
        return errors.ToArray();
    }
}
