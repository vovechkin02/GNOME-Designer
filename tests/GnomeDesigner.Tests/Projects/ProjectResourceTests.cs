using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class ProjectResourceTests
{
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void WithProject(Action<string> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "designer-project-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { test(root); } finally { Directory.Delete(root, true); }
    }

    public static void Discovery() => WithProject(root =>
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllText(Path.Combine(root, "data", "logo.svg"), "<svg/>");
        File.WriteAllText(Path.Combine(root, "app.gresource.xml"), "<gresources><gresource prefix='/app'><file alias='icons/logo.svg'>logo.svg</file></gresource></gresources>");
        File.WriteAllText(Path.Combine(root, "meson.build"), "gnome.compile_resources('app', 'app.gresource.xml', source_dir: 'data')");
        File.WriteAllText(Path.Combine(root, "window.ui"), "<interface><object class='GtkImage'><property name='resource'>/app/icons/logo.svg</property></object></interface>");
        var index = ProjectResources.Discover(root);
        Require(index.Entries.Single().File == Path.Combine(root, "data", "logo.svg"), "Meson source_dir was not resolved.");
        Require(index.Entries.Single().Uri == "/app/icons/logo.svg" && index.ResourceIconDirectories.Single() == "/app/icons", "Alias/prefix missing.");
        Require(index.References.Single().Value.Single() == "/app/icons/logo.svg", "Resource reference missing.");
    });

    public static void InvalidPaths() => WithProject(root =>
    {
        foreach (var path in new[] { "../escape", "C:/other", "/absolute" })
        {
            try { _ = ProjectResources.LocalPath(root, path); throw new Exception("Unsafe path accepted."); }
            catch (InvalidOperationException) { }
        }
    });

    public static void ManifestEditing()
    {
        var source = new SourceDocument("app.gresource.xml", "<gresources><!--keep--><gresource prefix='/app'><file alias='old'>a.svg</file></gresource></gresources>");
        var original = source.Text; var manifest = new ResourceManifest(source);
        manifest.Add("/app", "b.svg", "new", true, "xml-stripblanks");
        Require(source.Text.Contains("<!--keep-->") && source.Text.Contains("compressed=\"true\""), "Metadata lost.");
        manifest.Update(1, "/app", "c.svg", "new", false, ""); Require(source.Text.Contains("c.svg") && !source.Text.Contains("b.svg"), "Incorrect update.");
        manifest.Remove(1); Require(source.Text.Contains("a.svg") && !source.Text.Contains("c.svg"), "Incorrect removal.");
        source.Undo(); source.Undo(); source.Undo(); Require(source.Text == original, "Undo failed.");
    }

    public static void Recovery() => WithProject(root =>
    {
        var path = Path.Combine(root, "window.ui"); File.WriteAllText(path, "saved");
        var doc = SourceDocument.Open(path); doc.Change("draft");
        var session = ProjectSession.Capture([doc], doc, true);
        var restored = ProjectSession.Restore(session.Documents[0]);
        Require(restored.IsDirty && restored.Path == path && restored.Text == "draft", "Unchanged draft not restored.");
        File.WriteAllText(path, "outside edit");
        var conflict = ProjectSession.Restore(session.Documents[0]);
        Require(!Path.IsPathRooted(conflict.Path) && conflict.Text == "draft" && File.ReadAllText(path) == "outside edit", "Conflict was not isolated.");
        Require(ProjectSession.Capture([doc], doc, false).Documents[0].Text == null, "Clean shutdown retained discarded draft.");
    });

    public static void ReloadSafety() => WithProject(root =>
    {
        var path = Path.Combine(root, "test.css"); File.WriteAllText(path, "first"); var doc = SourceDocument.Open(path);
        File.WriteAllText(path, "second"); doc.Reload(); Require(doc.Text == "second" && !doc.IsDirty && !doc.CanUndo, "Clean reload failed.");
        doc.Change("draft"); try { doc.Reload(); throw new Exception("Dirty reload accepted."); } catch (InvalidOperationException) { }
        Require(doc.Text == "draft", "Dirty draft lost.");
    });

    public static void Persistence() => WithProject(root =>
    {
        var path = Path.Combine(root, "profile.json"); var profile = new DesignerProject { AutoResources = true, IconTheme = "Majoris", SourceDirectories = new() { ["app.gresource.xml"] = ["data"] } };
        ProjectStorage.Write(path, profile); var restored = ProjectStorage.Read<DesignerProject>(path)!;
        Require(restored.AutoResources && restored.IconTheme == "Majoris" && restored.SourceDirectories["app.gresource.xml"].Single() == "data", "Profile persistence failed.");
        Require(Directory.GetFiles(root).Length == 1, "Temporary profile left behind.");
    });
}
