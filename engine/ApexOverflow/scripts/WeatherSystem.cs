using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>
/// 轻量天气预设层：参数结构参考 MIT 许可的 TCA Weather System（kS222138/TCA_Weather_System）
/// 中 double-layer cloud cover / cloud speed / fog density / rain intensity 的状态划分，
/// 由 Godot 原生 SkyAtmosphere 与 Environment 消费，不依赖 GDScript 插件运行时。
/// </summary>
public sealed class WeatherPreset
{
    public string Name = "Clear";
    public float SmallCloudCover = 0.20f;
    public float LargeCloudCover = 0.40f;
    public float CloudDensity = 0.92f;
    public float CloudSpeed = 1.0f;
    public float CloudContrast = 0.72f;
    public float FogScale = 1.0f;
    public float Haze = 0.22f;
    public float Rain = 0.0f;
    public float SunEnergyScale = 1.0f;
    public float ExposureScale = 1.0f;
    public float SunsetWarmth = 0.0f;
    public Color CloudInner = new("#fffdf8");
    public Color CloudOuter = new("#909db0");
}

public static class WeatherSystem
{
    private static readonly WeatherPreset[] AlpinePresets =
    {
        new() { Name = "雪峰晴空", SmallCloudCover = 0.12f, LargeCloudCover = 0.28f, CloudDensity = 0.92f, CloudContrast = 0.84f, Haze = 0.12f, FogScale = 0.72f, SunEnergyScale = 0.70f, ExposureScale = 0.92f, CloudInner = new("#f6f8fb"), CloudOuter = new("#8193a8") },
        new() { Name = "高原流云", SmallCloudCover = 0.22f, LargeCloudCover = 0.40f, CloudDensity = 0.88f, CloudContrast = 0.74f, Haze = 0.20f, FogScale = 0.94f, SunEnergyScale = 0.58f, ExposureScale = 0.90f, CloudInner = new("#edf2f7"), CloudOuter = new("#7d8ea3") },
        new() { Name = "雪线薄雾", SmallCloudCover = 0.32f, LargeCloudCover = 0.50f, CloudDensity = 0.80f, CloudSpeed = 0.72f, CloudContrast = 0.60f, Haze = 0.32f, FogScale = 1.12f, SunEnergyScale = 0.48f, ExposureScale = 0.90f, CloudInner = new("#e3eaf0"), CloudOuter = new("#8996a5") },
    };

    private static readonly WeatherPreset[] RedwoodPresets =
    {
        new() { Name = "林间晨雾", SmallCloudCover = 0.28f, LargeCloudCover = 0.46f, CloudDensity = 0.82f, CloudSpeed = 0.70f, CloudContrast = 0.66f, Haze = 0.30f, FogScale = 1.08f, SunEnergyScale = 0.82f, ExposureScale = 0.94f, CloudInner = new("#ece8dc"), CloudOuter = new("#848b82") },
        new() { Name = "金叶透光", SmallCloudCover = 0.18f, LargeCloudCover = 0.36f, CloudDensity = 0.90f, CloudContrast = 0.80f, Haze = 0.16f, FogScale = 0.80f, SunEnergyScale = 0.74f, ExposureScale = 0.95f, SunsetWarmth = 0.14f, CloudInner = new("#fff0d4"), CloudOuter = new("#87909a") },
        new() { Name = "雨林层云", SmallCloudCover = 0.40f, LargeCloudCover = 0.58f, CloudDensity = 0.86f, CloudSpeed = 0.88f, CloudContrast = 0.62f, Haze = 0.36f, FogScale = 1.10f, Rain = 0.30f, SunEnergyScale = 0.56f, ExposureScale = 0.93f, CloudInner = new("#d7ddd2"), CloudOuter = new("#737e7d") },
    };

    private static readonly WeatherPreset[] DunePresets =
    {
        new() { Name = "赤漠晴霞", SmallCloudCover = 0.12f, LargeCloudCover = 0.28f, CloudDensity = 0.86f, CloudContrast = 0.82f, Haze = 0.14f, FogScale = 0.78f, SunEnergyScale = 0.58f, ExposureScale = 0.90f, SunsetWarmth = 0.06f, CloudInner = new("#f8dfc4"), CloudOuter = new("#8e7e96") },
        new() { Name = "风成沙霭", SmallCloudCover = 0.24f, LargeCloudCover = 0.46f, CloudDensity = 0.72f, CloudSpeed = 1.35f, CloudContrast = 0.66f, Haze = 0.36f, FogScale = 1.12f, SunEnergyScale = 0.46f, ExposureScale = 0.88f, SunsetWarmth = 0.10f, CloudInner = new("#e8c9b1"), CloudOuter = new("#9b8588") },
        new() { Name = "落日金尘", SmallCloudCover = 0.24f, LargeCloudCover = 0.42f, CloudDensity = 0.80f, CloudContrast = 0.78f, Haze = 0.24f, FogScale = 0.92f, SunEnergyScale = 0.50f, ExposureScale = 0.88f, SunsetWarmth = 0.16f, CloudInner = new("#ffd4a5"), CloudOuter = new("#947d8c") },
    };

    private static readonly WeatherPreset[] CityPresets =
    {
        new() { Name = "云湾晴空", SmallCloudCover = 0.14f, LargeCloudCover = 0.30f, CloudDensity = 0.90f, CloudContrast = 0.84f, Haze = 0.12f, FogScale = 0.82f, SunEnergyScale = 1.00f, ExposureScale = 1.00f, CloudInner = new("#fffdf8"), CloudOuter = new("#8aa3bb") },
        new() { Name = "港湾薄云", SmallCloudCover = 0.26f, LargeCloudCover = 0.44f, CloudDensity = 0.88f, CloudSpeed = 0.82f, CloudContrast = 0.74f, Haze = 0.20f, FogScale = 0.95f, SunEnergyScale = 0.88f, ExposureScale = 0.98f, CloudInner = new("#f8fafc"), CloudOuter = new("#8297ad") },
        new() { Name = "午后金雨", SmallCloudCover = 0.42f, LargeCloudCover = 0.58f, CloudDensity = 0.86f, CloudSpeed = 1.06f, CloudContrast = 0.66f, Haze = 0.28f, FogScale = 1.08f, Rain = 0.24f, SunEnergyScale = 0.72f, ExposureScale = 0.96f, SunsetWarmth = 0.12f, CloudInner = new("#ffe4c6"), CloudOuter = new("#8495aa") },
    };

    private static WeatherPreset[] Pool(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => AlpinePresets,
        TrackTheme.Redwood => RedwoodPresets,
        TrackTheme.Dune => DunePresets,
        _ => CityPresets,
    };

    public static int VariantCount(TrackTheme theme) => Pool(theme).Length;

    public static WeatherPreset PresetAt(TrackTheme theme, int index)
    {
        WeatherPreset[] pool = Pool(theme);
        int wrapped = ((index % pool.Length) + pool.Length) % pool.Length;
        return pool[wrapped];
    }

    public static WeatherPreset Pick(TrackTheme theme, int seed)
    {
        WeatherPreset[] pool = Pool(theme);
        int tick = (int)((Time.GetTicksMsec() / 1000UL) & 0x7fffffffUL);
        int index = Math.Abs((seed * 31 + tick) % pool.Length);
        return pool[index];
    }
}
