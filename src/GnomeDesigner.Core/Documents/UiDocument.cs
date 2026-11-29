using System.Xml;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Edits GTK Builder XML without discarding unknown elements or application bindings.</summary>
public sealed partial class UiDocument
{
    private readonly SourceDocument source;
    private readonly XDocument xml;
    private IReadOnlyList<XElement>? objectList;
    private Dictionary<XElement, int>? objectIndices;
    private readonly bool crlf;
    private string snapshot;
    private readonly bool fallbackGtk3;

    public UiDocument(SourceDocument source, bool? gtk3Fallback = null)
    {
        this.source = source;
        xml = Parse(source.Text);
        xml.Changed += (_, _) => { objectList = null; objectIndices = null; };
        snapshot = source.Text;
        fallbackGtk3 = gtk3Fallback ?? Path.GetExtension(source.Path).Equals(".glade", StringComparison.OrdinalIgnoreCase);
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

    public bool IsGtk3
    {
        get => UsesGtk3(xml, fallbackGtk3);
    }

    internal static bool UsesGtk3(XDocument document, bool fallback)
    {
        var requirement = document.Root!.Elements("requires").FirstOrDefault(r => (string?)r.Attribute("lib") is "gtk+" or "gtk");
        return requirement == null ? fallback : (string?)requirement.Attribute("lib") == "gtk+" || ((string?)requirement.Attribute("version"))?.StartsWith("3.", StringComparison.Ordinal) == true;
    }
    public IReadOnlyList<XElement> Objects
    {
        get
        {
            if (objectList == null)
            {
                var nodes = xml.Descendants().Where(IsObject).ToArray();
                objectIndices = new Dictionary<XElement, int>(nodes.Length);
                for (var index = 0; index < nodes.Length; index++)
                    objectIndices.Add(nodes[index], index);
                objectList = Array.AsReadOnly(nodes);
            }
            return objectList;
        }
    }
    public static bool IsObject(XElement node) => node.Name.LocalName is "object" or "template";
    public static string TypeOf(XElement node) => (string?)node.Attribute("class") ?? "Unknown";
    public static string IdOf(XElement node) => (string?)node.Attribute("id") ?? (node.Name.LocalName == "template" ? TypeOf(node) : "");
    public static string EffectiveType(XElement node) => (string?)node.Attribute("parent") ?? TypeOf(node);
    public static XElement? ParentOf(XElement node) => node.Ancestors().FirstOrDefault(IsObject);
    public string KeyOf(XElement node)
    {
        _ = Objects;
        return $"n{objectIndices!.GetValueOrDefault(node, -1)}";
    }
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

    public string Add(string type, XElement? parent, int? position = null, ChildPlacement? placement = null)
    {
        var id = type.Replace("Gtk", "").Replace("Adw", "").ToLowerInvariant();
        var stem = id;
        for (var i = 1; Objects.Any(o => IdOf(o) == id); i++)
            id = stem + i;
        var node = new XElement("object", new XAttribute("class", type), new XAttribute("id", id));
        if (type is "GtkButton" or "GtkLabel" or "GtkCheckButton" or "GtkToggleButton")
            node.Add(new XElement("property", new XAttribute("name", "label"), stem));
        Insert(node, parent, position, placement);
        Commit();
        return KeyOf(node);
    }

    private void Insert(XElement node, XElement? parent, int? position, ChildPlacement? placement = null)
    {
        if (parent == null)
        {
            if (placement != null) throw new InvalidOperationException("Root objects have no container placement.");
            node.Element("layout")?.Remove();
            xml.Root!.Add(node);
            return;
        }
        if (parent.Document != xml) throw new InvalidOperationException("The selected container no longer belongs to this document revision.");
        InsertChild(node, parent, position, placement);
    }

    public void Delete(XElement node)
    {
        if (node.Name.LocalName == "template")
            throw new InvalidOperationException("Cannot remove a template root.");
        var wrapper = node.Parent;
        if (ParentOf(node) is { } owner)
        {
            if (EffectiveType(owner) == "GtkNotebook" && ChildSlot(node) is not ("action-start" or "action-end"))
            {
                var pair = NotebookPair(node);
                foreach (var item in pair) item.Remove();
                Commit();
                return;
            }
            if (EffectiveType(owner) is "GtkStackPage" or "AdwViewStackPage" or "GtkAssistantPage" or "GtkNotebookPage")
                throw new InvalidOperationException("Select the page object to delete its content and page metadata together.");
        }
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
        if (EffectiveType(wrapper.Parent!) == "GtkNotebook")
        {
            MoveNotebookPage(node, direction);
            return;
        }
        if (wrapper.Attribute("internal-child") != null)
            throw new InvalidOperationException("Reorder special children using XML to preserve their metadata.");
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

    public string Reparent(XElement node, XElement parent, ChildPlacement? placement = null)
    {
        if (node == parent || parent.Ancestors().Contains(node) || node.Name.LocalName == "template")
            throw new InvalidOperationException("Cannot move a widget into itself or a descendant.");
        if (ParentOf(node) == parent)
        {
            if (placement?.Grid is { } grid) PlaceGrid(node, grid);
            else if (placement?.X is { } x && placement.Y is { } y) PlaceFixed(node, x, y);
            else if (placement?.Slot != null) return ChangeChildSlot(node, placement.Slot);
            return KeyOf(node);
        }
        EnsureMovable(node);
        var copy = new XElement(node);
        copy.Element("layout")?.Remove();
        // Insert before removal, so an unsupported destination cannot lose source content.
        Insert(copy, parent, null, placement);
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
        if (!string.Equals(source.Text, snapshot, StringComparison.Ordinal))
            throw new InvalidOperationException("The source changed since this layout was opened. Refresh the document and retry.");
        var preserved = XmlSourcePreservation.TryPatch(snapshot, xml, crlf);
        if (preserved != null)
        {
            snapshot = preserved;
            source.Change(preserved);
            return;
        }
        var text = xml.ToString(SaveOptions.DisableFormatting);
        if (xml.Declaration != null)
            text = xml.Declaration + "\n" + text;
        if (crlf)
            text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (source.Text.EndsWith('\n') && !text.EndsWith('\n'))
            text += crlf ? "\r\n" : "\n";
        snapshot = text;
        source.Change(text);
    }
}
