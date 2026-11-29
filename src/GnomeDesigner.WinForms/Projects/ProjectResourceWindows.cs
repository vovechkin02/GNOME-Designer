using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Repository-local settings and explicit trust choices.</summary>
internal sealed class ProjectProfileDialog : Form
{
    public ProjectProfileDialog(DesignerProject profile, ProjectResources index)
    {
        Text = "Project preview profile"; Width = 880; Height = 560; StartPosition = FormStartPosition.CenterParent;
        var auto = new CheckBox { Text = "Automatically compile and register saved GResources (trusted project)", Checked = profile.AutoResources, AutoSize = true };
        var fonts = new CheckBox { Text = "Register project fonts in the isolated GTK process", Checked = profile.LoadFonts, AutoSize = true };
        var icons = new CheckBox { Text = "Use discovered icon theme directories", Checked = profile.LoadIcons, AutoSize = true };
        var theme = new TextBox { Text = profile.IconTheme, Width = 220, PlaceholderText = "Theme name (blank = default)" };
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 115, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8) };
        header.Controls.AddRange([auto, fonts, icons, theme]);
        var grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Include", FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Manifest", ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Source directories (semicolon-separated, repository-relative)" });
        foreach (var manifest in index.Manifests)
        {
            var relative = Path.GetRelativePath(index.Root, manifest);
            var dirs = profile.SourceDirectories.GetValueOrDefault(relative) ?? index.SourceDirectories.GetValueOrDefault(manifest)?.Select(d => Path.GetRelativePath(index.Root, d)).ToArray() ?? [Path.GetRelativePath(index.Root, Path.GetDirectoryName(manifest)!), "."];
            grid.Rows.Add(!profile.ExcludedManifests.Contains(relative, SourcePaths.Comparer), relative, string.Join(";", dirs));
        }
        var save = new Button { Text = "Apply", AutoSize = true }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft }; footer.Controls.AddRange([cancel, save]);
        save.Click += (_, _) =>
        {
            try
            {
                grid.EndEdit(); var dirs = new Dictionary<string, string[]>(); var excluded = new List<string>();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    var file = (string)row.Cells[1].Value;
                    var paths = (Convert.ToString(row.Cells[2].Value) ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (row.Cells[0].Value is not true) { excluded.Add(file); dirs[file] = paths; continue; }
                    if (paths.Length == 0 || paths.Any(p => !Directory.Exists(ProjectResources.LocalPath(index.Root, p)))) throw new FormatException("Invalid source directories for " + file);
                    dirs[file] = paths;
                }
                profile.AutoResources = auto.Checked; profile.LoadFonts = fonts.Checked; profile.LoadIcons = icons.Checked; profile.IconTheme = theme.Text.Trim(); profile.SourceDirectories = dirs; profile.ExcludedManifests = excluded.ToArray();
                DialogResult = DialogResult.OK;
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, Text); }
        };
        Controls.Add(grid); Controls.Add(header); Controls.Add(footer); AcceptButton = save; CancelButton = cancel;
    }
}

/// <summary>Searchable resource, reference, manifest and Meson inventory.</summary>
internal sealed class ProjectResourceWindow : Form
{
    public string? SelectedPath { get; private set; }
    public bool EditManifest { get; private set; }

