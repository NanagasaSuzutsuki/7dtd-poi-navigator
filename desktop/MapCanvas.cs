using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace ServerPoiNavigator;

internal sealed record Poi(PrefabPlacement Placement, string Label)
{
    public string Display => $"{GameSession.Coordinates(Placement)}    {Label}";
}

internal sealed class MapCanvas : Control
{
    private static readonly Color MapBackground = Color.FromArgb(23, 31, 34);
    private static readonly Color Accent = Color.FromArgb(255, 187, 93);
    private Image? terrain;
    private WorldMapData? map;
    private float zoom = 1;
    private PointF offset;
    private Point? mouseDown;
    private Point lastPosition;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal IReadOnlyList<Poi> Points { get; set; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Poi? Target { get; set; }
    internal event Action<Poi>? PoiClicked;

    internal MapCanvas()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(14, 19, 21);
        Dock = DockStyle.Fill;
        TabStop = true;
    }

    internal void SetMap(WorldMapData? data, Image? image)
    {
        terrain?.Dispose();
        terrain = image;
        map = data;
        zoom = 1;
        offset = PointF.Empty;
        Invalidate();
    }

    internal void RevealTarget()
    {
        if (map == null || Target == null || zoom == 1)
            return;
        var projected = Project(View(), Target.Placement);
        if (!Rectangle.Inflate(ClientRectangle, -24, -24).Contains(Point.Round(projected)))
            offset = new PointF(offset.X + Width / 2f - projected.X, offset.Y + Height / 2f - projected.Y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            terrain?.Dispose();
        base.Dispose(disposing);
    }

    private RectangleF View()
    {
        float scale = Math.Min((Width - 42f) / map!.Width, (Height - 42f) / map.Height) * zoom;
        float w = map.Width * scale;
        float h = map.Height * scale;
        return new RectangleF((Width - w) / 2 + offset.X, (Height - h) / 2 + offset.Y, w, h);
    }

    private PointF Project(RectangleF bounds, PrefabPlacement p) => new(
        bounds.X + bounds.Width * (0.5f + (float)p.X / map!.Width),
        bounds.Y + bounds.Height * (0.5f - (float)p.Z / map.Height));

    protected override void OnPaint(PaintEventArgs e)
    {
        if (map == null)
        {
            TextRenderer.DrawText(e.Graphics, "等待游戏载入地图，或在上方选择缓存", Font, ClientRectangle,
                Color.LightGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        var g = e.Graphics;
        var bounds = View();
        using var background = new SolidBrush(MapBackground);
        g.FillRectangle(background, bounds);
        if (terrain != null)
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(terrain, bounds);
        }

        using var grid = new Pen(Color.FromArgb(65, 239, 245, 240));
        for (int i = 0; i <= 8; i++)
        {
            float x = bounds.Left + bounds.Width * i / 8;
            float y = bounds.Top + bounds.Height * i / 8;
            g.DrawLine(grid, x, bounds.Top, x, bounds.Bottom);
            g.DrawLine(grid, bounds.Left, y, bounds.Right, y);
        }

        using var dot = new SolidBrush(Color.FromArgb(220, 247, 248, 234));
        float radius = zoom > 2 ? 2.2f : 1.35f;
        foreach (var poi in Points)
        {
            var p = Project(bounds, poi.Placement);
            if (bounds.Contains(p) && ClientRectangle.Contains(Point.Round(p)))
                g.FillEllipse(dot, p.X - radius, p.Y - radius, radius * 2, radius * 2);
        }

        if (Target != null)
        {
            var p = Project(bounds, Target.Placement);
            using var marker = new SolidBrush(Accent);
            using var ring = new Pen(Accent, 2);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(marker, p.X - 4, p.Y - 4, 8, 8);
            g.DrawEllipse(ring, p.X - 9, p.Y - 9, 18, 18);
            string label = $"{Target.Label}  ·  {GameSession.Coordinates(Target.Placement)}";
            var textSize = TextRenderer.MeasureText(label, Font, new Size(Math.Max(10, Width - 40), 30),
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            int labelWidth = Math.Min(Width - 18, textSize.Width + 14);
            var callout = new Rectangle(Math.Clamp((int)p.X + 13, 4, Width - labelWidth - 4),
                Math.Clamp((int)p.Y - 14, 4, Height - 34), labelWidth, 28);
            g.FillRectangle(background, callout);
            TextRenderer.DrawText(g, label, Font, callout, Accent,
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        }

        TextRenderer.DrawText(g, "N ↑", Font, new Point(12, 8), Color.White);
        TextRenderer.DrawText(g, $"{map.Width:N0} × {map.Height:N0} m", Font,
            new Rectangle(0, Height - 24, Width - 12, 24), Color.White, TextFormatFlags.Right);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (map == null)
            return;
        float next = Math.Clamp(zoom * (e.Delta > 0 ? 1.25f : 0.8f), 1, 12);
        float factor = next / zoom;
        float x = e.X - Width / 2f;
        float y = e.Y - Height / 2f;
        offset = next == 1 ? PointF.Empty : new PointF(x - (x - offset.X) * factor, y - (y - offset.Y) * factor);
        zoom = next;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || map == null)
            return;
        Focus();
        Capture = true;
        mouseDown = lastPosition = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (mouseDown == null || zoom <= 1)
            return;
        offset = new PointF(offset.X + e.X - lastPosition.X, offset.Y + e.Y - lastPosition.Y);
        lastPosition = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || mouseDown == null || map == null)
            return;
        var initial = mouseDown.Value;
        mouseDown = null;
        Capture = false;
        if (Math.Abs(initial.X - e.X) + Math.Abs(initial.Y - e.Y) > 5)
            return;

        var bounds = View();
        Poi? selected = null;
        float closest = 100;
        foreach (var poi in Points)
        {
            var p = Project(bounds, poi.Placement);
            float dx = p.X - e.X;
            float dy = p.Y - e.Y;
            float distance = dx * dx + dy * dy;
            if (distance < closest)
            {
                closest = distance;
                selected = poi;
            }
        }
        if (selected != null)
            PoiClicked?.Invoke(selected);
    }
}
