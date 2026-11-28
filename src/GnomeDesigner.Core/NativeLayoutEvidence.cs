using System.Globalization;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Native scalar layout-child metadata, separate from ordinary widget properties.</summary>
public sealed record NativeLayoutField(string Name, string Type, string Default, string Description, bool Writable,
    string[] Choices, string Minimum = "", string Maximum = "", bool ConstructOnly = false, string Observed = "")
{
    public bool Editable => Writable && !ConstructOnly && (Type is "gboolean" or "gint" or "guint" or "glong" or "gulong" or "gint64" or "guint64" or "gfloat" or "gdouble" or "gchararray" || Choices.Length > 0);

    public void Validate(string value)
    {
        if (!Editable) throw new InvalidOperationException("The native layout property is read-only or unsupported.");
        if (Type == "gboolean" && value is not ("true" or "false")) throw new ArgumentException("Expected true or false.");
        if (Choices.Length > 0 && !Choices.Contains(value, StringComparer.Ordinal)) throw new ArgumentException("Unknown layout enumeration value.");
        if (Type is "gint" or "guint" or "glong" or "gulong" or "gint64" or "guint64")
        {
            if (!decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ||
                (Type is "guint" or "gulong" or "guint64") && number < 0 ||
                decimal.TryParse(Minimum, NumberStyles.Integer, CultureInfo.InvariantCulture, out var min) && number < min ||
                decimal.TryParse(Maximum, NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) && number > max)
                throw new ArgumentException("Layout integer is outside the native property range.");
        }
        else if (Type is "gfloat" or "gdouble")
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) ||
                double.TryParse(Minimum, NumberStyles.Float, CultureInfo.InvariantCulture, out var min) && number < min ||
                double.TryParse(Maximum, NumberStyles.Float, CultureInfo.InvariantCulture, out var max) && number > max)
                throw new ArgumentException("Layout number is outside the native property range.");
        }
    }
}

public sealed record NativeLayoutEvidence(string ManagerType, string ChildType, NativeLayoutField[] Properties, string ParentKey);

public sealed partial class UiDocument
{
    /// <summary>Only edit an existing ordinary GTK4 child with native evidence from its own parent.</summary>
    public IReadOnlyList<NativeLayoutField> NativeLayoutFields(XElement node, NativeLayoutEvidence evidence)
    {
        if (IsGtk3 || node.Document != xml || node.Parent?.Name != "child" || node.Parent.HasAttributes ||
            ParentOf(node) is not { } parent || KeyOf(parent) != evidence.ParentKey ||
            string.IsNullOrEmpty(evidence.ManagerType) || string.IsNullOrEmpty(evidence.ChildType) ||
            node.Element("layout") == null) return [];
        try
        {
            var host = LayoutHost(node);
            var reserved = LayoutFields(node).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            return evidence.Properties.Where(f => f.Name is not ("layout-manager" or "child-widget") &&
                !string.IsNullOrWhiteSpace(f.Name) && !reserved.Contains(f.Name) && IsScalarLayout(host, f.Name)).ToArray();
        }
        catch (InvalidOperationException) { return []; }
    }

    public string GetNativeLayout(XElement node, NativeLayoutField field) => ScalarLayout(LayoutHost(node), field.Name) ?? field.Observed;

    public void SetNativeLayout(XElement node, NativeLayoutEvidence evidence, string name, string value)
    {
        if (source.Text != snapshot) throw new InvalidOperationException("Refresh the stale layout document before editing.");
        var field = NativeLayoutFields(node, evidence).FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException("No matching native layout property.");
        field.Validate(value);
        SetValue(LayoutHost(node)!, name, value);
        Commit();
    }
}
