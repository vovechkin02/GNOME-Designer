using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class ThemeProjectTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void InRepository(Action<string> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "theme-project-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); }
        finally { Directory.Delete(root, true); }
    }

    private static string Write(string root, string path, string text)
    {
        var file = Path.GetFullPath(path, root);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    public static void PackageDiscovery() => InRepository(root =>
    {
        var files = new[] { Write(root, "Majoris/gtk-3.0/gtk.css", ""), Write(root, "Majoris/gtk-4.0/gtk-dark.css", ""), Write(root, "Majoris/gtk-4.0/gtk-dark.scss", ""), Write(root, "Majoris/gnome-shell/gnome-shell.css", ""), Write(root, "Majoris/gdm/gdm.css", ""), Write(root, "Majoris/index.theme", "[Desktop Entry]\nName=Majoris Demo"), Write(root, "Other/gtk-3.0/gtk.css", "") };
        var sheets = ThemeProject.Discover(root, files);
        var packages = ThemeProject.Packages(root, sheets);
        Require(packages.Length == 2 && packages.Single(p => p.Name == "Majoris Demo").Sheets.Length == 4, "Theme package grouping failed.");
        Require(sheets.Single(s => s.Path.EndsWith("gtk-dark.scss")).Mode == ThemeEntryMode.Reference, "Generated CSS and Sass both activated.");
        Require(sheets.Single(s => s.Path.EndsWith("gdm.css")).Engine == ThemeEngine.Gdm, "GDM assignment missing.");
    });

    public static void ToolkitVariantAndOrder()
    {
        var theme = new ThemeProject { Enabled = true, Sheets = [new("dark.css", ThemeEngine.Gtk4, ThemeVariant.Dark, ThemeEntryMode.NativeBase), new("shared.css", ThemeEngine.SharedGtk, Mode: ThemeEntryMode.Overlay, Priority: 900), new("gtk.css", ThemeEngine.Gtk4, Mode: ThemeEntryMode.NativeBase), new("three.css", ThemeEngine.Gtk3, Mode: ThemeEntryMode.Overlay), new("shell.css", ThemeEngine.Shell, Mode: ThemeEntryMode.Overlay), new("ref.css", ThemeEngine.Gtk4)] };
        Require(theme.Entries(4, true).Select(s => s.Path).SequenceEqual(new[] { "dark.css", "shared.css" }), "Dark native base and overlay order incorrect.");
        Require(theme.Entries(4, false).Select(s => s.Path).SequenceEqual(new[] { "gtk.css", "shared.css" }), "Shared base fallback incorrect.");
        Require(theme.Entries(3, true).Select(s => s.Path).SequenceEqual(new[] { "shared.css", "three.css" }), "Toolkit exclusion failed.");
    }

    public static void InvalidProfile() => InRepository(root =>
    {
        Write(root, "gtk.css", "");
        var profile = new ThemeProject { Sheets = [new("gtk.css", ThemeEngine.Gtk4, Mode: ThemeEntryMode.NativeBase), new("gtk.css", ThemeEngine.Gtk4, Mode: ThemeEntryMode.NativeBase), new("../outside.css", ThemeEngine.Gtk3), new("absent.css", ThemeEngine.SharedGtk, Mode: ThemeEntryMode.NativeBase, Priority: 1001)] };
        var errors = profile.Validate(root);
        Require(errors.Any(e => e.Contains("Duplicate")) && errors.Any(e => e.Contains("Multiple native")) && errors.Any(e => e.Contains("Priority")) && errors.Any(e => e.Contains("outside.css")), "Unsafe or conflicting entry accepted.");
    });

    public static void DraftImportProvenance() => InRepository(root =>
    {
        var main = Write(root, "gtk.css", "@import 'nested/child.css';");
        var child = Write(root, "nested/child.css", "button { color: red; }");
        var drafts = new Dictionary<string, string>(SourcePaths.Comparer) { [child] = "button { color: blue; }" };
        var index = new CssSourceIndex([new(main, File.ReadAllText(main), Drafts: drafts)]);
        Require(index.Sources[child] == drafts[child], "Unsaved imported source was ignored.");
        Require(index.Rules.Single().Path == child && index.Rules.Single().Rule.Declarations.Single().Value == "blue", "Imported draft provenance incorrect.");
        Require(File.ReadAllText(child).Contains("red"), "Source modified by inspection.");
    });

    public static void CompiledSassNotMisrepresented()
    {
        var index = new CssSourceIndex([new("gtk.scss", "$accent: red; button { color: $accent; }", SassRoot: "root")]);
        Require(index.Rules.Count == 0 && index.Warnings.Any(w => w.Contains("no exact CSS source mapping")), "Sass source incorrectly modeled as compiled CSS.");
    }

    public static void ProfileRoundTrip()
    {
        var profile = new DesignerProject { Theme = new ThemeProject { Enabled = true, Gtk3Theme = "Adwaita", Gtk4Theme = "Majoris", Sheets = [new("gtk-4.0/gtk.css", ThemeEngine.Gtk4, Mode: ThemeEntryMode.NativeBase)] } };
        var restored = JsonSerializer.Deserialize<DesignerProject>(JsonSerializer.Serialize(profile))!;
        Require(restored.Theme.Enabled && restored.Theme.Installed(4) == "Majoris" && restored.Theme.Sheets.SequenceEqual(profile.Theme.Sheets), "Theme profile not restored.");
    }
}
