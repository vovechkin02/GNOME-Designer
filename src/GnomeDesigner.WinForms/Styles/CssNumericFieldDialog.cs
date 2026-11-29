using System.Globalization;
using System.Text.RegularExpressions;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Visual number and unit chooser for CSS length and timing fields.</summary>
internal static class CssNumericFieldDialog
{
    public static string? Pick(IWin32Window owner, CssEditorField field, string value)
    {
        var match = Regex.Match(value, @"\A([+-]?(?:\d+(?:\.\d*)?|\.\d+))([a-z%]*)\z");
        if (!match.Success || !VisualPropertyValue.TryNumber(match.Groups[1].Value, out var current) || current < -1000000 || current > 1000000) return null;
        string[] units = field.Kind is "time" or "duration" or "delay" ? new[] { "ms", "s" } : field.Kind is "number" or "iteration" ? [""] : new[] { "px", "pt", "em", "rem", "ex", "ch", "cm", "mm", "in", "pc", "%", "" };
        if (!units.Contains(match.Groups[2].Value)) return null;
        using var window = new Form { Text = field.Name, Width = 430, Height = 170, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        var number = new NumericUpDown { Width = 180, Minimum = -1000000, Maximum = 1000000, DecimalPlaces = 4, Increment = 1, Value = current };
        var unit = new ComboBox { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
        unit.Items.AddRange(units.Cast<object>().ToArray()); unit.SelectedItem = match.Groups[2].Value;
        panel.Controls.Add(number); panel.Controls.Add(unit);
        var buttons = EditorButtons.Create(window, out var apply);
        apply.Click += (_, _) => window.DialogResult = DialogResult.OK;
        window.Controls.Add(panel); window.Controls.Add(buttons);
        return window.ShowDialog(owner) == DialogResult.OK ? number.Value.ToString("0.####", CultureInfo.InvariantCulture) + unit.Text : null;
    }
}

/// <summary>Visual cubic Bézier easing editor with a normalized timing curve.</summary>
internal static class TimingCurveDialog
{
    public static string? Pick(IWin32Window owner, string original)
    {
        decimal[] values = original switch
        {
            "linear" => [0, 0, 1, 1], "ease" => [.25m, .1m, .25m, 1], "ease-in" => [.42m, 0, 1, 1],
            "ease-out" => [0, 0, .58m, 1], "ease-in-out" => [.42m, 0, .58m, 1], _ => []
        };
        if (values.Length == 0 && original.StartsWith("cubic-bezier(") && original.EndsWith(')'))
        {
            var parts = original[13..^1].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 4 && parts.All(p => VisualPropertyValue.TryNumber(p, out _))) values = parts.Select(p => decimal.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        }
        if (values.Length != 4 || values[0] is < 0 or > 1 || values[2] is < 0 or > 1 || values.Any(v => v < -4 || v > 4)) return null;
        using var window = new Form { Text = "Cubic Bézier easing", Width = 520, Height = 420, StartPosition = FormStartPosition.CenterParent };
        var fields = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 60, Padding = new Padding(6) };
        var numbers = new List<NumericUpDown>();
        for (var i = 0; i < 4; i++)
        {
            var number = new NumericUpDown { Width = 82, Minimum = i % 2 == 0 ? 0 : -4, Maximum = i % 2 == 0 ? 1 : 4, DecimalPlaces = 3, Increment = .05m, Value = values[i] };
            fields.Controls.Add(new Label { Text = new[] { "X1", "Y1", "X2", "Y2" }[i], AutoSize = true }); fields.Controls.Add(number); numbers.Add(number);
        }
        var graph = new Panel { Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        graph.Paint += (_, e) =>
        {
            var width = Math.Max(1, graph.ClientSize.Width - 64); var height = Math.Max(1, graph.ClientSize.Height - 64);
            var low = Math.Min(0f, Math.Min((float)numbers[1].Value, (float)numbers[3].Value));
            var high = Math.Max(1f, Math.Max((float)numbers[1].Value, (float)numbers[3].Value));
            PointF Point(float x, float y) => new(32 + x * width, 32 + (high - y) / (high - low) * height);
            using var axis = new Pen(SystemColors.ControlDark); using var curve = new Pen(Color.FromArgb(99, 102, 241), 3);
            var a = Point(0, 0); var b = Point((float)numbers[0].Value, (float)numbers[1].Value); var c = Point((float)numbers[2].Value, (float)numbers[3].Value); var d = Point(1, 1);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawRectangle(axis, 32, Point(0, 1).Y, width, Point(0, 0).Y - Point(0, 1).Y);
            e.Graphics.DrawLine(axis, a, b); e.Graphics.DrawLine(axis, c, d); e.Graphics.DrawBezier(curve, a, b, c, d);
            foreach (var p in new[] { b, c }) e.Graphics.FillEllipse(Brushes.SlateBlue, p.X - 4, p.Y - 4, 8, 8);
        };
        foreach (var number in numbers) number.ValueChanged += (_, _) => graph.Invalidate();
        var buttons = EditorButtons.Create(window, out var apply); apply.Click += (_, _) => window.DialogResult = DialogResult.OK;
        window.Controls.Add(graph); window.Controls.Add(fields); window.Controls.Add(buttons);
        if (window.ShowDialog(owner) != DialogResult.OK) return null;
        if (numbers.Select(n => n.Value).SequenceEqual(values)) return original;
        return "cubic-bezier(" + string.Join(", ", numbers.Select(n => n.Value.ToString("0.###", CultureInfo.InvariantCulture))) + ")";
    }
}
