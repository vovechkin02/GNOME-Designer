using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private ThemeProject? ActiveTheme => projectProfile?.Theme is { Enabled: true } theme && rootFolder != null ? theme : null;
    private ThemeSheet? ThemeAssignment(string path) => ActiveTheme?.Assignment(rootFolder!, path);
    private string? ThemeSassRoot(string path) => (Path.GetExtension(path).ToLowerInvariant() is ".scss" or ".sass") && ThemeAssignment(path) != null ? rootFolder : null;
    private string InstalledTheme(int kind) => ActiveTheme?.Installed(kind) ?? "";
    private Dictionary<string, string> ThemeDrafts() => open.Where(d => Path.IsPathRooted(d.Path) && ThemeProject.IsStylesheet(d.Path))
        .GroupBy(d => Path.GetFullPath(d.Path), SourcePaths.Comparer).ToDictionary(g => g.Key, g => g.First().Text, SourcePaths.Comparer);

    /// <summary>Configure explicit theme entries and validate the package before activating it.</summary>
    private async Task ConfigureThemeProjectAsync()
    {
        using var consumer = PreviewConsumer();
        if (rootFolder == null || projectProfile == null || projectResources == null) { Log("Open a theme repository first."); return; }
        var root = rootFolder;
        var profile = projectProfile;
        try
        {
            string[] gtk3 = [], gtk4 = [];
            try
            {
                await using var a = new RendererClient(distribution.Text.Trim(), 3);
                await using var b = new RendererClient(distribution.Text.Trim(), 4);
                gtk3 = await a.RequestAsync<string[]>(new { method = "themes" });
                gtk4 = await b.RequestAsync<string[]>(new { method = "themes" });
            }
            catch (Exception error) { Log("Installed theme discovery: " + error.Message); }
            if (IsDisposed || projectProfile != profile) return;
            using var dialog = new ThemeProjectWindow(root, profile.Theme, ThemeProject.Discover(root, projectResources!.Files), gtk3, gtk4);
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
            profile.Theme = dialog.Result;
            PersistProject(true);
            RefreshDocument(); ScheduleRender();
            Log("Theme package configuration saved. GTK entry order is controlled by the theme project table.");
        }
        catch (Exception error) { Log("Theme project: " + error.Message); }
    }

    /// <summary>Inspect literal dependency links, then parse and render both GTK toolkit variants.</summary>
    private async Task ValidateThemeProjectAsync()
    {
        using var consumer = PreviewConsumer();
        try { await ValidateThemeProjectCoreAsync(); }
        catch (Exception error) { Log("Theme validation: " + error.Message); }
    }

    private async Task ValidateThemeProjectCoreAsync()
    {
        if (ActiveTheme is not { } theme || rootFolder == null) { Log("Enable a theme project first."); return; }
        var root = rootFolder;
        var report = new List<string>(theme.Validate(root));
        if (report.Count == 0)
        {
            var drafts = ThemeDrafts();
            try
            {
                var graph = new ThemeTokenGraph(theme.Sheets.Select(sheet =>
                {
                    var path = ProjectResources.LocalPath(root, sheet.Path);
                    return new ThemeTokenFile(path, drafts.GetValueOrDefault(path) ?? File.ReadAllText(path), sheet.Variant);
                }));
                report.Add($"{theme.Sheets.Length} assigned files; {graph.Imports.Count} recognized dependency links.");
                report.AddRange(graph.Imports.Select(link => $"{Path.GetRelativePath(root, link.Path)}:{link.Line} → {link.ResolvedPath ?? link.Target + " (unresolved)"}"));
                report.AddRange(graph.Diagnostics.Select(d => $"{Path.GetRelativePath(root, d.Path)}:{d.Line}: {d.Message}"));
            }
            catch (Exception error) { report.Add("Dependency scan: " + error.Message); }
            var requests = (from kind in new[] { 3, 4 } from dark in new[] { false, true } select (Kind: kind, Dark: dark, Sheets: PreviewThemeSheets(dark, kind), Name: InstalledTheme(kind))).ToArray();
            var distro = distribution.Text.Trim();
            var resources = PreviewResources; var fonts = PreviewFonts; var icons = PreviewIconPaths; var resourceIcons = PreviewResourceIconPaths; var iconTheme = PreviewIconTheme;
            foreach (var request in requests)
            {
                if (IsDisposed || ActiveTheme != theme) return;
                var label = $"GTK{request.Kind} / {(request.Dark ? "dark" : "light")}";
                try
                {
                    await using var worker = new RendererClient(distro, request.Kind);
                    var frame = await worker.RequestAsync<RenderFrame>(new { method = "render", xml = SingleWidgetXml("GtkButton", request.Kind == 3), styles = request.Sheets, themeName = request.Name, resources, fonts, iconPaths = icons, resourceIconPaths = resourceIcons, iconTheme, dark = request.Dark, width = 360, height = 240 });
                    report.Add(label + ": native render returned; " + frame.Warnings.Length + " diagnostic(s).");
                    report.AddRange(frame.Warnings);
                }
                catch (Exception error) { report.Add(label + ": FAILED — " + error.Message); }
            }
        }
        if (IsDisposed || ActiveTheme != theme) return;
        report.Add("Shell and GDM require their separate native preview sessions. This report does not qualify those engines.");
        using var dialog = new Form { Text = "Theme package validation", Width = 900, Height = 620, StartPosition = FormStartPosition.CenterParent };
        dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Text = string.Join(Environment.NewLine, report) });
        dialog.ShowDialog(this);
    }
}
