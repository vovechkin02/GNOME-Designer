using System.Xml;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Edits GTK Builder XML without discarding unknown elements or application bindings.</summary>
public sealed class UiDocument
{
    private readonly SourceDocument source;
    private XDocument xml;
    private readonly bool crlf;

    public UiDocument(SourceDocument source)
    {
        this.source = source;
        xml = Parse(source.Text);
        crlf = source.Text.Contains("\r\n", StringComparison.Ordinal);
    }

    public static XDocument Parse(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var result = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        if (result.Root?.Name.LocalName != "interface")
            throw new FormatException("Expected a GTK Builder <interface> root.");
        return result;
    }

    public bool IsGtk3 => xml.Root!.Elements("requires").Any(r => (string?)r.Attribute("lib") == "gtk+" || ((string?)r.Attribute("version"))?.StartsWith("3.") == true && (string?)r.Attribute("lib") == "gtk");
    public IReadOnlyList<XElement> Objects => xml.Descendants().Where(IsObject).ToArray();
    public static bool IsObject(XElement node) => node.Name.LocalName is "object" or "template";
    public static string TypeOf(XElement node) => (string?)node.Attribute("class") ?? "Unknown";
    public static string IdOf(XElement node) => (string?)node.Attribute("id") ?? (node.Name.LocalName == "template" ? TypeOf(node) : "");
    public static string EffectiveType(XElement node) => (string?)node.Attribute("parent") ?? TypeOf(node);
    public static XElement? ParentOf(XElement node) => node.Ancestors().FirstOrDefault(IsObject);
    public string KeyOf(XElement node) => $"n{Objects.ToList().IndexOf(node)}";
    public XElement? FindKey(string key) => key.StartsWith('n') && int.TryParse(key.AsSpan(1), out var index) && index >= 0 && index < Objects.Count ? Objects[index] : null;
    public static string? Get(XElement node, string name) => node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == name)?.Value;
    public static IEnumerable<string> Classes(XElement node) => node.Element("style")?.Elements("class").Select(c => (string?)c.Attribute("name") ?? "") ?? [];

    public void Set(XElement node, string name, string? value)
    {
        SetValue(node, name, value);
        Commit();
    }

    public void SetMany(IEnumerable<string> keys, string name, string? value)
    {
        var nodes = keys.Distinct().Select(key => FindKey(key) ?? throw new ArgumentException("Invalid widget key.")).ToArray();
        foreach (var node in nodes)
            if (node.Elements("property").Any(p => (string?)p.Attribute("name") == name && (p.HasElements || p.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal)))))
                throw new InvalidOperationException("A selected property is complex or bound.");
        foreach (var node in nodes) SetValue(node, name, value);
        Commit();
    }

    private static void SetValue(XElement node, string name, string? value)
    {
        var property = node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == name);
        if (property != null && (property.HasElements || property.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal))))
            throw new InvalidOperationException("Complex and bound properties are preserved, not overwritten.");
        if (value == null)
            property?.Remove();
        else if (property != null)
            property.Value = value;
        else
        {
            var newProperty = new XElement("property", new XAttribute("name", name), value);
            var before = node.Elements().FirstOrDefault(e => e.Name != "property");
            if (before == null)
                node.Add(newProperty);
            else
                before.AddBeforeSelf(newProperty);
        }
    }

    public void SetClasses(XElement node, string value)
    {
        var style = node.Element("style");
        if (style == null)
        {
            style = new XElement("style");
            node.Add(style);
        }
        style.Elements("class").Remove();
        foreach (var name in value.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Distinct())
            style.Add(new XElement("class", new XAttribute("name", name)));
        if (!style.HasElements && !style.HasAttributes)
            style.Remove();
        Commit();
    }

    public string Add(string type, XElement? parent, int? position = null)
    {
        var id = type.Replace("Gtk", "").Replace("Adw", "").ToLowerInvariant();
        var stem = id;
        for (var i = 1; Objects.Any(o => IdOf(o) == id); i++)
            id = stem + i;
        var node = new XElement("object", new XAttribute("class", type), new XAttribute("id", id));
        if (type is "GtkButton" or "GtkLabel" or "GtkCheckButton" or "GtkToggleButton")
            node.Add(new XElement("property", new XAttribute("name", "label"), stem));
        Insert(node, parent, position);
        Commit();
        return KeyOf(node);
    }

    private void Insert(XElement node, XElement? parent, int? position)
    {
        if (parent == null)
        {
            xml.Root!.Add(node);
            return;
        }
        var kind = EffectiveType(parent);
        var children = parent.Elements("child").ToArray();
        if (kind == "GtkPaned")
        {
            if (IsGtk3)
            {
                if (children.Length >= 2) throw new InvalidOperationException("GtkPaned has two children.");
                parent.Add(new XElement("child", node));
            }
            else
            {
                var names = new[] { "start-child", "end-child" };
                var available = names.FirstOrDefault(n => !parent.Elements("property").Any(p => (string?)p.Attribute("name") == n));
                if (available == null || children.Length > 0) throw new InvalidOperationException("GtkPaned has two slots; use XML for mixed child representations.");
                parent.Add(new XElement("property", new XAttribute("name", available), node));
            }
            return;
        }
        if (kind == "GtkCenterBox" && !IsGtk3)
        {
            var names = new[] { "start-widget", "center-widget", "end-widget" };
            var available = names.FirstOrDefault(n => !parent.Elements("property").Any(p => (string?)p.Attribute("name") == n));
            if (available == null || children.Length > 0) throw new InvalidOperationException("GtkCenterBox has three slots; use XML for mixed child representations.");
            parent.Add(new XElement("property", new XAttribute("name", available), node));
            return;
        }
        var contentProperty = kind switch { "AdwApplicationWindow" or "AdwWindow" or "AdwToolbarView" or "AdwBin" => "content", "AdwNavigationPage" => "child", _ => null };
        if (contentProperty != null)
        {
            if (parent.Elements("property").Any(p => (string?)p.Attribute("name") == contentProperty) || children.Length > 0)
                throw new InvalidOperationException("This container already has content. Select its content container.");
            parent.Add(new XElement("property", new XAttribute("name", contentProperty), node));
            return;
        }
        if (kind is "GtkWindow" or "GtkApplicationWindow" or "GtkScrolledWindow" or "GtkFrame" or "GtkButton" or "GtkRevealer" or "GtkViewport" or "GtkAspectFrame")
        {
            if (children.Length > 0 || parent.Elements("property").Any(p => (string?)p.Attribute("name") == "child"))
                throw new InvalidOperationException("This container already has a child.");
        }
        else if (kind is not ("GtkBox" or "GtkGrid" or "GtkListBox" or "GtkFlowBox" or "GtkHeaderBar" or "AdwHeaderBar" or "AdwPreferencesGroup" or "AdwPreferencesPage" or "GtkOverlay" or "GtkFixed" or "GtkStack"))
            throw new InvalidOperationException($"No visual insertion adapter for {kind}. Use XML for this layout.");
        var wrapper = new XElement("child", node);
        if (kind == "GtkGrid")
        {
            var rowName = IsGtk3 ? "top-attach" : "row";
            var colName = IsGtk3 ? "left-attach" : "column";
            var spanName = IsGtk3 ? "height" : "row-span";
            var row = children.Select(c => IsGtk3 ? c.Element("packing") : c.Element("object")?.Element("layout"))
                .Select(layout =>
                {
                    int Read(string name, int fallback) => int.TryParse((string?)layout?.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == name), out var number) ? number : fallback;
                    return checked(Read(rowName, 0) + Math.Max(1, Read(spanName, 1)));
                }).DefaultIfEmpty(0).Max();
            var layout = new XElement(IsGtk3 ? "packing" : "layout", new XElement("property", new XAttribute("name", colName), 0), new XElement("property", new XAttribute("name", rowName), row));
            if (IsGtk3)
                wrapper.Add(layout);
            else
            {
                node.Element("layout")?.Remove();
                node.Add(layout);
            }
        }
        if (kind == "GtkOverlay" && children.Length > 0)
            wrapper.SetAttributeValue("type", "overlay");
        if (position is >= 0 && position < children.Length)
            children[position.Value].AddBeforeSelf(wrapper);
        else
            parent.Add(wrapper);
    }

    public void Delete(XElement node)
    {
        if (node.Name.LocalName == "template")
            throw new InvalidOperationException("Cannot remove a template root.");
        var wrapper = node.Parent;
        if (wrapper?.Name.LocalName is "child" or "property")
            wrapper.Remove();
        else
            node.Remove();
        Commit();
    }

    public void Move(XElement node, int direction)
    {
        var wrapper = node.Parent;
        if (wrapper?.Name.LocalName != "child")
            return;
        var siblings = wrapper.Parent!.Elements("child").ToList();
        var index = siblings.IndexOf(wrapper) + direction;
        if (index < 0 || index >= siblings.Count)
            return;
        var target = siblings[index];
        wrapper.Remove();
        if (direction < 0)
            target.AddBeforeSelf(wrapper);
        else
            target.AddAfterSelf(wrapper);
        Commit();
    }

    public string Duplicate(XElement node) => Paste(new XElement(node), ParentOf(node));

    public string Paste(XElement copy, XElement? parent)
    {
        if (copy.Name.LocalName != "object")
            throw new InvalidOperationException("Clipboard must contain a GTK object, not a template.");
        copy = new XElement(copy);
        var used = Objects.Select(IdOf).ToHashSet();
        var renamed = new Dictionary<string, string>();
        foreach (var item in copy.DescendantsAndSelf().Where(IsObject))
        {
            var old = (string?)item.Attribute("id");
            if (old == null)
                continue;
            var i = 1;
            while (!used.Add(old + "_copy" + i))
                i++;
            var replacement = old + "_copy" + i;
            renamed[old] = replacement;
            item.SetAttributeValue("id", replacement);
        }
        foreach (var attr in copy.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName is "object" or "bind-source"))
            if (renamed.TryGetValue(attr.Value, out var replacement))
                attr.Value = replacement;
        foreach (var prop in copy.Descendants("property").Where(p => !p.HasElements))
            if (renamed.TryGetValue(prop.Value, out var replacement))
                prop.Value = replacement;
        Insert(copy, parent, null);
        Commit();
        return KeyOf(copy);
    }

    public IReadOnlyList<LayoutField> LayoutFields(XElement node)
    {
        var parent = ParentOf(node);
        if (parent == null || node.Parent?.Name != "child") return [];
        var type = EffectiveType(parent);
        if (type == "GtkOverlay" && (string?)node.Parent.Attribute("type") != "overlay") return [];
        return ContainerLayout.Fields(IsGtk3, type);
    }

    public string GetLayout(XElement node, LayoutField field)
    {
        var layout = IsGtk3 ? node.Parent?.Element("packing") : node.Element("layout");
        return layout?.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == field.Name)?.Value ?? field.Default;
    }

    public void SetLayout(XElement node, string name, string value)
    {
        var field = LayoutFields(node).FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException("Unsupported container child property.");
        ContainerLayout.Validate(field, value);
        var host = IsGtk3 ? node.Parent! : node;
        var layoutName = IsGtk3 ? "packing" : "layout";
        var layout = host.Element(layoutName);
        if (layout == null)
        {
            layout = new XElement(layoutName);
            host.Add(layout);
        }
        SetValue(layout, name, value);
        Commit();
    }

    /// <summary>Applies multiple visual properties as a single undoable operation.</summary>
    public void SetProperties(XElement node, IReadOnlyDictionary<string, string> values)
    {
        var copy = new XElement(node);
        foreach (var (name, value) in values)
            SetValue(copy, name, value);
        foreach (var (name, value) in values)
            SetValue(node, name, value);
        Commit();
    }

    /// <summary>Removes an ordinary GtkBox wrapper without losing its child widgets.</summary>
    public string Unwrap(XElement node)
    {
        var parent = ParentOf(node);
        var wrapper = node.Parent;
        if (EffectiveType(node) != "GtkBox" || parent == null || EffectiveType(parent) != "GtkBox" || wrapper?.Name != "child" || wrapper.HasAttributes || wrapper.Elements().Any(e => e != node) || wrapper.Nodes().OfType<XComment>().Any() || node.Nodes().OfType<XComment>().Any())
            throw new InvalidOperationException("Unwrap requires an ordinary GtkBox child of another GtkBox.");
        var children = node.Elements("child").ToArray();
        if (children.Length == 0 || children.Any(c => c.HasAttributes || c.Elements().Count() != 1 || c.Element("object") == null) || node.Elements().Any(e => e.Name != "child" && !(e.Name == "property" && (string?)e.Attribute("name") == "orientation" && !e.HasElements && e.Attributes().All(a => a.Name == "name"))))
            throw new InvalidOperationException("The box has special properties, signals or child packing; unwrapping could lose data.");
        var first = children[0].Element("object")!;
        foreach (var child in children)
        {
            child.Remove();
            wrapper.AddBeforeSelf(child);
        }
        wrapper.Remove();
        Commit();
        return KeyOf(first);
    }

    public string Reparent(XElement node, XElement parent)
    {
        if (node == parent || parent.Ancestors().Contains(node) || node.Name.LocalName == "template")
            throw new InvalidOperationException("Cannot move a widget into itself or a descendant.");
        if (ParentOf(node) == parent)
            return KeyOf(node);
        var copy = new XElement(node);
        copy.Element("layout")?.Remove();
        // Insert before removal, so an unsupported destination cannot lose source content.
        Insert(copy, parent, null);
        var wrapper = node.Parent;
        if (wrapper?.Name.LocalName is "child" or "property")
            wrapper.Remove();
        else
            node.Remove();
        Commit();
        return KeyOf(copy);
    }

    /// <summary>Wraps sibling widgets in a new box, preserving their object contents.</summary>
    public string Wrap(IEnumerable<string> keys, string orientation)
    {
        var nodes = keys.Distinct().Select(key => FindKey(key) ?? throw new ArgumentException("Invalid widget key.")).ToArray();
        if (nodes.Length == 0 || nodes.Any(n => n.Parent?.Name != "child")) throw new InvalidOperationException("Select child widgets.");
        var parent = ParentOf(nodes[0]);
        if (parent == null || EffectiveType(parent) != "GtkBox" || nodes.Any(n => ParentOf(n) != parent)) throw new InvalidOperationException("Wrapping requires siblings in a GtkBox.");
        var wrappers = parent.Elements("child").Where(c => nodes.Any(n => n.Parent == c)).ToArray();
        if (wrappers.Any(c => c.HasAttributes || c.Elements().Any(e => e.Name != "object"))) throw new InvalidOperationException("Special child packing must be edited in XML.");
        var positions = parent.Elements("child").Select((c, i) => (c, i)).Where(p => wrappers.Contains(p.c)).Select(p => p.i).ToArray();
        if (positions[^1] - positions[0] + 1 != positions.Length) throw new InvalidOperationException("Select consecutive siblings to preserve order.");
        var id = "group";
        for (var i = 1; Objects.Any(o => IdOf(o) == id); i++) id = "group" + i;
        var box = new XElement("object", new XAttribute("class", "GtkBox"), new XAttribute("id", id), new XElement("property", new XAttribute("name", "orientation"), orientation));
        wrappers[0].AddBeforeSelf(new XElement("child", box));
        foreach (var wrapper in wrappers) { wrapper.Remove(); box.Add(wrapper); }
        Commit();
        return KeyOf(box);
    }

    private void Commit()
    {
        var text = xml.ToString(SaveOptions.DisableFormatting);
        if (xml.Declaration != null)
            text = xml.Declaration + "\n" + text;
        if (crlf)
            text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (source.Text.EndsWith('\n') && !text.EndsWith('\n'))
            text += crlf ? "\r\n" : "\n";
        source.Change(text);
    }
}
