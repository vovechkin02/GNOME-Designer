using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class Program
{
    private static int Main()
    {
        var tests = new Action[] { XmlRoundTrip, UndoRedo, TemplatePreservation, GridLayout, MoveAndDuplicate, CssEdits, CssErrors, DesignValidation, ConflictDetection, BatchAndWrap, StyleCandidates, DesignCorrection, Gallery, Svg, ContainerPacking, AtomicLayout, GridSpans, SelectorAncestry, NativeManifest, ShellActorFrames, ShellStyleEdits, SvgEditorTests.PathCommands, SvgEditorTests.PathInvalid, SvgEditorTests.NodeMoves, SvgEditorTests.CurveSplit, SvgEditorTests.ArcSplit, SvgEditorTests.Transforms, SvgEditorTests.ViewportMapping, SvgEditorTests.ShapeEditing, SvgEditorTests.ExtendAndClose, SvgEditorTests.CopyReferences, ThemeTokenTests.LexicalIndex, ThemeTokenTests.VariantDependencies, ThemeTokenTests.CyclesAndMissing, ThemeTokenTests.CrossFileRename, ThemeTokenTests.NamespaceAndCollision, ThemeTokenTests.UnsafeRename, ThemeTokenTests.EditAndLink, ThemeTokenTests.ColorContrast, ThemeTokenTests.TransactionPreflight, ThemeTokenTests.ScopeAndDiskConflict, DockLayoutTests.Defaults, DockLayoutTests.TabMoves, DockLayoutTests.NestedSplits, DockLayoutTests.ProtectedDocument, DockLayoutTests.FloatingTrees, DockLayoutTests.ParkAndRestore, DockLayoutTests.Persistence, DockLayoutTests.RejectCorruption, DockLayoutTests.LegacyMigration, DockLayoutTests.RepeatedTransitions, LayoutAdapterTests.GridExactPlacement, LayoutAdapterTests.GridCollisions, LayoutAdapterTests.GridTracks, LayoutAdapterTests.BoundGridPreservation, LayoutAdapterTests.FixedCoordinates, LayoutAdapterTests.ComplexFixedPreservation, LayoutAdapterTests.NamedSlots, LayoutAdapterTests.WindowAndCenterSlots, LayoutAdapterTests.MoveNamedSlot, LayoutAdapterTests.StackPages, LayoutAdapterTests.NotebookPages, LayoutAdapterTests.ReparentPlacement, LayoutAdapterTests.StaleRevisionAndToolkit, CssCascadeTests.ProviderPrecedence, CssCascadeTests.SpecificityAndOrder, CssCascadeTests.Ancestors, CssCascadeTests.ExplicitInheritance, CssCascadeTests.SiblingsAndStructural, CssCascadeTests.ShorthandOrder, CssCascadeTests.UnsupportedAndConditional, CssCascadeTests.ImportsAndLocations, CssCascadeTests.CyclesAndMissingImports, CssCascadeTests.SafeSourceEdits, PreviewQualityTests.Gtk4Metadata, PreviewQualityTests.Gtk3Metadata, PreviewQualityTests.StaleAndBound, PreviewQualityTests.Contrast, PreviewQualityTests.AuditEvidence, PreviewQualityTests.DisplayMetadata, PreviewQualityTests.LabelRelations, NativeControlTests.Profiles, NativeControlTests.ManifestValidation, NativeControlTests.ToolbarLayout, SvgAdvancedTests.CurveBounds, SvgAdvancedTests.ArcBounds, SvgAdvancedTests.AlignTransformed, SvgAdvancedTests.EqualSpacing, SvgAdvancedTests.NumericBounds, SvgAdvancedTests.AtomicTransform, SvgAdvancedTests.GradientBox, SvgAdvancedTests.GradientUserSpace, SvgAdvancedTests.GradientRadialStops, SvgAdvancedTests.GradientSafety, SvgAdvancedTests.BooleanMerge, SvgAdvancedTests.BooleanEmptyAndInvalid, SvgAdvancedTests.BooleanSafety, SpecializedLayoutTests.LabelSlots, SpecializedLayoutTests.MenuAndFlapSlots, SpecializedLayoutTests.AssistantPages, SpecializedLayoutTests.NotebookActionSlots, SpecializedLayoutTests.ResponsiveAndCarousel, SpecializedLayoutTests.UnequalNativeTracks, SpecializedLayoutTests.NativeSpanRtlAndUnknown, SpecializedLayoutTests.DynamicLayoutFields, CssAdvancedTests.Negation, CssAdvancedTests.NativeNodes, CssAdvancedTests.Shorthands, CssAdvancedTests.TransitionLists, CssAdvancedTests.ScopedVariables, CssAdvancedTests.VariableSafety, CssAdvancedTests.NamedColorImports, CssAdvancedTests.Utf8Provenance, AdvancedQualityTests.PixelMapping, AdvancedQualityTests.AtspiProtocol, AdvancedQualityTests.FocusProtocol };
        var failed = 0;
        foreach (var test in tests)
        {
            try { test(); Console.WriteLine($"PASS {test.Method.Name}"); }
            catch (Exception e) { failed++; Console.Error.WriteLine($"FAIL {test.Method.Name}: {e.Message}"); }
        }
        Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed");
        return failed == 0 ? 0 : 1;
    }

    private static void ShellActorFrames()
    {
        var actor = new ShellActor("stage/0", "panel", "Panel", "panel-button bad:class", "hover focus", 15, 30, 40, 20, true, true, []);
        var hidden = new ShellActor("stage/1", "hidden", "Actor", "", "", 10, 20, 5, 5, true, false, []);
        var root = new ShellActor("stage", "", "Stage", "", "", 10, 20, 100, 80, true, true, [actor, hidden]);
        var frame = new ShellFrame(1, 1, 100, 80, 10, 20, "png", root, 1, 1, "", "desktop", 1, "");
        var parsed = ShellFrame.Parse(System.Text.Json.JsonSerializer.Serialize(frame, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        var bounds = parsed.ToRenderFrame().Widgets;
        Require(bounds.Length == 2 && bounds[1].X == 5 && bounds[1].Y == 10, "Shell geometry or hidden actor filtering failed.");
        Require(actor.Selectors().Contains(".panel-button:hover") && actor.Selectors().Contains("#panel:focus") && !actor.Selectors().Contains(".bad:class"), "Unsafe or missing selector candidates.");
        var duplicate = frame with { Root = root with { Children = [actor, actor] } };
        try
        {
            _ = ShellFrame.Parse(System.Text.Json.JsonSerializer.Serialize(duplicate));
            throw new Exception("Duplicate actor key was accepted.");
        }
        catch (FormatException) { }
    }

    private static void ShellStyleEdits()
    {
        var original = "/* keep */\n#panel {color: white;}\n@media (test) { #panel { color: red; } }";
        var source = new SourceDocument("gnome-shell.css", original);
        var stylesheet = new Stylesheet(source);
        stylesheet.SetSelectorDeclaration("#panel", "color", "#6366F1");
        Require(source.Text.Contains("#panel {color: #6366F1;}") && source.Text.Contains("color: red;"), "Unconditional rule edit changed the wrong rule.");
        source.Undo();
        Require(source.Text == original, "Shell rule edit did not undo atomically.");
        stylesheet.SetSelectorDeclaration(".panel-button:hover", "border-radius", "8px");
        Require(source.Text.Contains(".panel-button:hover") && source.Text.Contains("border-radius: 8px;"), "Shell rule creation failed.");
        source.Undo();
        Require(source.Text == original, "Shell rule creation did not undo atomically.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static SourceDocument Sample() => new("test.ui", """
        <?xml version="1.0" encoding="UTF-8"?>
        <interface>
          <!-- Preserve this comment -->
          <requires lib="gtk" version="4.0"/>
          <object class="GtkBox" id="box">
            <child><object class="GtkButton" id="button"><property name="label" translatable="yes">Hello</property><signal name="clicked" handler="on_clicked"/></object></child>
            <child><object class="GtkGrid" id="grid"/></child>
          </object>
        </interface>
        """);

    private static void XmlRoundTrip()
    {
        var source = Sample();
        var original = source.Text;
        var ui = new UiDocument(source);
        Require(source.Text == original, "Reading altered source.");
        ui.Set(ui.Objects[1], "label", "Hello & goodbye");
        Require(source.Text.Contains("Hello &amp; goodbye"), "Text escaping failed.");
        Require(source.Text.Contains("on_clicked") && source.Text.Contains("Preserve this comment") && source.Text.Contains("translatable=\"yes\""), "Unedited content was lost.");
        Require(UiDocument.Get(new UiDocument(source).Objects[1], "label") == "Hello & goodbye", "Semantic round trip failed.");
    }

    private static void UndoRedo()
    {
        var source = Sample();
        var original = source.Text;
        var ui = new UiDocument(source);
        ui.Set(ui.Objects[1], "label", "changed");
        var edited = source.Text;
        source.Undo(); Require(source.Text == original && !source.IsDirty, "Undo failed.");
        source.Redo(); Require(source.Text == edited && source.IsDirty, "Redo failed.");
    }

    private static void TemplatePreservation()
    {
        var source = new SourceDocument("template.ui", "<interface><template class=\"MyWidget\" parent=\"GtkBox\"><property name=\"spacing\">8</property><property name=\"visible\" bind-source=\"model\" bind-property=\"visible\"/></template></interface>");
        var ui = new UiDocument(source);
        ui.Set(ui.Objects[0], "spacing", "16");
        Require(source.Text.Contains("class=\"MyWidget\"") && source.Text.Contains("bind-source"), "Template metadata lost.");
        try { ui.Set(ui.Objects[0], "visible", "true"); throw new Exception("Bound property was overwritten."); } catch (InvalidOperationException) { }
    }

    private static void GridLayout()
    {
        foreach (var version in new[] { 3, 4 })
        {
            var source = new SourceDocument("grid.ui", $"<interface><requires lib=\"{(version == 3 ? "gtk+" : "gtk")}\" version=\"{version}.0\"/><object class=\"GtkGrid\" id=\"grid\"/></interface>");
            var ui = new UiDocument(source);
            var key = ui.Add("GtkButton", ui.Objects[0]);
            ui.SetLayout(ui.FindKey(key)!, version == 3 ? "left-attach" : "column", "2");
            Require(source.Text.Contains(version == 3 ? "<packing>" : "<layout>"), "Incorrect layout wrapper.");
            Require(source.Text.Contains(version == 3 ? "name=\"left-attach\">2" : "name=\"column\">2"), "Grid position missing.");
        }
    }

    private static void MoveAndDuplicate()
    {
        var source = Sample();
        var ui = new UiDocument(source);
        var copy = ui.FindKey(ui.Duplicate(ui.Objects[1]))!;
        Require(UiDocument.IdOf(copy) != "button", "Duplicate ID.");
        var grid = ui.Objects.First(n => UiDocument.IdOf(n) == "grid");
        var moved = ui.FindKey(ui.Reparent(copy, grid))!;
        Require(UiDocument.ParentOf(moved) == grid, "Reparent failed.");
        Require(ui.Objects.Select(UiDocument.IdOf).Distinct().Count() == ui.Objects.Count, "Duplicate identifiers.");
    }

    private static void CssEdits()
    {
        var source = new SourceDocument("theme.css", "/* keep */\n@define-color accent #123456;\nbutton:hover { color: @accent; background-image: url(\"a;b.svg\"); padding: 4px; }\n@media (prefers-color-scheme: dark) { button {color: white;} }");
        var css = new Stylesheet(source);
        Require(css.Rules.Count == 2 && css.Rules[0].Declarations.Count == 3, "CSS rule scanning failed.");
        css.Set(css.Tokens[0], "#6366F1");
        css.Set(css.Rules[0].Declarations[2], "8px");
        css.AddDeclaration(css.Rules[0], "border-radius", "8px");
        Require(source.Text.Contains("/* keep */") && source.Text.Contains("a;b.svg") && source.Text.Contains("padding: 8px") && source.Text.Contains("#6366F1"), "CSS edits lost source.");
    }

    private static void CssErrors()
    {
        try { _ = new Stylesheet(new SourceDocument("broken.css", "button {color: red;")).Rules; throw new Exception("Unclosed rule accepted."); } catch (FormatException) { }
    }

    private static void DesignValidation()
    {
        var source = new SourceDocument("theme.css", "button { padding: 13px; border-radius: 5px; transition-duration: 170ms; }");
        Require(new DesignRules().Check(source).Count() == 3, "Expected three design warnings.");
    }

    private static void BatchAndWrap()
    {
        var source = Sample(); var ui = new UiDocument(source);
        ui.SetMany(["n1", "n2"], "margin-top", "8");
        Require(ui.Objects.Skip(1).All(n => UiDocument.Get(n, "margin-top") == "8"), "Batch edit failed.");
        var key = ui.Wrap(["n1", "n2"], "vertical");
        var group = ui.FindKey(key)!;
        Require(group.Elements("child").Count() == 2 && UiDocument.Get(group, "orientation") == "vertical", "Wrap failed.");
        Require(source.Text.Contains("on_clicked"), "Signal lost.");
        source.Undo(); Require(!source.Text.Contains("id=\"group\""), "Wrap undo failed.");
    }

    private static void StyleCandidates()
    {
        var sheet = new SourceDocument("theme.css", "button {color: red;} .primary {color: @accent;} button.primary:hover {color: blue;} box button {color: black;}");
        var results = CssInspection.Find([sheet], "button", "", ["primary"], ["hover"]);
        Require(results.Count == 3 && results[0].Value == "blue", "Candidate ordering failed.");
        Require(CssInspection.References([sheet], "accent").Count == 1, "Token reference failed.");
    }

    private static void DesignCorrection()
    {
        var sheet = new SourceDocument("theme.css", "button {padding: 13px 3px; border-radius: 5px; transition-duration: 170ms; margin: calc(3px + 5px);}");
        var original = sheet.Text;
        new DesignRules().Correct(sheet);
        Require(sheet.Text.Contains("padding: 16px 2px") && sheet.Text.Contains("border-radius: 8px") && sheet.Text.Contains("128ms") && sheet.Text.Contains("calc(3px + 5px)"), "Correction failed.");
        sheet.Undo(); Require(sheet.Text == original, "Correction must be one undo step.");
    }

    private static void Gallery()
    {
        var source = new SourceDocument("gallery.ui", GalleryDocuments.Matrix("GtkButton", false));
        var document = new UiDocument(source);
        Require(document.Objects.Count(n => UiDocument.IdOf(n).StartsWith("sample_")) == 6, "Gallery variants missing.");
    }

    private static void Svg()
    {
        Require(SvgDocument.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"8\"/></svg>").Root != null, "SVG parse failed.");
        try { SvgDocument.Parse("<!DOCTYPE svg><svg/>"); throw new Exception("DTD accepted."); } catch (System.Xml.XmlException) { }
    }

    private static void ContainerPacking()
    {
        var source = new SourceDocument("legacy.ui", "<interface><requires lib=\"gtk+\" version=\"3.24\"/><object class=\"GtkFixed\" id=\"fixed\"><child><object class=\"GtkButton\" id=\"button\"/></child></object></interface>");
        var ui = new UiDocument(source);
        ui.SetLayout(ui.Objects[1], "x", "-20");
        Require(source.Text.Contains("<packing>"), "GTK3 packing missing.");
        Require(ui.GetLayout(ui.Objects[1], ui.LayoutFields(ui.Objects[1])[0]) == "-20", "Fixed coordinate not retained.");
        var original = source.Text;
        try { ui.SetLayout(ui.Objects[1], "column", "2"); throw new Exception("Unsupported property accepted."); } catch (ArgumentException) { }
        Require(source.Text == original, "Invalid edit changed source.");
    }

    private static void AtomicLayout()
    {
        var source = Sample(); var ui = new UiDocument(source); var original = source.Text;
        ui.SetProperties(ui.Objects[1], new Dictionary<string, string> { ["width-request"] = "80", ["height-request"] = "32" });
        source.Undo(); Require(source.Text == original, "Resize must be one undo step.");
        ui = new UiDocument(source);
        var key = ui.Wrap(["n1", "n2"], "vertical");
        var wrapped = source.Text;
        ui.Unwrap(ui.FindKey(key)!);
        Require(ui.Objects.Count == 3 && source.Text.Contains("on_clicked"), "Unwrap lost widgets or signals.");
        source.Undo(); Require(source.Text == wrapped, "Unwrap undo failed.");
    }

    private static void GridSpans()
    {
        var source = new SourceDocument("grid.ui", "<interface><object class=\"GtkGrid\"><child><object class=\"GtkButton\"><layout><property name=\"row\">2</property><property name=\"row-span\">3</property></layout></object></child></object></interface>");
        var ui = new UiDocument(source);
        var key = ui.Add("GtkLabel", ui.Objects[0]);
        Require(ui.GetLayout(ui.FindKey(key)!, ui.LayoutFields(ui.FindKey(key)!)[1]) == "5", "Insertion overlaps a spanning grid child.");
    }

    private static void SelectorAncestry()
    {
        var sheet = new SourceDocument("theme.css", "window .group > button.primary:hover {color: red;} window > button {color: blue;} .group {font-size: 14px; padding: 4px;} @media (prefers-color-scheme: dark) {button {color: white;}} @keyframes pulse {from {color: black;}}");
        CssNode[] nodes = [new("button", "", ["primary"], ["hover"]), new("box", "", ["group"], []), new("window", "", [], [])];
        var rows = CssInspection.Find([sheet], nodes);
        Require(rows.Any(r => r.Value == "red" && !r.Inherited), "Descendant / child selector failed.");
        Require(!rows.Any(r => r.Value == "blue" || r.Property == "padding" || r.Value == "black"), "Incorrect direct or inherited match.");
        Require(rows.Any(r => r.Property == "font-size" && r.Inherited) && rows.Any(r => r.Value == "white" && r.Context.StartsWith("@media")), "Inheritance or conditional context missing.");
    }

    private static void NativeManifest()
    {
        NativeControl.Validate([new("Example", "1.0", ["Widget"], 4)]);
        try { NativeControl.Validate([new("Example", "1.0", [], 4)]); throw new Exception("Empty classes accepted."); } catch (FormatException) { }
    }

    private static void ConflictDetection()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ui");
        try
        {
            File.WriteAllText(path, Sample().Text);
            var doc = SourceDocument.Open(path);
            var bytes = File.ReadAllBytes(path);
            doc.Save();
            Require(bytes.SequenceEqual(File.ReadAllBytes(path)), "No-op save changed bytes.");
            doc.Change("changed");
            File.WriteAllText(path, "external");
            try { doc.Save(); throw new Exception("External edit was overwritten."); } catch (IOException) { }
            Require(File.ReadAllText(path) == "external", "External content lost.");
        }
        finally { File.Delete(path); }
    }
}
