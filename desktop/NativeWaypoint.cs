using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ServerPoiNavigator;

internal sealed partial class NativeWaypoint
{
    private readonly NativeMapWindow game;
    private readonly Rectangle map;
    private readonly Rectangle coordinateBar;
    private readonly Rectangle client;
    private readonly OcrEngine coordinateReader;
    private readonly OcrEngine menuReader;
    private readonly Point center;
    private readonly Point sample;
    private readonly Rectangle safeMap;

    [GeneratedRegex(@"(?<number>[0-9]{1,6})\s*(?<axis>[NSEW东西南北東])", RegexOptions.IgnoreCase)]
    private static partial Regex AxisValue();

    internal static Rectangle DefaultMapArea(Size client)
    {
        // V3.5 vanilla layout at the default UI scale, relative to the client center.
        int side = (int)Math.Round(client.Height * (994.0 / 1440));
        return new Rectangle(client.Width / 2 - (int)Math.Round(client.Height * (241.0 / 1440)),
            (int)Math.Round(client.Height * (214.0 / 1440)), side, side);
    }

    internal NativeWaypoint(NativeMapWindow game, Rectangle relativeMap)
    {
        this.game = game;
        client = game.Bounds;
        map = new Rectangle(client.X + relativeMap.X, client.Y + relativeMap.Y, relativeMap.Width, relativeMap.Height);
        double scale = map.Width / 712.0;
        coordinateBar = new Rectangle(map.X + (int)(424 * scale), map.Y - (int)(38 * scale),
            (int)(145 * scale), (int)(35 * scale));
        if (!client.Contains(map) || !client.Contains(coordinateBar))
            throw new InvalidOperationException("所选游戏地图范围不完整，请重新校准。");

        coordinateReader = Reader("en-US") ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Windows 未安装可用的文字识别语言。");
        menuReader = Reader("zh-Hans") ?? coordinateReader;
        center = new Point(map.X + map.Width / 2, map.Y + map.Height / 2);
        sample = new Point(center.X + map.Width / 5, center.Y - map.Height / 5);
        safeMap = Rectangle.Inflate(map, -Math.Max(12, map.Width / 20), -Math.Max(12, map.Height / 20));
    }

    internal async Task<string> Place(Poi poi, Action<string> report)
    {
        var placement = poi.Placement;
        var name = WaypointName(poi);
        var target = new Point(placement.X, placement.Z);
        var (midpoint, metersPerPixel) = await ReadProjection();
        if (Math.Max(Math.Abs(target.X - midpoint.X), Math.Abs(target.Y - midpoint.Y)) >
            metersPerPixel * map.Width * 7)
        {
            await game.ZoomOut(center);
            (midpoint, metersPerPixel) = await ReadProjection();
        }

        int tolerance = Math.Clamp((int)Math.Ceiling(metersPerPixel / 2), 1, 3);
        for (int step = 0; step < 35; step++)
        {
            int dx = (int)Math.Round((target.X - midpoint.X) / metersPerPixel);
            int dy = (int)Math.Round((midpoint.Y - target.Y) / metersPerPixel);
            Point pixel = new(center.X + dx, center.Y + dy);
            if (safeMap.Contains(pixel))
            {
                report("正在核对坐标并保存路径…");
                await SetVerifiedWaypoint(pixel, target, metersPerPixel, tolerance, name);
                return name;
            }

            report($"正在平移原版地图（{step + 1}）…");
            int dragX = Math.Clamp(dx, -map.Width * 3 / 4, map.Width * 3 / 4);
            int dragY = Math.Clamp(dy, -map.Height * 3 / 4, map.Height * 3 / 4);
            Point from = new(center.X + dragX / 2, center.Y + dragY / 2);
            Point to = new(from.X - dragX, from.Y - dragY);
            await game.Drag(from, to);
            var updated = await ReadCoordinates(center);
            if (Distance(updated, target) >= Distance(midpoint, target))
                throw new InvalidOperationException("原版地图没有移向目标，请手动拖近一些后再试。");
            midpoint = updated;
        }

        throw new InvalidOperationException("目标距离当前视图较远，请缩小或拖动原版地图后重试。");
    }

    private async Task<(Point Midpoint, double MetersPerPixel)> ReadProjection()
    {
        var midpoint = await ReadCoordinates(center);
        var diagonal = await ReadCoordinates(sample);
        double eastPerPixel = (diagonal.X - midpoint.X) / (double)(sample.X - center.X);
        double northPerPixel = (diagonal.Y - midpoint.Y) / (double)(center.Y - sample.Y);
        if (eastPerPixel is < 0.02 or > 60 || northPerPixel <= 0 ||
            Math.Abs(eastPerPixel - northPerPixel) > Math.Max(0.015, eastPerPixel * 0.10))
            throw new InvalidOperationException("未能确认原版地图坐标。请检查地图已打开，并重新框选地图区域。");
        return (midpoint, (eastPerPixel + northPerPixel) / 2);
    }

