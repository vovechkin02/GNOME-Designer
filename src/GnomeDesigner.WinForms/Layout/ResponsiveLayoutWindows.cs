using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Editors for source-defined adaptive breakpoints and layout equations.</summary>
internal static class ResponsiveLayoutWindows
{
    public static void EditBreakpoints(IWin32Window owner, UiDocument document, XElement host)
    {
        var entries = document.Breakpoints(host);
        Choose(owner, "Responsive breakpoints", entries.Select(e => e.Element("condition")?.Value ?? "(no condition)").ToArray(), index =>
        {
            var existing = index < 0 ? null : entries[index];
            using var dialog = new Form { Text = "Breakpoint condition and visual setters", Width = 780, Height = 480, StartPosition = FormStartPosition.CenterParent };
            var condition = new TextBox { Dock = DockStyle.Top, Text = existing?.Element("condition")?.Value ?? "max-width: 500sp" };
            var grid = new DataGridView { Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
            foreach (var header in new[] { "Target ID", "Property", "Value" }) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header });
            foreach (var setter in existing?.Elements("setter") ?? []) grid.Rows.Add((string?)setter.Attribute("object"), (string?)setter.Attribute("property"), setter.Value);
            var targets = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 }; targets.Items.AddRange(document.BreakpointTargets(host)); if (targets.Items.Count > 0) targets.SelectedIndex = 0;
            var properties = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 }; properties.Items.AddRange(UiDocument.BreakpointProperties); properties.SelectedIndex = 0;
            var add = new Button { Text = "Add setter", AutoSize = true }; add.Click += (_, _) => { if (targets.SelectedItem != null && properties.SelectedItem != null) grid.Rows.Add(targets.Text, properties.Text, ""); };
            var picker = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38 }; picker.Controls.AddRange([targets, properties, add]);
            var note = new Label { Dock = DockStyle.Top, Height = 32, Text = "Simple min/max width or height conditions. GTK evaluates the condition natively at the selected preview size." };
            dialog.Controls.Add(grid); dialog.Controls.Add(picker); dialog.Controls.Add(condition); dialog.Controls.Add(note);
            Footer(dialog, () => { grid.EndEdit(); document.SetBreakpoint(host, existing, condition.Text.Trim(), grid.Rows.Cast<DataGridViewRow>().Where(row => !row.IsNewRow).Select(row => new BreakpointSetter(Value(row, 0), Value(row, 1), Value(row, 2))).ToArray()); });
            return dialog.ShowDialog(owner) == DialogResult.OK;
        }, index => document.RemoveBreakpoint(host, entries[index]));
    }

    public static void EditConstraints(IWin32Window owner, UiDocument document, XElement manager)
    {
        var entries = document.Constraints(manager);
        Choose(owner, "Constraint layout equations", entries.Select(e => $"{(string?)e.Attribute("target")}.{(string?)e.Attribute("target-attribute")} {(string?)e.Attribute("relation") ?? "eq"} {(string?)e.Attribute("source")}.{(string?)e.Attribute("source-attribute")} + {(string?)e.Attribute("constant") ?? "0"}").ToArray(), index =>
        {
            var existing = index < 0 ? null : entries[index];
            string Read(string name, string fallback) => (string?)existing?.Attribute(name) ?? fallback;
            using var dialog = new Form { Text = "Constraint: target = source × multiplier + constant", Width = 590, Height = 460, StartPosition = FormStartPosition.CenterParent };
            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(10) };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ComboBox Choice(string label, string[] choices, string selected)
            {
                var input = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill }; input.Items.AddRange(choices); if (!choices.Contains(selected)) input.Items.Add(selected); input.SelectedItem = selected; AddRow(label, input); return input;
            }
            TextBox Number(string label, string value) { var field = new TextBox { Text = value, Dock = DockStyle.Fill }; AddRow(label, field); return field; }
            void AddRow(string label, Control field) { var row = fields.RowCount++; fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); fields.Controls.Add(new Label { Text = label, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, row); fields.Controls.Add(field, 1, row); }
            var targets = document.ConstraintTargets(manager);
            var target = Choice("Target", targets, Read("target", targets.Last()));
            var targetAttribute = Choice("Target attribute", UiDocument.ConstraintAttributes, Read("target-attribute", "start"));
            var relation = Choice("Relation", ["eq", "le", "ge"], Read("relation", "eq"));
            var source = Choice("Source (blank = constant)", ["", .. targets], Read("source", "super"));
            var sourceAttribute = Choice("Source attribute", UiDocument.ConstraintAttributes, Read("source-attribute", "start"));
            var multiplier = Number("Multiplier", Read("multiplier", "1")); var constant = Number("Constant", Read("constant", "0"));
            var strength = Choice("Strength", ["required", "strong", "medium", "weak"], Read("strength", "required"));
            dialog.Controls.Add(fields);
            Footer(dialog, () => document.SetConstraint(manager, existing, new(target.Text, targetAttribute.Text, relation.Text, source.Text, sourceAttribute.Text, multiplier.Text, constant.Text, strength.Text)));
            return dialog.ShowDialog(owner) == DialogResult.OK;
        }, index => document.RemoveConstraint(manager, entries[index]));
    }

    private static string Value(DataGridViewRow row, int index) => Convert.ToString(row.Cells[index].Value) ?? "";

    private static void Choose(IWin32Window owner, string title, string[] names, Func<int, bool> edit, Action<int> remove)
    {
        using var dialog = new Form { Text = title, Width = 650, Height = 390, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill }; list.Items.AddRange(names); if (names.Length > 0) list.SelectedIndex = 0;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40 };
        void Button(string label, Action action) { var button = new Button { Text = label, AutoSize = true }; button.Click += (_, _) => { try { action(); } catch (Exception error) { MessageBox.Show(dialog, error.Message, title); } }; buttons.Controls.Add(button); }
        Button("Add", () => { if (edit(-1)) dialog.Close(); });
        Button("Edit selected", () => { if (list.SelectedIndex >= 0 && edit(list.SelectedIndex)) dialog.Close(); });
        Button("Remove selected", () => { if (list.SelectedIndex >= 0 && MessageBox.Show(dialog, "Remove selected definition?", title, MessageBoxButtons.YesNo) == DialogResult.Yes) { remove(list.SelectedIndex); dialog.Close(); } });
        Button("Close", dialog.Close);
        dialog.Controls.Add(list); dialog.Controls.Add(buttons); dialog.ShowDialog(owner);
    }

    private static void Footer(Form dialog, Action apply)
    {
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var save = new Button { Text = "Apply", AutoSize = true }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        save.Click += (_, _) => { try { apply(); dialog.DialogResult = DialogResult.OK; } catch (Exception error) { MessageBox.Show(dialog, error.Message, "Invalid layout"); } };
        buttons.Controls.AddRange([save, cancel]); dialog.Controls.Add(buttons); dialog.CancelButton = cancel;
    }
}
