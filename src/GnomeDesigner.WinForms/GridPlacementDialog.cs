using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Confirms logical grid cells, including suggestions derived from native allocations.</summary>
internal sealed class GridPlacementDialog : Form
{
    private readonly (string Key, GridPlacement Cell)[] occupied;
    private readonly NumericUpDown column = Number(int.MinValue);
    private readonly NumericUpDown row = Number(int.MinValue);
    private readonly NumericUpDown columnSpan = Number(1);
    private readonly NumericUpDown rowSpan = Number(1);
    private readonly DataGridView cells = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersWidth = 62, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.CellSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None };
    private readonly Label info = new() { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(8) };
    private readonly Button accept = new() { Text = "Apply", Width = 100 };
    private readonly int firstColumn;
    private readonly int firstRow;

    public GridPlacement Placement => new((int)column.Value, (int)row.Value, (int)columnSpan.Value, (int)rowSpan.Value);

    public GridPlacementDialog(IEnumerable<(string Key, GridPlacement Cell)> children, GridPlacement initial, string? excluded)
    {
        occupied = children.Where(c => c.Key != excluded).ToArray();
        Text = "Grid cell placement";
        Width = 800;
        Height = 570;
        MinimumSize = new Size(600, 380);
        StartPosition = FormStartPosition.CenterParent;
        column.Value = initial.Column;
        row.Value = initial.Row;
        columnSpan.Value = initial.ColumnSpan;
        rowSpan.Value = initial.RowSpan;
        // Keep the logical overview bounded even for unusually large or negative coordinates.
        firstColumn = (int)Math.Max(int.MinValue, (long)initial.Column - 4);
        firstRow = (int)Math.Max(int.MinValue, (long)initial.Row - 4);
        var columns = (int)Math.Min(14, (long)int.MaxValue - firstColumn);
        var rows = (int)Math.Min(14, (long)int.MaxValue - firstRow);
        for (var i = 0; i < columns; i++)
        {
            cells.Columns.Add("c" + i, (firstColumn + i).ToString());
            cells.Columns[i].Width = 48;
            cells.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        for (var i = 0; i < rows; i++)
        {
            cells.Rows.Add();
            cells.Rows[i].HeaderCell.Value = (firstRow + i).ToString();
        }
        cells.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            column.Value = firstColumn + e.ColumnIndex;
            row.Value = firstRow + e.RowIndex;
        };
        var fields = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 72, AutoScroll = true, Padding = new Padding(8), WrapContents = true };
        AddField(fields, "Column", column);
        AddField(fields, "Row", row);
        AddField(fields, "Column span", columnSpan);
        AddField(fields, "Row span", rowSpan);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 4, 8, 4) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100 };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(accept);
        AcceptButton = accept;
        CancelButton = cancel;
        accept.Click += (_, _) => { if (Valid(out _)) { DialogResult = DialogResult.OK; Close(); } };
        Controls.Add(cells);
        Controls.Add(info);
        Controls.Add(buttons);
        Controls.Add(fields);
        foreach (var input in new[] { column, row, columnSpan, rowSpan }) input.ValueChanged += (_, _) => UpdateCells();
        UpdateCells();
    }

    private static NumericUpDown Number(int minimum) => new() { Minimum = minimum, Maximum = int.MaxValue, Width = 100 };

    private static void AddField(FlowLayoutPanel panel, string label, NumericUpDown input)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(4, 6, 2, 0) });
        panel.Controls.Add(input);
    }

    private bool Valid(out string message)
    {
        try
        {
            var placement = Placement;
            placement.Validate();
            if (occupied.Any(c => c.Cell.Intersects(placement))) { message = "The selection overlaps an existing child."; return false; }
            message = "Blue: proposed span. Gray: occupied. Initial native placement is a suggestion; click a cell or enter exact coordinates.";
            return true;
        }
        catch (Exception error) when (error is ArgumentException or OverflowException) { message = error.Message; return false; }
    }

    private void UpdateCells()
    {
        accept.Enabled = Valid(out var message);
        info.Text = message;
        var placement = Placement;
        for (var y = 0; y < cells.RowCount; y++)
        for (var x = 0; x < cells.ColumnCount; x++)
        {
            var point = new GridPlacement(firstColumn + x, firstRow + y);
            var owner = occupied.FirstOrDefault(c => c.Cell.Intersects(point));
            var selected = (long)point.Column >= placement.Column && (long)point.Column < (long)placement.Column + placement.ColumnSpan && (long)point.Row >= placement.Row && (long)point.Row < (long)placement.Row + placement.RowSpan;
            var cell = cells[x, y];
            cell.Value = owner.Key ?? (selected ? "•" : "");
            cell.Style.BackColor = selected ? owner.Key == null ? Color.LightSteelBlue : Color.MistyRose : owner.Key == null ? SystemColors.Window : Color.LightGray;
        }
        cells.ClearSelection();
    }
}
