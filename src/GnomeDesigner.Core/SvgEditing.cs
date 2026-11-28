using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Semantic SVG editing operations. A user gesture commits one source revision.</summary>
public static class SvgEditing
{
    public static bool IsShape(XElement node) => node.Name.LocalName is "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon";
    public static IEnumerable<XElement> Shapes(XElement root)
    {
        foreach (var child in root.Elements().Where(n => n.Name.Namespace == root.Name.Namespace))
        {
            if (IsShape(child)) yield return child;
            else if (child.Name.LocalName == "g") foreach (var shape in Shapes(child)) yield return shape;
        }
    }
    public static SvgMatrix Matrix(XElement node, bool includeSelf = true)
    {
        var chain = (includeSelf ? node.AncestorsAndSelf() : node.Ancestors()).Reverse();
        var result = SvgMatrix.Identity;
        foreach (var item in chain)
        {
            if (item.Parent != null && item.Name.LocalName is not ("g" or "path" or "rect" or "ellipse" or "circle" or "line" or "polyline" or "polygon"))
                throw new FormatException("Nested viewports and non-group containers are not directly editable.");
            // Inline CSS transforms require a CSS cascade; do not pretend to resolve them.
            if (((string?)item.Attribute("style"))?.Contains("transform", StringComparison.OrdinalIgnoreCase) == true)
                throw new FormatException("Inline CSS transforms are not directly editable.");
            result = result.Multiply(SvgMatrix.Parse((string?)item.Attribute("transform")));
        }
        return result;
    }
    public static SvgPath Geometry(XElement node)
    {
        double V(string name, double fallback = 0) => SvgNumbers.Length((string?)node.Attribute(name), fallback);
        if (node.Name.LocalName == "path") return SvgPath.Parse((string?)node.Attribute("d") ?? "");
        var path = new SvgPath();
        void M(double x, double y) => path.Segments.Add(new('M', new(x, y)));
        void L(double x, double y) => path.Segments.Add(new('L', new(x, y)));
        void A(double x, double y, double rx, double ry) => path.Segments.Add(new('A', new(x, y), RadiusX: rx, RadiusY: ry, Sweep: true));
        void Z() => path.Segments.Add(new('Z', path.Segments[0].End));
        switch (node.Name.LocalName)
        {
            case "rect":
                var x = V("x"); var y = V("y"); var w = V("width"); var h = V("height");
                if (w <= 0 || h <= 0) break;
                var rx = Math.Clamp(V("rx", V("ry")), 0, w / 2); var ry = Math.Clamp(V("ry", V("rx")), 0, h / 2);
                if (rx == 0 || ry == 0) { M(x, y); L(x + w, y); L(x + w, y + h); L(x, y + h); Z(); }
                else { M(x + rx, y); L(x + w - rx, y); A(x + w, y + ry, rx, ry); L(x + w, y + h - ry); A(x + w - rx, y + h, rx, ry); L(x + rx, y + h); A(x, y + h - ry, rx, ry); L(x, y + ry); A(x + rx, y, rx, ry); Z(); }
                break;
            case "circle": case "ellipse":
                var cx = V("cx"); var cy = V("cy");
                var a = node.Name.LocalName == "circle" ? V("r") : V("rx"); var b = node.Name.LocalName == "circle" ? a : V("ry");
                if (a <= 0 || b <= 0) break;
                M(cx + a, cy); A(cx - a, cy, a, b); A(cx + a, cy, a, b); Z(); break;
            case "line": M(V("x1"), V("y1")); L(V("x2"), V("y2")); break;
            case "polygon": case "polyline":
                var points = SvgNumbers.List((string?)node.Attribute("points") ?? "");
                if (points.Length % 2 != 0) throw new FormatException("Points require coordinate pairs.");
                for (var i = 0; i < points.Length; i += 2) { if (i == 0) M(points[i], points[i + 1]); else L(points[i], points[i + 1]); }
                if (node.Name.LocalName == "polygon" && points.Length > 0) Z(); break;
            default: throw new FormatException("Element geometry is not supported.");
        }
        return path;
    }
    public static XElement Create(XElement parent, string tool, SvgPoint a, SvgPoint b)
    {
        var ns = parent.Name.Namespace;
        var left = Math.Min(a.X, b.X); var top = Math.Min(a.Y, b.Y);
        var w = Math.Abs(a.X - b.X); var h = Math.Abs(a.Y - b.Y);
        XAttribute N(string name, double value) => new(name, SvgNumbers.Format(value));
        var result = tool switch
        {
            "Rectangle" => new XElement(ns + "rect", N("x", left), N("y", top), N("width", w), N("height", h)),
            "Ellipse" => new XElement(ns + "ellipse", N("cx", left + w / 2), N("cy", top + h / 2), N("rx", w / 2), N("ry", h / 2)),
            "Circle" => new XElement(ns + "circle", N("cx", a.X), N("cy", a.Y), N("r", Math.Sqrt(w * w + h * h))),
            "Line" => new XElement(ns + "line", N("x1", a.X), N("y1", a.Y), N("x2", b.X), N("y2", b.Y)),
            "Cubic" => new XElement(ns + "path", new XAttribute("d", $"M {SvgNumbers.Format(a.X)} {SvgNumbers.Format(a.Y)} C {SvgNumbers.Format(a.X)} {SvgNumbers.Format(b.Y)} {SvgNumbers.Format(b.X)} {SvgNumbers.Format(a.Y)} {SvgNumbers.Format(b.X)} {SvgNumbers.Format(b.Y)}")),
            "Quadratic" => new XElement(ns + "path", new XAttribute("d", $"M {SvgNumbers.Format(a.X)} {SvgNumbers.Format(a.Y)} Q {SvgNumbers.Format(a.X)} {SvgNumbers.Format(b.Y)} {SvgNumbers.Format(b.X)} {SvgNumbers.Format(b.Y)}")),
            "Arc" => new XElement(ns + "path", new XAttribute("d", $"M {SvgNumbers.Format(a.X)} {SvgNumbers.Format(a.Y)} A {SvgNumbers.Format(Math.Max(w / 2, 1))} {SvgNumbers.Format(Math.Max(h / 2, 1))} 0 0 1 {SvgNumbers.Format(b.X)} {SvgNumbers.Format(b.Y)}")),
            _ => throw new ArgumentException("Unknown drawing tool.")
        };
        result.SetAttributeValue("fill", tool is "Rectangle" or "Ellipse" or "Circle" ? "#6366f1" : "none");
        result.SetAttributeValue("stroke", "#6366f1");
        result.SetAttributeValue("stroke-width", "1");
        return result;
    }
    public static XElement CreatePoints(XElement parent, string tool, IReadOnlyList<SvgPoint> points)
    {
        if (points.Count < (tool == "Polygon" ? 3 : 2)) throw new InvalidOperationException("Not enough points.");
        var element = new XElement(parent.Name.Namespace + (tool == "Path" ? "path" : tool.ToLowerInvariant()),
            new XAttribute("fill", tool == "Polygon" ? "#6366f1" : "none"), new XAttribute("stroke", "#6366f1"), new XAttribute("stroke-width", "1"));
        string P(SvgPoint p) => $"{SvgNumbers.Format(p.X)} {SvgNumbers.Format(p.Y)}";
        if (tool == "Path") element.SetAttributeValue("d", "M " + P(points[0]) + " " + string.Join(" ", points.Skip(1).Select(p => "L " + P(p))));
        else element.SetAttributeValue("points", string.Join(" ", points.Select(P)));
        return element;
    }
    public static void ConvertToPath(XElement node)
    {
        if (!IsShape(node) || node.Name.LocalName == "path") return;
        var data = Geometry(node).Serialize();
        foreach (var name in new[] { "x", "y", "width", "height", "rx", "ry", "cx", "cy", "r", "x1", "y1", "x2", "y2", "points" }) node.Attribute(name)?.Remove();
        node.Name = node.Name.Namespace + "path";
        node.SetAttributeValue("d", data);
    }
    public static XElement Duplicate(XElement node)
    {
        var copy = CloneForInsertion(node, node.Document!.Root!);
        node.AddAfterSelf(copy);
        return copy;
    }
    /// <summary>Assigns unique IDs and updates local references in a copied static subtree.</summary>
    public static XElement CloneForInsertion(XElement node, XElement root)
    {
        var copy = new XElement(node);
        if (copy.DescendantsAndSelf().Any(n => n.Name.LocalName is "style" or "script" or "animate" or "animateTransform" or "animateMotion" or "set"))
            throw new InvalidOperationException("Static SVG copying does not rewrite embedded stylesheets, scripts or animation targets.");
        var used = root.DescendantsAndSelf().Select(n => (string?)n.Attribute("id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in copy.DescendantsAndSelf())
        {
            if ((string?)element.Attribute("id") is not { } old) continue;
            if (map.ContainsKey(old)) throw new InvalidOperationException("The copied subtree contains duplicate IDs.");
            var name = old + "-copy";
            for (var suffix = 2; !used.Add(name); suffix++) name = old + "-copy-" + suffix;
            map.Add(old, name); element.SetAttributeValue("id", name);
        }
        foreach (var attribute in copy.DescendantsAndSelf().Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.LocalName != "id"))
        {
            var value = attribute.Value;
            if (attribute.Name.LocalName == "href" && value.StartsWith('#') && map.TryGetValue(value[1..], out var target)) value = "#" + target;
            if (attribute.Name.LocalName is "aria-labelledby" or "aria-describedby")
                value = Regex.Replace(value, @"\S+", m => map.GetValueOrDefault(m.Value, m.Value));
            value = Regex.Replace(value, "url\\(\\s*(['\\\"]?)#([^\\s'\\\")]+)\\1\\s*\\)", m => map.TryGetValue(m.Groups[2].Value, out var replacement) ? "url(" + m.Groups[1].Value + "#" + replacement + m.Groups[1].Value + ")" : m.Value);
            attribute.Value = value;
        }
        return copy;
    }
    public static void TransformInRoot(XElement node, SvgMatrix operation)
    {
        var parent = Matrix(node, false);
        var local = SvgMatrix.Parse((string?)node.Attribute("transform"));
        node.SetAttributeValue("transform", parent.Inverse().Multiply(operation).Multiply(parent).Multiply(local).ToSvg());
    }
    public static void Commit(SourceDocument source, XDocument xml)
    {
        var text = xml.ToString(SaveOptions.DisableFormatting);
        // LINQ to XML's ToString omits the declaration. Preserve it for edited documents.
        if (xml.Declaration != null) text = xml.Declaration + Environment.NewLine + text;
        source.Change(text);
    }
}
