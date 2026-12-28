using Godot;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

internal static class CityWorkshop
{
    private static string PathFor(string layout, int number) =>
        $"res://assets/models/{layout}/routes/{number:00}.path";

    public static bool IsAvailable(string layout) =>
        (layout is "geneva" or "hongkong") && RuntimeAssets.Exists(PathFor(layout, 1));

    public static List<Vector2> Read(string layout, int number)
    {
        if (layout is not ("geneva" or "hongkong") || number is < 1 or > 99)
            throw new InvalidDataException("Unknown city workshop route");
        return ReadPath(PathFor(layout, number));
    }

    internal static List<Vector2> ReadPath(string asset)
    {
        using var file = Godot.FileAccess.Open(RuntimeAssets.Resolve(asset), Godot.FileAccess.ModeFlags.Read)
            ?? throw new FileNotFoundException(asset);
        var points = new List<Vector2>();
        while (file.GetPosition() < file.GetLength())
        {
            string[] fields = file.GetCsvLine();
            if (fields.Length == 1 && fields[0].Length == 0) continue;
            if (fields.Length != 2 || !fields[0].IsValidFloat() || !fields[1].IsValidFloat())
                throw new InvalidDataException(asset);
            points.Add(new(fields[0].ToFloat(), fields[1].ToFloat()));
        }
        if (points.Count < 16) throw new InvalidDataException(asset);
        return points;
    }

    public static TrackDef Roll(string layout, int previous, int? seed)
    {
        if (!IsAvailable(layout)) throw new FileNotFoundException($"No workshop routes for {layout}");
        var numbers = new List<int>();
        for (int i = 1; i <= 99; i++)
            if (RuntimeAssets.Exists(PathFor(layout, i))) numbers.Add(i);
        if (seed is int chosen)
        {
            int index = numbers.IndexOf(chosen);
            return Create(layout, numbers[index >= 0 ? index : Mathf.PosMod(chosen, numbers.Count)]);
        }
        if (numbers.Count > 1) numbers.Remove(previous);
        return Create(layout, numbers[System.Random.Shared.Next(numbers.Count)]);
    }

    public static TrackDef Create(string layout, int routeNumber)
    {
        var points = Read(layout, routeNumber);
        double length = 0;
        for (int i = 0; i < points.Count; i++)
            length += points[i].DistanceTo(points[(i + 1) % points.Count]);
        if (length is < 1000 or > 40000 || !double.IsFinite(length))
            throw new InvalidDataException(PathFor(layout, routeNumber));
        bool geneva = layout == "geneva";
        string city = geneva ? "日内瓦" : "香港";
        return new TrackDef
        {
            Id = "workshop", Layout = layout, CityRouteNumber = routeNumber,
            Name = $"{city}路网 · {routeNumber:00}", ShortName = city + "工坊",
            En = geneva ? "GENEVA · ROAD NETWORK" : "HONG KONG · ROAD NETWORK",
            Region = geneva ? "瑞士 · 日内瓦" : "中国香港 · 维港",
            Tagline = "实测城市路网闭环",
            Description = "沿真实城市道路组成的闭环。按 R 换一条路线，按 Q 切换天气。",
            Theme = TrackTheme.City, LengthMeters = (float)length,
            TargetTimeSeconds = (float)length / 29f, WorldHalf = geneva ? 3800f : 4500f,
            HalfWidth = 5.6f, ElevationAmp = 0f, Seed = routeNumber, Difficulty = 5,
            Tags = ["真实路网", "闭环", "连续变向"],
            CheckpointNames = ["第一分段", "第二分段", "第三分段", "第四分段", "第五分段", "第六分段", "最后分段"],
        };
    }
}
