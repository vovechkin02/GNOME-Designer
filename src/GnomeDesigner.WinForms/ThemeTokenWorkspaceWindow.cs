using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Stages repository token edits independently of the open document history until confirmed.</summary>
internal sealed class ThemeTokenWorkspaceWindow : Form
{
    private readonly Dictionary<string, SourceDocument> documents;
    private readonly Dictionary<string, ThemeTokenFile> staged = new(ThemeTokenGraph.PathComparer);
    private readonly Dictionary<string, string> originals = new(ThemeTokenGraph.PathComparer);
    private readonly HashSet<string> excluded = new(ThemeTokenGraph.PathComparer);
    private readonly List<string> warnings;
    private readonly DataGridView files = Grid();
    private readonly DataGridView occurrences = Grid();
    private readonly ListBox keys = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new() { Dock = DockStyle.Top, PlaceholderText = "Filter tokens..." };
    private readonly ComboBox variant = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly ComboBox contrast = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 245 };
    private readonly TextBox details = ReadOnlyText();
    private readonly TextBox report = ReadOnlyText();
    private readonly Label light = new() { AutoSize = false, Width = 160, Height = 30, TextAlign = ContentAlignment.MiddleCenter, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label dark = new() { AutoSize = false, Width = 160, Height = 30, TextAlign = ContentAlignment.MiddleCenter, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 25 };
    private ThemeTokenGraph graph;
    private bool refreshing;
    private readonly Stack<Dictionary<string, ThemeTokenFile>> undo = new();
    private readonly Stack<Dictionary<string, ThemeTokenFile>> redo = new();

    public ThemeTokenWorkspaceWindow(Dictionary<string, SourceDocument> documents, IReadOnlyDictionary<string, ThemeVariant> variants, IEnumerable<string> warnings, ThemeTokenKey? initial)
    {
        this.documents = documents;
        this.warnings = warnings.ToList();
        foreach (var (path, source) in documents)
        {
            originals.Add(path, source.Text);
            staged.Add(path, new(path, source.Text, variants.TryGetValue(path, out var group) ? group : ThemeVariant.Shared));
        }
        graph = new(staged.Values);
        Text = "GNOME-Designer — Theme token workspace";
        Width = 1350;
        Height = 820;
        MinimumSize = new(900, 600);
        StartPosition = FormStartPosition.CenterParent;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("Tokens", BuildTokens()));
        tabs.TabPages.Add(Page("Source scope / variants", BuildFiles()));
        tabs.TabPages.Add(Page("Diagnostics / imports", report));
        var footer = Bar();
        var cancel = Button("Cancel", () => { DialogResult = DialogResult.Cancel; Close(); });
        var apply = Button("Review and apply", Apply);
        footer.Controls.AddRange([apply, cancel, Button("Undo staged edit", Undo), Button("Redo staged edit", Redo)]);
        footer.Dock = DockStyle.Bottom;
        Controls.Add(tabs);
        Controls.Add(status);
        Controls.Add(footer);
        CancelButton = cancel;
        keys.SelectedIndexChanged += (_, _) => { if (!refreshing) ShowToken(); };
        search.TextChanged += (_, _) => RefreshKeys(SelectedKey);
        variant.SelectedIndexChanged += (_, _) => { if (!refreshing) ShowToken(); };
        contrast.SelectedIndexChanged += (_, _) => { if (!refreshing) ShowToken(); };
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK && Changes.Count > 0 && MessageBox.Show(this, "Discard staged token changes?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                e.Cancel = true;
        };
        Rebuild(initial);
    }

    public IReadOnlyList<ThemeTokenChange> Changes => staged.Values.Where(s => s.Text != originals[s.Path]).Select(s => new ThemeTokenChange(s.Path, originals[s.Path], s.Text)).ToArray();
    public Dictionary<string, ThemeVariant> Variants => staged.Values.ToDictionary(s => s.Path, s => s.Variant, ThemeTokenGraph.PathComparer);
    private ThemeTokenKey? SelectedKey => keys.SelectedItem as ThemeTokenKey;
    private ThemeVariant SelectedVariant => variant.SelectedIndex == 1 ? ThemeVariant.Dark : ThemeVariant.Light;
    private ThemeTokenOccurrence[] SelectedDefinitions => occurrences.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<ThemeTokenOccurrence>().Where(o => o.IsDefinition).ToArray();

    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true, BackgroundColor = SystemColors.Window
    };
    private static TextBox ReadOnlyText() => new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10) };
    private static FlowLayoutPanel Bar() => new() { Dock = DockStyle.Top, Height = 42, Padding = new(4), AutoScroll = true, WrapContents = false };
    private static TabPage Page(string title, Control control)
    {
        var page = new TabPage(title);
        page.Controls.Add(control);
        return page;
    }
    private Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 28 };
        button.Click += (_, _) => Safe(action);
        return button;
    }
    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private Control BuildTokens()
    {
        var outer = new SplitContainer { Dock = DockStyle.Fill, Size = new(1250, 650), SplitterDistance = 275 };
        outer.Panel1.Controls.Add(keys);
        outer.Panel1.Controls.Add(search);
        var right = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new(950, 650), SplitterDistance = 280 };
        outer.Panel2.Controls.Add(right);
        occurrences.Columns.Add("kind", "Occurrence");
        occurrences.Columns.Add("variant", "Variant");
        occurrences.Columns.Add("file", "File / line");
        occurrences.Columns.Add("context", "Selector / owner");
        occurrences.Columns.Add("value", "Value");
        occurrences.Columns[0].FillWeight = 55;
        occurrences.Columns[1].FillWeight = 45;
        occurrences.Columns[2].FillWeight = 140;
        right.Panel1.Controls.Add(occurrences);
        var actions = Bar();
        actions.Controls.AddRange([Button("Edit value(s)", EditValues), Button("Color...", PickColor), Button("Link alias", LinkAlias), Button("Copy to opposite variant", Synchronize), Button("Rename token", Rename), Button("Add token", AddToken)]);
        right.Panel1.Controls.Add(actions);
        right.Panel2.Controls.Add(details);
        var swatches = Bar();
        variant.Items.AddRange(["Light", "Dark"]);
        variant.SelectedIndex = 0;
        swatches.Controls.AddRange([new Label { Text = "Graph variant:", AutoSize = true, Padding = new(0, 8, 0, 0) }, variant, light, dark, new Label { Text = "Contrast with:", AutoSize = true, Padding = new(0, 8, 0, 0) }, contrast]);
        right.Panel2.Controls.Add(swatches);
        return outer;
    }

    private Control BuildFiles()
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        files.Columns.Add("included", "Indexed");
        files.Columns.Add("variant", "Variant");
        files.Columns.Add("path", "Source path");
        files.Columns[0].FillWeight = 20;
        files.Columns[1].FillWeight = 25;
        files.Columns[2].FillWeight = 160;
        panel.Controls.Add(files);
        var actions = Bar();
        actions.Controls.AddRange([Button("Add stylesheet(s)", AddFiles), Button("Mark Shared", () => SetVariant(ThemeVariant.Shared)), Button("Mark Light", () => SetVariant(ThemeVariant.Light)), Button("Mark Dark", () => SetVariant(ThemeVariant.Dark)), Button("Include selected", () => Include(true)), Button("Exclude selected", () => Include(false))]);
        panel.Controls.Add(actions);
        return panel;
    }

    private void Rebuild(ThemeTokenKey? selected = null)
    {
        graph = new(staged.Values.Where(s => !excluded.Contains(s.Path)));
        refreshing = true;
        try
        {
            files.Rows.Clear();
            foreach (var source in staged.Values.OrderBy(s => s.Path, ThemeTokenGraph.PathComparer))
            {
                var row = files.Rows[files.Rows.Add(excluded.Contains(source.Path) ? "No" : "Yes", source.Variant, source.Path)];
                row.Tag = source.Path;
            }
            var oldContrast = contrast.SelectedItem;
            contrast.Items.Clear();
            contrast.Items.Add("(none)");
            foreach (var key in graph.Keys) contrast.Items.Add(key);
            contrast.SelectedItem = oldContrast ?? "(none)";
            if (contrast.SelectedIndex < 0) contrast.SelectedIndex = 0;
        }
        finally { refreshing = false; }
        RefreshKeys(selected);
        var lines = warnings.Select(w => "Scope: " + w).Concat(excluded.Select(p => "Excluded: " + p))
            .Concat(graph.Diagnostics.Concat(graph.Analyze(ThemeVariant.Light)).Concat(graph.Analyze(ThemeVariant.Dark)).Select(d => $"{d.Path}:{d.Line}: {d.Message}"))
            .Concat(graph.Imports.Select(i => $"{i.Path}:{i.Line}: imports {i.Target} → {i.ResolvedPath ?? "unresolved"}"))
            .Concat(graph.Imports.Where(i => i.ResolvedPath != null && graph.VariantOf(i.ResolvedPath) != ThemeVariant.Shared && graph.VariantOf(i.Path) != graph.VariantOf(i.ResolvedPath)).Select(i => $"{i.Path}:{i.Line}: import crosses variant boundaries; review assignment."));
        report.Text = string.Join(Environment.NewLine, lines);
        status.Text = $"{graph.Files.Count} indexed sources · {graph.Keys.Count} tokens · {graph.Occurrences.Count} occurrences · {Changes.Count} staged files (not saved)";
    }

    private void RefreshKeys(ThemeTokenKey? selected)
    {
        refreshing = true;
        try
        {
            keys.BeginUpdate();
            keys.Items.Clear();
            foreach (var key in graph.Keys.Where(k => k.ToString().Contains(search.Text, StringComparison.OrdinalIgnoreCase))) keys.Items.Add(key);
            if (selected != null) keys.SelectedItem = selected;
            if (keys.SelectedIndex < 0 && keys.Items.Count > 0) keys.SelectedIndex = 0;
        }
        finally { keys.EndUpdate(); refreshing = false; }
        ShowToken();
    }

    private void ShowToken()
    {
        occurrences.Rows.Clear();
        details.Clear();
        SetSwatch(light, "Light", null);
        SetSwatch(dark, "Dark", null);
        if (SelectedKey is not { } key) return;
        foreach (var item in graph.Find(key).OrderByDescending(o => o.IsDefinition).ThenBy(o => o.Path, ThemeTokenGraph.PathComparer).ThenBy(o => o.Start))
        {
            var row = occurrences.Rows[occurrences.Rows.Add(item.IsDefinition ? "Definition" : item.HasFallback ? "Use (fallback)" : "Reference", graph.VariantOf(item.Path), $"{Path.GetFileName(item.Path)}:{item.Line}", item.Owner?.ToString() ?? item.Context, item.Value)];
            row.Tag = item;
            row.Cells[2].ToolTipText = item.Path;
            row.Cells[3].ToolTipText = item.Context;
        }
        occurrences.ClearSelection();
        var resolver = new ThemeTokenColors(graph);
        var l = resolver.Resolve(key, ThemeVariant.Light);
        var d = resolver.Resolve(key, ThemeVariant.Dark);
        SetSwatch(light, "Light", l.Color);
        SetSwatch(dark, "Dark", d.Color);
        string Join(IEnumerable<ThemeTokenKey> list) => string.Join(", ", list.Select(k => k.ToString()).DefaultIfEmpty("(none)"));
        var lines = new List<string> { $"{key} ({key.Kind})", "", $"Light: {l.Color?.Hex ?? "unresolved"} — {l.Explanation}", $"Dark:  {d.Color?.Hex ?? "unresolved"} — {d.Explanation}", "", $"{SelectedVariant} dependencies: {Join(graph.Dependencies(key, SelectedVariant))}", $"Transitive dependencies: {Join(graph.Reachable(key, SelectedVariant))}", $"Direct dependents: {Join(graph.Dependents(key, SelectedVariant))}", $"Transitive dependents: {Join(graph.Reachable(key, SelectedVariant, true))}", $"Potential cycle: {graph.HasCycle(key, SelectedVariant)}", "", "Candidates only — selectors, imports, GTK providers and Sass order may affect runtime values." };
        if (contrast.SelectedItem is ThemeTokenKey other)
        {
            lines.Add("");
            foreach (var group in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var a = resolver.Resolve(key, group).Color;
                var b = resolver.Resolve(other, group).Color;
                var ratio = a.HasValue && b.HasValue ? a.Value.ContrastWith(b.Value) : null;
                lines.Add($"{group} contrast against {other}: " + (ratio.HasValue ? $"{ratio.Value:F2}:1 ({(ratio.Value >= 4.5 ? "meets 4.5:1" : "below 4.5:1")})" : "unresolved or non-opaque"));
            }
            lines.Add("Contrast estimates apply only to the selected opaque color pair, not rendered accessibility compliance.");
        }
        details.Text = string.Join(Environment.NewLine, lines);
    }

    private static void SetSwatch(Label label, string name, ThemeColor? value)
    {
        label.Text = name + ": " + (value?.Hex ?? "—");
        label.BackColor = value is { Alpha: 255 } c ? Color.FromArgb(c.Red, c.Green, c.Blue) : SystemColors.Control;
        label.ForeColor = value is { Alpha: 255 } rgb ? (rgb.ContrastWith(new ThemeColor(255, 255, 255)) >= 4.5 ? Color.White : Color.Black) : SystemColors.ControlText;
        if (value is { Alpha: < 255 }) label.Text += " (alpha)";
    }

    private void Stage(IReadOnlyList<ThemeTokenChange> changes, ThemeTokenKey? selection)
    {
        if (changes.Count == 0) return;
        foreach (var change in changes) if (staged[change.Path].Text != change.Before) throw new InvalidOperationException("Stale token change.");
        undo.Push(new(staged, ThemeTokenGraph.PathComparer));
        redo.Clear();
        foreach (var change in changes) staged[change.Path] = staged[change.Path] with { Text = change.After };
        Rebuild(selection);
    }

    private void Restore(Stack<Dictionary<string, ThemeTokenFile>> from, Stack<Dictionary<string, ThemeTokenFile>> to)
    {
        if (!from.TryPop(out var previous)) return;
        to.Push(new(staged, ThemeTokenGraph.PathComparer));
        // Keep source/variant membership changes independent of text undo.
        foreach (var path in staged.Keys.ToArray()) staged[path] = staged[path] with { Text = previous.TryGetValue(path, out var file) ? file.Text : originals[path] };
        Rebuild(SelectedKey);
    }
    private void Undo() => Restore(undo, redo);
    private void Redo() => Restore(redo, undo);

    private void EditValues()
    {
        var selected = SelectedDefinitions;
        if (selected.Length == 0) throw new InvalidOperationException("Select one or more definition rows (Ctrl/Shift-click for multiple variants).");
        var value = Ask("New value for selected definitions", selected[0].Value);
        if (value != null) Stage(graph.SetValues(selected, value), SelectedKey);
    }

    private void PickColor()
    {
        var selected = SelectedDefinitions;
        if (selected.Length == 0) throw new InvalidOperationException("Select definition rows first.");
        using var picker = new ColorDialog { FullOpen = true };
        if (ThemeColor.TryParse(selected[0].Value, out var initial)) picker.Color = Color.FromArgb(initial.Red, initial.Green, initial.Blue);
        if (picker.ShowDialog(this) == DialogResult.OK) Stage(graph.SetValues(selected, $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}"), SelectedKey);
    }

    private void LinkAlias()
    {
        var definition = SelectedDefinitions.SingleOrDefault() ?? throw new InvalidOperationException("Select exactly one definition row.");
        var target = Choose("Alias target (same token namespace)", graph.Keys.Where(k => k.Kind == definition.Key.Kind && k != definition.Key && graph.Find(k).Any(o => o.IsDefinition)).ToArray());
        if (target != null) Stage(graph.Alias(definition, target), SelectedKey);
    }

    private void Synchronize()
    {
        var definition = SelectedDefinitions.SingleOrDefault() ?? throw new InvalidOperationException("Select exactly one Light or Dark definition row as the source.");
        var from = graph.VariantOf(definition.Path);
        if (from == ThemeVariant.Shared) throw new InvalidOperationException("Shared definitions already belong to both variants. Assign files Light/Dark first.");
        var opposite = from == ThemeVariant.Light ? ThemeVariant.Dark : ThemeVariant.Light;
        var target = graph.Definitions(definition.Key, opposite).Where(o => graph.VariantOf(o.Path) == opposite).ToArray();
        if (target.Length != 1) throw new InvalidOperationException("The opposite variant must have exactly one explicit counterpart. Add it or select rows manually.");
        if (MessageBox.Show(this, $"Copy the source expression to {target[0].Path}:{target[0].Line}? Aliases remain aliases and can resolve differently in each variant.", Text, MessageBoxButtons.YesNo) == DialogResult.Yes)
            Stage(graph.SetValues(target, definition.Value), SelectedKey);
    }

    private void Rename()
    {
        var key = SelectedKey ?? throw new InvalidOperationException("Select a token first.");
        var name = Ask("New token name (GTK colors omit @; custom properties include --; Sass variables include $)", key.Name);
        if (name == null || name == key.Name) return;
        if (warnings.Count > 0 || excluded.Count > 0)
            if (MessageBox.Show(this, "Some sources were excluded or could not be read. Rename covers only the indexed scope; references outside it will not change. Continue?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var changes = graph.Rename(key, name);
        if (MessageBox.Show(this, $"Rename all indexed definitions and references in {changes.Count} file(s), including both variants?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes)
            Stage(changes, new(key.Kind, name));
    }

    private void AddToken()
    {
        var source = Choose("Choose source file", graph.Files.Select(f => f.Path).ToArray());
        if (source == null) return;
        var name = Ask("Token name (@name, --name, or $name)", "--new-token");
        if (string.IsNullOrWhiteSpace(name)) return;
        var key = name.StartsWith('@') ? new ThemeTokenKey(ThemeTokenKind.GtkColor, name[1..]) : name.StartsWith('$') ? new ThemeTokenKey(ThemeTokenKind.SassVariable, name) : new ThemeTokenKey(ThemeTokenKind.CustomProperty, name);
        var value = Ask("Initial value", "#6366F1");
        if (value != null) Stage(graph.Add(source, key, value), key);
    }

    private string[] SelectedPaths() => files.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<string>().ToArray();
    private void SetVariant(ThemeVariant value)
    {
        foreach (var path in SelectedPaths()) staged[path] = staged[path] with { Variant = value };
        Rebuild(SelectedKey);
    }
    private void Include(bool value)
    {
        foreach (var path in SelectedPaths()) { if (value) excluded.Remove(path); else excluded.Add(path); }
        Rebuild(SelectedKey);
    }
    private void AddFiles()
    {
        using var picker = new OpenFileDialog { Multiselect = true, Filter = "Stylesheets|*.css;*.scss" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in picker.FileNames)
        {
            if (staged.ContainsKey(path)) { excluded.Remove(path); continue; }
            if (!ThemeTokenScope.IsStylesheet(path)) continue;
            var document = SourceDocument.Open(path);
            documents.Add(path, document);
            originals.Add(path, document.Text);
            staged.Add(path, new(path, document.Text));
        }
        Rebuild(SelectedKey);
    }

    private string? Ask(string title, string initial)
    {
        using var form = new Form { Text = title, Width = 720, Height = 145, StartPosition = FormStartPosition.CenterParent };
        var input = new TextBox { Dock = DockStyle.Top, Text = initial };
        var ok = new Button { Dock = DockStyle.Bottom, Text = "OK", DialogResult = DialogResult.OK };
        form.Controls.Add(input); form.Controls.Add(ok); form.AcceptButton = ok;
        input.SelectAll();
        return form.ShowDialog(this) == DialogResult.OK ? input.Text.Trim() : null;
    }

    private T? Choose<T>(string title, T[] options) where T : class
    {
        if (options.Length == 0) throw new InvalidOperationException("No matching choices.");
        using var form = new Form { Text = title, Width = 780, Height = 420, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        foreach (var option in options) list.Items.Add(option);
        list.SelectedIndex = 0;
        var ok = new Button { Dock = DockStyle.Bottom, Text = "Select", DialogResult = DialogResult.OK };
        form.Controls.Add(list); form.Controls.Add(ok); form.AcceptButton = ok;
        return form.ShowDialog(this) == DialogResult.OK ? list.SelectedItem as T : null;
    }

    private void Apply()
    {
        var changes = Changes;
        if (changes.Count > 0)
        {
            using var review = new Form { Text = "Review staged token changes — no files will be written", Width = 1200, Height = 680, StartPosition = FormStartPosition.CenterParent };
            var selector = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var change in changes) selector.Items.Add(change.Path);
            var before = ReadOnlyText(); var after = ReadOnlyText();
            var split = new SplitContainer { Dock = DockStyle.Fill, Size = new(1150, 600), SplitterDistance = 575 };
            split.Panel1.Controls.Add(before); split.Panel1.Controls.Add(new Label { Dock = DockStyle.Top, Text = "Original source" });
            split.Panel2.Controls.Add(after); split.Panel2.Controls.Add(new Label { Dock = DockStyle.Top, Text = "Proposed source" });
            selector.SelectedIndexChanged += (_, _) => { var change = changes[selector.SelectedIndex]; before.Text = change.Before; after.Text = change.After; };
            selector.SelectedIndex = 0;
            var accept = new Button { Dock = DockStyle.Bottom, Text = "Apply to open documents (save separately)", DialogResult = DialogResult.OK, Height = 34 };
            review.Controls.Add(split); review.Controls.Add(selector); review.Controls.Add(accept);
            if (review.ShowDialog(this) != DialogResult.OK) return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
