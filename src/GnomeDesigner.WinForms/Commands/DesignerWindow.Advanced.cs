using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private SplitContainer? splitView;
    private Control? sourceHome;

    private bool IsAssignable(string type, string expected)
    {
        var visited = new HashSet<string>();
        while (visited.Add(type))
        {
            if (type == expected) return true;
            if (!catalog.TryGetValue(type, out var metadata)) break;
            type = metadata.Parent;
        }
        return false;
    }

    private string? PickCssProperty()
    {
        using var form = new Form { Text = $"{CurrentCssEngine} CSS property (native validation on preview)", Width = 620, Height = 190, StartPosition = FormStartPosition.CenterParent };
        var combo = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown, Text = "background-color" };
        var definitions = VisualCatalog.For(CurrentCssEngine);
        combo.Items.AddRange(definitions.Select(p => p.Name).Cast<object>().ToArray());
        combo.AutoCompleteMode = AutoCompleteMode.SuggestAppend; combo.AutoCompleteSource = AutoCompleteSource.ListItems;
        var info = new Label { Dock = DockStyle.Top, Height = 45 };
        void Update() { var definition = definitions.FirstOrDefault(p => p.Name == combo.Text); info.Text = definition == null ? "Custom/extension property: verify with the native parser." : definition.Category + " · " + definition.Availability; }
        combo.TextChanged += (_, _) => Update(); Update();
        var button = new Button { Text = "OK", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        form.Controls.Add(info); form.Controls.Add(combo); form.Controls.Add(button); form.AcceptButton = button;
        return form.ShowDialog(this) == DialogResult.OK ? combo.Text : null;
    }

    private void ToggleSplitView()
    {
        if (splitView != null)
        {
            splitView.Panel1.Controls.Remove(canvas); splitView.Panel2.Controls.Remove(sourceEditor);
            views.TabPages[0].Controls.Add(canvas); sourceHome!.Controls.Add(sourceEditor);
            splitView.Dispose(); splitView = null; return;
        }
        sourceHome = sourceEditor.Parent;
        splitView = Split(Orientation.Horizontal, 250, 600, 500);
        views.TabPages[0].Controls.Add(splitView);
        splitView.Panel1.Controls.Add(canvas); splitView.Panel2.Controls.Add(sourceEditor);
        views.SelectedIndex = 0;
    }

    private void ToggleSelection(string key)
    {
        if (galleryType != null || ui?.FindKey(key) == null) return;
        if (selection != null && RootKey(key) != RootKey(selection)) { SelectWidget(key); return; }
        if (multiSelection.Count == 0 && selection != null) multiSelection.Add(selection);
        if (!multiSelection.Add(key)) multiSelection.Remove(key);
        selection = multiSelection.FirstOrDefault() ?? key;
        if (multiSelection.Count == 0) multiSelection.Add(key);
        ShowWidget();
    }

    private void ShowBatchProperties()
    {
        if (ui == null) return;
        var keys = multiSelection.ToArray();
        var model = new PropertyModel();
        model.Add("Selection", "Identity", "Number of selected widgets", () => keys.Length.ToString());
        foreach (var name in new[] { "margin-start", "margin-end", "margin-top", "margin-bottom", "width-request", "height-request", "halign", "valign", "hexpand", "vexpand", "visible", "sensitive" })
        {
            string[] choices = name is "halign" or "valign" ? new[] { "fill", "start", "end", "center", "baseline" } : name is "hexpand" or "vexpand" or "visible" or "sensitive" ? new[] { "true", "false" } : [];
            model.Add(name, "Layout", "Applies to all selected widgets in one undo step", () => { var values = keys.Select(k => UiDocument.Get(ui.FindKey(k)!, name) ?? "").Distinct().ToArray(); return values.Length == 1 ? values[0] : "(mixed)"; }, value => ui.SetMany(keys, name, value), choices);
        }
        properties.SelectedObject = model;
    }

    private void WrapSelection(string orientation)
    {
        if (ui == null || selection == null) return;
        selection = ui.Wrap(multiSelection.Count > 0 ? multiSelection : new[] { selection }, orientation);
        multiSelection.Clear(); multiSelection.Add(selection); RefreshDocument();
    }

    private void UnwrapSelection()
    {
        if (ui?.FindKey(selection ?? "") is not { } node) return;
        if (MessageBox.Show(this, "Remove the box wrapper? References to its ID in application code are not updated.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        selection = ui.Unwrap(node);
        multiSelection.Clear();
        RefreshDocument();
    }

    private async Task InspectNativeCssAsync()
    {
        using var consumer = PreviewConsumer();
        if (renderer == null || rendering || frame == null || selection == null || galleryType != null) return;
        var selected = selection;
        var version = revision;
        try
        {
            var dump = await renderer.RequestAsync<NativeCssDump>(new { method = "inspect-css", key = selected, recursive = true });
            if (IsDisposed || revision != version || selection != selected) return;
            ShowText("Native GTK CSS nodes and computed style (diagnostic format)", dump.Text);
        }
        catch (Exception e) { Log("Native CSS inspection: " + e.Message); }
    }

    private void FindTokenUses()
    {
        if (current == null || !IsCss(current.Path) || tokens.SelectedIndex < 0) return;
        var token = new Stylesheet(current).Tokens[tokens.SelectedIndex];
        OpenTokenWorkspace(new ThemeTokenKey(token.Name.StartsWith("--") ? ThemeTokenKind.CustomProperty : token.Name.StartsWith('$') ? ThemeTokenKind.SassVariable : ThemeTokenKind.GtkColor, token.Name));
    }

    private void ShowText(string title, string text)
    {
        using var form = new Form { Text = title, Width = 850, Height = 530, StartPosition = FormStartPosition.CenterParent };
        form.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Text = text.Length == 0 ? "No results." : text });
        form.ShowDialog(this);
    }

    private void CorrectDesign()
    {
        if (current != null) ReviewDesignAudit(false, [current]);
    }

    private void ShowGalleryMatrix()
    {
        if (toolbox.SelectedItem is not string type) return;
        galleryType = type; galleryMatrix = true; galleryState = "normal"; views.SelectedIndex = 0; ScheduleRender();
    }

    private void ChooseGalleryState()
    {
        var state = Ask("Preview state: normal, hover, active, focused, disabled, checked, selected, backdrop", galleryState);
        if (state is not ("normal" or "hover" or "active" or "focused" or "disabled" or "checked" or "selected" or "backdrop")) return;
        galleryState = state; galleryMatrix = false; ScheduleRender();
    }

    private async Task ComparePreviewAsync()
    {
        using var consumer = PreviewConsumer();
        try
        {
            if (rendering) return;
            var type = toolbox.SelectedItem as string ?? galleryType ?? "GtkButton";
            var mode = Ask("Comparison: toolkit or scheme", "scheme");
            if (mode is not ("toolkit" or "scheme")) return;
            var gtk3 = toolkit.SelectedIndex == 1;
            var leftKind = mode == "toolkit" || gtk3 ? 3 : 4;
            var rightKind = mode == "toolkit" ? 4 : gtk3 ? 3 : 4;
            var sheets = PreviewThemeSheets(false, leftKind);
            var rightSheets = PreviewThemeSheets(mode == "scheme", rightKind);
            await using var left = new RendererClient(distribution.Text.Trim(), mode == "toolkit" ? 3 : gtk3 ? 3 : 4);
            await using var right = new RendererClient(distribution.Text.Trim(), mode == "toolkit" ? 4 : gtk3 ? 3 : 4);
            var a = await left.RequestAsync<RenderFrame>(new { method = "render", xml = SingleWidgetXml(type, mode == "toolkit" || gtk3), styles = sheets, themeName = InstalledTheme(leftKind), resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, nativeControls, adapters, gallery = true, width = 420, height = 320, dark = false });
            var b = await right.RequestAsync<RenderFrame>(new { method = "render", xml = SingleWidgetXml(type, mode != "toolkit" && gtk3), styles = rightSheets, themeName = InstalledTheme(rightKind), resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, nativeControls, adapters, gallery = true, width = 420, height = 320, dark = mode == "scheme" });
            using var form = new Form { Text = mode == "toolkit" ? "GTK3 / GTK4 comparison" : "Light / dark comparison", Width = 1000, Height = 520, StartPosition = FormStartPosition.CenterParent };
            var split = Split(Orientation.Vertical, 490, 990, 490); form.Controls.Add(split);
            var first = new PreviewCanvas { Dock = DockStyle.Fill }; first.SetFrame(a); split.Panel1.Controls.Add(first);
            var second = new PreviewCanvas { Dock = DockStyle.Fill }; second.SetFrame(b); split.Panel2.Controls.Add(second);
            form.ShowDialog(this);
        }
        catch (Exception e) { Log("Comparison: " + e.Message); }
    }

    private void SaveBaseline()
    {
        if (frame == null) return;
        using var dialog = new SaveFileDialog { Filter = "PNG baseline|*.png" };
        if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(frame.Png));
    }

    private void CompareBaseline()
    {
        if (frame == null) return;
        using var dialog = new OpenFileDialog { Filter = "PNG baseline|*.png" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var previous = new Bitmap(dialog.FileName);
        using var stream = new MemoryStream(Convert.FromBase64String(frame.Png));
        using var actual = new Bitmap(stream);
        if (previous.Size != actual.Size) { ShowText("Visual regression", $"Dimensions changed: {previous.Size} → {actual.Size}"); return; }
        using var diff = new Bitmap(actual.Width, actual.Height);
        var changed = 0;
        for (var y = 0; y < actual.Height; y++) for (var x = 0; x < actual.Width; x++)
        {
            var a = previous.GetPixel(x, y); var b = actual.GetPixel(x, y);
            var delta = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            if (delta > 8 || Math.Abs(a.A - b.A) > 8) { changed++; diff.SetPixel(x, y, Color.Magenta); } else diff.SetPixel(x, y, Color.FromArgb(45, b));
        }
        using var form = new Form { Text = $"Visual regression — {changed:N0} pixels ({100.0 * changed / (actual.Width * actual.Height):F2}%) changed; threshold 8", Width = 900, Height = 650 };
        form.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = diff }); form.ShowDialog(this);
    }

    private void RegisterResources()
    {
        using var dialog = new OpenFileDialog { Filter = "Compiled GResource|*.gresource", Multiselect = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in dialog.FileNames) if (!resourceFiles.Contains(path)) resourceFiles.Add(path);
        ScheduleRender();
    }

    private void LoadAdapters()
    {
        using var dialog = new OpenFileDialog { Filter = "Design adapter map|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(dialog.FileName)) ?? new();
        new ProjectNativeConfiguration { Adapters = map }.Validate();
        adapters.Clear(); foreach (var pair in map) adapters.Add(pair.Key, pair.Value);
        FillToolbox(); ScheduleRender();
    }

    private void LoadNativeControls()
    {
        using var dialog = new OpenFileDialog { Filter = "Native GI control manifest|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var entries = JsonSerializer.Deserialize<NativeControl[]>(File.ReadAllText(dialog.FileName), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        NativeControl.Validate(entries);
        if (MessageBox.Show(this, "These installed native libraries execute code inside the WSL preview worker. Only load trusted design-safe widgets. Continue?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        nativeControls = entries;
        nativeControlRevision++;
        if (!rendering) _ = ConnectAsync(); else ScheduleRender();
    }

    private void ClearNativeControls()
    {
        nativeControls = [];
        nativeSamples = false;
        nativeControlRevision++;
        if (!rendering) _ = ConnectAsync(); else ScheduleRender();
    }

    private Task<string> RunWslAsync(string command, params string[] arguments)
        => RunWslWithTimeoutAsync(TimeSpan.FromSeconds(45), command, arguments);

    private async Task<string> RunWslWithTimeoutAsync(TimeSpan duration, string command, params string[] arguments)
    {
        var info = WslProcessFactory.Create(distribution.Text.Trim(), command, arguments);
        using var process = Process.Start(info) ?? throw new IOException("Could not start WSL.");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(duration);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            using var forced = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await process.WaitForExitAsync(forced.Token);
            throw;
        }
        if (process.ExitCode != 0) throw new IOException(await stderr);
        return await stdout;
    }

    private async Task RunVisualSuiteAsync(bool update)
    {
        using var consumer = PreviewConsumer();
        using var manifest = new OpenFileDialog { Filter = "Visual suite manifest|*.json" };
        if (manifest.ShowDialog(this) != DialogResult.OK) return;
        using var baselines = new FolderBrowserDialog { Description = "Choose the reviewed baseline folder" };
        if (baselines.ShowDialog(this) != DialogResult.OK) return;
        using var output = new FolderBrowserDialog { Description = "Choose a separate output / report folder" };
        if (output.ShowDialog(this) != DialogResult.OK) return;
        if (string.Equals(Path.GetFullPath(baselines.SelectedPath), Path.GetFullPath(output.SelectedPath), StringComparison.OrdinalIgnoreCase))
        {
            Log("Visual suite: baseline and output directories must be separate.");
            return;
        }
        if (MessageBox.Show(this, update ? "Replace baseline images using this trusted manifest? Native controls may execute library code." : "Run this trusted visual suite manifest? Native controls may execute library code.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var script = Path.Combine(AppContext.BaseDirectory, "tools", "visual_suite.py");
        // Use a unique run subfolder so previous reports cannot be mistaken for a new result.
        var runFolder = Path.Combine(output.SelectedPath, "run-" + Guid.NewGuid().ToString("N"));
        var report = Path.Combine(runFolder, "report.json");
        var command = "exec /usr/bin/python3 \"$(wslpath -a \"$1\")\" \"$(wslpath -a \"$2\")\" --baselines \"$(wslpath -a \"$3\")\" --output \"$(wslpath -a \"$4\")\"" + (update ? " --update" : "");
        try
        {
            Log(await RunWslWithTimeoutAsync(TimeSpan.FromMinutes(10), "bash", "-c", command, "gnome-designer", script, manifest.FileName, baselines.SelectedPath, runFolder));
        }
        catch (Exception e) { Log("Visual suite: " + e.Message); }
        if (!IsDisposed && File.Exists(report)) ShowText("Visual regression report — " + runFolder, File.ReadAllText(report));
    }

    private async Task CompileScssAsync()
    {
        using var consumer = PreviewConsumer();
        if (current == null || !current.Path.EndsWith(".scss", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (current.IsDirty || !File.Exists(current.Path)) throw new InvalidOperationException("Save SCSS before compiling; relative imports resolve from its source directory.");
            var input = current.Path;
            var css = await RunWslAsync("bash", "-c", "exec sassc \"$(wslpath -a \"$1\")\"", "gnome-designer", input);
            using var dialog = new SaveFileDialog { Filter = "Compiled CSS|*.css", FileName = Path.GetFileNameWithoutExtension(input) + ".preview.css", InitialDirectory = Path.GetDirectoryName(input) };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            File.WriteAllText(dialog.FileName, css); OpenPath(dialog.FileName);
        }
        catch (Exception e) { Log("SCSS: " + e.Message); }
    }

    private void EditSvg()
    {
        if (current == null || !current.Path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return;
        var doc = current;
        using var editor = new SvgEditorWindow(doc, (text, width, height) => RenderSvgImageAsync(doc, text, width, height), RunSvgBooleanAsync);
        editor.ShowDialog(this);
        _ = PreviewSvgAsync();
    }

    private async Task<string> RunSvgBooleanAsync(string input, string operation)
    {
        using var consumer = PreviewConsumer();
        var path = Path.Combine(Path.GetTempPath(), "gnome-designer-boolean-" + Guid.NewGuid().ToString("N") + ".svg");
        var script = Path.Combine(AppContext.BaseDirectory, "renderers", "svg_boolean.py");
        try
        {
            File.WriteAllText(path, input, new System.Text.UTF8Encoding(false));
            return await RunWslAsync("bash", "-c", "exec /usr/bin/python3 \"$(wslpath -a \"$1\")\" \"$2\" \"$(wslpath -a \"$3\")\"", "gnome-designer", script, operation, path);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private async Task<Bitmap> RenderSvgImageAsync(SourceDocument doc, string text, int width, int height, bool preserveAspect = false)
    {
        using var consumer = PreviewConsumer();
        _ = SvgDocument.Parse(text);
        // Stage beside the source so relative SVG assets and CSS references retain their base directory.
        var directory = Path.GetDirectoryName(Path.GetFullPath(doc.Path))!;
        var temp = Path.Combine(directory, ".gnome-designer-" + Guid.NewGuid().ToString("N") + ".svg");
        var created = false;
        try
        {
            // The temporary file is UTF-8; normalize only the preview declaration, not the source.
            var preview = SvgDocument.Parse(text);
            if (preview.Declaration != null) preview.Declaration.Encoding = "utf-8";
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                created = true;
                preview.Save(stream, SaveOptions.DisableFormatting);
            }
            var command = "rsvg-convert " + (preserveAspect ? "-a " : "") + "-w \"$2\" -h \"$3\" \"$(wslpath -a \"$1\")\" | base64 -w0";
            var encoded = await RunWslAsync("bash", "-o", "pipefail", "-c", command, "gnome-designer", temp,
                width.ToString(System.Globalization.CultureInfo.InvariantCulture), height.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var bytes = new MemoryStream(Convert.FromBase64String(encoded));
            using var decoded = Image.FromStream(bytes);
            return new Bitmap(decoded);
        }
        finally { if (created && File.Exists(temp)) File.Delete(temp); }
    }

    private async Task PreviewSvgAsync()
    {
        using var consumer = PreviewConsumer();
        if (current == null || !current.Path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return;
        var doc = current;
        try
        {
            var snapshot = doc.Text;
            var image = await RenderSvgImageAsync(doc, snapshot, 512, 512, true);
            if (current != doc || IsDisposed || doc.Text != snapshot) { image.Dispose(); return; }
            asset.Image?.Dispose(); asset.Image = image; assetInfo.Text = "Native librsvg preview — double-click to open SVG Designer"; views.SelectedIndex = 2;
        }
        catch (Exception e) { Log("SVG: " + e.Message); }
    }
}
