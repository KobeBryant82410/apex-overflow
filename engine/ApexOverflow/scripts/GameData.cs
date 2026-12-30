using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

public enum TrackTheme
{
    Alpine,
    Redwood,
    Dune,
    City,
    Endless,
}

public sealed class VehicleDef
{
    public string Id = "";
    public string Name = "";
    public string ShortName = "";
    public string En = "";
    public string ClassName = "";
    public string Badge = "";
    public string Tagline = "";
    public string Description = "";
    public string EngineLabel = "";
    public string Drive = "AWD";
    public string LiveryName = "";
    public string ModelPath = "";
    public string SourceNote = "";

    public float Mass = 1400f;
    public float TankLiters = 95f;
    public float TimeCompression = 1f;
    public float PowerHp = 600f;
    public float Accel = 12f;
    public float TopSpeed = 80f;
    public float BrakeDecel = 30f;
    public float ReverseTop = 15f;
    public float SteerMaxDeg = 36f;
    public float Grip = 9f;
    public float HandbrakeGrip = 2.2f;
    public float YawGrip = 1f;
    public float HandbrakeYawBoost = 1.32f;
    public float OffroadRetention = 0.45f;
    public float BurnBase = 0.17f;
    public float WheelBase = 2.65f;
    public float TrackWidth = 1.64f;
    public float CarLength = 4.55f;
    public float CarWidth = 1.96f;
    public float CarHeight = 1.18f;
    public float WheelRadius = 0.34f;
    public int TriCount;

    public Color Primary = new("#ff3d3d");
    public Color Secondary = new("#1b1b22");
    public Color Accent = new("#ffd166");

    // GLB 归一化参数（对齐网页版 HighPolyCar 的朝向/缩放约定）。
    public float ModelYawRad = Mathf.Pi;
    public float ModelPitchRad = 0f;
    public Vector3 ModelScale = Vector3.One;
    public float ModelLiftY = 0f;
    public float VisualWheelRadius = 0.34f;

    public float SpeedRating, AccelRating, HandlingRating, OffroadRating, DriftRating;

    public string RatingsText => $"速度 {SpeedRating:0.#} · 加速 {AccelRating:0.#} · 操控 {HandlingRating:0.#} · 越野 {OffroadRating:0.#} · 漂移 {DriftRating:0.#}";
    public string FuelRangeHint => $"{TankLiters:0} L 油箱";
}

public sealed class TrackDef
{
    public string Id = "";
    public string Name = "";
    public string ShortName = "";
    public string En = "";
    public string Tagline = "";
    public string Region = "";
    public string Description = "";
    public string Mode = "lap"; // "lap" | "endless"
    public string Layout = "harmonics";
    public TrackTheme Theme = TrackTheme.Alpine;
    public float LengthMeters = 15000f;
    public float WorldHalf = 2600f;
    public float TargetTimeSeconds = 600f;
    public int Laps = 1;
    public float HalfWidth = 11f;
    public float ElevationAmp = 18f;
    public int Seed = 1001;
    public int Difficulty = 2;
    public string[] Tags = Array.Empty<string>();
    public string[] CheckpointNames = Array.Empty<string>();
    public float[] CheckpointStations = Array.Empty<float>();

    public string LengthText => LengthMeters >= 1000f ? $"{LengthMeters / 1000f:0.0} km" : $"{LengthMeters:0} m";
    public string DurationText
    {
        get
        {
            int min = Mathf.RoundToInt(TargetTimeSeconds / 60f);
            return Mode == "endless" ? $"无尽 · 约 {min} 分钟" : Mode == "sprint" ? $"点对点 · 约 {min} 分钟" : $"约 {min} 分钟";
        }
    }
    public string ModeLabel => Mode switch
    {
        "endless" => "无尽挑战",
        "sprint" => "点对点计时",
        _ => "计时环线",
    };
    public bool IsEndless => Mode == "endless";
    public int CityRouteNumber;
    public bool IsWorld => Layout is "geneva" or "hongkong" or "zurich";
    public bool Available = true;
}

public sealed class ThemeStyle
{
    public TrackTheme Theme;
    public bool Night;
    public bool Wet;
    public bool Snow;
    public Color SkyTop;
    public Color SkyHorizon;
    public Color SkyGround;
    public Color FogColor;
    public Color SunColor;
    public Color AmbientColor;
    public float SunEnergy = 1.2f;
    public float AmbientEnergy = 0.5f;
    public float Exposure = 1.0f;
    public float GlowIntensity = 0.7f;
    public float FogDensity = 0.0007f;
    public float Roughness = 0.55f;
    public float TerrainDetail = 1.0f;
    public float SunPitchDeg = -42f;
    public float SunYawDeg = -35f;
    public Color GroundNear;
    public Color GroundFar;
    public Color RockColor;
    public Color FoliageColor;
    public Color FoliageAccent;
    public Color RoadColor;
    public Color RoadEdge;
    public Color AccentA;
    public Color AccentB;
    public Color BuildingBody;
    public Color WindowWarm;
    public Color WindowCool;
    public Color MountainColor;
    public Color MountainSnow;
}

