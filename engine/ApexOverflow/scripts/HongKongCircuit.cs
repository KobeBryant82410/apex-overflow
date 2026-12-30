using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class HongKongCircuit
{
    internal const string Root = "res://assets/models/hongkong/";
    internal const float Shoulder = 1.1f;
    private const string RouteFile = Root + "routes/victoria-harbour.path";
    internal static List<Vector2> BuildPath() => CityWorkshop.ReadPath(RouteFile);

    internal static TrackDef[] CatalogueTracks()
    {
        if (!RuntimeAssets.Exists(RouteFile) || !RuntimeAssets.Exists(Root + "routes/night-district.bin") || !RuntimeAssets.Exists(Root + "routes/night-road.csv")) return [];
        const float length = 19722.29f;
        return [new TrackDef
        {
            Id = "hongkong", Layout = "hongkong", Theme = TrackTheme.City,
            Name = "香港维多利亚港环线", ShortName = "香港", En = "HONG KONG · VICTORIA HARBOUR",
            Tagline = "中环海滨 · 尖沙咀 · 西九龙", Region = "中国香港",
            Description = "从龙和道沿维港驶向湾仔，穿过红隧，经尖沙咀、旺角与西九龙，再由西隧返回中环码头。",
            LengthMeters = length, WorldHalf = 4200f, TargetTimeSeconds = length / 29f,
            HalfWidth = 3.3f, ElevationAmp = 0f, Seed = 852, Difficulty = 4,
            Tags = ["维港", "海滨直道", "街道赛"],
            CheckpointNames = ["湾仔海旁", "梳士巴利道", "广东道", "卫理道", "亚皆老街", "西九龙公路", "中环码头"],
            CheckpointStations = [1620f, 5330f, 6710f, 9130f, 10520f, 13800f, 18820f],
        }];
    }

    private static readonly System.Lazy<Vector2[]> Profile = new(() =>
    {
        var rows = new List<Vector2>();
        using var file = FileAccess.Open(RuntimeAssets.Resolve(Root + "routes/night-road.csv"), FileAccess.ModeFlags.Read);
        while (file.GetPosition() < file.GetLength())
        {
            var row = file.GetCsvLine();
            if (row.Length == 3) rows.Add(new Vector2(float.Parse(row[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(row[2])));
        }
        return rows.ToArray();
    });
    private static Vector2 Road(float s)
    {
        var rows = Profile.Value;
        float index = Mathf.PosMod(s,19722.29f) * rows.Length / 19722.29f;
        int i = Mathf.FloorToInt(index);
        return rows[i % rows.Length].Lerp(rows[(i+1) % rows.Length],index-i);
    }
    internal static float HalfWidth(float s) => Road(s).X;
    internal static int Lanes(float s) => Mathf.RoundToInt(Road(s).Y);
    internal static float DeckHeight(float s)
    {
        // Hoi Fai Road is grade-separated. The flat district datum is 4.78 m.
        float ramp = Mathf.Clamp(Mathf.Min(s-11980f,12238f-s)/87f,0f,1f);
        // ELEVATION is a level code. Crossing depths and gradients are designed.
        static float Bore(float station,float a,float b) =>
            Mathf.SmoothStep(0,1,Mathf.Clamp(Mathf.Min(station-a,b-station)/340f,0f,1f));
        return 5f + 5.8f * Mathf.SmoothStep(0,1,ramp)
            - 23f * (Bore(s,2199,4046) + Bore(s,14541,16503));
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
        if (from.S % 10f >= 4f) return;
        int lanes = official ? Lanes(from.S) : 2;
        for (int i=1; i<lanes; i++)
        {
            float u = 2f*i/lanes - 1f;
            Stripe(u*halfWidth, .12f, white, u*(endWidth-halfWidth));
        }
    }
}
