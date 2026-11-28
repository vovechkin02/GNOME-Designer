namespace GnomeDesigner.Core;

/// <summary>Common visual properties; native parser diagnostics determine version-specific support.</summary>
public static class VisualCatalog
{
    public static readonly string[] CssProperties = ["background-color", "background-image", "background-size", "background-position", "background-repeat", "color", "opacity", "border-color", "border-width", "border-style", "border-radius", "padding", "margin", "min-width", "min-height", "font-family", "font-size", "font-weight", "font-style", "box-shadow", "text-shadow", "outline-color", "outline-width", "outline-style", "outline-offset", "transition-property", "transition-duration", "transition-delay", "transition-timing-function", "animation-name", "animation-duration", "animation-delay", "animation-timing-function", "-gtk-icon-transform", "-gtk-icon-shadow"];

    public static string[] Choices(string name) => name switch
    {
        "border-style" or "outline-style" => ["none", "solid", "dashed", "dotted", "double"],
        "font-weight" => ["normal", "bold", "400", "500", "600", "700"],
        "font-style" => ["normal", "italic", "oblique"],
        "background-repeat" => ["repeat", "no-repeat", "repeat-x", "repeat-y"],
        "transition-timing-function" or "animation-timing-function" => ["linear", "ease", "ease-in", "ease-out", "ease-in-out"],
        "border-radius" or "padding" or "margin" => ["0", "2px", "4px", "8px", "16px", "32px"],
        "transition-duration" or "animation-duration" => ["0ms", "128ms", "256ms"],
        _ => []
    };
}
