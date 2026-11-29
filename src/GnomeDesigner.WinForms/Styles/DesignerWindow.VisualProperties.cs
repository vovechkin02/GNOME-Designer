using System.Drawing.Design;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private CssEngine CurrentCssEngine => current != null && ThemeAssignment(current.Path) is { } assignment ? assignment.Engine switch { ThemeEngine.Gtk3 => CssEngine.Gtk3, ThemeEngine.Gtk4 => CssEngine.Gtk4, ThemeEngine.Shell or ThemeEngine.Gdm => CssEngine.Shell, _ => toolkit.SelectedIndex == 1 ? CssEngine.Gtk3 : CssEngine.Gtk4 } : current != null && IsShellStylesheet(current.Path) ? CssEngine.Shell : toolkit.SelectedIndex == 1 ? CssEngine.Gtk3 : CssEngine.Gtk4;

    private UITypeEditor? CssEditor(string property, string value)
    {
        if (VisualCssValue.Parse(property, value) == null) return null;
        return new CssStructuredEditor(property, CurrentCssEngine == CssEngine.Shell || Path.GetExtension(current?.Path ?? "").Equals(".scss", StringComparison.OrdinalIgnoreCase) ? null : css => RenderStyleSampleAsync($"#designer-value-sample {{ {property}: {css}; }}"));
    }

    private async Task<RenderFrame> RenderStyleSampleAsync(string css)
    {
        using var consumer = PreviewConsumer();
        var gtk3 = toolkit.SelectedIndex == 1;
        var dark = scheme.SelectedIndex == 1;
        var sheets = PreviewThemeSheets(dark).Append(new CssProviderSource("", css, 1000, "Visual CSS sample")).ToArray();
        var xml = $"<interface><requires lib='{(gtk3 ? "gtk+" : "gtk")}' version='{(gtk3 ? "3.24" : "4.0")}'/><object class='GtkButton' id='sample'><property name='name'>designer-value-sample</property><property name='label'>Sample Aa 123</property><property name='halign'>center</property><property name='valign'>center</property><property name='width-request'>160</property><property name='height-request'>70</property></object></interface>";
        await using var worker = new RendererClient(distribution.Text.Trim(), gtk3 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
        return await worker.RequestAsync<RenderFrame>(new { method = "render", xml, width = 360, height = 240, styles = sheets, themeName = InstalledTheme(gtk3 ? 3 : 4), resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision, dark, textScale = TextScale, highContrast = settings.PreviewHighContrast });
    }

    private void EditVisualDeclaration()
    {
        if (current == null || !IsCss(current.Path) || selectedRule < 0) return;
        var target = current; var before = target.Text; var css = new Stylesheet(target);
        if (selectedRule >= css.Rules.Count) return;
        var rule = css.Rules[selectedRule]; var selected = properties.SelectedGridItem?.PropertyDescriptor?.Name;
        var display = 0;
        var declaration = rule.Declarations.FirstOrDefault(d => (rule.Declarations.Count(x => x.Name == d.Name) > 1 ? $"{d.Name} ({++display})" : d.Name) == selected);
        if (declaration == null) { Log("Select a declaration in the CSS PropertyGrid first."); return; }
        var value = CssStructuredEditor.Edit(declaration.Name, declaration.Value, CurrentCssEngine == CssEngine.Shell || Path.GetExtension(target.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase) ? null : v => RenderStyleSampleAsync($"#designer-value-sample {{ {declaration.Name}: {v}; }}"), this);
        if (value == declaration.Value) return;
        if (target != current || target.Text != before) throw new InvalidOperationException("Stylesheet changed during editing.");
        target.EnsureUnchangedOnDisk(); css.Set(declaration, value);
    }

    private void EditAnimation()
    {
        if (current == null || !IsCss(current.Path)) return;
        if (CurrentCssEngine == CssEngine.Shell || Path.GetExtension(current.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The native GTK keyframe editor requires a GTK CSS file.");
        var target = current; var before = target.Text;
        using var window = new CssAnimationWindow(target, CurrentCssEngine, RenderStyleSampleAsync);
        if (window.ShowDialog(this) != DialogResult.OK || window.Result == before) return;
        if (target != current || target.Text != before) throw new InvalidOperationException("Stylesheet changed during editing.");
        target.EnsureUnchangedOnDisk(); target.Change(window.Result);
    }

    private UITypeEditor? AssetPropertyEditor(WidgetProperty property)
    {
        if (property.Type != "gchararray") return null;
        if (property.Name is "icon-name" or "primary-icon-name" or "secondary-icon-name") return new DelegateValueEditor(value => PickAssetValue(property.Name, value, true));
        if (property.Name == "resource" && projectResources != null) return new DelegateValueEditor(value => PickAssetValue(property.Name, value, false));
        if (property.Name is "file" or "filename") return new DelegateValueEditor(value =>
        {
            using var picker = new OpenFileDialog { Filter = "Visual assets|*.png;*.jpg;*.jpeg;*.svg;*.webp;*.gif;*.ico|All files|*.*", FileName = value, CheckFileExists = true };
            if (picker.ShowDialog(this) != DialogResult.OK || current == null || !Path.IsPathRooted(current.Path)) return null;
            var relative = Path.GetRelativePath(Path.GetDirectoryName(current.Path)!, picker.FileName);
            if (Path.IsPathRooted(relative)) { MessageBox.Show(this, "Select an asset on the same drive as the UI source or use a compiled resource URI."); return null; }
            return MessageBox.Show(this, "Store this source-relative Linux path? The application's runtime working directory must resolve it. Use a resource URI for portable bundled assets.\n" + relative.Replace('\\', '/'), Text, MessageBoxButtons.OKCancel) == DialogResult.OK ? relative.Replace('\\', '/') : null;
        });
        return null;
    }

    private string? PickAssetValue(string property, string value, bool icons)
    {
        using var consumer = PreviewConsumer();
        var gtk3 = toolkit.SelectedIndex == 1; var distro = distribution.Text.Trim(); var dark = scheme.SelectedIndex == 1;
        async Task<string[]> LoadIcons()
        {
            using var iconConsumer = PreviewConsumer();
            await using var worker = new RendererClient(distro, gtk3 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
            return await worker.RequestAsync<string[]>(new { method = "icons", resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision });
        }
        async Task<RenderFrame> RenderIcon(string name)
        {
            using var iconConsumer = PreviewConsumer();
            var xml = new System.Xml.Linq.XElement("interface", new System.Xml.Linq.XElement("object", new System.Xml.Linq.XAttribute("class", "GtkImage"), new System.Xml.Linq.XAttribute("id", "icon"), new System.Xml.Linq.XElement("property", new System.Xml.Linq.XAttribute("name", "icon-name"), name), new System.Xml.Linq.XElement("property", new System.Xml.Linq.XAttribute("name", "pixel-size"), "64"))).ToString();
            await using var worker = new RendererClient(distro, gtk3 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
            return await worker.RequestAsync<RenderFrame>(new { method = "render", xml, gallery = true, width = 160, height = 160, resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision, dark });
        }
        var resources = projectResources?.Entries.Where(e => e.File != null).Select(e => e.Uri).Distinct().Order().ToArray() ?? [];
        using var dialog = new AssetPickerWindow(icons ? "Select native GTK icon" : "Select project resource", icons ? [] : resources, property, icons ? RenderIcon : null, icons ? LoadIcons : null, true, value);
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedValue : null;
    }
}
