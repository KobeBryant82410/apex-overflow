using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal enum VisionMood
{
    Day,
    Golden,
    Dusk,
}

internal readonly record struct VisionDistrict(
    float From, float To, string Index, string Name, string En, string Caption, Color Accent);

/// <summary>
/// 云湾都会城市改版方案预览。独立于正式五图流程，用新路线、日光写实都会、
/// 滨水港湾、老城街区与南站枢纽展示效果，确认后再决定是否替换霓虹都会。
/// </summary>
public sealed partial class CityVisionPreview : Node3D
{
    private float HalfW => _route.HalfWidth;
    private const float SidewalkWidth = 9.2f;
    private const float GroundY = 0.25f;
    private const float RouteCenteredMapScale = 3.3056199f;
    private static readonly Vector2 MapCenter = new(1022.6f, 545.6f);

    internal static readonly VisionDistrict[] Districts =
    {
        new(0.000f, 0.100f, "01", "梧桐里", "WUTONG OLD TOWN", "坡顶老宅、骑楼店招与林荫十字街", new Color("#d37a4d")),
        new(0.100f, 0.340f, "02", "云脊商务带", "YUNJI SKYLINE", "沿山脊抬升的玻璃塔群与观景高架", new Color("#75a8c4")),
        new(0.340f, 0.440f, "03", "云湾港", "CLOUD BAY HARBOUR", "环湖金融港、滨水步道与云湾之眼", new Color("#5eb3b3")),
        new(0.440f, 0.580f, "04", "中城回廊", "MIDTOWN GALLERY", "层层退台的混合街区与架空花园", new Color("#c6a163")),
        new(0.580f, 0.730f, "05", "峡谷大道", "CANYON BOULEVARD", "斜向贯穿全城的林荫商务主轴", new Color("#7f9ac5")),
        new(0.730f, 0.850f, "06", "南站枢纽", "SOUTH STATION", "拱顶中央车站、体育场与市民广场", new Color("#bd7963")),
        new(0.850f, 1.000f, "07", "西岸回环", "WEST GARDEN LOOP", "砖石住宅、口袋公园与连续发卡弯", new Color("#84a37d")),
    };

    private static readonly string[] ViewOrder = { "drive", "diagonal", "harbor", "skyline", "overview", "station", "oldtown" };

    private TrackDef _def = GameData.CityVisionPreview;
    private TrackRoute _route = null!;
    private ThemeStyle _style = null!;
    private VisionMood _mood = VisionMood.Day;
    private float _mapScale;
    private Vector2 _mapWorldCenter;
    private bool _routeCenteredMap;
    private string _view = "drive";
    private string _shotPath = "";
    private int _captureFrame = -1;
    private int _warmupSteps;
    private bool _hideUi;
    private bool _autoDrive = true;
    private int _frameCounter;
    private float _simTime;
    private float _cameraBlend = 1f;
    private Vector3 _camStatePos;
    private Vector3 _camStateLook;
    private float _camStateFov = 60f;
    private bool _hasCamState;
    private int _lastDistrict = -1;
    private float _lastProgress = -1f;
    private string _lastMoodKey = "";
    private int _uiFrame;
    private bool _builderMode;

    private VehiclePhysics _physics = null!;
    private VehicleVisual _vehicle = null!;
    private Camera3D _camera = null!;
    private WorldEnvironment _worldEnv = null!;
    private Godot.Environment _env = null!;
    private SkyAtmosphere _sky = null!;
    private DirectionalLight3D _sun = null!;
    private ShaderMaterial _roadMat = null!;
    private ShaderMaterial _groundMat = null!;
    private ShaderMaterial _waterMat = null!;
    private ShaderMaterial _pavingMat = null!;
    private StandardMaterial3D? _glowWarmMat;
    private StandardMaterial3D? _glowAmberMat;
    private StandardMaterial3D? _glowCoolMat;
    private ShaderMaterial _glassMat = null!;
    private RouteClearance _clearance = null!;
    private readonly List<ReservedZone> _reservedZones = new();

    private Font _fontSans = null!;
    private Font _fontDisplay = null!;
    private Font _fontNumeric = null!;
    private CanvasLayer _uiLayer = null!;
    private Control _uiRoot = null!;
    private Panel _titlePanel = null!;
    private Panel _districtPanel = null!;
    private Panel _speedPanel = null!;
    private Panel _badgePanel = null!;
    private Label _lblTitle = null!;
    private Label _lblSubTitle = null!;
    private Label _lblBadge = null!;
    private Label _lblDistrictIndex = null!;
    private Label _lblDistrictName = null!;
    private Label _lblDistrictEn = null!;
    private Label _lblDistrictCaption = null!;
    private ColorRect _districtAccent = null!;
    private ColorRect _progressFill = null!;
    private Label _lblProgress = null!;
    private Label _lblSpeed = null!;
    private Label _lblSpeedUnit = null!;
    private Label _lblAuto = null!;
    private Label _lblMood = null!;
    private Label _lblView = null!;
    private Label _lblFooter = null!;
    private VisionMapControl _map = null!;

    internal static CityVisionPreview CreateRaceCity(Node host, TrackDef def, TrackRoute route, ThemeStyle style)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(style);

