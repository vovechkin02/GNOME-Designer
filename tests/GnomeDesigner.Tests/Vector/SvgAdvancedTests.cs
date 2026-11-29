using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class SvgAdvancedTests
{
    private const string Ns = "http://www.w3.org/2000/svg";
    private static XDocument Parse(string content) => SvgDocument.Parse($"<svg xmlns=\"{Ns}\" viewBox=\"0 0 100 100\">{content}</svg>");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Near(double actual, double expected) => Require(Math.Abs(actual - expected) < 0.000001, $"Expected {expected}, got {actual}.");
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        catch (FormatException) { return; }
        throw new Exception("Invalid operation was accepted.");
    }

    public static void CurveBounds()
    {
        var node = Parse("<path d='M0 0 C0 100 100 100 100 0'/>").Root!.Elements().Single();
        var b = SvgSelection.Bounds(node);
        Near(b.Left, 0); Near(b.Right, 100); Near(b.Bottom, 75);
        node.SetAttributeValue("d", "M0 0 Q50 100 100 0");
        Near(SvgSelection.Bounds(node).Bottom, 50);
    }
    public static void ArcBounds()
    {
        var node = Parse("<ellipse cx='20' cy='30' rx='10' ry='5' transform='rotate(90)'/>").Root!.Elements().Single();
        var b = SvgSelection.Bounds(node);
        Near(b.Left, -35); Near(b.Right, -25); Near(b.Top, 10); Near(b.Bottom, 30);
    }
    public static void AlignTransformed()
    {
        var root = Parse("<rect x='10' y='20' width='10' height='10'/><g transform='translate(40 0) rotate(90)'><rect width='10' height='20'/></g>").Root!;
        var nodes = SvgEditing.Shapes(root).ToArray();
        SvgSelection.Align(nodes, "Left");
        Near(SvgSelection.Bounds(nodes[0]).Left, 10); Near(SvgSelection.Bounds(nodes[1]).Left, 10);
        SvgSelection.Align(nodes, "Center Y");
        Near(SvgSelection.Bounds(nodes[0]).Center.Y, SvgSelection.Bounds(nodes[1]).Center.Y);
    }
    public static void EqualSpacing()
    {
        var nodes = Parse("<rect width='10' height='10'/><rect x='20' width='20' height='10'/><rect x='80' width='10' height='10'/>").Root!.Elements().ToArray();
        SvgSelection.Distribute(nodes, true, true);
        Near(SvgSelection.Bounds(nodes[1]).Left, 35);
        Near(SvgSelection.Bounds(nodes[2]).Left, 80);
        SvgSelection.Distribute(nodes, true, false);
        Near(SvgSelection.Bounds(nodes[1]).Center.X, 45);
    }
    public static void NumericBounds()
    {
        var nodes = Parse("<rect x='10' y='5' width='10' height='10'/><rect x='30' y='5' width='10' height='10'/>").Root!.Elements().ToArray();
        SvgSelection.SetBounds(nodes, "Width", 60);
        Near(SvgSelection.Bounds(nodes).Width, 60);
        Near(SvgSelection.Bounds(nodes).Left, 10);
        SvgSelection.SetBounds(nodes, "Top", -10);
        Near(SvgSelection.Bounds(nodes).Top, -10);
        var before = nodes[0].Document!.ToString();
        Reject(() => SvgSelection.SetBounds(nodes, "Width", 0));
        Require(nodes[0].Document!.ToString() == before, "Invalid bounds changed source.");
    }
    public static void AtomicTransform()
    {
        var doc = Parse("<rect width='10' height='10'/><g transform='scale(0)'><rect width='5' height='5'/></g>");
        var original = doc.ToString();
        Reject(() => SvgSelection.Transform(SvgEditing.Shapes(doc.Root!).ToArray(), SvgMatrix.Translate(10, 10)));
        Require(doc.ToString() == original, "Rejected transform changed an earlier operand.");
    }
    public static void GradientBox()
    {
        var shape = Parse("<rect x='10' y='20' width='40' height='20'/>").Root!.Elements().Single();
        var def = SvgGradient.Create(shape, false);
        var gradient = SvgGradient.Find(shape)!;
        var handles = gradient.Handles().ToArray();
        Near(handles[0].Point.X, 10); Near(handles[1].Point.X, 50);
        gradient.Move("End", new(30, 40));
        Near(SvgNumbers.Length((string?)def.Attribute("x2")), .5);
        Near(SvgNumbers.Length((string?)def.Attribute("y2")), 1);
    }
    public static void GradientUserSpace()
    {
        var root = Parse("<defs><linearGradient id='g' gradientUnits='userSpaceOnUse' gradientTransform='translate(5 0)' x2='50%'/></defs><rect width='20' height='20' transform='scale(2)' fill='url(#g)'/>").Root!;
        var gradient = SvgGradient.Find(root.Elements().Last())!;
        Near(gradient.Handles().ElementAt(1).Point.X, 110);
        gradient.Move("End", new(70, 20));
        Near(SvgNumbers.Length((string?)gradient.Definition.Attribute("x2")), 30);
        root.SetAttributeValue("viewBox", "10 20 100 100");
        gradient.Definition.SetAttributeValue("x2", "50%");
        gradient = SvgGradient.Find(root.Elements().Last())!;
        Near(gradient.Handles().ElementAt(1).Point.X, 110);
    }
    public static void GradientRadialStops()
    {
        var shape = Parse("<rect width='100' height='100'/>").Root!.Elements().Single();
        SvgGradient.Create(shape, true);
        var gradient = SvgGradient.Find(shape)!;
        gradient.Move("Focus", new(25, 35));
        gradient.Move("End", new(75, 50));
        Near(SvgNumbers.Length((string?)gradient.Definition.Attribute("r")), .25);
        Near(SvgNumbers.Length((string?)gradient.Definition.Attribute("fx")), .25);
        gradient.Move("Stop 0", new(62.5, 50));
        Near(SvgGradient.Offset(gradient.Stops[0]), .5);
        gradient.Move("Stop 0", new(200, 50));
        Near(SvgGradient.Offset(gradient.Stops[0]), 1);
    }
    public static void GradientSafety()
    {
        var doc = Parse("<line x2='10'/>");
        var before = doc.ToString();
        Reject(() => SvgGradient.Create(doc.Root!.Elements().Single(), false));
        Require(doc.ToString() == before, "Failed gradient changed the XML.");
        var root = Parse("<defs><linearGradient id='g' href='#other'/></defs><rect width='10' height='10' fill='url(#g)'/>").Root!;
        Reject(() => SvgGradient.Find(root.Elements().Last()));
    }
    public static void BooleanMerge()
    {
        var source = new SourceDocument("test.svg", $"<svg xmlns='{Ns}'><!--keep--><rect id='base' width='10' height='10' fill='#123456'/><circle id='top' cx='5' cy='5' r='4'/><rect id='other' width='3' height='3'/></svg>");
        var doc = SvgDocument.Parse(source.Text);
        var operands = doc.Root!.Elements().Take(2).Reverse().ToArray();
        var job = new SvgBoolean(operands, "difference");
        Require(job.Input.Contains("operand-a") && !job.Input.Contains("#123456") && !job.Input.Contains("other"), "Original source leaked into geometry job.");
        var replacement = job.Apply($"<svg xmlns='{Ns}'><path d='M0 0 L10 0 L10 10 Z'/></svg>");
        Require((string?)replacement.Attribute("id") == "base" && (string?)replacement.Attribute("fill") == "#123456", "Base paint or ID lost.");
        var before = source.Text; SvgEditing.Commit(source, doc);
        Require(source.Text.Contains("<!--keep-->") && source.Text.Contains("other") && !source.Text.Contains("id=\"top\""), "Unrelated XML changed.");
        source.Undo(); Require(source.Text == before, "Boolean operation was not atomic.");
    }
    public static void BooleanEmptyAndInvalid()
    {
        var doc = Parse("<rect width='10' height='10'/><circle cx='30' cy='30' r='2'/>");
        var job = new SvgBoolean(doc.Root!.Elements().ToArray(), "intersection");
        var before = doc.ToString();
        Reject(() => job.Apply($"<svg xmlns='{Ns}'><rect/></svg>"));
        Require(doc.ToString() == before, "Invalid result changed source.");
        job.Apply($"<svg xmlns='{Ns}'/>");
        Require(!doc.Root!.Elements().Any(), "Empty result did not remove both operands.");
    }
    public static void BooleanSafety()
    {
        var doc = Parse("<rect id='ref' width='10' height='10'/><rect width='8' height='8'/><use href='#ref'/>");
        Reject(() => new SvgBoolean(doc.Root!.Elements().Take(2).ToArray(), "union"));
        doc = Parse("<rect width='10' height='10'/><path d='M0 0 L5 5'/>");
        Reject(() => new SvgBoolean(doc.Root!.Elements().ToArray(), "union"));
    }
}
