using System.Globalization;
using System.Text.RegularExpressions;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Literal CSS RGB/RGBA chooser with explicit alpha and no automatic symbolic replacement.</summary>
internal static class CssColorValueDialog
{
    public static bool TryLiteral(string value, out Color color)
    {
        if (ThemeColor.TryParse(value, out var literal)) { color = Color.FromArgb(literal.Alpha, literal.Red, literal.Green, literal.Blue); return true; }
        var match = Regex.Match(value.Trim(), @"\A(rgb|rgba)\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*(\d+(?:\.\d*)?|\.\d+))?\s*\)\z", RegexOptions.IgnoreCase);
        if (match.Success && (match.Groups[1].Value.Equals("rgba", StringComparison.OrdinalIgnoreCase) == match.Groups[5].Success) &&
            byte.TryParse(match.Groups[2].Value, out var red) && byte.TryParse(match.Groups[3].Value, out var green) && byte.TryParse(match.Groups[4].Value, out var blue) &&
            (!match.Groups[5].Success || decimal.TryParse(match.Groups[5].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var a) && a is >= 0 and <= 1))
        {
            var alpha = match.Groups[5].Success ? (int)Math.Round(decimal.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture) * 255) : 255;
            color = Color.FromArgb(alpha, red, green, blue); return true;
        }
        var named = Color.FromName(value.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
        if (named.IsKnownColor && !named.IsSystemColor) { color = named; return true; }
        color = Color.Empty; return false;
    }

    public static string? Pick(IWin32Window owner, string original)
    {
        var known = TryLiteral(original, out var initial);
        if (!known && MessageBox.Show(owner, "Replace this symbolic or computed value with a literal color? The expression will otherwise be preserved.", "CSS color", MessageBoxButtons.OKCancel) != DialogResult.OK) return null;
        if (!known) initial = Color.FromArgb(99, 102, 241);
        using var window = new Form { Text = "CSS color and alpha", Width = 430, Height = 250, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog };
        var selected = initial;
        var alpha = new NumericUpDown { Width = 100, Minimum = 0, Maximum = 100, DecimalPlaces = 2, Increment = 1, Value = Math.Round(initial.A * 100m / 255, 2) };
        var swatch = new Panel { Dock = DockStyle.Fill, Height = 75 };
        swatch.Paint += (_, e) =>
        {
            for (var y = 0; y < swatch.Height; y += 12)
                for (var x = 0; x < swatch.Width; x += 12)
                    e.Graphics.FillRectangle(((x / 12 + y / 12) % 2 == 0) ? Brushes.White : Brushes.LightGray, x, y, 12, 12);
            using var brush = new SolidBrush(Color.FromArgb((int)Math.Round(alpha.Value * 255 / 100), selected.R, selected.G, selected.B));
            e.Graphics.FillRectangle(brush, swatch.ClientRectangle);
        };
        alpha.ValueChanged += (_, _) => swatch.Invalidate();
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(6) };
        var pick = new Button { Text = "Select RGB…", AutoSize = true };
        pick.Click += (_, _) =>
        {
            using var color = new ColorDialog { FullOpen = true, Color = selected };
            if (color.ShowDialog(window) == DialogResult.OK) { selected = color.Color; swatch.Invalidate(); }
        };
        tools.Controls.Add(pick); tools.Controls.Add(new Label { Text = "Opacity (%)", AutoSize = true }); tools.Controls.Add(alpha);
        var buttons = EditorButtons.Create(window, out var apply); apply.Click += (_, _) => window.DialogResult = DialogResult.OK;
        window.Controls.Add(swatch); window.Controls.Add(tools); window.Controls.Add(buttons);
        if (window.ShowDialog(owner) != DialogResult.OK) return null;
        if (known && selected.R == initial.R && selected.G == initial.G && selected.B == initial.B && alpha.Value == Math.Round(initial.A * 100m / 255, 2)) return original;
        return alpha.Value == 100 ? $"#{selected.R:X2}{selected.G:X2}{selected.B:X2}" : FormattableString.Invariant($"rgba({selected.R},{selected.G},{selected.B},{alpha.Value / 100:0.####})");
    }
}
