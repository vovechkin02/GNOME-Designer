using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private static readonly JsonSerializerOptions QualityJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Read the live assistive-technology tree without invoking any accessible actions.</summary>
    private async Task InspectAtspiAsync()
    {
        using var consumer = PreviewConsumer();
        if (!CurrentQualityFrame || renderer == null) { Log("Render a current GTK preview first."); return; }
        var version = revision;
        var worker = renderer;
        try
        {
            var report = await worker.RequestAsync<AccessibleTree>(new { method = "inspect-accessibility" });
            if (IsDisposed || version != revision || renderer != worker) return;
            using var dialog = new Form { Text = "Native AT-SPI accessibility tree", Width = 1040, Height = 650, StartPosition = FormStartPosition.CenterParent };
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
            var details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
            var entries = new Dictionary<string, TreeNode>(StringComparer.Ordinal);
            foreach (var node in report.Nodes)
            {
                var item = new TreeNode($"{node.Role} — {node.Name} [{node.Path}]") { Tag = node };
                var slash = node.Path.LastIndexOf('/');
                if (slash >= 0 && entries.TryGetValue(node.Path[..slash], out var parent)) parent.Nodes.Add(item);
                else tree.Nodes.Add(item);
                entries[node.Path] = item;
            }
            tree.AfterSelect += (_, _) =>
            {
                if (tree.SelectedNode?.Tag is AccessibleNode node) details.Text = JsonSerializer.Serialize(node, QualityJson);
            };
            string? selectedKey = null;
            tree.NodeMouseDoubleClick += (_, e) =>
            {
                if (e.Node.Tag is AccessibleNode { WidgetKey: { } key } && galleryType == null && ui?.FindKey(key) != null)
                {
                    selectedKey = key;
                    dialog.DialogResult = DialogResult.OK;
                }
            };
            split.Panel1.Controls.Add(tree); split.Panel2.Controls.Add(details);
            var export = new Button { Text = "Export JSON", Dock = DockStyle.Bottom, Height = 34 };
            export.Click += (_, _) => Safe(() => { using var save = new SaveFileDialog { Filter = "JSON report|*.json" }; if (save.ShowDialog(dialog) == DialogResult.OK) File.WriteAllText(save.FileName, JsonSerializer.Serialize(report, QualityJson)); });
            var note = new Label { Dock = DockStyle.Top, Height = 65, Text = $"AT-SPI status: {report.Status}; {report.Nodes.Length} nodes. Names/roles/states/relations/actions are read from the native bus. Double-click mapped IDs to select source widgets. Unmapped nodes are not guessed.\r\n{string.Join("; ", report.Errors.Take(3))}" };
            dialog.Controls.Add(split); dialog.Controls.Add(export); dialog.Controls.Add(note);
            dialog.Shown += (_, _) => split.SplitterDistance = Math.Min(420, split.Width / 2);
            if (tree.Nodes.Count > 0) { tree.Nodes[0].Expand(); tree.SelectedNode = tree.Nodes[0]; }
            else details.Text = JsonSerializer.Serialize(report, QualityJson);
            if (dialog.ShowDialog(this) == DialogResult.OK && selectedKey != null) SelectWidget(selectedKey);
        }
        catch (Exception error) { if (!IsDisposed) Log("AT-SPI: " + error.Message); }
    }

    /// <summary>Compare actual perimeter pixels before and after native Tab traversal.</summary>
    private async Task ProbeFocusAsync()
    {
        using var consumer = PreviewConsumer();
        if (!CurrentQualityFrame || renderer == null) { Log("Render a current GTK preview first."); return; }
        var version = revision;
        var worker = renderer;
        try
        {
            var probe = await worker.RequestAsync<FocusProbe>(new { method = "probe-focus", includeBefore = true });
            if (IsDisposed || version != revision || renderer != worker) return;
            ApplyFrame(probe.Frame);
            ShowFocusComparison(probe);
        }
        catch (Exception error) { if (!IsDisposed) Log("Focus measurement: " + error.Message); }
    }

    private void ShowFocusComparison(FocusProbe probe)
    {
        using var dialog = new Form { Text = "Native focus perimeter measurement", Width = 1080, Height = 700, StartPosition = FormStartPosition.CenterParent };
        using var beforeStream = new MemoryStream(Convert.FromBase64String(probe.BeforePng ?? probe.Frame.Png));
        using var afterStream = new MemoryStream(Convert.FromBase64String(probe.Frame.Png));
        using var beforeImage = Image.FromStream(beforeStream);
        using var afterImage = Image.FromStream(afterStream);
        var comparisons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        comparisons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        comparisons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        Panel Capture(string caption, Image image)
        {
            var panel = new Panel { Dock = DockStyle.Fill };
            panel.Controls.Add(new PictureBox { Dock = DockStyle.Fill, Image = image, SizeMode = PictureBoxSizeMode.Zoom });
            panel.Controls.Add(new Label { Dock = DockStyle.Top, Height = 24, Text = caption });
            return panel;
        }
        comparisons.Controls.Add(Capture("Before Tab", beforeImage), 0, 0);
        comparisons.Controls.Add(Capture("After Tab", afterImage), 1, 0);
        var note = new TextBox { Dock = DockStyle.Bottom, Height = 200, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = "Changed perimeter pixels are compared at the same coordinates. This is not WCAG certification: verify that the changed pixels belong to the actual focus indicator.\r\n\r\n" + JsonSerializer.Serialize(probe.Measurement, QualityJson) };
        dialog.Controls.Add(comparisons);
        dialog.Controls.Add(note);
        dialog.ShowDialog(this);
    }

    /// <summary>Sample two original capture pixels instead of modeled stylesheet colors.</summary>
    private void SampleRenderedContrast()
    {
        if (!CurrentQualityFrame || frame == null) { Log("Render a current GTK preview first."); return; }
        using var stream = new MemoryStream(Convert.FromBase64String(frame.Png));
        using var original = Image.FromStream(stream);
        using var image = new Bitmap(original);
        using var dialog = new Form { Text = "Rendered pixel contrast", Width = 980, Height = 720, StartPosition = FormStartPosition.CenterParent };
        var picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = image, Cursor = Cursors.Cross };
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        viewport.Controls.Add(picture);
        var actualSize = new CheckBox { Text = "Actual physical pixels (1:1, scroll to sample)", Dock = DockStyle.Bottom, Height = 30 };
        actualSize.CheckedChanged += (_, _) =>
        {
            picture.Dock = actualSize.Checked ? DockStyle.None : DockStyle.Fill;
            picture.SizeMode = actualSize.Checked ? PictureBoxSizeMode.Normal : PictureBoxSizeMode.Zoom;
            if (actualSize.Checked) { picture.Location = Point.Empty; picture.Size = image.Size; }
            else viewport.AutoScrollPosition = Point.Empty;
        };
        var readout = new Label { Dock = DockStyle.Bottom, Height = 96, Padding = new Padding(8), Text = "Click a foreground pixel, then a background pixel. Samples come from the original physical PNG, not the scaled picture. Prefer solid glyph interiors; antialiasing and image content can affect the ratio." };
        var reset = new Button { Text = "Reset samples", Dock = DockStyle.Bottom, Height = 30 };
        (ThemeColor Color, int X, int Y)? first = null;
        reset.Click += (_, _) => { first = null; readout.Text = "Click a foreground pixel, then a background pixel."; };
        picture.MouseClick += (_, e) =>
        {
            if (PixelSampleMapping.Map(e.X, e.Y, picture.ClientSize.Width, picture.ClientSize.Height, image.Width, image.Height) is not { } point) return;
            var pixel = image.GetPixel(point.X, point.Y);
            var color = new ThemeColor(pixel.R, pixel.G, pixel.B, pixel.A);
            if (first == null)
            {
                first = (color, point.X, point.Y);
                readout.Text = $"Foreground {color.Hex} at ({point.X}, {point.Y}). Choose a background pixel.";
                return;
            }
            var foreground = first.Value;
            var ratio = foreground.Color.ContrastWith(color);
            readout.Text = $"Foreground {foreground.Color.Hex} ({foreground.X}, {foreground.Y}) · Background {color.Hex} ({point.X}, {point.Y})\r\n" +
                (ratio is { } r ? $"Rendered-pixel ratio: {r:F2}:1. References: normal text 4.5:1; large text / applicable non-text 3:1. Not an automatic conformance result." : "Nonopaque pixel; contrast cannot be determined without a known compositing background.");
            first = null;
        };
        dialog.Controls.Add(viewport); dialog.Controls.Add(actualSize); dialog.Controls.Add(reset); dialog.Controls.Add(readout);
        dialog.ShowDialog(this);
    }

    /// <summary>Run actual Wayland fractional captures against a saved GTK4 UI and optional stylesheet.</summary>
    private async Task QualifyFractionalAsync()
    {
        using var consumer = PreviewConsumer();
        using var source = new OpenFileDialog { Filter = "Saved GTK4 interface|*.ui", Title = "Choose GTK4 UI for fractional qualification" };
        if (source.ShowDialog(this) != DialogResult.OK) return;
        using var stylesheet = new OpenFileDialog { Filter = "Optional stylesheet|*.css", Multiselect = true, Title = "Choose saved CSS (Cancel for native default theme)" };
        string[] styles = stylesheet.ShowDialog(this) == DialogResult.OK ? stylesheet.FileNames : [];
        using var destination = new FolderBrowserDialog { Description = "Choose parent folder for fractional-scale captures" };
        if (destination.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.Combine(destination.SelectedPath, "fractional-" + Guid.NewGuid().ToString("N"));
        var script = Path.Combine(AppContext.BaseDirectory, "tools", "fractional_suite.py");
        var command = "script=\"$(wslpath -a \"$1\")\"; ui=\"$(wslpath -a \"$2\")\"; out=\"$(wslpath -a \"$3\")\"; shift 3; args=(); for p in \"$@\"; do args+=(--style \"$(wslpath -a \"$p\")\"); done; exec dbus-run-session -- /usr/bin/python3 \"$script\" \"$ui\" --output \"$out\" \"${args[@]}\"";
        try
        {
            Log(await RunWslWithTimeoutAsync(TimeSpan.FromMinutes(5), "bash", ["-c", command, "gnome-designer", script, source.FileName, path, .. styles]));
        }
        catch (Exception error) { if (!IsDisposed) Log("Fractional scale qualification: " + error.Message); }
        if (!IsDisposed && File.Exists(Path.Combine(path, "report.json"))) ShowText("Fractional scale qualification — " + path, File.ReadAllText(Path.Combine(path, "report.json")));
    }
}