public static class GameData
{
    public static readonly VehicleDef[] Vehicles =
    {
        new VehicleDef
        {
            Id = "apex-gt",
            Name = "458 Apex GT",
            ShortName = "Apex GT",
            En = "APEX GT",
            ClassName = "公路旗舰超跑",
            Badge = "原生高模 · 358,788 面",
            Tagline = "中置 V8 自吸 · 宽体四驱 · 为高速走线而生",
            Description = "长轴距、低重心、最强极速与再加速。泥地容错一般，适合天脊环线、落日峡谷公路段与无尽模式都市高速。",
            EngineLabel = "4.5L V8 自然吸气",
            Drive = "AWD",
            LiveryName = "赛道红 TRACK RED",
            Primary = new Color("#a31822"),
            Secondary = new Color("#24090c"),
            Accent = new Color("#e8c56e"),
            ModelPath = "res://assets/models/ferrari_decoded.glb",
            SourceNote = "Ferrari 开源高模 · 358,788 三角面 · 完整内饰与独立材质分区",
            Mass = 1485f,
            TankLiters = 95f,
            PowerHp = 610f,
            Accel = 13.2f,
            TopSpeed = 88f,
            BrakeDecel = 32f,
            SteerMaxDeg = 35f,
            Grip = 9.4f,
            HandbrakeGrip = 2.8f,
            HandbrakeYawBoost = 1.18f,
            OffroadRetention = 0.42f,
            BurnBase = 0.168f,
            WheelBase = 2.66f,
            CarLength = 4.56f,
            CarWidth = 2.08f,
            CarHeight = 1.25f,
            WheelRadius = 0.34f,
            ModelYawRad = Mathf.Pi,
            ModelPitchRad = 0f,
            ModelScale = new Vector3(0.84f, 0.72f, 1.0f),
            ModelLiftY = 0.02f,
            VisualWheelRadius = 0.34f,
            TriCount = 358788,
            SpeedRating = 5f,
            AccelRating = 4.6f,
            HandlingRating = 4.5f,
            OffroadRating = 2.0f,
            DriftRating = 3.0f,
        },
        new VehicleDef
        {
            Id = "redwood-r5",
            Name = "Audi 90 quattro GTO",
            ShortName = "Audi 90 GTO",
            En = "AUDI 90 GTO",
            ClassName = "Group B 血统拉力房车",
            Badge = "原生高模 · 199,748 面",
            Tagline = "直列五缸涡轮 · quattro 四驱 · 拉力传奇复刻",
            Description = "199,748 三角面的开源 Audi 90 quattro GTO 高模，均衡的四驱抓地与宽扭矩平台，是赤杉拉力与天脊环线的全能答案。",
            EngineLabel = "2.1L 直列五缸涡轮",
            Drive = "AWD",
            LiveryName = "砂金拉力 SAND GOLD",
            Primary = new Color("#be985e"),
            Secondary = new Color("#b5241f"),
            Accent = new Color("#23262b"),
            ModelPath = "res://assets/models/audi_a90.glb",
            SourceNote = "Audi 90 quattro GTO · Sketchfab Tiaan.Pretorius · CC-BY-4.0 · 199,748 三角面",
            Mass = 1230f,
            TankLiters = 95f,
            PowerHp = 585f,
            Accel = 12.4f,
            TopSpeed = 80f,
            BrakeDecel = 29f,
            SteerMaxDeg = 38f,
            Grip = 9.8f,
            HandbrakeGrip = 2.5f,
            HandbrakeYawBoost = 1.28f,
            OffroadRetention = 0.68f,
            BurnBase = 0.172f,
            WheelBase = 2.62f,
            CarLength = 4.50f,
            CarWidth = 1.86f,
            CarHeight = 1.36f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelScale = new Vector3(1.026f, 1.05f, 1.0f),
            ModelLiftY = -0.10f,
            VisualWheelRadius = 0.35f,
            TriCount = 199748,
            SpeedRating = 4.5f,
            AccelRating = 4.5f,
            HandlingRating = 4.5f,
            OffroadRating = 4.6f,
            DriftRating = 4.2f,
        },
        new VehicleDef
        {
            Id = "c7-grand-sport",
            Name = "Corvette C7 Grand Sport",
            ShortName = "C7 Grand Sport",
            En = "CORVETTE C7 GS",
            ClassName = "宽体赛道 GT",
            Badge = "原生高模 · 1,070,389 面",
            Tagline = "6.2L V8 自吸 · 宽体空气动力 · 弯道猎手",
            Description = "1,070,389 三角面的 Chevrolet Corvette C7 Grand Sport 高模。前置后驱、抓地与制动均为原厂阵容顶级，适合云湾都会高速弯、天脊环线与落日峡谷公路段。",
            EngineLabel = "6.2L V8 自然吸气",
            Drive = "RWD",
            LiveryName = "赛道黄 CORVETTE YELLOW",
            Primary = new Color("#efb315"),
            Secondary = new Color("#121418"),
            Accent = new Color("#f4f0df"),
            ModelPath = "res://assets/models/corvette_c7.glb",
            SourceNote = "Chevrolet Corvette C7 · Martin Trafas (TinoD2) · CC-BY-4.0 · 1,070,389 三角面",
            Mass = 1565f,
            TankLiters = 100f,
            PowerHp = 650f,
            Accel = 13.1f,
            TopSpeed = 87.5f,
            BrakeDecel = 34f,
            SteerMaxDeg = 36f,
            Grip = 10.0f,
            HandbrakeGrip = 2.35f,
            HandbrakeYawBoost = 1.24f,
            OffroadRetention = 0.43f,
            BurnBase = 0.181f,
            WheelBase = 2.71f,
            CarLength = 4.50f,
            CarWidth = 2.04f,
            CarHeight = 1.24f,
            WheelRadius = 0.37f,
            // 源模型车头朝 +Z，与物理前进方向一致；先前多转了 180° 导致倒车观感。
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            ModelScale = new Vector3(0.94f, 0.97f, 1.0f),
            ModelLiftY = 0.004f,
            VisualWheelRadius = 0.37f,
            TriCount = 1070389,
            SpeedRating = 4.8f,
            AccelRating = 4.7f,
            HandlingRating = 4.9f,
            OffroadRating = 2.0f,
            DriftRating = 3.7f,
        },
        new VehicleDef
        {
            Id = "neon-rs",
            Name = "GR Supra 宽体漂移",
            ShortName = "GR Supra",
            En = "GR SUPRA",
            ClassName = "后驱宽体街道跑车",
            Badge = "原生高模 · 1,443,726 面",
            Tagline = "3.0L 双涡轮直列六缸 · 后驱宽体 · 街道漂移王牌",
            Description = "1,443,726 三角面的 Toyota GR Supra A90 高模，后驱大转向角与高漂移增益，在云湾都会的林荫大道与高速弯里挥洒车尾。",
            EngineLabel = "3.0L 双涡轮直列六缸",
            Drive = "RWD",
            LiveryName = "深海青 DEEP TEAL",
            Primary = new Color("#0e757b"),
            Secondary = new Color("#10161d"),
            Accent = new Color("#f0c45a"),
            ModelPath = "res://assets/models/gr_supra.glb",
            SourceNote = "Toyota GR Supra A90 · Sketchfab 开源 CC-BY-4.0 · 1,443,726 三角面",
            Mass = 1320f,
            TankLiters = 95f,
            PowerHp = 640f,
            Accel = 13.6f,
            TopSpeed = 85f,
            BrakeDecel = 30f,
            SteerMaxDeg = 40f,
            Grip = 8.8f,
            HandbrakeGrip = 1.7f,
            HandbrakeYawBoost = 1.55f,
            OffroadRetention = 0.38f,
            BurnBase = 0.176f,
            WheelBase = 2.47f,
            CarLength = 4.60f,
            CarWidth = 1.98f,
            CarHeight = 1.32f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelScale = new Vector3(0.929f, 0.850f, 1.018f),
            ModelLiftY = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 1443726,
            SpeedRating = 4.6f,
            AccelRating = 4.7f,
            HandlingRating = 4.4f,
            OffroadRating = 1.5f,
            DriftRating = 5.0f,
        },
        new VehicleDef
        {
            Id = "camaro-ls",
            Name = "Camaro LS-DC",
            ShortName = "Camaro LS",
            En = "CAMARO LS-DC",
            ClassName = "机械增压肌肉 GT",
            Badge = "原生高模 · 627,042 面",
            Tagline = "V8 机械增压 · 碳纤宽体 · 直线与烟幕的暴力美学",
            Description = "627,042 三角面的 Chevrolet Camaro LS-DC 宽体改装高模。大排量后驱带来凶猛的再加速与持续漂移能力，在长直道和高低速组合弯中都能制造压迫感。",
            EngineLabel = "6.2L V8 机械增压",
            Drive = "RWD",
            LiveryName = "暗夜碳纤 OBSIDIAN CARBON",
            Primary = new Color("#a91f25"),
            Secondary = new Color("#121418"),
            Accent = new Color("#d9b36c"),
            ModelPath = "res://assets/models/camaro_ls.glb",
            SourceNote = "Chevrolet Camaro LS-DC · SDC PERFORMANCE · CC-BY-4.0 · 627,042 三角面",
            Mass = 1690f,
            TankLiters = 105f,
            PowerHp = 690f,
            Accel = 12.8f,
            TopSpeed = 84f,
            BrakeDecel = 31f,
            SteerMaxDeg = 37f,
            Grip = 9.1f,
            HandbrakeGrip = 2.05f,
            HandbrakeYawBoost = 1.44f,
            OffroadRetention = 0.39f,
            BurnBase = 0.191f,
            WheelBase = 2.81f,
            CarLength = 4.88f,
            CarWidth = 2.02f,
            CarHeight = 1.38f,
            WheelRadius = 0.37f,
            ModelYawRad = Mathf.Pi,
            ModelPitchRad = 0f,
            ModelScale = new Vector3(0.88f, 1.08f, 1.0f),
            ModelLiftY = 0.004f,
            VisualWheelRadius = 0.37f,
            TriCount = 627042,
            SpeedRating = 4.7f,
            AccelRating = 4.6f,
            HandlingRating = 4.2f,
            OffroadRating = 1.8f,
            DriftRating = 4.5f,
        },
        new VehicleDef
        {
            Id = "porsche-911-gt3",
            Name = "Porsche 911 GT3",
            ShortName = "911 GT3",
            En = "PORSCHE 911 GT3",
            ClassName = "自然吸气赛道机器",
            Badge = "Gallery 高模 · 239,088 面",
            Tagline = "4.0L 水平对置六缸 · 9000 转 · 纽北走线利器",
            Description = "源自 Gallery 的 Porsche 911 GT3 高模：轻量化自然吸气水平对置六缸、直接转向与均衡后轴循迹，在连续组合弯和制动区拥有同级最清晰的反馈。",
            EngineLabel = "4.0L 水平对置六缸自然吸气",
            Drive = "RWD",
            LiveryName = "极光紫 AURORA SHIFT",
            Primary = new Color("#45355e"),
            Secondary = new Color("#151a21"),
            Accent = new Color("#344d72"),
            ModelPath = "res://assets/models/porsche_911_gt3.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1450f,
            TankLiters = 92f,
            PowerHp = 510f,
            Accel = 13.3f,
            TopSpeed = 82f,
            BrakeDecel = 35f,
            SteerMaxDeg = 37f,
            Grip = 10.6f,
            HandbrakeGrip = 2.4f,
            HandbrakeYawBoost = 1.22f,
            OffroadRetention = 0.40f,
            BurnBase = 0.166f,
            WheelBase = 2.46f,
            CarLength = 4.55f,
            CarWidth = 1.98f,
            CarHeight = 1.30f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 239088,
            SpeedRating = 4.4f,
            AccelRating = 4.4f,
            HandlingRating = 5.0f,
            OffroadRating = 2.0f,
            DriftRating = 3.4f,
        },
        new VehicleDef
        {
            Id = "lamborghini-aventador-svj",
            Name = "Lamborghini Aventador SVJ",
            ShortName = "Aventador SVJ",
            En = "LAMBORGHINI AVENTADOR SVJ",
            ClassName = "V12 自吸赛道旗舰",
            Badge = "Gallery 高模 · 508,324 面",
            Tagline = "6.5L V12 自吸 · ALA 主动空力 · 意式楔形旗舰",
            Description = "搭载 6.5L V12 自然吸气与 ALA 主动空气动力的 Aventador SVJ 高模：低矮楔形车身、宽体轮拱与凶猛出弯牵引力兼具，在长直道和高速弯拥有充足动力储备。",
            EngineLabel = "6.5L V12 自然吸气",
            Drive = "AWD",
            LiveryName = "阿兰乔橙 ARANCIO",
            Primary = new Color("#ff6712"),
            Secondary = new Color("#111318"),
            Accent = new Color("#f6f0dc"),
            ModelPath = "res://assets/models/lamborghini_aventador_svj.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1525f,
            TankLiters = 98f,
            PowerHp = 770f,
            Accel = 14.4f,
            TopSpeed = 91f,
            BrakeDecel = 35f,
            SteerMaxDeg = 36f,
            Grip = 10.3f,
            HandbrakeGrip = 2.45f,
            HandbrakeYawBoost = 1.22f,
            OffroadRetention = 0.39f,
            BurnBase = 0.186f,
            WheelBase = 2.70f,
            CarLength = 4.94f,
            CarWidth = 2.10f,
            CarHeight = 1.14f,
            WheelRadius = 0.36f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.36f,
            TriCount = 508324,
            SpeedRating = 5.0f,
            AccelRating = 4.9f,
            HandlingRating = 4.7f,
            OffroadRating = 1.7f,
            DriftRating = 3.5f,
        },
        new VehicleDef
        {
            Id = "bmw-m4-cs",
            Name = "BMW M4 CS (G82)",
            ShortName = "M4 CS",
            En = "BMW M4 CS G82",
            ClassName = "M xDrive 高性能双门跑车",
            Badge = "Gallery 高模 · 275,391 面",
            Tagline = "3.0L 双涡轮直列六缸 · M xDrive · 碳纤轻量化",
            Description = "G82 代 BMW M4 CS 高模：碳纤维车顶与轻量化座舱、强化底盘和可切换驱动形式，长轴距带来高速稳定感，出弯牵引力在 Gallery 阵容中格外突出。",
            EngineLabel = "3.0L 双涡轮直列六缸",
            Drive = "AWD",
            LiveryName = "波尔蒂芒蓝 PORTIMAO BLUE",
            Primary = new Color("#1c66c9"),
            Secondary = new Color("#12171e"),
            Accent = new Color("#ec454f"),
            ModelPath = "res://assets/models/bmw_m4_cs.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1620f,
            TankLiters = 96f,
            PowerHp = 550f,
            Accel = 13.3f,
            TopSpeed = 83f,
            BrakeDecel = 34f,
            SteerMaxDeg = 37f,
            Grip = 10.1f,
            HandbrakeGrip = 2.25f,
            HandbrakeYawBoost = 1.28f,
            OffroadRetention = 0.46f,
            BurnBase = 0.176f,
            WheelBase = 2.86f,
            CarLength = 4.79f,
            CarWidth = 1.89f,
            CarHeight = 1.39f,
            WheelRadius = 0.36f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.36f,
            TriCount = 275391,
            SpeedRating = 4.5f,
            AccelRating = 4.6f,
            HandlingRating = 4.6f,
            OffroadRating = 2.7f,
            DriftRating = 4.0f,
        },
        new VehicleDef
        {
            Id = "aston-martin-valkyrie",
            Name = "Aston Martin Valkyrie",
            ShortName = "Valkyrie",
            En = "ASTON MARTIN VALKYRIE",
            ClassName = "F1 工程公路超跑",
            Badge = "Gallery 高模 · 255,299 面",
            Tagline = "6.5L V12 混动 · F1 空气动力 · 极限下压力",
            Description = "与 Red Bull Advanced Technologies 联合打造的 Valkyrie：F1 式座舱布局、贴地空气动力学与 6.5L V12 混动系统，把公路超跑的下压力与响应推到极限。",
            EngineLabel = "6.5L V12 混合动力",
            Drive = "RWD",
            LiveryName = "英伦竞速绿 RACING GREEN",
            Primary = new Color("#1f6f4a"),
            Secondary = new Color("#0e1714"),
            Accent = new Color("#d8ea4f"),
            ModelPath = "res://assets/models/aston_martin_valkyrie.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1270f,
            TankLiters = 96f,
            PowerHp = 1160f,
            Accel = 15.1f,
            TopSpeed = 93f,
            BrakeDecel = 36f,
            SteerMaxDeg = 37f,
            Grip = 10.6f,
            HandbrakeGrip = 2.45f,
            HandbrakeYawBoost = 1.22f,
            OffroadRetention = 0.37f,
            BurnBase = 0.190f,
            WheelBase = 2.72f,
            CarLength = 4.62f,
            CarWidth = 2.00f,
            CarHeight = 1.08f,
            WheelRadius = 0.35f,
            ModelYawRad = Mathf.Pi,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 255299,
            SpeedRating = 4.9f,
            AccelRating = 5.0f,
            HandlingRating = 4.9f,
            OffroadRating = 1.6f,
            DriftRating = 3.5f,
        },
        new VehicleDef
        {
            Id = "amg-gt-black",
            Name = "Mercedes-AMG GT Black Series",
            ShortName = "AMG GT Black",
            En = "AMG GT BLACK SERIES",
            ClassName = "长头 V8 赛道猛兽",
            Badge = "Gallery 高模 · 135,522 面",
            Tagline = "4.0L 平面曲轴 V8 · 巨型尾翼 · 纽北最速前置后驱",
            Description = "AMG 最具侵略性的 Black Series：超长发动机舱、平面曲轴双涡轮 V8 与可调碳纤维尾翼，制动和出弯牵引都带着纯粹赛道取向。",
            EngineLabel = "4.0L 双涡轮 V8",
            Drive = "RWD",
            LiveryName = "绿狱哑光 GREEN HELL",
            Primary = new Color("#258a4d"),
            Secondary = new Color("#111518"),
            Accent = new Color("#e6ee5f"),
            ModelPath = "res://assets/models/amg_gt_black.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1540f,
            TankLiters = 98f,
            PowerHp = 730f,
            Accel = 13.7f,
            TopSpeed = 86f,
            BrakeDecel = 35f,
            SteerMaxDeg = 36f,
            Grip = 10.1f,
            HandbrakeGrip = 2.05f,
            HandbrakeYawBoost = 1.36f,
            OffroadRetention = 0.40f,
            BurnBase = 0.184f,
            WheelBase = 2.63f,
            CarLength = 4.55f,
            CarWidth = 2.02f,
            CarHeight = 1.28f,
            WheelRadius = 0.36f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.36f,
            TriCount = 135522,
            SpeedRating = 4.8f,
            AccelRating = 4.7f,
            HandlingRating = 4.5f,
            OffroadRating = 1.8f,
            DriftRating = 4.4f,
        },
        new VehicleDef
        {
            Id = "nissan-gtr-r35",
            Name = "Nissan GT-R (R35)",
            ShortName = "GT-R R35",
            En = "NISSAN GT-R R35",
            ClassName = "电控四驱战神",
            Badge = "Gallery 高模 · 194,859 面",
            Tagline = "3.8L 双涡轮 V6 · ATTESA E-TS 四驱 · 街道与山路全能",
            Description = "R35 GT-R NISMO 以电控四驱和双离合变速箱把大马力稳定转化为抓地力，起步迅猛、湿地与混合路线容错高，是进攻全地形无尽路线的可靠选择。",
            EngineLabel = "3.8L 双涡轮 V6",
            Drive = "AWD",
            LiveryName = "深海碧 OCEAN JADE",
            Primary = new Color("#1a4e49"),
            Secondary = new Color("#161b20"),
            Accent = new Color("#e9523f"),
            ModelPath = "res://assets/models/nissan_gtr_r35.glb",
            SourceNote = "Gallery 高模车辆 · 详见 THIRD_PARTY_NOTICES.md",
            Mass = 1720f,
            TankLiters = 100f,
            PowerHp = 600f,
            Accel = 14.0f,
            TopSpeed = 85f,
            BrakeDecel = 34f,
            SteerMaxDeg = 36f,
            Grip = 10.4f,
            HandbrakeGrip = 2.25f,
            HandbrakeYawBoost = 1.26f,
            OffroadRetention = 0.48f,
            BurnBase = 0.180f,
            WheelBase = 2.78f,
            CarLength = 4.69f,
            CarWidth = 1.90f,
            CarHeight = 1.37f,
            WheelRadius = 0.36f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.36f,
            TriCount = 194859,
            SpeedRating = 4.6f,
            AccelRating = 4.8f,
            HandlingRating = 4.6f,
            OffroadRating = 2.8f,
            DriftRating = 3.0f,
        },
        new VehicleDef
        {
            Id = "mclaren-720s",
            Name = "McLaren 720S",
            ShortName = "720S",
            En = "MCLAREN 720S",
            ClassName = "碳纤维中置双涡轮超跑",
            Badge = "Gallery 高模 · 888,289 面",
            Tagline = "4.0L V8 双涡轮 · Monocage II 碳纤维座舱 · 空气动力学雕塑",
            Description = "源自 Gallery 的 McLaren 720S 高模：4.0L 双涡轮 V8 与 Monocage II 碳纤维座舱带来近乎赛车级的功率重量比，折叠式大灯轮廓、双层车门气流通道与中置排气构成极具辨识度的超级跑车造型。",
            EngineLabel = "4.0L V8 双涡轮增压",
            Drive = "RWD",
            LiveryName = "阿苏尔橙 AZORES ORANGE",
            Primary = new Color("#ff7a1a"),
            Secondary = new Color("#11151b"),
            Accent = new Color("#f1f4f8"),
            ModelPath = "res://assets/models/mclaren_720s.glb",
            SourceNote = "McLaren 720S · AndrewDeltoro (Sketchfab / Objaverse) · CC-BY 4.0 · 888,289 三角面",
            Mass = 1419f,
            TankLiters = 98f,
            PowerHp = 710f,
            Accel = 14.5f,
            TopSpeed = 88f,
            BrakeDecel = 36f,
            SteerMaxDeg = 37f,
            Grip = 10.4f,
            HandbrakeGrip = 2.40f,
            HandbrakeYawBoost = 1.22f,
            OffroadRetention = 0.38f,
            BurnBase = 0.184f,
            WheelBase = 2.67f,
            CarLength = 4.54f,
            CarWidth = 2.06f,
            CarHeight = 1.20f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 888289,
            SpeedRating = 4.9f,
            AccelRating = 4.9f,
            HandlingRating = 4.9f,
            OffroadRating = 1.7f,
            DriftRating = 3.8f,
        },
        new VehicleDef
        {
            Id = "lamborghini-veneno",
            Name = "Lamborghini Veneno",
            ShortName = "Veneno",
            En = "LAMBORGHINI VENENO",
            ClassName = "百年纪念 V12 赛道旗舰",
            Badge = "Gallery 高模 · 919,684 面",
            Tagline = "6.5L V12 自吸 · 全碳纤单体壳 · 极致楔形空气动力",
            Description = "为兰博基尼五十周年而生的 Veneno 高模：夸张的前分流器、贯穿车身的鲨鱼鳍与中央锁止轮毂，全部围绕 6.5L V12 与赛道下压力展开。低矮宽体带来极强直线性能与高速弯稳定性。",
            EngineLabel = "6.5L V12 自然吸气",
            Drive = "AWD",
            LiveryName = "维罗内塞橙 VERONESE ORANGE",
            Primary = new Color("#ff5a0a"),
            Secondary = new Color("#121417"),
            Accent = new Color("#f2eee0"),
            ModelPath = "res://assets/models/lamborghini_veneno.glb",
            SourceNote = "Lamborghini Veneno 2013 · IPfuentes (Sketchfab / Objaverse) · CC-BY 4.0 · 919,684 三角面",
            Mass = 1450f,
            TankLiters = 98f,
            PowerHp = 740f,
            Accel = 14.7f,
            TopSpeed = 90f,
            BrakeDecel = 36f,
            SteerMaxDeg = 36f,
            Grip = 10.3f,
            HandbrakeGrip = 2.40f,
            HandbrakeYawBoost = 1.22f,
            OffroadRetention = 0.36f,
            BurnBase = 0.188f,
            WheelBase = 2.70f,
            CarLength = 5.00f,
            CarWidth = 2.10f,
            CarHeight = 1.10f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 919684,
            SpeedRating = 5.0f,
            AccelRating = 4.9f,
            HandlingRating = 4.7f,
            OffroadRating = 1.5f,
            DriftRating = 3.6f,
        },
        new VehicleDef
        {
            Id = "koenigsegg-agera",
            Name = "Koenigsegg Agera",
            ShortName = "Agera",
            En = "KOENIGSEGG AGERA",
            ClassName = "千匹瑞典极速机器",
            Badge = "Gallery 高模 · 1,106,795 面",
            Tagline = "5.0L V8 双涡轮 · 可拆卸硬顶 · 千匹级极速",
            Description = "Gallery 高模 Koenigsegg Agera：轻量化碳纤维单体壳、环绕式挡风玻璃与可拆卸车顶，5.0L 双涡轮 V8 输出超过一千马力，长直道尾速和高速再加速是它的绝对主场。",
            EngineLabel = "5.0L V8 双涡轮增压",
            Drive = "RWD",
            LiveryName = "幽灵绿 GHOST GREEN",
            Primary = new Color("#35d66f"),
            Secondary = new Color("#090f11"),
            Accent = new Color("#ff8a1f"),
            ModelPath = "res://assets/models/koenigsegg_agera.glb",
            SourceNote = "Koenigsegg Agera Custompaint · miguelangelo2k (Sketchfab / Objaverse) · CC-BY 4.0 · 1,106,795 三角面",
            Mass = 1360f,
            TankLiters = 100f,
            PowerHp = 1140f,
            Accel = 15.1f,
            TopSpeed = 94f,
            BrakeDecel = 36f,
            SteerMaxDeg = 36f,
            Grip = 10.2f,
            HandbrakeGrip = 2.35f,
            HandbrakeYawBoost = 1.20f,
            OffroadRetention = 0.34f,
            BurnBase = 0.196f,
            WheelBase = 2.66f,
            CarLength = 4.30f,
            CarWidth = 2.03f,
            CarHeight = 1.12f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 1106795,
            SpeedRating = 5.0f,
            AccelRating = 5.0f,
            HandlingRating = 4.6f,
            OffroadRating = 1.4f,
            DriftRating = 3.8f,
        },
        new VehicleDef
        {
            Id = "pagani-zonda-c12",
            Name = "Pagani Zonda C12",
            ShortName = "Zonda C12",
            En = "PAGANI ZONDA C12",
            ClassName = "手工碳纤 V12 艺术超跑",
            Badge = "Gallery 高模 · 704,303 面",
            Tagline = "6.0L V12 自吸 · 手工碳纤维车身 · 中置四出排气",
            Description = "帕加尼开山之作 Zonda C12 的高模复刻：修长车鼻、水滴形座舱与中置四出排气共同构成九十年代超级跑车的纯粹比例，轻量化车身和线性 V12 动力带来敏捷而直接的驾驶反馈。",
            EngineLabel = "6.0L V12 自然吸气",
            Drive = "RWD",
            LiveryName = "赤铜锻火 FORGED COPPER",
            Primary = new Color("#844a31"),
            Secondary = new Color("#24201d"),
            Accent = new Color("#6b4d2f"),
            ModelPath = "res://assets/models/pagani_zonda_c12.glb",
            SourceNote = "Pagani Zonda C12 · jpo1703 (Sketchfab / Objaverse) · CC-BY 4.0 · 704,303 三角面",
            Mass = 1250f,
            TankLiters = 96f,
            PowerHp = 550f,
            Accel = 13.7f,
            TopSpeed = 86f,
            BrakeDecel = 35f,
            SteerMaxDeg = 37f,
            Grip = 10.4f,
            HandbrakeGrip = 2.20f,
            HandbrakeYawBoost = 1.28f,
            OffroadRetention = 0.36f,
            BurnBase = 0.176f,
            WheelBase = 2.73f,
            CarLength = 4.39f,
            CarWidth = 2.05f,
            CarHeight = 1.15f,
            WheelRadius = 0.34f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.34f,
            TriCount = 704303,
            SpeedRating = 4.7f,
            AccelRating = 4.6f,
            HandlingRating = 4.9f,
            OffroadRating = 1.7f,
            DriftRating = 4.1f,
        },
        new VehicleDef
        {
            Id = "mercedes-slr-mclaren",
            Name = "Mercedes-Benz SLR McLaren",
            ShortName = "SLR McLaren",
            En = "MERCEDES-BENZ SLR MCLAREN",
            ClassName = "英德合作机械增压 GT",
            Badge = "Gallery 高模 · 850,620 面",
            Tagline = "5.4L V8 机械增压 · 长车头 GT · 侧排气管",
            Description = "Mercedes-Benz 与 McLaren 合作的 SLR 高模：修长的前置发动机舱、侧置排气管与后移座舱构成经典 GT 姿态。机械增压 V8 扭矩浑厚，适合大直道与高速巡航路线。",
            EngineLabel = "5.4L V8 机械增压",
            Drive = "RWD",
            LiveryName = "水晶黑 CRYSTAL BLACK",
            Primary = new Color("#171b21"),
            Secondary = new Color("#303741"),
            Accent = new Color("#c9a46b"),
            ModelPath = "res://assets/models/mercedes_slr_mclaren.glb",
            SourceNote = "Mercedes-Benz SLR McLaren · IPfuentes (Sketchfab / Objaverse) · CC-BY 4.0 · 850,620 三角面",
            Mass = 1693f,
            TankLiters = 100f,
            PowerHp = 617f,
            Accel = 13.8f,
            TopSpeed = 87f,
            BrakeDecel = 35f,
            SteerMaxDeg = 36f,
            Grip = 10.0f,
            HandbrakeGrip = 2.15f,
            HandbrakeYawBoost = 1.28f,
            OffroadRetention = 0.42f,
            BurnBase = 0.180f,
            WheelBase = 2.65f,
            CarLength = 4.66f,
            CarWidth = 1.91f,
            CarHeight = 1.26f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 850620,
            SpeedRating = 4.8f,
            AccelRating = 4.7f,
            HandlingRating = 4.5f,
            OffroadRating = 2.0f,
            DriftRating = 3.9f,
        },
        new VehicleDef
        {
            Id = "corvette-c8",
            Name = "Chevrolet Corvette C8",
            ShortName = "Corvette C8",
            En = "CHEVROLET CORVETTE C8",
            ClassName = "中置 V8 美式超跑",
            Badge = "Gallery 高模 · 466,278 面",
            Tagline = "6.2L V8 自吸 · 中置后驱 · 硬顶敞篷轮廓",
            Description = "第八代 Corvette 首次将 V8 发动机移至座舱后方，短车头、宽后肩与棱角分明的轮拱构成立体感强烈的新美式超跑造型。均衡的重量分配与高抓地底盘让它易于驾驭又富有乐趣。",
            EngineLabel = "6.2L V8 自然吸气",
            Drive = "RWD",
            LiveryName = "火炬红 TORCH RED",
            Primary = new Color("#d61524"),
            Secondary = new Color("#111418"),
            Accent = new Color("#f3efe4"),
            ModelPath = "res://assets/models/corvette_c8.glb",
            SourceNote = "2020 Chevrolet Corvette C8 · David_Holiday (Sketchfab / Objaverse) · CC-BY 4.0 · 466,278 三角面",
            Mass = 1530f,
            TankLiters = 98f,
            PowerHp = 495f,
            Accel = 13.8f,
            TopSpeed = 84f,
            BrakeDecel = 35f,
            SteerMaxDeg = 37f,
            Grip = 10.6f,
            HandbrakeGrip = 2.35f,
            HandbrakeYawBoost = 1.25f,
            OffroadRetention = 0.41f,
            BurnBase = 0.174f,
            WheelBase = 2.72f,
            CarLength = 4.63f,
            CarWidth = 1.93f,
            CarHeight = 1.22f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 466278,
            SpeedRating = 4.5f,
            AccelRating = 4.7f,
            HandlingRating = 4.9f,
            OffroadRating = 2.0f,
            DriftRating = 4.2f,
        },
        new VehicleDef
        {
            Id = "aston-martin-vulcan",
            Name = "Aston Martin Vulcan",
            ShortName = "Vulcan",
            En = "ASTON MARTIN VULCAN",
            ClassName = "赛道专属 V12 自吸猛兽",
            Badge = "Gallery 高模 · 428,987 面",
            Tagline = "7.0L V12 自吸 · 全碳纤维车身 · 巨型固定尾翼",
            Description = "仅限赛道使用的 Aston Martin Vulcan 高模：7.0L V12 自然吸气发动机、极低车身与巨型尾翼构成极端空气动力布局，轻量化碳纤维车体与精准底盘带来纯粹赛道节奏。",
            EngineLabel = "7.0L V12 自然吸气",
            Drive = "RWD",
            LiveryName = "翡翠赛道 EMERALD RUSH",
            Primary = new Color("#184531"),
            Secondary = new Color("#11161a"),
            Accent = new Color("#b6ae54"),
            ModelPath = "res://assets/models/aston_martin_vulcan.glb",
            SourceNote = "2016 Aston Martin Vulcan · Nishantgurjar (Sketchfab / Objaverse) · CC-BY 4.0 · 428,987 三角面",
            Mass = 1350f,
            TankLiters = 100f,
            PowerHp = 820f,
            Accel = 14.5f,
            TopSpeed = 89f,
            BrakeDecel = 36f,
            SteerMaxDeg = 37f,
            Grip = 10.5f,
            HandbrakeGrip = 2.35f,
            HandbrakeYawBoost = 1.24f,
            OffroadRetention = 0.34f,
            BurnBase = 0.194f,
            WheelBase = 2.80f,
            CarLength = 4.80f,
            CarWidth = 2.00f,
            CarHeight = 1.13f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 428987,
            SpeedRating = 4.9f,
            AccelRating = 4.8f,
            HandlingRating = 4.9f,
            OffroadRating = 1.4f,
            DriftRating = 3.5f,
        },
        new VehicleDef
        {
            Id = "mazda-rx7",
            Name = "Mazda RX-7 (FD3S)",
            ShortName = "RX-7 FD",
            En = "MAZDA RX-7 FD3S",
            ClassName = "转子双涡轮漂移传奇",
            Badge = "Gallery 高模 · 361,462 面",
            Tagline = "13B-REW 双转子双涡轮 · 50:50 配重 · 轻量化后驱",
            Description = "FD3S RX-7 高模：紧凑的 13B 双转子双涡轮发动机置于前轴之后，低矮流线车身与轻量化后驱布局带来敏锐转向和顺滑甩尾姿态，是山路、漂移与高速弯最有韵味的日系传奇。",
            EngineLabel = "1.3L 双转子双涡轮",
            Drive = "RWD",
            LiveryName = "碳灰金 CARBON GREY",
            Primary = new Color("#343b43"),
            Secondary = new Color("#0f1216"),
            Accent = new Color("#e6b84f"),
            ModelPath = "res://assets/models/mazda_rx7.glb",
            SourceNote = "Mazda RX-7 · realwallon (Sketchfab / Objaverse) · CC-BY 4.0 · 361,462 三角面",
            Mass = 1250f,
            TankLiters = 94f,
            PowerHp = 450f,
            Accel = 12.9f,
            TopSpeed = 82f,
            BrakeDecel = 34f,
            SteerMaxDeg = 38f,
            Grip = 9.6f,
            HandbrakeGrip = 1.95f,
            HandbrakeYawBoost = 1.38f,
            OffroadRetention = 0.45f,
            BurnBase = 0.168f,
            WheelBase = 2.43f,
            CarLength = 4.29f,
            CarWidth = 1.76f,
            CarHeight = 1.23f,
            WheelRadius = 0.33f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.33f,
            TriCount = 361462,
            SpeedRating = 4.3f,
            AccelRating = 4.5f,
            HandlingRating = 4.8f,
            OffroadRating = 2.3f,
            DriftRating = 5.0f,
        },
        new VehicleDef
        {
            Id = "audi-r8",
            Name = "Audi R8 V10",
            ShortName = "R8 V10",
            En = "AUDI R8 V10",
            ClassName = "quattro 中置 V10 超跑",
            Badge = "Gallery 高模 · 364,880 面",
            Tagline = "5.2L V10 自吸 · quattro 四驱 · 铝制空间框架",
            Description = "Audi R8 V10 高模：与兰博基尼共享 V10 动力血统，同时以 quattro 四驱和铝合金空间框架提供全天候抓地力。长轴距、中置发动机和精准电子控制让它在高速与湿滑路段都格外稳定。",
            EngineLabel = "5.2L V10 自然吸气",
            Drive = "AWD",
            LiveryName = "绯红宝石 RUBY RED",
            Primary = new Color("#732131"),
            Secondary = new Color("#11151a"),
            Accent = new Color("#2f85d8"),
            ModelPath = "res://assets/models/audi_r8.glb",
            SourceNote = "Audi R8 · IPfuentes (Sketchfab / Objaverse) · CC-BY 4.0 · 364,880 三角面",
            Mass = 1520f,
            TankLiters = 98f,
            PowerHp = 602f,
            Accel = 14.1f,
            TopSpeed = 87f,
            BrakeDecel = 35f,
            SteerMaxDeg = 37f,
            Grip = 10.5f,
            HandbrakeGrip = 2.30f,
            HandbrakeYawBoost = 1.24f,
            OffroadRetention = 0.43f,
            BurnBase = 0.178f,
            WheelBase = 2.65f,
            CarLength = 4.43f,
            CarWidth = 1.94f,
            CarHeight = 1.24f,
            WheelRadius = 0.35f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.35f,
            TriCount = 364880,
            SpeedRating = 4.7f,
            AccelRating = 4.7f,
            HandlingRating = 4.6f,
            OffroadRating = 2.3f,
            DriftRating = 3.5f,
        },
        new VehicleDef
        {
            Id = "bmw-m3-e46",
            Name = "BMW M3 E46",
            ShortName = "M3 E46",
            En = "BMW M3 E46",
            ClassName = "直六自吸驾驶者之车",
            Badge = "Gallery 高模 · 846,922 面",
            Tagline = "3.2L 直列六缸自吸 · 后驱 · 9000 转高转传奇",
            Description = "E46 M3 高模：3.2L S54 直列六缸自然吸气发动机、均衡的 50:50 前后配重与机械式限滑差速器，宽体轮拱和四出排气塑造经典性能房车比例，是山路与漂移路线最纯粹的驾驶者之车。",
            EngineLabel = "3.2L 直列六缸自然吸气",
            Drive = "RWD",
            LiveryName = "海军蓝 NAVY BLUE",
            Primary = new Color("#284569"),
            Secondary = new Color("#12161b"),
            Accent = new Color("#396fc4"),
            ModelPath = "res://assets/models/bmw_m3_e46.glb",
            SourceNote = "BMW M3 E46 · mmcworks (Sketchfab / Objaverse) · CC-BY 4.0 · 846,922 三角面",
            Mass = 1450f,
            TankLiters = 96f,
            PowerHp = 450f,
            Accel = 12.8f,
            TopSpeed = 81f,
            BrakeDecel = 34f,
            SteerMaxDeg = 38f,
            Grip = 9.7f,
            HandbrakeGrip = 2.05f,
            HandbrakeYawBoost = 1.34f,
            OffroadRetention = 0.47f,
            BurnBase = 0.166f,
            WheelBase = 2.73f,
            CarLength = 4.49f,
            CarWidth = 1.78f,
            CarHeight = 1.37f,
            WheelRadius = 0.34f,
            ModelYawRad = 0f,
            ModelPitchRad = 0f,
            VisualWheelRadius = 0.34f,
            TriCount = 846922,
            SpeedRating = 4.2f,
            AccelRating = 4.5f,
            HandlingRating = 4.8f,
            OffroadRating = 2.6f,
            DriftRating = 4.6f,
        },
    };

