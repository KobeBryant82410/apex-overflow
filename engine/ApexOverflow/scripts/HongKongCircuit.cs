using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class HongKongCircuit
{
    internal const string Root = "res://assets/models/hongkong/";
    internal const float Shoulder = 1.1f;
    private const string RouteFile = Root + "routes/tsim-sha-tsui.path";
    internal static List<Vector2> BuildPath() => CityWorkshop.ReadPath(RouteFile);

    internal static TrackDef[] CatalogueTracks()
    {
        if (!RuntimeAssets.Exists(RouteFile) || !RuntimeAssets.Exists(Root + "workshop/district.bin")) return [];
        const float length = 3721.887f;
        return [new TrackDef
        {
            Id = "hongkong", Layout = "hongkong", Theme = TrackTheme.City,
            Name = "香港尖沙咀海滨环线", ShortName = "香港", En = "HONG KONG · TSIM SHA TSUI",
            Tagline = "梳士巴利道 · 九龙公园 · 尖东海旁", Region = "中国香港",
            Description = "从梳士巴利道向西发车，沿广东道掠过九龙公园。右转进入柯士甸道，经尖东弯道回到海旁。",
            LengthMeters = length, WorldHalf = 2200f, TargetTimeSeconds = length / 29f,
            HalfWidth = 5.6f, ElevationAmp = 0f, Seed = 852, Difficulty = 3,
            Tags = ["维港", "海滨直道", "街道赛"],
            CheckpointNames = ["梳士巴利道", "广东道", "九龙公园", "柯士甸道", "尖东入口", "尖东弯", "海滨长廊"],
            CheckpointStations = [360f, 780f, 1250f, 1850f, 2400f, 2840f, 3360f],
        }];
    }

    internal static WeatherPreset Weather(int variant) => variant switch
    {
        1 => new() { Name = "港岛积云", SmallCloudCover = 0.32f, LargeCloudCover = 0.47f, Haze = 0.23f, SunEnergyScale = 0.83f },
        2 => new() { Name = "维港骤雨", SmallCloudCover = 0.47f, LargeCloudCover = 0.65f, CloudContrast = 0.58f, Haze = 0.32f, FogScale = 1.24f, Rain = 0.3f, SunEnergyScale = 0.65f },
        _ => new() { Name = "维港晴空", SmallCloudCover = 0.12f, LargeCloudCover = 0.26f, Haze = 0.13f, FogScale = 0.78f, CloudContrast = 0.82f },
    };

    internal static void MarkLanes(MeshBatch lines, Vector3 start, Vector3 end, RouteSample from, RouteSample to, float halfWidth)
    {
        void Stripe(float center, float width, Color paint)
        {
            float left = center - width * 0.5f;
            float right = center + width * 0.5f;
            lines.Quad(start + from.Right * left, end + to.Right * left,
                end + to.Right * right, start + from.Right * right, paint, Vector3.Up);
        }

        Color white = new("#f1f0e7");
        Color yellow = new("#ffcc36");
        for (int side = -1; side <= 1; side += 2)
        {
            Stripe(side * (halfWidth - 0.14f), 0.10f, yellow);
            Stripe(side * (halfWidth - 0.34f), 0.10f, yellow);
        }
        if (from.S % 10f < 4f) Stripe(0f, 0.12f, white);
    }
}
