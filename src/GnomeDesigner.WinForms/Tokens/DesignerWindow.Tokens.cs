using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private void OpenTokenWorkspace() => OpenTokenWorkspace(null);

    private void ToggleVariantPreview()
    {
        settings.FilterPreviewByTokenVariant = !settings.FilterPreviewByTokenVariant;
        Log(settings.FilterPreviewByTokenVariant ? "GTK preview variant filtering enabled. Load intended entry stylesheets; only Shared and current scheme sources are passed to GTK." : "GTK preview variant filtering disabled.");
        ScheduleRender();
    }

    private bool PreviewVariantIncludes(string path, bool dark)
    {
        if (!settings.FilterPreviewByTokenVariant || !Path.IsPathRooted(path) || !settings.TokenVariants.TryGetValue(Path.GetFullPath(path), out var group)) return true;
        return group == ThemeVariant.Shared || group == (dark ? ThemeVariant.Dark : ThemeVariant.Light);
    }

    private CssProviderSource[] PreviewThemeSheets(bool dark, int? targetToolkit = null)
    {
        var kind = targetToolkit ?? (toolkit.SelectedIndex == 1 ? 3 : 4);
        var drafts = ThemeDrafts();
        string Read(string path) => drafts.GetValueOrDefault(path) ?? open.FirstOrDefault(d => SourcePaths.Comparer.Equals(d.Path, path))?.Text ?? File.ReadAllText(path);
        bool Eligible(string path) => ThemeAssignment(path) is { } assignment ? ThemeProject.Matches(assignment.Engine, kind) : !IsShellStylesheet(path);
        var configured = ActiveTheme?.Entries(kind, dark) ?? [];
        var result = new List<CssProviderSource>();
        foreach (var entry in configured)
        {
            var path = ProjectResources.LocalPath(rootFolder!, entry.Path);
            var sass = Path.GetExtension(path).ToLowerInvariant() is ".scss" or ".sass";
            result.Add(new(path, Read(path), entry.Mode == ThemeEntryMode.NativeBase ? 200 : entry.Priority, path, drafts, sass ? rootFolder : null, entry.Mode == ThemeEntryMode.NativeBase));
        }
        var paths = styles.Where(Eligible).Concat(ActiveTheme == null && current != null && Eligible(current.Path) && Path.GetExtension(current.Path).Equals(".css", StringComparison.OrdinalIgnoreCase) ? new[] { current.Path } : []);
        foreach (var path in paths.Distinct(SourcePaths.Comparer).Where(path => PreviewVariantIncludes(path, dark)))
        {
            if (ThemeAssignment(path) != null || result.Any(p => SourcePaths.Comparer.Equals(p.SourcePath, path))) continue;
            result.Add(new(Path.IsPathRooted(path) ? path : "", Read(path), settings.PreviewProviderPriorities.GetValueOrDefault(path, 800), path, drafts));
        }
        return result.ToArray();
    }

    /// <summary>Indexes the repository, loaded styles and unsaved documents without writing source files.</summary>
    private void OpenTokenWorkspace(ThemeTokenKey? initial)
    {
        var warnings = new List<string>();
        var sources = new Dictionary<string, SourceDocument>(SourcePaths.Comparer);
        static string Key(string path) => Path.IsPathRooted(path) ? Path.GetFullPath(path) : path;
        foreach (var doc in open.Where(d => ThemeTokenScope.IsStylesheet(d.Path)))
            if (!sources.TryAdd(Key(doc.Path), doc)) warnings.Add("Duplicate unsaved document path: " + doc.Path + ". Save it with a unique name first.");
        var paths = styles.AsEnumerable();
        if (rootFolder != null) paths = paths.Concat(ThemeTokenScope.Discover(rootFolder, warnings));
        foreach (var path in paths.Where(ThemeTokenScope.IsStylesheet).Select(Key).Distinct(SourcePaths.Comparer))
        {
            if (sources.ContainsKey(path)) continue;
            try { sources.Add(path, SourceDocument.Open(path)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException) { warnings.Add(path + ": " + error.Message); }
        }
        using var window = new ThemeTokenWorkspaceWindow(sources, settings.TokenVariants, warnings, initial);
        if (window.ShowDialog(this) != DialogResult.OK) return;
        var changes = window.Changes;
        // Preflight every source before opening or changing any affected document.
        foreach (var change in changes)
        {
            var document = sources[change.Path];
            if (document.Text != change.Before) throw new InvalidOperationException("Token source changed since review: " + change.Path);
            document.EnsureUnchangedOnDisk();
        }
        var previous = current;
        foreach (var change in changes)
            if (!open.Contains(sources[change.Path])) AddDocument(sources[change.Path]);
        ThemeTokenScope.Apply(changes, sources);
        foreach (var (path, group) in window.Variants.Where(pair => Path.IsPathRooted(pair.Key))) settings.TokenVariants[path] = group;
        try { settings.Save(); } catch (Exception error) { Log(error.Message); }
        if (previous != null && open.Contains(previous)) documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == previous);
        if (changes.Count > 0) Log($"Applied token edits to {changes.Count} open documents. Undo per document or Save all to persist. Local CSS imports and configured Sass entries use unsaved source snapshots.");
        ScheduleRender();
    }
}
