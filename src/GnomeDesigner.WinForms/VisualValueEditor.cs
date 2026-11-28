using System.ComponentModel;
using System.Drawing.Design;

namespace GnomeDesigner.WinForms;

/// <summary>Provides visual pickers for literal CSS and SVG values without changing symbolic expressions automatically.</summary>
internal sealed class VisualValueEditor(bool font) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (font)
        {
            using var picker = new FontDialog { FontMustExist = true };
            try { picker.Font = new Font((value?.ToString() ?? "").Trim('"', '\''), 11); } catch (ArgumentException) { }
            return picker.ShowDialog() == DialogResult.OK ? "\"" + picker.Font.FontFamily.Name + "\"" : value;
        }
        using var dialog = new ColorDialog { FullOpen = true };
        try { dialog.Color = ColorTranslator.FromHtml(value?.ToString() ?? ""); } catch (Exception) { }
        return dialog.ShowDialog() == DialogResult.OK ? $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}" : value;
    }
}