    public ProjectResourceWindow(ProjectResources index)
    {
        Text = "Project resources and dependencies"; Width = 1150; Height = 650; StartPosition = FormStartPosition.CenterParent;
        var filter = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Filter resources, references, paths..." };
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        foreach (var column in new[] { "Kind", "Resource / reference", "Source", "Manifest / details" }) grid.Columns.Add(column, column);
        var rows = new List<(string Kind, string Name, string? Path, string Detail, string? Manifest)>();
        foreach (var file in index.Manifests) rows.Add(("Manifest", Path.GetRelativePath(index.Root, file), file, "Saved XML", file));
        foreach (var entry in index.Entries) rows.Add(("Resource", entry.Uri, entry.File, Path.GetRelativePath(index.Root, entry.Manifest) + (entry.File == null ? " — unresolved" : ""), entry.Manifest));
        foreach (var reference in index.References) foreach (var uri in reference.Value) rows.Add(("Reference", uri, reference.Key, index.Entries.Any(e => e.Uri == uri && e.File != null) ? "Indexed" : "Not resolved in repository", null));
        foreach (var meson in index.MesonReferences) foreach (var manifest in meson.Value) rows.Add(("Meson hint", manifest, meson.Key, "Literal reference (not evaluated)", null));
        foreach (var font in index.Fonts) rows.Add(("Font", Path.GetFileName(font), font, "Preview font", null));
        foreach (var icon in index.IconDirectories) rows.Add(("Icon search path", icon, null, "Discovered index.theme", null));
        foreach (var warning in index.Diagnostics) rows.Add(("Diagnostic", warning, null, "", null));
        void Fill()
        {
            grid.Rows.Clear();
            foreach (var row in rows.Where(r => ($"{r.Kind} {r.Name} {r.Path} {r.Detail}").Contains(filter.Text, StringComparison.OrdinalIgnoreCase)))
            {
                var i = grid.Rows.Add(row.Kind, row.Name, row.Path ?? "", row.Detail); grid.Rows[i].Tag = row;
            }
        }
        void Choose(bool manifest)
        {
            if (grid.CurrentRow?.Tag is not ValueTuple<string, string, string?, string, string?> row) return;
            var path = manifest ? row.Item5 : row.Item3;
            if (path == null || !File.Exists(path)) return;
            SelectedPath = path; EditManifest = manifest; DialogResult = DialogResult.OK;
        }
        filter.TextChanged += (_, _) => Fill(); grid.CellDoubleClick += (_, _) => Choose(false);
        var open = new Button { Text = "Open source", AutoSize = true }; open.Click += (_, _) => Choose(false);
        var edit = new Button { Text = "Edit manifest", AutoSize = true }; edit.Click += (_, _) => Choose(true);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42 }; footer.Controls.AddRange([open, edit]);
        Controls.Add(grid); Controls.Add(filter); Controls.Add(footer); Fill();
    }
}

/// <summary>Staged resource manifest editing; Apply is a single source undo operation.</summary>
internal sealed class ResourceManifestWindow : Form
{
    public ResourceManifestWindow(SourceDocument target)
    {
        Text = "GResource manifest — " + Path.GetFileName(target.Path); Width = 900; Height = 520; StartPosition = FormStartPosition.CenterParent;
        var before = target.Text; var draft = new SourceDocument(target.Path, before); var model = new ResourceManifest(draft);
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        foreach (var column in new[] { "Prefix", "File", "Alias", "Compressed", "Preprocess" }) grid.Columns.Add(new DataGridViewTextBoxColumn { Name = column, HeaderText = column, SortMode = DataGridViewColumnSortMode.NotSortable });
        void Fill()
        {
            grid.Rows.Clear();
            foreach (var group in XDocument.Parse(draft.Text).Root!.Elements("gresource")) foreach (var entry in group.Elements("file"))
                grid.Rows.Add((string?)group.Attribute("prefix") ?? "/", entry.Value, (string?)entry.Attribute("alias"), (string?)entry.Attribute("compressed"), (string?)entry.Attribute("preprocess"));
        }
        var prefix = new TextBox { Width = 160, Text = "/com/majoris" }; var file = new TextBox { Width = 180, PlaceholderText = "Relative source file" }; var alias = new TextBox { Width = 145, PlaceholderText = "Optional alias" };
        var compress = new CheckBox { Text = "Compressed", AutoSize = true }; var preprocess = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 }; preprocess.Items.AddRange(["", "xml-stripblanks", "json-stripblanks", "to-pixdata"]); preprocess.SelectedIndex = 0;
        var add = new Button { Text = "Add", AutoSize = true }; var update = new Button { Text = "Update selected", AutoSize = true }; var remove = new Button { Text = "Remove selected", AutoSize = true };
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 70 }; header.Controls.AddRange([prefix, file, alias, compress, preprocess, add, update, remove]);
        void Edit(Action action) { try { action(); Fill(); } catch (Exception error) { MessageBox.Show(this, error.Message, Text); } }
        add.Click += (_, _) => Edit(() => model.Add(prefix.Text.Trim(), file.Text.Trim(), alias.Text.Trim(), compress.Checked, preprocess.Text));
        update.Click += (_, _) => Edit(() => { if (grid.CurrentRow != null) model.Update(grid.CurrentRow.Index, prefix.Text.Trim(), file.Text.Trim(), alias.Text.Trim(), compress.Checked, preprocess.Text); });
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var cells = grid.Rows[e.RowIndex].Cells;
            prefix.Text = Convert.ToString(cells[0].Value) ?? "/"; file.Text = Convert.ToString(cells[1].Value) ?? ""; alias.Text = Convert.ToString(cells[2].Value) ?? "";
            compress.Checked = Convert.ToString(cells[3].Value) == "true";
            var option = Convert.ToString(cells[4].Value) ?? "";
            if (!preprocess.Items.Contains(option)) preprocess.Items.Add(option);
            preprocess.SelectedItem = option;
        };
        remove.Click += (_, _) => Edit(() => { if (grid.CurrentRow != null) model.Remove(grid.CurrentRow.Index); });
        var apply = new Button { Text = "Apply to document", AutoSize = true }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        apply.Click += (_, _) => { if (target.Text != before) { MessageBox.Show(this, "Source changed; reopen the editor."); return; } target.Change(draft.Text); DialogResult = DialogResult.OK; };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft }; footer.Controls.AddRange([cancel, apply]);
        Controls.Add(grid); Controls.Add(header); Controls.Add(footer); CancelButton = cancel; Fill();
    }
}

