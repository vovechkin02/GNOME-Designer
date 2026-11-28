using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

public sealed partial class UiDocument
{
    private static readonly Regex Translation = new(@"^translate\(\s*(-?\d+)\s*,\s*(-?\d+)\s*\)$", RegexOptions.CultureInvariant);

    private XElement[] Children(XElement parent) => parent.Elements("child").Where(c => c.Attribute("internal-child") == null).Select(c => c.Element("object")).OfType<XElement>().ToArray();

    private static XElement Property(string name, object value) => new("property", new XAttribute("name", name), value);

    private static bool Occupied(XElement parent, string property, string? childType, bool untyped = false) =>
        parent.Elements("property").Any(p => (string?)p.Attribute("name") == property) ||
        parent.Elements("child").Any(c => c.Attribute("internal-child") == null && ((childType != null && (string?)c.Attribute("type") == childType) || (untyped && c.Attribute("type") == null)));

    private static void RequireFree(XElement parent, string property, string? childType, bool untyped = false)
    {
        if (Occupied(parent, property, childType, untyped)) throw new InvalidOperationException($"The {property} slot is already occupied.");
    }

    private static XElement TypedChild(string? slot, XElement node) => slot == null ? new XElement("child", node) : new XElement("child", new XAttribute("type", slot), node);

