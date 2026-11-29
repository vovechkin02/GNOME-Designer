using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class VisualPropertyTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return; }
        throw new Exception("Invalid operation was accepted.");
    }

    public static void NativeScalars()
    {
        Require(VisualPropertyValue.TryBoolean("yes", out var yes) && yes && VisualPropertyValue.TryBoolean("0", out var no) && !no, "Native Boolean parsing failed.");
        Require(!VisualPropertyValue.TryBoolean("inherit", out _) && VisualPropertyValue.Format(true) == "true", "Unknown Boolean was coerced.");
        var unsigned = new WidgetProperty("value", "guint64", "0", "", true, [], "0", "18446744073709551615");
        VisualPropertyValue.Validate(unsigned, "18446744073709551615");
        Reject(() => VisualPropertyValue.Validate(unsigned, "18446744073709551616"));
        Reject(() => VisualPropertyValue.Validate(unsigned, "1.5"));
        Reject(() => VisualPropertyValue.Validate(unsigned, "-1"));
        var floating = new WidgetProperty("opacity", "gdouble", "1", "", true, [], "0", "1");
        VisualPropertyValue.Validate(floating, "0.125"); Reject(() => VisualPropertyValue.Validate(floating, "NaN")); Reject(() => VisualPropertyValue.Validate(floating, "1.01"));
    }

    public static void NativeFlags()
    {
        var choices = new[] { "one", "two" };
        Require(VisualPropertyValue.ReadFlags("two | one | two", choices)!.SequenceEqual(new[] { "two", "one" }), "Flags were not read safely.");
        Require(VisualPropertyValue.ReadFlags("0", choices)!.Length == 0 && VisualPropertyValue.ReadFlags("4", choices) == null && VisualPropertyValue.ReadFlags("one | unknown", choices) == null, "Unknown flag bits were discarded.");
    }

    public static void Catalogs()
    {
        var gtk3 = VisualCatalog.For(CssEngine.Gtk3).Select(p => p.Name).ToArray(); var gtk4 = VisualCatalog.For(CssEngine.Gtk4).Select(p => p.Name).ToArray(); var shell = VisualCatalog.For(CssEngine.Shell).Select(p => p.Name).ToArray();
        Require(gtk3.Contains("-gtk-icon-effect") && !gtk4.Contains("-gtk-icon-effect") && gtk4.Contains("-gtk-icon-filter") && !gtk3.Contains("-gtk-icon-filter"), "Toolkit-specific CSS properties were mixed.");
        Require(shell.Contains("background-gradient-direction") && !gtk4.Contains("background-gradient-direction") && !shell.Contains("animation-name"), "Shell-specific candidates were mixed with GTK.");
        Require(gtk4.Distinct().Count() == gtk4.Length && gtk4.Contains("border-bottom-left-radius"), "Duplicate or missing catalog property.");
    }

    public static void EdgesAndRadii()
    {
        var margin = VisualCssValue.Parse("margin", "2px 8px 16px")!;
        Require(margin.Rows.Select(r => r[1]).SequenceEqual(new[] { "2px", "8px", "16px", "8px" }), "Incorrect four-side expansion.");
        margin.Rows[3][1] = "-4px"; Require(margin.Serialize() == "2px 8px 16px -4px", "Signed margin lost.");
        var radius = VisualCssValue.Parse("border-radius", "8px 4px / 2px 16px")!;
        Require(radius.Serialize() == "8px 4px 8px 4px / 2px 16px 2px 16px", "Elliptical radius lost.");
        Require(VisualCssValue.Parse("padding", "-2px") == null, "Negative padding accepted.");
    }

    public static void Gradients()
    {
        var gradient = VisualCssValue.Parse("background-image", "linear-gradient(90deg, @accent 0%, rgba(1,2,3,0.5) 100%)")!;
        Require(gradient.Rows.Count == 2 && gradient.Heading == "90deg", "Gradient stops or direction lost.");
        gradient.Rows.Insert(1, ["#FFFFFF", "50%"]);
        Require(gradient.Serialize() == "linear-gradient(90deg, @accent 0%, #FFFFFF 50%, rgba(1,2,3,0.5) 100%)", "Nested color function split incorrectly.");
        var radial = VisualCssValue.Parse("background-image", "radial-gradient(circle at center, white 0%, black 100%)")!;
        Require(radial.GradientKind == "radial-gradient" && radial.Heading == "circle at center", "Radial heading lost.");
        Require(VisualCssValue.Parse("background-image", "linear-gradient(red, blue), url(test.png)") == null, "Complex layers were rewritten.");
    }

    public static void ShadowsAndBorders()
    {
        var shadow = VisualCssValue.Parse("box-shadow", "0 4px 8px rgba(0,0,0,0.3), 0 1px 2px 0 @accent inset")!;
        Require(shadow.Rows.Count == 2 && shadow.Rows[1][5] == "yes" && shadow.Serialize().Contains("@accent inset"), "Layered shadow or inset lost.");
        shadow.Rows[0][2] = "-2px"; Reject(() => shadow.Serialize());
        var border = VisualCssValue.Parse("border", "solid 1px @accent")!;
        Require(border.Serialize() == "1px solid @accent", "Border components lost.");
    }

    public static void Typography()
    {
        var family = VisualCssValue.Parse("font-family", "\"Plus Jakarta Sans\", sans-serif")!;
        Require(family.Serialize() == "\"Plus Jakarta Sans\", sans-serif", "Font fallback list lost.");
        Require(VisualCssValue.Parse("font-size", "11pt")!.Serialize() == "11pt" && VisualCssValue.Parse("font-weight", "600")!.Serialize() == "600", "Typography parsing failed.");
        Require(VisualCssValue.Parse("opacity", "1.1") == null, "Invalid opacity accepted.");
    }

    public static void MotionValues()
    {
        var transition = VisualCssValue.Parse("transition", "color 128ms ease-in 10ms, opacity 256ms cubic-bezier(0.2, 0, 0.8, 1)")!;
        Require(transition.Rows.Count == 2 && transition.Rows[0][3] == "10ms" && transition.Rows[1][2] == "cubic-bezier(0.2, 0, 0.8, 1)", "Transition lists were split incorrectly.");
        var animation = VisualCssValue.Parse("animation", "fade 256ms ease 0ms 2 alternate both")!;
        Require(animation.Rows[0].SequenceEqual(new[] { "fade", "256ms", "ease", "0ms", "2", "alternate", "both" }), "Animation shorthand fields lost.");
        Require(VisualCssValue.Parse("animation-duration", "-128ms") == null && VisualCssValue.Parse("animation-delay", "-128ms") != null, "Duration and delay were not distinguished.");
        Require(VisualCssValue.Parse("transition", "color 128ms -10ms") == null && VisualCssValue.Parse("animation", "fade 256ms paused") == null && VisualCssValue.Parse("animation-play-state", "paused") != null, "GTK3 shorthand limitations ignored.");
        Require(VisualCssValue.Parse("transition-timing-function", "cubic-bezier(-1,0,1,1)") == null, "Invalid easing x coordinate accepted.");
    }

    public static void SourceOnlyValues()
    {
        foreach (var value in new[] { "var(--pad)", "calc(2px + 1px)", "8px /* keep */", "8px; color: red", "inherit" })
            Require(VisualCssValue.Parse("padding", value) == null, "Unrepresentable CSS was interpreted: " + value);
    }

    public static void KeyframeEditing()
    {
        var original = "/* retain */\nbutton { color: red; }\n@keyframes fade {\n  /* keep frame comment */\n  from {opacity: 0;}\n  75%, to {opacity: 1;}\n}\nbutton:hover {color: blue;}";
        var source = new SourceDocument("theme.css", original);
        var animation = new CssAnimationEditor(source);
        Require(animation.Blocks.Count == 1 && CssAnimationEditor.Positions(animation.Blocks[0].Frames[1].Selector)!.SequenceEqual(new[] { 75m, 100m }), "Keyframe group positions lost.");
        animation.AddFrame("fade", 50); animation.SetDeclaration("fade", 2, "opacity", "0.5");
        Require(source.Text.Contains("50% { opacity: 0.5; }") && source.Text.Contains("button:hover {color: blue;}"), "Frame edit changed surrounding stylesheet.");
        Require(animation.Sample("fade", 50, 256).Contains("animation-delay: -128ms") && !animation.Sample("fade", 50, 256).Contains("button:hover"), "Paused sample is not isolated.");
        Reject(() => animation.AddFrame("fade", 75));
        animation.RemoveFrame("fade", 0); Require(source.Text.Contains("/* keep frame comment */") && !source.Text.Contains("from {opacity: 0;}"), "Frame removal discarded preceding comments.");
        source.Undo(); source.Undo(); source.Undo(); Require(source.Text == original, "Undo did not restore original keyframes.");
    }

    public static void StaleDeclarations()
    {
        var source = new SourceDocument("style.css", "button { padding: 8px; }"); var stylesheet = new Stylesheet(source);
        var rule = stylesheet.Rules.Single(); var declaration = rule.Declarations.Single(); source.Change("/* new */\n" + source.Text);
        Reject(() => stylesheet.Set(declaration, "16px")); Reject(() => stylesheet.AddDeclaration(rule, "color", "red"));
        Require(source.Text == "/* new */\nbutton { padding: 8px; }", "Stale offsets modified source.");
    }

    public static void KeyframeSafety()
    {
        var source = new SourceDocument("style.css", "@keyframes fade { from {opacity:0;} } @keyframes fade { to {opacity:1;} }");
        var editor = new CssAnimationEditor(source); Reject(() => editor.AddFrame("fade", 50)); Reject(() => editor.Add("fade"));
        var before = source.Text; editor.Add("new-fade"); Require(source.Text.StartsWith(before) && editor.Blocks.Count == 3, "Adding an animation replaced existing blocks.");
        source.Undo(); Require(source.Text == before, "New animation was not atomic.");
    }
}
