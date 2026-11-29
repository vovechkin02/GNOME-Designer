namespace GnomeDesigner.Core;

/// <summary>Center-parameterized SVG elliptical arc, with radii correction per SVG geometry rules.</summary>
public readonly record struct SvgArc(SvgPoint Center, double Rx, double Ry, double Phi, double Theta, double Delta)
{
    public SvgPoint At(double fraction)
    {
        var angle = Theta + Delta * fraction;
        var x = Rx * Math.Cos(angle);
        var y = Ry * Math.Sin(angle);
        return Center + new SvgPoint(Math.Cos(Phi) * x - Math.Sin(Phi) * y, Math.Sin(Phi) * x + Math.Cos(Phi) * y);
    }
    public static SvgArc? TryCreate(SvgPoint start, SvgSegment s)
    {
        var rx = Math.Abs(s.RadiusX); var ry = Math.Abs(s.RadiusY);
        if (start == s.End || rx == 0 || ry == 0) return null;
        var phi = s.Rotation * Math.PI / 180;
        var cos = Math.Cos(phi); var sin = Math.Sin(phi);
        var half = (start - s.End) * .5;
        var x = cos * half.X + sin * half.Y; var y = -sin * half.X + cos * half.Y;
        var lambda = Math.Pow(x / rx, 2) + Math.Pow(y / ry, 2);
        if (lambda > 1) { var scale = Math.Sqrt(lambda); rx *= scale; ry *= scale; }
        var u = x / rx; var v = y / ry;
        var sum = u * u + v * v;
        if (sum == 0 || !double.IsFinite(sum)) return null;
        var factor = (s.LargeArc == s.Sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, (1 - sum) / sum));
        var cx = factor * rx * v; var cy = -factor * ry * u;
        var center = (start + s.End) * .5 + new SvgPoint(cos * cx - sin * cy, sin * cx + cos * cy);
        var theta = Math.Atan2((y - cy) / ry, (x - cx) / rx);
        var end = Math.Atan2((-y - cy) / ry, (-x - cx) / rx);
        var delta = end - theta;
        if (s.Sweep && delta < 0) delta += 2 * Math.PI;
        if (!s.Sweep && delta > 0) delta -= 2 * Math.PI;
        return new(center, rx, ry, phi, theta, delta);
    }
}