    private void InsertChild(XElement node, XElement parent, int? position, ChildPlacement? placement)
    {
        var kind = EffectiveType(parent);
        if (!ContainerLayout.CanContain(IsGtk3, kind)) throw new InvalidOperationException($"No visual insertion adapter for {kind}. Use XML for this layout.");
        var slot = placement?.Slot;
        if (slot != null && !ContainerLayout.Slots(IsGtk3, kind).Contains(slot)) throw new ArgumentException("Invalid container slot.");
        if (placement?.Grid != null && kind != "GtkGrid" || (placement?.X != null || placement?.Y != null) && !ContainerLayout.IsFixed(IsGtk3, kind)) throw new ArgumentException("Placement does not match the container.");
        if ((placement?.X == null) != (placement?.Y == null)) throw new ArgumentException("Both fixed coordinates are required.");
        var children = Children(parent);
        // Only the immediate layout belongs to the previous container; descendant metadata is retained.
        node.Element("layout")?.Remove();
        XElement wrapper;
        switch (kind)
        {
            case "GtkGrid":
                var grid = placement?.Grid ?? NextGridPlacement(parent);
                CheckGrid(parent, grid, null, placement?.Grid != null);
                wrapper = TypedChild(null, node);
                WriteGrid(node, wrapper, grid);
                break;
            case "GtkFixed":
            case "GtkLayout":
                wrapper = TypedChild(null, node);
                WriteFixed(node, wrapper, placement?.X ?? 0, placement?.Y ?? 0);
                break;
            case "GtkPaned" when IsGtk3:
                if (children.Length >= 2) throw new InvalidOperationException("GtkPaned has two children.");
                wrapper = TypedChild(null, node);
                break;
            case "GtkPaned":
            case "GtkCenterBox":
                var names = kind == "GtkPaned" ? new[] { "start", "end" } : new[] { "start", "center", "end" };
                string Name(string value) => value + (kind == "GtkPaned" ? "-child" : "-widget");
                if (parent.Elements("child").Any(c => c.Attribute("type") == null)) throw new InvalidOperationException("Untyped existing children require XML editing.");
                slot ??= names.FirstOrDefault(n => !Occupied(parent, Name(n), n));
                if (slot == null) throw new InvalidOperationException("No free container slot.");
                RequireFree(parent, Name(slot), slot);
                wrapper = Property(Name(slot), node);
                break;
            case "GtkWindow":
            case "GtkApplicationWindow":
                slot ??= "content";
                RequireFree(parent, slot == "titlebar" ? "titlebar" : "child", slot == "titlebar" ? "titlebar" : null, slot == "content");
                wrapper = TypedChild(slot == "titlebar" ? "titlebar" : null, node);
                break;
            case "GtkFrame":
            case "GtkExpander":
                slot ??= "content";
                if (slot == "label")
                {
                    RequireFree(parent, "label-widget", "label");
                    if (parent.Elements("property").Any(p => (string?)p.Attribute("name") == "label"))
                        throw new InvalidOperationException("Remove the existing text label before inserting a label widget.");
                    wrapper = IsGtk3 ? TypedChild("label", node) : Property("label-widget", node);
                }
                else
                {
                    RequireFree(parent, "child", null, true);
                    wrapper = IsGtk3 ? TypedChild(null, node) : Property("child", node);
                }
                break;
            case "GtkMenuButton":
                slot ??= "popover";
                if (slot == "popover")
                {
                    if (TypeOf(node) is not ("GtkPopover" or "GtkPopoverMenu")) throw new InvalidOperationException("The popover slot requires GtkPopover or GtkPopoverMenu.");
                    RequireFree(parent, "popover", "popover");
                    if (Occupied(parent, "menu-model", null)) throw new InvalidOperationException("Remove the existing menu model before adding a popover.");
                    wrapper = Property("popover", node);
                }
                else
                {
                    RequireFree(parent, "child", null, true);
                    if (Occupied(parent, "label", null) || Occupied(parent, "icon-name", null)) throw new InvalidOperationException("Remove the existing label or icon before adding custom content.");
                    wrapper = Property("child", node);
                }
                break;
            case "AdwFlap":
                slot ??= "content";
                RequireFree(parent, slot, slot, slot == "content");
                wrapper = Property(slot, node);
                break;
            case "GtkAssistant" when IsGtk3:
                wrapper = TypedChild(null, node);
                wrapper.Add(new XElement("packing", Property("title", TypeOf(node)), Property("page-type", "content")));
                break;
            case "GtkAssistant":
                wrapper = TypedChild(null, TypeOf(node) == "GtkAssistantPage" ? node : new XElement("object", new XAttribute("class", "GtkAssistantPage"), Property("title", TypeOf(node)), Property("child", node)));
                break;
            case "GtkOverlay":
                slot ??= Occupied(parent, "child", null, true) ? "overlay" : "content";
                if (slot == "content") RequireFree(parent, "child", null, true);
                wrapper = TypedChild(slot == "overlay" ? "overlay" : null, node);
                break;
            case "GtkHeaderBar":
            case "AdwHeaderBar":
            case "GtkActionBar":
                slot ??= "start";
                if (slot is "title" or "center")
                {
                    var property = slot == "title" ? (IsGtk3 ? "custom-title" : "title-widget") : "center-widget";
                    RequireFree(parent, property, slot);
                    // GTK3 HeaderBar exposes custom-title as a property; ActionBar center is a typed child.
                    wrapper = IsGtk3 && kind == "GtkHeaderBar" ? Property(property, node) : TypedChild(slot, node);
                }
                else if (IsGtk3)
                {
                    wrapper = TypedChild(null, node);
                    wrapper.Add(new XElement("packing", Property("pack-type", slot)));
                }
                else wrapper = TypedChild(slot, node);
                break;
            case "AdwToolbarView":
                slot ??= "content";
                if (slot == "content")
                {
                    RequireFree(parent, "content", "content", true);
                    wrapper = Property("content", node);
                }
                else wrapper = TypedChild(slot, node);
                break;
            case "AdwNavigationSplitView":
            case "AdwOverlaySplitView":
                slot ??= !Occupied(parent, "content", "content", true) ? "content" : "sidebar";
                if (kind == "AdwNavigationSplitView" && TypeOf(node) != "AdwNavigationPage") throw new InvalidOperationException("Navigation split slots require AdwNavigationPage.");
                RequireFree(parent, slot, slot, slot == "content");
                wrapper = Property(slot, node);
                break;
            case "GtkStack" when !IsGtk3:
            case "AdwViewStack":
                var pageType = kind == "GtkStack" ? "GtkStackPage" : "AdwViewStackPage";
                if (TypeOf(node) == pageType)
                {
                    var name = Get(node, "name");
                    if (name != null && parent.Descendants("property").Any(p => (string?)p.Attribute("name") == "name" && p.Value == name))
                        SetValue(node, "name", UniquePageName(parent));
                    wrapper = TypedChild(null, node);
                }
                else wrapper = TypedChild(null, new XElement("object", new XAttribute("class", pageType), Property("name", UniquePageName(parent)), Property("title", TypeOf(node)), Property("child", node)));
                break;
            case "GtkStack":
                wrapper = TypedChild(null, node);
                wrapper.Add(new XElement("packing", Property("name", UniquePageName(parent)), Property("title", TypeOf(node))));
                break;
            case "GtkNotebook":
                if (slot is "action-start" or "action-end")
                {
                    RequireFree(parent, slot, slot);
                    wrapper = TypedChild(slot, node);
                    break;
                }
                // Use standard Builder page syntax. Explicit tab label stays associated with its preceding page.
                wrapper = TypedChild(null, node);
                var label = TypedChild("tab", new XElement("object", new XAttribute("class", "GtkLabel"), Property("label", TypeOf(node))));
                parent.Add(wrapper, label);
                return;
            case "AdwNavigationView":
                if (TypeOf(node) != "AdwNavigationPage") throw new InvalidOperationException("Navigation views require AdwNavigationPage.");
                wrapper = TypedChild(null, node);
                break;
            case "AdwPreferencesPage":
                if (TypeOf(node) != "AdwPreferencesGroup") throw new InvalidOperationException("Preferences pages require AdwPreferencesGroup.");
                wrapper = TypedChild(null, node);
                break;
            case "AdwActionRow":
            case "AdwEntryRow":
            case "AdwExpanderRow":
                wrapper = TypedChild(kind == "AdwExpanderRow" && (slot == null || slot == "row") ? null : slot ?? "suffix", node);
                break;
            case "AdwApplicationWindow":
            case "AdwWindow":
                RequireFree(parent, "content", "content", true);
                wrapper = Property("content", node);
                break;
            case "AdwBreakpointBin":
                // Breakpoint objects are not the visual child; preserve existing breakpoints.
                if (parent.Elements("property").Any(p => (string?)p.Attribute("name") == "child") || parent.Elements("child").Any(c => c.Attribute("type") == null && c.Element("object") is { } item && TypeOf(item) != "AdwBreakpoint"))
                    throw new InvalidOperationException("The child slot is already occupied.");
                wrapper = Property("child", node);
                break;
            case "AdwNavigationPage":
            case "AdwBin":
            case "GtkAssistantPage":
            case "GtkStackPage":
            case "AdwViewStackPage":
            case "AdwClamp":
            case "AdwClampScrollable":
            case "AdwToastOverlay":
            case "AdwStatusPage":
            case "GtkTreeExpander":
                RequireFree(parent, "child", null, true);
                wrapper = Property("child", node);
                break;
            default:
                if (!ContainerLayout.IsSequence(IsGtk3, kind) && kind != "AdwPreferencesGroup") RequireFree(parent, "child", null, true);
                wrapper = TypedChild(null, node);
                break;
        }
        if (ContainerLayout.IsSequence(IsGtk3, kind) && position is >= 0 && position < children.Length)
            children[position.Value].Parent!.AddBeforeSelf(wrapper);
        else parent.Add(wrapper);
    }

