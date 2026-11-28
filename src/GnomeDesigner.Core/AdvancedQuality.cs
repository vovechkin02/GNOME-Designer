namespace GnomeDesigner.Core;

public sealed record AccessibleTarget(string Name, string AccessibleId);
public sealed record AccessibleRelation(string Type, AccessibleTarget[] Targets);
public sealed record AccessibleBounds(int X, int Y, int Width, int Height);
public sealed record AccessibleNode(string Path, int Depth, string Name, string Description, string Role,
    string AccessibleId, string[] States, AccessibleRelation[] Relations, string[] Actions, AccessibleBounds? Bounds, string? WidgetKey);
public sealed record AccessibleTree(string Status, AccessibleNode[] Nodes, string[] Errors, bool Truncated);
public sealed record FocusMeasurement(string Status, string? Key, string Reason, int SampledPixels = 0,
    int ChangedPixels = 0, int ContrastPixels = 0, double PeakContrast = 0, double ReferencePixels = 0, bool MeetsAreaReference = false);
public sealed record FocusProbe(RenderFrame Frame, FocusMeasurement Measurement, string? BeforePng = null);

/// <summary>Maps a point in a letterboxed viewport to the original physical image pixel.</summary>
public static class PixelSampleMapping
{
    public static (int X, int Y)? Map(int x, int y, int viewportWidth, int viewportHeight, int imageWidth, int imageHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0 || imageWidth <= 0 || imageHeight <= 0) return null;
        var scale = Math.Min((double)viewportWidth / imageWidth, (double)viewportHeight / imageHeight);
        var width = Math.Max(1, (int)(imageWidth * scale));
        var height = Math.Max(1, (int)(imageHeight * scale));
        var left = (viewportWidth - width) / 2;
        var top = (viewportHeight - height) / 2;
        if (x < left || y < top || x >= left + width || y >= top + height) return null;
        return ((int)((long)(x - left) * imageWidth / width), (int)((long)(y - top) * imageHeight / height));
    }
}
