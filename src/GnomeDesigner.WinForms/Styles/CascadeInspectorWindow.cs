using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Separates modeled declarations, native computed values and native source evidence.</summary>
internal sealed class CascadeInspectorWindow : Form
{
    private CascadeResult result;
    private CssValueResolver resolver;
    private readonly NativeCssDump native;
    private readonly CascadeResult widgetResult;
    private readonly Label selectionLabel = new() { Dock = DockStyle.Top, Height = 27, Text = "Selected widget hierarchy" };
    private readonly CssSourceIndex sources;
    private readonly ListView cascade = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly ListView nativeList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly TextBox filter = new() { Width = 230, PlaceholderText = "Filter property, selector or file" };
    private readonly CheckBox includeAncestors = new() { Text = "Show shadowed ancestors", AutoSize = true };
    private readonly TextBox detail = new() { Dock = DockStyle.Bottom, Height = 110, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox diagnostics = ReadOnly("");
    private readonly string[] renderWarnings;
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    public CascadeDeclaration? SelectedCandidate { get; private set; }
    public NativeCssSource? SelectedNative { get; private set; }
    public string? NewValue { get; private set; }

    public CascadeInspectorWindow(CascadeResult result, CssSourceIndex sources, NativeCssDump native, WidgetBounds geometry, IEnumerable<string> renderWarnings)
    {
        this.result = result; this.sources = sources; this.native = native; widgetResult = result; this.renderWarnings = renderWarnings.ToArray();
        resolver = new(sources, result, native.GtkVersion == 0 ? 4 : native.GtkVersion, native.GtkMinor);
        Text = "CSS cascade inspector — " + geometry.CssName; Width = 1140; Height = 690; MinimumSize = new Size(720, 420); StartPosition = FormStartPosition.CenterParent;
        Columns(cascade, [("Property", 150), ("Source expression", 160), ("Resolved expression (model)", 180), ("Status", 140), ("Selector", 180), ("Specificity", 90), ("Provider", 100), ("Depth", 55), ("Source", 260)]);
        Columns(nativeList, [("Property", 170), ("Native value (if exposed)", 230), ("Native GTK3 section (not inferred)", 430), ("Line", 60)]);
        var model = new TabPage("Modeled cascade"); model.Controls.Add(cascade); model.Controls.Add(detail); model.Controls.Add(selectionLabel);
        var nativePage = new TabPage("Native values / provenance"); nativePage.Controls.Add(nativeList);
        var dump = new TabPage("Native CSS nodes");
        BuildNodeBrowser(dump, native);
        var raw = new TabPage("Selected widget CSS dump"); raw.Controls.Add(ReadOnly(native.Text));
        var colors = new TabPage("Native named colors");
        var colorList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        Columns(colorList, [("GTK named color", 220), ("Native widget context value", 260), ("Indexed definitions (not native provenance)", 550)]);
        foreach (var name in sources.NamedColorNames)
            colorList.Items.Add(new ListViewItem(["@" + name, native.NamedColors?.GetValueOrDefault(name) ?? "Not exposed", string.Join("; ", sources.NamedColors.Where(c => c.Definition.Key.Name == name).Select(c => $"{c.Definition.Path}:{c.Definition.Line}"))]));
        colors.Controls.Add(colorList);
        var warnings = new TabPage("Diagnostics"); warnings.Controls.Add(diagnostics);
        UpdateDiagnostics();
        tabs.TabPages.AddRange([model, nativePage, dump, raw, colors, warnings]);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, AutoSize = false };
        buttons.Controls.Add(filter); buttons.Controls.Add(includeAncestors);
        var navigate = new Button { Text = "Go to source", AutoSize = true }; navigate.Click += (_, _) => Navigate(); buttons.Controls.Add(navigate);
        var edit = new Button { Text = "Edit declaration…", AutoSize = true }; edit.Click += (_, _) => Edit(); buttons.Controls.Add(edit);
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel }; buttons.Controls.Add(close); CancelButton = close;
        Controls.Add(tabs); Controls.Add(buttons);
        Controls.Add(new Label { Dock = DockStyle.Top, Height = 38, Text = "Modeled ranks are not authoritative native winners. Inspect the native tab for actual measurements and GTK3 source sections; use Diagnostics for unresolved or unsupported inputs." });
        filter.TextChanged += (_, _) => Populate(); includeAncestors.CheckedChanged += (_, _) => Populate();
        cascade.SelectedIndexChanged += (_, _) => Describe(); cascade.DoubleClick += (_, _) => Navigate(); nativeList.DoubleClick += (_, _) => Navigate();
        var computed = new Dictionary<string, string>(native.Computed ?? geometry.ComputedStyle ?? new Dictionary<string, string>());
        computed.TryAdd("color", geometry.Foreground); computed.TryAdd("font (Pango context)", geometry.Font);
        var provenance = (native.Provenance ?? []).ToLookup(p => p.Property);
        foreach (var property in computed.Keys.Concat(provenance.Select(p => p.Key)).Distinct().Order(StringComparer.Ordinal))
        {
            var sections = provenance[property].ToArray();
            if (sections.Length == 0) nativeList.Items.Add(new ListViewItem([property, computed.GetValueOrDefault(property, ""), "Not exposed", ""]));
            else foreach (var section in sections)
                nativeList.Items.Add(new ListViewItem([property, computed.GetValueOrDefault(property, ""), section.Path, section.Line.ToString()]) { Tag = section });
        }
        Populate();
    }

    private void BuildNodeBrowser(TabPage page, NativeCssDump snapshot)
    {
        var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        var message = new Label { Dock = DockStyle.Top, Height = 44, Text = "Select a visible native node, then inspect its modeled cascade. Native computed metrics and source sections still belong to the originally selected widget only." };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38 };
        var inspect = new Button { Text = "Inspect selected CSS node", AutoSize = true };
        var restore = new Button { Text = "Return to widget cascade", AutoSize = true };
        bar.Controls.Add(inspect); bar.Controls.Add(restore);
        page.Controls.Add(tree); page.Controls.Add(bar); page.Controls.Add(message);
        var nodes = snapshot.Nodes ?? [];
        if (nodes.Length == 0)
        {
            message.Text = "Native node tree unavailable. " + snapshot.NodeWarning;
            inspect.Enabled = false;
        }
        else
        {
            try
            {
                var evidence = new NativeCssTree(nodes);
                var entries = new TreeNode[nodes.Length];
                for (var i = 0; i < nodes.Length; i++)
                {
                    var entry = new TreeNode(nodes[i].Label) { Tag = i };
                    if (!nodes[i].Visible) entry.ForeColor = SystemColors.GrayText;
                    entries[i] = entry;
                    if (nodes[i].Parent == -1) tree.Nodes.Add(entry);
                    else entries[nodes[i].Parent].Nodes.Add(entry);
                }
                tree.Nodes[0].Expand();
                inspect.Click += (_, _) =>
                {
                    if (tree.SelectedNode?.Tag is not int selected || !nodes[selected].Visible) return;
                    try { ChangeScope(CssCascade.Resolve(sources, evidence.Ancestry(selected), snapshot.GtkVersion, snapshot.GtkMinor), "Native CSS node: " + nodes[selected].Label); }
                    catch (Exception error) { MessageBox.Show(this, error.Message, Text); }
                };
                tree.NodeMouseDoubleClick += (_, _) => inspect.PerformClick();
            }
            catch (ArgumentException error) { message.Text = error.Message; inspect.Enabled = false; }
        }
        restore.Click += (_, _) => ChangeScope(widgetResult, "Selected widget hierarchy");
    }

    private void ChangeScope(CascadeResult scope, string label)
    {
        result = scope;
        resolver = new(sources, result, native.GtkVersion == 0 ? 4 : native.GtkVersion, native.GtkMinor);
        selectionLabel.Text = label;
        UpdateDiagnostics();
        Populate();
        tabs.SelectedIndex = 0;
    }

    private void UpdateDiagnostics()
    {
        diagnostics.Text = string.Join(Environment.NewLine, result.Warnings.Concat(renderWarnings)
            .Append(native.NodeWarning).Where(w => !string.IsNullOrWhiteSpace(w))
            .Prepend("Modeled results cover loaded providers and supported syntax only. Widget ancestry is approximate; the native node browser uses a guarded diagnostic snapshot, not a stable API. Built-in providers, animations, complex expressions and unsupported selectors may change actual results. GTK3 sections and native values belong to the originally selected widget; GTK4 has no equivalent public section API. Imports are disk snapshots. Refresh after source changes."));
    }

    private static TextBox ReadOnly(string value) => new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Text = value };
    private static void Columns(ListView list, (string Name, int Width)[] columns)
    { foreach (var column in columns) list.Columns.Add(column.Name, column.Width); }

    private void Populate()
    {
        cascade.BeginUpdate(); cascade.Items.Clear();
        foreach (var row in result.Rows)
        {
            var c = row.Candidate;
            if (!includeAncestors.Checked && row.Status == CascadeStatus.ShadowedAncestor) continue;
            if (filter.Text.Length != 0 && !($"{c.Property} {c.Selector} {c.Source.Path} {c.Value}").Contains(filter.Text, StringComparison.OrdinalIgnoreCase)) continue;
            var location = c.Location;
            var resolved = resolver.Resolve(c);
            var item = new ListViewItem([c.Property, c.Value, resolved.Value ?? "Unresolved", row.Status.ToString(), c.Selector, c.Specificity.ToString(), $"{c.Source.Provider.Priority} / {c.Source.ProviderOrder + 1}", c.Depth.ToString(), $"{location.Path}:{location.Line}:{location.Column}"]) { Tag = row };
            if (row.Status is CascadeStatus.Overridden or CascadeStatus.ShadowedAncestor) item.ForeColor = SystemColors.GrayText;
            cascade.Items.Add(item);
        }
        cascade.EndUpdate(); Describe();
    }

    private CascadeRow? SelectedRow => cascade.SelectedItems.Count == 0 ? null : cascade.SelectedItems[0].Tag as CascadeRow;
    private void Describe()
    {
        if (SelectedRow is not { } row) { detail.Clear(); return; }
        var c = row.Candidate;
        detail.Text = $"{row.Explanation}\r\nResolution: {resolver.Resolve(c).Explanation}\r\nProvider: {c.Source.Provider.SourcePath ?? c.Source.Provider.Path}\r\nImport chain: {c.Source.ImportChain}\r\nContext: {string.Join(" / ", c.Source.Rule.Context ?? [])}\r\nOriginal declaration: {c.Declaration.Name}: {c.Declaration.Value}" + (c.Shorthand ? " (editing changes the original shorthand, not just this longhand)" : "");
    }

    public static string? FindNativePath(CssSourceIndex index, NativeCssSource location)
    {
        if (location.Line <= 0 || string.IsNullOrEmpty(location.Path)) return null;
        if (index.Sources.ContainsKey(location.Path)) return location.Path;
        // WSL exposes drive paths under /mnt/<drive> and UNC distribution files under /.
        // Match only a unique, explicitly indexed source; do not open arbitrary native theme files.
        var candidates = index.Sources.Keys.Where(path =>
        {
            var normalized = path.Replace('\\', '/');
            if (normalized.Length >= 3 && normalized[1] == ':' && normalized[2] == '/') normalized = "/mnt/" + char.ToLowerInvariant(normalized[0]) + normalized[2..];
            else if (normalized.StartsWith("//wsl.localhost/", StringComparison.OrdinalIgnoreCase) || normalized.StartsWith("//wsl$/", StringComparison.OrdinalIgnoreCase))
            {
                var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
                normalized = "/" + string.Join("/", parts.Skip(2));
            }
            return string.Equals(normalized, location.Path, StringComparison.Ordinal);
        }).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private void Navigate()
    {
        if (tabs.SelectedIndex == 0 && SelectedRow is { } row) SelectedCandidate = row.Candidate;
        else if (tabs.SelectedIndex == 1 && nativeList.SelectedItems.Count != 0 && nativeList.SelectedItems[0].Tag is NativeCssSource location && FindNativePath(sources, location) != null) SelectedNative = location;
        else { MessageBox.Show(this, "Select a modeled declaration or a native section mapped to an indexed source.", Text); return; }
        DialogResult = DialogResult.OK; Close();
    }

    private void Edit()
    {
        if (tabs.SelectedIndex != 0 || SelectedRow is not { } row) return;
        var c = row.Candidate;
        using var dialog = new Form { Text = "Edit " + c.Declaration.Name, Width = 590, Height = 145, StartPosition = FormStartPosition.CenterParent };
        var value = new TextBox { Dock = DockStyle.Top, Text = c.Declaration.Value };
        var button = new Button { Dock = DockStyle.Bottom, Text = "Apply unsaved source edit", DialogResult = DialogResult.OK };
        dialog.Controls.Add(value); dialog.Controls.Add(button); dialog.AcceptButton = button;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        SelectedCandidate = c; NewValue = value.Text; DialogResult = DialogResult.OK; Close();
    }
}
