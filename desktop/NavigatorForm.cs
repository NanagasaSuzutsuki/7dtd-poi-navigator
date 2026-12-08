using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml;
using Microsoft.VisualBasic.FileIO;

namespace ServerPoiNavigator;

internal sealed class NavigatorForm : Form
{
    private static readonly Color Surface = Color.FromArgb(33, 42, 44);
    private static readonly Color Muted = Color.FromArgb(185, 199, 194);
    private static readonly Color Accent = Color.FromArgb(255, 187, 93);
    private readonly Label status = new() { Dock = DockStyle.Fill, ForeColor = Muted };
    private readonly ComboBox worlds = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "搜索名称、ID 或坐标" };
    private readonly ListBox results = new() { Dock = DockStyle.Fill, DisplayMember = nameof(Poi.Display), IntegralHeight = false };
    private readonly Label count = new() { Dock = DockStyle.Fill, ForeColor = Muted };
    private readonly Label target = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "选择一个兴趣点" };
    private readonly Label feedback = new() { Dock = DockStyle.Fill, ForeColor = Muted };
    private readonly Button copyCoords = new() { Text = "复制坐标", AutoSize = true, Enabled = false };
    private readonly Button calibrate = new() { Text = "校准游戏地图", AutoSize = true };
    private readonly Button place = new() { Text = "保存路径", AutoSize = true, Enabled = false };
    private readonly MapCanvas map = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 4_000 };
    private string? install;
    private Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    private Snapshot? snapshot;
    private Poi[] allPoints = [];
    private string? displayedFolder;
    private string? manualFolder;
    private bool updatingWorlds;
    private bool scanning;
    private int mapRequest;
    private static readonly string CalibrationFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ServerPoiNavigator", "calibration.json");
    private sealed record Calibration(Size ClientSize, Rectangle Map);
    private Calibration? calibration = ReadCalibration();
    private bool placing;

    internal NavigatorForm()
    {
        Text = "七日杀 · 服务器兴趣点";
        MinimumSize = new Size(820, 620);
        ClientSize = new Size(1140, 755);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10f);
        BackColor = Color.FromArgb(20, 26, 28);
        ForeColor = Color.FromArgb(239, 244, 241);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(20, 14, 20, 12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 85));
        Controls.Add(layout);
        layout.Controls.Add(new Label
        {
            Text = "服务器兴趣点",
            Dock = DockStyle.Fill,
            Font = new Font(Font.FontFamily, 22, FontStyle.Bold)
        }, 0, 0);
        layout.Controls.Add(status, 0, 1);
        layout.Controls.Add(worlds, 0, 2);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 324));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(body, 0, 3);
        var sidebar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Surface, RowCount = 3, ColumnCount = 1, Padding = new Padding(10)
        };
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        search.BackColor = Color.FromArgb(20, 26, 28);
        search.ForeColor = ForeColor;
        results.BackColor = Surface;
        results.ForeColor = ForeColor;
        results.BorderStyle = BorderStyle.None;
        results.HorizontalScrollbar = true;
        sidebar.Controls.Add(search, 0, 0);
        sidebar.Controls.Add(count, 0, 1);
        sidebar.Controls.Add(results, 0, 2);
        body.Controls.Add(sidebar, 0, 0);
        body.Controls.Add(map, 1, 0);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(0, 9, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        target.ForeColor = Accent;
        target.TextAlign = ContentAlignment.MiddleLeft;
        footer.Controls.Add(target, 0, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        foreach (var button in new[] { copyCoords, calibrate, place })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(105, 124, 116);
            button.BackColor = Surface;
            button.ForeColor = ForeColor;
            button.Padding = new Padding(10, 2, 10, 2);
        }
        place.BackColor = Color.FromArgb(110, 65, 21);
        buttons.Controls.AddRange([copyCoords, calibrate, place]);
        footer.Controls.Add(buttons, 1, 0);
        footer.Controls.Add(feedback, 0, 1);
        footer.SetColumnSpan(feedback, 2);
        layout.Controls.Add(footer, 0, 4);

        search.TextChanged += (_, _) => Filter();
        results.SelectedIndexChanged += (_, _) => SelectPoi(results.SelectedItem as Poi);
        map.PoiClicked += poi => results.SelectedItem = poi;
        copyCoords.Click += (_, _) => CopyCoordinates();
        calibrate.Click += async (_, _) => await UseGameMap(calibrateOnly: true);
        place.Click += async (_, _) => await UseGameMap(calibrateOnly: false);
        worlds.SelectedIndexChanged += (_, _) =>
        {
            if (!updatingWorlds)
            {
                manualFolder = (worlds.SelectedItem as CachedWorld)?.Folder;
                UpdateMap();
            }
        };
        timer.Tick += async (_, _) => await RefreshSession();
        Shown += async (_, _) =>
        {
            status.Text = "正在读取七日杀日志和地图缓存…";
            (install, names) = await Task.Run(() =>
            {
                var directory = GameSession.FindInstall();
                return (directory, ReadNames(directory));
            });
            if (!IsDisposed)
            {
                await RefreshSession();
                if (!IsDisposed)
                    timer.Start();
            }
        };
        FormClosed += (_, _) => timer.Dispose();
    }

    protected override void WndProc(ref Message message)
    {
        if (Program.ShowWindowMessage != 0 && message.Msg == Program.ShowWindowMessage && !placing)
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
            return;
        }
        base.WndProc(ref message);
    }

    private async Task RefreshSession()
    {
        if (scanning)
            return;
        scanning = true;
        try
        {
            var next = await Task.Run(() => GameSession.Scan(install));
            if (IsDisposed)
                return;

            status.Text = next.Connection == null ? next.Status :
                next.Status + (next.Connection.Endpoint.Length == 0 ? "" : $"   ·   {next.Connection.Endpoint}") +
                (next.Connection.World == null ? "" : $"   ·   {next.Connection.World}   /   {next.Connection.SaveName}");
            if (snapshot == null || !snapshot.Cache.Select(entry => (entry.Folder, entry.Name, entry.SaveName))
                .SequenceEqual(next.Cache.Select(entry => (entry.Folder, entry.Name, entry.SaveName))))
            {
                updatingWorlds = true;
                worlds.BeginUpdate();
                worlds.Items.Clear();
                worlds.Items.Add("自动识别会话地图");
                worlds.Items.AddRange(next.Cache);
                worlds.SelectedIndex = 0;
                if (manualFolder != null && Array.FindIndex(next.Cache, entry => entry.Folder == manualFolder) is var index && index >= 0)
                    worlds.SelectedIndex = index + 1;
                else
                    manualFolder = null;
                worlds.EndUpdate();
                updatingWorlds = false;
            }

            snapshot = next;
            UpdateMap();
            UpdateActions();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "暂时无法读取游戏日志，稍后将自动重试。";
        }
        finally
        {
            scanning = false;
        }
    }

    private async void UpdateMap()
    {
        var selected = manualFolder == null ? snapshot?.Current : worlds.SelectedItem as CachedWorld;
        if (selected?.Folder == displayedFolder)
            return;
        displayedFolder = selected?.Folder;
        int request = ++mapRequest;
        allPoints = [];
        map.SetMap(null, null);
        Filter();
        if (selected == null)
            return;
        try
        {
            var loaded = await Task.Run(() => ReadWorld(selected.Folder));
            if (request != mapRequest || IsDisposed)
            {
                loaded.Image?.Dispose();
                return;
            }
            map.SetMap(loaded.Map, loaded.Image);
            allPoints = loaded.Points;
            Filter();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or XmlException or UnauthorizedAccessException)
        {
            if (request == mapRequest)
            {
                displayedFolder = null;
                feedback.Text = "地图缓存暂不可读，稍后将自动重试。";
            }
        }
    }

    private (WorldMapData Map, Poi[] Points, Image? Image) ReadWorld(string folder)
    {
        var data = WorldMapData.Read(folder);
        var pois = data.Placements.Where(placement =>
                !placement.Name.StartsWith("part_", StringComparison.OrdinalIgnoreCase) &&
                !placement.Name.StartsWith("rwg_", StringComparison.OrdinalIgnoreCase) &&
                !placement.Name.StartsWith("tile_", StringComparison.OrdinalIgnoreCase))
            .Select(placement => new Poi(placement, names.GetValueOrDefault(placement.Name, placement.Name)))
            .OrderBy(poi => poi.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return (data, pois, ReadBiomes(folder));
    }

    private static Image? ReadBiomes(string folder)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(folder, "biomes.png"));
            Span<byte> header = stackalloc byte[24];
            file.ReadExactly(header);
            uint width = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
            uint height = BinaryPrimitives.ReadUInt32BigEndian(header[20..24]);
            if (width is 0 or > 4096 || height is 0 or > 4096)
                return null;

            file.Position = 0;
            using var image = Image.FromStream(file);
            return new Bitmap(image);
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Filter()
    {
        var previous = results.SelectedItem as Poi;
        string query = search.Text.Trim();
        var visible = allPoints.Where(poi => poi.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            poi.Placement.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            GameSession.Coordinates(poi.Placement).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        results.BeginUpdate();
        results.Items.Clear();
        results.Items.AddRange(visible);
        results.SelectedItem = previous;
        results.EndUpdate();
        count.Text = $"{visible.Length:N0} / {allPoints.Length:N0} 个兴趣点";
        map.Points = visible;
        SelectPoi(results.SelectedItem as Poi);
    }

    private void SelectPoi(Poi? poi)
    {
        map.Target = poi;
        map.RevealTarget();
        map.Invalidate();
        target.Text = poi == null ? "选择一个兴趣点" : $"{poi.Label}  ·  {GameSession.Coordinates(poi.Placement)}";
        UpdateActions();
        if (!placing)
            feedback.Text = poi == null ? "" : $"游戏内按 M 打开地图，再点「保存路径」。   {poi.Placement.Name}";
    }

    private void UpdateActions()
    {
        copyCoords.Enabled = !placing && map.Target != null;
        place.Enabled = !placing && map.Target != null && snapshot is { IsRunning: true, Current: not null } &&
            snapshot.Current.Folder == displayedFolder;
        calibrate.Enabled = !placing && snapshot?.IsRunning == true;
    }

    private async Task UseGameMap(bool calibrateOnly)
    {
        if (placing)
            return;
        var poi = map.Target;
        var mapFolder = displayedFolder;
        placing = true;
        UpdateActions();
        try
        {
            if (!calibrateOnly)
            {
                var active = await Task.Run(() => GameSession.Scan(install));
                if (poi == null || !active.IsRunning || active.Current == null || active.Current.Folder != mapFolder)
                    throw new InvalidOperationException("请先选择正在游玩的地图。");
            }

            feedback.Text = "正在读取游戏地图…";
            var game = NativeMapWindow.Find();
            await game.Activate();
            var bounds = game.Bounds;
            if (calibrateOnly)
            {
                using var screenshot = game.Capture(bounds);
                using var dialog = new MapCalibrationForm(screenshot);
                Activate();
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    feedback.Text = "已取消地图校准。";
                    return;
                }
                calibration = new Calibration(bounds.Size, dialog.MapArea);
                Directory.CreateDirectory(Path.GetDirectoryName(CalibrationFile)!);
                File.WriteAllText(CalibrationFile, JsonSerializer.Serialize(calibration));
                feedback.Text = "已记录游戏地图范围。选好 POI 后点击「保存路径」。";
                return;
            }

            var mapArea = calibration is { } saved && saved.ClientSize == bounds.Size
                ? saved.Map : NativeWaypoint.DefaultMapArea(bounds.Size);
            var navigator = new NativeWaypoint(game, mapArea);
            var name = await navigator.Place(poi!, progress => feedback.Text = progress);
            feedback.Text = $"已确认原版地图路径 · {name}";
        }
        catch (TimeoutException)
        {
            feedback.Text = "Windows 文字识别超时，请重试。";
            Activate();
        }
        catch (Exception error) when (error is InvalidOperationException or ExternalException or IOException or UnauthorizedAccessException)
        {
            feedback.Text = error.Message;
            Activate();
        }
        finally
        {
            placing = false;
            UpdateActions();
        }
    }

    private static Calibration? ReadCalibration()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Calibration>(File.ReadAllText(CalibrationFile));
            return saved != null && saved.Map.Width > 100 && saved.Map.Height > 100 &&
                new Rectangle(Point.Empty, saved.ClientSize).Contains(saved.Map) ? saved : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void CopyCoordinates()
    {
        if (results.SelectedItem is not Poi selected)
            return;

        try
        {
            Clipboard.SetText(GameSession.Coordinates(selected.Placement));
            feedback.Text = "已复制坐标。按 M 开地图，对照光标坐标，右键选择「保存路径」。";
        }
        catch (ExternalException)
        {
            feedback.Text = "剪贴板正在使用，请再试一次。";
        }
    }

    private static Dictionary<string, string> ReadNames(string? install)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (install == null)
            return labels;
        try
        {
            using var csv = new TextFieldParser(Path.Combine(install, "Data", "Config", "Localization.csv"));
            csv.SetDelimiters(",");
            var header = csv.ReadFields() ?? [];
            int chinese = Array.IndexOf(header, "schinese");
            int english = Array.IndexOf(header, "english");
            while (!csv.EndOfData)
            {
                var row = csv.ReadFields();
                if (row == null || row.Length == 0)
                    continue;
                if (chinese >= 0 && row.Length > chinese && !string.IsNullOrWhiteSpace(row[chinese]))
                    labels[row[0]] = row[chinese];
                else if (english >= 0 && row.Length > english && !string.IsNullOrWhiteSpace(row[english]))
                    labels[row[0]] = row[english];
            }
        }
        catch (Exception error) when (error is IOException or MalformedLineException or UnauthorizedAccessException)
        {
            // Prefab IDs remain searchable when translations are unavailable.
        }
        return labels;
    }
}
