using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record CssEditorField(string Name, string Kind, string[]? Choices = null);

/// <summary>Conservative structured editing of common GTK CSS values. Unsupported syntax stays in source mode.</summary>
public sealed class VisualCssValue
{
    private static readonly string[] Sides = ["Top", "Right", "Bottom", "Left"];
    private static readonly string[] Corners = ["Top left", "Top right", "Bottom right", "Bottom left"];
    private static readonly string[] BorderStyles = VisualCatalog.Choices("border-style");
    private static readonly Regex Length = new(@"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|pt|em|rem|ex|ch|cm|mm|in|pc|%)?\z", RegexOptions.CultureInvariant);
    private static readonly Regex Time = new(@"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:ms|s)\z", RegexOptions.CultureInvariant);
    private static readonly Regex Angle = new(@"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:deg|rad|grad|turn)\z", RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(@"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)\z", RegexOptions.CultureInvariant);
    public string Property { get; }
    public string Mode { get; }
    public CssEditorField[] Fields { get; }
    public List<string[]> Rows { get; }
    public string Heading { get; set; } = "";
    public string GradientKind { get; set; } = "linear-gradient";
    public bool Repeatable => Mode is "gradient" or "shadow" or "text-shadow" or "times" or "timing" or "choices" or "transition" or "animation";

    private VisualCssValue(string property, string mode, CssEditorField[] fields, IEnumerable<string[]> rows)
    {
        Property = property;
        Mode = mode;
        Fields = fields;
        Rows = rows.Select(row => row.ToArray()).ToList();
    }

    private static CssEditorField Field(string name, string kind, string[]? choices = null) => new(name, kind, choices);
    private static bool IsLength(string value) => Length.IsMatch(value) && (value.EndsWith('%') || char.IsLetter(value[^1]) || decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n == 0);
    private static bool NonNegative(string value) => !value.StartsWith('-');
    private static bool IsTiming(string value)
    {
        if (VisualCatalog.Choices("animation-timing-function").Contains(value)) return true;
        if (value.StartsWith("cubic-bezier(") && value.EndsWith(')'))
        {
            var parts = CssValueSyntax.Split(value[13..^1], ',');
            if (parts?.Length != 4 || parts.Any(p => !Number.IsMatch(p) || !double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n))) return false;
            return double.Parse(parts[0], CultureInfo.InvariantCulture) is >= 0 and <= 1 && double.Parse(parts[2], CultureInfo.InvariantCulture) is >= 0 and <= 1;
        }
        return Regex.IsMatch(value, @"\Asteps\(\s*[1-9]\d*(?:\s*,\s*(?:start|end))?\s*\)\z");
    }
    private static bool IsAnimationKeyword(string value) => IsTiming(value) || value == "infinite" || VisualCatalog.Choices("animation-direction").Contains(value) || VisualCatalog.Choices("animation-fill-mode").Contains(value) || VisualCatalog.Choices("animation-play-state").Contains(value);
    private static bool IsColor(string value) => value.Length > 0 && CssValueSyntax.IsColor(value) && value.IndexOfAny(['{', '}', ';']) < 0;
    private static bool IsHeading(string kind, string value)
    {
        if (value.Length == 0) return true;
        if (kind.EndsWith("linear-gradient", StringComparison.Ordinal))
            return Angle.IsMatch(value) || Regex.IsMatch(value, @"\Ato (?:left|right|top|bottom)(?: (?:left|right|top|bottom))?\z");
        return Regex.IsMatch(value, @"\A(?:circle|ellipse)(?: (?:closest-side|closest-corner|farthest-side|farthest-corner))?(?: at (?:center|left|right|top|bottom|[\d.]+%)(?: (?:center|left|right|top|bottom|[\d.]+%))?)?\z") ||
               Regex.IsMatch(value, @"\Aat (?:center|left|right|top|bottom|[\d.]+%)(?: (?:center|left|right|top|bottom|[\d.]+%))?\z");
    }

