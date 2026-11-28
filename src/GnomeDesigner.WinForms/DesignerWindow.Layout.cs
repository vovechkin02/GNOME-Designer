using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Resolve a drop against the source document, not a substituted native widget type.</summary>
    private void DropWidget(string type, string? key, int? position, Point native)
    {
        if (ui == null || galleryType != null || !canvas.LayoutEditingEnabled || frame == null || key == null) return;
        var model = ui;
        var currentFrame = frame;
        var target = model.FindKey(key);
        if (target == null) return;
        var container = target;
        var directParent = UiDocument.ParentOf(target);
        if ((ModifierKeys & Keys.Shift) == 0 && directParent != null && (ContainerLayout.IsSequence(ui.IsGtk3, UiDocument.EffectiveType(directParent)) || UiDocument.EffectiveType(directParent) == "GtkGrid" || ContainerLayout.IsFixed(ui.IsGtk3, UiDocument.EffectiveType(directParent))))
            container = directParent;
        while (!ContainerLayout.CanContain(ui.IsGtk3, UiDocument.EffectiveType(container)))
        {
            if (UiDocument.ParentOf(container) is not { } parent) return;
            container = parent;
        }
        var kind = UiDocument.EffectiveType(container);
        var bounds = currentFrame.Widgets.FirstOrDefault(w => w.Key == ui.KeyOf(container));
        ChildPlacement? placement = null;
        if (ContainerLayout.IsFixed(ui.IsGtk3, kind) && bounds != null)
            placement = new ChildPlacement(X: checked((int)Math.Round(native.X - bounds.X)), Y: checked((int)Math.Round(native.Y - bounds.Y)));
        else
        {
            var initial = kind == "GtkGrid" ? NativeGridPlacement.Suggest(model.GridChildren(container), currentFrame.Widgets, model.KeyOf(container), native.X, native.Y) : null;
            if (initial == null && kind == "GtkGrid" && target != container && UiDocument.ParentOf(target) == container)
                initial = model.GetGridPlacement(target) with { ColumnSpan = 1, RowSpan = 1 };
            if (!ChoosePlacement(container, out placement, initial)) return;
        }
        if (ContainerLayout.IsSequence(model.IsGtk3, kind) && target != container && UiDocument.ParentOf(target) == container)
        {
            var siblings = container.Elements("child").Select(c => c.Element("object")).OfType<XElement>().ToArray();
            var targetBounds = currentFrame.Widgets.FirstOrDefault(w => w.Key == model.KeyOf(target));
            if (targetBounds != null)
            {
                var horizontal = bounds?.Orientation == "horizontal";
                var after = horizontal ? native.X >= targetBounds.X + targetBounds.Width / 2 : native.Y >= targetBounds.Y + targetBounds.Height / 2;
                if (horizontal && rightToLeftPreview) after = !after;
                position = Array.IndexOf(siblings, target) + (after ? 1 : 0);
            }
        }
        multiSelection.Clear();
        selection = model.Add(type, container, position, placement);
        RefreshDocument();
    }

    private bool ChoosePlacement(XElement parent, out ChildPlacement? placement, GridPlacement? initial = null, string? excluded = null)
    {
        placement = null;
        if (ui == null) return false;
        var kind = UiDocument.EffectiveType(parent);
        if (kind == "GtkGrid")
        {
            using var dialog = new GridPlacementDialog(ui.GridChildren(parent), initial ?? ui.NextGridPlacement(parent), excluded);
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            placement = new ChildPlacement(Grid: dialog.Placement);
        }
        else if (ContainerLayout.Slots(ui.IsGtk3, kind) is { Length: > 0 } slots)
        {
            using var dialog = new Form { Text = "Container placement", Width = 380, Height = 160, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
            var choice = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            choice.Items.Add("Automatic");
            choice.Items.AddRange(slots.Cast<object>().ToArray());
            choice.SelectedIndex = 0;
            var accept = new Button { Text = "Insert", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
            dialog.Controls.Add(choice);
            dialog.Controls.Add(new Label { Text = "Choose a slot (occupied single slots are rejected).", Dock = DockStyle.Top, Height = 32 });
            dialog.Controls.Add(accept);
            dialog.AcceptButton = accept;
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            if (choice.SelectedIndex > 0) placement = new ChildPlacement(Slot: slots[choice.SelectedIndex - 1]);
        }
        return true;
    }

    private void EditGridCell()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node || UiDocument.ParentOf(node) is not { } parent || UiDocument.EffectiveType(parent) != "GtkGrid")
            throw new InvalidOperationException("Select a direct GtkGrid child first.");
        var model = ui;
        using var dialog = new GridPlacementDialog(model.GridChildren(parent), model.GetGridPlacement(node), selection);
        if (dialog.ShowDialog(this) == DialogResult.OK) model.PlaceGrid(node, dialog.Placement);
    }

    private void EditGridTrack()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        var model = ui;
        var parent = UiDocument.EffectiveType(node) == "GtkGrid" ? node : UiDocument.ParentOf(node);
        if (parent == null || UiDocument.EffectiveType(parent) != "GtkGrid") throw new InvalidOperationException("Select a grid or direct grid child.");
        using var dialog = new Form { Text = "Insert or remove grid track", Width = 430, Height = 240, StartPosition = FormStartPosition.CenterParent };
        var operation = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        operation.Items.AddRange(new object[] { "Insert column", "Insert row", "Remove column", "Remove row" });
        operation.SelectedIndex = 0;
        var index = new NumericUpDown { Dock = DockStyle.Top, Minimum = int.MinValue, Maximum = int.MaxValue };
        var accept = new Button { Text = "Apply", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(index);
        dialog.Controls.Add(new Label { Text = "Logical track index", Dock = DockStyle.Top, Height = 24 });
        dialog.Controls.Add(operation);
        dialog.Controls.Add(new Label { Text = "Insert shifts later cells and extends crossing spans. Remove shrinks spans but never deletes widgets.", Dock = DockStyle.Top, Height = 60, Padding = new Padding(4) });
        dialog.Controls.Add(accept);
        dialog.AcceptButton = accept;
        if (dialog.ShowDialog(this) == DialogResult.OK) model.ChangeGridTrack(parent, operation.SelectedIndex % 2 == 0, (int)index.Value, operation.SelectedIndex < 2);
    }

    private void MoveChildSlot()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node || UiDocument.ParentOf(node) is not { } parent || ui.ChildSlot(node) == null)
            throw new InvalidOperationException("Select a child in a supported named slot.");
        var model = ui;
        if (ChoosePlacement(parent, out var placement) && placement?.Slot is { } slot)
        {
            multiSelection.Clear();
            selection = model.ChangeChildSlot(node, slot);
            RefreshDocument();
        }
    }

    private bool CanMoveLayoutWidget(string key)
    {
        if (ui?.FindKey(key) is not { } node || UiDocument.ParentOf(node) is not { } parent) return false;
        return ui.TryFixedPosition(node, out _, out _) || UiDocument.EffectiveType(parent) == "GtkGrid" && node.Parent?.Name == "child";
    }

    private void MoveLayoutWidget(string key, int dx, int dy, Point end)
    {
        if (ui == null || galleryType != null || !canvas.LayoutEditingEnabled || ui.FindKey(key) is not { } node || UiDocument.ParentOf(node) is not { } parent) return;
        var model = ui;
        if (model.TryFixedPosition(node, out var x, out var y))
        {
            model.PlaceFixed(node, checked(x + dx), checked(y + dy));
            return;
        }
        if (UiDocument.EffectiveType(parent) != "GtkGrid") return;
        var initial = model.GetGridPlacement(node);
        // Keep the selected widget's span; use native track evidence only when both axes resolve.
        if (frame != null && NativeGridPlacement.Suggest(model.GridChildren(parent), frame.Widgets, model.KeyOf(parent), end.X, end.Y) is { } suggestion)
            initial = initial with { Column = suggestion.Column, Row = suggestion.Row };
        if (ChoosePlacement(parent, out var placement, initial, key) && placement?.Grid is { } grid) model.PlaceGrid(node, grid);
    }
}
