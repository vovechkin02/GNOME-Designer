using System.Globalization;

namespace GnomeDesigner.Core;

public sealed record LayoutField(string Name, string Default, string[] Choices, bool Integer = false, int Minimum = 0);

/// <summary>Describes supported child layout metadata separately from widget properties.</summary>
public static class ContainerLayout
{
    public static IReadOnlyList<LayoutField> Fields(bool gtk3, string parent) => (gtk3, parent) switch
    {
        (true, "GtkGrid") => [Number("left-attach"), Number("top-attach"), Number("width", 1), Number("height", 1)],
        (false, "GtkGrid") => [Number("column"), Number("row"), Number("column-span", 1), Number("row-span", 1)],
        (true, "GtkBox") => [Boolean("expand"), Boolean("fill", true), Number("padding"), new("pack-type", "start", ["start", "end"])],
        (true, "GtkFixed") => [Number("x", 0, int.MinValue), Number("y", 0, int.MinValue)],
        (true, "GtkPaned") => [Boolean("resize"), Boolean("shrink", true)],
        (true, "GtkStack") => [new("name", "", []), new("title", "", []), new("icon-name", "", []), Boolean("needs-attention")],
        (true, "GtkOverlay") => [Boolean("pass-through")],
        (false, "GtkOverlay") => [Boolean("measure"), Boolean("clip-overlay")],
        _ => []
    };

    private static LayoutField Number(string name, int value = 0, int? minimum = null)
        => new(name, value.ToString(CultureInfo.InvariantCulture), [], true, minimum ?? value);

    private static LayoutField Boolean(string name, bool value = false)
        => new(name, value ? "true" : "false", ["true", "false"]);

    public static void Validate(LayoutField field, string value)
    {
        if (field.Integer && (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < field.Minimum))
            throw new ArgumentException($"{field.Name} requires an integer of at least {field.Minimum}.");
        if (field.Choices.Length > 0 && !field.Choices.Contains(value, StringComparer.Ordinal))
            throw new ArgumentException($"{field.Name} requires one of: {string.Join(", ", field.Choices)}.");
    }
}
