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
        Commit();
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
        else if (kind is not ("GtkBox" or "GtkGrid" or "GtkListBox" or "GtkFlowBox" or "GtkHeaderBar" or "AdwHeaderBar" or "AdwPreferencesGroup" or "AdwPreferencesPage" or "GtkOverlay" or "GtkFixed"))
            throw new InvalidOperationException($"No visual insertion adapter for {kind}. Use XML for this layout.");
        var wrapper = new XElement("child", node);
        if (kind == "GtkGrid")
        {
            var rowName = IsGtk3 ? "top-attach" : "row";
            var colName = IsGtk3 ? "left-attach" : "column";
            var row = children.Select(c => (IsGtk3 ? c.Element("packing") : c.Element("object")?.Element("layout"))?.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == rowName)?.Value)
                .Select(v => int.TryParse(v, out var number) ? number : -1).DefaultIfEmpty(-1).Max() + 1;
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

    public void SetLayout(XElement node, string name, string value)
    {
        var parent = ParentOf(node);
        if (parent == null || EffectiveType(parent) != "GtkGrid")
            throw new InvalidOperationException("Grid layout properties require a GtkGrid parent.");
        if (!int.TryParse(value, out var number) || number < 0 || (name is "row-span" or "column-span" or "width" or "height") && number < 1)
            throw new ArgumentException("Expected a valid nonnegative grid coordinate or positive span.");
        var host = IsGtk3 ? node.Parent! : node;
        var layoutName = IsGtk3 ? "packing" : "layout";
        var layout = host.Element(layoutName);
        if (layout == null)
        {
            layout = new XElement(layoutName);
            host.Add(layout);
        }
        var property = layout.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == name);
        if (property == null)
            layout.Add(new XElement("property", new XAttribute("name", name), value));
        else
            property.Value = value;
        Commit();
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
