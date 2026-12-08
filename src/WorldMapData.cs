using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace ServerPoiNavigator;

internal sealed class WorldMapData
{
    public readonly int Width;
    public readonly int Height;
    public readonly List<PrefabPlacement> Placements;

    private WorldMapData(int width, int height, List<PrefabPlacement> placements)
    {
        Width = width;
        Height = height;
        Placements = placements;
    }

    public static WorldMapData Read(string worldFolder)
    {
        var info = ReadRoot(Path.Combine(worldFolder, "map_info.xml"), "MapInfo");
        string? size = null;
        foreach (var property in info.Elements("property"))
        {
            if ((string?)property.Attribute("name") == "HeightMapSize")
            {
                size = (string?)property.Attribute("value");
                break;
            }
        }

        if (!TryReadCoordinates(size, 2, out var width, out var height, out _) || width <= 0 || height <= 0)
            throw new InvalidDataException("map_info.xml has no valid HeightMapSize.");

        var placements = new List<PrefabPlacement>();
        var prefabs = ReadRoot(Path.Combine(worldFolder, "prefabs.xml"), "prefabs");
        foreach (var node in prefabs.Elements("decoration"))
        {
            var name = (string?)node.Attribute("name");
            if ((string?)node.Attribute("type") != "model" || string.IsNullOrWhiteSpace(name) ||
                !TryReadCoordinates((string?)node.Attribute("position"), 3, out var x, out var y, out var z))
                continue;

            placements.Add(new PrefabPlacement(name!, x, y, z));
        }

        return new WorldMapData(width, height, placements);
    }

    private static XElement ReadRoot(string file, string expected)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        using var reader = XmlReader.Create(file, settings);
        var root = XDocument.Load(reader).Root;
        if (root?.Name != expected)
            throw new InvalidDataException($"Expected <{expected}> in {Path.GetFileName(file)}.");
        return root;
    }

    private static bool TryReadCoordinates(string? value, int count, out int x, out int y, out int z)
    {
        x = y = z = 0;
        var parts = value?.Split(',');
        return parts?.Length == count &&
            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) &&
            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) &&
            (count == 2 || int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out z));
    }
}

internal readonly struct PrefabPlacement
{
    public readonly string Name;
    public readonly int X;
    public readonly int Y;
    public readonly int Z;

    public PrefabPlacement(string name, int x, int y, int z)
    {
        Name = name;
        X = x;
        Y = y;
        Z = z;
    }
}
