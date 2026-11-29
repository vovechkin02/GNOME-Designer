using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>One saved resource entry and its resolved source file.</summary>
public sealed record ProjectResource(string Manifest, string Uri, string Source, string? File, string Preprocess);

/// <summary>Read-only discovery of visual resources without executing Meson or project code.</summary>
public sealed class ProjectResources
{
    public string Root { get; }
    public List<string> Files { get; } = [];
    public List<string> Manifests { get; } = [];
    public List<ProjectResource> Entries { get; } = [];
    public List<string> Diagnostics { get; } = [];
    public Dictionary<string, string[]> SourceDirectories { get; } = new(SourcePaths.Comparer);
    public Dictionary<string, string[]> References { get; } = new(SourcePaths.Comparer);
    public Dictionary<string, string[]> MesonReferences { get; } = new(SourcePaths.Comparer);
    public string[] Fonts => Files.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".ttf" or ".otf").ToArray();
    public string[] IconDirectories => Files.Where(p => Path.GetFileName(p) == "index.theme").Select(p => Path.GetDirectoryName(Path.GetDirectoryName(p)!)!).Distinct(SourcePaths.Comparer).ToArray();

    public string[] ResourceIconDirectories => Entries.Where(e => e.File != null && e.Uri.Contains("/icons/", StringComparison.Ordinal)).Select(e => e.Uri[..(e.Uri.IndexOf("/icons/", StringComparison.Ordinal) + 6)]).Distinct().ToArray();

    private ProjectResources(string root) => Root = Path.GetFullPath(root);

    public static bool IsManifest(string path) => path.EndsWith(".gresource.xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves only repository-local paths, refusing symbolic links and traversal.</summary>
    public static string LocalPath(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('/', '\\').Any(p => p == ".."))
            throw new InvalidOperationException("Resource path must be repository-relative: " + relative);
        var fullRoot = Path.GetFullPath(root);
        var result = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var path = fullRoot;
        foreach (var part in Path.GetRelativePath(fullRoot, result).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part == "..") throw new InvalidOperationException("Path escapes the project.");
            path = Path.Combine(path, part);
            if ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Linked resource paths are not supported: " + path);
        }
        return result;
    }

    /// <summary>Reads only literal compile_resources source_dir values; variables and generated sources require profile overrides.</summary>
    private void ReadMesonSourceHints(string meson, string text)
    {
        // Intentionally handle only simple calls with a literal manifest and literal source_dir.
        foreach (Match call in Regex.Matches(text, @"\bcompile_resources\s*\(([^()]*)\)", RegexOptions.Singleline))
        {
            var body = call.Groups[1].Value;
            var manifest = Regex.Match(body, "['\"]([^'\"\\r\\n]+\\.gresource\\.xml)['\"]");
            var dirs = Regex.Match(body, "\\bsource_dir\\s*:\\s*(\\[[^\\]]*\\]|['\"][^'\"]+['\"])");
            if (!manifest.Success || !dirs.Success) continue;
            try
            {
                var basePath = Path.GetRelativePath(Root, Path.GetDirectoryName(meson)!);
                var path = LocalPath(Root, basePath + "/" + manifest.Groups[1].Value);
                var directories = Regex.Matches(dirs.Groups[1].Value, "['\"]([^'\"]+)['\"]").Select(m => LocalPath(Root, basePath + "/" + m.Groups[1].Value)).Distinct(SourcePaths.Comparer).ToArray();
                if (File.Exists(path) && directories.Length > 0 && directories.All(Directory.Exists)) SourceDirectories[path] = directories;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException) { Diagnostics.Add(meson + ": " + e.Message); }
        }
    }

    public static ProjectResources Discover(string root, IReadOnlyDictionary<string, string[]>? configuredDirectories = null)
    {
        var index = new ProjectResources(root);
        var pending = new Stack<string>(); pending.Push(index.Root);
        while (pending.TryPop(out var directory))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                    if (!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) index.Files.Add(file);
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    var name = Path.GetFileName(child);
                    if (name.StartsWith('.') || name is "bin" or "obj" or "build" or "node_modules" || name.StartsWith("build-", StringComparison.OrdinalIgnoreCase) || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) continue;
                    pending.Push(child);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { index.Diagnostics.Add(directory + ": " + e.Message); }
        }
        index.Files.Sort(SourcePaths.Comparer);
        index.Manifests.AddRange(index.Files.Where(IsManifest));
        foreach (var meson in index.Files.Where(p => Path.GetFileName(p) == "meson.build"))
        {
            try
            {
                var text = File.ReadAllText(meson);
                index.ReadMesonSourceHints(meson, text);
                var hits = Regex.Matches(text, "['\"]([^'\"\\r\\n]+\\.gresource\\.xml)['\"]").Select(m => m.Groups[1].Value).Distinct().ToArray();
                if (hits.Length > 0) index.MesonReferences[meson] = hits;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { index.Diagnostics.Add(e.Message); }
        }
        foreach (var manifest in index.Manifests)
        {
            try
            {
                var relative = Path.GetRelativePath(index.Root, manifest);
                var directories = configuredDirectories?.GetValueOrDefault(relative) ?? index.SourceDirectories.GetValueOrDefault(manifest)?.Select(d => Path.GetRelativePath(index.Root, d)).ToArray() ?? [Path.GetRelativePath(index.Root, Path.GetDirectoryName(manifest)!), "."];
                var resolved = directories.Select(d => LocalPath(index.Root, d)).Distinct(SourcePaths.Comparer).ToArray();
                if (resolved.Length == 0 || resolved.Any(d => !Directory.Exists(d))) throw new InvalidOperationException("Resource source directories must exist.");
                index.SourceDirectories[manifest] = resolved;
                var manifestText = File.ReadAllText(manifest);
                if (manifestText.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) throw new FormatException("DTD declarations are not supported in resource manifests.");
                var xml = XDocument.Parse(manifestText, LoadOptions.PreserveWhitespace);
                if (xml.Root?.Name != "gresources") throw new FormatException("Expected <gresources>.");
                foreach (var group in xml.Root.Elements("gresource"))
                foreach (var entry in group.Elements("file"))
                {
                    var source = entry.Value.Trim();
                    var prefix = ((string?)group.Attribute("prefix") ?? "/").TrimEnd('/');
                    var alias = (string?)entry.Attribute("alias") ?? source;
                    if (!prefix.StartsWith('/') && prefix.Length != 0 || alias.StartsWith('/') || alias.Contains('\\') || alias.Split('/').Any(p => p is ".." or "." or "")) throw new FormatException("Invalid resource URI: " + alias);
                    var paths = resolved.Select(d => LocalPath(index.Root, Path.GetRelativePath(index.Root, d) + "/" + source)).Where(File.Exists).Distinct(SourcePaths.Comparer).ToArray();
                    if (Path.IsPathRooted(source) || source.Contains(':') || source.Split('/', '\\').Contains("..")) throw new FormatException("Invalid resource source: " + source);
                    var uri = prefix + "/" + alias;
                    if (paths.Length != 1) index.Diagnostics.Add($"{manifest}: {source}: {(paths.Length == 0 ? "missing" : "ambiguous source directories")}");
                    index.Entries.Add(new(manifest, uri, source, paths.Length == 1 ? paths[0] : null, (string?)entry.Attribute("preprocess") ?? ""));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.Xml.XmlException or InvalidOperationException or ArgumentException) { index.Diagnostics.Add(manifest + ": " + e.Message); }
        }
        foreach (var group in index.Entries.GroupBy(e => e.Uri).Where(g => g.Count() > 1)) index.Diagnostics.Add("Duplicate resource URI: " + group.Key);
        var references = new ResourceReferenceIndex(index.Entries.Select(entry => entry.Uri));
        foreach (var file in index.Files.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".ui" or ".glade" or ".css" or ".scss" or ".vala" or ".js"))
        {
            try
            {
                if (new FileInfo(file).Length > 4_000_000) continue;
                var text = File.ReadAllText(file);
                var refs = Regex.Matches(text, "resource://(/[^\\s'\"<>);]+)").Select(m => m.Groups[1].Value).Concat(references.Match(text)).Distinct().ToArray();
                if (refs.Length > 0) index.References[file] = refs;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { index.Diagnostics.Add(e.Message); }
        }
        return index;
    }
}
