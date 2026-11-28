using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Separates modeled declarations, native computed values and native source evidence.</summary>
internal sealed class CascadeInspectorWindow : Form
{
    private readonly CascadeResult result;
    private readonly CssSourceIndex sources;
    private readonly ListView cascade = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly ListView nativeList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly TextBox filter = new() { Width = 230, PlaceholderText = "Filter property, selector or file" };
    private readonly CheckBox includeAncestors = new() { Text = "Show shadowed ancestors", AutoSize = true };
    private readonly TextBox detail = new() { Dock = DockStyle.Bottom, Height = 110, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    public CascadeDeclaration? SelectedCandidate { get; private set; }
    public NativeCssSource? SelectedNative { get; private set; }
    public string? NewValue { get; private set; }

    public CascadeInspectorWindow(CascadeResult result, CssSourceIndex sources, NativeCssDump native, WidgetBounds geometry, IEnumerable<string> renderWarnings)
    {
        this.result = result; this.sources = sources;
        Text = "CSS cascade inspector — " + geometry.CssName; Width = 1140; Height = 690; MinimumSize = new Size(720, 420); StartPosition = FormStartPosition.CenterParent;
        Columns(cascade, [("Property", 150), ("Modeled value", 160), ("Status", 140), ("Selector", 180), ("Specificity", 90), ("Provider", 100), ("Depth", 55), ("Source", 260)]);
        Columns(nativeList, [("Property", 170), ("Native value (if exposed)", 230), ("Native GTK3 section (not inferred)", 430), ("Line", 60)]);
        var model = new TabPage("Modeled cascade"); model.Controls.Add(cascade); model.Controls.Add(detail);
        var nativePage = new TabPage("Native values / provenance"); nativePage.Controls.Add(nativeList);
        var dump = new TabPage("Native CSS node tree"); dump.Controls.Add(ReadOnly(native.Text));
        var warnings = new TabPage("Diagnostics"); warnings.Controls.Add(ReadOnly(string.Join(Environment.NewLine, result.Warnings.Concat(renderWarnings).Prepend("The modeled cascade only covers loaded providers and supported syntax. Native widget ancestry is not the private CSS node tree. Built-in providers, animation, unresolved variables, unsupported shorthands and conditionals may change actual results. GTK3 section positions are native evidence when returned; GTK4 public API has no equivalent. Imports were read from disk before rendering; later changes require a new preview."))));
        tabs.TabPages.AddRange([model, nativePage, dump, warnings]);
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
            var item = new ListViewItem([c.Property, c.Value, row.Status.ToString(), c.Selector, c.Specificity.ToString(), $"{c.Source.Provider.Priority} / {c.Source.ProviderOrder + 1}", c.Depth.ToString(), $"{location.Path}:{location.Line}:{location.Column}"]) { Tag = row };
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
        detail.Text = $"{row.Explanation}\r\nProvider: {c.Source.Provider.SourcePath ?? c.Source.Provider.Path}\r\nImport chain: {c.Source.ImportChain}\r\nContext: {string.Join(" / ", c.Source.Rule.Context ?? [])}\r\nOriginal declaration: {c.Declaration.Name}: {c.Declaration.Value}" + (c.Shorthand ? " (editing changes the original shorthand, not just this longhand)" : "");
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
