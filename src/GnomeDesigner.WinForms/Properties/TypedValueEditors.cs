using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms.Design;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Edits a native Boolean with a checkbox, returning its original value on dismissal.</summary>
internal sealed class BooleanValueEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;
    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service || value is not bool current) return value;
        using var check = new CheckBox { Text = "Enabled", Checked = current, AutoSize = false, Width = 140, Height = 32, Padding = new Padding(8) };
        var selected = current;
        check.CheckedChanged += (_, _) => { selected = check.Checked; service.CloseDropDown(); };
        service.DropDownControl(check);
        return selected;
    }
}

/// <summary>Edits bounded scalar values using a numeric spinner and explicit confirmation.</summary>
internal sealed class NumericValueEditor(WidgetProperty property) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;
    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (value is not decimal current) return value;
        var minimum = VisualPropertyValue.TryNumber(property.Minimum, out var min) ? min : decimal.MinValue;
        var maximum = VisualPropertyValue.TryNumber(property.Maximum, out var max) ? max : decimal.MaxValue;
        if (current < minimum || current > maximum || minimum > maximum) return value;
        using var form = new Form { Text = property.Name, Width = 460, Height = 175, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        using var number = new NumericUpDown { Dock = DockStyle.Top, DecimalPlaces = VisualPropertyValue.IsInteger(property.Type) ? 0 : 8, Increment = VisualPropertyValue.IsInteger(property.Type) ? 1 : 0.1m, ThousandsSeparator = false };
        number.Minimum = decimal.MinValue; number.Maximum = decimal.MaxValue; number.Minimum = minimum; number.Maximum = maximum; number.Value = current;
        var label = new Label { Dock = DockStyle.Top, Height = 36, Text = $"Native range: {property.Minimum} to {property.Maximum}" };
        var buttons = EditorButtons.Create(form, out var apply);
        apply.Click += (_, _) => { try { VisualPropertyValue.Validate(property, VisualPropertyValue.Format(number.Value)); form.DialogResult = DialogResult.OK; } catch (ArgumentException error) { MessageBox.Show(form, error.Message, form.Text); } };
        form.Controls.Add(number); form.Controls.Add(label); form.Controls.Add(buttons);
        return form.ShowDialog() == DialogResult.OK ? number.Value : value;
    }
}

/// <summary>Provides multi-flag selection without dropping unknown bits or nicknames.</summary>
internal sealed class FlagValueEditor(string[] choices) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;
    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        var flags = VisualPropertyValue.ReadFlags(value?.ToString() ?? "", choices);
        if (flags == null)
        {
            MessageBox.Show("This source contains unknown or numeric flags. Use source editing to preserve them.", "Flags");
            return value;
        }
        using var form = new Form { Text = "Select flags", Width = 410, Height = 460, StartPosition = FormStartPosition.CenterParent };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true };
        foreach (var choice in choices) list.Items.Add(choice, flags.Contains(choice, StringComparer.Ordinal));
        var buttons = EditorButtons.Create(form, out var apply);
        apply.Click += (_, _) => form.DialogResult = DialogResult.OK;
        form.Controls.Add(list); form.Controls.Add(buttons);
        if (form.ShowDialog() != DialogResult.OK) return value;
        var selected = list.CheckedItems.Cast<string>().ToArray();
        return selected.ToHashSet(StringComparer.Ordinal).SetEquals(flags) ? value : selected.Length == 0 ? "0" : string.Join(" | ", selected);
    }
}

internal sealed class DelegateValueEditor(Func<string, string?> pick) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;
    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value) => pick(value?.ToString() ?? "") ?? value;
}

internal static class EditorButtons
{
    public static FlowLayoutPanel Create(Form owner, out Button apply)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6), WrapContents = false };
        apply = new Button { Text = "Apply", Width = 90, Height = 28 };
        var cancel = new Button { Text = "Cancel", Width = 90, Height = 28, DialogResult = DialogResult.Cancel };
        panel.Controls.Add(apply); panel.Controls.Add(cancel);
        owner.CancelButton = cancel; owner.AcceptButton = apply;
        return panel;
    }
}
