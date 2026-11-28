using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class WorkspacePanels
{
    private Panel? flyout;
    private string? flyoutPanel;
    private string? pendingPanel;
    private long pendingSince;
    private long outsideSince;
    private bool flyoutFocused;

    private void AddStrip(DockEdge edge, int column, int row)
    {
        var vertical = edge is DockEdge.Left or DockEdge.Right;
        var strip = new ToolStrip
        {
            Dock = DockStyle.Fill, AutoSize = false, GripStyle = ToolStripGripStyle.Hidden, Margin = Padding.Empty,
            LayoutStyle = vertical ? ToolStripLayoutStyle.VerticalStackWithOverflow : ToolStripLayoutStyle.HorizontalStackWithOverflow,
            AccessibleName = edge + " auto-hide tools", CanOverflow = true, Padding = new Padding(1)
        };
        strips.Add(edge, strip);
        table.Controls.Add(strip, column, row);
    }

    private void RefreshStrips()
    {
        pendingPanel = null;
        foreach (var (edge, strip) in strips)
        {
            foreach (var item in strip.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            strip.Items.Clear();
            var parked = layout.Parked.Where(item => !item.Hidden && item.Edge == edge).ToArray();
            var vertical = edge is DockEdge.Left or DockEdge.Right;
            if (vertical) table.ColumnStyles[edge == DockEdge.Left ? 0 : 2].Width = parked.Length == 0 ? 0 : Scale(30);
            else table.RowStyles[edge == DockEdge.Top ? 0 : 2].Height = parked.Length == 0 ? 0 : Scale(30);
            strip.Visible = parked.Length > 0;
            foreach (var item in parked)
            {
                var button = new ToolStripButton(item.Panel)
                {
                    DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Show " + item.Panel,
                    TextDirection = edge == DockEdge.Left ? ToolStripTextDirection.Vertical270 : edge == DockEdge.Right ? ToolStripTextDirection.Vertical90 : ToolStripTextDirection.Horizontal
                };
                button.MouseEnter += (_, _) => { pendingPanel = item.Panel; pendingSince = Environment.TickCount64; };
                button.MouseLeave += (_, _) => { if (pendingPanel == item.Panel) pendingPanel = null; };
                button.Click += (_, _) =>
                {
                    pendingPanel = null;
                    if (flyoutPanel == item.Panel && flyoutFocused) CloseFlyout();
                    else OpenFlyout(item.Panel, true);
                };
                button.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right) ShowMenu(item.Panel, null, Cursor.Position); };
                strip.Items.Add(button);
            }
        }
        table.PerformLayout();
    }

    private void OpenFlyout(string panel, bool focus)
    {
        if (rebuilding || shuttingDown || layout.Parked.FirstOrDefault(item => item.Panel == panel && !item.Hidden) is not { } parked) return;
        if (flyoutPanel == panel)
        {
            if (focus) { flyoutFocused = true; tools[panel].Focus(); }
            return;
        }
        CloseFlyout();
        flyoutPanel = panel;
        flyoutFocused = focus;
        outsideSince = 0;
        flyout = new Panel { BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Control, AccessibleName = panel + " auto-hide flyout" };
        var title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = panel, Padding = new Padding(5, 0, 0, 0), Cursor = Cursors.SizeAll };
        var header = MakeHeader(title, () => panel, () => null, true);
        AttachDrag(title, () => [panel], null, () => panel);
        flyout.Controls.Add(tools[panel]);
        tools[panel].Dock = DockStyle.Fill;
        flyout.Controls.Add(header);
        surface.Controls.Add(flyout);
        PositionFlyout();
        flyout.BringToFront();
        if (focus) tools[panel].Focus();
    }

    private void PositionFlyout()
    {
        if (flyout == null || flyoutPanel == null || layout.Parked.FirstOrDefault(item => item.Panel == flyoutPanel) is not { } item) return;
        var area = surface.ClientRectangle;
        var width = Math.Min(area.Width, Scale(370));
        var height = Math.Min(area.Height, Scale(280));
        flyout.Bounds = item.Edge switch
        {
            DockEdge.Left => new Rectangle(0, 0, width, area.Height),
            DockEdge.Right => new Rectangle(Math.Max(0, area.Width - width), 0, width, area.Height),
            DockEdge.Top => new Rectangle(0, 0, area.Width, height),
            _ => new Rectangle(0, Math.Max(0, area.Height - height), area.Width, height)
        };
    }

    private void PollFlyout()
    {
        if (rebuilding || shuttingDown || drag != null) return;
        var now = Environment.TickCount64;
        if (pendingPanel != null && now - pendingSince >= 350)
        {
            var panel = pendingPanel;
            pendingPanel = null;
            if (Form.ActiveForm == owner && !AnyMenuOpen()) OpenFlyout(panel, false);
        }
        if (flyout == null || flyoutPanel == null) return;
        if (flyout.ContainsFocus) flyoutFocused = true;
        var point = Cursor.Position;
        var overFlyout = flyout.RectangleToScreen(flyout.ClientRectangle).Contains(point);
        var overStrip = strips.Values.Any(strip => strip.Visible && strip.RectangleToScreen(strip.ClientRectangle).Contains(point));
        if (AnyMenuOpen() || owner.OwnedForms.Any(form => form.Visible && form.Modal) || (Form.ActiveForm == owner && (overFlyout || overStrip || flyout.ContainsFocus))) { outsideSince = 0; return; }
        if (outsideSince == 0) outsideSince = now;
        else if (now - outsideSince >= 650) CloseFlyout();
    }

    private int openMenus;
    private bool AnyMenuOpen() => openMenus > 0;

    private void CloseFlyout()
    {
        if (flyout == null) return;
        if (flyoutPanel != null && tools.TryGetValue(flyoutPanel, out var control)) control.Parent?.Controls.Remove(control);
        var previous = flyout;
        flyout = null;
        flyoutPanel = null;
        flyoutFocused = false;
        outsideSince = 0;
        previous.Dispose();
    }
}
