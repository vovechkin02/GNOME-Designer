using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private void OpenGallery()
    {
        galleryType = null; galleryMatrix = false; galleryState = "normal";
        if (current == null || !IsCss(current.Path)) OpenPath(Path.Combine(AppContext.BaseDirectory, "samples", "widget-gallery.ui"));
        else { views.SelectedIndex = 0; ScheduleRender(); }
    }
    private void PreviewControl()
    {
        if (toolbox.SelectedItem is not string type) return;
        galleryType = type; galleryMatrix = false; galleryState = "normal";
        views.SelectedIndex = 0;
        ScheduleRender();
    }
    private void Zoom(float delta) { canvas.Zoom = Math.Clamp(canvas.Zoom + delta, .25f, 3f); canvas.Invalidate(); }
    private void LaunchShellPreview()
    {
        if (current == null || (!current.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) && ThemeSassRoot(current.Path) == null) || !Path.IsPathRooted(current.Path) || !File.Exists(current.Path))
            throw new InvalidOperationException("Open an existing GNOME Shell CSS or configured Sass entry first. Unsaved edits can be previewed.");
        if (ThemeAssignment(current.Path)?.Engine == ThemeEngine.Gdm) throw new InvalidOperationException("Use System appearance / live VM for GDM styling.");
        if (MessageBox.Show(this, "Start a disposable nested GNOME Shell 48 preview? Native screenshots of this nested desktop are transferred to Windows. Use a trusted development environment and stylesheet; do not open private content in the preview. The parent desktop theme is not changed.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        _ = StartShellCanvasAsync(current);
    }
    private void ShellHelp() => MessageBox.Show(this, "The GNOME Shell tab captures and inspects a separate native GNOME Shell 48 session. Use the scene toolbar or interact with the external nested window. GTK cannot render St or GDM; use Tools > System appearance / live VM for real login and lock-screen captures in a provisioned disposable guest. See docs/PREVIEW.md.", Text);

    private readonly CssParseCache previewCssCache = new();
    private CancellationTokenSource? previewPreparation;

    private void ScheduleRender()
    {
        if (IsDisposed || projectClosing) return;
        revision++;
        previewPreparation?.Cancel();
        canvas.LayoutEditingEnabled = false;
        canvas.Invalidate();
        debounce.Stop();
        debounce.Start();
    }
    private async Task<RendererClient> GetRendererAsync()
    {
        var identity = distribution.Text.Trim() + ":" + toolkit.SelectedIndex + ":" + nativeControlRevision + ":" + DisplayScale + ":" + settings.PreviewHighContrast + ":" + string.Join(";", PreviewResourceIconPaths);
        if (renderer != null && rendererIdentity == identity) return renderer;
        if (renderer != null) await StopRendererAsync();
        if (projectClosing || projectSwitching) throw new OperationCanceledException("Workspace is closing or switching projects.");
        renderer = new RendererClient(distribution.Text.Trim(), toolkit.SelectedIndex == 1 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
        rendererIdentity = identity;
        rendererResourceGeneration = resourceGenerations?.Current;
        renderer.Diagnostic += Log;
        catalog.Clear();
        return renderer;
    }
    private async Task ConnectAsync()
    {
        if (projectClosing || projectSwitching) return;
        if (rendering || resourceMaintenance) { renderPending = true; return; }
        rendering = true;
        try
        {
            status.Text = "Connecting to WSL...";
            var client = await GetRendererAsync();
            if (IsDisposed || projectClosing) return;
            var types = await client.RequestAsync<WidgetType[]>(new { method = "catalog", nativeControls });
            if (IsDisposed || projectClosing) return;
            catalog.Clear();
            foreach (var type in types) catalog[type.Name] = type;
            FillToolbox();
            ShowWidget();
            Log($"Connected: {types.Length} native widget types.");
        }
        catch (Exception e) { Log("Renderer: " + e.Message); }
        finally { rendering = false; renderPending = false; ScheduleRender(); }
    }
    private async Task RenderAsync()
    {
        if (projectClosing || projectSwitching || IsDisposed) return;
        if (rendering || resourceMaintenance) { renderPending = true; return; }
        if (current == null && galleryType == null) return;
        if (galleryType == null && current != null && !IsUi(current.Path) && !IsCss(current.Path)) return;
        if (galleryType == null && current != null && IsShellStylesheet(current.Path)) return;
        rendering = true;
        var version = revision;
        using var preparation = new CancellationTokenSource();
        previewPreparation = preparation;
        try
        {
            var client = await GetRendererAsync();
            if (version != revision || IsDisposed || projectClosing) return;
            if (catalog.Count == 0)
            {
                var types = await client.RequestAsync<WidgetType[]>(new { method = "catalog", nativeControls });
                if (IsDisposed || projectClosing) return;
                foreach (var type in types) catalog[type.Name] = type;
                FillToolbox();
            }
            if (version != revision || IsDisposed || projectClosing) return;
            var gtk3 = toolkit.SelectedIndex == 1;
            var previewDoc = current != null && IsUi(current.Path) ? current : open.LastOrDefault(d => IsUi(d.Path));
            var xml = galleryType != null ? (galleryMatrix ? GalleryDocuments.Matrix(galleryType, gtk3) : SingleWidgetXml(galleryType, gtk3)) : previewDoc?.Text ?? (gtk3 ? SingleWidgetXml("GtkButton", true) : File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "widget-gallery.ui")));
            var design = galleryType == null ? PreviewData(previewDoc) : new DesignPreview();
            var expandTemplates = galleryType == null && previewDoc != null && (projectProfile?.ExpandTemplates ?? expandLooseTemplates);
            string[] templateFiles = expandTemplates ? projectResources?.Files.ToArray() ?? [] : [];
            SourceDocument[] drafts = expandTemplates ? open.Select(doc => new SourceDocument(doc.Path, doc.Text)).ToArray() : [];
            var activePath = previewDoc?.Path;
            var activeStyles = PreviewThemeSheets(scheme.SelectedIndex == 1);
            var highContrast = settings.PreviewHighContrast;
            // Only immutable source snapshots leave the UI thread. Re-read imports on every render.
            var prepared = await Task.Run(() =>
            {
                var warnings = new List<string>();
                PreviewTemplate[] templates = expandTemplates ? PreviewTemplates.Discover(templateFiles, drafts, activePath, gtk3, warnings.Add, preparation.Token) : [];
                var sources = new CssSourceIndex(highContrast ? activeStyles.Where(s => !s.NativeBase) : activeStyles, cache: previewCssCache, cancellation: preparation.Token);
                return (Templates: templates, Sources: sources, Warnings: warnings);
            }, preparation.Token);
            if (version != revision || IsDisposed || projectClosing) return;
            foreach (var warning in prepared.Warnings) Log(warning);
            if (current != null && Path.GetExtension(current.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase) && ActiveTheme == null) Log("Configure a Sass theme entry or use Theme > Compile SCSS preview.");
            status.Text = "Rendering native GTK...";
            var result = await client.RequestAsync<RenderFrame>(new { method = "render", xml, templates = prepared.Templates, designValues = design.Values, simulateBindings = design.SimulateBindings, popupKey = galleryType == null ? SelectedPopup(previewDoc) : null, rootKey = galleryType == null && previewDoc == current ? RootKey(selection) : null, styles = activeStyles, themeName = InstalledTheme(gtk3 ? 3 : 4), resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision, adapters, nativeControls, nativeSamples, state = galleryState, matrix = galleryMatrix, gallery = galleryType != null, rtl = rightToLeftPreview, dark = scheme.SelectedIndex == 1, textScale = TextScale, highContrast = settings.PreviewHighContrast, width = int.TryParse(previewWidth.Text, out var w) ? w : 800, height = int.TryParse(previewHeight.Text, out var h) ? h : 600 });
            if (version != revision || IsDisposed || projectClosing) return;
            inspectedSources = prepared.Sources;
            focusTrace.Clear();
            ApplyFrame(result);
        }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested) { }
        catch (Exception e) { if (version == revision && !IsDisposed && !projectClosing) { Log("Preview: " + e.Message); frame = null; canvas.LayoutEditingEnabled = false; canvas.SetFrame(null); } }
        finally
        {
            previewPreparation = null;
            rendering = false;
            if (renderPending && !IsDisposed && !projectClosing)
            {
                renderPending = false;
                debounce.Stop();
                debounce.Start();
            }
        }
    }
    private static string SingleWidgetXml(string type, bool gtk3)
    {
        var node = new XElement("object", new XAttribute("class", type), new XAttribute("id", "sample"));
        if (type is "GtkButton" or "GtkLabel" or "GtkCheckButton" or "GtkToggleButton") node.Add(new XElement("property", new XAttribute("name", "label"), type));
        if (type == "GtkEntry") node.Add(new XElement("property", new XAttribute("name", "placeholder-text"), "Sample input"));
        if (type == "GtkProgressBar") node.Add(new XElement("property", new XAttribute("name", "fraction"), "0.6"));
        if (type == "GtkSwitch") node.Add(new XElement("property", new XAttribute("name", "active"), "true"));
        if (type == "GtkListBox")
            for (var index = 1; index <= 4; index++) node.Add(new XElement("child", new XElement("object", new XAttribute("class", "GtkLabel"), new XElement("property", new XAttribute("name", "label"), $"Sample item {index}"))));
        return new XElement("interface", new XElement("requires", new XAttribute("lib", gtk3 ? "gtk+" : "gtk"), new XAttribute("version", gtk3 ? "3.24" : "4.0")), node).ToString();
    }
    private void ApplyFrame(RenderFrame result)
    {
        frame = result;
        frameRevision = revision;
        canvas.LayoutEditingEnabled = galleryType == null && ui != null && current != null && IsUi(current.Path);
        canvas.SetFrame(result);
        if (galleryType == null) ShowWidget();
        else { canvas.SelectedKey = null; canvas.SelectedKeys = []; canvas.Invalidate(); }
        foreach (var warning in result.Warnings) { AddProblem(warning); Log(warning); }
        if (result.Quality is { } quality)
        {
            if (focusTrace.Count == 0 || focusTrace[^1] != (quality.FocusKey ?? "(none)"))
            {
                focusTrace.Add(quality.FocusKey ?? "(none)");
                if (focusTrace.Count > 500) focusTrace.RemoveAt(0);
            }
            status.Text = $"GTK · {result.Width} × {result.Height} logical · {quality.PixelWidth} × {quality.PixelHeight} px · {quality.Scale}× · text {quality.TextScale}% · {(quality.HighContrast ? "high contrast" : "standard contrast")}";
        }
        else status.Text = $"Native preview · {result.Width} × {result.Height} · {result.Widgets.Length} widgets";
    }
    private async Task ForwardInputAsync(object request)
    {
        if (projectClosing || projectSwitching || resourceMaintenance || renderer == null || rendering || frame == null || frameRevision != revision) return;
        using var consumer = PreviewConsumer();
        // The renderer client serializes press/release messages in order.
        var version = revision;
        try { var result = await renderer.RequestAsync<RenderFrame>(request); if (version == revision && !IsDisposed && !projectClosing) ApplyFrame(result); }
        catch (Exception e) { if (!projectClosing && version == revision) Log("Input: " + e.Message); }
    }
}
