using System.ComponentModel;

namespace GnomeDesigner.WinForms;

/// <summary>A focusable console image, with navigation keys kept inside explicit interaction mode.</summary>
internal sealed class VmConsoleCanvas : PictureBox
{
    public VmConsoleCanvas()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ForwardNavigation { get; set; }

    protected override bool IsInputKey(Keys keyData) => ForwardNavigation || base.IsInputKey(keyData);
}