    public static readonly VehicleDef HiddenVehicle = new()
    {
        Id = "mclaren-p1",
        Name = "McLaren P1 900HP",
        ShortName = "McLaren P1",
        En = "MCLAREN P1",
        ClassName = "终极混动旗舰超跑",
        Badge = "隐藏车辆 · 900 HP · 231,449 面",
        Tagline = "3.8L 双涡轮 V8 混动 · 900 HP · 云湾性能天花板",
        Description = "解锁隐藏车辆后登场的 McLaren P1 高模旗舰：中置双涡轮 V8 与电机协同输出 900 HP，全时四驱、主动空气动力与顶级制动让它在云湾都会高速弯和长直道上都拥有超模级表现。",
        EngineLabel = "3.8L V8 双涡轮混动",
        Drive = "AWD",
        LiveryName = "火山红 VOLCANO RED",
        Primary = new Color("#880914"),
        Secondary = new Color("#111419"),
        Accent = new Color("#ffd15c"),
        ModelPath = "res://assets/models/mclaren_p1.glb",
        SourceNote = "McLaren P1 · hartwelkisaka (Sketchfab / Objaverse) · CC-BY 4.0 · 231,449 三角面",
        Mass = 1395f,
        TankLiters = 100f,
        PowerHp = 900f,
        Accel = 14.8f,
        TopSpeed = 92f,
        BrakeDecel = 36f,
        SteerMaxDeg = 38f,
        Grip = 10.5f,
        HandbrakeGrip = 2.55f,
        HandbrakeYawBoost = 1.24f,
        OffroadRetention = 0.40f,
        BurnBase = 0.194f,
        WheelBase = 2.67f,
        CarLength = 4.588f,
        CarWidth = 1.946f,
        CarHeight = 1.188f,
        WheelRadius = 0.35f,
        ModelYawRad = Mathf.Pi,
        ModelPitchRad = 0f,
        ModelScale = new Vector3(0.908f, 1.008f, 1.0f),
        ModelLiftY = 0.004f,
        VisualWheelRadius = 0.35f,
        TriCount = 231449,
        SpeedRating = 5.0f,
        AccelRating = 5.0f,
        HandlingRating = 4.9f,
        OffroadRating = 1.8f,
        DriftRating = 4.2f,
    };

