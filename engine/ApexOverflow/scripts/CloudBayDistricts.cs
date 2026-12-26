using Godot;

namespace ApexOverflowNative;

/// <summary>
/// 无尽云湾的九个写实城市片区。每个片区都有独立的功能概念、天际线高度、街具密度、植被配比、
/// 招牌业态与日照色温；它们共享同一条城市道路语言，但不重复“换色霓虹都市”的做法。
/// </summary>
public sealed class CloudBayDistrict
{
    public int Index;
    public string Name = "";
    public string English = "";
    public string Concept = "";
    public string Landmark = "";
    public string[] SignBrands = System.Array.Empty<string>();
    public float TowerDensity = 1f;
    public float HeightMin = 28f;
    public float HeightMax = 95f;
    public float TallChance = 0.22f;
    public float FootprintScale = 1f;
    public int ProfileOffset;
    public float StreetLampDensity = 1f;
    public float FurnitureDensity = 1f;
    public int TreeCount = 18;
    public bool WarmLamps = true;
    public Color SkyTop;
    public Color SkyHorizon;
    public Color FogColor;
    public Color SunColor;
    public Color GroundNear;
    public Color GroundFar;
    public Color FacadeTint;
    public float SunPitchDeg;
    public float FogDensity;
    public float Exposure;
}

public static class CloudBayDistricts
{
    public const int Count = 9;

