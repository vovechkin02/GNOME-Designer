using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>A point in SVG user coordinates.</summary>
public readonly record struct SvgPoint(double X, double Y)
{
    public static SvgPoint operator +(SvgPoint a, SvgPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static SvgPoint operator -(SvgPoint a, SvgPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static SvgPoint operator *(SvgPoint a, double scale) => new(a.X * scale, a.Y * scale);
    public static SvgPoint Lerp(SvgPoint a, SvgPoint b, double t) => a + (b - a) * t;
}

/// <summary>SVG affine transform, composed in document order.</summary>
public readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    public static SvgMatrix Identity => new(1, 0, 0, 1, 0, 0);
    public SvgPoint Apply(SvgPoint p) => new(A * p.X + C * p.Y + E, B * p.X + D * p.Y + F);
    public SvgMatrix Multiply(SvgMatrix m) => new(A * m.A + C * m.B, B * m.A + D * m.B,
        A * m.C + C * m.D, B * m.C + D * m.D, A * m.E + C * m.F + E, B * m.E + D * m.F + F);
    public SvgMatrix Inverse()
    {
        var det = A * D - B * C;
        if (!double.IsFinite(det) || det == 0) throw new FormatException("Transform is singular.");
        return new(D / det, -B / det, -C / det, A / det, (C * F - D * E) / det, (B * E - A * F) / det);
    }
    public static SvgMatrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);
    public static SvgMatrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
    public static SvgMatrix Rotate(double degrees)
    {
        var angle = degrees * Math.PI / 180;
        return new(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0);
    }
    public string ToSvg() => $"matrix({string.Join(" ", new[] { A, B, C, D, E, F }.Select(SvgNumbers.Format))})";

    public static SvgMatrix Parse(string? text)
    {
        var result = Identity;
        var remaining = (text ?? "").Trim();
        while (remaining.Length > 0)
        {
            var match = Regex.Match(remaining, @"^([A-Za-z]+)\s*\(([^)]*)\)");
            if (!match.Success) throw new FormatException("Unsupported SVG transform.");
            var v = SvgNumbers.List(match.Groups[2].Value);
            var next = (match.Groups[1].Value, v.Length) switch
            {
                ("matrix", 6) => new SvgMatrix(v[0], v[1], v[2], v[3], v[4], v[5]),
                ("translate", 1 or 2) => Translate(v[0], v.Length == 2 ? v[1] : 0),
                ("scale", 1 or 2) => Scale(v[0], v.Length == 2 ? v[1] : v[0]),
                ("rotate", 1) => Rotate(v[0]),
                ("rotate", 3) => Translate(v[1], v[2]).Multiply(Rotate(v[0])).Multiply(Translate(-v[1], -v[2])),
                ("skewX", 1) => new SvgMatrix(1, 0, Math.Tan(v[0] * Math.PI / 180), 1, 0, 0),
                ("skewY", 1) => new SvgMatrix(1, Math.Tan(v[0] * Math.PI / 180), 0, 1, 0, 0),
                _ => throw new FormatException("Unsupported SVG transform arguments.")
            };
            result = result.Multiply(next);
            remaining = remaining[match.Length..].TrimStart();
            if (remaining.StartsWith(',')) remaining = remaining[1..].TrimStart();
        }
        return result;
    }
}

/// <summary>Invariant SVG number grammar, including sign-delimited and exponent forms.</summary>
public static class SvgNumbers
{
    private static readonly Regex Number = new(@"\G[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?", RegexOptions.CultureInvariant);
    public static string Format(double value)
    {
        if (!double.IsFinite(value)) throw new FormatException("SVG coordinates must be finite.");
        return (value == 0 ? 0 : value).ToString("G17", CultureInfo.InvariantCulture);
    }
    public static double Read(string text, ref int index)
    {
        Skip(text, ref index);
        var match = Number.Match(text, index);
        if (!match.Success || !double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new FormatException($"Expected finite SVG number at {index}.");
        index += match.Length;
        return value;
    }
    public static void Skip(string text, ref int index)
    {
        while (index < text.Length && (char.IsWhiteSpace(text[index]) || text[index] == ',')) index++;
    }
    public static double[] List(string text)
    {
        var values = new List<double>();
        var i = 0;
        Skip(text, ref i);
        while (i < text.Length)
        {
            values.Add(Read(text, ref i));
            Skip(text, ref i);
        }
        return values.ToArray();
    }
    public static double Length(string? value, double fallback = 0)
    {
        if (value == null) return fallback;
        var text = value.Trim();
        if (text.EndsWith("px", StringComparison.Ordinal)) text = text[..^2];
        var values = List(text);
        if (values.Length != 1) throw new FormatException("Only user units and px lengths support direct geometry editing.");
        return values[0];
    }
}

/// <summary>Maps the SVG root viewBox into a raster viewport, honoring preserveAspectRatio.</summary>
public readonly record struct SvgViewport(double X, double Y, double Width, double Height, double PixelWidth, double PixelHeight, string Aspect)
{
    public static SvgViewport FromRoot(XElement root)
    {
        double[] box = (string?)root.Attribute("viewBox") is { } text ? SvgNumbers.List(text) : [];
        if (box.Length != 0 && (box.Length != 4 || box[2] <= 0 || box[3] <= 0)) throw new FormatException("Invalid viewBox.");
        double Dimension(string name, double fallback)
        {
            var value = ((string?)root.Attribute(name))?.Trim();
            if (value == null) return fallback;
            foreach (var (unit, factor) in new (string, double)[] { ("in", 96), ("cm", 96 / 2.54), ("mm", 96 / 25.4), ("pt", 96 / 72.0), ("pc", 16), ("Q", 96 / 101.6) })
                if (value.EndsWith(unit, StringComparison.Ordinal)) return SvgNumbers.Length(value[..^unit.Length]) * factor;
            try { return SvgNumbers.Length(value, fallback); }
            catch (FormatException) when (box.Length == 4 && value.EndsWith('%')) { return fallback; }
        }
        var w = Dimension("width", box.Length == 4 ? box[2] : 300);
        var h = Dimension("height", box.Length == 4 ? box[3] : 150);
        if (w <= 0 || h <= 0) throw new FormatException("SVG viewport must be positive.");
        return new(box.Length == 4 ? box[0] : 0, box.Length == 4 ? box[1] : 0,
            box.Length == 4 ? box[2] : w, box.Length == 4 ? box[3] : h, w, h,
            (string?)root.Attribute("preserveAspectRatio") ?? "xMidYMid meet");
    }
    public SvgMatrix Map(double width, double height)
    {
        var sx = width / Width;
        var sy = height / Height;
        var aspect = Aspect.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(v => v != "defer").ToArray();
        var align = aspect.FirstOrDefault() ?? "xMidYMid";
        if (align == "none") return SvgMatrix.Scale(sx, sy).Multiply(SvgMatrix.Translate(-X, -Y));
        var scale = aspect.Contains("slice") ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var dx = (width - Width * scale) * (align.StartsWith("xMax") ? 1 : align.StartsWith("xMid") ? .5 : 0);
        var dy = (height - Height * scale) * (align.EndsWith("YMax") ? 1 : align.EndsWith("YMid") ? .5 : 0);
        return SvgMatrix.Translate(dx, dy).Multiply(SvgMatrix.Scale(scale, scale)).Multiply(SvgMatrix.Translate(-X, -Y));
    }
}