    /// <summary>Identify the source slot of an ordinary supported child.</summary>
    public string? ChildSlot(XElement node)
    {
        var parent = ParentOf(node);
        var wrapper = node.Parent;
        if (parent == null || wrapper == null || wrapper.Attribute("internal-child") != null) return null;
        var kind = EffectiveType(parent);
        if (ContainerLayout.Slots(IsGtk3, kind).Length == 0) return null;
        if (wrapper.Name == "property")
        {
            var name = (string?)wrapper.Attribute("name");
            return name switch
            {
                "start-child" or "start-widget" => "start",
                "end-child" or "end-widget" => "end",
                "center-widget" => "center",
                "custom-title" or "title-widget" => "title",
                "label-widget" => "label",
                "child" => "content",
                "content" or "sidebar" or "titlebar" or "popover" or "flap" or "separator" => name,
                _ => null
            };
        }
        if (wrapper.Name != "child") return null;
        var typed = (string?)wrapper.Attribute("type");
        if (typed != null) return typed;
        return kind switch
        {
            "GtkHeaderBar" or "GtkActionBar" when IsGtk3 => ReadPackSlot(wrapper),
            "GtkHeaderBar" or "AdwHeaderBar" or "GtkActionBar" => "start",
            "AdwActionRow" or "AdwEntryRow" => "suffix",
            "AdwExpanderRow" => "row",
            "GtkNotebook" => "page",
            "GtkFrame" or "GtkExpander" or "GtkMenuButton" or "AdwFlap" or "GtkWindow" or "GtkApplicationWindow" or "GtkOverlay" or "AdwToolbarView" or "AdwNavigationSplitView" or "AdwOverlaySplitView" => "content",
            _ => null
        };
    }

