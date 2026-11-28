using System.Xml.Linq;

namespace GnomeDesigner.Core;

public sealed partial class UiDocument
{
    private static XElement? AccessibleObject(XElement node) => node.Elements("child")
        .FirstOrDefault(c => (string?)c.Attribute("internal-child") == "accessible")?.Element("object");

    /// <summary>Reads explicit source metadata, not a computed accessible name.</summary>
    public string GetAccessibleText(XElement node, string field)
    {
        var (block, name) = AccessibleField(node, field);
        return block == null ? "" : Get(block, name) ?? "";
    }

    private (XElement? Block, string Name) AccessibleField(XElement node, string field)
    {
        if (field is not ("label" or "description")) throw new ArgumentException("Unsupported accessibility field.", nameof(field));
        return IsGtk3 ? (AccessibleObject(node), field == "label" ? "accessible-name" : "accessible-description") : (node.Element("accessibility"), field);
    }

    /// <summary>Updates literal accessible metadata without replacing relations, comments or translation attributes.</summary>
    public void SetAccessibleText(XElement node, string field, string value)
    {
        if (source.Text != snapshot || !Objects.Contains(node)) throw new InvalidOperationException("The selected source is stale.");
        var (block, name) = AccessibleField(node, field);
        if (block == null)
        {
            if (value.Length == 0) return;
            if (IsGtk3)
            {
                if (node.Elements("child").Any(c => (string?)c.Attribute("internal-child") == "accessible"))
                    throw new InvalidOperationException("Existing accessible internal child has an unsupported structure.");
                block = new XElement("object", new XAttribute("class", "AtkObject"));
                node.Add(new XElement("child", new XAttribute("internal-child", "accessible"), block));
            }
            else
            {
                block = new XElement("accessibility");
                node.Add(block);
            }
        }
        if (block.Elements("property").Count(p => (string?)p.Attribute("name") == name) > 1)
            throw new InvalidOperationException("Duplicate accessibility properties require manual source review.");
        SetValue(block, name, value.Length == 0 ? null : value);
        Commit();
    }
    /// <summary>Reads a single source labeling relation; complex relations remain source-only.</summary>
    public string GetLabelRelation(XElement node) => string.Join(", ", LabelRelations(node).Select(r => IsGtk3 ? (string?)r.Attribute("target") ?? "" : r.Value));

    private IEnumerable<XElement> LabelRelations(XElement node) => node.Elements("accessibility").Elements("relation")
        .Where(r => (string?)r.Attribute(IsGtk3 ? "type" : "name") == "labelled-by");

    public void SetLabelRelation(XElement node, string target)
    {
        if (source.Text != snapshot || !Objects.Contains(node)) throw new InvalidOperationException("The selected source is stale.");
        if (target.Length > 0 && Objects.Count(n => n != node && IdOf(n) == target && EffectiveType(n) == "GtkLabel") != 1)
            throw new ArgumentException("Choose an existing unique GtkLabel ID.");
        var relations = LabelRelations(node).ToArray();
        if (relations.Length > 1 || relations.Any(r => r.HasElements || r.Attributes().Any(a => a.Name.LocalName != (IsGtk3 ? "type" : "name") && (!IsGtk3 || a.Name.LocalName != "target"))))
            throw new InvalidOperationException("Complex labeling relations require manual source review.");
        if (target.Length == 0)
        {
            if (relations.Length == 0) return;
            relations[0].Remove();
        }
        else if (relations.Length == 1)
        {
            if (IsGtk3) relations[0].SetAttributeValue("target", target);
            else relations[0].Value = target;
        }
        else
        {
            var block = node.Element("accessibility");
            if (block == null) { block = new XElement("accessibility"); node.Add(block); }
            block.Add(IsGtk3 ? new XElement("relation", new XAttribute("type", "labelled-by"), new XAttribute("target", target)) : new XElement("relation", new XAttribute("name", "labelled-by"), target));
        }
        Commit();
    }
}
