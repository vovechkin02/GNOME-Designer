using System.Text.Json;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly List<string> focusTrace = [];
    private int DisplayScale => settings.PreviewScale == 2 ? 2 : 1;
    private int TextScale => Math.Clamp(settings.PreviewTextScale, 100, 200);

    private void AddAccessibilityProperties(PropertyModel model, XElement node, string kind)
    {
        var document = ui!;
        if (!catalog.ContainsKey(kind) && !fallback.Contains(kind) && !adapters.ContainsKey(kind)) return;
        foreach (var field in new[] { "label", "description" })
            model.Add("Accessible " + field, "Accessibility (source)", "Explicit accessible text; empty removes the literal property. Relations are preserved.",
                () => document.GetAccessibleText(node, field), value => document.SetAccessibleText(node, field, value));
        var labelIds = document.Objects.Where(n => n != node && UiDocument.EffectiveType(n) == "GtkLabel" && UiDocument.IdOf(n).Length > 0).Select(UiDocument.IdOf).Distinct().ToArray();
        model.Add("Labelled by", "Accessibility (source)", "Single source relation to an existing GtkLabel ID. Empty removes it; complex relations remain source-only.", () => document.GetLabelRelation(node), value => document.SetLabelRelation(node, value), ["", .. labelIds]);
    }

    private void ConfigurePreviewQuality()
    {
        using var dialog = new Form { Text = "GTK preview display settings", Width = 475, Height = 300, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        var scale = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        scale.Items.AddRange(["1× (100%)", "2× (200%)"]); scale.SelectedIndex = DisplayScale - 1;
        var text = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 100, Maximum = 200, Increment = 25, Value = TextScale };
        var contrast = new CheckBox { Text = "Request high contrast", Checked = settings.PreviewHighContrast, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Native display scale", AutoSize = true }, 0, 0); layout.Controls.Add(scale, 1, 0);
        layout.Controls.Add(new Label { Text = "Text DPI (%)", AutoSize = true }, 0, 1); layout.Controls.Add(text, 1, 1);
        layout.Controls.Add(contrast, 0, 2); layout.SetColumnSpan(contrast, 2);
        var note = new Label { Text = "X11 uses integer device scales. Text DPI affects point-based fonts; fixed pixel CSS may not scale. Custom CSS can override the high-contrast theme.", Dock = DockStyle.Fill, AutoSize = true };
        layout.Controls.Add(note, 0, 3); layout.SetColumnSpan(note, 2);
        var apply = new Button { Text = "Apply", DialogResult = DialogResult.OK, Dock = DockStyle.Right, AutoSize = true };
        layout.Controls.Add(apply, 1, 4); dialog.AcceptButton = apply; dialog.Controls.Add(layout);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        settings.PreviewScale = scale.SelectedIndex + 1; settings.PreviewTextScale = (int)text.Value; settings.PreviewHighContrast = contrast.Checked;
        ScheduleRender();
    }

    private bool CurrentQualityFrame => frame?.Quality != null && frameRevision == revision && !rendering;

    private void ToggleFocusOverlay()
    {
        canvas.ShowFocusOverlay = !canvas.ShowFocusOverlay;
        canvas.Invalidate();
    }

    private async Task StepFocusAsync(bool backwards)
    {
        using var consumer = PreviewConsumer();
        if (!CurrentQualityFrame) { Log("Render a current GTK preview first."); return; }
        canvas.ShowFocusOverlay = true;
        await ForwardInputAsync(new { method = "input", kind = "focus-step", backwards });
        canvas.Invalidate();
    }

    private void ShowFocusTrace()
    {
        if (!CurrentQualityFrame) { Log("Render a current GTK preview first."); return; }
        ShowText("Observed native focus transitions", "Use Focus next / previous to walk keyboard focus. Repeated unchanged targets are not counted; this is not a complete tab-order or trap audit.\r\n\r\n" +
            string.Join(Environment.NewLine, focusTrace.Select((key, index) => $"{index + 1}. {key}  {frame!.Widgets.FirstOrDefault(w => w.Key == key)?.Type}")));
    }

    private void AuditAccessibility()
    {
        var native = CurrentQualityFrame ? frame : null;
        if (native == null && ui == null) { Log("Open a UI file or render a GTK preview before running the accessibility audit."); return; }
        var findings = native == null ? new List<QualityFinding>() : PreviewQualityAudit.Inspect(native, inspectedSources).ToList();
        if (ui != null && galleryType == null) findings.AddRange(PreviewQualityAudit.InspectSource(ui, native?.Widgets.Select(w => w.Key) ?? []));
        using var dialog = new Form { Text = "Accessibility and visual quality review", Width = 1150, Height = 620, StartPosition = FormStartPosition.CenterParent };
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false };
        grid.Columns.Add("key", "Widget"); grid.Columns.Add("level", "Evidence"); grid.Columns.Add("check", "Check"); grid.Columns.Add("detail", "Finding");
        grid.Columns[0].Width = 85; grid.Columns[1].Width = 85; grid.Columns[2].Width = 150; grid.Columns[3].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        foreach (var finding in findings) { var index = grid.Rows.Add(finding.Key, finding.Level, finding.Check, finding.Detail); grid.Rows[index].Tag = finding; }
        string? selectedKey = null;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && grid.Rows[e.RowIndex].Tag is QualityFinding finding && finding.Key.Length > 0 && galleryType == null && ui?.FindKey(finding.Key) != null) { selectedKey = finding.Key; dialog.DialogResult = DialogResult.OK; } };
        var export = new Button { Text = "Export JSON", AutoSize = true, Dock = DockStyle.Right };
        export.Click += (_, _) => Safe(() => { using var save = new SaveFileDialog { Filter = "Quality report|*.json" }; if (save.ShowDialog(dialog) == DialogResult.OK) File.WriteAllText(save.FileName, JsonSerializer.Serialize(new { Quality = native?.Quality, findings, focusTrace = native == null ? Array.Empty<string>() : focusTrace.ToArray() }, new JsonSerializerOptions { WriteIndented = true })); });
        var note = new Label { Text = $"{findings.Count} findings. Double-click a widget finding to select it. Contrast values are estimates, not WCAG certification; GTK4 names are hints rather than AT-SPI results.", Dock = DockStyle.Top, Height = 48, Padding = new Padding(6) };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 40 }; footer.Controls.Add(export);
        dialog.Controls.Add(grid); dialog.Controls.Add(footer); dialog.Controls.Add(note);
        if (dialog.ShowDialog(this) == DialogResult.OK && selectedKey != null) SelectWidget(selectedKey);
    }

    private void ContrastCalculator()
    {
        using var dialog = new Form { Text = "Opaque sRGB contrast calculator", Width = 500, Height = 310, StartPosition = FormStartPosition.CenterParent };
        var fg = Color.Black; var bg = Color.White;
        if (frame?.Widgets.FirstOrDefault(w => w.Key == selection) is { } widget && PreviewQualityAudit.TryColor(widget.Accessibility?.TextForeground ?? widget.Foreground, out var initial) && initial.Alpha == 255)
            fg = Color.FromArgb(initial.Red, initial.Green, initial.Blue);
        var foreground = new Button { Dock = DockStyle.Top, Height = 36 };
        var background = new Button { Dock = DockStyle.Top, Height = 36 };
        var large = new CheckBox { Text = "Large text (24px regular or 18.67px bold)", Dock = DockStyle.Top, Height = 30 };
        var result = new Label { Dock = DockStyle.Fill, Padding = new Padding(10) };
        var sample = new Label { Dock = DockStyle.Top, Height = 45, TextAlign = ContentAlignment.MiddleCenter, Text = "Sample text" };
        void Update()
        {
            foreground.Text = $"Foreground: #{fg.R:X2}{fg.G:X2}{fg.B:X2}"; background.Text = $"Background: #{bg.R:X2}{bg.G:X2}{bg.B:X2}";
            sample.ForeColor = fg; sample.BackColor = bg;
            var ratio = new ThemeColor(fg.R, fg.G, fg.B).ContrastWith(new(bg.R, bg.G, bg.B))!.Value;
            var aa = large.Checked ? 3 : 4.5; var aaa = large.Checked ? 4.5 : 7;
            result.Text = $"{ratio:F2}:1\r\nAA {aa}:1 — {(ratio >= aa ? "meets" : "below")}\r\nAAA {aaa}:1 — {(ratio >= aaa ? "meets" : "below")}\r\nNon-text reference: 3:1 (where applicable).\r\nOpaque color pair only; no source is changed.";
        }
        foreground.Click += (_, _) => { using var picker = new ColorDialog { Color = fg, FullOpen = true }; if (picker.ShowDialog(dialog) == DialogResult.OK) { fg = picker.Color; Update(); } };
        background.Click += (_, _) => { using var picker = new ColorDialog { Color = bg, FullOpen = true }; if (picker.ShowDialog(dialog) == DialogResult.OK) { bg = picker.Color; Update(); } };
        large.CheckedChanged += (_, _) => Update();
        dialog.Controls.Add(result); dialog.Controls.Add(sample); dialog.Controls.Add(large); dialog.Controls.Add(background); dialog.Controls.Add(foreground); Update(); dialog.ShowDialog(this);
    }

    private async Task CompareQualityAsync()
    {
        using var consumer = PreviewConsumer();
        if (!CurrentQualityFrame) { Log("Render a current GTK preview first."); return; }
        var version = revision;
        var selectedDoc = current != null && IsUi(current.Path) ? current : open.LastOrDefault(d => IsUi(d.Path));
        var gtk3 = toolkit.SelectedIndex == 1;
        var xml = galleryType != null ? (galleryMatrix ? GalleryDocuments.Matrix(galleryType, gtk3) : SingleWidgetXml(galleryType, gtk3)) : selectedDoc?.Text ?? (gtk3 ? SingleWidgetXml("GtkButton", true) : File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "widget-gallery.ui")));
        var root = galleryType == null && selectedDoc == current ? RootKey(selection) : null;
        var design = galleryType == null ? PreviewData(selectedDoc) : new DesignPreview();
        var templates = galleryType == null ? TemplateSources(selectedDoc, gtk3) : [];
        var popup = galleryType == null ? SelectedPopup(selectedDoc) : null;
        var dark = scheme.SelectedIndex == 1; var sheets = PreviewThemeSheets(dark); var themeName = InstalledTheme(toolkit.SelectedIndex == 1 ? 3 : 4); var resourceSnapshot = PreviewResources; var fontSnapshot = PreviewFonts; var iconSnapshot = PreviewIconPaths; var iconThemeSnapshot = PreviewIconTheme; var resourceIconSnapshot = PreviewResourceIconPaths; var adapterSnapshot = new Dictionary<string, string>(adapters); var controls = nativeControls.ToArray(); var rtl = rightToLeftPreview; var state = galleryState; var matrix = galleryMatrix; var gallery = galleryType != null; var distro = distribution.Text.Trim();
        var width = frame!.Quality!.RequestedWidth; var height = frame.Quality.RequestedHeight;
        var variants = new[] { (Name: "Standard", Scale: 1, Text: 100, W: width, H: height, High: false), (Name: "HiDPI", Scale: 2, Text: 100, W: width, H: height, High: false), (Name: "Large text", Scale: 1, Text: 200, W: width, H: height, High: false), (Name: "Compact / high contrast", Scale: 1, Text: 150, W: Math.Min(width, 480), H: Math.Min(height, 360), High: true) };
        try
        {
            using var dialog = new Form { Text = "Native display and text-scale matrix", Width = 1200, Height = 820, StartPosition = FormStartPosition.CenterParent };
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); table.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            dialog.Controls.Add(table);
            foreach (var variant in variants)
            {
                if (IsDisposed || version != revision) return;
                status.Text = "Rendering " + variant.Name + "...";
                await using var worker = new RendererClient(distro, gtk3 ? 3 : 4, variant.Scale, variant.High);
                var result = await worker.RequestAsync<RenderFrame>(new { method = "render", xml, templates, designValues = design.Values, simulateBindings = design.SimulateBindings, popupKey = popup, rootKey = root, styles = sheets, themeName, resources = resourceSnapshot, fonts = fontSnapshot, iconPaths = iconSnapshot, resourceIconPaths = resourceIconSnapshot, iconTheme = iconThemeSnapshot, adapters = adapterSnapshot, nativeControls = controls, nativeSamples, state, matrix, gallery, rtl, dark, width = variant.W, height = variant.H, textScale = variant.Text, highContrast = variant.High });
                if (IsDisposed || version != revision) return;
                var cell = new Panel { Dock = DockStyle.Fill }; var preview = new PreviewCanvas { Dock = DockStyle.Fill, ReadOnlySelection = true }; preview.SetFrame(result);
                var checks = PreviewQualityAudit.Inspect(result, new CssSourceIndex(variant.High ? sheets.Where(s => !s.NativeBase) : sheets));
                var caption = new Label { Dock = DockStyle.Top, Height = 42, Text = $"{variant.Name}: {result.Width} × {result.Height} logical; {result.Quality?.PixelWidth} × {result.Quality?.PixelHeight} px; text {result.Quality?.TextScale}%; high contrast {result.Quality?.HighContrast}; {checks.Count} findings" };
                var inspect = new Button { Text = "Review findings", Dock = DockStyle.Bottom, Height = 30 }; inspect.Click += (_, _) => ShowText(variant.Name, string.Join(Environment.NewLine, checks.Select(c => $"{c.Key} {c.Level} {c.Check}: {c.Detail}")));
                cell.Controls.Add(preview); cell.Controls.Add(caption); cell.Controls.Add(inspect); table.Controls.Add(cell);
            }
            dialog.ShowDialog(this);
        }
        catch (Exception e) { if (!IsDisposed) Log("Display matrix: " + e.Message); }
    }
}