    private static string? ReadPackSlot(XElement wrapper)
    {
        try { return ScalarLayout(wrapper.Element("packing"), "pack-type") ?? "start"; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Move an existing child between explicit named slots without replacing another child.</summary>
    public string ChangeChildSlot(XElement node, string slot)
    {
        var parent = ParentOf(node) ?? throw new InvalidOperationException("Select a container child.");
        var current = ChildSlot(node) ?? throw new InvalidOperationException("The current child slot is ambiguous; use XML.");
        if (!ContainerLayout.Slots(IsGtk3, EffectiveType(parent)).Contains(slot)) throw new ArgumentException("Invalid slot.");
        if (current == slot) return KeyOf(node);
        if (EffectiveType(parent) == "GtkNotebook")
        {
            if (current is not ("action-start" or "action-end") || slot is not ("action-start" or "action-end"))
                throw new InvalidOperationException("Notebook pages and action widgets cannot be converted into one another.");
            RequireFree(parent, slot, slot);
            if (node.Parent!.Attributes().Any(a => a.Name != "type") || node.Parent.Elements().Any(e => e != node))
                throw new InvalidOperationException("Special notebook action metadata requires XML editing.");
            if (source.Text != snapshot) throw new InvalidOperationException("Refresh the source before moving a notebook action.");
            node.Parent!.SetAttributeValue("type", slot);
            Commit();
            return KeyOf(node);
        }
        if (IsGtk3 && (EffectiveType(parent) is "GtkHeaderBar" or "GtkActionBar") && (current is "start" or "end") && (slot is "start" or "end"))
        {
            SetLayout(node, "pack-type", slot);
            return KeyOf(node);
        }
        EnsureMovable(node);
        var copy = new XElement(node);
        InsertChild(copy, parent, null, new ChildPlacement(Slot: slot));
        node.Parent!.Remove();
        Commit();
        return KeyOf(copy);
    }

    private string UniquePageName(XElement parent)
    {
        var used = parent.Descendants("property").Where(p => (string?)p.Attribute("name") == "name").Select(p => p.Value).ToHashSet();
        for (var i = 1; ; i++) if (!used.Contains("page-" + i)) return "page-" + i;
    }

    private void EnsureMovable(XElement node)
    {
        var parent = ParentOf(node);
        if (parent == null) return;
        if (EffectiveType(parent) == "GtkNotebook" || EffectiveType(parent) is "GtkStackPage" or "AdwViewStackPage" or "GtkAssistantPage" || node.Parent?.Attribute("internal-child") != null)
            throw new InvalidOperationException("Move this page or special child using XML to preserve its companion metadata.");
        var wrapper = node.Parent!;
        if (wrapper.Attributes().Any(a => a.Name != "type" && a.Name != "name") || wrapper.Elements().Any(e => e != node && e.Name != "packing") || wrapper.Nodes().OfType<XComment>().Any())
            throw new InvalidOperationException("This child has additional wrapper metadata; move it using XML.");
        var layout = LayoutHost(node);
        if (layout != null && (layout.HasAttributes || layout.DescendantNodes().OfType<XComment>().Any() || layout.Elements().Any(e => e.Name != "property" || e.HasElements || e.Attributes().Any(a => a.Name != "name"))))
            throw new InvalidOperationException("Special or bound layout metadata requires XML editing before reparenting.");
        if (ContainerLayout.IsFixed(IsGtk3, EffectiveType(parent)) && !TryFixedPosition(node, out _, out _))
            throw new InvalidOperationException("Complex fixed transforms require XML editing before reparenting.");
    }

    /// <summary>Returns the page and its immediately associated Builder tab label, if present.</summary>
    private static XElement[] NotebookPair(XElement node)
    {
        var wrapper = node.Parent;
        if (wrapper?.Name != "child" || wrapper.HasAttributes || wrapper.Element("object") != node)
            throw new InvalidOperationException("Select an ordinary notebook page, not a tab or special child.");
        var next = wrapper.ElementsAfterSelf("child").FirstOrDefault();
        if ((string?)next?.Attribute("type") != "tab") return [wrapper];
        if (next!.Attributes().Any(a => a.Name != "type") || next.Element("object") == null)
            throw new InvalidOperationException("The notebook tab has special metadata; use XML.");
        return [wrapper, next];
    }

    private void MoveNotebookPage(XElement node, int direction)
    {
        var pair = NotebookPair(node);
        var pages = Children(ParentOf(node)!).Where(n => n.Parent?.HasAttributes == false).ToArray();
        var index = Array.IndexOf(pages, node) + direction;
        if (index < 0 || index >= pages.Length) return;
        var target = NotebookPair(pages[index]);
        foreach (var item in pair) item.Remove();
        if (direction < 0) target[0].AddBeforeSelf(pair.Cast<object>().ToArray());
        else target[^1].AddAfterSelf(pair.Cast<object>().ToArray());
        Commit();
    }

    private XElement? LayoutHost(XElement node)
    {
        var host = IsGtk3 ? node.Parent : node;
        var name = IsGtk3 ? "packing" : "layout";
        var matches = host?.Elements(name).ToArray() ?? [];
        if (matches.Length > 1) throw new InvalidOperationException("Duplicate child layout wrappers require XML editing.");
        return matches.FirstOrDefault();
    }
    private static string? ScalarLayout(XElement? host, string name)
    {
        var matches = host?.Elements("property").Where(p => (string?)p.Attribute("name") == name).ToArray() ?? [];
        if (matches.Length > 1 || matches.Any(p => p.HasElements || p.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal))))
            throw new InvalidOperationException($"Complex or bound layout property {name} requires XML editing.");
        return matches.FirstOrDefault()?.Value;
    }

