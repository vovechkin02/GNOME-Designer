using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Searchable, isolated native control showcase with editable representative data.</summary>
internal sealed class ControlGalleryWindow : Form
{
    private readonly GalleryFixture[] fixtures;
    private readonly Func<int, int, bool, RendererClient> createWorker;
    private readonly Func<GalleryRenderOptions, object> createRequest;
    private readonly string? initialType;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ListBox list = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new() { Width = 180, PlaceholderText = "Search widgets, classes…" };
    private readonly ComboBox category = Choice(155);
    private readonly ComboBox toolkit = Choice(100, "GTK4", "GTK3");
    private readonly ComboBox variant = Choice(150);
    private readonly TextBox extraClasses = new() { Width = 135, PlaceholderText = "CSS classes…", MaxLength = 1024 };
    private readonly ComboBox state = Choice(100);
    private readonly ComboBox preset = Choice(125, "Custom", "Default", "Long text", "German", "Arabic (RTL)", "Japanese", "Empty");
    private readonly ComboBox scheme = Choice(85, "Light", "Dark");
    private readonly ComboBox scale = Choice(75, "100%", "200%");
    private readonly ComboBox textScale = Choice(75, "100%", "150%", "200%");
    private readonly CheckBox rtl = new() { Text = "RTL", AutoSize = true };
    private readonly CheckBox high = new() { Text = "High contrast", AutoSize = true };
    private readonly CheckBox bare = new() { Text = "Include bare types", AutoSize = true, Checked = true };
    private readonly CheckBox openMenu = new() { Text = "Open menu", AutoSize = true, Checked = true };
    private readonly CheckBox interact = new() { Text = "Interact", AutoSize = true };
    private readonly NumericUpDown width = new() { Minimum = 200, Maximum = 1200, Value = 480, Width = 62 };
    private readonly NumericUpDown height = new() { Minimum = 180, Maximum = 900, Value = 360, Width = 62 };
    private readonly NumericUpDown value = new() { Minimum = 0, Maximum = 100, Width = 70 };
    private readonly TextBox label = new() { Dock = DockStyle.Fill, MaxLength = 2048 };
    private readonly TextBox detail = new() { Dock = DockStyle.Fill, MaxLength = 2048 };
    private readonly TextBox placeholder = new() { Dock = DockStyle.Fill, MaxLength = 2048 };
    private readonly TextBox items = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 12312 };
    private readonly TextBox source = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly TextBox diagnostics = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly Label summary = new() { Dock = DockStyle.Top, Height = 56, AutoEllipsis = true, Padding = new Padding(6) };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, AutoEllipsis = true, Padding = new Padding(6) };
    private readonly PreviewCanvas canvas = new() { Dock = DockStyle.Fill, ReadOnlySelection = true, EmptyMessage = "Select a control and render a native fixture." };
    private readonly FlowLayoutPanel comparison = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true };
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly Button render = new() { Text = "Render", AutoSize = true };
    private readonly Button compareStates = new() { Text = "Compare states", AutoSize = true };
    private readonly Button compareVariants = new() { Text = "Compare styles", AutoSize = true };
    private readonly Button reload = new() { Text = "Refresh catalog", AutoSize = true };
    private readonly Button export = new() { Text = "Export PNG", AutoSize = true };
    private readonly Button copy = new() { Text = "Copy fixture XML", AutoSize = true };
    private WidgetType[] catalog = [];
    private RendererClient? worker;
    private (int Toolkit, int Scale, bool High) workerKey;
    private RenderFrame? frame;
    private bool busy;
    private bool updating;
    private bool ready;
    private int inputPending;
    private int generation;
    public GallerySampleData? SavedData { get; private set; }

    public ControlGalleryWindow(GalleryFixture[] fixtures, GallerySampleData data, int initialToolkit, bool dark, int initialScale, int initialTextScale, bool highContrast, string? initialType, Func<int, int, bool, RendererClient> createWorker, Func<GalleryRenderOptions, object> createRequest)
    {
        this.fixtures = fixtures;
        this.createWorker = createWorker;
        this.createRequest = createRequest;
        this.initialType = initialType;
        Text = "GNOME-Designer — Native control gallery";
        Width = 1260; Height = 820; MinimumSize = new Size(940, 620);
        StartPosition = FormStartPosition.CenterParent;
        toolkit.SelectedIndex = initialToolkit == 3 ? 1 : 0;
        scheme.SelectedIndex = dark ? 1 : 0;
        scale.SelectedIndex = initialScale == 2 ? 1 : 0;
        textScale.SelectedIndex = initialTextScale >= 200 ? 2 : initialTextScale >= 150 ? 1 : 0;
        high.Checked = highContrast;
        preset.SelectedIndex = 0;
        WriteData(data);
        var top = Row("Toolkit", toolkit, "Category", category, search, bare, reload);
        var controls = Row("Style", variant, extraClasses, "State", state, scheme, "Scale", scale, "Text", textScale, rtl, high, "Size", width, height, openMenu, interact, render, compareStates, compareVariants, export, copy);
        var dataPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(4) };
        dataPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        dataPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var title in new[] { "Preset", "Label", "Description", "Placeholder", "Value (0–100)", "Model items" }) dataPanel.RowStyles.Add(new RowStyle(title == "Model items" ? SizeType.Percent : SizeType.Absolute, title == "Model items" ? 100 : 30));
        dataPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        var fields = new Control[] { preset, label, detail, placeholder, value, items };
        var captions = new[] { "Preset", "Label", "Description", "Placeholder", "Value (0–100)", "One item per line" };
        for (var i = 0; i < fields.Length; i++) { dataPanel.Controls.Add(new Label { Text = captions[i], AutoSize = true, Anchor = AnchorStyles.Left }, 0, i); dataPanel.Controls.Add(fields[i], 1, i); }
        var save = new Button { Text = "Remember sample data", AutoSize = true };
        save.Click += (_, _) => { SavedData = ReadData(); status.Text = "Sample data will be saved to your local designer preferences on close."; };
        dataPanel.Controls.Add(save, 1, 6);
        var left = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new Size(310, 680), SplitterDistance = 340, Panel1MinSize = 100, Panel2MinSize = 180 };
        left.Panel1.Controls.Add(list); left.Panel2.Controls.Add(dataPanel);
        AddTab("Native preview", canvas); AddTab("Comparison", comparison); AddTab("Generated XML", source); AddTab("Diagnostics", diagnostics);
        var body = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1200, 680), SplitterDistance = 330, Panel1MinSize = 230, Panel2MinSize = 300 };
        body.Panel1.Controls.Add(left); body.Panel2.Controls.Add(tabs); body.Panel2.Controls.Add(summary); body.Panel2.Controls.Add(controls);
        Controls.Add(body); Controls.Add(status); Controls.Add(top);
        search.TextChanged += (_, _) => Filter(); category.SelectedIndexChanged += (_, _) => Filter(); bare.CheckedChanged += (_, _) => RebuildCategories();
        list.SelectedIndexChanged += (_, _) => SelectFixture();
        toolkit.SelectedIndexChanged += async (_, _) => await LoadCatalogAsync();
        reload.Click += async (_, _) => await LoadCatalogAsync();
        render.Click += async (_, _) => await RenderAsync(null);
        compareStates.Click += async (_, _) => await RenderAsync("states");
        compareVariants.Click += async (_, _) => await RenderAsync("styles");
        preset.SelectedIndexChanged += (_, _) => { if (preset.SelectedIndex > 0) { WriteData(GallerySampleData.Preset(preset.Text)); rtl.Checked = preset.Text == "Arabic (RTL)"; } };
        foreach (var field in new Control[] { variant, extraClasses, state, scheme, scale, textScale, rtl, high, width, height, openMenu, label, detail, placeholder, value, items })
        {
            if (field is ComboBox combo) combo.SelectedIndexChanged += (_, _) => InvalidatePreview();
            else if (field is CheckBox check) check.CheckedChanged += (_, _) => InvalidatePreview();
            else if (field is NumericUpDown number) number.ValueChanged += (_, _) => InvalidatePreview();
            else field.TextChanged += (_, _) => InvalidatePreview();
        }
        interact.CheckedChanged += (_, _) => UpdateButtons();
        canvas.InputRequested += async request => await InputAsync(request);
        export.Click += (_, _) => { if (ready && frame != null) { using var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = "control-preview.png" }; if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(frame.Png)); } };
        copy.Click += (_, _) => { if (source.Text.Length > 0) Clipboard.SetText(source.Text); };
        Shown += async (_, _) => await LoadCatalogAsync();
        FormClosed += (_, _) => lifetime.Cancel();
        UpdateButtons();
    }

    private static ComboBox Choice(int width, params string[] choices)
    {
        var combo = new ComboBox { Width = width, DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.AddRange(choices);
        return combo;
    }

    private static FlowLayoutPanel Row(params object[] children)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(4) };
        foreach (var child in children) row.Controls.Add(child is Control control ? control : new Label { Text = (string)child, AutoSize = true, Margin = new Padding(4, 8, 2, 0) });
        return row;
    }

    private void AddTab(string title, Control control)
    {
        var page = new TabPage(title); page.Controls.Add(control); tabs.TabPages.Add(page);
    }

    private GallerySampleData ReadData() => new(label.Text, detail.Text, placeholder.Text, items.Text, (int)value.Value);
    private void WriteData(GallerySampleData data)
    {
        label.Text = data.Label; detail.Text = data.Detail; placeholder.Text = data.Placeholder; items.Text = data.Items; value.Value = Math.Clamp(data.Value, 0, 100);
    }
    private int Toolkit => toolkit.SelectedIndex == 1 ? 3 : 4;
    private int ScaleFactor => scale.SelectedIndex == 1 ? 2 : 1;
    private GalleryFixture? Selected => list.SelectedItem as GalleryFixture;
    private void InvalidatePreview()
    {
        generation++; ready = false; frame = null;
        if (!IsDisposed) { canvas.SetFrame(null); source.Clear(); foreach (Control old in comparison.Controls.Cast<Control>().ToArray()) old.Dispose(); status.Text = "Settings changed — render to update."; UpdateButtons(); }
    }
    private void UpdateButtons()
    {
        if (IsDisposed) return;
        reload.Enabled = toolkit.Enabled = !busy && inputPending == 0;
        render.Enabled = !busy && inputPending == 0 && Selected != null;
        compareStates.Enabled = render.Enabled && Selected!.States.Length > 1;
        compareVariants.Enabled = render.Enabled && Selected!.Variants.Length > 1;
        export.Enabled = ready && !busy && inputPending == 0;
        copy.Enabled = source.Text.Length > 0;
        canvas.Interactive = ready && !busy && interact.Checked && Selected?.Curated == true;
    }
    private async Task<RendererClient> GetWorkerAsync()
    {
        var key = (Toolkit: Toolkit, Scale: ScaleFactor, High: high.Checked);
        if (worker != null && workerKey == key) return worker;
        if (worker != null) { await worker.DisposeAsync(); worker = null; }
        lifetime.Token.ThrowIfCancellationRequested();
        worker = createWorker(key.Toolkit, key.Scale, key.High);
        workerKey = key;
        return worker;
    }
    private async Task LoadCatalogAsync()
    {
        if (busy || lifetime.IsCancellationRequested) return;
        busy = true; InvalidatePreview(); catalog = []; list.Items.Clear(); status.Text = "Discovering installed native widget types…"; UpdateButtons();
        try
        {
            var client = await GetWorkerAsync();
            catalog = await client.RequestAsync<WidgetType[]>(createRequest(new GalleryRenderOptions(Toolkit, Catalog: true)), lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            RebuildCategories();
            if (initialType != null)
            {
                var index = list.Items.Cast<GalleryFixture>().ToList().FindIndex(f => f.Type == initialType);
                if (index >= 0) list.SelectedIndex = index;
            }
            status.Text = $"{catalog.Length} discovered native types; {ControlGallery.Browse(fixtures, catalog, Toolkit, false).Length} curated fixtures available.";
        }
        catch (Exception error) when (!lifetime.IsCancellationRequested) { status.Text = error.Message; diagnostics.Text = error.ToString(); }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally { busy = false; UpdateButtons(); }
    }
    private void RebuildCategories()
    {
        var old = category.Text;
        updating = true; category.Items.Clear(); category.Items.Add("All categories");
        category.Items.AddRange(ControlGallery.Browse(fixtures, catalog, Toolkit, bare.Checked).Select(f => f.Category).Distinct().Order().ToArray());
        category.SelectedIndex = Math.Max(0, category.Items.IndexOf(old)); updating = false; Filter();
    }
    private void Filter()
    {
        if (updating || IsDisposed) return;
        var old = Selected?.Id;
        var matches = ControlGallery.Browse(fixtures, catalog, Toolkit, bare.Checked).Where(f => ControlGallery.Matches(f, search.Text, category.Text)).ToArray();
        list.BeginUpdate(); updating = true; list.Items.Clear(); list.Items.AddRange(matches); list.SelectedIndex = Array.FindIndex(matches, f => f.Id == old); if (list.SelectedIndex < 0 && matches.Length > 0) list.SelectedIndex = 0; updating = false; list.EndUpdate(); SelectFixture();
    }
    private void SelectFixture()
    {
        if (updating || IsDisposed) return;
        variant.Items.Clear(); state.Items.Clear();
        if (Selected is { } fixture)
        {
            variant.Items.AddRange(fixture.Variants); state.Items.AddRange(fixture.States); variant.SelectedIndex = 0; state.SelectedIndex = 0;
            summary.Text = $"{fixture.Type} — {fixture.Description}\r\n{(fixture.Curated ? "Curated native fixture" : "Bare type — construction may fail")} · {(fixture.UsesItems ? "Uses representative model items" : "Fixed sample structure")} · States are simulated CSS flags, not functional tests.";
            openMenu.Enabled = fixture.Scene == "menu";
            interact.Enabled = fixture.Curated;
        }
        else summary.Text = "No matching installed controls.";
        InvalidatePreview();
    }
    private GalleryRenderOptions Options(GalleryFixture fixture, string style, string visualState, GallerySampleData data) => new(Toolkit, Xml: ControlGallery.Build(fixture, data, style, extraClasses.Text), State: visualState, Scene: fixture.Scene, Items: data.ItemList, OpenMenu: openMenu.Checked, Dark: scheme.SelectedIndex == 1, Rtl: rtl.Checked, Scale: ScaleFactor, TextScale: textScale.SelectedIndex == 2 ? 200 : textScale.SelectedIndex == 1 ? 150 : 100, HighContrast: high.Checked, Width: (int)width.Value, Height: (int)height.Value);
    private async Task RenderAsync(string? mode)
    {
        if (busy || inputPending != 0 || Selected is not { } fixture || variant.SelectedIndex < 0 || state.SelectedIndex < 0) return;
        busy = true; InvalidatePreview(); var epoch = generation; UpdateButtons();
        try
        {
            var data = ReadData();
            (string Style, string State)[] cases = mode == "states" ? fixture.States.Select(s => (Style: variant.Text, State: s)).ToArray() : mode == "styles" ? fixture.Variants.Select(v => (Style: v, State: state.Text)).ToArray() : [(Style: variant.Text, State: state.Text)];
            var requests = cases.Select(c => Options(fixture, c.Style, c.State, data)).ToArray();
            foreach (Control old in comparison.Controls.Cast<Control>().ToArray()) old.Dispose();
            diagnostics.Clear(); tabs.SelectedIndex = mode == null ? 0 : 1;
            var client = await GetWorkerAsync();
            for (var i = 0; i < cases.Length; i++)
            {
                if (epoch != generation || lifetime.IsCancellationRequested) return;
                var options = requests[i]; var caption = $"{cases[i].Style} / {cases[i].State}";
                status.Text = $"Rendering {i + 1}/{cases.Length}: {caption}";
                try
                {
                    var result = await client.RequestAsync<RenderFrame>(createRequest(options), lifetime.Token);
                    if (epoch != generation || lifetime.IsCancellationRequested) return;
                    AppendDiagnostic($"{caption}: {result.Width} × {result.Height} logical; {result.Widgets.Length} mapped widgets\r\n" + string.Join("\r\n", result.Warnings) + "\r\n");
                    if (mode == null) { frame = result; canvas.SetFrame(result); source.Text = options.Xml; ready = true; }
                    else AddComparison(caption, result, null);
                }
                catch (Exception error) when (!lifetime.IsCancellationRequested)
                {
                    if (epoch != generation) return;
                    AppendDiagnostic(caption + ": " + error.Message + "\r\n");
                    if (mode == null) { source.Text = options.Xml; tabs.SelectedIndex = 3; status.Text = error.Message; return; }
                    AddComparison(caption, null, error.Message);
                }
            }
            status.Text = mode == null ? "Native preview ready. Enable Interact to exercise this disposable fixture." : "Comparison complete — see Diagnostics for individual results.";
        }
        catch (Exception error) when (!lifetime.IsCancellationRequested) { status.Text = error.Message; AppendDiagnostic(error.Message); }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally { busy = false; UpdateButtons(); }
    }
    private void AddComparison(string caption, RenderFrame? result, string? error)
    {
        var panel = new Panel { Width = 320, Height = 245, BorderStyle = BorderStyle.FixedSingle };
        var preview = new PreviewCanvas { Dock = DockStyle.Fill, ReadOnlySelection = true, EmptyMessage = error ?? "No capture" }; preview.SetFrame(result);
        panel.Controls.Add(preview); panel.Controls.Add(new Label { Text = caption, Dock = DockStyle.Top, Height = 25, TextAlign = ContentAlignment.MiddleCenter }); comparison.Controls.Add(panel);
    }
    private async Task InputAsync(object request)
    {
        if (!ready || busy || !interact.Checked || worker == null || lifetime.IsCancellationRequested) return;
        var epoch = generation; inputPending++; UpdateButtons();
        try
        {
            var result = await worker.RequestAsync<RenderFrame>(request, lifetime.Token);
            if (epoch == generation && !lifetime.IsCancellationRequested) { frame = result; canvas.SetFrame(result); }
        }
        catch (Exception error) when (!lifetime.IsCancellationRequested) { status.Text = error.Message; }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally { inputPending--; UpdateButtons(); }
    }
    private void AppendDiagnostic(string message)
    {
        var text = diagnostics.Text + BoundedDiagnostics.LimitMessage(message);
        diagnostics.Text = text[BoundedDiagnostics.TrimPrefix(text)..];
    }

    public async Task ReleaseAsync()
    {
        lifetime.Cancel();
        if (worker != null) await worker.DisposeAsync();
        while (busy || inputPending != 0) await Task.Delay(20);
        worker = null;
        lifetime.Dispose();
    }
}

internal sealed record GalleryRenderOptions(int Toolkit, bool Catalog = false, string Xml = "", string State = "normal", string Scene = "", string[]? Items = null, bool OpenMenu = false, bool Dark = false, bool Rtl = false, int Scale = 1, int TextScale = 100, bool HighContrast = false, int Width = 480, int Height = 360);
