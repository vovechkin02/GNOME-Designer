using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private void FillToolbox()
    {
        var types = (catalog.Count > 0 ? catalog.Keys.AsEnumerable() : fallback.AsEnumerable()).Concat(adapters.Keys).Distinct().Order().ToArray();
        toolbox.Items.Clear();
        toolbox.Items.AddRange(types.Where(t => t.Contains(search.Text, StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray());
    }
    private void SelectWidget(string? key)
    {
        if (key == null || ui?.FindKey(key) == null) return;
        if (galleryType != null) { galleryType = null; galleryMatrix = false; ScheduleRender(); }
        var previousRoot = RootKey(selection);
        selection = key;
        multiSelection.Clear(); multiSelection.Add(key); canvas.SelectedKeys = multiSelection.ToArray();
        if (RootKey(selection) != previousRoot || popupDocument == current && popupKey != selection) { popupDocument = null; popupKey = null; ScheduleRender(); }
        synchronizing = true;
        try { foreach (var node in AllNodes(outline.Nodes)) if ((string?)node.Tag == key) { outline.SelectedNode = node; break; } ShowWidget(); }
        finally { synchronizing = false; }
    }
    private string? RootKey(string? key)
    {
        if (key == null || ui?.FindKey(key) is not { } node) return null;
        return ui.KeyOf(node.Ancestors().Where(UiDocument.IsObject).LastOrDefault() ?? node);
    }
    private static IEnumerable<TreeNode> AllNodes(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes) { yield return node; foreach (var child in AllNodes(node.Nodes)) yield return child; }
    }
    private void ShowWidget()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        canvas.SelectedKey = selection; canvas.SelectedKeys = multiSelection.ToArray(); canvas.Invalidate();
        if (multiSelection.Count > 1) { ShowBatchProperties(); return; }
        var model = new PropertyModel();
        model.Add("ID", "Identity", "Builder ID — use Edit > Rename widget ID for reviewed XML-local refactoring", () => UiDocument.IdOf(node));
        model.Add("Class", "Identity", "GTK type", () => UiDocument.TypeOf(node));
        model.Add("CSS classes", "Styles", "Space-separated style classes", () => string.Join(" ", UiDocument.Classes(node)), value => ui.SetClasses(node, value));
        var listed = new HashSet<string>();
        var kind = UiDocument.EffectiveType(node);
        var widgetDocument = current!; var widgetSnapshot = widgetDocument.Text; var widgetModel = ui;
        AddAccessibilityProperties(model, node, kind);
        if (catalog.TryGetValue(catalog.ContainsKey(kind) ? kind : adapters.GetValueOrDefault(kind, kind), out var metadata))
            foreach (var p in metadata.Properties)
            {
                var scalar = p.Type is "gboolean" or "gchararray" or "gint" or "guint" or "gdouble" or "gfloat" or "glong" or "gulong" or "gint64" or "guint64" || p.Choices.Length > 0;
                var references = scalar ? Array.Empty<string>() : ui.Objects.Where(o => IsAssignable(UiDocument.EffectiveType(o), p.Type) && UiDocument.IdOf(o).Length > 0 && o != node).Select(UiDocument.IdOf).ToArray();
                if (p.Name is "action-name" or "action-target" or "application" or "css-classes" or "session") continue;
                listed.Add(p.Name);
                var choices = p.Type == "gboolean" ? new[] { "true", "false" } : scalar ? p.Choices : references;
                var existing = node.Elements("property").FirstOrDefault(prop => (string?)prop.Attribute("name") == p.Name);
                var editable = (p.Writable || p.ConstructOnly) && (scalar || references.Length > 0) && (existing == null || !existing.HasElements && !existing.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")));
                model.Add(p.Name, Category(p.Name), p.Description + (p.Minimum.Length > 0 ? $" Range: {p.Minimum} to {p.Maximum}." : "") + (p.ConstructOnly ? " Construct-only." : "") + (p.Deprecated ? " Deprecated native property." : ""), () => UiDocument.Get(node, p.Name) ?? p.Default, editable ? value =>
                {
                    if (current != widgetDocument || widgetDocument.Text != widgetSnapshot) throw new InvalidOperationException("Widget source changed during editing.");
                    VisualPropertyValue.Validate(p, value); widgetDocument.EnsureUnchangedOnDisk(); widgetModel.Set(node, p.Name, value);
                } : null, choices, p.Default, p, editable ? AssetPropertyEditor(p) : null);
            }
        foreach (var prop in node.Elements("property"))
        {
            var name = (string?)prop.Attribute("name") ?? "";
            if (!listed.Add(name) || name == "") continue;
            var editable = !prop.HasElements && !prop.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")) && name is not ("action-name" or "application" or "action-target" or "session");
            model.Add(name, Category(name), "Existing XML property", () => prop.Value, editable ? value => ui.Set(node, name, value) : null);
        }
        var pageFields = ContainerLayout.PageFields(kind);
        foreach (var field in pageFields)
            if (listed.Add(field.Name))
            {
                var property = node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == field.Name);
                var editable = property == null || !property.HasElements && !property.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal));
                model.Add(field.Name, "Page metadata", "Page presentation property", () => UiDocument.Get(node, field.Name) ?? field.Default, editable ? value => { ContainerLayout.Validate(field, value); ui.Set(node, field.Name, value); } : null, field.Choices, field.Default);
            }
        foreach (var name in pageFields.Count == 0 && kind != "GtkNotebookPage" ? new[] { "width-request", "height-request", "margin-start", "margin-end", "margin-top", "margin-bottom", "halign", "valign", "hexpand", "vexpand", "visible", "sensitive" } : Array.Empty<string>())
            if (listed.Add(name)) model.Add(name, Category(name), "Common widget property; verify against the target toolkit", () => UiDocument.Get(node, name) ?? "", value => ui.Set(node, name, value), name is "halign" or "valign" ? ["fill", "start", "end", "center", "baseline"] : name is "visible" or "sensitive" or "hexpand" or "vexpand" ? ["true", "false"] : null);
        if (ui.ChildSlot(node) is { } childSlot) model.Add("Slot", "Container layout", "Current source slot; change using the Layout menu", () => childSlot);
        foreach (var field in ui.LayoutFields(node))
            model.Add("Child " + field.Name, "Container layout", "Container-specific child property", () => ui.GetLayout(node, field), value => ui.SetLayout(node, field.Name, value), field.Choices, field.Default);
        if (frameRevision == revision && frame?.Widgets.FirstOrDefault(w => w.Key == selection) is { } geometry)
        {
            if (geometry.LayoutEvidence is { } layoutEvidence)
            {
                model.Add("Layout manager", "Native child layout", "Actual GTK4 layout manager type", () => layoutEvidence.ManagerType);
                model.Add("Layout child type", "Native child layout", "Actual GTK4 layout-child type", () => layoutEvidence.ChildType);
                var document = ui;
                var evidenceRevision = revision;
                foreach (var field in document.NativeLayoutFields(node, layoutEvidence))
                    model.Add("Native child " + field.Name, "Native child layout", field.Description + " (observed: " + field.Observed + ")", () => document.GetNativeLayout(node, field), field.Editable ? value =>
                    {
                        if (ui != document || frameRevision != evidenceRevision || revision != evidenceRevision) throw new InvalidOperationException("Refresh the native layout evidence before editing.");
                        document.SetNativeLayout(node, layoutEvidence, field.Name, value);
                    } : null, field.Type == "gboolean" ? ["true", "false"] : field.Choices, field.Default);
            }
            if (!string.IsNullOrEmpty(geometry.NativeOrigin)) model.Add("Native origin", "Computed", "Registered native GType provider", () => geometry.NativeOrigin);
            foreach (var pair in geometry.NativeValues ?? new Dictionary<string, string>()) model.Add("Native " + pair.Key, "Computed", "Observed native visual property", () => pair.Value);
            model.Add("Allocated width", "Computed", "Native allocated size", () => geometry.Width.ToString("0.##"));
            model.Add("Allocated height", "Computed", "Native allocated size", () => geometry.Height.ToString("0.##"));
            model.Add("Runtime CSS classes", "Computed", "Classes reported by GTK", () => string.Join(" ", geometry.Classes));
            model.Add("Foreground", "Computed", "Native style context foreground", () => geometry.Foreground);
            model.Add("Font", "Computed", "Native Pango font description", () => geometry.Font);
            model.Add("State", "Computed", "Native widget state flags", () => geometry.State);
            if (geometry.Accessibility is { } accessible)
            {
                model.Add("Runtime role", "Accessibility (preview)", "Native GTK/ATK role", () => accessible.Role);
                model.Add("Name / hint", "Accessibility (preview)", accessible.NameOrigin, () => accessible.Name);
                model.Add("Description / hint", "Accessibility (preview)", accessible.NameOrigin, () => accessible.Description);
                model.Add("Labeling relations", "Accessibility (preview)", "Native ATK or source labeling relations", () => string.Join(", ", accessible.Relations ?? []));
                model.Add("Focusable", "Accessibility (preview)", "Native direct focus eligibility", () => accessible.Focusable.ToString());
                model.Add("Focused", "Accessibility (preview)", "Native focus, including internal target mapping", () => (geometry.Key == frame.Quality?.FocusKey).ToString());
            }
            foreach (var entry in geometry.ComputedStyle ?? new Dictionary<string, string>())
                model.Add("CSS " + entry.Key, "Computed", "Native GtkStyleContext value", () => entry.Value);
        }
        properties.SelectedObject = model;
    }
    private static string Category(string name) => name.StartsWith("margin") || name.Contains("spacing") || name.Contains("align") || name.Contains("expand") || name.Contains("width") || name.Contains("height") || name == "orientation" ? "Layout" : name.Contains("accessible") || name.Contains("tooltip") ? "Accessibility" : "Appearance";
    private void Insert(string type, string? key, int? position = null)
    {
        if (ui == null) { PreviewControl(); return; }
        var model = ui;
        var parent = key == null ? null : model.FindKey(key);
        while (parent != null && (!ContainerLayout.CanContain(model.IsGtk3, UiDocument.EffectiveType(parent)) || UiDocument.EffectiveType(parent) == "GtkButton" && UiDocument.Get(parent, "label") != null)) parent = UiDocument.ParentOf(parent);
        ChildPlacement? placement = null;
        if (parent != null && !ChoosePlacement(parent, out placement)) return;
        multiSelection.Clear(); selection = model.Add(type, parent, position, placement);
        RefreshDocument();
    }
    private void Duplicate() { if (ui != null && selection != null && ui.FindKey(selection) is { } node) { multiSelection.Clear(); selection = ui.Duplicate(node); RefreshDocument(); } }
    private void Delete() { if (ui != null && selection != null && ui.FindKey(selection) is { } node && MessageBox.Show(this, "Remove selected widget and its children? Existing code references are not updated.", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { ui.Delete(node); multiSelection.Clear(); selection = null; RefreshDocument(); } }
    private void Move(int direction) { if (ui != null && selection != null && ui.FindKey(selection) is { } node) { multiSelection.Clear(); ui.Move(node, direction); selection = ui.KeyOf(node); RefreshDocument(); } }
    private void CopyWidget() { if (ui != null && selection != null && ui.FindKey(selection) is { } node) Clipboard.SetText(node.ToString()); }
    private void PasteWidget()
    {
        if (ui == null) return;
        var text = Clipboard.GetText();
        if (text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) throw new FormatException("DTD is not allowed.");
        var element = XElement.Parse(text, LoadOptions.PreserveWhitespace);
        multiSelection.Clear(); selection = ui.Paste(element, selection == null ? null : ui.FindKey(selection));
        RefreshDocument();
    }
    private void ReparentWidget()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        var model = ui;
        var candidates = model.Objects.Where(n => n != node && !n.Ancestors().Contains(node) && ContainerLayout.CanContain(model.IsGtk3, UiDocument.EffectiveType(n))).ToArray();
        using var dialog = new Form { Text = "Move widget to container", Width = 540, Height = 430, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(candidates.Select(n => (object)(UiDocument.TypeOf(n) + " · " + UiDocument.IdOf(n))).ToArray());
        var button = new Button { Text = "Move", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(list); dialog.Controls.Add(button); dialog.AcceptButton = button;
        if (dialog.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
        {
            var target = candidates[list.SelectedIndex];
            if (!ChoosePlacement(target, out var placement, UiDocument.ParentOf(node) == target && UiDocument.EffectiveType(target) == "GtkGrid" ? model.GetGridPlacement(node) : null, UiDocument.ParentOf(node) == target ? model.KeyOf(node) : null)) return;
            multiSelection.Clear(); selection = model.Reparent(node, target, placement);
            RefreshDocument();
        }
    }
}