    private int ReadLayoutInt(XElement node, string name, int fallback)
    {
        var raw = ScalarLayout(LayoutHost(node), name);
        return raw == null ? fallback : int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException($"Invalid layout integer: {name}.");
    }

    private XElement LayoutFor(XElement node, XElement wrapper)
    {
        var host = IsGtk3 ? wrapper : node;
        var name = IsGtk3 ? "packing" : "layout";
        if (host.Element(name) is { } existing) return existing;
        var layout = new XElement(name);
        host.Add(layout);
        return layout;
    }

    public IReadOnlyList<LayoutField> LayoutFields(XElement node)
    {
        var parent = ParentOf(node);
        if (parent == null || node.Parent?.Name != "child" || node.Parent.Attribute("internal-child") != null) return [];
        var type = EffectiveType(parent);
        if (type == "GtkOverlay" && (string?)node.Parent.Attribute("type") != "overlay") return [];
        if ((type is "GtkNotebook" or "GtkAssistant") && node.Parent.Attribute("type") != null) return [];
        if ((type is "GtkHeaderBar" or "GtkActionBar") && node.Parent.Attribute("type") != null) return [];
        if (ContainerLayout.IsFixed(IsGtk3, type) && !TryFixedPosition(node, out _, out _)) return [];
        var fields = ContainerLayout.Fields(IsGtk3, type);
        try
        {
            if (type == "GtkGrid") _ = GetGridPlacement(node);
            var host = LayoutHost(node);
            return fields.Where(field => IsScalarLayout(host, field.Name)).ToArray();
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or OverflowException or ArgumentException) { return []; }
    }

    private static bool IsScalarLayout(XElement? host, string name)
    {
        try { _ = ScalarLayout(host, name); return true; }
        catch (InvalidOperationException) { return false; }
    }

    public string GetLayout(XElement node, LayoutField field)
    {
        if (ParentOf(node) is { } parent && ContainerLayout.IsFixed(IsGtk3, EffectiveType(parent)) && TryFixedPosition(node, out var x, out var y))
            return (field.Name == "x" ? x : y).ToString(CultureInfo.InvariantCulture);
        return ScalarLayout(LayoutHost(node), field.Name) ?? field.Default;
    }

    public void SetLayout(XElement node, string name, string value)
    {
        var field = LayoutFields(node).FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException("Unsupported container child property.");
        ContainerLayout.Validate(field, value);
        var kind = EffectiveType(ParentOf(node)!);
        if (ContainerLayout.IsFixed(IsGtk3, kind))
        {
            if (!TryFixedPosition(node, out var x, out var y)) throw new InvalidOperationException("Complex transforms require XML editing.");
            var coordinate = int.Parse(value, CultureInfo.InvariantCulture);
            PlaceFixed(node, name == "x" ? coordinate : x, name == "y" ? coordinate : y);
            return;
        }
        if (kind == "GtkGrid")
        {
            var grid = GetGridPlacement(node);
            var number = int.Parse(value, CultureInfo.InvariantCulture);
            grid = name switch { "column" or "left-attach" => grid with { Column = number }, "row" or "top-attach" => grid with { Row = number }, "width" or "column-span" => grid with { ColumnSpan = number }, _ => grid with { RowSpan = number } };
            PlaceGrid(node, grid, allowOverlap: true);
            return;
        }
        _ = ScalarLayout(LayoutHost(node), name);
        SetValue(LayoutFor(node, node.Parent!), name, value);
        Commit();
    }

