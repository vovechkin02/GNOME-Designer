using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Bounds of explicit vector geometry, excluding paint effects.</summary>
public readonly record struct SvgBounds(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public SvgPoint Center => new((Left + Right) / 2, (Top + Bottom) / 2);
    public static SvgBounds Union(SvgBounds a, SvgBounds b) => new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    /// <summary>Evaluates curve extrema after the supplied affine transform.</summary>
    public static SvgBounds Measure(XElement node, SvgMatrix map)
    {
        var path = SvgEditing.Geometry(node);
        var points = new List<SvgPoint>();
        void Add(SvgPoint p) => points.Add(p);
        for (var i = 0; i < path.Segments.Count; i++)
        {
            var s = path.Segments[i];
            var a = map.Apply(path.StartOf(i));
            var b = map.Apply(s.End);
            if (s.Kind == 'M') continue;
            Add(a); Add(b);
            var c = map.Apply(s.Control1);
            var d = map.Apply(s.Control2);
            if (s.Kind is 'Q' or 'C')
            {
                void Extrema(double p0, double p1, double p2, double p3)
                {
                    void Evaluate(double t)
                    {
                        if (!(t > 0 && t < 1)) return;
                        var u = 1 - t;
                        Add(s.Kind == 'Q' ? a * (u * u) + c * (2 * u * t) + b * (t * t)
                            : a * (u * u * u) + c * (3 * u * u * t) + d * (3 * u * t * t) + b * (t * t * t));
                    }
                    if (s.Kind == 'Q') { Evaluate((p0 - p1) / (p0 - 2 * p1 + p3)); return; }
                    var qa = -p0 + 3 * p1 - 3 * p2 + p3;
                    var qb = 2 * (p0 - 2 * p1 + p2);
                    var qc = p1 - p0;
                    if (qa == 0) { Evaluate(-qc / qb); return; }
                    var disc = qb * qb - 4 * qa * qc;
                    if (disc >= 0) { Evaluate((-qb + Math.Sqrt(disc)) / (2 * qa)); Evaluate((-qb - Math.Sqrt(disc)) / (2 * qa)); }
                }
                Extrema(a.X, c.X, d.X, b.X); Extrema(a.Y, c.Y, d.Y, b.Y);
            }
            if (s.Kind == 'A' && SvgArc.TryCreate(path.StartOf(i), s) is { } arc)
            {
                var center = map.Apply(arc.Center);
                var u = map.Apply(arc.Center + new SvgPoint(arc.Rx * Math.Cos(arc.Phi), arc.Rx * Math.Sin(arc.Phi))) - center;
                var v = map.Apply(arc.Center + new SvgPoint(-arc.Ry * Math.Sin(arc.Phi), arc.Ry * Math.Cos(arc.Phi))) - center;
                foreach (var angle in new[] { Math.Atan2(v.X, u.X), Math.Atan2(v.Y, u.Y) })
                    for (var k = -4; k <= 4; k++)
                    {
                        var t = (angle + k * Math.PI - arc.Theta) / arc.Delta;
                        if (t > 0 && t < 1) Add(map.Apply(arc.At(t)));
                    }
            }
        }
        if (points.Count == 0 || points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y))) throw new FormatException("No finite drawable geometry.");
        return new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }
}

/// <summary>Root-coordinate batch operations, preflighted before changing any element.</summary>
public static class SvgSelection
{
    public static SvgBounds Bounds(XElement node) => SvgBounds.Measure(node, SvgEditing.Matrix(node));
    public static SvgBounds Bounds(IReadOnlyList<XElement> nodes) => nodes.Select(Bounds).Aggregate(SvgBounds.Union);

    public static void Transform(IReadOnlyList<XElement> nodes, SvgMatrix operation) => Apply(nodes.Select(n => (n, operation)).ToArray());

