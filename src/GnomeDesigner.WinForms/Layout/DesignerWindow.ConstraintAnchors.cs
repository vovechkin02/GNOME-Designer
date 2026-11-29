using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Use current native logical geometry, never inferred or stale positions.</summary>
    private void EditConstraintAnchors()
    {
        if (current == null || ui == null || ui.IsGtk3 || selection == null || ui.FindKey(selection) is not { } selected || ui.ConstraintManager(selected) is not { } manager || UiDocument.ParentOf(manager) is not { } host || frame == null || frameRevision != revision || rendering || galleryType != null) throw new InvalidOperationException("Render an existing GTK4 constraint host and select it or a direct child first.");
        var document = current; var before = document.Text; var model = ui; var version = revision;
        var snapshot = frame;
        var widgets = new List<(string Id, WidgetBounds Bounds)>();
        void Add(string id, XElement node)
        {
            var bounds = snapshot.Widgets.FirstOrDefault(w => w.Key == model.KeyOf(node));
            if (bounds != null && ConstraintAnchors.FromBounds(id, bounds).Length > 0) widgets.Add((id, bounds));
        }
        Add("super", host);
        foreach (var node in host.Elements("child").SelectMany(c => c.Elements("object")))
            if (node.Attribute("id") is { } id && id.Value.Length > 0 && id.Value != "super") Add(id.Value, node);
        if (widgets.Count < 2 || widgets[0].Id != "super" || widgets.Select(w => w.Id).Distinct().Count() != widgets.Count) throw new InvalidOperationException("The preview must contain the host and uniquely named, allocated direct children.");
        using var dialog = new ConstraintAnchorWindow(snapshot, widgets);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Rule is not { } rule) return;
        if (current != document || document.Text != before || ui != model || frameRevision != version || revision != version) throw new InvalidOperationException("Preview geometry or source changed; render again before applying.");
        document.EnsureUnchangedOnDisk();
        var existing = model.Constraints(manager).Where(e => (string?)e.Attribute("target") == rule.Target && (string?)e.Attribute("target-attribute") == rule.TargetAttribute && ((string?)e.Attribute("relation") ?? "eq") == "eq").ToArray();
        if (existing.Length > 1) throw new InvalidOperationException("Multiple equations already constrain this anchor. Use the constraint equation editor.");
        if (existing.Length == 1 && MessageBox.Show(this, "Replace the existing equality for this anchor?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        model.SetConstraint(manager, existing.SingleOrDefault(), rule);
    }
}