    public GridPlacement GetGridPlacement(XElement node)
    {
        if (ParentOf(node) is not { } parent || EffectiveType(parent) != "GtkGrid" || node.Parent?.Name != "child") throw new ArgumentException("Expected a direct GtkGrid child.");
        var grid = new GridPlacement(ReadLayoutInt(node, IsGtk3 ? "left-attach" : "column", 0), ReadLayoutInt(node, IsGtk3 ? "top-attach" : "row", 0), ReadLayoutInt(node, IsGtk3 ? "width" : "column-span", 1), ReadLayoutInt(node, IsGtk3 ? "height" : "row-span", 1));
        grid.Validate();
        return grid;
    }

    public IReadOnlyList<(string Key, GridPlacement Cell)> GridChildren(XElement parent)
    {
        if (EffectiveType(parent) != "GtkGrid") throw new ArgumentException("Expected GtkGrid.");
        if (parent.Elements("child").Any(c => c.HasAttributes || c.Element("object") == null)) throw new InvalidOperationException("Special grid children require XML editing.");
        return Children(parent).Select(n => (KeyOf(n), GetGridPlacement(n))).ToArray();
    }

    public GridPlacement NextGridPlacement(XElement parent) => new(0, Math.Max(0, GridChildren(parent).Select(c => c.Cell.Bottom).DefaultIfEmpty(0).Max()));

    private void CheckGrid(XElement parent, GridPlacement grid, XElement? excluded, bool rejectOverlap)
    {
        grid.Validate();
        var existing = GridChildren(parent);
        if (rejectOverlap && existing.Any(c => c.Key != (excluded == null ? null : KeyOf(excluded)) && c.Cell.Intersects(grid)))
            throw new InvalidOperationException("The requested cell overlaps another grid child.");
    }

    private void WriteGrid(XElement node, XElement wrapper, GridPlacement grid)
    {
        var layout = LayoutFor(node, wrapper);
        var names = IsGtk3 ? new[] { "left-attach", "top-attach", "width", "height" } : new[] { "column", "row", "column-span", "row-span" };
        var values = new[] { grid.Column, grid.Row, grid.ColumnSpan, grid.RowSpan };
        for (var i = 0; i < names.Length; i++) SetValue(layout, names[i], values[i].ToString(CultureInfo.InvariantCulture));
    }

    public void PlaceGrid(XElement node, GridPlacement grid, bool allowOverlap = false)
    {
        _ = GetGridPlacement(node);
        CheckGrid(ParentOf(node)!, grid, node, !allowOverlap);
        WriteGrid(node, node.Parent!, grid);
        Commit();
    }

    public void ChangeGridTrack(XElement parent, bool column, int index, bool insert)
    {
        var changes = GridChildren(parent).Select(c => (Node: FindKey(c.Key)!, Cell: insert ? c.Cell.InsertTrack(column, index) : c.Cell.RemoveTrack(column, index))).ToArray();
        foreach (var change in changes) change.Cell.Validate();
        foreach (var change in changes) WriteGrid(change.Node, change.Node.Parent!, change.Cell);
        if (changes.Length > 0) Commit();
    }

    public bool TryFixedPosition(XElement node, out int x, out int y)
    {
        x = y = 0;
        if (ParentOf(node) is not { } parent || !ContainerLayout.IsFixed(IsGtk3, EffectiveType(parent)) || node.Parent?.Name != "child" || node.Parent.Attribute("internal-child") != null) return false;
        try
        {
            if (IsGtk3) { x = ReadLayoutInt(node, "x", 0); y = ReadLayoutInt(node, "y", 0); return true; }
            var transform = ScalarLayout(LayoutHost(node), "transform");
            if (transform == null || transform.Trim() == "none") return true;
            var match = Translation.Match(transform.Trim());
            return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out x) && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException) { return false; }
    }

    private void WriteFixed(XElement node, XElement wrapper, int x, int y)
    {
        var layout = LayoutFor(node, wrapper);
        if (IsGtk3)
        {
            SetValue(layout, "x", x.ToString(CultureInfo.InvariantCulture));
            SetValue(layout, "y", y.ToString(CultureInfo.InvariantCulture));
        }
        else SetValue(layout, "transform", FormattableString.Invariant($"translate({x}, {y})"));
    }

    public void PlaceFixed(XElement node, int x, int y)
    {
        if (!TryFixedPosition(node, out _, out _)) throw new InvalidOperationException("Only plain integer translations can be edited visually; existing transforms are preserved.");
        WriteFixed(node, node.Parent!, x, y);
        Commit();
    }
}
