using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Lexical helpers for supported CSS values; quoted strings and nested functions stay intact.</summary>
internal static class CssValueSyntax
{
    public static string[]? Split(string text, char separator = ' ')
    {
        var parts = new List<string>();
        var start = 0;
        var depth = 0;
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\') i++;
                else if (c == quote) quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            // Preserve unsupported escaped identifiers and comments for source-only handling.
            if (c == '\\' || c == '/' && i + 1 < text.Length && text[i + 1] == '*') return null;
            if (c == '(') depth++;
            else if (c == ')' && --depth < 0) return null;
            if (depth == 0 && (separator == ' ' ? char.IsWhiteSpace(c) : c == separator))
            {
                var part = text[start..i].Trim();
                if (part.Length > 0 || separator != ' ') parts.Add(part);
                start = i + 1;
            }
        }
        if (depth != 0 || quote != '\0') return null;
        var last = text[start..].Trim();
        if (last.Length > 0 || separator != ' ') parts.Add(last);
        return parts.ToArray();
    }

    public static bool IsColor(string value)
    {
        if (ThemeColor.TryParse(value, out _)) return true;
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return true;
        if (Regex.IsMatch(value, @"\A@[A-Za-z_][\w-]*\z")) return true;
        // Known CSS color names (System.Drawing also has non-CSS system names; exclude those).
        if (value.Equals("rebeccapurple", StringComparison.OrdinalIgnoreCase)) return true;
        var named = System.Drawing.Color.FromName(value.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
        if (named.IsKnownColor && !named.IsSystemColor) return true;
        return Regex.IsMatch(value, @"\A(?:rgb|rgba|hsl|hsla|shade|mix|alpha|lighter|darker)\(.+\)\z", RegexOptions.IgnoreCase) && Split(value)?.Length == 1;
    }

    public static string[] Four(string[] values) => values.Length switch
    {
        1 => [values[0], values[0], values[0], values[0]],
        2 => [values[0], values[1], values[0], values[1]],
        3 => [values[0], values[1], values[2], values[1]],
        4 => values,
        _ => throw new ArgumentException("Expected one to four values.")
    };
}