    public static readonly VehicleDef[] AllVehicles = Vehicles.Append(HiddenVehicle).ToArray();

    public const int GarageSlotCount = 6;
    public static readonly string[] DefaultGarageIds =
    {
        "apex-gt",
        "redwood-r5",
        "c7-grand-sport",
        "neon-rs",
        "camaro-ls",
        "porsche-911-gt3",
    };

    public static bool IsHiddenVehicle(string id) =>
        !string.IsNullOrWhiteSpace(id) &&
        string.Equals(id, HiddenVehicle.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 将任意 Gallery 编组解析成首页可用、去重且恰好六辆的车辆列表。
    /// 未解锁的隐藏车辆会被忽略，空位按默认编组和车辆目录顺序补齐。
    /// </summary>
    public static VehicleDef[] GarageVehicles(IEnumerable<string>? ids, bool hiddenUnlocked)
    {
        var result = new List<VehicleDef>(GarageSlotCount);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? id)
        {
            if (result.Count >= GarageSlotCount || string.IsNullOrWhiteSpace(id) || seen.Contains(id!)) return;
            VehicleDef? def = AllVehicles.FirstOrDefault(v =>
                string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase));
            if (def == null || (IsHiddenVehicle(def.Id) && !hiddenUnlocked)) return;
            result.Add(def);
            seen.Add(def.Id);
        }

