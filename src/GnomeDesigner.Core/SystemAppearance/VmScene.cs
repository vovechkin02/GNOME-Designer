using System.Text.Json;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Read-only actor evidence sampled separately from the guest console frame.</summary>
public sealed record VmScene(string Mode, double Timestamp, int Width, int Height, ShellActor Root)
{
    /// <summary>Parse a bounded actor hierarchy, assigning snapshot-local paths.</summary>
    public static VmScene Parse(JsonElement value)
    {
        var width = value.GetProperty("width").GetDouble();
        var height = value.GetProperty("height").GetDouble();
        var mode = value.GetProperty("mode").GetString();
        var timestamp = value.GetProperty("timestamp").GetDouble();
        if (value.GetProperty("protocol").GetInt32() != 1 || value.GetProperty("monitors").GetInt32() != 1 ||
            mode is not ("user" or "gdm" or "unlock-dialog") || !double.IsFinite(timestamp) ||
            width is < 1 or > 16384 || height is < 1 or > 16384 || width != Math.Truncate(width) || height != Math.Truncate(height))
            throw new FormatException("Invalid guest actor scene.");
        var count = 0;
        ShellActor Read(JsonElement node, string key, int depth)
        {
            if (++count > 1000 || depth > 20) throw new FormatException("Guest actor tree exceeds limits.");
            string Text(string name) => node.TryGetProperty(name, out var item) ? item.GetString() ?? "" : "";
            double Number(string name, double minimum)
            {
                var number = node.GetProperty(name).GetDouble();
                if (!double.IsFinite(number) || number < minimum || number > 65536) throw new FormatException("Invalid guest actor geometry.");
                return number;
            }
            var x = Number("x", -65536); var y = Number("y", -65536);
            var w = Number("width", 0); var h = Number("height", 0);
            var children = node.GetProperty("children").EnumerateArray().Select((child, index) => Read(child, key + "/" + index, depth + 1)).ToArray();
            return new ShellActor(key, Text("name"), Text("type"), Text("classes"), Text("pseudo"), x, y, w, h,
                node.GetProperty("visible").GetBoolean(), node.GetProperty("mapped").GetBoolean(), children, Text("foreground"), Text("background"));
        }
        return new VmScene(mode, timestamp, (int)width, (int)height, Read(value.GetProperty("root"), "stage", 0));
    }

    /// <summary>Suggest the deepest visible actor in reverse child order; not an authoritative Clutter pick.</summary>
    public ShellActor? Hit(double x, double y)
    {
        ShellActor? Pick(ShellActor actor)
        {
            if (!actor.Visible || !actor.Mapped) return null;
            foreach (var child in actor.Children.Reverse())
                if (Pick(child) is { } picked) return picked;
            return actor.Width > 0 && actor.Height > 0 && x >= actor.X && y >= actor.Y && x < actor.X + actor.Width && y < actor.Y + actor.Height ? actor : null;
        }
        return x < 0 || y < 0 || x >= Width || y >= Height ? null : Pick(Root);
    }
}

/// <summary>Coordinate mapping for a zoom-fit console, including letterboxing.</summary>
public readonly record struct VmViewport(double X, double Y, double Width, double Height, int ImageWidth, int ImageHeight)
{
    public static VmViewport Fit(int viewportWidth, int viewportHeight, int imageWidth, int imageHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0 || imageWidth <= 0 || imageHeight <= 0) return default;
        var scale = Math.Min((double)viewportWidth / imageWidth, (double)viewportHeight / imageHeight);
        var width = imageWidth * scale; var height = imageHeight * scale;
        return new((viewportWidth - width) / 2, (viewportHeight - height) / 2, width, height, imageWidth, imageHeight);
    }

    public (double X, double Y)? Point(double x, double y) => Width <= 0 || Height <= 0 || x < X || y < Y || x >= X + Width || y >= Y + Height
        ? null : ((x - X) * ImageWidth / Width, (y - Y) * ImageHeight / Height);

    public (int X, int Y)? Absolute(double x, double y)
    {
        if (Point(x, y) is not { } point) return null;
        return (Math.Clamp((int)Math.Round(point.X * 32767 / Math.Max(1, ImageWidth - 1)), 0, 32767),
            Math.Clamp((int)Math.Round(point.Y * 32767 / Math.Max(1, ImageHeight - 1)), 0, 32767));
    }
}

/// <summary>Find explicit resource URI references in CSS for reviewed asset transfer suggestions.</summary>
public static class VmAssetReferences
{
    public static string[] Find(string css) => Regex.Matches(css, "url\\(\\s*['\"]?resource://(/[A-Za-z0-9_./-]+\\.(?:svg|png|jpg|jpeg|webp))['\"]?\\s*\\)", RegexOptions.IgnoreCase)
        .Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
}
