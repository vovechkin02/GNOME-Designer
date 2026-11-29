using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Toolkit-specific child layout storage and coordinate encoding strategy.</summary>
internal abstract class ChildLayoutStrategy
{
    private static readonly ChildLayoutStrategy Gtk3 = new PackingLayoutStrategy();
    private static readonly ChildLayoutStrategy Gtk4 = new ObjectLayoutStrategy();

    public static ChildLayoutStrategy ForToolkit(bool gtk3) => gtk3 ? Gtk3 : Gtk4;
    public abstract string WrapperName { get; }
    public abstract XElement Owner(XElement node, XElement wrapper);
    public abstract IReadOnlyList<string> GridNames { get; }
    public abstract bool ReadFixed(Func<string, string?> read, out int x, out int y);
    public abstract void WriteFixed(Action<string, string> write, int x, int y);

    protected static int ReadInteger(string? text, string name, int fallback = 0)
        => text == null ? fallback : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value : throw new FormatException($"Invalid layout integer: {name}.");

    private sealed class PackingLayoutStrategy : ChildLayoutStrategy
    {
        public override string WrapperName => "packing";
        public override XElement Owner(XElement node, XElement wrapper) => wrapper;
        public override IReadOnlyList<string> GridNames { get; } = Array.AsReadOnly(new[] { "left-attach", "top-attach", "width", "height" });

        public override bool ReadFixed(Func<string, string?> read, out int x, out int y)
        {
            x = ReadInteger(read("x"), "x");
            y = ReadInteger(read("y"), "y");
            return true;
        }

        public override void WriteFixed(Action<string, string> write, int x, int y)
        {
            write("x", x.ToString(CultureInfo.InvariantCulture));
            write("y", y.ToString(CultureInfo.InvariantCulture));
        }
    }

    private sealed class ObjectLayoutStrategy : ChildLayoutStrategy
    {
        private static readonly Regex Translation = new(@"^translate\(\s*(-?\d+)\s*,\s*(-?\d+)\s*\)$", RegexOptions.CultureInvariant);
        public override string WrapperName => "layout";
        public override XElement Owner(XElement node, XElement wrapper) => node;
        public override IReadOnlyList<string> GridNames { get; } = Array.AsReadOnly(new[] { "column", "row", "column-span", "row-span" });

        public override bool ReadFixed(Func<string, string?> read, out int x, out int y)
        {
            x = y = 0;
            var transform = read("transform");
            if (transform == null || transform.Trim() == "none") return true;
            var match = Translation.Match(transform.Trim());
            return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
                && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
        }

        public override void WriteFixed(Action<string, string> write, int x, int y)
            => write("transform", FormattableString.Invariant($"translate({x}, {y})"));
    }
}