    /// <summary>Returns null if converting to fields could discard source semantics.</summary>
    public static VisualCssValue? Parse(string property, string text)
    {
        text = text.Trim();
        if (CssValueSyntax.Split(text) is not { } parts || text.IndexOfAny(['{', '}', ';']) >= 0) return null;
        VisualCssValue? model = null;
        if (property is "background-image" or "border-image-source")
        {
            var match = Regex.Match(text, @"\A((?:repeating-)?(?:linear|radial)-gradient)\((.*)\)\z", RegexOptions.Singleline);
            if (!match.Success && text != "none" && text != "") return null;
            model = new(property, "gradient", [Field("Color", "color"), Field("Position (optional)", "length-optional")], []);
            if (!match.Success) { model.Heading = "90deg"; model.Rows.AddRange([["#6366F1", "0%"], ["#FFFFFF", "100%"]]); }
            else
            {
                model.GradientKind = match.Groups[1].Value;
                if (CssValueSyntax.Split(match.Groups[2].Value, ',') is not { Length: >= 2 } stops) return null;
                var start = 0;
                if (IsHeading(model.GradientKind, stops[0]) && stops[0].Length > 0) { model.Heading = stops[0]; start++; }
                foreach (var stop in stops.Skip(start))
                {
                    if (CssValueSyntax.Split(stop) is not { Length: 1 or 2 } fields || !IsColor(fields[0]) || fields.Length == 2 && !IsLength(fields[1])) return null;
                    model.Rows.Add([fields[0], fields.Length == 2 ? fields[1] : ""]);
                }
            }
        }
        else if (property is "box-shadow" or "text-shadow" or "-gtk-icon-shadow")
        {
            var box = property == "box-shadow";
            model = new(property, box ? "shadow" : "text-shadow", box ? [Field("X offset", "length"), Field("Y offset", "length"), Field("Blur", "length"), Field("Spread", "length"), Field("Color", "color"), Field("Inset", "choice", ["no", "yes"])] : [Field("X offset", "length"), Field("Y offset", "length"), Field("Blur", "length"), Field("Color", "color")], []);
            if (text is "none" or "") return model;
            if (CssValueSyntax.Split(text, ',') is not { } layers) return null;
            foreach (var layer in layers)
            {
                if (CssValueSyntax.Split(layer) is not { } tokens) return null;
                var lengths = tokens.Where(IsLength).ToArray();
                var colors = tokens.Where(IsColor).ToArray();
                var inset = tokens.Count(t => t == "inset");
                if (lengths.Length < 2 || lengths.Length > (box ? 4 : 3) || colors.Length > 1 || inset > (box ? 1 : 0) || lengths.Length + colors.Length + inset != tokens.Length) return null;
                // GTK's default shadow color is currentColor; retain this semantic default.
                var color = colors.FirstOrDefault() ?? "currentColor";
                model.Rows.Add(box ? [lengths[0], lengths[1], lengths.ElementAtOrDefault(2) ?? "0", lengths.ElementAtOrDefault(3) ?? "0", color, inset == 1 ? "yes" : "no"] : [lengths[0], lengths[1], lengths.ElementAtOrDefault(2) ?? "0", color]);
            }
        }
        else if (property is "padding" or "margin" or "border-width" or "border-color" or "border-style" or "border-radius" or "-gtk-outline-radius")
        {
            var radius = property.EndsWith("radius", StringComparison.Ordinal);
            var kind = property == "border-color" ? "color" : property == "border-style" ? "choice" : "length";
            if (radius)
            {
                if (CssValueSyntax.Split(text, '/') is not { Length: 1 or 2 } axes) return null;
                var horizontal = CssValueSyntax.Split(axes[0]);
                var vertical = axes.Length == 2 ? CssValueSyntax.Split(axes[1]) : horizontal;
                if (horizontal is not { Length: >= 1 and <= 4 } || vertical is not { Length: >= 1 and <= 4 }) return null;
                var h = CssValueSyntax.Four(horizontal); var v = CssValueSyntax.Four(vertical);
                model = new(property, "radius", [Field("Corner", "label"), Field("Horizontal", "length"), Field("Vertical", "length")], Corners.Select((c, i) => new[] { c, h[i], v[i] }));
            }
            else
            {
                if (parts.Length is < 1 or > 4) return null;
                var four = CssValueSyntax.Four(parts);
                model = new(property, "edges", [Field("Side", "label"), Field("Value", kind, kind == "choice" ? BorderStyles : null)], Sides.Select((side, i) => new[] { side, four[i] }));
            }
        }
        else if (property is "border" or "border-top" or "border-right" or "border-bottom" or "border-left" or "outline")
        {
            var widths = parts.Where(IsLength).ToArray(); var styles = parts.Where(BorderStyles.Contains).ToArray(); var colors = parts.Where(IsColor).ToArray();
            if (parts.Length == 0 || widths.Length > 1 || styles.Length > 1 || colors.Length > 1 || widths.Length + styles.Length + colors.Length != parts.Length) return null;
            model = new(property, "border", [Field("Width", "length"), Field("Style", "choice", BorderStyles), Field("Color", "color")], [[widths.FirstOrDefault() ?? "0", styles.FirstOrDefault() ?? "none", colors.FirstOrDefault() ?? "currentColor"]]);
        }
        else if (property is "transition" or "animation")
        {
            var animation = property == "animation";
            var fields = new List<CssEditorField> { Field(animation ? "Name" : "Property", "identifier"), Field("Duration", "duration"), Field("Easing", "timing", VisualCatalog.Choices("animation-timing-function")), Field("Delay", "duration") };
            if (animation) fields.AddRange([Field("Iterations", "iteration"), Field("Direction", "choice", VisualCatalog.Choices("animation-direction")), Field("Fill", "choice", VisualCatalog.Choices("animation-fill-mode"))]);
            model = new(property, property, fields.ToArray(), []);
            if (CssValueSyntax.Split(text, ',') is not { } groups) return null;
            foreach (var group in groups)
            {
                if (CssValueSyntax.Split(group) is not { Length: > 0 } tokens) return null;
                string? name = null, duration = null, delay = null, easing = null, iteration = null, direction = null, fill = null;
                foreach (var token in tokens)
                {
                    if (Time.IsMatch(token))
                    {
                        if (duration == null && NonNegative(token)) duration = token;
                        else if (duration != null && delay == null && NonNegative(token)) delay = token;
                        else return null;
                    }
                    else if (IsTiming(token) && easing == null) easing = token;
                    else if (animation && (token == "infinite" || Number.IsMatch(token)) && iteration == null) iteration = token;
                    else if (animation && VisualCatalog.Choices("animation-direction").Contains(token) && direction == null) direction = token;
                    else if (animation && VisualCatalog.Choices("animation-fill-mode").Contains(token) && fill == null) fill = token;
                    else if (animation && VisualCatalog.Choices("animation-play-state").Contains(token)) return null;
                    else if (Regex.IsMatch(token, @"\A[-_a-zA-Z][-_a-zA-Z0-9]*\z") && name == null && token is not ("inherit" or "initial" or "unset")) name = token;
                    else return null;
                }
                // Omitted fields use the documented GTK defaults. Reserved animation-name words are ambiguous.
                if (animation && name != null && name != "none" && IsAnimationKeyword(name)) return null;
                model.Rows.Add(animation ? [name ?? "none", duration ?? "0s", easing ?? "ease", delay ?? "0s", iteration ?? "1", direction ?? "normal", fill ?? "none"] : [name ?? "all", duration ?? "0s", easing ?? "ease", delay ?? "0s"]);
            }
        }
        else if (property is "animation-duration" or "animation-delay" or "transition-duration" or "transition-delay")
        {
            if (CssValueSyntax.Split(text, ',') is not { } values) return null;
            model = new(property, "times", [Field("Time", "time")], values.Select(v => new[] { v }));
        }
        else if (property is "animation-timing-function" or "transition-timing-function")
        {
            if (CssValueSyntax.Split(text, ',') is not { } values) return null;
            model = new(property, "timing", [Field("Easing", "timing", VisualCatalog.Choices(property))], values.Select(v => new[] { v }));
        }
        else if (property is "animation-direction" or "animation-fill-mode" or "animation-play-state" or "animation-iteration-count" or "animation-name" or "transition-property")
        {
            if (CssValueSyntax.Split(text, ',') is not { } values) return null;
            var kind = property == "animation-iteration-count" ? "iteration" : property is "animation-name" or "transition-property" ? "identifier" : "choice";
            model = new(property, "choices", [Field("Value", kind, VisualCatalog.Choices(property))], values.Select(v => new[] { v }));
        }
        else if (property.EndsWith("-color", StringComparison.Ordinal) || property == "color" || property is "background-gradient-start" or "background-gradient-end")
            model = new(property, "scalar", [Field("Color", "color")], [[text]]);
        else if (property is "font-family")
            model = new(property, "scalar", [Field("Family list", "font")], [[text]]);
        else if (property is "opacity" or "-gtk-dpi")
            model = new(property, "scalar", [Field("Value", "number")], [[text]]);
        else if (property is "font-size" or "letter-spacing" or "min-width" or "min-height" or "width" or "height" or "max-width" or "max-height" or "spacing" or "outline-offset" || property.StartsWith("padding-") || property.StartsWith("margin-") || property.EndsWith("-width") || property.EndsWith("-radius"))
            model = new(property, "scalar", [Field("Length", "length")], [[text]]);
        else if (VisualCatalog.Choices(property) is { Length: > 0 } choices)
            model = new(property, "scalar", [Field("Value", "choice", choices)], [[text]]);
        if (model == null) return null;
        try { _ = model.Serialize(); return model; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Starter value for a newly authored declaration; not an assertion about native defaults.</summary>
    public static string DefaultValue(string property)
    {
        if (property is "background-image" or "border-image-source" or "box-shadow" or "text-shadow" or "-gtk-icon-shadow") return "none";
        if (property is "border" or "border-top" or "border-right" or "border-bottom" or "border-left" or "outline") return "1px solid #6366F1";
        if (property == "border-color" || property.EndsWith("-color") || property == "color" || property is "background-gradient-start" or "background-gradient-end") return "#6366F1";
        if (property.EndsWith("duration")) return "128ms";
        if (property.EndsWith("delay")) return "0ms";
        if (property.EndsWith("timing-function")) return "ease";
        if (property is "animation-name" or "transition-property" or "transition" or "animation") return "none";
        if (property is "opacity" or "animation-iteration-count") return "1";
        if (property == "-gtk-dpi") return "96";
        if (property == "font-family") return "\"Plus Jakarta Sans\"";
        if (property == "font-size") return "11pt";
        if (property is "padding" or "margin" or "border-width" or "border-radius" or "-gtk-outline-radius" or "letter-spacing" or "min-width" or "min-height" or "width" or "height" or "spacing" or "outline-offset" || property.StartsWith("padding-") || property.StartsWith("margin-") || property.EndsWith("-width") || property.EndsWith("-radius")) return "8px";
        return VisualCatalog.Choices(property).FirstOrDefault() ?? "";
    }

    public string[] NewRow() => Mode switch
    {
        "gradient" => ["#6366F1", "50%"],
        "shadow" => ["0", "4px", "8px", "0", "rgba(0,0,0,0.25)", "no"],
        "text-shadow" => ["0", "1px", "2px", "rgba(0,0,0,0.25)"],
        "times" => ["128ms"], "timing" => ["ease"],
        "transition" => ["all", "128ms", "ease", "0ms"],
        "animation" => ["none", "256ms", "ease", "0ms", "1", "normal", "none"],
        "choices" => [Fields[0].Choices?.FirstOrDefault() ?? (Property == "animation-iteration-count" ? "1" : "none")],
        _ => throw new InvalidOperationException("This editor has a fixed number of fields.")
    };

    public string Serialize()
    {
        if (Rows.Count > 128 || Rows.Any(row => row.Length != Fields.Length)) throw new ArgumentException("Invalid field count.");
        foreach (var row in Rows)
            for (var i = 0; i < row.Length; i++)
            {
                var v = row[i].Trim(); var field = Fields[i];
                if (v.IndexOfAny(['{', '}', ';']) >= 0 || CssValueSyntax.Split(v) == null) throw new ArgumentException("Unsupported syntax in " + field.Name);
                var valid = field.Kind switch
                {
                    "label" => true, "color" => IsColor(v), "length" => IsLength(v), "length-optional" => v == "" || IsLength(v),
                    "time" => Time.IsMatch(v) && (Property.EndsWith("delay") || NonNegative(v)), "duration" => Time.IsMatch(v) && NonNegative(v), "delay" => Time.IsMatch(v), "timing" => IsTiming(v),
                    "choice" => field.Choices?.Contains(v) == true,
                    "number" => Number.IsMatch(v) && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && (Property != "opacity" || n is >= 0 and <= 1),
                    "iteration" => v == "infinite" || Number.IsMatch(v) && NonNegative(v),
                    "identifier" => Regex.IsMatch(v, @"\A[-_a-zA-Z][-_a-zA-Z0-9]*\z") && v is not ("inherit" or "initial" or "unset") && (Mode != "animation" || v == "none" || !IsAnimationKeyword(v)),
                    "font" => CssValueSyntax.Split(v, ',') is { Length: > 0 } families && families.All(f => f.Length > 0 && Regex.IsMatch(f, "\\A(?:[\\w -]+|\"[^\"]+\"|'[^']+')\\z")),
                    _ => false
                };
                if (!valid) throw new ArgumentException("Invalid " + field.Name + ": " + v);
                if (field.Kind == "length" && (Mode == "radius" || Mode == "border" || Property.StartsWith("padding") || Property.StartsWith("border") || field.Name == "Blur" || Property is "font-size" or "min-width" or "min-height") && !NonNegative(v)) throw new ArgumentException(field.Name + " cannot be negative.");
            }
        string Join(IEnumerable<string> values) => string.Join(" ", values.Select(v => v.Trim()).Where(v => v.Length > 0));
        return Mode switch
        {
            "gradient" when Rows.Count >= 2 && (GradientKind is "linear-gradient" or "radial-gradient" or "repeating-linear-gradient" or "repeating-radial-gradient") && IsHeading(GradientKind, Heading.Trim()) => GradientKind + "(" + string.Join(", ", (Heading.Trim().Length == 0 ? Enumerable.Empty<string>() : new[] { Heading.Trim() }).Concat(Rows.Select(Join))) + ")",
            "gradient" => throw new ArgumentException("A gradient needs at least two stops and a supported direction/shape."),
            "shadow" => Rows.Count == 0 ? "none" : string.Join(", ", Rows.Select(r => Join(r.Take(5).Concat(r[5] == "yes" ? new[] { "inset" } : [])))),
            "text-shadow" => Rows.Count == 0 ? "none" : string.Join(", ", Rows.Select(Join)),
            "edges" when Rows.Count == 4 => Join(Rows.Select(r => r[1])),
            "radius" when Rows.Count == 4 => Join(Rows.Select(r => r[1])) + (Rows.All(r => r[1] == r[2]) ? "" : " / " + Join(Rows.Select(r => r[2]))),
            "border" when Rows.Count == 1 => Join(Rows[0]),
            "transition" or "animation" when Rows.Count > 0 => string.Join(", ", Rows.Select(Join)),
            "times" or "timing" or "choices" when Rows.Count > 0 => string.Join(", ", Rows.Select(r => r[0].Trim())),
            "scalar" when Rows.Count == 1 => Rows[0][0].Trim(),
            _ => throw new ArgumentException("Invalid number of rows.")
        };
    }
}