/// <summary>Filters names exposed by the native theme or resource inventory.</summary>
internal sealed class AssetPickerWindow : Form
{
    public string? SelectedValue { get; private set; }
    public string PropertyName => property.Text.Trim();
    private readonly TextBox property = new() { Dock = DockStyle.Top };

    public AssetPickerWindow(string title, IEnumerable<string> values, string defaultProperty, Func<string, Task<RenderFrame>>? renderIcon = null, Func<Task<string[]>>? load = null, bool lockProperty = false, string initialValue = "")
    {
        Text = title; Width = 550; Height = 620; StartPosition = FormStartPosition.CenterParent;
        var all = values.ToArray(); var filter = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Filter names..." }; var list = new ListBox { Dock = DockStyle.Fill }; property.Text = defaultProperty; property.ReadOnly = lockProperty;
        var label = new Label { Text = "Writable widget property", Dock = DockStyle.Top, Height = 22 };
        void Fill() { list.BeginUpdate(); list.Items.Clear(); list.Items.AddRange(all.Where(s => s.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray()); list.EndUpdate(); }
        void Pick() { if (list.SelectedItem is string value && PropertyName.Length > 0) { SelectedValue = value; DialogResult = DialogResult.OK; } }
        var use = new Button { Text = "Apply selected", Dock = DockStyle.Bottom, Height = 34 }; use.Click += (_, _) => Pick(); list.DoubleClick += (_, _) => Pick(); filter.TextChanged += (_, _) => Fill();
        if (renderIcon != null)
        {
            var preview = new PreviewCanvas { Dock = DockStyle.Right, Width = 200, ReadOnlySelection = true, EmptyMessage = "Select and preview an icon" };
            var show = new Button { Text = "Native preview", Dock = DockStyle.Bottom, Height = 34 };
            show.Click += async (_, _) =>
            {
                if (list.SelectedItem is not string name) return;
                show.Enabled = false; use.Enabled = false;
                try { var frame = await renderIcon(name); if (!IsDisposed) preview.SetFrame(frame); }
                catch (Exception error) { if (!IsDisposed) MessageBox.Show(this, error.Message, Text); }
                finally { if (!IsDisposed) { show.Enabled = true; use.Enabled = true; } }
            };
            Controls.Add(list); Controls.Add(preview); Controls.Add(show);
        }
        else Controls.Add(list);
        Controls.Add(filter); Controls.Add(property); Controls.Add(label); Controls.Add(use); Fill(); AcceptButton = use;
        if (initialValue.Length > 0) list.SelectedItem = initialValue;
        if (load != null)
        {
            Shown += async (_, _) =>
            {
                use.Enabled = false; label.Text = "Loading native icons…";
                try { all = await load(); if (!IsDisposed) { Fill(); list.SelectedItem = initialValue; label.Text = "Writable widget property"; } }
                catch (Exception error) { if (!IsDisposed) label.Text = "Icon discovery failed: " + error.Message; }
                finally { if (!IsDisposed) use.Enabled = true; }
            };
        }
    }
}
