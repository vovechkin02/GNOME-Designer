using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Exercises source-level indexing, planning and transaction guards independently of GTK.</summary>
internal static class ThemeTokenTests
{
    private static ThemeTokenKey Gtk(string name) => new(ThemeTokenKind.GtkColor, name);
    private static ThemeTokenKey Css(string name) => new(ThemeTokenKind.CustomProperty, name);
    private static ThemeTokenKey Sass(string name) => new(ThemeTokenKind.SassVariable, name);
    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        catch (ArgumentException) { return; }
        throw new Exception("Expected rejection.");
    }

    public static void LexicalIndex()
    {
        var text = """
            /* @define-color accent fake; var(--fake) */
            @define-color accent #6366F1;
            @define-color accent_hover shade(@accent, 0.8);
            :root { --accent: @accent; --background: var(--missing, var(--accent)); }
            button { color: @accent_hover; content: "@accent var(--accent)"; background-image: url(icons/@accent.svg); }
            """;
        var graph = new ThemeTokenGraph([new("test.css", text)]);
        Require(graph.Find(Gtk("accent")).Count == 3, "GTK definitions/references or lexical masking failed.");
        Require(graph.Find(Css("--accent")).Count == 2, "Nested fallback reference missing or string counted.");
        Require(graph.Find(Css("--missing")).Single().HasFallback, "Fallback not recognized.");
        Require(!graph.Keys.Contains(Css("--fake")), "Comment leaked into index.");
        foreach (var occurrence in graph.Occurrences) Require(text.Substring(occurrence.Start, occurrence.Length) == occurrence.Key.Name, "Source offset mismatch.");
        Require(graph.Find(Gtk("accent")).First().Line == 2, "Line location mismatch.");
    }

    public static void VariantDependencies()
    {
        var graph = new ThemeTokenGraph([
            new("shared.css", "@define-color link @base; @define-color emphasis @link; button { color: @emphasis; }"),
            new("light.css", "@define-color base #FFFFFF;", ThemeVariant.Light),
            new("dark.css", "@define-color base #202020;", ThemeVariant.Dark)]);
        Require(graph.Definitions(Gtk("base"), ThemeVariant.Light).Single().Path == "light.css", "Wrong light candidate.");
        Require(graph.Definitions(Gtk("base"), ThemeVariant.Dark).Single().Path == "dark.css", "Wrong dark candidate.");
        Require(graph.Reachable(Gtk("emphasis"), ThemeVariant.Dark).ToHashSet().SetEquals([Gtk("link"), Gtk("base")]), "Transitive dependencies wrong.");
        Require(graph.Reachable(Gtk("base"), ThemeVariant.Light, true).ToHashSet().SetEquals([Gtk("link"), Gtk("emphasis")]), "Reverse dependencies wrong.");
        var resolver = new ThemeTokenColors(graph);
        Require(resolver.Resolve(Gtk("emphasis"), ThemeVariant.Light).Color?.Hex == "#FFFFFF", "Wrong light alias color.");
        Require(resolver.Resolve(Gtk("emphasis"), ThemeVariant.Dark).Color?.Hex == "#202020", "Wrong dark alias color.");
    }

    public static void CyclesAndMissing()
    {
        var graph = new ThemeTokenGraph([new("a.css", ":root { --a: var(--b); --b: var(--a); --c: var(--absent, #fff); }"), new("b.css", ":root { --c: #333; }", ThemeVariant.Dark)]);
        Require(graph.HasCycle(Css("--a"), ThemeVariant.Light), "Cycle missing.");
        Require(!graph.HasCycle(Css("--c"), ThemeVariant.Light), "Spurious cycle.");
        Require(graph.Analyze(ThemeVariant.Dark).Any(d => d.Message.Contains("candidate definitions")), "Ambiguous definitions missing.");
        Require(graph.Analyze(ThemeVariant.Light).Any(d => d.Message.Contains("fallback present")), "Fallback diagnostic missing.");
        Require(new ThemeTokenColors(graph).Resolve(Css("--a"), ThemeVariant.Dark).Color == null, "Cyclic color resolved.");
    }

    public static void CrossFileRename()
    {
        var folder = Path.GetFullPath("tokens-fixture");
        var palette = Path.Combine(folder, "palette.css");
        var entry = Path.Combine(folder, "entry.css");
        var graph = new ThemeTokenGraph([
            new(palette, "@define-color accent #6366F1;\r\n@define-color accent_hover @accent;\r\n"),
            new(entry, "@import \"palette.css\"; /* @accent */ button {color: @accent; content: '@accent'; background: url(@accent.svg);}")]);
        Require(graph.Imports.Single().ResolvedPath == palette, "Import not resolved.");
        var changes = graph.Rename(Gtk("accent"), "primary");
        Require(changes.Count == 2, "Rename did not include dependent source.");
        Require(changes.Single(c => c.Path == palette).After == "@define-color primary #6366F1;\r\n@define-color accent_hover @primary;\r\n", "Definition/ref rename or line endings wrong.");
        Require(changes.Single(c => c.Path == entry).After == "@import \"palette.css\"; /* @accent */ button {color: @primary; content: '@accent'; background: url(@accent.svg);}", "Unrelated text changed.");
    }

    public static void NamespaceAndCollision()
    {
        var graph = new ThemeTokenGraph([new("theme.scss", "$accent: #fff; @define-color accent #fff; :root { --accent: $accent; --b: var(--accent); } button {color: @accent;}")]);
        var renamed = graph.Rename(Css("--accent"), "--primary").Single().After;
        Require(renamed.Contains("--primary: $accent") && renamed.Contains("var(--primary)") && renamed.Contains("@accent"), "Namespaces not isolated.");
        Reject(() => graph.Rename(Css("--accent"), "--b"));
        Reject(() => graph.Rename(Gtk("accent"), "--bad"));
        Require(graph.Rename(Sass("$accent"), "$primary").Single().After.Contains("--accent: $primary"), "Sass variable reference rename failed.");
    }

    public static void UnsafeRename()
    {
        Reject(() => new ThemeTokenGraph([new("a.css", ":root { --a: #fff; } @supports (--a: #fff) { button {} }")]).Rename(Css("--a"), "--b"));
        Reject(() => new ThemeTokenGraph([new("a.css", "@import 'missing.css'; @define-color accent #fff;")]).Rename(Gtk("accent"), "primary"));
        Reject(() => new ThemeTokenGraph([new("a.css", ":root { --a: #fff; } button { color: var(--\\61); }")]).Rename(Css("--a"), "--b"));
        Reject(() => new ThemeTokenGraph([new("a.scss", "$a: #fff; button { $a: #000; color: $a; }")]).Rename(Sass("$a"), "$b"));
        Reject(() => new ThemeTokenGraph([new("a.scss", "$a_b: #fff; button { color: $a-b; }")]).Rename(Sass("$a_b"), "$c"));
        Reject(() => new ThemeTokenGraph([new("a.scss", "$a: #fff; @use 'mod'; button { color: mod.$a; }")]).Rename(Sass("$a"), "$b"));
    }

    public static void EditAndLink()
    {
        var graph = new ThemeTokenGraph([
            new("light.css", ":root { --base: #fff; --text: #000; }", ThemeVariant.Light),
            new("dark.css", ":root { --base: #000; --text: #fff; }", ThemeVariant.Dark)]);
        var definitions = graph.Find(Css("--text"));
        var changes = graph.SetValues(definitions, "#6366F1");
        Require(changes.Count == 2 && changes.All(c => c.After.Contains("--text: #6366F1")), "Batch update failed.");
        var linked = graph.Alias(definitions[0], Css("--base")).Single();
        Require(linked.After.Contains("--text: var(--base)"), "Alias not expressed in source.");
        var after = new ThemeTokenGraph(graph.Files.Select(f => f.Path == linked.Path ? f with { Text = linked.After } : f));
        Reject(() => after.Alias(after.Definitions(Css("--base"), ThemeVariant.Light).Single(), Css("--text")));
        Reject(() => graph.SetValues(definitions, "#fff; color: red"));
        var important = new ThemeTokenGraph([new("important.css", ":root { --base: #fff !important; }")]);
        Reject(() => important.SetValues(important.Find(Css("--base")), "#000"));
        var addition = graph.Add("dark.css", Css("--new"), "var(--base)").Single();
        Require(addition.After.Contains(":root { --new: var(--base); }"), "Token creation failed.");
    }

    public static void ColorContrast()
    {
        Require(ThemeColor.TryParse("#fff", out var white) && white.Hex == "#FFFFFF", "Shorthand color failed.");
        Require(ThemeColor.TryParse("#000", out var black) && Math.Abs(white.ContrastWith(black)!.Value - 21) < 0.0001, "Contrast ratio wrong.");
        Require(ThemeColor.TryParse("#1234", out var alpha) && alpha.Hex == "#11223344" && alpha.ContrastWith(white) == null, "Alpha contrast should be unknown.");
        var graph = new ThemeTokenGraph([new("a.css", ":root { --color: #fff; } button { --color: #000; }")]);
        Require(new ThemeTokenColors(graph).Resolve(Css("--color"), ThemeVariant.Light).Color == null, "Ambiguous color guessed.");
    }

    public static void TransactionPreflight()
    {
        var a = new SourceDocument("a.css", "@define-color accent #fff;");
        var b = new SourceDocument("b.css", "button {color: @accent;}");
        var docs = new Dictionary<string, SourceDocument> { [a.Path] = a, [b.Path] = b };
        var changes = new ThemeTokenGraph(docs.Values.Select(d => new ThemeTokenFile(d.Path, d.Text))).Rename(Gtk("accent"), "primary");
        b.Change(b.Text + " /* later edit */");
        Reject(() => ThemeTokenScope.Apply(changes, docs));
        Require(!a.IsDirty, "Partial application on stale source.");
        b.Undo();
        ThemeTokenScope.Apply(changes, docs);
        Require(a.IsDirty && b.IsDirty && a.Text.Contains("primary") && b.Text.Contains("@primary"), "Batch not applied.");
        a.Undo(); b.Undo();
        Require(!a.IsDirty && !b.IsDirty, "Per-document undo not preserved.");
    }

    public static void ScopeAndDiskConflict()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnome-designer-token-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var a = Path.Combine(root, "a.css");
            var b = Path.Combine(root, "b.scss");
            Directory.CreateDirectory(Path.Combine(root, "build"));
            File.WriteAllText(Path.Combine(root, "build", "ignored.css"), "");
            File.WriteAllText(a, "@define-color base #fff;");
            File.WriteAllText(b, "button {color: @base;}");
            var discovered = ThemeTokenScope.Discover(root, new List<string>());
            Require(discovered.Count == 2, "Build output not excluded.");
            var docs = discovered.ToDictionary(path => path, SourceDocument.Open);
            var changes = new ThemeTokenGraph(docs.Values.Select(d => new ThemeTokenFile(d.Path, d.Text))).Rename(Gtk("base"), "surface");
            File.AppendAllText(b, " /* external */");
            try { ThemeTokenScope.Apply(changes, docs); throw new Exception("Disk conflict accepted."); }
            catch (IOException) { }
            Require(docs.Values.All(d => !d.IsDirty), "Conflict partially changed documents.");
        }
        finally { Directory.Delete(root, true); }
    }
}
