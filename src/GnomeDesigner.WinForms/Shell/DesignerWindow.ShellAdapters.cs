using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly Dictionary<string, string> standaloneShellRoles = new(StringComparer.Ordinal);
    private Dictionary<string, string> ShellRoles => projectProfile?.ShellRoleSelectors ?? standaloneShellRoles;

    private string ShellRoleSelector(ShellDesignRole role) => ShellRoles.GetValueOrDefault(role.Id, role.DefaultSelector);

    private void ChangeShellThemeMode()
    {
        if (shellSession is not { } session || shellDocument is not { } document) throw new InvalidOperationException("Start a Shell preview first.");
        using var dialog = new Form { Text = "Shell theme mode", Width = 500, Height = 230, StartPosition = FormStartPosition.CenterParent };
        var overlay = new RadioButton { Text = "Overlay — preserve the stock base theme", AutoSize = true, Checked = session.StyleMode == "overlay" };
        var replace = new RadioButton { Text = "Replace base — use only this base stylesheet and extension sheets", AutoSize = true, Checked = session.StyleMode == "base" };
        var note = new Label { Text = "Use a complete Shell stylesheet for replacement. The nested desktop can become unreadable if rules are missing. The host and source files are not modified.", Width = 450, Height = 65 };
        var apply = new Button { Text = "Apply", DialogResult = DialogResult.OK, AutoSize = true };
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        layout.Controls.AddRange([overlay, replace, note, apply]);
        dialog.Controls.Add(layout); dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) == DialogResult.OK && session == shellSession) session.SetStyleMode(replace.Checked ? "base" : "overlay", document.Text, ThemeDrafts(), ThemeSassRoot(document.Path));
    }

    private void OpenMappedHomeMenu()
    {
        if (shellSession is not { } session || shellFrame is not { } frame) throw new InvalidOperationException("Start a Shell preview first.");
        var selector = ShellRoleSelector(ShellDesignAdapters.Roles.First(role => role.Id == "home-button"));
        if (ShellDesignAdapters.Matches(frame.Root, selector).Length != 1) throw new InvalidOperationException("Use Components to map the Home menu launcher to one visible native button. Close the overview first.");
        session.SelectScene("home-menu", selector);
    }

    private void ShowShellNotification()
    {
        if (shellSession is not { } session) throw new InvalidOperationException("Start a Shell preview first.");
        using var dialog = new Form { Text = "Native notification sample", Width = 490, Height = 240, StartPosition = FormStartPosition.CenterParent };
        var title = new TextBox { Text = "File transfer completed", MaxLength = 120, Dock = DockStyle.Top };
        var body = new TextBox { Text = "All files copied successfully.", MaxLength = 1000, Multiline = true, Dock = DockStyle.Fill };
        var send = new Button { Text = "Show sample", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 34 };
        dialog.Controls.Add(body); dialog.Controls.Add(title); dialog.Controls.Add(send); dialog.AcceptButton = send;
        if (dialog.ShowDialog(this) != DialogResult.OK || session != shellSession) return;
        if (string.IsNullOrWhiteSpace(title.Text)) throw new ArgumentException("Enter a notification title.");
        session.SelectScene("notification", title: title.Text, body: body.Text);
    }

    private void OpenShellComponentEditor()
    {
        if (shellSession == null || shellFrame == null || shellDocument == null) throw new InvalidOperationException("Start a native Shell preview first.");
        using var chooser = new Form { Text = "Majoris Shell components", Width = 490, Height = 520, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill, DisplayMember = nameof(ShellDesignRole.Title) };
        list.Items.AddRange(ShellDesignAdapters.Roles.Cast<object>().ToArray()); list.SelectedIndex = 0;
        var note = new Label { Text = "Map semantic roles to real native actor selectors. Open the component in the nested desktop first. Mappings are saved in the local repository profile.", Dock = DockStyle.Top, Height = 64 };
        var edit = new Button { Text = "Edit selected component…", Dock = DockStyle.Bottom, Height = 38, DialogResult = DialogResult.OK };
        list.DoubleClick += (_, _) => { if (list.SelectedItem != null) chooser.DialogResult = DialogResult.OK; };
        chooser.Controls.Add(list); chooser.Controls.Add(note); chooser.Controls.Add(edit); chooser.AcceptButton = edit;
        if (chooser.ShowDialog(this) == DialogResult.OK && list.SelectedItem is ShellDesignRole role) EditShellComponent(role);
    }

    private void EditShellComponent(ShellDesignRole role)
    {
        if (shellSession is not { } session || shellDocument is not { } document || shellFrame is not { } frame) return;
        var snapshot = document.Text;
        using var dialog = new Form { Text = role.Title + " — visual adapter", Width = 830, Height = 570, StartPosition = FormStartPosition.CenterParent };
        var selector = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
        var options = frame.Root.Traverse().Where(a => a.Mapped && a.Visible).SelectMany(a => a.Selectors()).Where(ShellDesignAdapters.IsSelector).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        selector.Items.AddRange(options.Cast<object>().ToArray());
        var mapping = ShellRoleSelector(role);
        selector.Text = mapping;
        var hint = new Label { Dock = DockStyle.Top, Height = 52 };
        var grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "CSS property", ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "Source value (blank = unchanged)" });
        var original = new Dictionary<string, string>(StringComparer.Ordinal);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40 };
        var selected = new Button { Text = "Use canvas selection", AutoSize = true };
        var reload = new Button { Text = "Load selector values", AutoSize = true };
        var visual = new Button { Text = "Visual value…", AutoSize = true };
        top.Controls.AddRange([selected, reload, visual]);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, WrapContents = false };
        var apply = new Button { Text = "Apply CSS + mapping", AutoSize = true };
        var preview = new Button { Text = "Preview alignment…", AutoSize = true };
        var reset = new Button { Text = "Reset alignment", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([apply, preview, reset, close]);
        string loadedSelector = "";
        void LoadValues()
        {
            loadedSelector = selector.Text.Trim();
            grid.Rows.Clear(); original.Clear();
            foreach (var property in role.Properties)
            {
                var value = ShellDesignAdapters.IsSelector(loadedSelector) ? ShellDesignAdapters.Value(document, loadedSelector, property) ?? "" : "";
                original[property] = value; grid.Rows.Add(property, value);
            }
            ShellActor[] matches = shellFrame == null ? [] : ShellDesignAdapters.Matches(shellFrame.Root, loadedSelector);
            hint.Text = $"{matches.Length} visible match(es) in current frame. " + (matches.Length == 1 ? $"Native bounds: {matches[0].Width:0.##} × {matches[0].Height:0.##}. " : "") + "CSS changes affect every matching actor; alignment requires one actor.";
        }
        selected.Click += (_, _) =>
        {
            var actor = shellFrame?.Root.Traverse().FirstOrDefault(a => a.Key == shellSelection);
            var candidates = actor?.Selectors().Where(ShellDesignAdapters.IsSelector).ToArray() ?? [];
            var candidate = candidates.FirstOrDefault(s => s.StartsWith('#')) ?? candidates.FirstOrDefault();
            if (candidate != null) { selector.Text = candidate; LoadValues(); }
        };
        reload.Click += (_, _) => LoadValues();
        visual.Click += (_, _) =>
        {
            if (grid.CurrentRow == null) return;
            grid.EndEdit();
            var property = (string)grid.CurrentRow.Cells[0].Value!;
            var value = grid.CurrentRow.Cells[1].Value?.ToString() ?? "";
            var next = CssStructuredEditor.TryEdit(property, value, null, dialog);
            if (next != null) grid.CurrentRow.Cells[1].Value = next;
        };
        apply.Click += (_, _) => Safe(() =>
        {
            if (session != shellSession || document != shellDocument || document.Text != snapshot) throw new InvalidOperationException("Session or stylesheet changed. Reopen the adapter.");
            var target = selector.Text.Trim();
            if (target != loadedSelector) throw new InvalidOperationException("Load values for the selected actor first.");
            if (shellFrame == null || ShellDesignAdapters.Matches(shellFrame.Root, target).Length == 0) throw new InvalidOperationException("Select a native actor visible in the current scene.");
            grid.EndEdit();
            var changes = grid.Rows.Cast<DataGridViewRow>().Select(r => (Property: (string)r.Cells[0].Value!, Value: r.Cells[1].Value?.ToString() ?? ""))
                .Where(r => r.Value != original[r.Property] && !string.IsNullOrWhiteSpace(r.Value)).ToDictionary(r => r.Property, r => r.Value, StringComparer.Ordinal);
            ShellDesignAdapters.Apply(document, snapshot, role, target, changes);
            ShellRoles[role.Id] = target;
            if (shellLive) session.UpdateStyle(document.Text);
            dialog.DialogResult = DialogResult.OK;
        });
        preview.Click += (_, _) => Safe(() =>
        {
            var target = selector.Text.Trim();
            if (session != shellSession || shellFrame == null || ShellDesignAdapters.Matches(shellFrame.Root, target).Length != 1) throw new InvalidOperationException("Alignment requires one currently visible actor.");
            PreviewShellAlignment(dialog, session, target);
        });
        reset.Click += (_, _) => Safe(() => { if (session == shellSession) session.ResetAlignment(); });
        dialog.Controls.Add(grid); dialog.Controls.Add(top); dialog.Controls.Add(hint); dialog.Controls.Add(selector); dialog.Controls.Add(actions);
        dialog.CancelButton = close;
        LoadValues(); dialog.ShowDialog(this);
    }

    private static void PreviewShellAlignment(IWin32Window owner, ShellPreviewSession session, string selector)
    {
        using var dialog = new Form { Text = "Temporary native alignment", Width = 420, Height = 245, StartPosition = FormStartPosition.CenterParent };
        var horizontal = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
        var vertical = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
        foreach (var field in new[] { horizontal, vertical }) { field.Items.AddRange(new object[] { "start", "center", "end", "fill" }); field.SelectedIndex = 2; }
        var apply = new Button { Text = "Preview only", AutoSize = true, DialogResult = DialogResult.OK };
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.AddRange([new Label { Text = "Horizontal alignment", AutoSize = true }, horizontal, new Label { Text = "Vertical alignment", AutoSize = true }, vertical,
            new Label { Text = "Not a source change. The parent layout may override alignment.", Width = 370, Height = 37 }, apply]);
        dialog.Controls.Add(layout); dialog.AcceptButton = apply;
        if (dialog.ShowDialog(owner) == DialogResult.OK) session.PreviewAlignment(selector, horizontal.Text, vertical.Text);
    }
}
