using System.Text.Json;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>One bounded integer or enumerated desktop appearance setting.</summary>
public sealed record DesktopLayoutField(string Group, string Key, string Label, JsonElement Default, int? Min, int? Max, string[]? Choices);

/// <summary>Validates the versioned source contract shared with cooperating Shell extensions.</summary>
public sealed class DesktopLayoutContract
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private sealed record Definition(int Version, Dictionary<string, string> Groups, DesktopLayoutField[] Fields);
    private static readonly JsonElement Schema = LoadSchema();
    private static readonly Definition Spec = Schema.Deserialize<Definition>(Options)
        ?? throw new InvalidOperationException("Invalid desktop layout contract.");
    public const string FileName = "majoris-desktop-layout.json";
    public static IReadOnlyDictionary<string, string> Groups => Spec.Groups;
    public static IReadOnlyList<DesktopLayoutField> Fields => Spec.Fields;

    private static JsonElement LoadSchema()
    {
        using var stream = typeof(DesktopLayoutContract).Assembly.GetManifestResourceStream("DesktopLayoutContract.json")
            ?? throw new InvalidOperationException("Desktop layout contract is missing.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    /// <summary>Validate a transport-safe extension identifier before constructing filenames.</summary>
    public static bool IsUuid(string value) => value.Length <= 180 && Regex.IsMatch(value, @"\A[A-Za-z0-9._+-]+@[A-Za-z0-9._+-]+\z");

    /// <summary>Read an explicit extension contract without loading any extension code.</summary>
    public static string ExtensionUuid(string folder)
    {
        using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "metadata.json")));
        var uuid = metadata.RootElement.GetProperty("uuid").GetString() ?? "";
        if (!IsUuid(uuid) || !File.Exists(Path.Combine(folder, FileName)))
            throw new InvalidOperationException("The extension has no valid desktop layout contract.");
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "desktop-layout-contract.json")));
        if (!JsonElement.DeepEquals(Schema, contract.RootElement))
            throw new InvalidOperationException("The extension uses a different layout contract. Update its contract and consumer together.");
        return uuid;
    }

    /// <summary>Normalize a valid source document, filling omitted settings from the canonical defaults.</summary>
    public static Dictionary<string, Dictionary<string, JsonElement>> Parse(string text)
    {
        if (text.Length > 65536) throw new ArgumentException("Desktop layout document is too large.");
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version) ||
            !version.TryGetInt32(out var number) || number != Spec.Version || !root.TryGetProperty("settings", out var settings) ||
            settings.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Unsupported desktop layout document.");
        CheckKeys(root, ["schemaVersion", "settings"]);
        CheckKeys(settings, Spec.Groups.Keys);
        var result = new Dictionary<string, Dictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var group in Spec.Groups.Keys)
        {
            var fields = Spec.Fields.Where(field => field.Group == group).ToArray();
            var hasGroup = settings.TryGetProperty(group, out var values);
            if (hasGroup) CheckKeys(values, fields.Select(field => field.Key));
            result[group] = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                var value = hasGroup && values.TryGetProperty(field.Key, out var selected) ? selected : field.Default;
                var valid = field.Choices != null ? value.ValueKind == JsonValueKind.String && field.Choices.Contains(value.GetString(), StringComparer.Ordinal) :
                    value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var integer) && integer >= field.Min!.Value && integer <= field.Max!.Value;
                if (!valid) throw new ArgumentException($"Invalid desktop layout value: {group}.{field.Key}");
                result[group][field.Key] = value.Clone();
            }
        }
        return result;
    }

    private static void CheckKeys(JsonElement element, IEnumerable<string> allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new ArgumentException("Expected a desktop layout object.");
        var keys = allowed.ToHashSet(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!keys.Remove(property.Name)) throw new ArgumentException("Unknown or duplicate desktop layout property: " + property.Name);
        }
    }

    /// <summary>Serialize only validated values using the canonical schema.</summary>
    public static string Serialize(Dictionary<string, Dictionary<string, JsonElement>> settings)
    {
        var text = JsonSerializer.Serialize(new { schemaVersion = Spec.Version, settings }, Options);
        _ = Parse(text);
        return text + "\n";
    }
}
