using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ServerPoiNavigator;

internal sealed record CachedWorld(string Folder, string Name, string SaveName, string[] Hosts)
{
    public override string ToString() => $"{Name}  ·  {SaveName}";
}

internal sealed record Connection(string Endpoint, string? World, string? SaveName, string? WorldSource, bool Disconnected);
internal sealed record Snapshot(string Status, Connection? Connection, CachedWorld? Current, CachedWorld[] Cache, bool IsRunning = false);

internal static partial class GameSession
{
    [GeneratedRegex(@"\bINF Connecting to server (?<endpoint>.+?)\.\.\.$")]
    private static partial Regex ConnectLine();

    [GeneratedRegex(@"\bINF createWorld: (?<world>.+?), .*?\(src: (?<source>[^,]+), [^)]+\), (?<save>.+), GameMode[^,]+$")]
    private static partial Regex WorldLine();

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex SteamLibraryPath();

    internal static readonly string[] DataFolders =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "7DaysToDie"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "7DaysToDie"),
    ];

    internal static Snapshot Scan(string? install)
    {
        DateTime? started = FindClientStart();
        var clientLogs = DataFolders
            .SelectMany(folder => Files(Path.Combine(folder, "logs"), "output_log_client__*.txt"))
            .ToArray();
        var activeLogs = started == null ? clientLogs : clientLogs.Concat(DataFolders
            .SelectMany(folder => Files(Path.Combine(folder, "BacktraceLogs"), "Player-*.log")));
        var log = activeLogs
            .Select(path => new FileInfo(path))
            .Where(file => started == null || file.CreationTime >= started.Value.AddSeconds(-15))
            .OrderByDescending(file => file.LastWriteTime)
            .FirstOrDefault();
        var connection = log == null ? null : ReadConnection(log.FullName);
        var cache = DataFolders.SelectMany(ReadCache)
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.SaveName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        if (connection == null)
            return new Snapshot(started == null ? "游戏未运行" : "等待载入世界", null, null, cache, started != null);
        if (connection.Disconnected && started != null)
            return new Snapshot("已断开连接", connection, null, cache, true);
        if (connection.World == null)
            return new Snapshot(started == null ? "游戏未运行" : "正在等待游戏载入世界", connection, null, cache, started != null);

        var matching = cache.Where(entry =>
            entry.Name.Equals(connection.World, StringComparison.OrdinalIgnoreCase) &&
            entry.SaveName.Equals(connection.SaveName, StringComparison.OrdinalIgnoreCase) &&
            entry.Hosts.Contains(connection.Endpoint, StringComparer.OrdinalIgnoreCase)).ToArray();
        CachedWorld? current = null;
        if (connection.WorldSource == "LocalSave" && matching.Length == 1)
            current = matching[0];
        else if (connection.WorldSource is "GameData" or "UserDataPath")
            current = FindLocalWorld(connection, install);

        string status = started == null ? "游戏未运行 · 最近载入地图" :
            connection.Endpoint.Length == 0 ? "游戏已载入本地地图" : "游戏已载入服务器地图";
        if (current == null)
            status = started == null ? "游戏未运行 · 可手动查看已下载地图" : "当前会话的地图缓存尚未匹配，可手动选择";
        return new Snapshot(status, connection, current, cache, started != null);
    }

    internal static Connection? ReadConnection(string logPath)
    {
        using var input = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(input);
        Connection? connection = null;
        while (reader.ReadLine() is { } line)
        {
            var connect = ConnectLine().Match(line);
            if (connect.Success)
            {
                connection = new Connection(connect.Groups["endpoint"].Value.Trim(), null, null, null, false);
                continue;
            }

            var world = WorldLine().Match(line);
            if (world.Success)
            {
                string source = world.Groups["source"].Value;
                if (connection == null || connection.Disconnected)
                {
                    if (source is not ("GameData" or "UserDataPath"))
                        continue;
                    connection = new Connection("", null, null, null, false);
                }
                connection = connection with
                {
                    World = world.Groups["world"].Value,
                    SaveName = world.Groups["save"].Value,
                    WorldSource = source
                };
            }
            else if (connection != null && (line.Contains("DisconnectedFromServer:", StringComparison.Ordinal) ||
                line.Contains("Disconnected from game server", StringComparison.Ordinal) ||
                line.Contains("INF [NET] Client stopped", StringComparison.Ordinal) ||
                line.Contains("INF World.Unload", StringComparison.Ordinal)))
            {
                connection = connection with { Disconnected = true };
            }
        }
        return connection;
    }

    private static IEnumerable<CachedWorld> ReadCache(string root)
    {
        var saves = Path.Combine(root, "SavesLocal");
        if (!Directory.Exists(saves))
            yield break;

        foreach (var path in Directory.GetDirectories(saves))
        {
            var entry = ReadCacheEntry(path);
            if (entry != null)
                yield return entry;
        }
    }

    private static CachedWorld? ReadCacheEntry(string path)
    {
        var world = Path.Combine(path, "World");
        if (!HasMap(world) || !File.Exists(Path.Combine(world, "completed")))
            return null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
            using var info = XmlReader.Create(Path.Combine(path, "RemoteWorldInfo.xml"), settings);
            var data = XElement.Load(info);
            if (data.Name != "RemoteWorldInfo" || data.Attribute("worldName") is not { Value: { Length: > 0 } name })
                return null;

            var hosts = File.ReadAllLines(Path.Combine(path, "hosts.txt"))
                .Select(host => host.Trim()).Where(host => host.Length > 0).ToArray();
            return new CachedWorld(world, name, (string?)data.Attribute("gameName") ?? "", hosts);
        }
        catch (Exception error) when (error is IOException or XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static CachedWorld? FindLocalWorld(Connection connection, string? install)
    {
        var world = connection.World!;
        if (world.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || world is "." or "..")
            return null;

        var folders = connection.WorldSource == "GameData" && install != null
            ? [Path.Combine(install, "Data", "Worlds", world)]
            : DataFolders.Select(root => Path.Combine(root, "GeneratedWorlds", world)).ToArray();
        var matches = folders.Where(HasMap).ToArray();
        return matches.Length == 1
            ? new CachedWorld(matches[0], world, connection.SaveName ?? "", [])
            : null;
    }

    private static bool HasMap(string path) =>
        File.Exists(Path.Combine(path, "map_info.xml")) && File.Exists(Path.Combine(path, "prefabs.xml"));

    private static IEnumerable<string> Files(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern) : [];

    private static DateTime? FindClientStart()
    {
        DateTime? started = null;
        foreach (var process in Process.GetProcessesByName("7DaysToDie"))
        {
            using (process)
            {
                try
                {
                    if (started == null || process.StartTime > started)
                        started = process.StartTime;
                }
                catch (InvalidOperationException)
                {
                    // The process exited during the scan.
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Windows denied querying this process.
                }
            }
        }
        return started;
    }

    internal static string? FindInstall()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrWhiteSpace(steam))
            return null;

        var libraries = new List<string> { steam };
        try
        {
            var config = File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
            libraries.AddRange(SteamLibraryPath().Matches(config)
                .Select(match => match.Groups[1].Value.Replace(@"\\", @"\")));
        }
        catch (IOException)
        {
            // The default Steam library can still be available.
        }
        return libraries.Select(library => Path.Combine(library, "steamapps", "common", "7 Days To Die"))
            .FirstOrDefault(install => File.Exists(Path.Combine(install, "7DaysToDie.exe")));
    }

    internal static string Coordinates(PrefabPlacement poi) => string.Create(CultureInfo.InvariantCulture,
        $"{Math.Abs((long)poi.Z)} {(poi.Z >= 0 ? "N" : "S")}  {Math.Abs((long)poi.X)} {(poi.X >= 0 ? "E" : "W")}");
}
