using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly Dictionary<SourceDocument, DesignPreview> transientDesignData = new();
    private bool expandLooseTemplates = true;
    private SourceDocument? popupDocument;
    private string? popupKey;

    private string? SelectedPopup(SourceDocument? document) => document != null && document == popupDocument && current == document && selection == popupKey ? popupKey : null;

    private void ShowSelectedPopup()
    {
        if (current == null || ui == null || selection == null || ui.FindKey(selection) is not { } node) throw new InvalidOperationException("Select a popover or dialog in the outline.");
        var kind = UiDocument.EffectiveType(node);
        if (kind is not ("GtkPopover" or "GtkPopoverMenu" or "AdwDialog" or "AdwAlertDialog" or "AdwPreferencesDialog")) throw new InvalidOperationException("Select a GtkPopover or AdwDialog in the outline. GtkWindow and GtkDialog roots render directly.");
        popupDocument = current; popupKey = selection;
        views.SelectedIndex = 0;
        ScheduleRender();
    }

    private void ClearPopupScene()
    {
        popupDocument = null; popupKey = null; ScheduleRender();
    }

    private string? DesignProfileKey(SourceDocument? document)
    {
        if (document == null || rootFolder == null || projectProfile == null || !Path.IsPathRooted(document.Path)) return null;
        var relative = Path.GetRelativePath(rootFolder, document.Path);
        if (Path.IsPathRooted(relative) || relative.Split('/', '\\').Contains("..")) return null;
        return relative.Replace('\\', '/');
    }

    private DesignPreview PreviewData(SourceDocument? document)
    {
        if (document == null) return new();
        var key = DesignProfileKey(document);
        if (key != null && projectProfile!.DesignPreviews.TryGetValue(key, out var profile)) return profile;
        return transientDesignData.GetValueOrDefault(document) ?? new();
    }

    private PreviewTemplate[] TemplateSources(SourceDocument? document, bool gtk3)
    {
        if (document == null || !(projectProfile?.ExpandTemplates ?? expandLooseTemplates)) return [];
        var files = projectResources?.Files.AsEnumerable() ?? Enumerable.Empty<string>();
        return PreviewTemplates.Discover(files, open, document.Path, gtk3, Log);
    }

    private void ToggleTemplateExpansion()
    {
        if (projectProfile != null) projectProfile.ExpandTemplates = !projectProfile.ExpandTemplates;
        else expandLooseTemplates = !expandLooseTemplates;
        Log("Repository template expansion: " + ((projectProfile?.ExpandTemplates ?? expandLooseTemplates) ? "enabled" : "disabled"));
        ScheduleRender();
    }

    private void EditDesignData()
    {
        if (current == null || ui == null) throw new InvalidOperationException("Open a GTK UI document first.");
        var document = current;
        var source = new UiDocument(document, toolkit.SelectedIndex == 1);
        var data = PreviewData(document);
        var ids = source.Objects.Select(o => (string?)o.Attribute("id") ?? "").Where(id => id.Length > 0).Distinct().ToArray();
        using var dialog = new Form { Text = "Design-time sample values — " + Path.GetFileName(document.Path), Width = 760, Height = 490, StartPosition = FormStartPosition.CenterParent };
        var simulate = new CheckBox { Text = "Resolve simple direct scalar bindings using sample or literal values", Dock = DockStyle.Top, Height = 32, Checked = data.SimulateBindings };
        var table = new DataGridView { Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = true };
        table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Widget ID (explicit source ID)" });
        table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Visual property" });
        table.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Sample value" });
        foreach (var (id, values) in data.Values) foreach (var (name, value) in values) table.Rows.Add(id, name, value);
        var idPicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        idPicker.Items.AddRange(ids); if (ids.Length > 0) idPicker.SelectedIndex = 0;
        var propPicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
        propPicker.Items.AddRange(DesignPreview.VisualProperties); propPicker.SelectedIndex = 0;
        var add = new Button { Text = "Add value", AutoSize = true };
        add.Click += (_, _) => { if (idPicker.SelectedItem is string id && propPicker.SelectedItem is string name) table.Rows.Add(id, name, ""); };
        var pickers = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40 }; pickers.Controls.AddRange([idPicker, propPicker, add]);
        var note = new Label { Text = "Samples affect preview only. Delete rows to remove overrides. Application callbacks and complex binding expressions are not executed.", Dock = DockStyle.Top, Height = 40 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var apply = new Button { Text = "Apply", AutoSize = true }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        apply.Click += (_, _) =>
        {
            try
            {
                table.EndEdit();
                var next = DesignPreview.Create(source, simulate.Checked, table.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).Select(r => (Cell(r, 0), Cell(r, 1), Cell(r, 2))));
                var key = DesignProfileKey(document);
                if (key != null) projectProfile!.DesignPreviews[key] = next; else transientDesignData[document] = next;
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception error) { MessageBox.Show(dialog, error.Message, "Invalid sample values"); }
        };
        buttons.Controls.AddRange([apply, cancel]); dialog.Controls.Add(table); dialog.Controls.Add(pickers); dialog.Controls.Add(simulate); dialog.Controls.Add(note); dialog.Controls.Add(buttons); dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) == DialogResult.OK) ScheduleRender();
    }

    private static string Cell(DataGridViewRow row, int index) => Convert.ToString(row.Cells[index].Value) ?? "";

    private void InspectTemplateSources()
    {
        var definitions = TemplateSources(current, toolkit.SelectedIndex == 1);
        ShowText("Repository template definitions", definitions.Length == 0 ? "No additional templates discovered (or expansion disabled). Open a repository or additional .ui documents." : string.Join(Environment.NewLine, definitions.SelectMany(d => UiDocument.Parse(d.Xml).Root!.Elements("template").Select(t => $"{(string?)t.Attribute("class")} : {(string?)t.Attribute("parent")} — {d.Path}"))));
    }

    private void ResponsiveSize()
    {
        using var dialog = new Form { Text = "Responsive preview size", Width = 360, Height = 220, StartPosition = FormStartPosition.CenterParent };
        var sizes = new ListBox { Dock = DockStyle.Fill };
        var presets = new[] { (360, 640), (480, 640), (640, 480), (800, 600), (1024, 768), (1280, 900) };
        sizes.Items.AddRange(presets.Select(p => $"{p.Item1} × {p.Item2} logical px").ToArray()); sizes.SelectedIndex = 3;
        var apply = new Button { Text = "Preview", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(sizes); dialog.Controls.Add(apply); dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) == DialogResult.OK && sizes.SelectedIndex >= 0)
        {
            var (width, height) = presets[sizes.SelectedIndex]; previewWidth.Text = width.ToString(); previewHeight.Text = height.ToString(); ScheduleRender();
        }
    }

    private void EditResponsiveBreakpoints()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } selected || ui.BreakpointHost(selected) is not { } host) throw new InvalidOperationException("Select an AdwWindow, AdwApplicationWindow, AdwDialog or AdwBreakpointBin (or its child).");
        ResponsiveLayoutWindows.EditBreakpoints(this, ui, host);
    }

    private void EditConstraintRules()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } selected || ui.ConstraintManager(selected) is not { } manager) throw new InvalidOperationException("Select an existing GtkConstraintLayout or a widget using it.");
        ResponsiveLayoutWindows.EditConstraints(this, ui, manager);
    }
}
