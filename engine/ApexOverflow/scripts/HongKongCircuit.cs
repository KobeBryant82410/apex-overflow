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
        if (!RuntimeAssets.Exists(RouteFile) || !RuntimeAssets.Exists(Root + "workshop/district.bin")) return [];
        const float length = 10000f;
        return [new TrackDef
        {
            Id = "hongkong", Layout = "hongkong", Theme = TrackTheme.City,
            Name = "香港维多利亚港环线", ShortName = "香港", En = "HONG KONG · VICTORIA HARBOUR",
            Tagline = "红磡海面 · 尖沙咀 · 西九龙", Region = "中国香港",
            Description = "从红磡外海的赛道桥向维港发车，经尖沙咀钟楼、广东道驶往西九龙，绕回柯士甸道和尖东海旁。",
            LengthMeters = length, WorldHalf = 3200f, TargetTimeSeconds = length / 29f,
            HalfWidth = 5.2f, ElevationAmp = 0f, Seed = 852, Difficulty = 4,
            Tags = ["维港", "海滨直道", "街道赛"],
            CheckpointNames = ["皇后大道东（主题站）", "尖沙咀钟楼", "西九海滨", "西九文化区", "九龙站", "柯士甸道", "红磡湾"],
            CheckpointStations = [860f, 1940f, 3130f, 4360f, 6330f, 7800f, 9210f],
        }];
    }

    // Smooth ramps up to the two race viaducts. The start straddles the lap seam.
    internal static float DeckHeight(float s)
    {
        static float Span(float x, float start, float end, float ramp) =>
            Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Min(x - start, end - x) / ramp, 0, 1));
        return 5f + 10f * Span(s < 1500 ? s + 10000 : s, 9520, 11150, 245)
                  + 8f * Span(s, 2580, 5010, 200) + 5f * Span(s, 5050, 5720, 140);
    }

    internal static WeatherPreset Weather(int variant) => variant switch
    {
        1 => new() { Name = "港岛积云", SmallCloudCover = 0.32f, LargeCloudCover = 0.47f, Haze = 0.23f, SunEnergyScale = 0.83f },
        2 => new() { Name = "维港骤雨", SmallCloudCover = 0.47f, LargeCloudCover = 0.65f, CloudContrast = 0.58f, Haze = 0.32f, FogScale = 1.24f, Rain = 0.3f, SunEnergyScale = 0.65f },
        _ => new() { Name = "维港晴空", SmallCloudCover = 0.12f, LargeCloudCover = 0.26f, Haze = 0.13f, FogScale = 0.36f, CloudContrast = 0.82f },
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
