namespace GnomeDesigner.Core;

/// <summary>Discovers stylesheet sources without traversing build output or symbolic links.</summary>
public static class ThemeTokenScope
{
    public static bool IsStylesheet(string path) => Path.GetExtension(path).ToLowerInvariant() is ".css" or ".scss";

    public static IReadOnlyList<string> Discover(string root, ICollection<string> warnings)
    {
        var result = new List<string>();
        var directories = new Stack<string>();
        directories.Push(Path.GetFullPath(root));
        while (directories.TryPop(out var directory))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                    if (IsStylesheet(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0) result.Add(file);
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    var name = Path.GetFileName(child);
                    if (name.StartsWith('.') || name is "bin" or "obj" or "build" or "node_modules" || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                    directories.Push(child);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                warnings.Add(directory + ": " + error.Message);
            }
        }
        return result.OrderBy(path => path, ThemeTokenGraph.PathComparer).ToArray();
    }

    /// <summary>Checks all source snapshots before applying an in-memory edit to any document.</summary>
    public static void Apply(IEnumerable<ThemeTokenChange> changes, IReadOnlyDictionary<string, SourceDocument> documents)
    {
        var batch = changes.ToArray();
        if (batch.Select(c => c.Path).Distinct(ThemeTokenGraph.PathComparer).Count() != batch.Length) throw new InvalidOperationException("Duplicate transaction path.");
        foreach (var change in batch)
            if (!documents.TryGetValue(change.Path, out var source) || source.Text != change.Before)
                throw new InvalidOperationException("Source changed since token scan: " + change.Path);
        foreach (var change in batch) documents[change.Path].EnsureUnchangedOnDisk();
        foreach (var change in batch) documents[change.Path].Change(change.After);
    }
}