    private static readonly CloudBayDistrict[] Catalog =
    {
        new()
        {
            Index = 0, Name = "晨曦老城", English = "DAWN OLD TOWN",
            Concept = "梧桐里低层砖楼、窄街与清晨薄雾", Landmark = "钟楼广场与连续骑楼",
            SignBrands = new[] { "梧桐咖啡", "海港书店", "老城邮局", "白鹭茶社", "云湾日报", "钟楼旅馆" },
            TowerDensity = 0.62f, HeightMin = 18f, HeightMax = 54f, TallChance = 0.05f, FootprintScale = 1.12f,
            ProfileOffset = 2, StreetLampDensity = 1.0f, FurnitureDensity = 1.15f, TreeCount = 34, WarmLamps = true,
            SkyTop = new Color("#416b91"), SkyHorizon = new Color("#f1c9a4"), FogColor = new Color("#c9c1b4"),
            SunColor = new Color("#ffd8a8"), GroundNear = new Color("#697256"), GroundFar = new Color("#7c876d"),
            FacadeTint = new Color("#b79e86"),
            SunPitchDeg = -18f, FogDensity = 0.000085f, Exposure = 0.98f,
        },
        new()
        {
            Index = 1, Name = "中央商务带", English = "CENTRAL BUSINESS BOULEVARD",
            Concept = "玻璃塔楼、退台裙房与笔直林荫商务大道", Landmark = "云脊双塔与城市观景台",
            SignBrands = new[] { "云湾银行", "云脊证券", "云湾日报", "国际会议中心", "海港酒店", "云湾律所" },
            TowerDensity = 1.35f, HeightMin = 62f, HeightMax = 205f, TallChance = 0.42f, FootprintScale = 0.95f,
            ProfileOffset = 0, StreetLampDensity = 1.25f, FurnitureDensity = 0.9f, TreeCount = 24, WarmLamps = false,
            SkyTop = new Color("#1e5f9f"), SkyHorizon = new Color("#bfdff0"), FogColor = new Color("#b3d0e2"),
            SunColor = new Color("#fff4df"), GroundNear = new Color("#5d7264"), GroundFar = new Color("#718782"),
            FacadeTint = new Color("#aeb9c1"),
            SunPitchDeg = -42f, FogDensity = 0.00004f, Exposure = 0.94f,
        },
        new()
        {
            Index = 2, Name = "云湾港", English = "CLOUD BAY HARBOUR",
            Concept = "仓储坡屋顶、集装箱街与开阔海风港区", Landmark = "白鹭邮轮码头与港务钟塔",
            SignBrands = new[] { "云湾港务", "海港书店", "滨水邮局", "白鹭码头", "海运仓库", "海风餐厅" },
            TowerDensity = 0.72f, HeightMin = 16f, HeightMax = 68f, TallChance = 0.10f, FootprintScale = 1.34f,
            ProfileOffset = 4, StreetLampDensity = 1.55f, FurnitureDensity = 1.2f, TreeCount = 22, WarmLamps = true,
            SkyTop = new Color("#2d6d98"), SkyHorizon = new Color("#d5e2df"), FogColor = new Color("#bfd4d7"),
            SunColor = new Color("#ffe4bd"), GroundNear = new Color("#66766a"), GroundFar = new Color("#7f9690"),
            FacadeTint = new Color("#9eacb1"),
            SunPitchDeg = -29f, FogDensity = 0.000075f, Exposure = 0.98f,
        },
        new()
        {
            Index = 3, Name = "南站枢纽", English = "SOUTH STATION QUARTER",
            Concept = "车站雨棚、酒店百货与全天候交通广场", Landmark = "南站拱顶与钟面立面",
            SignBrands = new[] { "南站百货", "云湾铁路", "站前酒店", "海港书店", "南站药房", "云湾银行" },
            TowerDensity = 0.92f, HeightMin = 30f, HeightMax = 96f, TallChance = 0.18f, FootprintScale = 1.22f,
            ProfileOffset = 6, StreetLampDensity = 1.7f, FurnitureDensity = 1.35f, TreeCount = 24, WarmLamps = true,
            SkyTop = new Color("#39658c"), SkyHorizon = new Color("#d7d5c8"), FogColor = new Color("#c4c6c1"),
            SunColor = new Color("#ffdcae"), GroundNear = new Color("#6b705f"), GroundFar = new Color("#818777"),
            FacadeTint = new Color("#b8ae9c"),
            SunPitchDeg = -31f, FogDensity = 0.000065f, Exposure = 0.99f,
        },
        new()
        {
            Index = 4, Name = "滨水公园", English = "BAYFRONT COMMON",
            Concept = "开阔草坪、滨水步道与低密度远景天际线", Landmark = "云湾观景桥与白鹭草坪",
            SignBrands = new[] { "滨水公园", "海风咖啡馆", "云湾美术馆", "白鹭码头", "滨水邮局", "游艇会" },
            TowerDensity = 0.34f, HeightMin = 20f, HeightMax = 58f, TallChance = 0.06f, FootprintScale = 0.9f,
            ProfileOffset = 3, StreetLampDensity = 0.8f, FurnitureDensity = 1.1f, TreeCount = 54, WarmLamps = true,
            SkyTop = new Color("#2674ad"), SkyHorizon = new Color("#cfe7eb"), FogColor = new Color("#c2dce0"),
            SunColor = new Color("#fff1cf"), GroundNear = new Color("#55784f"), GroundFar = new Color("#6d906b"),
            FacadeTint = new Color("#c6bfae"),
            SunPitchDeg = -38f, FogDensity = 0.00005f, Exposure = 1.0f,
        },
        new()
        {
            Index = 5, Name = "大学城", English = "UNIVERSITY QUARTER",
            Concept = "红砖学院、书店咖啡与安静林荫街", Landmark = "云湾大学图书馆圆顶",
            SignBrands = new[] { "云湾大学", "学院书店", "学生咖啡馆", "云湾美术馆", "梧桐书店", "大学邮局" },
            TowerDensity = 0.55f, HeightMin = 17f, HeightMax = 46f, TallChance = 0.04f, FootprintScale = 1.18f,
            ProfileOffset = 7, StreetLampDensity = 0.95f, FurnitureDensity = 1.15f, TreeCount = 42, WarmLamps = true,
            SkyTop = new Color("#396f93"), SkyHorizon = new Color("#e9d5b3"), FogColor = new Color("#cbc8b8"),
            SunColor = new Color("#ffd9a5"), GroundNear = new Color("#61754f"), GroundFar = new Color("#788a68"),
            FacadeTint = new Color("#b08268"),
            SunPitchDeg = -25f, FogDensity = 0.00007f, Exposure = 0.97f,
        },
        new()
        {
            Index = 6, Name = "工业码头", English = "WEST DOCK WORKS",
            Concept = "低矮厂房、货运月台与克制的冷灰街景", Landmark = "西岸龙门吊与红砖仓群",
            SignBrands = new[] { "西岸物流", "云湾港务", "海港仓储", "西岸公寓", "港务维修", "海运仓库" },
            TowerDensity = 0.48f, HeightMin = 14f, HeightMax = 42f, TallChance = 0.03f, FootprintScale = 1.48f,
            ProfileOffset = 5, StreetLampDensity = 1.35f, FurnitureDensity = 0.75f, TreeCount = 14, WarmLamps = false,
            SkyTop = new Color("#435e78"), SkyHorizon = new Color("#c4ced2"), FogColor = new Color("#b2bec4"),
            SunColor = new Color("#ffe1ba"), GroundNear = new Color("#656b62"), GroundFar = new Color("#7b8380"),
            FacadeTint = new Color("#8f9aa1"),
            SunPitchDeg = -24f, FogDensity = 0.000095f, Exposure = 0.95f,
        },
        new()
        {
            Index = 7, Name = "山湾住宅区", English = "HILLSIDE RESIDENCES",
            Concept = "退台公寓、坡地树冠与尺度亲切的社区街", Landmark = "西岸回环住宅群",
            SignBrands = new[] { "西岸公寓", "山湾超市", "梧桐咖啡", "社区诊所", "白鹭酒店", "西岸面包房" },
            TowerDensity = 0.66f, HeightMin = 24f, HeightMax = 72f, TallChance = 0.12f, FootprintScale = 1.08f,
            ProfileOffset = 1, StreetLampDensity = 0.9f, FurnitureDensity = 1.05f, TreeCount = 44, WarmLamps = true,
            SkyTop = new Color("#3d6586"), SkyHorizon = new Color("#e7c7a4"), FogColor = new Color("#c9c0af"),
            SunColor = new Color("#ffd6a0"), GroundNear = new Color("#5f7453"), GroundFar = new Color("#788865"),
            FacadeTint = new Color("#c0a68e"),
            SunPitchDeg = -20f, FogDensity = 0.000075f, Exposure = 0.98f,
        },
        new()
        {
            Index = 8, Name = "暮色空港", English = "SUNSET AIRFIELD",
            Concept = "宽体航站楼、开阔跑道视线与金色暮霭", Landmark = "云湾航站楼与塔台天际线",
            SignBrands = new[] { "云湾机场", "航站酒店", "海港航空", "空港书店", "云湾银行", "航站咖啡" },
            TowerDensity = 0.42f, HeightMin = 12f, HeightMax = 38f, TallChance = 0.02f, FootprintScale = 1.62f,
            ProfileOffset = 3, StreetLampDensity = 1.55f, FurnitureDensity = 0.7f, TreeCount = 16, WarmLamps = true,
            SkyTop = new Color("#39558b"), SkyHorizon = new Color("#f4b58a"), FogColor = new Color("#d0aa9a"),
            SunColor = new Color("#ffc58d"), GroundNear = new Color("#777460"), GroundFar = new Color("#94876d"),
            FacadeTint = new Color("#c2b29a"),
            SunPitchDeg = -13f, FogDensity = 0.00008f, Exposure = 0.98f,
        },
    };

    public static CloudBayDistrict Get(int zone)
    {
        return Catalog[((zone % Count) + Count) % Count];
    }

    public static ThemeStyle StyleFor(int zone)
    {
        CloudBayDistrict district = Get(zone);
        ThemeStyle style = GameData.Style(TrackTheme.City);
        ApplyTo(style, zone);
        return style;
    }

    public static void ApplyTo(ThemeStyle style, int zone)
    {
        CloudBayDistrict district = Get(zone);
        style.Theme = TrackTheme.City;
        style.Night = false;
        style.Wet = false;
        style.Snow = false;
        style.SkyTop = district.SkyTop;
        style.SkyHorizon = district.SkyHorizon;
        style.SkyGround = style.SkyHorizon.Darkened(0.28f);
        style.FogColor = district.FogColor;
        style.SunColor = district.SunColor;
        style.GroundNear = district.GroundNear;
        style.GroundFar = district.GroundFar;
        style.SunPitchDeg = district.SunPitchDeg;
        style.FogDensity = district.FogDensity;
        style.Exposure = district.Exposure;
        style.GlowIntensity = 0.18f;
    }

    public static string Label(int zone)
    {
        CloudBayDistrict district = Get(zone);
        return $"{district.Name} · {district.English}";
    }
}
