using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Non-activating docking compass. Screen hit testing is shared with the drag controller.</summary>
internal sealed class DockingGuide : Form
{
    private DockPlacement? active;
    private bool allowTabs;
    private readonly Dictionary<DockPlacement, Rectangle> tiles = new();

    public DockingGuide()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = SystemColors.Control;
        AccessibleName = "Docking guide";
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return parameters;
        }
    }

    public void Position(Form owner, Rectangle target, bool tabs, int dpi)
    {
        var tile = Math.Max(24, 34 * dpi / 96);
        var gap = Math.Max(2, 3 * dpi / 96);
        var step = tile + gap;
        var extent = 3 * tile + 4 * gap;
        // Small panes still support docking by their edges and context menus.
        if (target.Width < extent || target.Height < extent)
        {
            Hide();
            tiles.Clear();
            return;
        }
        allowTabs = tabs;
        tiles.Clear();
        tiles[DockPlacement.Left] = new(gap, gap + step, tile, tile);
        tiles[DockPlacement.Right] = new(gap + 2 * step, gap + step, tile, tile);
        tiles[DockPlacement.Top] = new(gap + step, gap, tile, tile);
        tiles[DockPlacement.Bottom] = new(gap + step, gap + 2 * step, tile, tile);
        if (tabs) tiles[DockPlacement.Tabs] = new(gap + step, gap + step, tile, tile);
        var bounds = new Rectangle(target.Left + (target.Width - extent) / 2, target.Top + (target.Height - extent) / 2, extent, extent);
        if (Bounds != bounds) Bounds = bounds;
        if (Owner != owner && Visible) Hide();
        if (!Visible) Show(owner);
        Invalidate();
    }

    public DockPlacement? Hit(Point screen)
    {
        if (!Visible) return null;
        var point = PointToClient(screen);
        foreach (var (placement, tile) in tiles)
            if (tile.Contains(point)) return placement;
        return null;
    }

    public void Highlight(DockPlacement? placement)
    {
        if (active == placement) return;
        active = placement;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        foreach (var (placement, tile) in tiles)
        {
            var selected = placement == active;
            using var fill = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Window);
            e.Graphics.FillRectangle(fill, tile);
            e.Graphics.DrawRectangle(SystemPens.ControlDark, tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
            var glyph = placement switch { DockPlacement.Left => "←", DockPlacement.Right => "→", DockPlacement.Top => "↑", DockPlacement.Bottom => "↓", _ => "▣" };
            TextRenderer.DrawText(e.Graphics, glyph, Font, tile, selected ? SystemColors.HighlightText : SystemColors.WindowText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        if (!allowTabs) TextRenderer.DrawText(e.Graphics, "×", Font, ClientRectangle, SystemColors.GrayText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
