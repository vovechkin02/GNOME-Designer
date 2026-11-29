namespace GnomeDesigner.Core;

/// <summary>Logical grid coordinates, independent of the native pixel allocation.</summary>
public readonly record struct GridPlacement(int Column, int Row, int ColumnSpan = 1, int RowSpan = 1)
{
    public int Right => checked(Column + ColumnSpan);
    public int Bottom => checked(Row + RowSpan);

    public void Validate()
    {
        if (ColumnSpan < 1 || RowSpan < 1)
            throw new ArgumentException("Grid spans must be positive.");
        _ = Right;
        _ = Bottom;
    }

    public bool Intersects(GridPlacement other) => Column < other.Right && Right > other.Column && Row < other.Bottom && Bottom > other.Row;

    /// <summary>Insert a track; a span crossing the insertion point grows.</summary>
    public GridPlacement InsertTrack(bool column, int index)
    {
        var start = column ? Column : Row;
        var span = column ? ColumnSpan : RowSpan;
        if (start >= index) start = checked(start + 1);
        else if (checked(start + span) > index) span = checked(span + 1);
        var result = column ? this with { Column = start, ColumnSpan = span } : this with { Row = start, RowSpan = span };
        result.Validate();
        return result;
    }

    /// <summary>Remove a track without deleting a widget; reject single-track occupants.</summary>
    public GridPlacement RemoveTrack(bool column, int index)
    {
        var start = column ? Column : Row;
        var span = column ? ColumnSpan : RowSpan;
        if (start > index) start--;
        else if (checked(start + span) > index)
        {
            if (span == 1) throw new InvalidOperationException("Move widgets occupying this track before removing it.");
            span--;
        }
        return column ? this with { Column = start, ColumnSpan = span } : this with { Row = start, RowSpan = span };
    }
}

/// <summary>Optional explicit visual placement for insertion and reparenting.</summary>
public sealed record ChildPlacement(GridPlacement? Grid = null, int? X = null, int? Y = null, string? Slot = null);
