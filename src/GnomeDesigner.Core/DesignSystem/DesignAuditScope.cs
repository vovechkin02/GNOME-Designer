namespace GnomeDesigner.Core;

/// <summary>Repository scan, review snapshots and conflict-aware multi-document corrections.</summary>
public sealed class DesignAuditScope
{
    public IReadOnlyDictionary<string, SourceDocument> Documents { get; }
    public IReadOnlyDictionary<string, string> Snapshots { get; }
    public IReadOnlyList<DesignFinding> Findings { get; }
    public string? Root { get; }
    private readonly bool repository;

    private DesignAuditScope(string? root, Dictionary<string, SourceDocument> documents, DesignRules policy, IEnumerable<DesignFinding> diagnostics, IReadOnlyDictionary<string, ThemeVariant>? variants, bool repository)
    {
        Root = root; this.repository = repository;
        Documents = documents;
        Snapshots = documents.ToDictionary(p => p.Key, p => p.Value.Text, SourcePaths.Comparer);
        var findings = diagnostics.ToList();
        // Run on independent snapshots so every location is relative to the reviewed text.
        var copies = Snapshots.Select(p => new SourceDocument(p.Key, p.Value)).ToArray();
        foreach (var source in copies)
        {
            try { findings.AddRange(DesignAudit.Scan(source, policy, root)); }
            catch (Exception e) when (e is FormatException or System.Xml.XmlException or ArgumentException or InvalidOperationException)
            { findings.Add(DesignAudit.Finding(policy, root, "scan", source.Path, "Document", e.Message)); }
        }
        findings.AddRange(DesignAudit.Compare(copies, policy, root, variants));
        Findings = findings.OrderBy(f => f.Path, SourcePaths.Comparer).ThenBy(f => f.Offset).ThenBy(f => f.Rule, StringComparer.Ordinal).ToArray();
    }

    public static bool IsSource(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ui" or ".glade" or ".css" or ".scss";
    private static bool IsLocal(string root, string path)
    {
        if (!Path.IsPathRooted(path)) return false;
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p == "..")) return false;
        var directories = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).SkipLast(1);
        if (directories.Any(ExcludedDirectory)) return false;
        try { return SourcePaths.Comparer.Equals(ProjectResources.LocalPath(root, relative), Path.GetFullPath(path)); }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private static bool ExcludedDirectory(string name) => name.StartsWith('.') || name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase) || name.Equals("build", StringComparison.OrdinalIgnoreCase) || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || name.StartsWith("build-", StringComparison.OrdinalIgnoreCase);

    public static DesignAuditScope Capture(string? root, IEnumerable<SourceDocument> open, DesignRules policy, bool repository,
        IReadOnlyDictionary<string, ThemeVariant>? variants = null)
    {
        policy.Validate();
        if (repository && root == null) throw new InvalidOperationException("Open a repository before scanning it.");
        var documents = new Dictionary<string, SourceDocument>(SourcePaths.Comparer);
        var diagnostics = new List<DesignFinding>();
        void Problem(string path, string message) => diagnostics.Add(DesignAudit.Finding(policy, root, "scan", path, "Document", message));
        var duplicates = new HashSet<string>(SourcePaths.Comparer);
        foreach (var document in open.Where(d => IsSource(d.Path)))
        {
            var key = Path.IsPathRooted(document.Path) ? Path.GetFullPath(document.Path) : document.Path;
            if (repository && !IsLocal(root!, key)) continue;
            if (!documents.TryAdd(key, document)) { duplicates.Add(key); Problem(key, "Multiple open documents share this path. Save them with unique names before auditing."); }
        }
        if (repository)
        {
            var pending = new Stack<string>(); pending.Push(Path.GetFullPath(root!));
            while (pending.TryPop(out var directory))
            {
                try
                {
                    foreach (var path in Directory.EnumerateFiles(directory))
                    {
                        if (!IsSource(path) || documents.ContainsKey(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                        try { documents.Add(path, SourceDocument.Open(path)); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException) { Problem(path, e.Message); }
                    }
                    foreach (var child in Directory.EnumerateDirectories(directory))
                    {
                        var name = Path.GetFileName(child);
                        if (ExcludedDirectory(name) || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) continue;
                        pending.Push(child);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem(directory, e.Message); }
            }
        }
        foreach (var duplicate in duplicates) documents.Remove(duplicate);
        return new(root, documents, policy, diagnostics, variants, repository);
    }

    /// <summary>Stage reviewed fixes, then preflight every affected source before any changes.</summary>
    public ThemeTokenChange[] Plan(IEnumerable<DesignFinding> selected)
    {
        var fixes = selected.Distinct().ToArray();
        if (fixes.Any(f => !f.CanFix || !Findings.Contains(f))) throw new InvalidOperationException("Only fixes from the reviewed audit may be applied.");
        return fixes.GroupBy(f => f.Path, SourcePaths.Comparer).Select(group =>
        {
            var before = Snapshots[group.Key];
            return new ThemeTokenChange(group.Key, before, DesignAudit.CorrectText(before, group));
        }).Where(c => c.Before != c.After).ToArray();
    }

    public void Preflight(IEnumerable<ThemeTokenChange> changes)
    {
        foreach (var change in changes)
        {
            var source = Documents[change.Path];
            if (source.Text != change.Before || (repository && Root != null && !IsLocal(Root, change.Path))) throw new InvalidOperationException("Design source changed or left repository scope: " + change.Path);
            source.EnsureUnchangedOnDisk();
        }
    }
}
