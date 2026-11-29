using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Prepares a geometry-only Boolean job and merges its result into the original SVG.</summary>
public sealed class SvgBoolean
{
    private readonly XElement[] operands;
    private readonly XDocument original;
    public string Input { get; }
    public string Operation { get; }

    public SvgBoolean(IReadOnlyList<XElement> selection, string operation)
    {
        if (operation is not ("union" or "difference" or "intersection" or "exclusion")) throw new ArgumentException("Unknown Boolean operation.");
        if (selection.Count != 2 || selection[0] == selection[1] || selection[0].Parent == null || selection[0].Parent != selection[1].Parent)
            throw new InvalidOperationException("Select two sibling shapes. The lower shape is the base.");
        var parent = selection[0].Parent!;
        operands = parent.Elements().Where(selection.Contains).ToArray();
        original = parent.Document!;
        Operation = operation;
        if (operands[0].ElementsAfterSelf().FirstOrDefault() != operands[1]) throw new InvalidOperationException("Boolean operands must be adjacent in layer order.");
        if (original.Root!.Descendants().Any(n => n.Name.LocalName is "style" or "script" or "animate" or "animateTransform" or "animateMotion" or "set") || original.Nodes().OfType<XProcessingInstruction>().Any())
            throw new InvalidOperationException("Boolean operations on documents with embedded stylesheets, scripts or animations are source-only.");
        var ns = (XNamespace)"http://www.w3.org/2000/svg";
        var input = new XElement(ns + "svg", new XAttribute("width", "1024"), new XAttribute("height", "1024"), new XAttribute("viewBox", "0 0 1024 1024"));
        foreach (var node in operands)
        {
            if (!SvgEditing.IsShape(node) || node.HasElements || node.AncestorsAndSelf().Any(n => n.Attributes().Any(a => a.Name.LocalName is "style" or "class" or "clip-path" or "mask" or "filter" or "marker" or "marker-start" or "marker-mid" or "marker-end")))
                throw new InvalidOperationException("Boolean operations require plain explicit geometry without CSS, clips, masks, filters or markers.");
            if (node.Attributes().Any(a => a.Value.Contains("url(", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Resource-backed operand paint is not supported by Boolean operations.");
            if ((string?)node.Attribute("id") is { } id && original.Root.DescendantsAndSelf().Where(n => n != node).Attributes().Any(a => References(a, id)))
                throw new InvalidOperationException("An operand ID may be referenced elsewhere. Remove the reference before combining.");
            _ = SvgEditing.Matrix(node).Inverse();
            var path = SvgEditing.Geometry(node);
            // Multiple closed subpaths are valid, but every subpath must be explicitly closed.
            if (path.Segments.Count == 0 || path.Segments[^1].Kind != 'Z' || path.Segments.Select((s, i) => (s, i)).Any(e => e.i > 0 && e.s.Kind == 'M' && path.Segments[e.i - 1].Kind != 'Z'))
                throw new InvalidOperationException("Boolean operations require closed paths or shapes.");
            var rule = node.AncestorsAndSelf().Select(n => (string?)n.Attribute("fill-rule")).FirstOrDefault(v => v != null) ?? "nonzero";
            if (rule is not ("evenodd" or "nonzero")) throw new FormatException("Unsupported fill rule.");
            input.Add(new XElement(ns + "path", new XAttribute("id", node == operands[0] ? "operand-a" : "operand-b"), new XAttribute("d", path.Serialize()), new XAttribute("fill-rule", rule), new XAttribute("transform", SvgMatrix.Parse((string?)node.Attribute("transform")).ToSvg())));
        }
        Input = input.ToString(SaveOptions.DisableFormatting);
    }

    private static bool References(XAttribute attribute, string id)
    {
        if (attribute.Name.LocalName is "href" or "src") return attribute.Value.Trim() == "#" + id;
        if (attribute.Name.LocalName is "aria-labelledby" or "aria-describedby") return Regex.Split(attribute.Value.Trim(), @"\s+").Contains(id);
        return Regex.IsMatch(attribute.Value, "url\\(\\s*['\"]?#" + Regex.Escape(id) + "['\"]?\\s*\\)");
    }

    /// <summary>Validates the native result before replacing the two operands. Empty results remove both.</summary>
    public XElement Apply(string result)
    {
        if (operands.Any(n => n.Document != original)) throw new InvalidOperationException("Boolean operands are stale.");
        var output = SvgDocument.Parse(result).Root!;
        if (output.Name.NamespaceName != "http://www.w3.org/2000/svg") throw new FormatException("Unexpected Boolean result namespace.");
        var paths = output.Elements(output.Name.Namespace + "path").ToArray();
        if (paths.Length > 1 || output.Elements().Any(n => n.Name.Namespace == output.Name.Namespace && n.Name.LocalName is not ("path" or "defs" or "metadata" or "title" or "desc")))
            throw new FormatException("Boolean backend returned unexpected geometry.");
        var parent = operands[0].Parent!;
        XElement? replacement = null;
        if (paths.Length == 1)
        {
            var data = (string?)paths[0].Attribute("d") ?? throw new FormatException("Boolean result has no path data.");
            var parsed = SvgPath.Parse(data);
            if (parsed.Segments.Count > 0)
            {
                var transform = SvgMatrix.Parse((string?)paths[0].Attribute("transform"));
                replacement = new XElement(operands[0]);
                SvgEditing.ConvertToPath(replacement);
                replacement.SetAttributeValue("d", parsed.Serialize());
                replacement.SetAttributeValue("transform", transform.ToSvg());
                var style = (string?)paths[0].Attribute("style") ?? "";
                var rule = (string?)paths[0].Attribute("fill-rule") ?? (style.Contains("fill-rule:evenodd", StringComparison.Ordinal) ? "evenodd" : "nonzero");
                if (rule is not ("evenodd" or "nonzero")) throw new FormatException("Unexpected result fill rule.");
                replacement.SetAttributeValue("fill-rule", rule);
            }
        }
        if (replacement != null) operands[0].AddBeforeSelf(replacement);
        foreach (var node in operands) node.Remove();
        return replacement ?? parent;
    }
}