    private static void Apply(IReadOnlyList<(XElement Node, SvgMatrix Operation)> edits)
    {
        var changes = edits.Select(e =>
        {
            var parent = SvgEditing.Matrix(e.Node, false);
            var local = SvgMatrix.Parse((string?)e.Node.Attribute("transform"));
            _ = SvgEditing.Matrix(e.Node);
            return (e.Node, Value: parent.Inverse().Multiply(e.Operation).Multiply(parent).Multiply(local).ToSvg());
        }).ToArray();
        foreach (var (node, value) in changes) node.SetAttributeValue("transform", value);
    }

    /// <summary>Sets the selected geometry's root-coordinate bounding box.</summary>
    public static void SetBounds(IReadOnlyList<XElement> nodes, string field, double value)
    {
        if (!double.IsFinite(value)) throw new FormatException("Expected a finite value.");
        var bounds = Bounds(nodes);
        SvgMatrix operation;
        switch (field)
        {
            case "Left": operation = SvgMatrix.Translate(value - bounds.Left, 0); break;
            case "Top": operation = SvgMatrix.Translate(0, value - bounds.Top); break;
            case "Width" when value > 0 && bounds.Width > 0:
                operation = SvgMatrix.Translate(bounds.Left, bounds.Top).Multiply(SvgMatrix.Scale(value / bounds.Width, 1)).Multiply(SvgMatrix.Translate(-bounds.Left, -bounds.Top));
                break;
            case "Height" when value > 0 && bounds.Height > 0:
                operation = SvgMatrix.Translate(bounds.Left, bounds.Top).Multiply(SvgMatrix.Scale(1, value / bounds.Height)).Multiply(SvgMatrix.Translate(-bounds.Left, -bounds.Top));
                break;
            default: throw new InvalidOperationException("Dimensions must be positive and non-degenerate.");
        }
        Transform(nodes, operation);
    }

    public static void Align(IReadOnlyList<XElement> nodes, string edge)
    {
        if (nodes.Count < 2) throw new InvalidOperationException("Select at least two shapes.");
        var all = Bounds(nodes);
        Apply(nodes.Select(n =>
        {
            var b = Bounds(n);
            var delta = edge switch
            {
                "Left" => new SvgPoint(all.Left - b.Left, 0),
                "Center X" => new SvgPoint(all.Center.X - b.Center.X, 0),
                "Right" => new SvgPoint(all.Right - b.Right, 0),
                "Top" => new SvgPoint(0, all.Top - b.Top),
                "Center Y" => new SvgPoint(0, all.Center.Y - b.Center.Y),
                "Bottom" => new SvgPoint(0, all.Bottom - b.Bottom),
                _ => throw new ArgumentException("Unknown alignment.")
            };
            return (n, SvgMatrix.Translate(delta.X, delta.Y));
        }).ToArray());
    }

    public static void Distribute(IReadOnlyList<XElement> nodes, bool horizontal, bool equalGaps)
    {
        if (nodes.Count < 3) throw new InvalidOperationException("Select at least three shapes.");
        double Start(SvgBounds b) => horizontal ? b.Left : b.Top;
        double Size(SvgBounds b) => horizontal ? b.Width : b.Height;
        double Key(SvgBounds b) => Start(b) + (equalGaps ? 0 : Size(b) / 2);
        var ordered = nodes.Select(n => (Node: n, Bounds: Bounds(n))).OrderBy(e => Key(e.Bounds)).ToArray();
        var first = Key(ordered[0].Bounds);
        var last = Key(ordered[^1].Bounds);
        var gap = (last - first - (equalGaps ? ordered.Take(ordered.Length - 1).Sum(e => Size(e.Bounds)) : 0)) / (ordered.Length - 1);
        var cursor = first;
        var edits = new List<(XElement, SvgMatrix)>();
        foreach (var entry in ordered)
        {
            var delta = cursor - Key(entry.Bounds);
            edits.Add((entry.Node, SvgMatrix.Translate(horizontal ? delta : 0, horizontal ? 0 : delta)));
            cursor += gap + (equalGaps ? Size(entry.Bounds) : 0);
        }
        Apply(edits);
    }
}
