using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Represents an sRGB color for source-level swatches and opaque contrast estimates.</summary>
public readonly record struct ThemeColor(byte Red, byte Green, byte Blue, byte Alpha = 255)
{
    public string Hex => $"#{Red:X2}{Green:X2}{Blue:X2}" + (Alpha == 255 ? "" : $"{Alpha:X2}");

    public static bool TryParse(string text, out ThemeColor color)
    {
        text = text.Trim();
        color = default;
        if (text.Equals("black", StringComparison.OrdinalIgnoreCase)) { color = new(0, 0, 0); return true; }
        if (text.Equals("white", StringComparison.OrdinalIgnoreCase)) { color = new(255, 255, 255); return true; }
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Regex.IsMatch(text, @"\A#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\z")) return false;
        var hex = text[1..];
        if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
        byte Channel(int offset) => byte.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = new(Channel(0), Channel(2), Channel(4), hex.Length == 8 ? Channel(6) : (byte)255);
        return true;
    }

    private double Luminance
    {
        get
        {
            static double Linear(byte channel)
            {
                var value = channel / 255.0;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(Red) + 0.7152 * Linear(Green) + 0.0722 * Linear(Blue);
        }
    }

    public double? ContrastWith(ThemeColor other)
    {
        if (Alpha != 255 || other.Alpha != 255) return null;
        return (Math.Max(Luminance, other.Luminance) + 0.05) / (Math.Min(Luminance, other.Luminance) + 0.05);
    }
}

public sealed record ThemeColorResult(ThemeColor? Color, string Explanation);

/// <summary>Resolves literal colors and simple aliases only; never guesses the native cascade or Sass functions.</summary>
public sealed class ThemeTokenColors(ThemeTokenGraph graph)
{
    public ThemeColorResult Resolve(ThemeTokenKey key, ThemeVariant variant) => Resolve(key, variant, []);

    private ThemeColorResult Resolve(ThemeTokenKey key, ThemeVariant variant, HashSet<ThemeTokenKey> visiting)
    {
        if (!visiting.Add(key)) return new(null, "Cyclic dependency.");
        var definitions = graph.Definitions(key, variant);
        if (definitions.Count != 1) return new(null, definitions.Count == 0 ? "No indexed definition." : "Multiple candidate definitions; native scope required.");
        var definition = definitions[0];
        // Only unconditional GTK colors, top-level Sass variables, and explicit root custom properties.
        if (definition.Key.Kind == ThemeTokenKind.CustomProperty ? definition.Context != ":root" : definition.Context != "Top level")
            return new(null, "Scoped or conditional definition; native scope required.");
        if (ThemeColor.TryParse(definition.Value, out var color)) return new(color, $"Literal in {definition.Path}:{definition.Line}");
        var value = definition.Value.Trim();
        var match = Regex.Match(value, @"\Avar\(\s*(--[A-Za-z0-9_-]+)\s*\)\z");
        ThemeTokenKey? target = match.Success ? new(ThemeTokenKind.CustomProperty, match.Groups[1].Value) :
            Regex.IsMatch(value, @"\A@[A-Za-z_][A-Za-z0-9_-]*\z") ? new(ThemeTokenKind.GtkColor, value[1..]) :
            Regex.IsMatch(value, @"\A\$[A-Za-z_][A-Za-z0-9_-]*\z") ? new(ThemeTokenKind.SassVariable, value) : null;
        if (target == null) return new(null, "Expression requires native CSS/Sass evaluation.");
        var result = Resolve(target, variant, visiting);
        return result with { Explanation = $"{target} → {result.Explanation}" };
    }
}