        bool routeCentered = def.Layout == "workshop";
        var city = new CityVisionPreview
        {
            Name = $"CloudBayCity_{def.Id}",
            _builderMode = true,
            _def = def,
            _route = route,
            _style = style,
            _mood = style.Night ? VisionMood.Dusk : VisionMood.Day,
            _routeCenteredMap = routeCentered,
            _mapScale = routeCentered ? RouteCenteredMapScale : route.ControlScale,
            _mapWorldCenter = routeCentered ? RouteBoundsCenter(route) : Vector2.Zero,
            _clearance = new RouteClearance(route),
        };
        host.AddChild(city);
        return city;
    }

    internal IEnumerable<string> BuildCityStages()
    {
        var city = this;
        var stageWatch = System.Diagnostics.Stopwatch.StartNew();
        long t0 = stageWatch.ElapsedMilliseconds;

        city.BuildGround();
        long t1 = stageWatch.ElapsedMilliseconds;
        // 正式赛道：行车道、标线、修补痕与湿路高光全部复用 RaceWorld 的正式道路引擎；
        // 这里只构建城市人行道、路缘和绿化带，避免预览版柏油路覆盖正式路面。
        city.BuildRoad(buildDrivableSurface: false);
        long t2 = stageWatch.ElapsedMilliseconds;
        city.InitReservedZones();
        long t3 = stageWatch.ElapsedMilliseconds;
        city.BuildHarbor();
        long t4 = stageWatch.ElapsedMilliseconds;
        foreach (string stage in CityTreeKit.LoadStages()) yield return stage;
        yield return "布置城市绿化";
        city.BuildParks();
        long t5 = stageWatch.ElapsedMilliseconds;
        yield return "构建街区";
        city.BuildStreetfront();
        long t6 = stageWatch.ElapsedMilliseconds;
        yield return "构建天际线";
        city.BuildTowers();
        long t7 = stageWatch.ElapsedMilliseconds;
        city.BuildLandmarks();
        long t8 = stageWatch.ElapsedMilliseconds;
        yield return "布置城市设施";
        city.BuildFurniture();
        long t9 = stageWatch.ElapsedMilliseconds;
        yield return "合并城市场景";
        city.CommitRaceCity();
        long t10 = stageWatch.ElapsedMilliseconds;
        GD.Print($"[CloudBayCityProfile] ground={t1 - t0} road={t2 - t1} reserve={t3 - t2} " +
                 $"harbor={t4 - t3} parks={t5 - t4} streetfront={t6 - t5} towers={t7 - t6} " +
                 $"landmarks={t8 - t7} furniture={t9 - t8} commit={t10 - t9} total={t10}");
    }

    private void CommitRaceCity()
    {
        var commitWatch = System.Diagnostics.Stopwatch.StartNew();
        CommitCityTrees();
        long treesMs = commitWatch.ElapsedMilliseconds;
        _facadeBatch.Commit(this);
        _roofBatch.Commit(this);
        _detailBatch.Commit(this, "VisionCityDetails", MeshBatch.VertexColorMaterial(0.72f, 0.08f, true), true, true);
        _treeBatch.Commit(this, "VisionCityTrees", MeshBatch.VertexColorMaterial(0.94f, 0f, true), true, true);
        _greenBatch.Commit(this, "VisionCityGreensAndPlazas", MeshBatch.VertexColorMaterial(0.90f, 0f, true), false, true);
        _streetBatch.Commit(this, "VisionCityStreetNetwork", MeshBatch.VertexColorMaterial(0.87f, 0.02f, true), false, true);
        long batchesMs = commitWatch.ElapsedMilliseconds;
        RunRoadClearanceAudit();
        AuditGroundCorridorClearance();
        long auditMs = commitWatch.ElapsedMilliseconds;
        GD.Print($"[CloudBayCityProfile] commit trees={treesMs} batches={batchesMs - treesMs} audits={auditMs - batchesMs}");
        GD.Print($"[CloudBayCity] race-ready buildings={_previewBuildingCount} blocks={_previewStreetBlockCount} " +
                 $"trees={_previewTreeCount} towers={_previewTowerCount} streetfront={_streetKitCount} crowns={_streetKitCrownCount}");
    }

    internal void ApplyRaceStyle(ThemeStyle style, WeatherPreset? weather)
    {
        _style = style;
        _mood = style.Night ? VisionMood.Dusk : VisionMood.Day;
        float rain = weather?.Rain ?? 0f;
        if (_roadMat != null)
            SurfaceMaterials.SetRoadStyle(_roadMat, style, style.AccentA, style.AccentB, rain);
        if (_groundMat != null)
            SurfaceMaterials.SetTerrainStyle(_groundMat, style);

        Color wall = style.BuildingBody.Lerp(style.Night ? new Color("#a3a8c2") : new Color("#e0d9ca"), 0.55f);
        Color glass = style.WindowCool.Lerp(style.Night ? new Color("#8d9dcc") : new Color("#9bbbd1"), 0.45f);
        float emission = style.Night ? 0.72f : (rain > 0.05f ? 0.20f : 0.14f);
        HighPolyCityTowerKit.SetDaylightMode(!style.Night || true, wall, glass, emission);
        CityStreetfrontKit.SetDaylight(
            style.Night ? 0.86f : 1.06f,
            style.Night ? 0.90f : 0.42f,
            style.Night ? 0.84f : 0.72f,
            style.Night ? 0.72f : 0.80f,
            style.Night ? 0.64f : 0.52f);
        if (_glowWarmMat != null) _glowWarmMat.EmissionEnergyMultiplier = style.Night ? 1.45f : 0.32f;
        if (_glowAmberMat != null) _glowAmberMat.EmissionEnergyMultiplier = style.Night ? 1.30f : 0.30f;
        if (_glowCoolMat != null) _glowCoolMat.EmissionEnergyMultiplier = style.Night ? 1.20f : 0.26f;
        if (_waterMat != null)
        {
            _waterMat.SetShaderParameter("deep_color", style.Night ? new Color("#183148") : new Color("#24576b"));
            _waterMat.SetShaderParameter("shallow_color", style.Night ? new Color("#566b86") : new Color("#61a2a5"));
        }
    }

    public override void _Ready()
    {
        if (_builderMode) return;
        ParseArgs(OS.GetCmdlineUserArgs());
        _fontSans = AppFonts.Sans;
        _fontDisplay = AppFonts.Display;
        _fontNumeric = AppFonts.Numeric;
        _route = new TrackRoute(_def);
        _mapScale = _route.ControlScale;
        _clearance = new RouteClearance(_route);
        _style = BuildVisionStyle(_mood);

        BuildAtmosphere();
        BuildGround();
        BuildRoad();
        InitReservedZones();
        BuildHarbor();
        BuildParks();
        BuildStreetfront();
        BuildTowers();
        BuildLandmarks();
        BuildFurniture();
        BuildGates();

        SpawnVehicle();
        BuildUi();
        ApplyMood(_mood, true);
        ResetVehicleTransport(_physics.Proj.S);
        RunWarmup();
        SnapOrSmoothCamera(0f, true);
        UpdateUi(true);
        if (_hideUi) _uiLayer.Visible = false;

        GD.Print($"[CityVisionPreview] ready route={_route.Length:0.0}m halfWidth={_route.HalfWidth:0.0}m " +
                 $"mood={_mood} view={_view} startS={_physics.Proj.S:0.0} " +
                 $"towers={_previewTowerCount} streetBlocks={_previewStreetBlockCount} trees={_previewTreeCount}");
    }

    private void ParseArgs(string[] args)
    {
        string Val(string prefix, string fallback = "")
        {
            foreach (string arg in args)
                if (arg.StartsWith(prefix, StringComparison.Ordinal)) return arg[prefix.Length..];
            return fallback;
        }

        _view = Val("--view=", "drive").ToLowerInvariant();
        if (!Array.Exists(ViewOrder, v => v == _view)) _view = "drive";
        _shotPath = Val("--shot=", Val("--screenshot=", ""));
        _captureFrame = int.TryParse(Val("--frames=", "-1"), out int fr) ? fr : -1;
        if (!string.IsNullOrEmpty(_shotPath) && _captureFrame < 0) _captureFrame = 12;
        _warmupSteps = Mathf.Clamp(int.TryParse(Val("--warmup=", "0"), out int ws) ? ws : 0, 0, 3600);
        _hideUi = Array.IndexOf(args, "--no-ui") >= 0;
        _autoDrive = Val("--auto=", "1") != "0";
        string mood = Val("--mood=", "day").ToLowerInvariant();
        _mood = mood switch
        {
            "day" => VisionMood.Day,
            "dusk" => VisionMood.Dusk,
            "golden" => VisionMood.Golden,
            _ => VisionMood.Day,
        };
        string vehicleId = Val("--vehicle=", "apex-gt");
        _previewVehicle = GameData.Vehicle(vehicleId);
        _startOverrideS = float.TryParse(Val("--s=", "-1"), out float s) ? s : -1f;
    }

    private VehicleDef _previewVehicle = GameData.Vehicles[0];
    private float _startOverrideS = -1f;

    /* ------------------------------------------------------------------ */
    /* 时段、光照与大气                                                     */
    /* ------------------------------------------------------------------ */

    internal static string MoodLabel(VisionMood mood) => mood switch
    {
        VisionMood.Day => "14:30 晴 · 日光",
        VisionMood.Dusk => "19:10 · 蓝调时刻",
        _ => "17:50 · 黄金时刻",
    };

    private static ThemeStyle BuildVisionStyle(VisionMood mood)
    {
        if (mood == VisionMood.Day)
        {
            return new ThemeStyle
            {
                Theme = TrackTheme.City, Night = false, Wet = false, Snow = false,
                SkyTop = new Color("#2f6cae"), SkyHorizon = new Color("#b9d7e6"), SkyGround = new Color("#5f7885"),
                FogColor = new Color("#afccdc"), SunColor = new Color("#fff0d2"), AmbientColor = new Color("#9dbbd8"),
                SunEnergy = 1.04f, AmbientEnergy = 0.25f, Exposure = 0.74f, GlowIntensity = 0.06f,
                FogDensity = 0.000019f, Roughness = 0.86f, TerrainDetail = 0.9f,
                SunPitchDeg = -47f, SunYawDeg = -38f,
                GroundNear = new Color("#687c59"), GroundFar = new Color("#7b8968"), RockColor = new Color("#6e746a"),
                FoliageColor = new Color("#2f5c36"), FoliageAccent = new Color("#588648"),
                RoadColor = new Color("#3a4047"), RoadEdge = new Color("#eee9da"),
                AccentA = new Color("#e38a52"), AccentB = new Color("#4daab4"),
                BuildingBody = new Color("#bdb8ad"), WindowWarm = new Color("#ffd29d"), WindowCool = new Color("#a1c9e0"),
                MountainColor = new Color("#798b9a"), MountainSnow = new Color("#dde4e8"),
            };
        }
        if (mood == VisionMood.Dusk)
        {
            return new ThemeStyle
            {
                Theme = TrackTheme.City, Night = false, Wet = false, Snow = false,
                SkyTop = new Color("#1d315e"), SkyHorizon = new Color("#c07d86"), SkyGround = new Color("#4f526a"),
                FogColor = new Color("#8e8298"), SunColor = new Color("#ffc79b"), AmbientColor = new Color("#8292bc"),
                SunEnergy = 1.28f, AmbientEnergy = 0.68f, Exposure = 1.03f, GlowIntensity = 0.38f,
                FogDensity = 0.000060f, Roughness = 0.78f, TerrainDetail = 0.8f,
                SunPitchDeg = -9f, SunYawDeg = -74f,
                GroundNear = new Color("#555a54"), GroundFar = new Color("#646a64"), RockColor = new Color("#64646f"),
                FoliageColor = new Color("#263d37"), FoliageAccent = new Color("#486657"),
                RoadColor = new Color("#313844"), RoadEdge = new Color("#f1e8dd"),
                AccentA = new Color("#e29264"), AccentB = new Color("#69a6c4"),
                BuildingBody = new Color("#9f9fae"), WindowWarm = new Color("#ffd09a"), WindowCool = new Color("#9bb7e3"),
                MountainColor = new Color("#515c7f"), MountainSnow = new Color("#a5a8c0"),
            };
        }
        return new ThemeStyle
        {
            Theme = TrackTheme.City, Night = false, Wet = false, Snow = false,
            SkyTop = new Color("#294f7a"), SkyHorizon = new Color("#f0b37d"), SkyGround = new Color("#746969"),
            FogColor = new Color("#dfb9a1"), SunColor = new Color("#ffd5a4"), AmbientColor = new Color("#9b9eb1"),
            SunEnergy = 2.24f, AmbientEnergy = 0.58f, Exposure = 0.96f, GlowIntensity = 0.25f,
            FogDensity = 0.000044f, Roughness = 0.88f, TerrainDetail = 0.85f,
            SunPitchDeg = -17f, SunYawDeg = -66f,
            GroundNear = new Color("#77785f"), GroundFar = new Color("#8c8b72"), RockColor = new Color("#8a7568"),
            FoliageColor = new Color("#3b5736"), FoliageAccent = new Color("#83935c"),
            RoadColor = new Color("#3a3c40"), RoadEdge = new Color("#f6edda"),
            AccentA = new Color("#e48a50"), AccentB = new Color("#4faeb8"),
            BuildingBody = new Color("#bdb3a0"), WindowWarm = new Color("#ffc888"), WindowCool = new Color("#92b9d0"),
            MountainColor = new Color("#7b7e8d"), MountainSnow = new Color("#d2c6c0"),
        };
    }

    private void BuildAtmosphere()
    {
        _sky = new SkyAtmosphere();
        _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = _sky.Sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = _style.AmbientColor,
            AmbientLightEnergy = _style.AmbientEnergy,
            AmbientLightSkyContribution = 0.34f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = _style.Exposure,
            TonemapAgxWhite = 4.8f,
            TonemapAgxContrast = 1.24f,
            GlowEnabled = true,
            GlowIntensity = _style.GlowIntensity,
            GlowNormalized = true,
            GlowBloom = 0.0f,
            GlowStrength = 0.74f,
            GlowHdrThreshold = 1.35f,
            GlowHdrScale = 0.35f,
            GlowHdrLuminanceCap = 9.0f,
            SsaoEnabled = true,
            SsaoIntensity = 1.85f,
            SsrEnabled = true,
            SsrMaxSteps = 96,
            SsrFadeIn = 0.14f,
            SsrFadeOut = 5.0f,
            SsrDepthTolerance = 0.22f,
            FogEnabled = true,
            FogLightColor = _style.FogColor,
            FogDensity = _style.FogDensity,
            FogSunScatter = 0.38f,
            FogAerialPerspective = 0.28f,
            FogSkyAffect = SkyAtmosphere.RecommendedFogSkyAffect,
            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.000045f,
            VolumetricFogAlbedo = new Color(0.91f, 0.89f, 0.86f),
            VolumetricFogEmission = _style.FogColor.Darkened(0.42f),
            VolumetricFogEmissionEnergy = 0.08f,
            VolumetricFogAnisotropy = 0.52f,
            VolumetricFogLength = 190f,
            VolumetricFogDetailSpread = 1.4f,
            VolumetricFogAmbientInject = 0.55f,
            VolumetricFogSkyAffect = 0.0f,
        };
        RenderQuality.ApplyEnvironment(_env);
        _env.SetGlowLevel(0, 0.0f);
        _env.SetGlowLevel(1, 0.14f);
        _env.SetGlowLevel(2, 0.30f);
        _env.SetGlowLevel(3, 0.27f);
        _env.SetGlowLevel(4, 0.18f);
        _env.SetGlowLevel(5, 0.08f);
        _env.SetGlowLevel(6, 0.03f);
        _sky.AttachToEnvironment(_env, _style);
        _worldEnv = new WorldEnvironment { Name = "VisionAtmosphere", Environment = _env };
        AddChild(_worldEnv);

        _sun = new DirectionalLight3D
        {
            Name = "VisionSun",
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = RenderQuality.OutdoorShadowDistance,
            DirectionalShadowFadeStart = 0.84f,
            LightVolumetricFogEnergy = 0.9f,
        };
        AddChild(_sun);
        ApplySunAndSky();
    }

    private void ApplySunAndSky()
    {
        _sky.Apply(_style, _style.AccentA, _style.AccentB);
        _env.AmbientLightColor = _style.AmbientColor;
        _env.AmbientLightEnergy = _style.AmbientEnergy;
        _env.TonemapExposure = _style.Exposure;
        _env.GlowIntensity = _style.GlowIntensity;
        _env.GlowHdrThreshold = _mood == VisionMood.Dusk ? 1.05f : 1.34f;
        _env.GlowStrength = _mood == VisionMood.Dusk ? 0.92f : 0.72f;
        _env.FogLightColor = _style.FogColor;
        _env.FogDensity = _style.FogDensity;
        _env.FogSunScatter = _mood == VisionMood.Dusk ? 0.22f : 0.42f;
        _env.VolumetricFogDensity = _mood == VisionMood.Dusk ? 0.000060f : 0.000038f;
        _env.VolumetricFogEmission = _style.FogColor.Darkened(_mood == VisionMood.Dusk ? 0.58f : 0.44f);
        _sun.LightColor = _style.SunColor;
        _sun.LightEnergy = _style.SunEnergy;
        _sun.RotationDegrees = new Vector3(_style.SunPitchDeg, _style.SunYawDeg, 0f);
        if (_roadMat != null) SurfaceMaterials.SetRoadStyle(_roadMat, _style, _style.AccentA, _style.AccentB, 0f);
        if (_groundMat != null) SurfaceMaterials.SetTerrainStyle(_groundMat, _style);
    }

    private void ApplyMood(VisionMood mood, bool force = false)
    {
        _mood = mood;
        _style = BuildVisionStyle(mood);
        ApplySunAndSky();
        Color wall = mood switch
        {
            VisionMood.Day => new Color("#e0d9ca"),
            VisionMood.Dusk => new Color("#a3a8c2"),
            _ => new Color("#d2c4ad"),
        };
        Color glass = mood switch
        {
            VisionMood.Day => new Color("#9bbbd1"),
            VisionMood.Dusk => new Color("#8d9dcc"),
            _ => new Color("#9fb7c8"),
        };
        float emission = mood == VisionMood.Dusk ? 0.72f : (mood == VisionMood.Day ? 0.14f : 0.26f);
        HighPolyCityTowerKit.SetDaylightMode(true, wall, glass, emission);
        if (HighPolyCityTowerKit.IsReady) HighPolyCityTowerKit.Warmup(false);
        if (_glowWarmMat != null) _glowWarmMat.EmissionEnergyMultiplier = mood == VisionMood.Dusk ? 1.45f : (mood == VisionMood.Day ? 0.32f : 0.72f);
        if (_glowAmberMat != null) _glowAmberMat.EmissionEnergyMultiplier = mood == VisionMood.Dusk ? 1.30f : (mood == VisionMood.Day ? 0.30f : 0.66f);
        if (_glowCoolMat != null) _glowCoolMat.EmissionEnergyMultiplier = mood == VisionMood.Dusk ? 1.20f : (mood == VisionMood.Day ? 0.26f : 0.52f);
        if (_waterMat != null)
        {
            _waterMat.SetShaderParameter("deep_color", mood == VisionMood.Dusk ? new Color("#183148") : new Color("#24576b"));
            _waterMat.SetShaderParameter("shallow_color", mood == VisionMood.Dusk ? new Color("#566b86") : new Color("#61a2a5"));
        }
        _lastMoodKey = "";
        if (!force) GD.Print($"[CityVisionPreview] mood={_mood} ({MoodLabel(_mood)})");
    }

    /* ------------------------------------------------------------------ */
    /* 坐标、路线辅助                                                       */
    /* ------------------------------------------------------------------ */

    internal Vector3 MapToWorld(float imageX, float imageY, float up = 0f)
    {
        float x = (imageX - MapCenter.X) * _mapScale;
        float z = (imageY - MapCenter.Y) * _mapScale;
        if (_routeCenteredMap) return new(_mapWorldCenter.X + x, up, _mapWorldCenter.Y + z);
        return new(x, up, z);
    }

    private static Vector2 RouteBoundsCenter(TrackRoute route)
    {
        Vector3 min = route.Samples[0].Pos;
        Vector3 max = min;
        foreach (RouteSample sample in route.Samples)
        {
            min = min.Min(sample.Pos);
            max = max.Max(sample.Pos);
        }
        return new Vector2((min.X + max.X) * 0.5f, (min.Z + max.Z) * 0.5f);
    }

    internal Vector3 RoadPoint(float s, float lateral, float up = 0f)
    {
        s = _route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / _route.Ds), 0, _route.Samples.Length - 1);
        RouteSample smp = _route.Samples[idx];
        return smp.Pos + smp.Right * lateral + Vector3.Up * up;
    }

    internal Vector3 RoadTangent(float s)
    {
        s = _route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / _route.Ds), 0, _route.Samples.Length - 1);
        return _route.Samples[idx].Tan;
    }

    internal Vector3 RoadRight(float s)
    {
        s = _route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / _route.Ds), 0, _route.Samples.Length - 1);
        return _route.Samples[idx].Right;
    }

    internal RouteProjection NearestRoute(float s)
    {
        s = _route.WrapS(s);
        return _route.Project(RoadPoint(s, 0f), Mathf.Clamp(Mathf.RoundToInt(s / _route.Ds), 0, _route.Samples.Length - 1), 80);
    }

    internal static int DistrictIndexAt(float t)
    {
        t = Mathf.PosMod(t, 1f);
        for (int i = 0; i < Districts.Length; i++)
            if (t >= Districts[i].From && t < Districts[i].To) return i;
        return Districts.Length - 1;
    }

    internal VisionDistrict DistrictAt(float s) => Districts[DistrictIndexAt(s / _route.Length)];

    /* ------------------------------------------------------------------ */
    /* 地面、道路与人行空间                                                 */
    /* ------------------------------------------------------------------ */

    private void BuildGround()
    {
        _groundMat = SurfaceMaterials.CreateTerrainMaterial("aerial_grass_rock", 0.90f, doubleSided: false);
        SurfaceMaterials.SetTerrainStyle(_groundMat, _style);
        var plane = new MeshInstance3D
        {
            Name = "VisionGround",
            Mesh = new PlaneMesh { Size = new Vector2(18000f, 16000f), SubdivideWidth = 1, SubdivideDepth = 1 },
            MaterialOverride = _groundMat,
            Position = new Vector3(0f, GroundY - 0.04f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(plane);
    }

    private static ShaderMaterial CreatePavingMaterial()
    {
        var shader = new Shader { Code = PavingShaderCode };
        var mat = new ShaderMaterial { Shader = shader, ResourceName = "VisionPaving" };
        return mat;
    }

    private void BuildRoad(bool buildDrivableSurface = true)
    {
        if (buildDrivableSurface)
        {
            _roadMat = SurfaceMaterials.CreateRoadMaterial(0.86f, 0f);
            SurfaceMaterials.SetRoadStyle(_roadMat, _style, _style.AccentA, _style.AccentB, 0f);
        }
        _pavingMat = CreatePavingMaterial();

        var road = new MeshBatch();
        var markings = new MeshBatch();
        var sidewalk = new MeshBatch();
        var curbs = new MeshBatch();
        var verge = new MeshBatch();

        int n = _route.Samples.Length;
        int segs = n;
        float halfW = _route.HalfWidth;
        for (int i = 0; i < segs; i++)
        {
            RouteSample a = _route.Samples[i];
            RouteSample b = _route.Samples[(i + 1) % n];
            float s0 = i * _route.Ds;
            float s1 = (i + 1) * _route.Ds;
            Vector3 upA = a.Pos + Vector3.Up * 0.035f;
            Vector3 upB = b.Pos + Vector3.Up * 0.035f;
            float grain = 0.95f + 0.05f * Hash01(i * 17 + 3);
            Color rc = _style.RoadColor.Lightened((grain - 0.95f) * 0.65f);
            Vector3 l0 = upA - a.Right * halfW, r0 = upA + a.Right * halfW;
            Vector3 l1 = upB - b.Right * halfW, r1 = upB + b.Right * halfW;
            float v0 = s0 / 3.6f, v1 = s1 / 3.6f;
            if (buildDrivableSurface)
            {
                road.QuadUV(l0, l1, r1, r0,
                    new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, v0),
                    rc.Lightened(0.70f), Vector3.Up);
            }

            void LineSeg(Vector3 c0, Vector3 c1, Vector3 right0, Vector3 right1, float lat, float width, Color col)
            {
                Vector3 p0 = c0 + right0 * lat, p1 = c1 + right1 * lat;
                Vector3 q0 = c0 + right0 * (lat + width), q1 = c1 + right1 * (lat + width);
                markings.Quad(p0, p1, q1, q0, col, Vector3.Up);
            }

            Vector3 lineA = upA + Vector3.Up * 0.028f;
            Vector3 lineB = upB + Vector3.Up * 0.028f;
            Color white = new("#f5f1e6");
            Color amber = new("#e9b85e");
            float edgeInset = 0.62f;
            if (buildDrivableSurface)
            {
                LineSeg(lineA, lineB, a.Right, b.Right, -(halfW - edgeInset), 0.19f, white);
                LineSeg(lineA, lineB, a.Right, b.Right, halfW - edgeInset - 0.19f, 0.19f, white);
                LineSeg(lineA, lineB, a.Right, b.Right, -0.32f, 0.12f, amber);
                LineSeg(lineA, lineB, a.Right, b.Right, 0.20f, 0.12f, amber);
                if (i % 11 < 4)
                {
                    LineSeg(lineA, lineB, a.Right, b.Right, -halfW * 0.50f - 0.06f, 0.12f, white.Darkened(0.08f));
                    LineSeg(lineA, lineB, a.Right, b.Right, halfW * 0.50f - 0.06f, 0.12f, white.Darkened(0.08f));
                }

                // 时段路口斑马线 + 停止线。
                float nextStop = Mathf.Ceil((s0 + 0.1f) / 900f) * 900f;
                if (Mathf.Abs(s0 - nextStop) < 9f && i % 2 == 0)
                {
                    for (float lat = -halfW + 1.25f; lat < halfW - 1.0f; lat += 1.28f)
                        LineSeg(lineA, lineB, a.Right, b.Right, lat, 0.62f, white);
                }
                if (Mathf.Abs(s0 - (nextStop + 9.2f)) < 1.1f)
                {
                    LineSeg(lineA, lineB, a.Right, b.Right, -halfW + 0.8f, (halfW - 0.8f) * 2f, white);
                }
            }

            // 人行道、圆角路缘与外侧连续绿化带；不再使用低模灰挡墙和球形杆灯。
            float walkIn = halfW + 0.20f;
            float walkOut = halfW + SidewalkWidth;
            Color walkTone = new Color("#b8b4aa").Lerp(new Color("#c8c3b8"), 0.3f + 0.25f * Hash01(i * 7 + 1));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 in0 = upA + a.Right * side * walkIn + Vector3.Up * 0.13f;
                Vector3 in1 = upB + b.Right * side * walkIn + Vector3.Up * 0.13f;
                Vector3 out0 = upA + a.Right * side * walkOut + Vector3.Up * 0.13f;
                Vector3 out1 = upB + b.Right * side * walkOut + Vector3.Up * 0.13f;
                float u0 = walkIn / 3.2f, u1 = walkOut / 3.2f;
                // 外侧绿化带颜色轻微偏暖，给街墙与人行道之间留出层次。
                sidewalk.QuadUV(out0, out1, in1, in0,
                    new Vector2(side > 0 ? u0 : u1, v0), new Vector2(side > 0 ? u0 : u1, v1),
                    new Vector2(side > 0 ? u1 : u0, v1), new Vector2(side > 0 ? u1 : u0, v0),
                    walkTone, Vector3.Up);
                Vector3 curbOut = a.Right * side;
                Color curbCol = new Color("#d7d2c7");
                Vector3 curbBaseA = upA + curbOut * halfW + Vector3.Up * 0.012f;
                Vector3 curbBaseB = upB + b.Right * side * halfW + Vector3.Up * 0.012f;
                curbs.Quad(curbBaseA, curbBaseB,
                    in1, in0, curbCol, Vector3.Up);
                curbs.Quad(curbBaseA, in0, in1,
                    curbBaseB, new Color("#8f8d87"),
                    new Vector3(a.Right.X * side, 0.2f, a.Right.Z * side));
                Vector3 lip0 = out0 - Vector3.Up * 0.42f;
                Vector3 lip1 = out1 - Vector3.Up * 0.42f;
                curbs.Quad(out0, out1, lip1, lip0, new Color("#9a968c"), a.Right * side);
                float greenIn = halfW + SidewalkWidth - 1.55f;
                float greenOut = halfW + SidewalkWidth;
                Vector3 g0 = upA + a.Right * side * greenIn + Vector3.Up * 0.165f;
                Vector3 g1 = upB + b.Right * side * greenIn + Vector3.Up * 0.165f;
                Vector3 g2 = upB + b.Right * side * greenOut + Vector3.Up * 0.165f;
                Vector3 g3 = upA + a.Right * side * greenOut + Vector3.Up * 0.165f;
                Color lawnA = new Color("#4d6745");
                Color lawnB = new Color("#60794f");
                Color lawn = lawnA.Lerp(lawnB, 0.35f + 0.35f * Hash01(i * 13 + side * 5 + 21));
                verge.Quad(g3, g2, g1, g0, lawn, Vector3.Up);
            }
        }

        if (buildDrivableSurface)
        {
            road.Commit(this, "VisionAsphalt", _roadMat, true, true);
            markings.Commit(this, "VisionRoadMarkings", MeshBatch.VertexColorMaterial(0.72f, 0f, true), false, true);
        }
        sidewalk.Commit(this, "VisionSidewalks", _pavingMat, true, true);
        curbs.Commit(this, "VisionStoneCurbs", MeshBatch.VertexColorMaterial(0.82f, 0f, true), false, true);
        verge.Commit(this, "VisionStreetVerge", MeshBatch.VertexColorMaterial(0.92f, 0f, true), false, true);
        GD.Print($"[CityVisionPreview] road built segs={segs} halfWidth={halfW:0.0} length={_route.Length:0}m");
    }

    static float Hash01(int v)
    {
        unchecked
        {
            uint x = (uint)v;
            x ^= x >> 16; x *= 0x7feb352du;
            x ^= x >> 15; x *= 0x846ca68bu;
            x ^= x >> 16;
            return (x & 0x00ffffffu) / 16777216f;
        }
    }

    /* ------------------------------------------------------------------ */
    /* 载具、驾驶与机位                                                     */
    /* ------------------------------------------------------------------ */

    private void SpawnVehicle()
    {
        _physics = new VehiclePhysics(_previewVehicle, _route);
        float startS = _startOverrideS >= 0f ? _route.WrapS(_startOverrideS) : 0f;
        _physics.ResetAt(startS, true);
        _vehicle = new VehicleVisual { Name = "VisionVehicle" };
        AddChild(_vehicle);
        _vehicle.Build(_previewVehicle);
        _vehicle.Sync(_physics, 0.016f);
        _camera = new Camera3D
        {
            Name = "VisionCamera",
            Current = true,
            Near = 0.12f,
            Far = 7600f,
            Fov = 60f,
        };
        AddChild(_camera);
    }

    private void ResetVehicleTransport(float s)
    {
        _physics.ResetAt(_route.WrapS(s), true);
        _simTime = 0f;
        _vehicle.Sync(_physics, 0.016f);
        _hasCamState = false;
    }

    private void RunWarmup()
    {
        if (_warmupSteps <= 0) return;
        const float dt = 1f / 60f;
        for (int i = 0; i < _warmupSteps; i++)
        {
            DriveInput input = _physics.AutoPilot(0.64f, 0.94f);
            _physics.Update(dt, input);
            _simTime += dt;
        }
        _vehicle.Sync(_physics, dt);
        _hasCamState = false;
        SnapOrSmoothCamera(0f, true);
    }

    private DriveInput ReadDriveInput()
    {
        bool left = Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left);
        bool right = Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right);
        bool up = Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up);
        bool down = Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down);
        bool handbrake = Input.IsKeyPressed(Key.Space);
        if (left || right || up || down || handbrake) _autoDrive = false;
        if (_autoDrive)
        {
            DriveInput auto = _physics.AutoPilot(0.64f, 0.94f);
            return auto;
        }
        return new DriveInput
        {
            Throttle = up ? 1f : 0f,
            Brake = down ? 1f : 0f,
            Steer = (right ? 1f : 0f) - (left ? 1f : 0f),
            Handbrake = handbrake,
        };
    }

    private void UpdateSimulation(float dt)
    {
        const float step = 1f / 60f;
        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / step), 1, 5);
        DriveInput input = ReadDriveInput();
        for (int i = 0; i < steps; i++)
        {
            _physics.Update(Mathf.Min(dt / steps, 1f / 30f), input);
            _simTime += dt / steps;
        }
        _vehicle.Sync(_physics, dt);
    }

    private void SnapOrSmoothCamera(float dt, bool snap = false)
    {
        if (_camera == null || _physics == null) return;
        Vector3 pos;
        Vector3 look;
        float fov;
        string mode = _view;
        if (mode == "harbor")
        {
            pos = MapToWorld(1908f, 842f, 92f);
            look = MapToWorld(1648f, 542f, 26f);
            fov = 51f;
        }
        else if (mode == "skyline")
        {
            pos = MapToWorld(900f, 748f, 104f);
            look = MapToWorld(1245f, 258f, 72f);
            fov = 48f;
        }
        else if (mode == "overview")
        {
            pos = MapToWorld(1000f, 1540f, 1120f);
            look = MapToWorld(1022f, 520f, 45f);
            fov = 55f;
        }
        else if (mode == "station")
        {
            pos = MapToWorld(704f, 948f, 38f);
            look = MapToWorld(860f, 998f, 22f);
            fov = 52f;
        }
        else if (mode == "oldtown")
        {
            pos = MapToWorld(136f, 228f, 46f);
            look = MapToWorld(420f, 405f, 10f);
            fov = 54f;
        }
        else
        {
            Vector3 fwd = new(Mathf.Sin(_physics.Yaw), 0f, Mathf.Cos(_physics.Yaw));
            float frac = Mathf.Clamp(_physics.SpeedKph / (_previewVehicle.TopSpeed * 3.6f), 0f, 1f);
            bool low = mode == "diagonal";
            float dist = low ? 4.4f + 0.55f * frac : 5.1f + 0.75f * frac;
            float height = low ? 1.58f + 0.14f * frac : 2.15f + 0.24f * frac;
            float ahead = low ? 8.8f + 3.8f * frac : 6.4f + 3.6f * frac;
            float lookY = low ? 0.90f : 1.12f;
            fov = low ? 52f + 4f * frac : 58f + 5f * frac;
            pos = _physics.Position - fwd * dist + Vector3.Up * height;
            look = _physics.Position + fwd * ahead + Vector3.Up * lookY;
        }

        if (snap || !_hasCamState)
        {
            _camStatePos = pos;
            _camStateLook = look;
            _camStateFov = fov;
            _hasCamState = true;
        }
        else
        {
            bool stationary = mode is "harbor" or "skyline" or "overview" or "station" or "oldtown";
            float k = stationary ? 1f - Mathf.Exp(-dt * 3.2f) : 1f - Mathf.Exp(-dt * 6.8f);
            _camStatePos = _camStatePos.Lerp(pos, k);
            _camStateLook = _camStateLook.Lerp(look, k);
            _camStateFov = Mathf.Lerp(_camStateFov, fov, k);
        }
        _camera.Position = _camStatePos;
        _camera.LookAt(_camStateLook, Vector3.Up);
        _camera.Fov = _camStateFov;
    }

    private void CycleView()
    {
        int idx = Array.IndexOf(ViewOrder, _view);
        _view = ViewOrder[(idx + 1 + ViewOrder.Length) % ViewOrder.Length];
        _hasCamState = false;
        ShowHint($"机位 · {ViewLabel(_view)}");
    }

    private static string ViewLabel(string view) => view switch
    {
        "diagonal" => "峡谷大道低机位",
        "harbor" => "云湾港俯瞰",
        "skyline" => "云脊天际线",
        "overview" => "城市总览",
        "station" => "南站枢纽",
        "oldtown" => "梧桐里老城",
        _ => "追车视角",
    };

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_builderMode) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                GetTree().Quit();
                break;
            case Key.V:
                CycleView();
                break;
            case Key.P:
                _autoDrive = !_autoDrive;
                ShowHint(_autoDrive ? "自动巡航已开启" : "已切换手动驾驶");
                break;
            case Key.T:
                ApplyMood((VisionMood)(((int)_mood + 1) % 3));
                ShowHint($"时段 · {MoodLabel(_mood)}");
                break;
            case Key.R:
                ResetVehicleTransport(_physics.Proj.S);
                break;
        }
    }

    private string _hintText = "";
    private float _hintTimer;

    private void ShowHint(string text)
    {
        _hintText = text;
        _hintTimer = 2.2f;
    }

    public override void _Process(double delta)
    {
        if (_builderMode) return;
        _frameCounter++;
        float dt = Mathf.Clamp((float)delta, 0.0001f, 0.05f);
        UpdateSimulation(dt);
        SnapOrSmoothCamera(dt);
        _hintTimer = Mathf.Max(0f, _hintTimer - dt);
        UpdateUi(false);
        if (_captureFrame >= 0 && _frameCounter >= _captureFrame && !string.IsNullOrEmpty(_shotPath))
        {
            SaveShotAndQuit();
        }
    }

    private void SaveShotAndQuit()
    {
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(_shotPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            var img = GetViewport().GetTexture().GetImage();
            Error err = img.SavePng(_shotPath);
            GD.Print($"[CityVisionPreview] shot frame={_frameCounter} err={err} path={_shotPath} size={img.GetWidth()}x{img.GetHeight()} " +
                     $"s={_physics.Proj.S:0.0} speed={_physics.SpeedKph:0.0} view={_view} mood={_mood}");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CityVisionPreview] shot failed: {ex.Message}");
        }
        GetTree().Quit(0);
    }

    public override void _ExitTree()
    {
        VehicleVisual.ClearGlbCache();
        RuntimeAssets.Clear();
    }

    /* ------------------------------------------------------------------ */
    /* 预览界面                                                             */
    /* ------------------------------------------------------------------ */

    private static StyleBoxFlat Glass(Color bg, Color border, int radius = 14)
    {
        return new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
            ShadowColor = new Color(0f, 0f, 0f, 0.34f),
            ShadowSize = 14,
            ShadowOffset = new Vector2(0f, 5f),
        };
    }

    private Label AddLabel(Node parent, string text, int size, Color color, Vector2 pos, Vector2 box,
        bool display = false, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var lbl = new Label
        {
            Text = text,
            Position = pos,
            Size = box,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Top,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        lbl.AddThemeFontOverride("font", display ? _fontDisplay : _fontSans);
        lbl.AddThemeFontSizeOverride("font_size", size);
        lbl.AddThemeColorOverride("font_color", color);
        lbl.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.38f));
        lbl.AddThemeConstantOverride("shadow_offset_x", 0);
        lbl.AddThemeConstantOverride("shadow_offset_y", 2);
        parent.AddChild(lbl);
        return lbl;
    }

    private void BuildUi()
    {
        _uiLayer = new CanvasLayer { Layer = 40, Name = "VisionUI" };
        AddChild(_uiLayer);
        _uiRoot = new Control { Name = "Root", MouseFilter = Control.MouseFilterEnum.Ignore };
        _uiRoot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiLayer.AddChild(_uiRoot);

        // 顶部标题卡。
        _titlePanel = new Panel { Name = "TitleCard", Position = new Vector2(28f, 26f), Size = new Vector2(520f, 104f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _titlePanel.AddThemeStyleboxOverride("panel", Glass(new Color(0.055f, 0.066f, 0.078f, 0.86f), new Color(1f, 0.88f, 0.72f, 0.18f), 16));
        _uiRoot.AddChild(_titlePanel);
        var titleBar = new ColorRect { Color = new Color("#e48a50"), Position = new Vector2(0f, 18f), Size = new Vector2(4f, 68f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _titlePanel.AddChild(titleBar);
        _lblTitle = AddLabel(_titlePanel, "云湾都会", 34, new Color("#fff8ec"), new Vector2(22f, 10f), new Vector2(200f, 44f), true);
        _lblSubTitle = AddLabel(_titlePanel, "CLOUD BAY  /  CITY VISION PREVIEW", 13, new Color("#f0b07f"), new Vector2(142f, 31f), new Vector2(350f, 22f));
        AddLabel(_titlePanel, "按手绘新图重构的 18.6 km 日光都会环线", 15, new Color(0.91f, 0.94f, 0.96f, 0.80f), new Vector2(23f, 62f), new Vector2(460f, 24f));

        // 顶部提示徽标。
        _badgePanel = new Panel { Position = new Vector2(626f, 26f), Size = new Vector2(348f, 38f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _badgePanel.AddThemeStyleboxOverride("panel", Glass(new Color(0.12f, 0.09f, 0.07f, 0.82f), new Color(0.93f, 0.59f, 0.34f, 0.48f), 19));
        _uiRoot.AddChild(_badgePanel);
        _lblBadge = AddLabel(_badgePanel, "方案预览  ·  尚未替换正式霓虹都会", 14, new Color("#ffd7b6"), new Vector2(0f, 7f), new Vector2(348f, 24f), false, HorizontalAlignment.Center);

        // 右上路线图。
        _map = new VisionMapControl
        {
            Position = new Vector2(1230f, 24f),
            Size = new Vector2(342f, 222f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _map.SetFont(_fontSans);
        _map.Configure(_route, Districts);
        _uiRoot.AddChild(_map);

        // 左下区域介绍。
        _districtPanel = new Panel { Position = new Vector2(28f, 746f), Size = new Vector2(640f, 128f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _districtPanel.AddThemeStyleboxOverride("panel", Glass(new Color(0.055f, 0.066f, 0.078f, 0.87f), new Color(1f, 1f, 1f, 0.14f), 16));
        _uiRoot.AddChild(_districtPanel);
        _districtAccent = new ColorRect { Color = Districts[0].Accent, Position = new Vector2(0f, 16f), Size = new Vector2(4f, 94f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _districtPanel.AddChild(_districtAccent);
        _lblDistrictIndex = AddLabel(_districtPanel, "01 / 07", 13, new Color("#efb079"), new Vector2(22f, 12f), new Vector2(120f, 22f));
        _lblDistrictName = AddLabel(_districtPanel, "梧桐里", 31, Colors.White, new Vector2(22f, 31f), new Vector2(260f, 42f), true);
        _lblDistrictEn = AddLabel(_districtPanel, "WUTONG OLD TOWN", 15, new Color(0.98f, 0.85f, 0.72f, 0.86f), new Vector2(220f, 46f), new Vector2(350f, 22f));
        _lblDistrictCaption = AddLabel(_districtPanel, "坡顶老宅、骑楼店招与林荫十字街", 14, new Color(0.86f, 0.90f, 0.94f, 0.78f), new Vector2(22f, 76f), new Vector2(560f, 22f));
        var progBg = new ColorRect { Color = new Color(1f, 1f, 1f, 0.13f), Position = new Vector2(22f, 108f), Size = new Vector2(540f, 4f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _districtPanel.AddChild(progBg);
        _progressFill = new ColorRect { Color = new Color("#e48a50"), Position = new Vector2(22f, 108f), Size = new Vector2(0f, 4f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _districtPanel.AddChild(_progressFill);
        _lblProgress = AddLabel(_districtPanel, "00.0%", 15, new Color("#fff0de"), new Vector2(568f, 96f), new Vector2(58f, 22f), false, HorizontalAlignment.Right);

        // 右下状态卡。
        _speedPanel = new Panel { Position = new Vector2(1304f, 754f), Size = new Vector2(268f, 120f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _speedPanel.AddThemeStyleboxOverride("panel", Glass(new Color(0.055f, 0.066f, 0.078f, 0.87f), new Color(1f, 1f, 1f, 0.14f), 16));
        _uiRoot.AddChild(_speedPanel);
        _lblSpeed = AddLabel(_speedPanel, "000", 48, Colors.White, new Vector2(18f, 15f), new Vector2(126f, 60f), false);
        _lblSpeed.AddThemeFontOverride("font", _fontNumeric);
        _lblSpeedUnit = AddLabel(_speedPanel, "KM/H", 13, new Color(0.82f, 0.87f, 0.92f, 0.64f), new Vector2(22f, 78f), new Vector2(80f, 20f));
        _lblAuto = AddLabel(_speedPanel, "AUTO PILOT", 12, new Color("#8fd6cf"), new Vector2(144f, 22f), new Vector2(112f, 18f), false, HorizontalAlignment.Right);
        _lblMood = AddLabel(_speedPanel, "17:50 · 黄金时刻", 14, new Color("#ffddb9"), new Vector2(124f, 47f), new Vector2(132f, 20f), false, HorizontalAlignment.Right);
        _lblView = AddLabel(_speedPanel, "追车视角", 13, new Color(0.82f, 0.87f, 0.92f, 0.72f), new Vector2(132f, 74f), new Vector2(124f, 20f), false, HorizontalAlignment.Right);

        _lblFooter = AddLabel(_uiRoot, "WASD 驾驶  ·  P 自动巡航  ·  V 切换机位  ·  T 切换时段  ·  R 复位  ·  Esc 退出",
            13, new Color(0.91f, 0.93f, 0.95f, 0.68f), new Vector2(694f, 862f), new Vector2(590f, 24f), false, HorizontalAlignment.Center);
        _lblFooter.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.72f));
    }

    private void UpdateUi(bool force)
    {
        if (_physics == null || _uiRoot == null) return;
        if (!force && (_uiFrame++ & 1) == 1) return;
        float s = _physics.Proj.S;
        float t = Mathf.Clamp(s / _route.Length, 0f, 1f);
        int di = DistrictIndexAt(t);
        VisionDistrict d = Districts[di];
        _lblSpeed.Text = $"{Mathf.RoundToInt(_physics.SpeedKph):000}";
        _lblAuto.Text = _autoDrive ? "AUTO PILOT" : "MANUAL";
        _lblAuto.AddThemeColorOverride("font_color", _autoDrive ? new Color("#8fd6cf") : new Color("#ffd29d"));
        _lblMood.Text = MoodLabel(_mood);
        _lblView.Text = ViewLabel(_view);
        _progressFill.Size = new Vector2(540f * t, 4f);
        _progressFill.Color = d.Accent;
        _lblProgress.Text = $"{t * 100f:00.0}%";
        _map.SetProgress(s, d.Accent);
        if (di != _lastDistrict)
        {
            _lastDistrict = di;
            _lblDistrictIndex.Text = $"{d.Index} / {Districts.Length:00}";
            _lblDistrictIndex.AddThemeColorOverride("font_color", d.Accent.Lightened(0.18f));
            _lblDistrictName.Text = d.Name;
            _lblDistrictEn.Text = d.En;
            _lblDistrictCaption.Text = d.Caption;
            _districtAccent.Color = d.Accent;
        }
        if (_hintTimer > 0f && _lblFooter != null)
        {
            _lblFooter.Text = _hintText;
            _lblFooter.AddThemeColorOverride("font_color", new Color("#ffe0c4"));
        }
        else if (_lblFooter != null)
        {
            _lblFooter.Text = "WASD 驾驶  ·  P 自动巡航  ·  V 切换机位  ·  T 切换时段  ·  R 复位  ·  Esc 退出";
            _lblFooter.AddThemeColorOverride("font_color", new Color(0.91f, 0.93f, 0.95f, 0.68f));
        }
    }

    private const string PavingShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

varying vec3 v_base;
float pav_hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}
void vertex() { v_base = COLOR.rgb; }
void fragment() {
	vec2 uv = UV * 2.0;
	vec2 cell = floor(uv);
	vec2 f = fract(uv);
	vec2 edge = min(f, 1.0 - f);
	float joint = 1.0 - smoothstep(0.015, 0.045, min(edge.x, edge.y));
	float grain = pav_hash(cell * 0.73 + 4.17);
	float micro = pav_hash(floor(UV * 13.0));
	vec3 albedo = v_base * (0.91 + 0.13 * grain + 0.04 * micro) * (1.0 - joint * 0.26);
	ALBEDO = albedo;
	ROUGHNESS = 0.86 + 0.06 * micro;
	METALLIC = 0.0;
	SPECULAR = 0.38;
	EMISSION = albedo * vec3(1.0, 0.89, 0.78) * 0.025;
}
""";
}

/// <summary>右上角路线图：真实新路线、七个片区、当前车辆与进度。</summary>
public sealed partial class VisionMapControl : Control
{
    private Font? _font;
    private Vector2[] _routePts = Array.Empty<Vector2>();
    private Vector2[] _markerPts = Array.Empty<Vector2>();
    private VisionDistrict[] _districts = Array.Empty<VisionDistrict>();
    private Rect2 _mapRect;
    private float _minX, _maxX, _minZ, _maxZ, _scale;
    private float _cx, _cz;
    private Vector2 _carPoint;
    private Vector2 _carDir = Vector2.Up;
    private Color _accent = new("#e48a50");
    private float _progress;
    private StyleBoxFlat? _outerStyle;
    private StyleBoxFlat? _innerStyle;

    internal void Configure(TrackRoute route, VisionDistrict[] districts)
    {
        _districts = districts;
        _mapRect = new Rect2(22f, 58f, Size.X - 44f, Size.Y - 106f);
        _minX = float.MaxValue; _maxX = float.MinValue; _minZ = float.MaxValue; _maxZ = float.MinValue;
        foreach (RouteSample smp in route.Samples)
        {
            _minX = MathF.Min(_minX, smp.Pos.X); _maxX = MathF.Max(_maxX, smp.Pos.X);
            _minZ = MathF.Min(_minZ, smp.Pos.Z); _maxZ = MathF.Max(_maxZ, smp.Pos.Z);
        }
        _cx = (_minX + _maxX) * 0.5f;
        _cz = (_minZ + _maxZ) * 0.5f;
        _scale = MathF.Min(_mapRect.Size.X / MathF.Max(1f, _maxX - _minX), _mapRect.Size.Y / MathF.Max(1f, _maxZ - _minZ)) * 0.92f;
        int stride = Math.Max(1, route.Samples.Length / 190);
        var pts = new List<Vector2>();
        for (int i = 0; i < route.Samples.Length; i += stride) pts.Add(MapWorld(route.Samples[i].Pos));
        if (pts.Count > 0) pts.Add(pts[0]);
        _routePts = pts.ToArray();
        var marks = new List<Vector2>();
        foreach (VisionDistrict d in districts) marks.Add(MapWorld(route.SamplePosition(d.From * route.Length)));
        _markerPts = marks.ToArray();
    }

    public void SetProgress(float s, Color accent)
    {
        if (_routePts.Length == 0) return;
        // 进度点直接按已缓存的线路采样比例插值即可，保持轻量绘制。
        float t = Mathf.PosMod(s, 1f);
        float f = Mathf.Clamp(t, 0f, 1f) * (_routePts.Length - 1);
        int i0 = Mathf.Clamp((int)f, 0, _routePts.Length - 2);
        float frac = f - i0;
        _carPoint = _routePts[i0].Lerp(_routePts[i0 + 1], frac);
        _carDir = (_routePts[i0 + 1] - _routePts[i0]).Normalized();
        _accent = accent;
        _progress = Mathf.Clamp(t, 0f, 1f);
        QueueRedraw();
    }

    internal void SetFont(Font font) => _font = font;

    private Vector2 MapWorld(Vector3 p)
    {
        return new Vector2(
            _mapRect.Position.X + _mapRect.Size.X * 0.5f + (p.X - _cx) * _scale,
            _mapRect.Position.Y + _mapRect.Size.Y * 0.5f + (p.Z - _cz) * _scale);
    }

    private static Color Alpha(Color c, float a) => new(c.R, c.G, c.B, a);

    public override void _Draw()
    {
        if (_font == null) return;
        _outerStyle ??= new StyleBoxFlat
        {
            BgColor = new Color(0.055f, 0.066f, 0.078f, 0.88f),
            BorderColor = new Color(1f, 1f, 1f, 0.15f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16, CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
            ShadowColor = new Color(0f, 0f, 0f, 0.35f), ShadowSize = 14, ShadowOffset = new Vector2(0f, 5f),
        };
        _innerStyle ??= new StyleBoxFlat
        {
            BgColor = new Color(0.10f, 0.115f, 0.125f, 0.62f),
            BorderColor = new Color(1f, 0.9f, 0.8f, 0.08f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        };
        DrawStyleBox(_outerStyle, new Rect2(Vector2.Zero, Size));
        DrawRect(new Rect2(0f, 16f, 3f, 16f), _accent);
        DrawString(_font, new Vector2(16f, 25f), "CITY VISION / ROUTE", HorizontalAlignment.Left, 210f, 11, new Color("#f0b07f"));
        DrawString(_font, new Vector2(210f, 25f), "手绘新图 · 18.6 km", HorizontalAlignment.Right, Size.X - 226f, 11, new Color(0.9f, 0.93f, 0.96f, 0.72f));
        DrawStyleBox(_innerStyle, new Rect2(10f, 36f, Size.X - 20f, Size.Y - 72f));
        for (int i = 1; i < 5; i++)
        {
            float gx = _mapRect.Position.X + _mapRect.Size.X * i / 5f;
            DrawLine(new Vector2(gx, _mapRect.Position.Y + 2f), new Vector2(gx, _mapRect.End.Y - 2f), new Color(1f, 0.9f, 0.8f, 0.055f), 1f);
        }
        for (int i = 1; i < 3; i++)
        {
            float gy = _mapRect.Position.Y + _mapRect.Size.Y * i / 3f;
            DrawLine(new Vector2(_mapRect.Position.X + 2f, gy), new Vector2(_mapRect.End.X - 2f, gy), new Color(1f, 0.9f, 0.8f, 0.055f), 1f);
        }

        if (_routePts.Length > 1)
        {
            DrawPolyline(_routePts, new Color(0f, 0f, 0f, 0.46f), 8.5f, true);
            DrawPolyline(_routePts, new Color(0.12f, 0.15f, 0.18f, 0.98f), 5.4f, true);
            DrawPolyline(_routePts, new Color(0.96f, 0.92f, 0.85f, 0.88f), 2.3f, true);
        }
        for (int i = 0; i < _markerPts.Length; i++)
        {
            Vector2 p = _markerPts[i];
            Color c = _districts[i].Accent;
            DrawCircle(p, 6.2f, new Color(0.055f, 0.066f, 0.078f, 0.98f));
            DrawArc(p, 6.2f, 0f, MathF.Tau, 20, Alpha(c, 0.95f), 2.0f, true);
            DrawString(_font, p + new Vector2(-3.1f, 3.7f), _districts[i].Index, HorizontalAlignment.Left, -1f, 9, new Color("#fff6e8"));
        }

        DrawCircle(_carPoint, 12f, Alpha(_accent, 0.13f));
        DrawCircle(_carPoint, 7f, Alpha(_accent, 0.27f));
        Vector2 side = new(-_carDir.Y, _carDir.X);
        DrawColoredPolygon(new[] { _carPoint + _carDir * 8f, _carPoint - _carDir * 4.8f + side * 4.1f, _carPoint - _carDir * 4.8f - side * 4.1f }, _accent);
        DrawCircle(_carPoint, 2.1f, Colors.White);

        DrawString(_font, new Vector2(16f, Size.Y - 27f), "WUTONG  →  SKYLINE  →  HARBOUR  →  CANYON", HorizontalAlignment.Left, 200f, 9, new Color(0.86f, 0.89f, 0.92f, 0.56f));
        DrawString(_font, new Vector2(Size.X - 82f, Size.Y - 27f), $"{_progress * 100f:00.0}%", HorizontalAlignment.Right, 66f, 10, new Color("#fff0de"));
        var bar = new Rect2(16f, Size.Y - 20f, Size.X - 32f, 4f);
        DrawRect(bar, new Color(1f, 1f, 1f, 0.12f));
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * _progress, bar.Size.Y)), _accent);
    }
}
