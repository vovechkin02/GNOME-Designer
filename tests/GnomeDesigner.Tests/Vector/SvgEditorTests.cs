using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Regression cases for the platform-independent SVG editor.</summary>
internal static class SvgEditorTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Near(SvgPoint actual, SvgPoint expected, double tolerance = 1e-7)
    {
        Require(Math.Abs(actual.X - expected.X) < tolerance && Math.Abs(actual.Y - expected.Y) < tolerance, $"Expected {expected}, got {actual}.");
    }
    public static void PathCommands()
    {
        var p = SvgPath.Parse("m10,20 5-5 h4 v2 c1 2 3 4 5 6 s7 8 9 10 q2 3 4 5 t6 7 a5 6 30 0120 30z M.5e2 .25 L-1.5 4");
        Require(string.Concat(p.Segments.Select(s => s.Kind)) == "MLLLCCQQAZML", "Command normalization failed.");
        Near(p.Segments[1].End, new(15, 15));
        Near(p.Segments[3].End, new(19, 17));
        Near(p.Segments[5].Control1, new(26, 25));
        Near(p.Segments[7].Control1, new(39, 40));
        Require(!p.Segments[8].LargeArc && p.Segments[8].Sweep, "Compact arc flags failed.");
        Near(p.Segments[9].End, new(10, 20));
        Require(SvgPath.Parse(p.Serialize()).Segments.SequenceEqual(p.Segments), "Normalized path round trip failed.");
    }
    public static void PathInvalid()
    {
        foreach (var input in new[] { "L1 2", "M1", "M0 0 A5 5 0 2 1 2 3", "M0 0 X1 2", "M0 0 Z 1 2", "M1e999 2" })
        {
            try { _ = SvgPath.Parse(input); throw new InvalidOperationException("Accepted invalid path: " + input); }
            catch (FormatException) { }
        }
    }
    public static void NodeMoves()
    {
        var p = SvgPath.Parse("M0 0 C1 1 2 2 3 3 C4 4 5 5 6 6 Z M10 10 L20 20 Z");
        p.MoveHandle(1, 0, new(4, 5));
        Near(p.Segments[1].Control2, new(3, 4));
        Near(p.Segments[2].Control1, new(5, 6));
        p.MoveHandle(0, 0, new(1, 2));
        Near(p.Segments[3].End, new(1, 2));
        Near(p.Segments[6].End, new(10, 10));
        p.MoveHandle(1, 1, new(99, 3));
        Near(p.Segments[1].Control1, new(99, 3));
    }
    private static SvgPoint Bezier(SvgPoint start, SvgSegment segment, double t)
    {
        if (segment.Kind == 'Q') return SvgPoint.Lerp(SvgPoint.Lerp(start, segment.Control1, t), SvgPoint.Lerp(segment.Control1, segment.End, t), t);
        var a = SvgPoint.Lerp(start, segment.Control1, t); var b = SvgPoint.Lerp(segment.Control1, segment.Control2, t); var c = SvgPoint.Lerp(segment.Control2, segment.End, t);
        return SvgPoint.Lerp(SvgPoint.Lerp(a, b, t), SvgPoint.Lerp(b, c, t), t);
    }
    public static void CurveSplit()
    {
        foreach (var data in new[] { "M0 0 C10 90 90 10 100 100", "M0 0 Q20 80 100 100" })
        {
            var path = SvgPath.Parse(data); var before = path.Segments[1];
            path.Split(1, .3);
            for (var i = 0; i <= 20; i++)
            {
                var t = i / 20.0;
                var actual = t <= .3 ? Bezier(default, path.Segments[1], t / .3) : Bezier(path.Segments[1].End, path.Segments[2], (t - .3) / .7);
                Near(actual, Bezier(default, before, t));
            }
        }
        var closed = SvgPath.Parse("M0 0 L10 0 Z"); closed.Split(2); Near(closed.Segments[2].End, new(5, 0)); Require(closed.Segments[3].Kind == 'Z', "Closure lost.");
    }
    public static void ArcSplit()
    {
        foreach (var data in new[] { "M10 20 A5 8 25 1 1 55 33", "M0 0 A80 40 35 1 0 50 30", "M0 0 A20 20 0 0 1 20 20" })
        {
            var p = SvgPath.Parse(data); var original = SvgArc.TryCreate(p.StartOf(1), p.Segments[1])!.Value;
            p.Split(1, .4);
            var first = SvgArc.TryCreate(p.StartOf(1), p.Segments[1])!.Value;
            var second = SvgArc.TryCreate(p.StartOf(2), p.Segments[2])!.Value;
            for (var i = 0; i <= 10; i++)
            {
                var t = i / 10.0;
                Near(first.At(t), original.At(.4 * t), 1e-5);
                Near(second.At(t), original.At(.4 + .6 * t), 1e-5);
            }
        }
    }
    public static void Transforms()
    {
        var matrix = SvgMatrix.Parse("translate(10 20) rotate(90) scale(2 3)");
        Near(matrix.Apply(new(1, 2)), new(4, 22));
        Near(matrix.Inverse().Apply(matrix.Apply(new(12, -2))), new(12, -2));
        var doc = SvgDocument.Parse("<svg xmlns='http://www.w3.org/2000/svg'><g transform='rotate(90)'><rect transform='translate(2 3)' width='8' height='8'/></g></svg>");
        var node = doc.Root!.Elements().Single().Elements().Single(); var old = SvgEditing.Matrix(node).Apply(new(5, 6));
        SvgEditing.TransformInRoot(node, SvgMatrix.Translate(12, 4)); Near(SvgEditing.Matrix(node).Apply(new(5, 6)), old + new SvgPoint(12, 4));
        try { _ = SvgMatrix.Scale(0, 1).Inverse(); throw new InvalidOperationException("Singular transform accepted."); } catch (FormatException) { }
    }
    public static void ViewportMapping()
    {
        var doc = SvgDocument.Parse("<svg width='200' height='100' viewBox='10 20 50 50' xmlns='http://www.w3.org/2000/svg'/>");
        var viewport = SvgViewport.FromRoot(doc.Root!);
        Near(viewport.Map(200, 100).Apply(new(10, 20)), new(50, 0));
        Near((viewport with { Aspect = "none" }).Map(200, 100).Apply(new(60, 70)), new(200, 100));
        Near((viewport with { Aspect = "xMaxYMax slice" }).Map(200, 100).Apply(new(10, 20)), new(0, -100));
    }
    public static void ShapeEditing()
    {
        var source = new SourceDocument("icon.svg", "<?xml version='1.0'?>\n<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 128 128'><!--keep--><defs><linearGradient id='paint'/></defs><g><rect x='2' y='3' width='20' height='30' rx='4' fill='url(#paint)'/></g></svg>");
        var original = source.Text; var doc = SvgDocument.Parse(original); var root = doc.Root!;
        var shape = SvgEditing.Shapes(root).Single();
        SvgEditing.ConvertToPath(shape);
        Require(shape.Name.LocalName == "path" && SvgEditing.Geometry(shape).Segments.Count(s => s.Kind == 'A') == 4, "Rounded rectangle geometry lost.");
        Require((string?)shape.Attribute("fill") == "url(#paint)", "Paint reference lost.");
        var ellipse = SvgEditing.Create(root, "Ellipse", new(2, 4), new(18, 20)); root.Add(ellipse);
        Require((string?)ellipse.Attribute("cx") == "10" && (string?)ellipse.Attribute("ry") == "8", "Drawing geometry incorrect.");
        root.Add(SvgEditing.CreatePoints(root, "Polygon", [new(1, 1), new(3, 1), new(3, 3)]));
        SvgEditing.Commit(source, doc);
        Require(source.Text.Contains("<?xml") && source.Text.Contains("<!--keep-->") && source.Text.Contains("linearGradient"), "Unrelated source lost.");
        source.Undo(); Require(source.Text == original, "Gesture was not a single revision.");
        source.Redo(); Require(source.Text.Contains("<ellipse"), "Redo lost geometry.");
    }
    public static void ExtendAndClose()
    {
        var p = SvgPath.Parse("M0 0 L2 2"); p.Append("cubic", new(5, 6)); p.Append("quadratic", new(7, 8)); p.Append("arc", new(9, 10)); p.CloseSubpath();
        Require(string.Concat(p.Segments.Select(s => s.Kind)) == "MLCQAZ", "Path extension failed.");
        Near(p.Segments[^1].End, default); p.OpenSubpath(); p.RemoveNode(1);
        Require(p.Segments.Count == 4, "Path removal failed.");
    }
    public static void CopyReferences()
    {
        var doc = SvgDocument.Parse("""
            <svg xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="external"/></defs><g id="group"><defs><linearGradient id="paint"/></defs><rect id="rect" fill="url(#paint)" stroke="url(#external)" style="fill:url('#paint')"/><use href="#rect"/></g></svg>
            """);
        var group = doc.Root!.Elements().Last();
        var first = SvgEditing.Duplicate(group); var second = SvgEditing.Duplicate(group);
        Require((string?)first.Attribute("id") == "group-copy" && (string?)second.Attribute("id") == "group-copy-2", "Copy IDs collided.");
        var rect = first.Descendants().Single(n => n.Name.LocalName == "rect");
        Require((string?)rect.Attribute("fill") == "url(#paint-copy)" && (string?)rect.Attribute("stroke") == "url(#external)" && (string?)rect.Attribute("style") == "fill:url('#paint-copy')", "Local paint references were not reconciled.");
        Require((string?)first.Descendants().Single(n => n.Name.LocalName == "use").Attribute("href") == "#rect-copy", "Local href was not reconciled.");
        Require((string?)group.Attribute("id") == "group", "Original ID changed.");
    }

}
