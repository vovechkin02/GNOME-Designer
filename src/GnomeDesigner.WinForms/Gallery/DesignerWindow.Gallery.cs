using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Open a separate native gallery without changing the current document or preview.</summary>
    private async Task OpenControlGalleryAsync()
    {
        using var consumer = PreviewConsumer();
        try
        {
            var fixtures = ControlGallery.Load(Path.Combine(AppContext.BaseDirectory, "samples", "gallery", "catalog.json"));
            var distro = distribution.Text.Trim();
            var profile = projectProfile;
            var native = nativeControls.ToArray();
            var resources = PreviewResources; var fonts = PreviewFonts; var iconPaths = PreviewIconPaths; var resourceIconPaths = PreviewResourceIconPaths; var iconTheme = PreviewIconTheme;
            var sheets = new Dictionary<(int, bool), CssProviderSource[]>();
            foreach (var kind in new[] { 3, 4 })
                foreach (var dark in new[] { false, true }) sheets[(kind, dark)] = PreviewThemeSheets(dark, kind);
            var themes = new Dictionary<int, string> { [3] = InstalledTheme(3), [4] = InstalledTheme(4) };
            var adapterSnapshot = new Dictionary<string, string>(adapters);
            var assets = assetRevision;
            object Request(GalleryRenderOptions options)
            {
                if (options.Catalog) return new { method = "catalog", nativeControls = native };
                return new { method = "render", xml = options.Xml, gallery = true, galleryItems = options.Items, galleryScene = options.Scene, galleryOpenMenu = options.OpenMenu, state = options.State, dark = options.Dark, rtl = options.Rtl, textScale = options.TextScale, highContrast = options.HighContrast, width = options.Width, height = options.Height, styles = sheets[(options.Toolkit, options.Dark)], themeName = themes[options.Toolkit], resources, fonts, iconPaths, resourceIconPaths, iconTheme, assetRevision = assets, adapters = adapterSnapshot, nativeControls = native };
            }
            using var dialog = new ControlGalleryWindow(fixtures, profile?.GalleryData ?? settings.GalleryData, toolkit.SelectedIndex == 1 ? 3 : 4, scheme.SelectedIndex == 1, DisplayScale, TextScale, settings.PreviewHighContrast, toolbox.SelectedItem as string, (kind, scale, high) => new RendererClient(distro, kind, scale, high), Request);
            try { dialog.ShowDialog(this); }
            finally { await dialog.ReleaseAsync(); }
            if (dialog.SavedData is { } data)
            {
                if (profile != null && ReferenceEquals(projectProfile, profile)) { profile.GalleryData = data; PersistProject(true); }
                else if (profile == null) { settings.GalleryData = data; settings.Save(); }
            }
        }
        catch (Exception error) { Log("Control gallery: " + error.Message); }
    }
}
