using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Representative data for disposable gallery scenes, independent of production application state.</summary>
public sealed record GallerySampleData(string Label = "Sample control", string Detail = "Representative content", string Placeholder = "Enter text…", string Items = "Documents\nPictures\nProjects", int Value = 60)
{
    [JsonIgnore]
    public string[] ItemList => Items.Replace("\r", "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(24).Select(s => s.Length > 512 ? s[..512] : s).ToArray();

    /// <summary>Returns a preset without modifying saved custom values.</summary>
    public static GallerySampleData Preset(string name) => name switch
    {
        "Long text" => new("A particularly long descriptive control label that may wrap or be truncated", "This longer description tests the available space and text wrapping when a translated interface needs additional room.", "Enter a very long search term or document name", "A long document filename with additional descriptive words.txt\nAnother exceptionally long folder name\nA third item with extended descriptive content", 60),
        "German" => new("Einstellungen speichern", "Änderungen übernehmen und zur vorherigen Ansicht zurückkehren", "Dokumente durchsuchen…", "Dokumente\nPersönliche Einstellungen\nProjektübersicht", 60),
        "Arabic (RTL)" => new("حفظ التغييرات", "إعدادات العرض والمظهر", "البحث في الملفات…", "المستندات\nالصور\nالمشاريع", 60),
        "Japanese" => new("設定を保存", "表示と外観の設定を変更します", "ファイルを検索…", "ドキュメント\n画像\nプロジェクト", 60),
        "Empty" => new("", "", "", "", 0),
        _ => new()
    };
}

/// <summary>A toolkit-specific fixture or an explicitly labeled bare native type.</summary>
public sealed record GalleryFixture(string Id, string Type, string Title, string Category, int Toolkit, string Description, string[] Variants, string[] States, string Scene, bool UsesItems, string Xml, bool Curated = true)
{
    public override string ToString() => $"{Title}  ·  {(Curated ? Category : "Bare native type")}";
}

/// <summary>Loads packaged visual fixtures and constructs safe, isolated GtkBuilder documents.</summary>
public static class ControlGallery
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> TextProperties = new(StringComparer.Ordinal) { "label", "title", "subtitle", "text", "placeholder-text", "description", "heading", "body", "button-label" };

    public static GalleryFixture[] Load(string path) => JsonSerializer.Deserialize<GalleryFixture[]>(File.ReadAllText(path), JsonOptions) ?? [];

    /// <summary>Includes all discovered widget types, without claiming bare constructors are curated fixtures.</summary>
    public static GalleryFixture[] Browse(IEnumerable<GalleryFixture> fixtures, IEnumerable<WidgetType> catalog, int toolkit, bool includeBare)
    {
        var available = catalog.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var curated = fixtures.Where(f => f.Toolkit == toolkit && available.Contains(f.Type)).ToArray();
        if (!includeBare) return curated.OrderBy(f => f.Category).ThenBy(f => f.Title).ToArray();
        var covered = curated.Select(f => f.Type).ToHashSet(StringComparer.Ordinal);
        return curated.Concat(available.Where(t => !covered.Contains(t)).Select(t => Bare(t, toolkit))).OrderBy(f => f.Category).ThenBy(f => f.Title).ToArray();
    }

    public static GalleryFixture Bare(string type, int toolkit)
    {
        var root = new XElement("interface", new XElement("requires", new XAttribute("lib", toolkit == 3 ? "gtk+" : "gtk"), new XAttribute("version", toolkit == 3 ? "3.24" : "4.0")), new XElement("object", new XAttribute("class", type), new XAttribute("id", "sample")));
        return new(type + "-bare", type, type, "Other native types", toolkit, "Bare native constructor; may require additional child objects or properties. No fixture or state coverage is claimed.", ["Default"], ["normal"], "", false, root.ToString(), false);
    }

    /// <summary>Searches labels, native type names, categories, descriptions and style classes.</summary>
    public static bool Matches(GalleryFixture fixture, string query, string category) =>
        (category == "All categories" || fixture.Category == category) && query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(term =>
            string.Join(" ", fixture.Title, fixture.Type, fixture.Category, fixture.Description, string.Join(" ", fixture.Variants)).Contains(term, StringComparison.OrdinalIgnoreCase));

    /// <summary>Replaces only complete, allowlisted text or numeric placeholders using XML APIs.</summary>
    public static string Build(GalleryFixture fixture, GallerySampleData data, string variant, string additionalClasses = "")
    {
        if (!fixture.Variants.Contains(variant, StringComparer.Ordinal)) throw new ArgumentException("Unsupported fixture style variant.");
        if (data.Value is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(data));
        var xml = XDocument.Parse(fixture.Xml, LoadOptions.PreserveWhitespace);
        var sample = xml.Descendants("object").Single(n => (string?)n.Attribute("id") == "sample");
        if ((string?)sample.Attribute("class") != fixture.Type) throw new FormatException("Fixture sample type does not match its catalog entry.");
        foreach (var element in xml.Descendants().Where(n => !n.HasElements))
        {
            var key = (string?)element.Attribute("name") ?? "";
            var textSlot = (element.Name == "property" && TextProperties.Contains(key)) || (element.Name == "attribute" && key == "label");
            if (textSlot)
            {
                element.Value = element.Value switch { "{{label}}" => data.Label, "{{detail}}" => data.Detail, "{{placeholder}}" => data.Placeholder, _ => element.Value };
            }
            else if (element.Name == "property" && key == "value" && element.Value == "{{value}}") element.Value = data.Value.ToString(CultureInfo.InvariantCulture);
            else if (element.Name == "property" && key == "fraction" && element.Value == "{{fraction}}") element.Value = (data.Value / 100.0).ToString(CultureInfo.InvariantCulture);
        }
        var extra = additionalClasses.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (extra.Length > 16 || extra.Any(name => !Regex.IsMatch(name, @"\A-?[A-Za-z_][A-Za-z0-9_-]{0,63}\z", RegexOptions.CultureInvariant)))
            throw new FormatException("Use up to 16 simple CSS class names separated by spaces (without dots).");
        var classes = (variant == "Default" ? extra : extra.Prepend(variant)).Distinct(StringComparer.Ordinal).ToArray();
        if (classes.Length > 0)
        {
            var style = sample.Element("style");
            if (style == null) { style = new XElement("style"); sample.Add(style); }
            foreach (var name in classes.Where(name => !style.Elements("class").Any(c => (string?)c.Attribute("name") == name)))
                style.Add(new XElement("class", new XAttribute("name", name)));
        }
        return xml.ToString(SaveOptions.DisableFormatting);
    }
}
