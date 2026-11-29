using System.Globalization;

namespace GnomeDesigner.Core;

/// <summary>Converts supported native scalar properties without changing the XML representation of unsupported values.</summary>
public static class VisualPropertyValue
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static bool TryBoolean(string value, out bool result)
    {
        if (bool.TryParse(value, out result)) return true;
        if (value is "1" or "yes" or "True") { result = true; return true; }
        if (value is "0" or "no" or "False") { result = false; return true; }
        return false;
    }

    public static bool IsInteger(string type) => type is "gint" or "guint" or "glong" or "gulong" or "gint64" or "guint64";
    public static bool IsFloating(string type) => type is "gdouble" or "gfloat";
    public static bool TryNumber(string value, out decimal result)
    {
        if (!decimal.TryParse(value, NumberStyles.Float, Invariant, out result)) return false;
        return result != 0 || !double.TryParse(value, NumberStyles.Float, Invariant, out var native) || native == 0;
    }

    public static void Validate(WidgetProperty property, string value)
    {
        if (property.Type == "gboolean" && !TryBoolean(value, out _)) throw new ArgumentException("Expected a Boolean value.");
        if (IsInteger(property.Type))
        {
            if (!TryNumber(value, out var number) || decimal.Truncate(number) != number ||
                (property.Type is "guint" or "gulong" or "guint64") && number < 0)
                throw new ArgumentException("Expected a whole number in the native range.");
            if (TryNumber(property.Minimum, out var min) && number < min || TryNumber(property.Maximum, out var max) && number > max)
                throw new ArgumentException($"Expected {property.Minimum} to {property.Maximum}.");
        }
        else if (IsFloating(property.Type))
        {
            if (!double.TryParse(value, NumberStyles.Float, Invariant, out var number) || !double.IsFinite(number) ||
                double.TryParse(property.Minimum, NumberStyles.Float, Invariant, out var min) && number < min ||
                double.TryParse(property.Maximum, NumberStyles.Float, Invariant, out var max) && number > max)
                throw new ArgumentException($"Expected a finite number in the native range {property.Minimum} to {property.Maximum}.");
        }
    }

    public static string Format(object? value) => value is bool flag ? (flag ? "true" : "false") : Convert.ToString(value, Invariant) ?? "";

    /// <summary>Preserves unknown flags by declining structured editing rather than silently dropping them.</summary>
    public static string[]? ReadFlags(string value, string[] choices)
    {
        if (value.Trim() is "" or "0") return [];
        var flags = value.Split('|', StringSplitOptions.TrimEntries);
        return flags.All(f => choices.Contains(f, StringComparer.Ordinal)) ? flags.Distinct(StringComparer.Ordinal).ToArray() : null;
    }
}
