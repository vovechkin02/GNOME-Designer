namespace GnomeDesigner.Core;

public enum CssEngine { Gtk3, Gtk4, Shell }
public sealed record CssPropertyDefinition(string Name, string Category, string Availability);

/// <summary>Toolkit-specific design catalog. Runtime parsing remains authoritative for the installed version.</summary>
public static class VisualCatalog
{
    private static readonly string[] Sides = ["top", "right", "bottom", "left"];
    private static readonly string[] Corners = ["top-left", "top-right", "bottom-right", "bottom-left"];
    public static IReadOnlyList<CssPropertyDefinition> For(CssEngine engine)
    {
        var result = new List<CssPropertyDefinition>();
        void Add(string category, string names, string availability = "Documented property; confirm installed version")
        {
            foreach (var name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                result.Add(new(name, category, availability));
        }
        Add("Color", "color opacity background-color");
        Add("Typography", "font font-family font-size font-style font-variant font-weight font-stretch letter-spacing text-decoration text-shadow");
        Add("Geometry", "min-width min-height margin padding");
        foreach (var side in Sides)
        {
            Add("Geometry", $"margin-{side} padding-{side}");
            Add("Border", $"border-{side} border-{side}-width border-{side}-color border-{side}-style");
        }
        foreach (var corner in Corners) Add("Border", $"border-{corner}-radius");
        Add("Border", "border border-width border-color border-style border-radius border-image border-image-source border-image-slice border-image-width border-image-repeat outline outline-color outline-width outline-style box-shadow");
        Add("Background", "background-image background-size");
        Add("Animation", "transition-duration");
        if (engine == CssEngine.Shell)
        {
            // St is not a GTK CSS engine. Extension-specific properties remain manually enterable.
            Add("Shell geometry", "width height max-width max-height spacing -st-hfade-offset -st-vfade-offset", "St / extension-dependent; validate in Shell");
            Add("Shell appearance", "background-gradient-direction background-gradient-start background-gradient-end background-image-shadow icon-size -st-icon-style -st-icon-color text-align", "St / extension-dependent; validate in Shell");
            return result.DistinctBy(p => p.Name).OrderBy(p => p.Category).ThenBy(p => p.Name).ToArray();
        }
        Add("Typography", "font-feature-settings text-decoration-line text-decoration-style text-decoration-color caret-color -gtk-secondary-caret-color");
        Add("Background", "background background-position background-repeat background-clip background-origin background-blend-mode");
        Add("Border", "outline-offset");
        Add("Icons", "-gtk-icon-source -gtk-icon-transform -gtk-icon-style -gtk-icon-palette -gtk-icon-shadow");
        Add("Animation", "transition transition-property transition-delay transition-timing-function animation animation-name animation-duration animation-delay animation-timing-function animation-iteration-count animation-direction animation-fill-mode animation-play-state");
        if (engine == CssEngine.Gtk3)
        {
            Add("Icons", "-gtk-icon-theme -gtk-icon-effect", "GTK3 legacy property");
            Add("Border", "-gtk-outline-radius", "GTK3 legacy property");
            foreach (var corner in Corners) Add("Border", $"-gtk-outline-{corner}-radius", "GTK3 legacy property");
        }
        else
        {
            Add("Typography", "font-kerning font-variant-ligatures font-variant-position font-variant-caps font-variant-numeric font-variant-alternates font-variant-east-asian font-variation-settings -gtk-dpi", "GTK4; version-dependent");
            Add("Typography", "text-transform line-height", "GTK 4.6+");
            Add("Icons", "-gtk-icon-size -gtk-icon-filter", "GTK4; version-dependent");
            Add("Effects", "filter transform transform-origin", "GTK4; version-dependent");
        }
        return result.DistinctBy(p => p.Name).OrderBy(p => p.Category).ThenBy(p => p.Name).ToArray();
    }

    public static string[] CssProperties => For(CssEngine.Gtk4).Select(p => p.Name).ToArray();

    public static string[] Choices(string name) => name switch
    {
        "border-style" or "outline-style" => ["none", "solid", "dashed", "dotted", "double", "inset", "outset", "hidden", "groove", "ridge"],
        "font-weight" => ["normal", "bold", "100", "200", "300", "400", "500", "600", "700", "800", "900"],
        "font-style" => ["normal", "italic", "oblique"],
        "font-variant" => ["normal", "small-caps"],
        "background-repeat" => ["repeat", "no-repeat", "repeat-x", "repeat-y"],
        "background-clip" or "background-origin" => ["border-box", "padding-box", "content-box"],
        "transition-timing-function" or "animation-timing-function" => ["linear", "ease", "ease-in", "ease-out", "ease-in-out", "step-start", "step-end"],
        "animation-direction" => ["normal", "reverse", "alternate", "alternate-reverse"],
        "animation-fill-mode" => ["none", "forwards", "backwards", "both"],
        "animation-play-state" => ["running", "paused"],
        "-gtk-icon-style" => ["requested", "regular", "symbolic"],
        "border-radius" or "padding" or "margin" => ["0", "2px", "4px", "8px", "16px", "32px"],
        "transition-duration" or "animation-duration" => ["0ms", "128ms", "256ms"],
        _ => []
    };
}
