using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Editable explicit local gradient and coordinate mapping for a selected shape.</summary>
public sealed class SvgGradient
{
    public XElement Definition { get; }
    public bool Radial => Definition.Name.LocalName == "radialGradient";
    public SvgMatrix Map { get; }
    private readonly bool box;
    private readonly SvgViewport viewport;

    private SvgGradient(XElement shape, XElement definition)
    {
        Definition = definition;
        if (definition.Attributes().Any(a => a.Name.LocalName == "href" || a.Name.LocalName == "style" || a.Name.LocalName == "class"))
            throw new FormatException("Referenced or CSS-defined gradients are source-only.");
        var units = (string?)definition.Attribute("gradientUnits") ?? "objectBoundingBox";
        if (units is not ("objectBoundingBox" or "userSpaceOnUse")) throw new FormatException("Unsupported gradient units.");
        box = units == "objectBoundingBox";
        viewport = SvgViewport.FromRoot(shape.Document!.Root!);
        var mapping = SvgEditing.Matrix(shape);
        if (box)
        {
            var bounds = SvgBounds.Measure(shape, SvgMatrix.Identity);
            mapping = mapping.Multiply(SvgMatrix.Translate(bounds.Left, bounds.Top)).Multiply(SvgMatrix.Scale(bounds.Width, bounds.Height));
        }
        Map = mapping.Multiply(SvgMatrix.Parse((string?)definition.Attribute("gradientTransform")));
        _ = Map.Inverse();
    }

    public static SvgGradient? Find(XElement shape)
    {
        var match = Regex.Match((string?)shape.Attribute("fill") ?? "", @"^url\(\s*#([^\s)]+)\s*\)$");
        if (!match.Success) return null;
        var nodes = shape.Document!.Root!.Descendants().Where(n => (string?)n.Attribute("id") == match.Groups[1].Value).ToArray();
        return nodes.Length == 1 && (nodes[0].Name.LocalName is "linearGradient" or "radialGradient") ? new(shape, nodes[0]) : null;
    }

    public static XElement Create(XElement shape, bool radial)
    {
        if (!SvgEditing.IsShape(shape)) throw new InvalidOperationException("Select a shape.");
        var root = shape.Document!.Root!;
        var ns = root.Name.Namespace;
        var id = "gradient";
        var used = root.DescendantsAndSelf().Select(n => (string?)n.Attribute("id")).ToHashSet();
        for (var i = 2; used.Contains(id); i++) id = "gradient-" + i;
        var definition = new XElement(ns + (radial ? "radialGradient" : "linearGradient"), new XAttribute("id", id),
            new XElement(ns + "stop", new XAttribute("offset", "0"), new XAttribute("stop-color", "#6366f1")),
            new XElement(ns + "stop", new XAttribute("offset", "1"), new XAttribute("stop-color", "#ffffff")));
        _ = new SvgGradient(shape, definition);
        var defs = root.Element(ns + "defs");
        if (defs == null) { defs = new XElement(ns + "defs"); root.AddFirst(defs); }
        defs.Add(definition);
        shape.SetAttributeValue("fill", $"url(#{id})");
        return definition;
    }

    private double Coordinate(string name, string fallback, int axis)
    {
        var text = ((string?)Definition.Attribute(name) ?? fallback).Trim();
        if (!text.EndsWith('%')) return SvgNumbers.Length(text);
        var value = SvgNumbers.Length(text[..^1]) / 100;
        if (box) return value;
        return axis switch { 0 => value * viewport.Width, 1 => value * viewport.Height,
            _ => value * Math.Sqrt((viewport.Width * viewport.Width + viewport.Height * viewport.Height) / 2) };
    }

    private SvgPoint Center => new(Coordinate("cx", "50%", 0), Coordinate("cy", "50%", 1));
    private SvgPoint Start => Radial ? Center : new(Coordinate("x1", "0%", 0), Coordinate("y1", "0%", 1));
    private SvgPoint End => Radial ? Center + new SvgPoint(Coordinate("r", "50%", 2), 0) : new(Coordinate("x2", "100%", 0), Coordinate("y2", "0%", 1));
    public XElement[] Stops => Definition.Elements(Definition.Name.Namespace + "stop").ToArray();
    public static double Offset(XElement stop)
    {
        var text = ((string?)stop.Attribute("offset") ?? "0").Trim();
        return Math.Clamp(text.EndsWith('%') ? SvgNumbers.Length(text[..^1]) / 100 : SvgNumbers.Length(text), 0, 1);
    }

    public IEnumerable<(string Name, SvgPoint Point)> Handles()
    {
        yield return ("Start", Map.Apply(Start));
        yield return ("End", Map.Apply(End));
        if (Radial) yield return ("Focus", Map.Apply(new(Coordinate("fx", (string?)Definition.Attribute("cx") ?? "50%", 0), Coordinate("fy", (string?)Definition.Attribute("cy") ?? "50%", 1))));
        var previous = 0.0;
        for (var i = 0; i < Stops.Length; i++)
        {
            previous = Math.Max(previous, Offset(Stops[i]));
            yield return ($"Stop {i}", Map.Apply(SvgPoint.Lerp(Start, End, previous)));
        }
    }

    public void Move(string handle, SvgPoint root)
    {
        var point = Map.Inverse().Apply(root);
        void Set(string name, double value) => Definition.SetAttributeValue(name, SvgNumbers.Format(value));
        switch (handle)
        {
            case "Start": Set(Radial ? "cx" : "x1", point.X); Set(Radial ? "cy" : "y1", point.Y); break;
            case "End" when Radial: Set("r", Math.Max(0.000001, Math.Sqrt(Math.Pow(point.X - Center.X, 2) + Math.Pow(point.Y - Center.Y, 2)))); break;
            case "End": Set("x2", point.X); Set("y2", point.Y); break;
            case "Focus" when Radial: Set("fx", point.X); Set("fy", point.Y); break;
            default:
                if (!handle.StartsWith("Stop ") || !int.TryParse(handle[5..], out var i) || i < 0 || i >= Stops.Length) throw new ArgumentException("Unknown gradient handle.");
                var axis = End - Start; var delta = point - Start;
                var length = axis.X * axis.X + axis.Y * axis.Y;
                if (length == 0) throw new FormatException("Gradient axis has zero length.");
                var low = i == 0 ? 0 : Stops.Take(i).Max(Offset);
                var high = i == Stops.Length - 1 ? 1 : Math.Max(low, Offset(Stops[i + 1]));
                Stops[i].SetAttributeValue("offset", SvgNumbers.Format(Math.Clamp((delta.X * axis.X + delta.Y * axis.Y) / length, low, high)));
                break;
        }
    }
}
