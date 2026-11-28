using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class WorkspacePanels
{
    private sealed record DragState(Control Source, string[] Panels, Point Start);
    private sealed record DropTarget(string? Group, DockPlacement Placement, int? Index = null, DockEdge? Edge = null);
    private DragState? drag;
    private bool dragging;
    private DropTarget? drop;
    private DockingGuide? guide;
    private DockingIndicator? indicator;

    private void AttachDrag(Control handle, Func<string[]> selection, string? group, Func<string?> context)
    {
        handle.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
            {
                if (context() is { } panel) ShowMenu(panel, group, handle.PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            var panels = selection();
            if (panels.Length == 0) return;
            CancelDrag();
            drag = new(handle, panels.ToArray(), handle.PointToScreen(e.Location));
            handle.Capture = true;
        };
        handle.MouseMove += (_, e) =>
        {
            if (drag?.Source != handle) return;
            if ((e.Button & MouseButtons.Left) == 0) { CancelDrag(); return; }
            var screen = handle.PointToScreen(e.Location);
            if (!dragging)
            {
                var size = SystemInformation.DragSize;
                if (Math.Abs(screen.X - drag.Start.X) < size.Width / 2 && Math.Abs(screen.Y - drag.Start.Y) < size.Height / 2) return;
                dragging = true;
                handle.Cursor = Cursors.SizeAll;
            }
            UpdateTarget(screen);
        };
        handle.MouseUp += (_, e) =>
        {
            if (drag?.Source == handle && e.Button == MouseButtons.Left) FinishDrag(handle.PointToScreen(e.Location));
        };
        handle.MouseCaptureChanged += (_, _) => { if (drag?.Source == handle && !handle.Capture) CancelDrag(); };
        handle.Disposed += (_, _) => { if (drag?.Source == handle) CancelDrag(); };
    }

    private void FinishDrag(Point screen)
    {
        if (drag is not { } state) return;
        var moved = dragging;
        if (moved) UpdateTarget(screen);
        var destination = drop;
        CancelDrag();
        if (!moved) return;
        Queue(() => Change(value => destination switch
        {
            { Edge: { } edge } => value.MoveToEdge(state.Panels, edge),
            { Group: { } id } => value.Move(state.Panels, id, destination.Placement, destination.Index),
            _ when IsInsideWorkspaceWindow(screen) => value, // An invalid interior drop must not unexpectedly float.
            _ => value.Float(state.Panels, NewBounds(screen))
        }));
    }

    private void CancelDrag()
    {
        var source = drag?.Source;
        drag = null;
        dragging = false;
        drop = null;
        HideGuides();
        if (source != null && !source.IsDisposed)
        {
            source.Cursor = source is Label ? Cursors.SizeAll : Cursors.Default;
            if (source.Capture) source.Capture = false;
        }
    }

    private static DockBounds NewBounds(Point screen) => new(screen.X - 40, screen.Y - 18, 420, 470);

    private bool IsInsideWorkspaceWindow(Point point) => owner.Bounds.Contains(point) || windows.Values.Any(window => !window.IsDisposed && window.Visible && window.Bounds.Contains(point));

    private Form? TargetWindow(Point point)
    {
        foreach (var id in windowOrder.AsEnumerable().Reverse())
            if (windows.TryGetValue(id, out var window) && window.Visible && window.Bounds.Contains(point)) return window;
        return owner.Bounds.Contains(point) ? owner : null;
    }

    private void UpdateTarget(Point point)
    {
        drop = null;
        if (drag == null) return;
        var window = TargetWindow(point);
        if (window == null) { HideGuides(); return; }
        if (window == owner)
        {
            var bounds = surface.RectangleToScreen(surface.ClientRectangle);
            var band = Scale(14);
            if (bounds.Contains(point))
            {
                DockEdge? edge = point.X < bounds.Left + band ? DockEdge.Left : point.X >= bounds.Right - band ? DockEdge.Right :
                    point.Y < bounds.Top + band ? DockEdge.Top : point.Y >= bounds.Bottom - band ? DockEdge.Bottom : null;
                if (edge.HasValue)
                {
                    drop = new(null, DockLayout.Placement(edge.Value), Edge: edge);
                    guide?.Hide();
                    ShowIndicator(window, RegionFor(bounds, DockLayout.Placement(edge.Value), .22));
                    drag.Source.Cursor = Cursors.Cross;
                    return;
                }
            }
        }
        drag.Source.Cursor = Cursors.SizeAll;
        foreach (var (id, view) in groups)
        {
            if (!view.Host.Visible || view.Host.FindForm() != window) continue;
            var bounds = view.Host.RectangleToScreen(view.Host.ClientRectangle);
            if (!bounds.Contains(point)) continue;
            if (view.Tabs is { } tabs)
            {
                var local = tabs.PointToClient(point);
                for (var index = 0; index < tabs.TabCount; index++)
                {
                    var rect = tabs.GetTabRect(index);
                    if (!rect.Contains(local)) continue;
                    drop = new(id, DockPlacement.Tabs, index + (local.X >= rect.Left + rect.Width / 2 ? 1 : 0));
                    guide?.Hide();
                    var markerX = local.X >= rect.Left + rect.Width / 2 ? rect.Right : rect.Left;
                    var marker = tabs.RectangleToScreen(new Rectangle(markerX - 2, rect.Top, 4, rect.Height));
                    ShowIndicator(window, marker);
                    drag.Source.Cursor = Cursors.Cross;
                    return;
                }
            }
            guide ??= new DockingGuide();
            guide.Position(window, bounds, id != DockNode.DocumentId, view.Host.DeviceDpi);
            var placement = guide.Hit(point) ?? EdgeHit(bounds, point, id != DockNode.DocumentId);
            if (placement.HasValue)
            {
                drop = new(id, placement.Value);
                ShowIndicator(window, RegionFor(bounds, placement.Value, .30));
                drag.Source.Cursor = Cursors.Cross;
            }
            else indicator?.Hide();
            guide.Highlight(placement);
            return;
        }
        HideGuides();
    }

    private void HideGuides()
    {
        guide?.Hide();
        indicator?.Hide();
    }

    private void ShowIndicator(Form window, Rectangle bounds)
    {
        indicator ??= new DockingIndicator();
        indicator.Position(window, bounds, Math.Max(2, Scale(3)));
    }

    private static Rectangle RegionFor(Rectangle bounds, DockPlacement placement, double fraction)
    {
        var width = Math.Max(1, (int)Math.Round(bounds.Width * fraction));
        var height = Math.Max(1, (int)Math.Round(bounds.Height * fraction));
        return placement switch
        {
            DockPlacement.Left => new(bounds.Left, bounds.Top, width, bounds.Height),
            DockPlacement.Right => new(bounds.Right - width, bounds.Top, width, bounds.Height),
            DockPlacement.Top => new(bounds.Left, bounds.Top, bounds.Width, height),
            DockPlacement.Bottom => new(bounds.Left, bounds.Bottom - height, bounds.Width, height),
            _ => bounds
        };
    }

    private static DockPlacement? EdgeHit(Rectangle bounds, Point point, bool tabs)
    {
        var x = (double)(point.X - bounds.Left) / Math.Max(1, bounds.Width);
        var y = (double)(point.Y - bounds.Top) / Math.Max(1, bounds.Height);
        var distances = new[] { (x, DockPlacement.Left), (1 - x, DockPlacement.Right), (y, DockPlacement.Top), (1 - y, DockPlacement.Bottom) };
        var nearest = distances.MinBy(item => item.Item1);
        return nearest.Item1 < .23 ? nearest.Item2 : tabs ? DockPlacement.Tabs : null;
    }

    public bool PreFilterMessage(ref Message message)
    {
        const int KeyDown = 0x0100;
        const int SysKeyDown = 0x0104;
        const int RightDown = 0x0204;
        const int LeftUp = 0x0202;
        // Finish before the native tab control processes button-up and releases capture.
        if (dragging && message.Msg == LeftUp)
        {
            FinishDrag(Cursor.Position);
            return true;
        }
        if (drag != null && (((message.Msg is KeyDown or SysKeyDown) && message.WParam.ToInt32() == (int)Keys.Escape) || message.Msg == RightDown))
        {
            CancelDrag();
            return true;
        }
        if (flyoutPanel != null && !AnyMenuOpen() && message.Msg == KeyDown && message.WParam.ToInt32() == (int)Keys.Escape)
        {
            CloseFlyout();
            return true;
        }
        return false;
    }

    private void ShowMenu(string panel, string? groupId, Point point)
    {
        var menu = new ContextMenuStrip();
        ToolStripMenuItem Item(string caption, Func<DockLayout, DockLayout> operation)
        {
            var item = new ToolStripMenuItem(caption);
            item.Click += (_, _) => Queue(() => Change(operation));
            return item;
        }
        menu.Items.Add(Item("Dock / pin tool", value => value.Restore(panel)));
        menu.Items.Add(Item("Float tool", value => value.Float([panel], NewBounds(point))));
        if (groupId != null && layout.Find(groupId) is { Tabs.Length: > 1 } group)
            menu.Items.Add(Item("Float entire group", value => value.Float(group.Tabs, NewBounds(point))));
        var tabs = new ToolStripMenuItem("Dock as tab in");
        var split = new ToolStripMenuItem("Split beside");
        foreach (var node in layout.Nodes().Where(node => !node.IsSplit))
        {
            var caption = node.IsDocument ? "Documents" : string.Join(" / ", node.Tabs);
            if (!node.IsDocument && node.Id != groupId) tabs.DropDownItems.Add(Item(caption, value => value.Move([panel], node.Id, DockPlacement.Tabs)));
            if (node.Id == groupId && node.Tabs.Length == 1) continue;
            var target = new ToolStripMenuItem(caption);
            foreach (var placement in new[] { DockPlacement.Left, DockPlacement.Right, DockPlacement.Top, DockPlacement.Bottom })
                target.DropDownItems.Add(Item(placement.ToString(), value => value.Move([panel], node.Id, placement)));
            split.DropDownItems.Add(target);
        }
        tabs.Enabled = tabs.DropDownItems.Count > 0;
        menu.Items.Add(tabs);
        menu.Items.Add(split);
        var edges = new ToolStripMenuItem("Dock at workspace edge");
        var autoHide = new ToolStripMenuItem("Auto-hide on edge");
        foreach (var edge in Enum.GetValues<DockEdge>())
        {
            edges.DropDownItems.Add(Item(edge.ToString(), value => value.MoveToEdge([panel], edge)));
            autoHide.DropDownItems.Add(Item(edge.ToString(), value => value.Park(panel, edge, false)));
        }
        menu.Items.Add(edges);
        menu.Items.Add(autoHide);
        menu.Items.Add(Item("Hide tool", value => value.Park(panel, PreferredEdge(panel), true)));
        openMenus++;
        menu.Closed += (_, _) => { openMenus--; Queue(menu.Dispose); };
        menu.Show(point);
    }
}
