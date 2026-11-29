using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class DesktopLayoutTests
{
    private const string Empty = "{\"schemaVersion\":1,\"settings\":{}}";

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void DefaultsAndRoundTrip()
    {
        var values = DesktopLayoutContract.Parse(Empty);
        Require(values.Count == 5 && values.Values.Sum(group => group.Count) == DesktopLayoutContract.Fields.Count, "Incomplete contract defaults.");
        Require(values["notifications"]["anchor"].GetString() == "top-right", "Incorrect default anchor.");
        Require(values["topBar"]["height"].GetInt32() == 30, "Incorrect default bar height.");
        var serialized = DesktopLayoutContract.Serialize(values);
        Require(DesktopLayoutContract.Serialize(DesktopLayoutContract.Parse(serialized)) == serialized, "Unstable round-trip.");
    }

    public static void RejectInvalidValues()
    {
        foreach (var text in new[]
        {
            "{\"schemaVersion\":2,\"settings\":{}}",
            "{\"schemaVersion\":1,\"settings\":{\"home\":{\"columns\":0}}}",
            "{\"schemaVersion\":1,\"settings\":{\"dock\":{\"edge\":\"invalid\"}}}",
            "{\"schemaVersion\":1,\"settings\":{\"dock\":{\"iconSize\":\"48\"}}}",
            "{\"schemaVersion\":1,\"settings\":{\"dock\":{\"gap\":2,\"gap\":4}}}",
            "{\"schemaVersion\":1,\"settings\":{\"dock\":{\"script\":\"invalid\"}}}"
        })
        {
            try { _ = DesktopLayoutContract.Parse(text); throw new Exception("Invalid input accepted."); }
            catch (ArgumentException) { }
        }
    }

    public static void PartialAndTypedEdit()
    {
        var values = DesktopLayoutContract.Parse("{\"schemaVersion\":1,\"settings\":{\"home\":{\"columns\":6}}}");
        Require(values["home"]["columns"].GetInt32() == 6 && values["dock"]["iconSize"].GetInt32() == 48, "Defaults not preserved.");
        values["dock"]["edge"] = JsonSerializer.SerializeToElement("left");
        Require(DesktopLayoutContract.Parse(DesktopLayoutContract.Serialize(values))["dock"]["edge"].GetString() == "left", "Edit did not round-trip.");
        values["dock"]["edge"] = JsonSerializer.SerializeToElement("unsupported");
        try { _ = DesktopLayoutContract.Serialize(values); throw new Exception("Invalid edit serialized."); }
        catch (ArgumentException) { }
    }

    public static void IdentityAndSourceConflict()
    {
        Require(DesktopLayoutContract.IsUuid("demo@majoris.local") && !DesktopLayoutContract.IsUuid("../demo@majoris.local"), "Unsafe extension identity.");
        var folder = Path.Combine(Path.GetTempPath(), "gnome-designer-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, DesktopLayoutContract.FileName);
            File.WriteAllText(path, Empty);
            var document = SourceDocument.Open(path);
            var values = DesktopLayoutContract.Parse(document.Text);
            values["home"]["columns"] = JsonSerializer.SerializeToElement(8);
            var draft = DesktopLayoutContract.Serialize(values);
            Require(File.ReadAllText(path) == Empty, "Draft modified source.");
            document.Change(draft);
            document.Save();
            Require(File.ReadAllText(path) == draft, "Source not persisted.");
            File.WriteAllText(path, Empty);
            document.Change(draft + " ");
            try { document.Save(); throw new Exception("External modification overwritten."); }
            catch (IOException) { }
            Require(File.ReadAllText(path) == Empty, "External source lost.");
        }
        finally { Directory.Delete(folder, true); }
    }
}
