using Godot;
using System.Collections.Generic;
using System.IO;
using FileAccess = Godot.FileAccess;

namespace ApexOverflowNative;

internal static class HongKongCircuit
{
    internal const string Root = "res://assets/models/hongkong/";
    internal const float Shoulder = 1.1f;
    private const string RouteFile = Root + "routes/victoria-harbour.path";
    internal static List<Vector2> BuildPath() => ReadPath(RouteFile);

    private static List<Vector2> ReadPath(string asset)
    {
        using var file = FileAccess.Open(RuntimeAssets.Resolve(asset), FileAccess.ModeFlags.Read)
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

    internal static TrackDef[] CatalogueTracks()
    {
        if (!RuntimeAssets.Exists(RouteFile) || !RuntimeAssets.Exists(Root + "routes/night-district.bin") || !RuntimeAssets.Exists(Root + "routes/night-road.csv")) return [];
        const float length = Length;
        return [new TrackDef
        {
            Id = "hongkong", Layout = "hongkong", Theme = TrackTheme.City,
            Name = "香港 · 中环穿城", ShortName = "香港", En = "HONG KONG · CENTRAL",
            Tagline = "遮打道 · 金钟 · 维港两岸", Region = "中国香港",
            Description = "从民耀街出发，经德辅道中、遮打道（工作日）和金钟道前往湾仔，由红隧到尖沙咀，再经西九龙和西隧返回中环。",
            LengthMeters = length, WorldHalf = 4200f, TargetTimeSeconds = length / 29f,
            HalfWidth = 5.25f, ElevationAmp = 0f, Seed = 852, Difficulty = 4,
            Tags = ["维港", "中环", "街道赛"],
            CheckpointNames = ["遮打道", "轩尼诗道", "会议道", "漆咸道南", "广东道", "樱桃街", "西九龙公路"],
            CheckpointStations = [1395.7f, 2748.8f, 3919.8f, 8083.1f, 11562.4f, 13542.5f, 14759.3f],
        }];
    }

    // Station intervals with clearance for the rail and shoulder. Taper within each end.
    private static readonly Vector2[] Widening = [
        new(320.0f,756.5f), new(830.5f,1297.8f), new(1357.8f,1948.0f), new(2055.7f,2686.1f),
        new(2728.1f,2838.9f), new(2990.1f,3110.1f), new(3556.0f,4734.1f), new(6780.5f,7281.9f),
        new(7321.7f,7470.7f), new(7578.4f,7762.5f), new(7892.2f,8716.2f), new(9018.7f,9329.2f),
        new(9375.2f,9523.2f), new(9565.2f,9869.0f), new(10198.9f,10647.3f), new(11011.0f,11236.8f),
        new(11286.8f,11772.1f), new(11808.0f,11931.5f), new(12087.8f,12272.4f), new(12953.9f,14180.9f),
        new(14499.8f,15693.2f), new(17876.8f,18343.0f), new(20846.3f,21035.7f),
    ];
    private static readonly System.Lazy<Vector2[]> Profile = new(() =>
    {
        var rows = new List<Vector2>();
        using var file = FileAccess.Open(RuntimeAssets.Resolve(Root + "routes/night-road.csv"), FileAccess.ModeFlags.Read);
        while (file.GetPosition() < file.GetLength())
        {
            var row = file.GetCsvLine();
            if (row.Length == 3) rows.Add(new Vector2(float.Parse(row[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(row[2])));
        }
        for (int i = 0; i < rows.Count; i++)
        {
            float station = Length * i / rows.Count;
            foreach (var span in Widening)
            {
                if (station < span.X) break;
                if (station > span.Y) continue;
                float edge = Mathf.Min(station - span.X, span.Y - station);
                rows[i] += Vector2.Right * (.5f * Mathf.SmoothStep(0f, 38f, edge));
                break;
            }
        }
        return rows.ToArray();
    });
    private static Vector2 Road(float s)
    {
        var rows = Profile.Value;
        float index = Mathf.PosMod(s,Length) * rows.Length / Length;
        int i = Mathf.FloorToInt(index);
        return rows[i % rows.Length].Lerp(rows[(i+1) % rows.Length],index-i);
    }
    // Carriageway only. Kerbs, service walks and lining are outside this profile.
    internal static float HalfWidth(float s)
    {
        float half=Road(s).X;
        foreach(var t in Structures.Value)
        {
            if(t.Rise>=0)continue;
            float distance=Mathf.Max(t.Start-s,s-t.End);
            if(distance>=85)continue;
            float bore=t.End-t.Start<500?5.25f:t.Name.StartsWith("西")?5.5f:3.65f;
            return Mathf.Lerp(bore,half,Mathf.SmoothStep(0,85,Mathf.Max(0,distance)));
        }
        return half;
    }
    internal static bool OnTunnelApproachOrInside(float s)
    {
        foreach(var t in Structures.Value)if(t.Rise<0 && s>=t.Start-(t.End-t.Start>500?58:0) && s<=t.End)return true;
        return false;
    }
    internal static int Lanes(float s)
    {
        foreach(var t in Structures.Value)
            if(t.Rise<0 && s>=t.Start-35 && s<=t.End+35)return t.Name.StartsWith("西")?3:2;
        return Mathf.RoundToInt(Road(s).Y);
    }
    internal const float Length = 21044.531f;
    private static readonly System.Lazy<List<Vector2>> Concrete = new(() =>
    {
        var spans = new List<Vector2>();
        foreach (var row in HongKongWorkshop.Rows("routes/road-surface.csv"))
            if (row[2] == "1") spans.Add(new(row[0].ToFloat(),row[1].ToFloat()));
        return spans;
    });
    internal static bool IsConcrete(float s)
    {
        foreach (var span in Concrete.Value) if (s>=span.X && s<span.Y) return true;
        return false;
    }
    internal record struct Structure(float Start, float End, float Rise, float Ramp, string Name);
    internal static readonly System.Lazy<List<Structure>> Structures = new(() =>
    {
        var result = new List<Structure>();
        using var file = FileAccess.Open(RuntimeAssets.Resolve(Root + "routes/central-structures.csv"), FileAccess.ModeFlags.Read);
        while (file.GetPosition() < file.GetLength())
        {
            var row = file.GetCsvLine();
            if (row.Length == 5) result.Add(new(row[0].ToFloat(),row[1].ToFloat(),row[2].ToFloat(),row[3].ToFloat(),row[4]));
        }
        return result;
    });
    internal static bool NearStructure(float s)
    {
        foreach (var section in Structures.Value)
            if (s >= section.Start-20 && s <= section.End+20) return true;
        return false;
    }
    internal static float DeckHeight(float s)
    {
        foreach (var section in Structures.Value)
        {
            float d = Mathf.Min(s-section.Start, section.End-s);
            if (d >= 0) return 5f + section.Rise * Mathf.SmoothStep(0,1,Mathf.Min(1,d/(section.Rise < -10 ? Mathf.Min(section.Ramp,145f) : section.Ramp)));
        }
        return 5f;
    }

    internal static WeatherPreset Weather(int variant) => variant switch
    {
        1 => new() { Name = "港岛积云", SmallCloudCover = 0.32f, LargeCloudCover = 0.47f, Haze = 0.23f, SunEnergyScale = 0.83f },
        2 => new() { Name = "维港骤雨", SmallCloudCover = 0.47f, LargeCloudCover = 0.65f, CloudContrast = 0.58f, Haze = 0.32f, FogScale = 1.24f, Rain = 0.3f, SunEnergyScale = 0.65f },
        _ => new() { Name = "维港晴空", SmallCloudCover = 0.12f, LargeCloudCover = 0.26f, Haze = 0.13f, FogScale = 0.36f, CloudContrast = 0.82f },
    };

    internal static void MarkLanes(MeshBatch lines, Vector3 start, Vector3 end, RouteSample from, RouteSample to, float halfWidth, float endWidth, bool official)
    {
        void Stripe(float center, float width, Color paint, float shift)
        {
            float left = center - width * 0.5f;
            float right = center + width * 0.5f;
            lines.Quad(start + from.Right * left, end + to.Right * (left+shift),
                end + to.Right * (right+shift), start + from.Right * right, paint, Vector3.Up);
        }

        Color white = new("#f1f0e7");
        Color yellow = new("#ffcc36");
        for (int side = -1; side <= 1; side += 2)
        {
            Stripe(side * (halfWidth - 0.14f), 0.10f, yellow, side*(endWidth-halfWidth));
            Stripe(side * (halfWidth - 0.34f), 0.10f, yellow, side*(endWidth-halfWidth));
        }
        if (from.S % 10f >= 4f && !OnTunnelApproachOrInside(from.S)) return;
        int lanes = official ? Lanes(from.S) : 2;
        for (int i=1; i<lanes; i++)
        {
            float u = 2f*i/lanes - 1f;
            Stripe(u*halfWidth, .12f, white, u*(endWidth-halfWidth));
        }
    }
}
