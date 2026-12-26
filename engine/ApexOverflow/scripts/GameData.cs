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
            LiveryName = "原厂银红 SILVER RED",
            Primary = new Color("#dde3ea"),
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

    public static VehicleDef[] SelectableVehicles(bool hiddenUnlocked) =>
        hiddenUnlocked ? AllVehicles : Vehicles;

    public static readonly TrackDef[] Tracks =
    {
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
            TargetTimeSeconds = 780f,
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
            Tagline = "云湾九章 · 九段写实城市片区 · 双倍油箱远征",
            Region = "云湾都会",
            Description = "沿着云湾海岸连续穿行九段不重样的写实城市片区：晨曦老城、中央商务带、云湾港、南站枢纽、滨水公园、大学城、工业码头、山湾住宅区与暮色空港。无尽油箱提升至两倍，跑至终点或燃油耗尽后按里程、速度与漂移结算。",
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
            Tags = new[] { "无尽", "云湾九章", "写实都会", "双倍油箱" },
            CheckpointNames = new[] { "晨曦老城", "中央商务带", "云湾港", "南站枢纽", "滨水公园", "大学城", "工业码头", "山湾住宅区", "暮色空港" },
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
    };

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
        // 云湾九章：九段写实城市片区，概念由 CloudBayDistricts 区分，路线主题统一为 City。
        var list = new TrackTheme[CloudBayDistricts.Count];
        Array.Fill(list, TrackTheme.City);
        return list;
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
