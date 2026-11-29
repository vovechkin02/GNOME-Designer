using System.Text.Json;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class ControlGalleryTests
{
    private static GalleryFixture[] Fixtures() => ControlGallery.Load(Path.Combine(AppContext.BaseDirectory, "gallery", "catalog.json"));
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    public static void CatalogCoverage()
    {
        var entries = Fixtures();
        Require(entries.Length >= 100 && entries.Select(f => f.Id).Distinct().Count() == entries.Length, "Missing or duplicate fixture IDs.");
        foreach (var entry in entries)
        {
            Require(entry.Curated && (entry.Toolkit is 3 or 4) && entry.Variants.Contains("Default") && entry.States.Contains("normal"), "Invalid fixture metadata.");
            foreach (var variant in entry.Variants)
            {
                var xml = XDocument.Parse(ControlGallery.Build(entry, GallerySampleData.Preset("German"), variant));
                Require(!xml.ToString().Contains("{{"), "Unresolved fixture placeholder.");
                var sample = xml.Descendants("object").Single(n => (string?)n.Attribute("id") == "sample");
                if (variant != "Default") Require(sample.Descendants("class").Any(n => (string?)n.Attribute("name") == variant), "Style was not applied.");
            }
        }
    }
    public static void SafeValues()
    {
        var fixture = Fixtures().First(f => f.Type == "GtkButton" && f.Toolkit == 3);
        var data = new GallerySampleData("<object id='injection'/> & {{detail}}", "unused");
        var xml = XDocument.Parse(ControlGallery.Build(fixture, data, "flat", "majoris-button flat"));
        Require(xml.Descendants("object").Count() == 1, "Text injected a widget.");
        Require(xml.Descendants("property").Single(p => (string?)p.Attribute("name") == "label").Value == data.Label, "Sample text was recursively substituted.");
        Require(xml.Descendants("class").Count() == 2, "Duplicate class or missing custom class.");
        try { ControlGallery.Build(fixture, data, "Default", "button:hover"); throw new Exception("Unsafe class accepted."); } catch (FormatException) { }
    }
    public static void NativeCatalogFiltering()
    {
        var native = new[] { new WidgetType("GtkButton", "GtkWidget", []), new WidgetType("GtkExample", "GtkWidget", []) };
        var items = ControlGallery.Browse(Fixtures(), native, 4, true);
        Require(items.All(f => f.Toolkit == 4 && (f.Type == "GtkButton" || f.Type == "GtkExample")), "Undiscovered or mismatched toolkit type.");
        Require(items.Single(f => f.Type == "GtkExample").Curated == false, "Bare type claimed as curated.");
        Require(ControlGallery.Browse(Fixtures(), native, 4, false).All(f => f.Curated), "Bare filtering failed.");
        Require(items.Any(f => ControlGallery.Matches(f, "button flat", "Buttons")), "Class search failed.");
        Require(!items.Any(f => ControlGallery.Matches(f, "button", "Majoris")), "Category filter failed.");
    }
    public static void ModelAndPresets()
    {
        var data = GallerySampleData.Preset("Arabic (RTL)");
        Require(data.ItemList.Length == 3 && data.Label.Contains('ح'), "Missing localization data.");
        Require(GallerySampleData.Preset("Empty").ItemList.Length == 0, "Empty data replaced with defaults.");
        var bounded = new GallerySampleData(Items: string.Join("\n", Enumerable.Repeat(new string('x', 600), 30)));
        Require(bounded.ItemList.Length == 24 && bounded.ItemList.All(i => i.Length == 512), "Model limits failed.");
        var progress = Fixtures().First(f => f.Type == "GtkProgressBar");
        var xml = XDocument.Parse(ControlGallery.Build(progress, new GallerySampleData(Value: 25), "Default"));
        Require(xml.Descendants("property").Any(p => (string?)p.Attribute("name") == "fraction" && p.Value == "0.25"), "Invariant fraction failed.");
    }
    public static void ProfilePersistence()
    {
        var profile = new DesignerProject { GalleryData = GallerySampleData.Preset("Japanese") };
        var restored = JsonSerializer.Deserialize<DesignerProject>(JsonSerializer.Serialize(profile));
        Require(restored?.GalleryData == profile.GalleryData, "Gallery data was not preserved.");
        Require(JsonSerializer.Deserialize<DesignerProject>("{}")?.GalleryData == new GallerySampleData(), "Old project profile defaults failed.");
    }
}
