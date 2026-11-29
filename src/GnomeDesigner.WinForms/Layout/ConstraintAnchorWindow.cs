using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Native screenshot-based drag connections for explicit GTK4 constraint layouts.</summary>
internal sealed class ConstraintAnchorWindow : Form
{
    private readonly AnchorCanvas canvas;
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 54, Text = "Drag a child edge or center anchor to an anchor on another child or the host. Orange = horizontal, blue = vertical. Only same-axis connections are accepted." };
    private readonly CheckBox preserve = new() { Text = "Preserve current logical gap", AutoSize = true, Checked = true };
    private readonly ComboBox strength = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly Button apply = new() { Text = "Apply equation", AutoSize = true, Enabled = false };
    private ConstraintAnchor? target;
    private ConstraintAnchor? source;
    public ConstraintRule? Rule { get; private set; }

    public ConstraintAnchorWindow(RenderFrame frame, IReadOnlyList<(string Id, WidgetBounds Bounds)> widgets)
    {
        Text = "Visual constraint anchors"; Width = 950; Height = 720; StartPosition = FormStartPosition.CenterParent;
        canvas = new AnchorCanvas(frame, widgets) { Dock = DockStyle.Fill };
        strength.Items.AddRange(["required", "strong", "medium", "weak"]); strength.SelectedItem = "strong";
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        footer.Controls.AddRange([preserve, new Label { Text = "Strength", AutoSize = true }, strength, apply, cancel]);
        canvas.Connected += (a, b) => { target = a; source = b; UpdateRule(); };
        canvas.ConnectionCleared += () => { target = null; source = null; Rule = null; apply.Enabled = false; };
        preserve.CheckedChanged += (_, _) => UpdateRule(); strength.SelectedIndexChanged += (_, _) => UpdateRule();
        apply.Click += (_, _) => { if (Rule != null) DialogResult = DialogResult.OK; };
        Controls.Add(canvas); Controls.Add(status); Controls.Add(footer); CancelButton = cancel;
    }

    private void UpdateRule()
    {
        Rule = null; apply.Enabled = false;
        if (target == null || source == null) return;
        try
        {
            Rule = ConstraintAnchors.Connect(target, source, preserve.Checked, strength.Text);
            status.Text = $"{Rule.Target}.{Rule.TargetAttribute} = {Rule.Source}.{Rule.SourceAttribute} + {Rule.Constant} logical px ({Rule.Strength}). Review the equation before applying.";
            apply.Enabled = true;
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private sealed class AnchorCanvas : Control
    {
        private readonly Bitmap image;
        private readonly int logicalWidth;
        private readonly int logicalHeight;
        private readonly IReadOnlyList<(string Id, WidgetBounds Bounds)> widgets;
        private readonly ConstraintAnchor[] anchors;
        private ConstraintAnchor? start;
        private ConstraintAnchor? end;
        private Point pointer;
        public event Action<ConstraintAnchor, ConstraintAnchor>? Connected;
        public event Action? ConnectionCleared;

        public AnchorCanvas(RenderFrame frame, IReadOnlyList<(string Id, WidgetBounds Bounds)> widgets)
        {
            using var stream = new MemoryStream(Convert.FromBase64String(frame.Png));
            using var decoded = Image.FromStream(stream);
            image = new Bitmap(decoded); logicalWidth = frame.Width; logicalHeight = frame.Height; this.widgets = widgets;
            anchors = widgets.SelectMany(w => ConstraintAnchors.FromBounds(w.Id, w.Bounds)).ToArray();
            DoubleBuffered = true; BackColor = SystemColors.AppWorkspace;
            Resize += (_, _) => Invalidate();
        }

        private float ScaleFactor => Math.Max(.001f, Math.Min((ClientSize.Width - 20f) / logicalWidth, (ClientSize.Height - 20f) / logicalHeight));
        private PointF Offset => new((ClientSize.Width - logicalWidth * ScaleFactor) / 2, (ClientSize.Height - logicalHeight * ScaleFactor) / 2);
        private PointF PointOf(ConstraintAnchor anchor) => new(Offset.X + (float)anchor.X * ScaleFactor, Offset.Y + (float)anchor.Y * ScaleFactor);
        private ConstraintAnchor? Hit(Point point, bool sourceOnly)
        {
            var candidates = anchors.Where(a => sourceOnly ? start != null && a.Target != start.Target && a.Horizontal == start.Horizontal : a.Target != "super");
            return candidates.Select(a => (Anchor: a, Point: PointOf(a))).Select(a => (a.Anchor, Distance: Math.Pow(a.Point.X - point.X, 2) + Math.Pow(a.Point.Y - point.Y, 2))).Where(a => a.Distance <= 144).OrderBy(a => a.Distance).FirstOrDefault().Anchor;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var offset = Offset; var scale = ScaleFactor;
            e.Graphics.DrawImage(image, new RectangleF(offset.X, offset.Y, logicalWidth * scale, logicalHeight * scale));
            using var border = new Pen(Color.MediumPurple, 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            using var textBrush = new SolidBrush(Color.White); using var labelBrush = new SolidBrush(Color.FromArgb(210, 30, 30, 30));
            foreach (var (id, bounds) in widgets)
            {
                var x = offset.X + (float)bounds.X * scale; var y = offset.Y + (float)bounds.Y * scale;
                e.Graphics.DrawRectangle(border, x, y, (float)bounds.Width * scale, (float)bounds.Height * scale);
                var size = e.Graphics.MeasureString(id, Font); e.Graphics.FillRectangle(labelBrush, x, y, size.Width, size.Height); e.Graphics.DrawString(id, Font, textBrush, x, y);
            }
            foreach (var anchor in anchors)
            {
                var p = PointOf(anchor); using var brush = new SolidBrush(anchor.Horizontal ? Color.DarkOrange : Color.DodgerBlue);
                e.Graphics.FillEllipse(brush, p.X - 4, p.Y - 4, 8, 8); e.Graphics.DrawEllipse(Pens.White, p.X - 4, p.Y - 4, 8, 8);
            }
            if (start != null)
            {
                using var line = new Pen(Color.LimeGreen, 2);
                e.Graphics.DrawLine(line, PointOf(start), end != null ? PointOf(end) : new PointF(pointer.X, pointer.Y));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return;
            var hit = Hit(e.Location, false);
            if (hit == null) return;
            ConnectionCleared?.Invoke();
            start = hit; end = null; pointer = e.Location; Capture = true; Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (!Capture) return; pointer = e.Location; Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); if (!Capture || start == null) return;
            Capture = false; end = Hit(e.Location, true);
            if (end != null) Connected?.Invoke(start, end);
            else start = null;
            Invalidate();
        }
        protected override void Dispose(bool disposing) { if (disposing) image.Dispose(); base.Dispose(disposing); }
    }
}