        if (ids != null)
        {
            foreach (string id in ids)
            {
                TryAdd(id);
                if (result.Count >= GarageSlotCount) break;
            }
        }
        foreach (string id in DefaultGarageIds)
        {
            TryAdd(id);
            if (result.Count >= GarageSlotCount) break;
        }
        foreach (VehicleDef def in AllVehicles)
        {
            TryAdd(def.Id);
            if (result.Count >= GarageSlotCount) break;
        }
        return result.ToArray();
    }

    public static VehicleDef[] SelectableVehicles(bool hiddenUnlocked) =>
        GarageVehicles(PlayerProfile.SelectedGarageVehicleIds, hiddenUnlocked);

    public static readonly TrackDef[] Tracks =
    [
        new TrackDef
        {
            Id = "apex-grand",
            Name = "天脊大奖赛环线",
            ShortName = "天脊环线",
            En = "APEX GRAND CIRCUIT",
            Tagline = "雪峰长程 · 24.0km 冰川高原大奖赛",
            Region = "雪峰高原",
            Description = "冰川高原上的高速大奖赛环线：长直道、连续高速 S 弯、发卡弯与雪峰峡谷交织，极速与走线缺一不可。",
            Mode = "lap",
            Layout = "alpine",
            Theme = TrackTheme.Alpine,
            LengthMeters = 24000f,
            WorldHalf = 5000f,
            TargetTimeSeconds = 750f,
            Laps = 1,
            HalfWidth = 11f,
            ElevationAmp = 30f,
            Seed = 1107,
            Difficulty = 3,
            Tags = new[] { "雪峰", "环线", "高速 S 弯", "冰川雾" },
            CheckpointNames = new[] { "发车直道", "雪线一号弯", "冰川 S 弯", "鹰嘴发卡弯", "云顶高架", "北坡隧道", "冰湖回旋", "终点冲刺" },
        },
        new TrackDef
        {
            Id = "redwood-rally",
            Name = "赤杉拉力赛段",
            ShortName = "赤杉拉力",
            En = "REDWOOD RALLY",
            Tagline = "大 S 远征 · 26.0km 雨林点对点拉力",
            Region = "红木雨林",
            Description = "巨杉遮天的开放式雨林拉力赛段：从林场一路连续大 S 反向弯与双发卡穿越林区，湿滑路面考验四驱抓地、刹车点与耐力，冲过终点线即完赛。",
            Mode = "sprint",
            Layout = "redwood",
            Theme = TrackTheme.Redwood,
            LengthMeters = 26000f,
            WorldHalf = 4200f,
            TargetTimeSeconds = 600f,
            Laps = 1,
            HalfWidth = 10.5f,
            ElevationAmp = 24f,
            Seed = 2211,
            Difficulty = 3,
            Tags = new[] { "红杉", "拉力", "开放大 S", "点对点发卡" },
            CheckpointNames = new[] { "林场发车区", "巨杉拱门", "树根 S 弯", "苔藓发卡弯", "溪谷木桥", "红杉隧道", "护林站弯", "终点林道" },
        },
        new TrackDef
        {
            Id = "dune-canyon",
            Name = "落日峡谷冲刺",
            ShortName = "落日峡谷",
            En = "DUNE CANYON SPRINT",
            Tagline = "赤漠长程 · 23.5km 落日红岩峡谷",
            Region = "赤漠峡谷",
            Description = "落日把红岩台地染成金红：高速大弧弯、盲弯 S 段与风蚀砂岩拱门，地平线被晚霞点燃。",
            Mode = "lap",
            Layout = "dune",
            Theme = TrackTheme.Dune,
            LengthMeters = 23500f,
            WorldHalf = 4100f,
            TargetTimeSeconds = 870f,
            Laps = 1,
            HalfWidth = 11.5f,
            ElevationAmp = 26f,
            Seed = 3313,
            Difficulty = 4,
            Tags = new[] { "赤漠", "落日", "红岩峡谷", "长弧弯" },
            CheckpointNames = new[] { "峡谷发车区", "红岩拱门", "风蚀 S 弯", "落日台地", "马蹄弯", "沙丘飞坡", "赤焰直道", "终点晚霞弯" },
        },
        new TrackDef
        {
            Id = "neon-metropolis",
            Name = "云湾都会环线",
            ShortName = "云湾都会",
            En = "CLOUD BAY METROPOLIS",
            Tagline = "日光都会 · 18.6km 林荫大道、滨水港湾与立体天际线",
            Region = "云湾都会",
            Description = "按手绘线网重建的日光写实都会环线：梧桐里老城、云脊商务带、云湾港、中城回廊、峡谷大道、南站枢纽与西岸回环连续展开，双排浓密高模行道树串起精品街墙与塔楼天际线。",
            Mode = "lap",
            Layout = "city-vision",
            Theme = TrackTheme.City,
            LengthMeters = 18600f,
            WorldHalf = 3600f,
            TargetTimeSeconds = 560f,
            Laps = 1,
            HalfWidth = 12.5f,
            ElevationAmp = 0.35f,
            Seed = 6601,
            Difficulty = 3,
            Tags = new[] { "日光都会", "云湾", "林荫大道", "立体城市" },
            CheckpointNames = new[] { "梧桐里", "云脊商务带", "云湾港", "中城回廊", "峡谷大道", "南站枢纽", "西岸回环" },
        },
        new TrackDef
        {
            Id = "endless-horizon",
            Name = "无尽地平线",
            ShortName = "无尽地平线",
            En = "ENDLESS HORIZON",
            Tagline = "四象九章 · 雪峰/红杉/赤漠/云湾全地形 · 双倍油箱远征",
            Region = "四象全域",
            Description = "一条横贯云湾全域的四象九章远征：从晨曦雪线、赤杉林场与红岩峡谷出发，穿越云湾老城、深谷巨杉与鹰嘴冰川，再驶过赤漠落日、滨河港城和云脊终章。九段概念不重样并完整接入雪峰、红木、赤漠与云湾都会四套地形；无尽油箱提升至两倍，跑至终点或燃油耗尽后按里程、速度与漂移结算。",
            Mode = "endless",
            Layout = "endless",
            Theme = TrackTheme.Endless,
            LengthMeters = 42000f,
            WorldHalf = 3200f,
            TargetTimeSeconds = 900f,
            Laps = 1,
            HalfWidth = 11f,
            ElevationAmp = 22f,
            Seed = 8811,
            Difficulty = 4,
            Tags = new[] { "无尽", "四象九章", "全地形", "双倍油箱" },
            CheckpointNames = new[] { "晨曦雪线", "赤杉林场", "红岩峡谷", "云湾老城", "深谷巨杉", "鹰嘴冰川", "赤漠落日", "滨河港城", "云脊终章" },
        },
        new TrackDef
        {
            Id = "workshop",
            Name = "创意工坊",
            ShortName = "创意工坊",
            En = "CREATIVE WORKSHOP",
            Tagline = "随机世界 · 重掷生成的夸张闭环狂想",
            Region = "随机世界",
            Description = "重掷现场生成的狂想闭环：随机主题、夸张不对称线形、巨型发卡与连续 S 弯；返回大厅或按 R 重掷，重开与再来一次保持当前线路。",
            Mode = "lap",
            Layout = "workshop",
            Theme = TrackTheme.Alpine,
            LengthMeters = 18000f,
            WorldHalf = 4500f,
            TargetTimeSeconds = 600f,
            Laps = 1,
            HalfWidth = 11.5f,
            ElevationAmp = 24f,
            Seed = 7701,
            Difficulty = 4,
            Tags = new[] { "随机生成", "创意工坊", "狂想环线", "多样地貌" },
            CheckpointNames = new[] { "冰川发车台", "雪线一号弯", "冰湖回旋", "鹰嘴发卡弯", "云顶高架", "北坡隧道", "雪崩 S 弯", "终点冲刺" },
        },
        new TrackDef
        {
            Id = "geneva", Layout = "geneva", Theme = TrackTheme.City,
            Name = "日内瓦湖岸环线", ShortName = "日内瓦", En = "GENEVA · LAC LÉMAN",
            Tagline = "瑞士 · 跨河长环与湖岸追逐", Region = "瑞士 · 日内瓦",
            Description = "从普兰帕莱广场出发，穿过西岸街区与北部林荫道，绕回勃朗峰桥。湖岸直道尽头留意连续反向弯。",
            LengthMeters = 21828.725f, WorldHalf = 3800f, TargetTimeSeconds = 780f,
            HalfWidth = 5.6f, ElevationAmp = 0f, Seed = 1205, Difficulty = 5,
            Tags = new[] { "实景街区", "跨河", "连续变向" },
            CheckpointNames = new[] { "普兰帕莱北口", "西北大道", "湖滨北岸", "国际区西弯", "北城林荫道", "勃朗峰桥", "东区连弯" },
        },
        .. HongKongCircuit.CatalogueTracks(),
        new TrackDef
        {
            Id = "zurich", Layout = "zurich", Theme = TrackTheme.City,
            Name = "苏黎世双河环线", ShortName = "苏黎世", En = "ZÜRICH · LIMMAT & SIHL",
            Tagline = "瑞士 · 湖口大桥与利马特河", Region = "瑞士 · 苏黎世",
            Description = "从苏黎世湖畔发车，绕过西城街区，沿利马特河穿行。最后穿过老城东岸，经湖口大桥冲线。",
            LengthMeters = 21382.414f, WorldHalf = 3800f, TargetTimeSeconds = 795f,
            HalfWidth = 5.6f, ElevationAmp = 0, Seed = 8044, Difficulty = 5,
            Available = ZurichCircuit.Installed,
            Tags = new[] { "苏黎世湖", "双河", "老城连弯" },
            CheckpointNames = new[] { "西南街区", "锡尔河岸", "西城高架", "北城弯道", "北岸林荫道", "东城街区", "东南回转" },
        },
    ];

    /// <summary>
    /// 城市预览专用线路；正式五图中的 neon-metropolis 已使用同一路线与构建器。
    /// </summary>
    public static readonly TrackDef CityVisionPreview = new()
    {
        Id = "city-vision-preview",
        Name = "云湾都会 · 城市方案预览",
        ShortName = "云湾都会",
        En = "CLOUD BAY CITY VISION",
        Tagline = "城市方案预览 · 按手绘线网重构的日光都会环线",
        Region = "云湾都会",
        Description = "按手绘城市线网提炼的 18.6km 闭环：老城街区、云脊商务带、云湾港、中城回廊、斜向林荫大道与南站枢纽连续展开。",
        Mode = "lap",
        Layout = "city-vision",
        Theme = TrackTheme.City,
        LengthMeters = 18600f,
        WorldHalf = 3600f,
        TargetTimeSeconds = 420f,
        Laps = 1,
        HalfWidth = 12.5f,
        ElevationAmp = 10f,
        Seed = 6601,
        Difficulty = 3,
        Tags = new[] { "方案预览", "日光都会", "手绘新图", "非正式赛道" },
        CheckpointNames = new[] { "梧桐里", "云脊商务带", "云湾港", "中城回廊", "峡谷大道", "南站枢纽", "西岸回环" },
    };

    public static TrackTheme[] EndlessZoneSequence(int seed)
    {
        // 四象九章：雪峰 2 段、红木 2 段、赤漠 2 段、云湾都会 3 段，九段概念彼此独立。
        _ = seed;
        return new[]
        {
            TrackTheme.Alpine,
            TrackTheme.Redwood,
            TrackTheme.Dune,
            TrackTheme.City,
            TrackTheme.Redwood,
            TrackTheme.Alpine,
            TrackTheme.Dune,
            TrackTheme.City,
            TrackTheme.City,
        };
    }

    public static VehicleDef Vehicle(string id) =>
        AllVehicles.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Vehicles[0];
    public static TrackDef Track(string id) => Tracks.FirstOrDefault(t => t.Id == id) ?? Tracks[0];

    private static readonly string[] WorkshopPatterns =
    {
        "回旋狂想", "发卡风暴", "折返蛇形", "闪电回环", "蜂腰狂飙", "失重回廊", "S 弯迷宫", "巨浪环线",
    };

    private static readonly string[] WorkshopFeatures =
    {
        "夸张不对称", "连续 S 弯", "巨型发卡", "深湾回折", "蛇形大摆", "狂野高低差",
    };

    private static readonly string[][] WorkshopCheckpointPools =
    {
        new[] { "冰川发车台", "雪线一号弯", "冰湖回旋", "鹰嘴发卡弯", "云顶高架", "北坡隧道", "雪崩 S 弯", "银峰观景台", "冰舌折返", "终点冲刺" },
        new[] { "林场发车区", "巨杉拱门", "树根 S 弯", "苔藓发卡弯", "溪谷木桥", "红杉隧道", "护林站弯", "雾林回旋", "倒木折返", "终点林道" },
        new[] { "峡谷发车区", "红岩拱门", "风蚀 S 弯", "落日台地", "马蹄回旋", "沙丘飞坡", "赤焰直道", "旱谷折返", "巨岩窄弯", "终点晚霞弯" },
        new[] { "老城发车区", "钟楼广场", "金融带回环", "中城回廊", "云湾港弯", "滨水林荫道", "天际线折返", "南站枢纽", "学院路", "暮色空港" },
    };

    /// <summary>
    /// 为下一局创意工坊重掷种子、主题、里程与几何参数，并把实际生成结果写回大厅/结算使用的 TrackDef。
    /// 传入 forcedSeed / forcedTheme 时可按确定结果复现；forcedTheme 0..3 对应 Alpine/Redwood/Dune/City。
    /// </summary>
    public static void PrepareWorkshopRun(int? forcedSeed = null, int? forcedTheme = null)
    {
        TrackDef def = Track("workshop");
        WorkshopRunSpec spec = WorkshopRoute.RollRunSpec(forcedSeed, forcedTheme);
        def.Seed = spec.Seed;
        def.Theme = spec.Theme;
        def.LengthMeters = spec.LengthMeters;
        def.WorldHalf = spec.WorldHalf;
        def.TargetTimeSeconds = spec.TargetTimeSeconds;
        def.HalfWidth = spec.HalfWidth;
        def.ElevationAmp = spec.ElevationAmp;

        int themeIndex = Mathf.Clamp((int)spec.Theme, 0, 3);
        var rng = new Random(unchecked(spec.Seed * 486187739 ^ themeIndex * 16777619 ^ 0x5A17));
        string pattern = WorkshopPatterns[rng.Next(WorkshopPatterns.Length)];
        int featureAIndex = rng.Next(WorkshopFeatures.Length);
        int featureBIndex = featureAIndex + 1 + rng.Next(WorkshopFeatures.Length - 1);
        string featureA = WorkshopFeatures[featureAIndex];
        string featureB = WorkshopFeatures[featureBIndex % WorkshopFeatures.Length];
        string themeName = ThemeLabel(spec.Theme);
        int minutes = Mathf.RoundToInt(spec.TargetTimeSeconds / 60f);

        def.Name = $"创意工坊 · {pattern}";
        def.Tagline = $"{themeName} · {spec.LengthMeters / 1000f:0.0}km {pattern} · 种子 {spec.Seed % 100000:0000}";
        def.Description = $"由种子 {spec.Seed} 现场生成的{themeName}狂想闭环：{featureA}、{featureB} 与夸张的高低起伏交织，单圈 {spec.LengthMeters / 1000f:0.0}km，目标约 {minutes} 分钟；返回大厅或按 R 重掷，重开与再来一次保持当前线路。";
        def.Tags = new[] { themeName, featureA, featureB, $"种子 {spec.Seed % 10000:0000}" };
        def.CheckpointNames = BuildWorkshopCheckpointNames(themeIndex, spec.Seed);
    }

    private static string[] BuildWorkshopCheckpointNames(int themeIndex, int seed)
    {
        string[] pool = WorkshopCheckpointPools[Mathf.Clamp(themeIndex, 0, WorkshopCheckpointPools.Length - 1)];
        string[] tail = new string[pool.Length - 1];
        Array.Copy(pool, 1, tail, 0, tail.Length);
        var rng = new Random(unchecked(seed * 31 ^ themeIndex * 97 ^ 0x7711));
        for (int i = tail.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (tail[i], tail[j]) = (tail[j], tail[i]);
        }
        string[] result = new string[8];
        result[0] = pool[0];
        for (int i = 0; i < 7; i++) result[i + 1] = tail[i];
        return result;
    }

    public static string ThemeLabel(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => "雪峰高原",
        TrackTheme.Redwood => "红木雨林",
        TrackTheme.Dune => "赤漠峡谷",
        TrackTheme.City => "云湾都会",
        _ => "云湾九章",
    };

    public static ThemeStyle Style(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => new ThemeStyle
        {
            Theme = theme,
            Snow = true,
            SkyTop = new Color("#164a83"),
            SkyHorizon = new Color("#c0d9ed"),
            SkyGround = new Color("#8da5b5"),
            FogColor = new Color("#bcd2e3"),
            SunColor = new Color("#fff1dc"),
            AmbientColor = new Color("#8fa7c1"),
            SunEnergy = 2.05f,
            AmbientEnergy = 0.52f,
            Exposure = 0.95f,
            GlowIntensity = 0.30f,
            FogDensity = 0.00005f,
            Roughness = 0.82f,
            TerrainDetail = 1.35f,
            SunPitchDeg = -30f,
            SunYawDeg = -52f,
            GroundNear = new Color("#7f9990"),
            GroundFar = new Color("#8ca3b0"),
            RockColor = new Color("#596471"),
            FoliageColor = new Color("#123427"),
            FoliageAccent = new Color("#4a7951"),
            RoadColor = new Color("#1b2026"),
            RoadEdge = new Color("#f5eee0"),
            AccentA = new Color("#5bd9ff"),
            AccentB = new Color("#ffbf66"),
            BuildingBody = new Color("#27384d"),
            WindowWarm = new Color("#ffd28a"),
            WindowCool = new Color("#8fe6ff"),
            MountainColor = new Color("#677586"),
            MountainSnow = new Color("#d7e1ea"),
        },
        TrackTheme.Redwood => new ThemeStyle
        {
            Theme = theme,
            SkyTop = new Color("#295c71"),
            SkyHorizon = new Color("#e8d2ac"),
            SkyGround = new Color("#5d715b"),
            FogColor = new Color("#c9ceba"),
            SunColor = new Color("#ffd9a6"),
            AmbientColor = new Color("#9eada0"),
            SunEnergy = 1.75f,
            AmbientEnergy = 0.58f,
            Exposure = 0.96f,
            GlowIntensity = 0.36f,
            FogDensity = 0.00011f,
            Roughness = 0.62f,
            TerrainDetail = 1.25f,
            SunPitchDeg = -27f,
            SunYawDeg = -58f,
            GroundNear = new Color("#445a3a"),
            GroundFar = new Color("#5a6e4d"),
            RockColor = new Color("#584f43"),
            FoliageColor = new Color("#16351f"),
            FoliageAccent = new Color("#4b7f3f"),
            RoadColor = new Color("#272520"),
            RoadEdge = new Color("#f3e4c8"),
            AccentA = new Color("#ffb760"),
            AccentB = new Color("#7ddbb7"),
            BuildingBody = new Color("#303b2c"),
            WindowWarm = new Color("#ffcf85"),
            WindowCool = new Color("#a8e6c4"),
            MountainColor = new Color("#566351"),
            MountainSnow = new Color("#c3cbbd"),
        },
        TrackTheme.Dune => new ThemeStyle
        {
            Theme = theme,
            SkyTop = new Color("#263b78"),
            SkyHorizon = new Color("#f3b98b"),
            SkyGround = new Color("#724c4b"),
            FogColor = new Color("#c7a08f"),
            SunColor = new Color("#ffd1a0"),
            AmbientColor = new Color("#9293b0"),
            SunEnergy = 2.00f,
            AmbientEnergy = 0.55f,
            Exposure = 0.94f,
            GlowIntensity = 0.40f,
            FogDensity = 0.000085f,
            Roughness = 0.90f,
            TerrainDetail = 1.5f,
            SunPitchDeg = -13f,
            SunYawDeg = -70f,
            GroundNear = new Color("#9d634b"),
            GroundFar = new Color("#b17b5c"),
            RockColor = new Color("#844b3a"),
            FoliageColor = new Color("#5f5030"),
            FoliageAccent = new Color("#a47a3e"),
            RoadColor = new Color("#2b2220"),
            RoadEdge = new Color("#f7dfbd"),
            AccentA = new Color("#ff9b5c"),
            AccentB = new Color("#ffd996"),
            BuildingBody = new Color("#5a3226"),
            WindowWarm = new Color("#ffcf88"),
            WindowCool = new Color("#ffb46e"),
            MountainColor = new Color("#82503f"),
            MountainSnow = new Color("#deb08a"),
        },
        TrackTheme.City => new ThemeStyle
        {
            Theme = theme,
            Night = false,
            Wet = false,
            SkyTop = new Color("#245f9f"),
            SkyHorizon = new Color("#c7dfec"),
            SkyGround = new Color("#6d8794"),
            FogColor = new Color("#b7d1df"),
            SunColor = new Color("#fff1d7"),
            AmbientColor = new Color("#9db9d6"),
            SunEnergy = 2.05f,
            AmbientEnergy = 0.52f,
            Exposure = 0.96f,
            GlowIntensity = 0.24f,
            FogDensity = 0.000045f,
            Roughness = 0.86f,
            TerrainDetail = 0.9f,
            SunPitchDeg = -38f,
            SunYawDeg = -44f,
            GroundNear = new Color("#667b58"),
            GroundFar = new Color("#788968"),
            RockColor = new Color("#70786f"),
            FoliageColor = new Color("#285832"),
            FoliageAccent = new Color("#4c7f47"),
            RoadColor = new Color("#3a4047"),
            RoadEdge = new Color("#f4efe2"),
            AccentA = new Color("#e38a52"),
            AccentB = new Color("#58aeb8"),
            BuildingBody = new Color("#bdb8ad"),
            WindowWarm = new Color("#ffd29d"),
            WindowCool = new Color("#a1c9e0"),
            MountainColor = new Color("#788a98"),
            MountainSnow = new Color("#dde4e8"),
        },
        _ => Style(TrackTheme.Alpine),
    };
}
