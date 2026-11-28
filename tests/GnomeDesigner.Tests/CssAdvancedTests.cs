using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class CssAdvancedTests
{
    private static readonly CssNode[] Button = [new("button", "target", ["primary"], ["hover"]), new("box", "parent", [], [])];

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static CascadeResult Resolve(string css, CssNode[]? tree = null, int gtkVersion = 4, int minor = 18) => CssCascade.Resolve(new CssSourceIndex([new("theme.css", css)]), tree ?? Button, gtkVersion, minor);
    private static CascadeDeclaration Leading(CascadeResult result, string property) => result.Rows.Single(r => r.Status == CascadeStatus.Leading && r.Candidate.Property == property).Candidate;

    public static void Negation()
    {
        var result = Resolve("button:not(#other) {color: red;} button.primary:hover {color: blue;} button:not(.primary) {color: green;} button:not(:hover) {color: black;}");
        Require(Leading(result, "color").Value == "red" && Leading(result, "color").Specificity == new CssSpecificity(1, 0, 1), "Negated ID must contribute ID specificity.");
        Require(result.Rows.Count == 2, "Negated matching class and state should be excluded.");
        Require(Resolve("button:not(.primary:hover) {color: red;}").Rows.Single().Status == CascadeStatus.Uncertain, "Unsupported compound negation must remain uncertain.");
        Require(Resolve("button:not(:nth-child(2)) {color: red;}").Rows.Single().Status == CascadeStatus.Uncertain, "Missing structural evidence must propagate through negation.");
    }

    public static void NativeNodes()
    {
        NativeCssNode[] nodes = [new(-1, true, "scale", new("scale", "", [], [])), new(0, true, "trough", new("trough", "", [], [])), new(1, true, "highlight", new("highlight", "", [], [])), new(1, false, "[fill]", new("fill", "", [], [])), new(1, true, "slider", new("slider", "", [], []))];
        var tree = new NativeCssTree(nodes);
        var ancestry = tree.Ancestry(4);
        Require(ancestry[0].Position == 2 && ancestry[0].SiblingCount == 2 && ancestry[0].PreviousSiblings!.Single().Name == "highlight", "Hidden CSS nodes must not count as siblings.");
        Require(Leading(Resolve("scale > trough > highlight + slider:nth-child(2) {color: red;}", ancestry), "color").Value == "red", "Internal CSS node selector failed.");
        try { tree.Ancestry(3); throw new Exception("Hidden node accepted."); } catch (ArgumentException) { }
        try { _ = new NativeCssTree([nodes[0], nodes[1] with { Parent = 1 }]); throw new Exception("Invalid tree accepted."); } catch (ArgumentException) { }
    }

    public static void Shorthands()
    {
        var result = Resolve("button {border: 2px solid rgba(1, 2, 3, 0.5); border-left-width: 5px; border-style: dotted solid; border-radius: 4px 8px / 2px 6px 10px; background: #abcdef; outline: solid #123456; text-decoration: underline wavy red;}");
        Require(Leading(result, "border-left-width").Value == "5px" && Leading(result, "border-bottom-color").Value == "rgba(1, 2, 3, 0.5)", "Border expansion failed.");
        Require(Leading(result, "border-top-style").Value == "dotted" && Leading(result, "border-left-style").Value == "solid", "Border style lists failed.");
        Require(Leading(result, "border-image-source").Value == "initial", "Border image reset missing.");
        Require(Leading(result, "border-bottom-right-radius").Value == "4px 10px" && Leading(result, "border-bottom-left-radius").Value == "8px 6px", "Elliptical radii expansion failed.");
        Require(Leading(result, "background-color").Value == "#abcdef" && Leading(result, "background-image").Value == "initial", "Background reset failed.");
        Require(Leading(result, "outline-width").Value == "initial" && Leading(result, "outline-style").Value == "solid", "Outline reset failed.");
        Require(Leading(result, "text-decoration-style").Value == "wavy", "Text decoration expansion failed.");
    }

    public static void TransitionLists()
    {
        var result = Resolve("button {transition: color 128ms ease-in, opacity 256ms cubic-bezier(0.1, 0.2, 0.3, 1) -40ms; transition-delay: 20ms;}");
        Require(Leading(result, "transition-property").Value == "color, opacity", "Transition list names failed.");
        Require(Leading(result, "transition-duration").Value == "128ms, 256ms", "Transition list durations failed.");
        Require(Leading(result, "transition-delay").Value == "20ms", "Transition delay override failed.");
        Require(Leading(result, "transition-timing-function").Value.Contains("cubic-bezier(0.1, 0.2, 0.3, 1)"), "Nested function commas must remain intact.");
    }

    public static void ScopedVariables()
    {
        var index = new CssSourceIndex([new("theme.css", "box {--base: red; --alias: var(--base);} button {--base: blue; color: var(--alias); background-color: var(--base); border-top-color: currentColor;}")]);
        var result = CssCascade.Resolve(index, Button, 4);
        var resolver = new CssValueResolver(index, result, 4);
        Require(resolver.Resolve(Leading(result, "color")).Value == "red", "Inherited variable must be resolved in defining scope.");
        Require(resolver.Resolve(Leading(result, "background-color")).Value == "blue", "Local custom property must win.");
        Require(resolver.Resolve(Leading(result, "border-top-color")).Value == "red", "currentColor must resolve modeled color.");
        Require(CssCascade.Resolve(index, Button, 4, 14).Rows.Any(r => r.Candidate.Property == "--base" && r.Status == CascadeStatus.Uncertain), "GTK4 before 4.16 cannot resolve variables.");
    }

    public static void VariableSafety()
    {
        var index = new CssSourceIndex([new("theme.css", "button {--a: var(--b); --b: var(--a); color: var(--a); background-color: var(--missing, var(--other, #123456));} @media test {button {--other: red;}}")]);
        var result = CssCascade.Resolve(index, Button, 4);
        var resolver = new CssValueResolver(index, result, 4);
        Require(resolver.Resolve(Leading(result, "color")).Value == null, "Variable cycle must not resolve.");
        Require(resolver.Resolve(Leading(result, "background-color")).Value == null, "Uncertain variable must not be treated as absent.");
        index = new CssSourceIndex([new("theme.css", "button {color: var(--missing, var(--other, #123456));}")]);
        result = CssCascade.Resolve(index, Button, 4);
        var fallback = new CssValueResolver(index, result, 4).Resolve(Leading(result, "color"));
        Require(fallback.Value == "#123456" && fallback.Explanation.Contains("external providers"), "Fallback must be labeled as source-only.");
    }

    public static void NamedColorImports()
    {
        var root = Path.Combine(Path.GetTempPath(), "theme", "root.css");
        var import = Path.Combine(Path.GetDirectoryName(root)!, "shared.css");
        var index = new CssSourceIndex([new(root, "@define-color accent red; @import 'shared.css'; @define-color alias @accent; button {color: @alias;}")], p => p == import ? "@define-color accent blue;" : throw new IOException());
        var result = CssCascade.Resolve(index, Button, 3);
        var resolved = new CssValueResolver(index, result, 3).Resolve(Leading(result, "color"));
        Require(resolved.Value == "blue" && resolved.Explanation.Contains(import), "Named color import order or provenance failed.");
    }

    public static void Utf8Provenance()
    {
        var line = "/* é 😀 */ button { color: red; }";
        var offset = line.IndexOf("red", StringComparison.Ordinal);
        var column = System.Text.Encoding.UTF8.GetByteCount(line[..offset]) + 1;
        var section = new NativeCssSource("color", "theme.css", 2, column, true, 2, column + 3, line, line);
        var text = "/* head */\r\n" + line;
        var mapped = NativeCssLocation.Map(text, section);
        Require(mapped.Exact && text.Substring(mapped.Offset, mapped.Length) == "red", "UTF-8 byte to UTF-16 mapping failed.");
        Require(!NativeCssLocation.Map(text, section with { LineText = "staged different" }).Exact, "Different staged line must fall back to line start.");
        Require(!NativeCssLocation.Map(text, section with { Column = 5 }).Exact, "Mid-UTF-8 character offset must be rejected.");
    }
}
