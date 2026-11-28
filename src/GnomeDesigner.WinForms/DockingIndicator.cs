namespace GnomeDesigner.WinForms;

/// <summary>Draws a non-activating outline of the prospective dock region or tab insertion point.</summary>
internal sealed class DockingIndicator : Form
{
    private int thickness;

    public DockingIndicator()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = SystemColors.Highlight;
        Opacity = .72;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020; // No activation, tool window, transparent painting.
            return parameters;
        }
    }

    public void Position(Form owner, Rectangle bounds, int border)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) { Hide(); return; }
        var resize = Size != bounds.Size || thickness != border || Region == null;
        if (Bounds != bounds) Bounds = bounds;
        if (resize)
        {
            thickness = border;
            var region = new Region(new Rectangle(Point.Empty, bounds.Size));
            if (bounds.Width > 2 * border && bounds.Height > 2 * border)
                region.Exclude(new Rectangle(border, border, bounds.Width - 2 * border, bounds.Height - 2 * border));
            var previous = Region;
            Region = region;
            previous?.Dispose();
        }
        if (Owner != owner && Visible) Hide();
        if (!Visible) Show(owner);
    }
}
