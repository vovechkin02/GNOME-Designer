namespace GnomeDesigner.Core;

/// <summary>Native child geometry evidence in logical preview coordinates.</summary>
public sealed record GridEvidence(GridPlacement Cell, bool FillX, bool FillY, bool Rtl,
    bool ColumnHomogeneous, bool RowHomogeneous, int ColumnSpacing, int RowSpacing);

/// <summary>Suggests a cell only when both axes have consistent native allocation evidence.</summary>
public static class NativeGridPlacement
{
    private const double Tolerance = 1;

    public static GridPlacement? Suggest(IEnumerable<(string Key, GridPlacement Cell)> children,
        IEnumerable<WidgetBounds> widgets, string parentKey, double x, double y)
    {
        var source = children.ToDictionary(c => c.Key, c => c.Cell);
        var evidence = widgets.Where(w => w.ParentKey == parentKey && w.GridEvidence is { } grid &&
            source.TryGetValue(w.Key, out var cell) && cell == grid.Cell).ToArray();
        var column = FindTrack(evidence, true, x);
        var row = FindTrack(evidence, false, y);
        return column.HasValue && row.HasValue ? new GridPlacement(column.Value, row.Value) : null;
    }

    private static int? FindTrack(IEnumerable<WidgetBounds> widgets, bool horizontal, double point)
    {
        var tracks = new Dictionary<int, (double Start, double End)>();
        var conflicts = new HashSet<int>();
        foreach (var widget in widgets)
        {
            var grid = widget.GridEvidence!;
            if (!(horizontal ? grid.FillX : grid.FillY)) continue;
            var span = horizontal ? grid.Cell.ColumnSpan : grid.Cell.RowSpan;
            var first = horizontal ? grid.Cell.Column : grid.Cell.Row;
            var start = horizontal ? widget.X : widget.Y;
            var size = horizontal ? widget.Width : widget.Height;
            var homogeneous = horizontal ? grid.ColumnHomogeneous : grid.RowHomogeneous;
            var spacing = horizontal ? grid.ColumnSpacing : grid.RowSpacing;
            if (span < 1 || span > 512 || spacing < 0 || !double.IsFinite(start) || !double.IsFinite(size) || size <= 0 || span > 1 && !homogeneous) continue;
            var width = (size - (span - 1d) * spacing) / span;
            if (width <= 0) continue;
            for (var index = 0; index < span; index++)
            {
                var track = checked(first + index);
                var visual = horizontal && grid.Rtl ? span - 1 - index : index;
                var left = start + visual * (width + spacing);
                var right = left + width;
                if (tracks.TryGetValue(track, out var previous) &&
                    (Math.Abs(previous.Start - left) > Tolerance || Math.Abs(previous.End - right) > Tolerance))
                    conflicts.Add(track);
                else if (!tracks.ContainsKey(track)) tracks.Add(track, (left, right));
            }
        }
        var matches = tracks.Where(t => point >= t.Value.Start && point < t.Value.End).Select(t => t.Key).ToArray();
        return matches.Length == 1 && !conflicts.Contains(matches[0]) ? matches[0] : null;
    }
}
