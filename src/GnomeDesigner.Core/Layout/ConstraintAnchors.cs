using System.Globalization;

namespace GnomeDesigner.Core;

/// <summary>A point on a native logical allocation; physical preview pixels are not used.</summary>
public sealed record ConstraintAnchor(string Target, string Attribute, double X, double Y)
{
    public bool Horizontal => Attribute is "left" or "right" or "center-x";
    public double Coordinate => Horizontal ? X : Y;
}

/// <summary>Converts visible allocation edges into supported GTK constraint equations.</summary>
public static class ConstraintAnchors
{
    public static ConstraintAnchor[] FromBounds(string target, WidgetBounds bounds)
    {
        if (string.IsNullOrEmpty(target) || !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0) return [];
        var x = bounds.X; var y = bounds.Y; var w = bounds.Width; var h = bounds.Height;
        return [new(target, "left", x, y + h / 2), new(target, "right", x + w, y + h / 2), new(target, "top", x + w / 2, y), new(target, "bottom", x + w / 2, y + h), new(target, "center-x", x + w / 2, y + h / 3), new(target, "center-y", x + w / 3, y + h / 2)];
    }

    public static ConstraintRule Connect(ConstraintAnchor target, ConstraintAnchor source, bool keepGap, string strength = "strong")
    {
        if (target.Target == source.Target || target.Horizontal != source.Horizontal || target.Target == "super" || !new[] { "left", "right", "top", "bottom", "center-x", "center-y" }.Contains(target.Attribute) || !new[] { "left", "right", "top", "bottom", "center-x", "center-y" }.Contains(source.Attribute)) throw new InvalidOperationException("Connect matching axes on different children or the host. The host is a source only.");
        var difference = keepGap ? target.Coordinate - source.Coordinate : 0;
        if (!double.IsFinite(difference) || Math.Abs(difference) > 1_000_000) throw new FormatException("Invalid anchor offset.");
        return new(target.Target, target.Attribute, "eq", source.Target, source.Attribute, "1", difference.ToString("0.###", CultureInfo.InvariantCulture), strength);
    }
}
