namespace ServerPoiNavigator;

internal sealed class MapCalibrationForm : Form
{
    private readonly Bitmap screenshot;
    private readonly Panel preview = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    private Point? start;
    private Rectangle selection;

    internal Rectangle MapArea { get; private set; }

    internal MapCalibrationForm(Bitmap screenshot)
    {
        this.screenshot = screenshot;
        Text = "校准七日杀地图";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1000, 650);
        MinimumSize = new Size(620, 430);
        var help = new Label
        {
            Dock = DockStyle.Top, Height = 53, Padding = new Padding(12, 9, 10, 0),
            Text = "从地图画布的左上角拖到右下角，框住正方形地图。上方的坐标栏留在框外。"
        };
        var confirm = new Button { Text = "使用所选范围", Dock = DockStyle.Bottom, Height = 38, Enabled = false };
        Controls.Add(preview);
        Controls.Add(help);
        Controls.Add(confirm);
        preview.Paint += (_, e) =>
        {
            e.Graphics.DrawImage(screenshot, ImageBounds());
            if (!selection.IsEmpty)
            {
                using var pen = new Pen(Color.Orange, 2);
                e.Graphics.DrawRectangle(pen, selection);
            }
        };
        preview.Resize += (_, _) => preview.Invalidate();
        preview.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && ImageBounds().Contains(e.Location))
            {
                start = e.Location;
                selection = Rectangle.Empty;
                confirm.Enabled = false;
                preview.Capture = true;
            }
        };
        preview.MouseMove += (_, e) =>
        {
            if (start is not { } origin)
                return;
            selection = Rectangle.FromLTRB(Math.Min(e.X, origin.X), Math.Min(e.Y, origin.Y),
                Math.Max(e.X, origin.X), Math.Max(e.Y, origin.Y));
            selection.Intersect(ImageBounds());
            preview.Invalidate();
        };
        preview.MouseUp += (_, _) =>
        {
            start = null;
            preview.Capture = false;
            var image = ImageBounds();
            if (selection.Width < 100 || Math.Abs(selection.Width - selection.Height) > selection.Width / 9)
                return;
            float scale = (float)screenshot.Width / image.Width;
            MapArea = new Rectangle((int)Math.Round((selection.X - image.X) * scale),
                (int)Math.Round((selection.Y - image.Y) * scale), (int)Math.Round(selection.Width * scale),
                (int)Math.Round(selection.Height * scale));
            confirm.Enabled = true;
        };
        confirm.Click += (_, _) => DialogResult = DialogResult.OK;
    }

    private Rectangle ImageBounds()
    {
        float scale = Math.Min((float)preview.Width / screenshot.Width, (float)preview.Height / screenshot.Height);
        int width = (int)(screenshot.Width * scale);
        int height = (int)(screenshot.Height * scale);
        return new Rectangle((preview.Width - width) / 2, (preview.Height - height) / 2, width, height);
    }
}