    private async Task SetVerifiedWaypoint(Point pixel, Point target, double scale, int tolerance, string name)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (!safeMap.Contains(pixel))
                break;
            var actual = await ReadCoordinates(pixel);
            if (Math.Abs(actual.X - target.X) <= tolerance && Math.Abs(actual.Y - target.Y) <= tolerance)
            {
                game.EnsureCursor(pixel);
                await SaveWaypoint(pixel, name);
                return;
            }

            int x = (int)Math.Round((target.X - actual.X) / scale);
            int y = (int)Math.Round((actual.Y - target.Y) / scale);
            if (x == 0 && y == 0)
                break;
            pixel.Offset(x, y);
        }
        throw new InvalidOperationException("光标读数与目标未对齐，请放大原版地图后重试。");
    }

    private async Task SaveWaypoint(Point pixel, string name)
    {
        double ui = map.Width / 712.0;
        // Keep the icon picker and name field within the visible game client.
        var picker = Offset(pixel, 199, 46, ui);
        if (picker.Y + 436 * ui > client.Bottom)
            picker.Offset(0, -(int)Math.Round(436 * ui));
        var icon = Offset(picker, 23, 22, ui);
        var fieldRegion = new Rectangle(Offset(picker, 62, 8, ui),
            new Size((int)(140 * ui), (int)(34 * ui)));
        if (!client.Contains(icon) || !client.Contains(fieldRegion))
            throw new InvalidOperationException("保存路径菜单会超出窗口，请将原版地图拖近中心后重试。");

        var menu = MenuRegion(pixel);
        await game.Click(pixel, right: true);
        await Task.Delay(300);
        if (await LocateSaveWaypoint(menu) is not { } save)
            throw new InvalidOperationException("未识别到原版「保存路径」菜单，请检查地图后重试。");
        await game.Click(save);
        await Task.Delay(250);
        await game.Click(icon);
        await Task.Delay(280);

        var field = new Point(fieldRegion.X + fieldRegion.Width / 2, fieldRegion.Y + fieldRegion.Height / 2);
        game.Move(field);
        await game.EnterName(field, name);
        await Task.Delay(250);
        using var inputImage = game.Capture(fieldRegion);
        var fieldText = await ReadText(inputImage);
        if (!HasCoordinateSuffix(fieldText, name))
            throw new InvalidOperationException("未能核对路径名称，请查看游戏输入框后手动保存或重试。");

        game.SubmitName(field);
        await Task.Delay(450);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (await HasSavedName(name, pixel))
                return;
            await Task.Delay(350);
        }
        throw new InvalidOperationException("已提交路径，但未能在原版地图确认名称。请在左侧路径列表核对。");
    }

    private async Task<bool> HasSavedName(string name, Point pixel)
    {
        double ui = map.Width / 712.0;
        var list = new Rectangle(map.X - (int)(340 * ui), map.Y + (int)(45 * ui),
            (int)(300 * ui), (int)(368 * ui));
        var marker = new Rectangle(pixel.X - (int)(165 * ui), pixel.Y - (int)(75 * ui),
            (int)(330 * ui), (int)(100 * ui));
        list.Intersect(client);
        marker.Intersect(client);
        foreach (var region in new[] { list, marker })
        {
            if (region.Width <= 0 || region.Height <= 0)
                continue;
            using var image = game.Capture(region);
            if (HasCoordinateSuffix(await ReadText(image), name))
                return true;
        }
        return false;
    }

    private async Task<string> ReadText(Bitmap image)
    {
        var text = (await Recognize(image, coordinateReader)).Text;
        return menuReader == coordinateReader ? text : text + " " + (await Recognize(image, menuReader)).Text;
    }

    private static bool HasCoordinateSuffix(string text, string name)
    {
        string suffix = name[(name.LastIndexOf('[') + 1)..];
        return Normalize(text).Contains(Normalize(suffix), StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string text) => string.Concat(text.Where(char.IsLetterOrDigit));

    internal static string WaypointName(Poi poi)
    {
        var p = poi.Placement;
        string suffix = FormattableString.Invariant($"[{Math.Abs((long)p.X)}{(p.X < 0 ? 'W' : 'E')} {Math.Abs((long)p.Z)}{(p.Z < 0 ? 'S' : 'N')}]");
        var label = new string(poi.Label.Where(character => !char.IsControl(character) &&
            !char.IsSurrogate(character) && character is not ('[' or ']')).ToArray()).Trim();
        int limit = 29 - suffix.Length;
        return label[..Math.Min(limit, label.Length)].TrimEnd() + " " + suffix;
    }

    private static Point Offset(Point point, int x, int y, double scale) =>
        new(point.X + (int)Math.Round(x * scale), point.Y + (int)Math.Round(y * scale));

    private Rectangle MenuRegion(Point point)
    {
        int scale = Math.Max(1, (int)Math.Ceiling(map.Width / 712.0));
        var nearby = new Rectangle(point.X - 12, point.Y - 12, 240 * scale + 12, 115 * scale + 12);
        nearby.Intersect(client);
        return nearby;
    }

    private async Task<Point?> LocateSaveWaypoint(Rectangle region)
    {
        using var image = game.Capture(region);
        var result = await Recognize(image, menuReader);
        var line = SaveWaypointLine(result);
        if (line == null && menuReader != coordinateReader)
            line = SaveWaypointLine(await Recognize(image, coordinateReader));
        if (line == null)
            return null;

        double x = (line.Words.First().BoundingRect.Left + line.Words.Last().BoundingRect.Right) / 4;
        var first = line.Words.First().BoundingRect;
        return new Point(region.X + (int)x, region.Y + (int)((first.Top + first.Bottom) / 4));
    }

    private static OcrLine? SaveWaypointLine(OcrResult result) => result.Lines.FirstOrDefault(line =>
    {
        var text = string.Concat(line.Text.Where(char.IsLetter));
        return text.Contains("保存路径", StringComparison.Ordinal) ||
            text.Contains("保存路徑點", StringComparison.Ordinal) ||
            text.Contains("SaveWaypoint", StringComparison.OrdinalIgnoreCase);
    });

    private async Task<Point> ReadCoordinates(Point pixel)
    {
        if (game.Bounds != client)
            throw new InvalidOperationException("游戏窗口已移动或缩放，请重试。");
        game.Move(pixel);
        await Task.Delay(185);
        using var image = game.Capture(coordinateBar);
        if (!TryReadPosition((await Recognize(image, coordinateReader)).Text, out var coordinates) &&
            (menuReader == coordinateReader ||
             !TryReadPosition((await Recognize(image, menuReader)).Text, out coordinates)))
            throw new InvalidOperationException("读不到原版地图的光标坐标。请先按 M 打开地图，并确认校准框贴住地图内边缘。");
        game.EnsureCursor(pixel);
        return coordinates;
    }

    internal static bool TryReadPosition(string text, out Point position)
    {
        position = Point.Empty;
        var axes = AxisValue().Matches(text.ToUpperInvariant());
        if (axes.Count != 2)
            return false;
        int? x = null;
        int? z = null;
        foreach (Match axis in axes)
        {
            int value = int.Parse(axis.Groups["number"].Value, System.Globalization.CultureInfo.InvariantCulture);
            switch (axis.Groups["axis"].Value)
            {
                case "E": case "东": case "東": x = value; break;
                case "W": case "西": x = -value; break;
                case "N": case "北": z = value; break;
                case "S": case "南": z = -value; break;
            }
        }
        if (x == null || z == null)
            return false;
        position = new Point(x.Value, z.Value);
        return true;
    }

    private static async Task<OcrResult> Recognize(Bitmap original, OcrEngine reader)
    {
        using var scaled = new Bitmap(original.Width * 2, original.Height * 2, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(scaled))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(original, 0, 0, scaled.Width, scaled.Height);
        }

        var pixels = scaled.LockBits(new Rectangle(Point.Empty, scaled.Size), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        var data = new byte[scaled.Width * scaled.Height * 4];
        try
        {
            Marshal.Copy(pixels.Scan0, data, 0, data.Length);
        }
        finally
        {
            scaled.UnlockBits(pixels);
        }
        using var writer = new DataWriter();
        writer.WriteBytes(data);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
            scaled.Width, scaled.Height, BitmapAlphaMode.Ignore);
        return await reader.RecognizeAsync(bitmap).AsTask().WaitAsync(TimeSpan.FromSeconds(4));
    }

    private static OcrEngine? Reader(string tag)
    {
        var language = new Language(tag);
        return OcrEngine.IsLanguageSupported(language) ? OcrEngine.TryCreateFromLanguage(language) : null;
    }

    private static long Distance(Point a, Point b) =>
        (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);
}
