using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// Godot 原生 3D 赛道：程序化超长路线 + 合批道路/地形/植被/岩层/都会天际线 + 大气与无尽模式实时主题过渡。
/// 所有真实资产（Poly Haven 扫描岩石/植物/街道件、Rocketbox 人物）均运行期由 glTF 读取。
/// </summary>
public sealed partial class RaceWorld : Node3D
{
    public TrackDef Def { get; }
    public TrackRoute Route { get; }
    public List<CheckpointGate> Gates { get; private set; } = new();
    public List<TunnelInfo> Tunnels { get; private set; } = new();
    public List<RouteJumpRamp> JumpRamps { get; private set; } = new();
    public List<RouteSpeedPad> SpeedPads { get; private set; } = new();
    private Node3D? _speedPadsRoot;
    public List<Node3D> Roadside { get; private set; } = new();
    public ThemeStyle CurrentStyle { get; private set; }

    private WorldEnvironment _worldEnv = null!;
    private Godot.Environment _env = null!;
    private SkyAtmosphere _skyAtmosphere = null!;
    internal ShaderMaterial? PavementMaterial { get; set; }
    internal ShaderMaterial? GrassMaterial { get; set; }
    internal ShaderMaterial? LakeMaterial { get; set; }
    private WeatherFx _weatherFx = null!;
    private DirectionalLight3D _sun = null!;
    private ShaderMaterial _roadMat = null!;
    private ShaderMaterial _markingMat = null!;
    private ShaderMaterial _detailMat = null!;
    private ShaderMaterial _terrainMat = null!;
    private ShaderMaterial _groundMat = null!;
    private CityVisionPreview? _cityVision;
    private SceneStreamingDirector? _streamingDirector;
    private SceneClosureReport? _closureReport;
    private float _lastAtmoS = -9999f;
    private ulong _lastStyleApplyMs;
    private string _lastWeatherLog = "";
    private readonly System.Random _rng;
    private readonly Dictionary<TrackTheme, WeatherPreset> _weatherByTheme = new();
    private static readonly Dictionary<string, ImageTexture?> GroundTextureCache = new();
    private const float Tau = MathF.PI * 2f;

    public RaceWorld(TrackDef def, bool staged = false)
    {
        Def = def;
        Route = new TrackRoute(def);
        Name = "RaceWorld_" + def.Id;
        _rng = new System.Random(def.Seed ^ 0x51A7);
        CurrentStyle = def.Id == "hongkong" ? StyleAt(0) : def.IsEndless ? ZoneStyle(0) : GameData.Style(def.Theme);
        foreach (TrackTheme theme in Enum.GetValues<TrackTheme>())
            _weatherByTheme[theme] = WeatherSystem.Pick(theme, def.Seed + (int)theme * 29);
        if (def.Id == "hongkong") _weatherByTheme[TrackTheme.City] = HongKongCircuit.Weather(0);
        if (!staged)
            foreach (string stage in BuildStages()) { }
    }

    internal IEnumerable<string> BuildStages(float startM = 8f)
    {
        DemMountainKit.ResetPlacementStats();
        BuildAtmosphere();
        if (Def.Layout == "hongkong")
        {
            yield return "铺设香港街道";
            foreach (string stage in BuildRoadAndTerrainStages()) yield return stage;
            foreach (string stage in HongKongWorkshop.BuildDistrict(this, startM)) yield return stage;
        }
        else if (Def.Layout is "geneva" or "zurich" or "lausanne")
        {
            BuildGroundPlane();
            foreach (string stage in BuildRoadAndTerrainStages()) yield return stage;
            foreach (string stage in GenevaCircuit.BuildDistrict(this, startM)) yield return stage;
        }
        else if (UsesCityVisionCity)
        {
            // 云湾都会：只复用城市主题的建筑/树/街具与独立地面；正式的柏油路、标线、
            // 路肩、路侧地形与天气走 RaceWorld 管线，远景高楼由 CityVision 自建，
            // 不再叠加旧的 SkylineRing 重复层。
            foreach (string stage in BuildRoadAndTerrainStages()) yield return stage;
            yield return "铺设城市道路";
            _cityVision = CityVisionPreview.CreateRaceCity(this, Def, Route, CurrentStyle);
            foreach (string stage in _cityVision.BuildCityStages()) yield return stage;
            yield return "构建沿线景观";
            _cityVision.ApplyRaceStyle(CurrentStyle, _weatherByTheme.TryGetValue(CurrentStyle.Theme, out var cityWeather) ? cityWeather : null);
            foreach (string stage in BuildMidgroundStages()) yield return stage;
        }
        else
        {
            BuildGroundPlane();
            foreach (string stage in BuildRoadAndTerrainStages()) yield return stage;
            yield return "构建远山轮廓";
            BuildBackdrop();
            yield return "构建隧道";
            BuildTunnels();
            foreach (string stage in BuildScenery()) yield return stage;
            yield return "构建中景";
            foreach (string stage in BuildMidgroundStages()) yield return stage;
            yield return "构建远景";
            foreach (string stage in BuildFarShellStages()) yield return stage;
            yield return "路侧草带";
            VergeGrass.Build(this, TerrainRiseAt);
            yield return "生态地被";
            BiomeGeometry.Build(this, TerrainRiseAt);
        }
        yield return "布置赛道设施";
        BuildGates();
        BuildRoadsideDressing();
        if (Def.Layout is "geneva" or "zurich" or "lausanne") GenevaStreet.Build(this);
        else if (!Def.IsWorld) BuildJumpRamps();
        RebuildSpeedPads();
        string tourDir = OS.GetEnvironment("APEX_CITY_TOUR_DIR");
        if (!string.IsNullOrEmpty(tourDir) && Def.Layout == "city-vision")
            AddChild(new CityLapTour { Name = "CityLapTour", Route = Route, OutDir = tourDir });
        string trackTourDir = OS.GetEnvironment("APEX_TRACK_TOUR_DIR");
        if (!string.IsNullOrEmpty(trackTourDir))
            AddChild(new TrackInspectionTour { Name = "TrackInspectionTour", Route = Route, OutDir = trackTourDir, Prefix = Def.Id });
        _streamingDirector = new SceneStreamingDirector(Route);
        AddChild(_streamingDirector);
        ApplyDebugVisibility(this);
    }

    public string StreamingSummary => _streamingDirector?.Summary ?? "not-ready";
    public string SceneClosureSummary => _closureReport?.Summary ?? "not-run";
    public SceneClosureReport? LatestSceneClosure => _closureReport;

    public SceneClosureReport RunSceneClosureAudit()
    {
        _closureReport = SceneClosureAudit.Run(this, Route);
        return _closureReport;
    }

    public override void _Ready()
    {
        _streamingDirector?.RefreshNow();
        if (OS.GetEnvironment("HORIZONS_AUDIT") == "1")
            RunSceneClosureAudit();
    }

    private static void ApplyDebugVisibility(Node root)
    {
        string hide = OS.GetEnvironment("APEX_HIDE");
        string only = OS.GetEnvironment("APEX_ONLY");
        if (string.IsNullOrEmpty(hide) && string.IsNullOrEmpty(only)) return;
        string[] hideNames = hide.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] onlyNames = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        void Walk(Node node, bool inheritedHide, bool inheritedKeep)
        {
            string nodeName = node.Name.ToString();
            bool matchHide = inheritedHide;
            bool keep = inheritedKeep || onlyNames.Length == 0;
            foreach (string name in hideNames)
                if (nodeName.Contains(name, StringComparison.OrdinalIgnoreCase)) matchHide = true;
            if (!keep)
            {
                foreach (string name in onlyNames)
                    if (nodeName.Contains(name, StringComparison.OrdinalIgnoreCase)) keep = true;
            }
            if (node is GeometryInstance3D geo && node != root && (matchHide || !keep)) geo.Visible = false;
            foreach (Node child in node.GetChildren()) Walk(child, matchHide, keep);
        }
        Walk(root, false, onlyNames.Length == 0);
        GD.Print($"[DebugVisibility] hide={hide} only={only}");
    }

    private bool UsesCityVisionCity =>
        Def.Layout == "city-vision" || (Def.Layout == "workshop" && Def.Theme == TrackTheme.City);

    public void BuildCrowd()
    {
        if (Def.Id == "hongkong") return;
        var infos = new List<CheckpointGateInfo>(Gates.Count);
        foreach (CheckpointGate gate in Gates) infos.Add(gate.Info);
        CrowdSystem.BuildForGates(this, Route, CurrentStyle, infos, StyleAt);
    }

    internal ShaderMaterial? HarbourWalls;
    internal Node3D? HarbourLighting;
    private sealed record HarbourLamp(OmniLight3D Light, Vector3 Position, float Reach)
    {
        public bool Active;
    }
    private readonly List<HarbourLamp> _lamps = new();
    private readonly bool _harbourDay = HarbourTime.Instance.Day;

    private Vector3? _lastLampEye;

    internal void AddHarbourLamp(OmniLight3D light)
    {
        light.Visible = false;
        HarbourLighting!.AddChild(light);
        _lamps.Add(new HarbourLamp(light, light.Position,
            light.DistanceFadeBegin + light.DistanceFadeLength));
    }

    public override void _Process(double delta)
    {
        if (_lamps.Count == 0 || GetViewport().GetCamera3D() is not Camera3D camera) return;
        Vector3 eye = HarbourLighting!.ToLocal(camera.GlobalPosition);
        if (_lastLampEye is Vector3 previous && previous.DistanceSquaredTo(eye) < 64f) return;
        _lastLampEye = eye;

        foreach (var lamp in _lamps)
        {
            // Switch outside the native fade band, with room for camera motion and turns.
            float reach = lamp.Reach + (lamp.Active ? 32f : 16f);
            bool active = eye.DistanceSquaredTo(lamp.Position) <= reach * reach;
            if (active != lamp.Active)
            {
                lamp.Light.Visible = active;
                lamp.Active = active;
            }

        }
    }

    public void SetWeatherVariant(int index)
    {
        if (index < 0) return;
        foreach (TrackTheme theme in Enum.GetValues<TrackTheme>())
            _weatherByTheme[theme] = WeatherSystem.PresetAt(theme, index);
        if (Def.Id == "hongkong") _weatherByTheme[TrackTheme.City] = HongKongCircuit.Weather(index);
        _lastAtmoS = -9999f;
        ApplyStyle(CurrentStyle);
    }

    public void UpdateAtmosphere(float s)
    {
        if (Mathf.Abs(s - _lastAtmoS) < 2.5f) return;
        _lastAtmoS = s;
        if (Def.IsEndless) UpdateRangePalette(s);
        if (Def.Layout is not ("hongkong" or "zurich"))
        {
            ThemeStyle target = StyleAt(s);
            if (ThemeFeelsDifferent(CurrentStyle, target))
            {
                ulong now = Time.GetTicksMsec();
                if (target.Theme != CurrentStyle.Theme || now - _lastStyleApplyMs >= 120)
                {
                    _lastStyleApplyMs = now;
                    ApplyStyle(target);
                }
            }
        }
        if (Def.Layout == "hongkong") _weatherFx.Visible = !IsInsideTunnel(s);
    }

    private static bool ThemeFeelsDifferent(ThemeStyle a, ThemeStyle b)
    {
        const float colorEpsilon = 0.012f;
        return a.Theme != b.Theme || a.Night != b.Night || a.Wet != b.Wet || a.Snow != b.Snow
            || ColorDiff(a.SkyTop, b.SkyTop, colorEpsilon)
            || ColorDiff(a.SkyHorizon, b.SkyHorizon, colorEpsilon)
            || ColorDiff(a.SkyGround, b.SkyGround, colorEpsilon)
            || ColorDiff(a.FogColor, b.FogColor, colorEpsilon)
            || ColorDiff(a.SunColor, b.SunColor, colorEpsilon)
            || ColorDiff(a.AmbientColor, b.AmbientColor, colorEpsilon)
            || ColorDiff(a.GroundNear, b.GroundNear, colorEpsilon)
            || ColorDiff(a.GroundFar, b.GroundFar, colorEpsilon)
            || ColorDiff(a.RoadColor, b.RoadColor, colorEpsilon)
            || ColorDiff(a.RoadEdge, b.RoadEdge, colorEpsilon)
            || ColorDiff(a.AccentA, b.AccentA, colorEpsilon)
            || ColorDiff(a.AccentB, b.AccentB, colorEpsilon)
            || ColorDiff(a.BuildingBody, b.BuildingBody, colorEpsilon)
            || ColorDiff(a.WindowWarm, b.WindowWarm, colorEpsilon)
            || ColorDiff(a.WindowCool, b.WindowCool, colorEpsilon)
            || Mathf.Abs(a.SunEnergy - b.SunEnergy) > 0.025f
            || Mathf.Abs(a.AmbientEnergy - b.AmbientEnergy) > 0.02f
            || Mathf.Abs(a.Exposure - b.Exposure) > 0.012f
            || Mathf.Abs(a.GlowIntensity - b.GlowIntensity) > 0.02f
            || Mathf.Abs(a.FogDensity - b.FogDensity) > 0.00002f
            || Mathf.Abs(a.Roughness - b.Roughness) > 0.025f
            || Mathf.Abs(a.SunPitchDeg - b.SunPitchDeg) > 0.5f
            || Mathf.Abs(a.SunYawDeg - b.SunYawDeg) > 0.5f;
    }

    private static bool ColorDiff(Color a, Color b, float epsilon)
        => Mathf.Abs(a.R - b.R) > epsilon || Mathf.Abs(a.G - b.G) > epsilon
           || Mathf.Abs(a.B - b.B) > epsilon;

    public ThemeStyle StyleAt(float s)
    {
        if (Def.Id=="hongkong")
        {
            var style=GameData.Style(TrackTheme.City);
            if (_harbourDay) return style;
            style.Roughness=.56f;
            style.Night=true; style.SkyTop=new("#07112b"); style.SkyHorizon=new("#233452");
            style.SkyGround=new("#0b1925"); style.AmbientColor=new("#7787ac"); style.AmbientEnergy=.39f;
            style.SunColor=new("#abcaff"); style.SunEnergy=.15f; style.FogColor=new("#243453");
            style.GlowIntensity=.74f; style.Exposure=1.05f;
            return style;
        }
        if (!Def.IsEndless) return GameData.Style(Def.Theme);
        for (int k = 1; k < Route.ZoneThemes.Length; k++)
        {
            float b = Route.ZoneStart(k);
            float halfW = Mathf.Min(260f, Mathf.Min(Route.ZoneEnd(k - 1) - Route.ZoneStart(k - 1), Route.ZoneEnd(k) - Route.ZoneStart(k)) * 0.12f);
            if (s >= b - halfW && s <= b + halfW)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((s - (b - halfW)) / (2f * halfW), 0f, 1f));
                return BlendStyles(ZoneStyle(k - 1), ZoneStyle(k), t);
            }
        }
        return ZoneStyle(Route.ZoneAt(s));
    }

    private ThemeStyle ZoneStyle(int zone)
    {
        zone = Mathf.Clamp(zone, 0, Route.ZoneThemes.Length - 1);
        TrackTheme theme = Route.ZoneThemes[zone];
        if (theme == TrackTheme.City)
            return CloudBayDistricts.StyleFor(CityDistrictIndexForZone(zone));
        if (theme == TrackTheme.Endless)
            theme = TrackTheme.Redwood;
        return GameData.Style(theme);
    }

    private int CityDistrictIndexForZone(int zone)
    {
        if (!Def.IsEndless) return 0;
        int cityOrdinal = 0;
        int limit = Mathf.Clamp(zone, 0, Route.ZoneThemes.Length - 1);
        for (int i = 0; i < limit; i++)
        {
            if (Route.ZoneThemes[i] == TrackTheme.City) cityOrdinal++;
        }
        // 老城（0）→ 港城（2）→ 云脊商务终章（1）
        return cityOrdinal switch
        {
            0 => 0,
            1 => 2,
            _ => 1,
        };
    }

    private static ThemeStyle BlendStyles(ThemeStyle a, ThemeStyle b, float t)
    {
        return new ThemeStyle
        {
            Theme = t < 0.5f ? a.Theme : b.Theme,
            Night = t < 0.5f ? a.Night : b.Night,
            Wet = t < 0.5f ? a.Wet : b.Wet,
            Snow = t < 0.5f ? a.Snow : b.Snow,
            SkyTop = a.SkyTop.Lerp(b.SkyTop, t),
            SkyHorizon = a.SkyHorizon.Lerp(b.SkyHorizon, t),
            SkyGround = a.SkyGround.Lerp(b.SkyGround, t),
            FogColor = a.FogColor.Lerp(b.FogColor, t),
            SunColor = a.SunColor.Lerp(b.SunColor, t),
            AmbientColor = a.AmbientColor.Lerp(b.AmbientColor, t),
            SunEnergy = Mathf.Lerp(a.SunEnergy, b.SunEnergy, t),
            AmbientEnergy = Mathf.Lerp(a.AmbientEnergy, b.AmbientEnergy, t),
            Exposure = Mathf.Lerp(a.Exposure, b.Exposure, t),
            GlowIntensity = Mathf.Lerp(a.GlowIntensity, b.GlowIntensity, t),
            FogDensity = Mathf.Lerp(a.FogDensity, b.FogDensity, t),
            Roughness = Mathf.Lerp(a.Roughness, b.Roughness, t),
            TerrainDetail = Mathf.Lerp(a.TerrainDetail, b.TerrainDetail, t),
            SunPitchDeg = Mathf.Lerp(a.SunPitchDeg, b.SunPitchDeg, t),
            SunYawDeg = Mathf.LerpAngle(a.SunYawDeg, b.SunYawDeg, t),
            GroundNear = a.GroundNear.Lerp(b.GroundNear, t),
            GroundFar = a.GroundFar.Lerp(b.GroundFar, t),
            RockColor = a.RockColor.Lerp(b.RockColor, t),
            FoliageColor = a.FoliageColor.Lerp(b.FoliageColor, t),
            FoliageAccent = a.FoliageAccent.Lerp(b.FoliageAccent, t),
            RoadColor = a.RoadColor.Lerp(b.RoadColor, t),
            RoadEdge = a.RoadEdge.Lerp(b.RoadEdge, t),
            AccentA = a.AccentA.Lerp(b.AccentA, t),
            AccentB = a.AccentB.Lerp(b.AccentB, t),
            BuildingBody = a.BuildingBody.Lerp(b.BuildingBody, t),
            WindowWarm = a.WindowWarm.Lerp(b.WindowWarm, t),
            WindowCool = a.WindowCool.Lerp(b.WindowCool, t),
            MountainColor = a.MountainColor.Lerp(b.MountainColor, t),
            MountainSnow = a.MountainSnow.Lerp(b.MountainSnow, t),
        };
    }

    private void BuildAtmosphere()
    {
        _skyAtmosphere = new SkyAtmosphere(harbourNight: Def.Id == "hongkong" && !_harbourDay);
        _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = _skyAtmosphere.Sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = CurrentStyle.AmbientColor,
            AmbientLightEnergy = CurrentStyle.AmbientEnergy,
            AmbientLightSkyContribution = 0.32f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = CurrentStyle.Exposure,
            TonemapAgxWhite = 6.0f,
            TonemapAgxContrast = 1.18f,
            GlowEnabled = true,
            GlowIntensity = CurrentStyle.GlowIntensity,
            GlowNormalized = true,
            GlowBloom = 0.0f,
            GlowStrength = 0.86f,
            GlowHdrThreshold = 1.18f,
            GlowHdrScale = 0.42f,
            GlowHdrLuminanceCap = 8.0f,
            SsaoEnabled = true,
            SsaoIntensity = 1.9f,
            SsrEnabled = true,
            SsrMaxSteps = 160,
            SsrFadeIn = 0.06f,
            SsrFadeOut = 7.0f,
            SsrDepthTolerance = 0.12f,
            FogEnabled = true,
            FogLightColor = CurrentStyle.FogColor,
            FogDensity = CurrentStyle.FogDensity * 1.25f,
            FogSunScatter = 0.34f,
            FogAerialPerspective = 0.24f,
            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.00035f,
            VolumetricFogAlbedo = new Color(0.88f, 0.91f, 0.96f),
            VolumetricFogEmission = CurrentStyle.FogColor.Darkened(0.35f),
            VolumetricFogEmissionEnergy = 0.16f,
            VolumetricFogAnisotropy = 0.46f,
            VolumetricFogLength = 190f,
            VolumetricFogDetailSpread = 1.45f,
            VolumetricFogAmbientInject = 0.55f,
            VolumetricFogSkyAffect = 0.0f,
            VolumetricFogTemporalReprojectionEnabled = true,
            VolumetricFogTemporalReprojectionAmount = 0.72f,
        };
        RenderQuality.ApplyEnvironment(_env);
        if (Def.Id == "hongkong") _env.GlowEnabled = !_harbourDay && RenderQuality.Mode != RenderQualityMode.MultiplayerLite;
        if (Def.Id == "zurich")
        {
            _env.SsrEnabled = false;
            _env.SsaoEnabled = false;
        }
        _env.SetGlowLevel(0, 0.0f);
        _env.SetGlowLevel(1, 0.12f);
        _env.SetGlowLevel(2, 0.28f);
        _env.SetGlowLevel(3, 0.27f);
        _env.SetGlowLevel(4, 0.20f);
        _env.SetGlowLevel(5, 0.10f);
        _env.SetGlowLevel(6, 0.03f);
        _skyAtmosphere.AttachToEnvironment(_env, CurrentStyle);
        _worldEnv = new WorldEnvironment { Name = "Atmosphere", Environment = _env };
        AddChild(_worldEnv);
        var weatherFx = new WeatherFx { Name = "WeatherFx" };
        _weatherFx = weatherFx;
        AddChild(weatherFx);
        _sun = new DirectionalLight3D
        {
            Name = "KeySun",
            ShadowEnabled = Def.Id != "hongkong" || _harbourDay,
            DirectionalShadowMaxDistance = Def.Id == "zurich" ? 72f : RenderQuality.OutdoorShadowDistance,
            DirectionalShadowFadeStart = 0.82f,
            LightVolumetricFogEnergy = 1.0f,
        };
        AddChild(_sun);
        ApplyStyle(CurrentStyle);
    }

    private ShaderMaterial? _endlessRange;
    private Vector3 _lastRangeWeights = Vector3.Zero;

    private void UpdateRangePalette(float station)
    {
        if (_endlessRange == null) return;
        static Vector3 Palette(TrackTheme theme) => theme switch
        {
            TrackTheme.Alpine => Vector3.Right,
            TrackTheme.Dune => Vector3.Back,
            _ => Vector3.Up
        };
        var zoneWeights = new float[Route.ZoneThemes.Length];
        zoneWeights[0] = 1f;
        for (int k = 1; k < zoneWeights.Length; k++)
        {
            float boundary = Route.ZoneStart(k);
            float t = Mathf.SmoothStep(boundary - 250f, boundary + 250f, station);
            zoneWeights[k] = zoneWeights[k - 1] * t;
            zoneWeights[k - 1] *= 1f - t;
        }
        Vector3 weights = Vector3.Zero;
        for (int k = 0; k < zoneWeights.Length; k++)
            weights += Palette(Route.ZoneThemes[k]) * zoneWeights[k];
        if (weights.IsEqualApprox(_lastRangeWeights)) return;
        _lastRangeWeights = weights;
        _endlessRange.SetShaderParameter("range_weights",weights);
    }

    private void ApplyStyle(ThemeStyle s)
    {
        CurrentStyle = s;
        _lastStyleApplyMs = Time.GetTicksMsec();
        if (_skyAtmosphere == null) return;
        WeatherPreset? weather = _weatherByTheme.TryGetValue(s.Theme, out var preset) ? preset : null;
        _skyAtmosphere.Apply(s, s.AccentA, s.AccentB, weather);
        _weatherFx.SetWeather(s.Theme, weather, s.Night);
        LakeMaterial?.SetShaderParameter("rain", weather?.Rain ?? 0f);
        PavementMaterial?.SetShaderParameter("rain", weather?.Rain ?? 0f);
        GrassMaterial?.SetShaderParameter("rain", weather?.Rain ?? 0f);
        string weatherSig = $"{s.Theme}|{weather?.Name ?? "none"}|{s.Night}|{s.Wet}";
        if (weatherSig != _lastWeatherLog)
        {
            _lastWeatherLog = weatherSig;
            GD.Print($"[Weather] theme={s.Theme} preset={weather?.Name ?? "none"} rain={weather?.Rain ?? 0f:0.00} wet={s.Wet}");
        }
        if(Def.Id=="hongkong")_env.BackgroundEnergyMultiplier=s.Night ? .063f : 1f;
        _env.AmbientLightColor = s.AmbientColor;
        _env.AmbientLightEnergy = s.AmbientEnergy * (s.Theme == TrackTheme.Dune ? 1.38f : 1f);
        _env.TonemapExposure = s.Exposure * (weather?.ExposureScale ?? 1f) * (s.Theme == TrackTheme.Dune ? 1.30f : 1f);
        _env.GlowIntensity = s.GlowIntensity;
        _env.GlowHdrThreshold = s.Night ? 1.02f : 1.34f;
        _env.GlowStrength = s.Night ? 0.98f : 0.72f;
        _env.GlowHdrLuminanceCap = s.Night ? 6.5f : 10.0f;
        _env.SsaoIntensity = s.Night ? 2.2f : 1.8f;
        _env.FogLightColor = s.FogColor;
        _env.FogDensity = s.FogDensity * 1.15f * (weather?.FogScale ?? 1f);
        float hazeScale = 0.55f + (weather?.Haze ?? 0.20f) * 1.05f;
        float volDensity = s.Theme switch
        {
            TrackTheme.Alpine => 0.00005f,
            TrackTheme.Redwood => 0.00034f,
            TrackTheme.Dune => 0.00011f,
            TrackTheme.City => 0.00020f,
            _ => 0.00012f,
        };
        _env.VolumetricFogEnabled = false;
        _env.VolumetricFogDensity = volDensity * hazeScale;
        _env.VolumetricFogAlbedo = s.Night
            ? new Color(0.68f, 0.72f, 0.90f)
            : new Color(0.88f, 0.91f, 0.96f);
        _env.VolumetricFogEmission = s.FogColor.Darkened(s.Night ? 0.48f : 0.56f);
        _env.VolumetricFogEmissionEnergy = s.Night ? 0.10f : 0.05f;
        _env.VolumetricFogAnisotropy = s.Night ? 0.34f : 0.58f;
        _env.VolumetricFogLength = 190f;
        _env.VolumetricFogSkyAffect = 0.0f;
        _env.FogSunScatter = s.Night ? 0.05f : 0.20f;
        _env.FogAerialPerspective = s.Night ? 0.07f : 0.13f;
        _sun.LightColor = s.SunColor;
        _sun.LightEnergy = s.SunEnergy * (weather?.SunEnergyScale ?? 1f);
        _sun.RotationDegrees = new Vector3(s.SunPitchDeg, s.SunYawDeg, 0f);
        if (_roadMat != null)
        {
            SurfaceMaterials.SetRoadStyle(_roadMat, s, s.AccentA, s.AccentB, weather?.Rain ?? 0f);
        }
        if (_markingMat != null)
        {
            RoadMarkingMaterial.SetStyle(_markingMat, s, weather?.Rain ?? 0f);
        }
        if (_detailMat != null)
        {
            RoadDetailMaterial.SetStyle(_detailMat, s, weather?.Rain ?? 0f);
        }
        if (_terrainMat != null)
        {
            SurfaceMaterials.SetTerrainStyle(_terrainMat, s);
        }
        if (_groundMat != null)
        {
            SurfaceMaterials.SetTerrainStyle(_groundMat, s);
        }
        if (_cityVision != null)
        {
            _cityVision.ApplyRaceStyle(s, weather);
        }
        else if (Def.IsEndless && s.Theme == TrackTheme.City && HighPolyCityTowerKit.IsLoaded)
        {
            // 高模塔楼共用同一立面材质：随九章日照实时切换为写实日光窗格，而不是夜间霓虹描边。
            Color wall = s.BuildingBody.Lerp(new Color("#e0d9ca"), 0.55f);
            Color glass = s.WindowCool.Lerp(new Color("#9bbbd1"), 0.45f);
            HighPolyCityTowerKit.SetDaylightMode(true, wall, glass, 0.16f);
        }
    }

    private void BuildGroundPlane()
    {
        float span = Def.WorldHalf * 2.6f + 2200f;
        // The distant ground is single-sided: if an undulating circuit dips
        // below its reference plane, the camera must never see the underside
        // wrapped across the sky. Roadside strips remain double-sided.
        _groundMat = SurfaceMaterials.CreateTerrainMaterial(GroundTextureId(CurrentStyle.Theme), CurrentStyle.Roughness, doubleSided: false);
        SurfaceMaterials.SetTerrainStyle(_groundMat, CurrentStyle);
        var plane = new MeshInstance3D
        {
            Name = "DistantGround",
            Mesh = new PlaneMesh { Size = new Vector2(span, span) },
            MaterialOverride = _groundMat,
            Position = new Vector3(0f, Def.Layout is "geneva" or "zurich" or "lausanne" ? 4.75f : -7.5f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(plane);
    }

    /* ------------------------------------------------------------------ */
    /* 道路、标线、路肩、护栏与贴路地形                                      */
    /* ------------------------------------------------------------------ */

    internal void BuildZurichPaint(ZurichMarkings markings) =>
        markings.Build().Commit(this, "RoadMarkings_Zurich", _markingMat!, false);

    internal ShaderMaterial SwissPaint => _markingMat;
    internal ShaderMaterial SwissAsphalt => _roadMat;

    private void BuildRoadAndTerrain()
    {
        foreach (string _ in BuildRoadAndTerrainStages()) { }
    }

    private IEnumerable<string> BuildRoadAndTerrainStages()
    {
        var n = Route.Samples.Length;
        int segs = Route.Closed ? n : n - 1;
        float halfW = Route.HalfWidth;
        bool cityStreet = UsesCityVisionCity;
        bool geneva = Def.Layout is "geneva" or "zurich" or "lausanne";
        bool hongKong = Def.Layout == "hongkong";
        float shoulder = Def.Id == "hongkong" ? .65f : hongKong ? HongKongCircuit.Shoulder : geneva ? GenevaCircuit.Shoulder : 3.2f;
        var road = new MeshBatch();
        var lines = new MeshBatch();
        var shoulders = new MeshBatch();
        var curbs = new MeshBatch();
        var rails = new MeshBatch();
        Material railMaterial = geneva ? PbrMaterialLibrary.StreetFinish("satin_brushed_metal", .76f)
            : MeshBatch.SolidMaterial(new Color("#8997a8"), 0.34f, 0.78f);
        var details = new MeshBatch();
        var glowA = new MeshBatch();
        var glowB = new MeshBatch();
        _terrainMat = SurfaceMaterials.CreateTerrainMaterial(GroundTextureId(CurrentStyle.Theme), CurrentStyle.Roughness);
        SurfaceMaterials.SetTerrainStyle(_terrainMat, CurrentStyle);
        _roadMat = SurfaceMaterials.CreateRoadMaterial(Mathf.Clamp(CurrentStyle.Roughness * 0.86f, 0.15f, 0.9f), CurrentStyle.Wet ? 0.28f : 0.05f);
        float initialRain = _weatherByTheme.TryGetValue(CurrentStyle.Theme, out var initialWeather) ? initialWeather.Rain : 0f;
        SurfaceMaterials.SetRoadStyle(_roadMat, CurrentStyle, CurrentStyle.AccentA, CurrentStyle.AccentB, initialRain);
        _markingMat = RoadMarkingMaterial.Create();
        RoadMarkingMaterial.SetStyle(_markingMat, CurrentStyle, initialRain);
        _detailMat = RoadDetailMaterial.Create();
        RoadDetailMaterial.SetStyle(_detailMat, CurrentStyle, initialRain);
        Material curbMat = MeshBatch.VertexColorMaterial(0.46f, 0.04f);
        Material glowMatA = MeshBatch.EmissiveMaterial(new Color("#e2ad5e"), 0.72f);
        Material glowMatB = MeshBatch.EmissiveMaterial(new Color("#d7e0e5"), 0.64f);
        int chunkSegs = Mathf.Max(8, Mathf.CeilToInt(384f / Route.Ds));
        int flushedChunks = 0;

        static void ApplyRange(Node node, float end, float margin)
        {
            if (node is GeometryInstance3D gi)
            {
                gi.VisibilityRangeEnd = end;
                gi.VisibilityRangeEndMargin = margin;
                gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            }
            foreach (Node child in node.GetChildren()) ApplyRange(child, end, margin);
        }
        void CommitRanged(MeshBatch batch, string name, Material mat, float end)
        {
            MeshInstance3D mi = batch.Commit(this, name, mat, false);
            mi.VisibilityRangeEnd = end;
            mi.VisibilityRangeEndMargin = 80f;
            mi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
        }
        void FlushRoadChunk(int chunkIndex)
        {
            if (!geneva && !road.IsEmpty) CommitRanged(road, $"RoadSurface_{chunkIndex}", _roadMat, 1200f);
            if (!geneva && !lines.IsEmpty) CommitRanged(lines, $"RoadMarkings_{chunkIndex}", _markingMat, 1200f);
            if (!details.IsEmpty) CommitRanged(details, $"RoadHistoryOverlay_{chunkIndex}", _detailMat, 1100f);
            if (!geneva && !shoulders.IsEmpty) CommitRanged(shoulders, $"RoadShoulders_{chunkIndex}", _terrainMat, 900f);
            if (!curbs.IsEmpty) CommitRanged(curbs, $"RoadCurbs_{chunkIndex}", curbMat, 1100f);
            if (Def.Id != "hongkong" && !rails.IsEmpty) CommitRanged(rails, $"GuardRails_{chunkIndex}", railMaterial, 650f);
            if (!glowA.IsEmpty) CommitRanged(glowA, $"RoadEdgeWarmReflectors_{chunkIndex}", glowMatA, 650f);
            if (!glowB.IsEmpty) CommitRanged(glowB, $"RoadEdgeCoolReflectors_{chunkIndex}", glowMatB, 650f);
            road = new MeshBatch();
            lines = new MeshBatch();
            details = new MeshBatch();
            shoulders = new MeshBatch();
            curbs = new MeshBatch();
            rails = new MeshBatch();
            glowA = new MeshBatch();
            glowB = new MeshBatch();
        }

        for (int i = 0; i < segs; i++)
        {
            var a = Route.Samples[i];
            var b = Route.Samples[(i + 1) % n];
            float s0 = i * Route.Ds, s1 = (i + 1) * Route.Ds;
            ThemeStyle st = StyleAt((s0 + s1) * 0.5f);
            Vector3 upA = a.Pos + Vector3.Up * 0.035f;
            Vector3 upB = b.Pos + Vector3.Up * 0.035f;
            float grain = 0.94f + 0.08f * Hash01(i * 13 + Def.Seed);
            Color rc = st.RoadColor.Lightened((grain - 0.94f) * 0.8f);

            halfW = Route.HalfWidthAt(a.S);
            float endWidth = Route.HalfWidthAt(b.S);
            Vector3 l0 = upA - a.Right * halfW, r0 = upA + a.Right * halfW;
            Vector3 l1 = upB - b.Right * endWidth, r1 = upB + b.Right * endWidth;
            // Road UVs encode normalized lateral position and longitudinal
            // distance, letting the shader place worn wheel tracks, edge dust
            // and puddles that follow the circuit instead of world axes.
            float v0 = s0 / 3.6f;
            float v1 = s1 / 3.6f;
            if (!geneva) road.QuadUV(
                l0, l1, r1, r0,
                new Vector2(0f, v0), new Vector2(0f, v1),
                new Vector2(1f, v1), new Vector2(1f, v0),
                hongKong && HongKongCircuit.IsConcrete(a.S) ? new Color(1,1,1,.5f) : rc.Lightened(0.68f), Vector3.Up);

            void DetailQuad(float lat0, float lat1, Color color)
            {
                if (geneva || hongKong)
                {
                    lat0 = Mathf.Clamp(lat0, -halfW, halfW);
                    lat1 = Mathf.Clamp(lat1, -halfW, halfW);
                    if (lat0 >= lat1) return;
                }
                Vector3 dp0 = l0.Lerp(r0, (lat0 + halfW) / (halfW * 2f)) + Vector3.Up * 0.010f;
                Vector3 dp1 = l1.Lerp(r1, (lat0 + halfW) / (halfW * 2f)) + Vector3.Up * 0.010f;
                Vector3 dq0 = l0.Lerp(r0, (lat1 + halfW) / (halfW * 2f)) + Vector3.Up * 0.010f;
                Vector3 dq1 = l1.Lerp(r1, (lat1 + halfW) / (halfW * 2f)) + Vector3.Up * 0.010f;
                details.QuadUV(dp0, dp1, dq1, dq0,
                    new Vector2(0f, 0f), new Vector2(0f, 1f),
                    new Vector2(1f, 1f), new Vector2(1f, 0f), color, Vector3.Up);
            }

            // Tar repair seams: short runs of slightly darker resurfacing.
            int repairCycle = i % 67;
            if (repairCycle < 4)
            {
                int repairBlock = i / 67;
                if (Hash01(repairBlock * 37 + Def.Seed) < 0.62f)
                {
                    float lane = Hash01(repairBlock * 19 + 11) > 0.5f ? 1f : -1f;
                    float center = lane * (lane > 0f ? 2.85f + 4.9f * Hash01(repairBlock * 53 + 7) : 2.75f + 4.8f * Hash01(repairBlock * 53 + 7));
                    float halfPatch = 0.62f + 0.48f * Hash01(repairBlock * 71 + 3);
                    float shade = 0.030f + 0.014f * Hash01(repairBlock * 83 + 2);
                    DetailQuad(center - halfPatch, center + halfPatch, new Color(shade, shade * 1.03f, shade * 1.10f, 0.42f));
                }
            }

            // Oil weeping near the centre of a lane; sparse and elongated.
            if (i % 43 == 17)
            {
                int oilBlock = i / 43;
                float lane = Hash01(oilBlock * 29 + Def.Seed) > 0.5f ? 1f : -1f;
                float center = lane * (3.0f + 4.8f * Hash01(oilBlock * 61 + 4));
                float halfOil = 0.20f + 0.26f * Hash01(oilBlock * 47 + 9);
                DetailQuad(center - halfOil, center + halfOil, new Color(0.018f, 0.016f, 0.015f, 0.62f));
            }

            // Braking rubber on the approach to / through tighter bends.
            int look = Route.Closed ? (i + 2) % n : Mathf.Min(n - 1, i + 2);
            float bend = Mathf.Max(Mathf.Abs(a.Curvature), Mathf.Abs(Route.Samples[look].Curvature));
            if (bend > 0.0042f)
            {
                int skidBlock = i / 6;
                if (Hash01(skidBlock * 17 + 5) < 0.74f)
                {
                    float side = a.Curvature >= 0f ? -1f : 1f;
                    float laneCenter = side * (2.85f + 4.85f * Hash01((i / 97) * 41 + 8));
                    float alpha = 0.62f + 0.18f * Hash01(skidBlock * 23 + 6);
                    DetailQuad(laneCenter - 1.04f, laneCenter - 0.82f, new Color(0.016f, 0.016f, 0.019f, alpha));
                    DetailQuad(laneCenter + 0.82f, laneCenter + 1.04f, new Color(0.016f, 0.016f, 0.019f, alpha * 0.88f));
                }
            }

            // 路肩与护栏沿同一条赛道边界延伸。
            Color shoulderColor = hongKong ? st.RoadColor.Lightened(0.18f) : st.GroundNear.Lerp(st.RockColor, 0.3f).Darkened(0.08f);
            Vector3 sl0 = upA - a.Right * (halfW + shoulder), sl1 = upB - b.Right * (endWidth + shoulder);
            Vector3 sr0 = upA + a.Right * (halfW + shoulder), sr1 = upB + b.Right * (endWidth + shoulder);
            if (!geneva)
            {
                shoulders.Quad(sl0, sl1, l1, l0, shoulderColor, Vector3.Up);
                shoulders.Quad(r0, r1, sr1, sr0, shoulderColor, Vector3.Up);
            }
            if (hongKong)
            {
                Vector3 drop = Vector3.Down * 0.65f;
                Color fascia = new("#6e7375");
                curbs.Quad(sl0, sl0 + drop, sl1 + drop, sl1, fascia, -a.Right);
                curbs.Quad(sr0, sr1, sr1 + drop, sr0 + drop, fascia, a.Right);
            }

            // 标线整体抬高 2.5cm，避免与路面共面产生断线和闪烁。
            Vector3 lineA = upA + Vector3.Up * 0.025f;
            Vector3 lineB = upB + Vector3.Up * 0.025f;
            void LineSegment(Vector3 c0, Vector3 c1, Vector3 t0, Vector3 t1, Vector3 right0, Vector3 right1, float lat, float width, Color col)
            {
                Vector3 p0 = c0 + right0 * lat, p1 = c1 + right1 * lat;
                Vector3 q0 = c0 + right0 * (lat + width), q1 = c1 + right1 * (lat + width);
                lines.Quad(p0, p1, q1, q0, col, Vector3.Up);
            }
            if (hongKong)
            {
                HongKongCircuit.MarkLanes(lines, lineA, lineB, a, b, halfW, endWidth, Def.Id == "hongkong");
            }
            else if (!geneva)
            {
                LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, -(halfW - 0.54f), 0.19f, st.RoadEdge);
                LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, halfW - 0.73f, 0.19f, st.RoadEdge);
                // 中央双实线 + 两侧车道虚线，干净利落且不会在透视下碎裂。
                LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, -0.25f, 0.13f, st.RoadEdge.Lightened(0.06f));
                LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, 0.12f, 0.13f, st.RoadEdge.Lightened(0.06f));
                if (i % 9 < 5)
                {
                    LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, -halfW * 0.38f, 0.12f, st.RoadEdge.Darkened(0.08f));
                    LineSegment(lineA, lineB, a.Tan, b.Tan, a.Right, b.Right, halfW * 0.38f, 0.12f, st.RoadEdge.Darkened(0.08f));
                }
            }

            // 赛道牙线：立体路缘块，受光面、立面与投影让边界不再像平面贴纸。
            if (Route.ThemeAt((s0 + s1) * 0.5f) != TrackTheme.City)
            {
                bool hot = (i / 2) % 2 == 0;
                Color kerbCol = hot ? new Color("#e8ecf2") : st.AccentA.Lerp(new Color("#d63b2f"), 0.72f);
                Vector3 mid = (upA + upB) * 0.5f;
                float segLen = a.Pos.DistanceTo(b.Pos) + 0.025f;
                float segYaw = Mathf.Atan2(b.Pos.X - a.Pos.X, b.Pos.Z - a.Pos.Z);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 c = mid + a.Right * side * (halfW + 0.21f) + Vector3.Up * 0.035f;
                    curbs.Box(c, new Vector3(0.5f, 0.075f, segLen), kerbCol, segYaw);
                }
            }

            // 护栏：W 型三折受光截面 + 下横梁 + 立柱，接近真实赛道路侧钢板护栏。
            for (int side = -1; side <= 1 && !cityStreet && Def.Id != "hongkong"; side += 2)
            {
                float lat = halfW + (Def.IsWorld ? shoulder : VehiclePhysics.DefaultRailLateralOffset);
                Vector3 base0 = upA + a.Right * side * lat;
                Vector3 base1 = upB + b.Right * side * lat;
                Vector3 outN = a.Right * side;
                Color railCol = new Color("#8f9ba9").Lerp(st.RoadEdge, 0.10f);
                Vector3 oA = a.Right * side, oB = b.Right * side;
                Vector3 Profile(Vector3 baseP, Vector3 outDir, float y, float inset) => baseP + Vector3.Up * y - outDir * inset;
                // 上唇外凸、中槽内凹、下唇外凸，形成 W 型高光折线。
                rails.Quad(Profile(base0, oA, 0.86f, 0.06f), Profile(base1, oB, 0.86f, 0.06f),
                           Profile(base1, oB, 0.73f, 0.0f), Profile(base0, oA, 0.73f, 0.0f), railCol.Lightened(0.16f), outN);
                rails.Quad(Profile(base0, oA, 0.73f, 0.0f), Profile(base1, oB, 0.73f, 0.0f),
                           Profile(base1, oB, 0.61f, 0.05f), Profile(base0, oA, 0.61f, 0.05f), railCol.Darkened(0.16f), outN);
                rails.Quad(Profile(base0, oA, 0.61f, 0.05f), Profile(base1, oB, 0.61f, 0.05f),
                           Profile(base1, oB, 0.51f, 0.0f), Profile(base0, oA, 0.51f, 0.0f), railCol.Lightened(0.08f), outN);
                rails.Quad(base0 + Vector3.Up * 0.24f - oA * 0.02f, base1 + Vector3.Up * 0.24f - oB * 0.02f,
                           base1 + Vector3.Up * 0.37f - oB * 0.02f, base0 + Vector3.Up * 0.37f - oA * 0.02f, railCol.Darkened(0.22f), outN);
                if (i % 3 == 0)
                {
                    Vector3 postPos = base0 + Vector3.Up * 0.49f - oA * 0.08f;
                    rails.Box(postPos, new Vector3(0.15f, 0.98f, 0.15f), railCol.Darkened(0.3f), Mathf.Atan2(a.Tan.X, a.Tan.Z));
                    rails.Box(base0 + Vector3.Up * 0.74f - oA * 0.18f, new Vector3(0.07f, 0.07f, 0.07f), new Color("#d1dae4"), 0f);
                }
            }

            // 都会/无尽都会段：暖色路缘示廓与冷白湿地反光，不采用霓虹配色。
            TrackTheme midTheme = Route.ThemeAt((s0 + s1) * 0.5f);
            if (midTheme == TrackTheme.City && !cityStreet && !Def.IsWorld)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float lat = halfW + 0.28f;
                    Vector3 p0 = upA + a.Right * side * lat + Vector3.Up * 0.1f;
                    Vector3 p1 = upB + b.Right * side * lat + Vector3.Up * 0.1f;
                    Vector3 q0 = p0 + a.Right * side * 0.24f;
                    Vector3 q1 = p1 + b.Right * side * 0.24f;
                    var batch = side < 0 ? glowA : glowB;
                    batch.Quad(p0, p1, q1, q0, side < 0 ? new Color("#e2ad5e") : new Color("#d7e0e5"), Vector3.Up);
                }
            }

            if ((i + 1) % chunkSegs == 0)
            {
                FlushRoadChunk(flushedChunks++);
                yield return $"道路分块 {flushedChunks}";
            }
        }

        FlushRoadChunk(flushedChunks);
        if (geneva) SwissRoadSurface.Build(this, _roadMat, CurrentStyle.RoadColor.Lightened(0.68f));
        if (Def.Id=="hongkong") HongKongRailings.Build(this);

        yield return "路侧地形带";
        if (!Def.IsWorld) BuildTerrainStrips();
    }

    private void BuildTerrainStrips()
    {
        int n = Route.Samples.Length;
        int step = (Def.Theme == TrackTheme.City && !Def.IsEndless) ? 8 : 2;
        float halfW = Route.HalfWidth;
        float[] latOffsets = { 3.2f, 5f, 7.5f, 10.5f, 14.5f, 19.5f, 25.5f, 33f, 42f, 53f, 67f, 83f, 96f };
        if (Def.Theme is TrackTheme.Alpine or TrackTheme.Redwood)
            latOffsets = [..latOffsets, 104, 113, 122, 132, 144, 158, 170, 183, 195, 207, 220, 233, 246, 260, 276, 292, 310, 328, 349, 370, 392, 415, 437, 460];
        // Sample the root zone more finely than the outer slopes.
        if (Def.Theme != TrackTheme.City || Def.IsEndless)
        {
            var rows = new List<float>();
            for (int j=1; j<latOffsets.Length; j++)
            {
                float a=latOffsets[j-1], b=latOffsets[j];
                int divisions=Mathf.CeilToInt((b-a)/(a<36 ? 2f : a<96 ? 3f : a<230 ? 5f : 9f));
                for (int k=0;k<divisions;k++) rows.Add(Mathf.Lerp(a,b,k/(float)divisions));
            }
            rows.Add(latOffsets[^1]); latOffsets=rows.ToArray();
        }
        int ringCount = Route.Closed ? (n + step - 1) / step : ((n - 1) + step - 1) / step + 1;
        int vx = latOffsets.Length;
        int RingIndex(int ring) => Route.Closed ? (ring * step) % n : Mathf.Min(ring * step, n - 1);
        int NextRing(int ring) => Route.Closed ? (ring + 1) % ringCount : Mathf.Min(ring + 1, ringCount - 1);
        int PrevRing(int ring) => Route.Closed ? (ring - 1 + ringCount) % ringCount : Mathf.Max(ring - 1, 0);
        Vector3 PointAt(int idx, int side, float lat, int ringIndex)
        {
            var smp = Route.Samples[(idx % n + n) % n];
            Vector3 p = smp.Pos + smp.Right * side * (halfW + lat);
            ThemeStyle st = StyleAt(idx * Route.Ds);
            p.Y = smp.Pos.Y - 0.06f + TerrainRiseAt(idx, p, lat, st.Theme == TrackTheme.City, st);
            return p;
        }

        for (int side = -1; side <= 1; side += 2)
        {
            int vertexCount = ringCount * vx;
            var verts = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var colors = new Color[vertexCount];
            var uvs = new Vector2[vertexCount];
            for (int ring = 0; ring < ringCount; ring++)
            {
                int idx = RingIndex(ring);
                ThemeStyle st = StyleAt(idx * Route.Ds);
                Color tint = st.Theme switch
                {
                    TrackTheme.Alpine => new Color("#e3eaed"),
                    TrackTheme.Redwood => new Color("#b4c492"),
                    TrackTheme.Dune => new Color("#e8ad83"),
                    _ => Def.Id=="hongkong" ? new Color("#828380") : new Color("#5b637b"),
                };
                for (int j = 0; j < vx; j++)
                {
                    Vector3 p = PointAt(idx, side, latOffsets[j], ring);
                    float fj = j / (float)(vx - 1);
                    float variation = 0.5f + 0.5f * Mathf.Sin(p.X * 0.026f + Mathf.Sin(p.Z * 0.019f) * 1.7f + fj * 1.6f);
                    float rockMix = st.Theme == TrackTheme.Alpine ? 0.18f : st.Theme == TrackTheme.City ? 0.48f : 0.34f;
                    Color col = tint.Lerp(st.RockColor.Lerp(tint, st.Theme == TrackTheme.Alpine ? 0.78f : 0.56f), fj * rockMix)
                        .Darkened(0.008f + (st.Theme == TrackTheme.Alpine ? 0.022f : 0.048f) * variation);
                    int vi = ring * vx + j;
                    verts[vi] = p;
                    colors[vi] = col;
                    uvs[vi] = new Vector2(p.X / 10f, p.Z / 10f);
                }
            }
            for (int ring = 0; ring < ringCount; ring++)
            {
                int rPrev = PrevRing(ring), rNext = NextRing(ring);
                for (int j = 0; j < vx; j++)
                {
                    int jPrev = Mathf.Max(0, j - 1), jNext = Mathf.Min(vx - 1, j + 1);
                    Vector3 along = verts[rNext * vx + j] - verts[rPrev * vx + j];
                    Vector3 across = verts[ring * vx + jNext] - verts[ring * vx + jPrev];
                    Vector3 normal = along.Cross(across);
                    if (normal.Y < 0f) normal = -normal;
                    normals[ring * vx + j] = normal.LengthSquared() > 1e-10f ? normal.Normalized() : Vector3.Up;
                }
            }
            int intervals = Route.Closed ? ringCount : ringCount - 1;
            int tileSize = Def.Theme == TrackTheme.City && !Def.IsEndless ? intervals : Math.Max(1, Mathf.RoundToInt(512f / (Route.Ds * step)));
            NaturalTerrain.Submit(this, side < 0 ? "RoadsideTerrainLeft" : "RoadsideTerrainRight",
                _terrainMat, vx, intervals, tileSize, verts, normals, colors, uvs);
        }
        foreach (Node child in GetChildren())
        {
            string terrainNodeName = child.Name.ToString();
            if (terrainNodeName.StartsWith("RoadsideTerrainLeft", StringComparison.Ordinal) ||
                terrainNodeName.StartsWith("RoadsideTerrainRight", StringComparison.Ordinal))
                ApplyRangeTo(child, 900f, 100f);
        }

        static void ApplyRangeTo(Node node, float end, float margin)
        {
            if (node is GeometryInstance3D gi)
            {
                gi.VisibilityRangeEnd = end;
                gi.VisibilityRangeEndMargin = margin;
                gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            }
            foreach (Node c in node.GetChildren()) ApplyRangeTo(c, end, margin);
        }
    }

    private float TerrainRiseAt(int idx, Vector3 p, float dist, bool flat, ThemeStyle st)
    {
        float detail = st.TerrainDetail;
        const float planeY = -7.5f;
        float s = Route.WrapS(idx * Route.Ds);
        float f = Mathf.Clamp((dist - 3.2f) / 92.8f, 0f, 1f);
        float ease = f * f * (3f - 2f * f);
        // 路肩外侧先保持平顺，再缓慢下沉到远景地面，形成开阔山谷而不是高墙。
        float drop = planeY + 0.06f - p.Y;
        float envelope = Mathf.Sin(f * Mathf.Pi);
        float envelope2 = envelope * envelope;
        float noise = Mathf.Sin(p.X * 0.013f + p.Z * 0.007f) * 0.52f
                      + Mathf.Sin(p.Z * 0.021f - p.X * 0.004f) * 0.31f
                      + Mathf.Sin((p.X + p.Z) * 0.043f) * 0.17f;
        float rollAmp = flat ? 0.32f : 1.85f * detail;
        float rise = drop * ease + envelope2 * noise * rollAmp;

        // The same height function anchors the ground mesh and scanned forest.
        // Keep the outer slope clear where another bend approaches this hillside.
        if ((Def.Theme is TrackTheme.Alpine or TrackTheme.Redwood || Def.IsEndless && st.Theme is TrackTheme.Alpine or TrackTheme.Redwood) && dist > 11f)
        {
            float distance = MidgroundKit.RouteDistance(Route, p) - Route.HalfWidth;
            float mask = Mathf.SmoothStep(12, 68, distance) * (1f - Mathf.SmoothStep(305, 460, dist));
            float shoulder = Mathf.SmoothStep(12, 95, dist);
            float foothill = Mathf.SmoothStep(38, 222, dist);
            float ridge = .5f + .26f * Mathf.Sin(p.X * .0037f + p.Z * .0023f)
                + .16f * Mathf.Sin(p.Z * .009f - p.X * .006f) + .08f * noise;
            if (Def.IsEndless)
            {
                int z = Route.ZoneAt(s);
                float local = s - Route.ZoneStart(z);
                float zlen = Route.ZoneEnd(z) - Route.ZoneStart(z);
                mask *= Mathf.SmoothStep(0,190,Mathf.Min(local,zlen - local)) * (1f-Mathf.SmoothStep(58,96,dist));
            }
            float height = st.Theme == TrackTheme.Alpine ? 59f : 42f;
            float exposure = Mathf.SmoothStep(19, Def.IsEndless ? 55 : 123, dist);
            rise += mask * (shoulder * (-drop * .84f + 9f * ridge) + height * foothill * ridge * ridge
                + exposure * NaturalTerrain.Relief(p, st.Theme));
        }

        // 赤漠路侧：在 96m 地形带内叠加顺路起伏的沙丘脊，让赛道两侧近景就是连绵沙丘而非平地。
        if (st.Theme == TrackTheme.Dune)
        {
            float dEnv = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((dist - 9f) / 22f, 0f, 1f))
                         * Mathf.SmoothStep(0f, 1f, Mathf.Clamp((93f - dist) / 26f, 0f, 1f));
            float phase = s * 0.052f + p.X * 0.0038f + p.Z * 0.0031f;
            float ridgeA = 0.5f + 0.5f * Mathf.Sin(phase);
            float ridgeB = 0.5f + 0.5f * Mathf.Sin(phase * 2.17f + 1.4f + dist * 0.03f);
            float roadDist = MidgroundKit.RouteDistance(Route, p);
            float corridorMask = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp((roadDist - (Route.HalfWidth + 14f)) / 24f, 0f, 1f));
            rise += dEnv * (Mathf.Pow(ridgeA, 1.7f) * 5.4f + ridgeB * ridgeB * 1.5f)
                    * (0.88f + 0.24f * detail) * corridorMask;
            if (dist > 14f && dist < 96f)
            {
                RouteSample smp = Route.Samples[Mathf.Clamp(idx, 0, Route.Samples.Length - 1)];
                int side = (p - smp.Pos).Dot(smp.Right) >= 0f ? 1 : -1;
                rise += MidgroundKit.DuneOverlayRise(Route, s, side, dist, p);
                rise += dEnv * corridorMask * NaturalTerrain.Relief(p, TrackTheme.Dune) * .82f;
            }
        }

        // 起点看台范围保持平整，防止观众席和广告柱悬空；出看台后自然过渡。
        float standAlong = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((s - 22f) / 10f, 0f, 1f))
                           * Mathf.SmoothStep(0f, 1f, Mathf.Clamp((97f - s) / 12f, 0f, 1f));
        if (standAlong > 0.001f)
        {
            float wide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((dist - 13f) / 18f, 0f, 1f));
            rise *= Mathf.Lerp(1f, wide, standAlong);
        }
        return rise;
    }

    private static string GroundTextureId(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => "snow_02",
        TrackTheme.Redwood => "forest_ground_04",
        TrackTheme.Dune => "red_sand",
        _ => "clean_asphalt",
    };

    private static ImageTexture? LoadGroundTexture(string fileName)
    {
        if (GroundTextureCache.TryGetValue(fileName, out var cached)) return cached;
        string path = RuntimeAssets.Resolve($"res://assets/nature/ground_tex/{fileName}");
        ImageTexture? texture = null;
        if (FileAccess.FileExists(path))
        {
            byte[] bytes = FileAccess.GetFileAsBytes(path);
            if (bytes != null && bytes.Length > 0)
            {
                var img = new Image();
                if (img.LoadJpgFromBuffer(bytes) == Error.Ok)
                {
                    img.GenerateMipmaps();
                    texture = ImageTexture.CreateFromImage(img);
                }
            }
        }
        GroundTextureCache[fileName] = texture;
        return texture;
    }

    private static void ApplyGroundTexture(StandardMaterial3D material, string textureId)
    {
        var diff = LoadGroundTexture($"{textureId}_diff_2k.jpg");
        var nor = LoadGroundTexture($"{textureId}_nor_gl_2k.jpg");
        if (diff != null) material.AlbedoTexture = diff;
        if (nor != null)
        {
            material.NormalEnabled = true;
            material.NormalTexture = nor;
            material.NormalScale = 1.55f;
        }
    }

    private static StandardMaterial3D TexturedGroundMaterial(string textureId, float roughness, float metallic)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White,
            Roughness = roughness,
            Metallic = metallic,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        ApplyGroundTexture(mat, textureId);
        return mat;
    }

    /* ------------------------------------------------------------------ */
    /* 背景山系 / 远景都会                                                   */
    /* ------------------------------------------------------------------ */

    private void BuildBackdrop()
    {
        Aabb bounds = RouteBounds();
        Vector3 center = bounds.Position + bounds.Size * 0.5f;
        float extent = Mathf.Max(bounds.Size.X, bounds.Size.Z) * 0.5f;
        var towers = new MeshBatch();
        var warm = new MeshBatch();
        var cool = new MeshBatch();
        var accentA = new MeshBatch();
        var accentB = new MeshBatch();
        var rng = new System.Random(Def.Seed + 991);

        void SkylineRing(TrackTheme theme, int count, float baseY, Vector3 ringCenter, float ringExtent, int salt)
        {
            HighPolyCityTowerKit.Warmup(false);
            var ringRng = new System.Random(salt);
            int placed = 0;
            for (int attempt = 0; attempt < count * 3 && placed < count; attempt++)
            {
                float ang = Tau * (placed + (float)ringRng.NextDouble() * 0.7f) / count;
                float radius = ringExtent * (1.05f + (float)ringRng.NextDouble() * 0.48f);
                Vector3 pos = new(ringCenter.X + Mathf.Cos(ang) * radius, baseY, ringCenter.Z + Mathf.Sin(ang) * radius);
                if (MinRouteDistXZ(pos) < Route.HalfWidth + 55f) continue;
                float h = 110f + (float)ringRng.NextDouble() * 260f + (placed % 9 == 0 ? 115f : 0f);
                float w = 28f + (float)ringRng.NextDouble() * 34f;
                float d = 24f + (float)ringRng.NextDouble() * 30f;
                float yaw = (float)ringRng.NextDouble() * Tau;
                string profile = HighPolyCityTowerKit.Profiles[(placed + (theme == TrackTheme.City ? 3 : 0)) % HighPolyCityTowerKit.ProfileCount];
                MeshInstance3D? inst = HighPolyCityTowerKit.CreateTower(profile, false, pos, w, h, d, yaw, this, false);
                if (inst == null) continue;
                inst.VisibilityRangeEnd = 2000f;
                inst.VisibilityRangeEndMargin = 60f;
                inst.ExtraCullMargin = 60f;
                placed++;
            }
            GD.Print($"[RaceWorld] skyline high-poly theme={theme} requested={count} placed={placed} farMinTris={HighPolyCityTowerKit.PrototypeTriangles("low", false)}");
        }

        if (Def.IsEndless)
        {
            // The ranges overlap in world space. One shared horizon follows the viewer.
            _endlessRange = SurfaceMaterials.CreateMountainMaterial(ZoneStyle(0));
            UpdateRangePalette(0);
            // 三境九章：按各章节自身中心与范围布置 DEM 远山；都会章节由 CityShellKit
            // 与 FarShellKit 接续写实天际线，不再以单一都会背景覆盖整张全地形地图。
            for (int zone = 0; zone < Route.ZoneThemes.Length; zone++)
            {
                TrackTheme theme = Route.ZoneThemes[zone];
                if (theme == TrackTheme.City) continue;
                (Vector3 zoneCenter, float zoneExtent) = ZoneRouteBounds(zone);
                var zoneRng = new System.Random(Def.Seed + 991 + zone * 313);
                if (theme == TrackTheme.Redwood)
                {
                    DemMountainKit.PlaceRing(
                        this, $"EndlessRedwoodDem_{zone}", zoneCenter, zoneExtent, zoneRng, MinRouteDistXZ,
                        9, -14f, 210f, 480f, 0f, Tau, 1.12f, 1.62f, 2 + zone, null,
                        GameData.Style(TrackTheme.Redwood));
                }
                else if (theme == TrackTheme.Dune)
                {
                    DemMountainKit.PlaceRing(
                        this, $"EndlessDuneDem_{zone}", zoneCenter, zoneExtent, zoneRng, MinRouteDistXZ,
                        9, -18f, 170f, 420f, 0f, Tau, 1.12f, 1.60f, 1 + zone, null,
                        GameData.Style(TrackTheme.Dune));
                }
            }
            foreach (Node child in GetChildren())
                if (child is MultiMeshInstance3D range && range.Name.ToString().StartsWith("Endless") && range.Name.ToString().Contains("Dem_"))
                    range.MaterialOverride = _endlessRange;
        }
        else if (Def.Theme == TrackTheme.City)
        {
            SkylineRing(TrackTheme.City, 118, -6f, center, extent, Def.Seed + 991);
        }
        else if (Def.Theme == TrackTheme.Alpine)
        {
            // 工坊雪地：Matterhorn / Eiger / Dolomites / Mont Blanc 真实 DEM 山系环绕。
            DemMountainKit.PlaceRing(
                this, "AlpineDemRange", center, extent, rng, MinRouteDistXZ,
                14, -26f, 690f, 1430f, 0f, Tau, 1.12f, 1.55f, 0, null, GameData.Style(TrackTheme.Alpine));
        }
        else if (Def.Theme == TrackTheme.Redwood)
        {
            DemMountainKit.PlaceRing(
                this, "RedwoodDemRange", center, extent, rng, MinRouteDistXZ,
                16, -19f, 390f, 840f, 0f, Tau, 1.03f, 1.48f, 2, null, GameData.Style(TrackTheme.Redwood));
        }
        else if (Def.Theme == TrackTheme.Dune)
        {
            DemMountainKit.PlaceRing(
                this, "DuneDemRange", center, extent, rng, MinRouteDistXZ,
                16, -18f, 330f, 730f, 0f, Tau, 1.04f, 1.54f, 1, null, GameData.Style(TrackTheme.Dune));
        }

        if (!Def.IsEndless && Def.Theme is TrackTheme.Alpine or TrackTheme.Redwood or TrackTheme.Dune)
        {
            // Follow both banks of long open stages, including the middle of the valley.
            var style = GameData.Style(Def.Theme);
            for (float station = 700; station < Route.Length; station += 2200)
            {
                var sample = Route.Samples[Mathf.RoundToInt(station / Route.Ds)];
                float angle = Mathf.Atan2(sample.Right.Z, sample.Right.X) + (station % 4400 < 2200 ? 0 : Mathf.Pi);
                DemMountainKit.PlaceRing(this, $"Spur_{station}", sample.Pos, 1080, rng, MinRouteDistXZ,
                    1, -18f, 225f, Def.Theme == TrackTheme.Alpine ? 505f : 375f, angle - .19f, .38f, .97f, 1.28f,
                    (int)(station / 2200), null, style);
            }
        }
        towers.Commit(this, "DistantSkyline", MeshBatch.VertexColorMaterial(0.46f, 0.2f), false);
        var st0 = GameData.Style(TrackTheme.City);
        warm.Commit(this, "DistantWindowsWarm", MeshBatch.EmissiveMaterial(st0.WindowWarm, 1.95f), false);
        cool.Commit(this, "DistantWindowsCool", MeshBatch.EmissiveMaterial(st0.WindowCool, 2.25f), false);
        accentA.Commit(this, "DistantArchitecturalWarm", MeshBatch.EmissiveMaterial(st0.WindowWarm, 1.10f), false);
        accentB.Commit(this, "DistantArchitecturalCool", MeshBatch.EmissiveMaterial(st0.WindowCool, 1.05f), false);
        GD.Print($"[RaceWorld] backdrop track={Def.Id} demMountains={DemMountainKit.LastPlacedCount} " +
                 $"demTriangles={DemMountainKit.LastPlacedTriangles:N0} demVariants={DemMountainKit.LoadedCount}");
    }

    private (Vector3 Center, float Extent) ZoneRouteBounds(int zone)
    {
        float s0 = Route.ZoneStart(zone);
        float s1 = Route.ZoneEnd(zone);
        int i0 = Mathf.Clamp(Mathf.FloorToInt(s0 / Route.Ds), 0, Route.Samples.Length - 1);
        int i1 = Mathf.Clamp(Mathf.CeilToInt(s1 / Route.Ds), 0, Route.Samples.Length - 1);
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = i0; i <= i1; i++)
        {
            Vector3 p = Route.Samples[i].Pos;
            minX = Mathf.Min(minX, p.X);
            maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Z);
            maxZ = Mathf.Max(maxZ, p.Z);
        }
        float sx = Mathf.Max(80f, maxX - minX);
        float sz = Mathf.Max(80f, maxZ - minZ);
        return (new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f), Mathf.Max(sx, sz) * 0.5f);
    }

    private void BuildTunnels()
    {
        if (Def.Layout == "city-vision")
        {
            Tunnels = new List<TunnelInfo>();
            return;
        }
        Tunnels = TunnelKit.BuildAll(this, Route, Def, CurrentStyle, StyleAt);
    }

    private void BuildJumpRamps()
    {
        JumpRamps = JumpRampKit.PlanAll(Route, Def);
        // 隧道壳体与警示翼墙占用整幅路宽，飞坡必须远离洞门与洞身。
        JumpRamps.RemoveAll(r =>
        {
            float end = r.S + r.Length + 48f;
            for (int i = 0; i < Tunnels.Count; i++)
            {
                TunnelInfo t = Tunnels[i];
                if (r.S >= t.S0 - 45f && r.S <= t.S1 + 55f) return true;
                if (end >= t.S0 - 25f && r.S <= t.S1 + 25f) return true;
            }
            return false;
        });
        int rampChildStart = GetChildCount();
        JumpRampKit.BuildAll(this, Route, Def, StyleAt(0f), JumpRamps);
        for (int i = rampChildStart; i < GetChildCount(); i++)
            ApplyGeometryRange(GetChild(i), 550f, 50f);
        GD.Print($"[RaceWorld] jump ramps track={Def.Id} playable={JumpRamps.Count} " +
                 $"tris={JumpRampKit.LastBuiltTriangles:N0} min={JumpRampKit.LastBuiltMinTriangles:N0} " +
                 $"max={JumpRampKit.LastBuiltMaxTriangles:N0}");
    }

    private static void ApplyGeometryRange(Node node, float end, float margin)
    {
        if (node is GeometryInstance3D gi)
        {
            gi.VisibilityRangeEnd = end;
            gi.VisibilityRangeEndMargin = margin;
            gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
        }
        foreach (Node child in node.GetChildren()) ApplyGeometryRange(child, end, margin);
    }

    public void RebuildSpeedPads()
    {
        if (_speedPadsRoot != null)
        {
            if (_speedPadsRoot.GetParent() != null) _speedPadsRoot.GetParent().RemoveChild(_speedPadsRoot);
            _speedPadsRoot.QueueFree();
            _speedPadsRoot = null;
        }
        SpeedPads = SpeedPadKit.PlanAll(Route, Def, JumpRamps, Tunnels);
        _speedPadsRoot = SpeedPadKit.BuildAll(this, Route, Def, CurrentStyle, SpeedPads);
        ApplyGeometryRange(_speedPadsRoot, 500f, 50f);
        string padList = string.Join(", ", SpeedPads.ConvertAll(p => $"{p.S:0.0}@{p.Lateral:0.0}"));
        GD.Print($"[RaceWorld] speed pads track={Def.Id} count={SpeedPads.Count} itemMode={(SpeedPadKit.IsEnabled ? "on" : "off")} positions=[{padList}]");
    }

    public TunnelInfo? TunnelAt(float s)
    {
        float wrapped = Route.WrapS(s);
        for (int i = 0; i < Tunnels.Count; i++)
        {
            TunnelInfo tunnel = Tunnels[i];
            if (wrapped >= tunnel.S0 && wrapped <= tunnel.S1) return tunnel;
        }
        return null;
    }

    public bool IsInsideTunnel(float s) => TunnelAt(s) != null;

    /* ------------------------------------------------------------------ */
    /* 地貌与都会景观                                                       */
    /* ------------------------------------------------------------------ */

    private IEnumerable<string> BuildScenery()
    {
        if (Def.IsEndless)
        {
            for (int z = 0; z < Route.ZoneThemes.Length; z++)
            {
                yield return $"构建沿线景观  {z + 1} / {Route.ZoneThemes.Length}";
                float zStart = Route.ZoneStart(z), zEnd = Route.ZoneEnd(z);
                float s0 = zStart + 16f, s1 = zEnd - 16f;
                if (Route.ZoneThemes[z] == TrackTheme.City && Route.EndlessCitySlices.Count > 0)
                {
                    var slice = Route.EndlessCitySlices.Find(item => item.ZoneIndex == z);
                    if (slice != null)
                    {
                        yield return $"构建城市切片 {slice.CityId}";
                        foreach (string stage in EndlessCitySliceKit.BuildStages(this, slice)) yield return stage;
                        continue;
                    }
                }
                BuildThemeScenery(Route.ZoneThemes[z], s0, s1, z);
            }
        }
        else
        {
            yield return "构建沿线景观";
            BuildThemeScenery(Def.Theme, 20f, Route.Length - 20f, 0);
        }
    }

    private void BuildThemeScenery(TrackTheme theme, float s0, float s1, int zone)
    {
        switch (theme)
        {
            case TrackTheme.Alpine: BuildAlpine(s0, s1, zone); break;
            case TrackTheme.Redwood: BuildRedwood(s0, s1, zone); break;
            case TrackTheme.Dune: BuildDune(s0, s1, zone); break;
            case TrackTheme.City: BuildCity(s0, s1, zone); break;
        }
    }

    private readonly List<Vector3> _coarse = new();
    private readonly Dictionary<(int, int), List<Vector3>> _coarseGrid = new();
    private const float CoarseCell = 80f;
    private void EnsureCoarse()
    {
        if (_coarse.Count > 0) return;
        _coarseGrid.Clear();
        int step = Mathf.Max(2, Route.Samples.Length / 2600);
        for (int i = 0; i < Route.Samples.Length; i += step)
        {
            Vector3 p = Route.Samples[i].Pos;
            _coarse.Add(p);
            var key = ((int)MathF.Floor(p.X / CoarseCell), (int)MathF.Floor(p.Z / CoarseCell));
            if (!_coarseGrid.TryGetValue(key, out var bucket))
                _coarseGrid[key] = bucket = new List<Vector3>();
            bucket.Add(p);
        }
    }

    private float MinRouteDistXZ(Vector3 p)
    {
        EnsureCoarse();
        float best = float.MaxValue;
        int cx = (int)MathF.Floor(p.X / CoarseCell);
        int cz = (int)MathF.Floor(p.Z / CoarseCell);
        // 5×5 邻域覆盖 ≥80m，足以精确判定路侧净空/沙丘贴路掩膜；更远才回退全量搜索。
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
        {
            if (!_coarseGrid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
            foreach (var q in bucket)
            {
                float ddx = q.X - p.X, ddz = q.Z - p.Z;
                float d = ddx * ddx + ddz * ddz;
                if (d < best) best = d;
            }
        }
        if (best <= 72f * 72f) return MathF.Sqrt(best);
        best = float.MaxValue;
        foreach (var q in _coarse)
        {
            float dx = q.X - p.X, dz = q.Z - p.Z;
            float d = dx * dx + dz * dz;
            if (d < best) best = d;
        }
        return MathF.Sqrt(best);
    }

    private Vector3 RoadPoint(float s, float lateral, float up = 0f)
    {
        s = Route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, Route.Samples.Length - 1);
        var smp = Route.Samples[idx];
        return smp.Pos + smp.Right * lateral + Vector3.Up * up;
    }

    private Vector3 RoadTangent(float s)
    {
        s = Route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, Route.Samples.Length - 1);
        return Route.Samples[idx].Tan;
    }

    private Vector3 RoadRight(float s)
    {
        s = Route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, Route.Samples.Length - 1);
        return Route.Samples[idx].Right;
    }

    private void BuildAlpine(float s0, float s1, int zone)
    {
        // 全量真实扫描植被：冷杉幼树 43 万面、冷杉 153 万面、松树 39.8 万面。
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            Def.IsEndless ? 64 : 620, new Vector3(10f, 15.5f, 10f), zone, 12f, 0f, false, 400f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/fir_sapling/fir_sapling_1k.gltf",
            Def.IsEndless ? 120 : 2400, new Vector3(6.8f, 11f, 6.8f), zone, 6.2f, 0f, false, 360f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            Def.IsEndless ? 90 : 1600, new Vector3(5.8f, 9f, 5.8f), zone, 5.6f, 0f, false, 360f, false);
        // 高密度地被与灌木，打破"空草地 + 贴纸树"的廉价感。
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            Def.IsEndless ? 260 : 2800, new Vector3(2.2f, 1.05f, 2.2f), zone, 3.45f, 0f, false, 340f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf",
            Def.IsEndless ? 200 : 1600, new Vector3(2.8f, 1.7f, 2.8f), zone, 3.7f, 0.1f, false, 360f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            Def.IsEndless ? 170 : 1100, new Vector3(2.35f, 1.45f, 2.35f), zone, 3.7f, 0.1f, false, 330f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf",
            Def.IsEndless ? 300 : 3600, new Vector3(1.35f, 0.56f, 1.35f), zone, 3.4f, 0f, false, 310f, false);
    }

    private void BuildRedwood(float s0, float s1, int zone)
    {
        // 真实阔叶巨冠树 + 15-22m 冷杉混交林，配合蕨类/灌木/花草形成林下层次。
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/island_tree_02/island_tree_02_1k.gltf",
            Def.IsEndless ? 34 : 330, new Vector3(12f, 10.5f, 12f), zone, 9.5f, 0f, true, 320f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            Def.IsEndless ? 44 : 340, new Vector3(9.5f, 22f, 9.5f), zone, 8.5f, 0f, true, 400f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf",
            Def.IsEndless ? 320 : 2900, new Vector3(2.25f, 1.12f, 2.25f), zone, 3.45f, 0f, false, 340f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            Def.IsEndless ? 260 : 2000, new Vector3(2.5f, 1.55f, 2.5f), zone, 3.7f, 0.1f, false, 340f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            Def.IsEndless ? 200 : 1250, new Vector3(1.6f, 1.05f, 1.6f), zone, 3.45f, 0.08f, false, 300f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/flower_ursinia/flower_ursinia_2k.gltf",
            Def.IsEndless ? 180 : 1350, new Vector3(0.78f, 0.55f, 0.78f), zone, 3.4f, 0f, false, 300f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf",
            Def.IsEndless ? 300 : 3300, new Vector3(1.4f, 0.62f, 1.4f), zone, 3.4f, 0f, false, 310f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            Def.IsEndless ? 8 : 16, new Vector3(4.2f, 3f, 4.2f), zone, 24f, 6f, false, 520f, false);
    }

    private void BuildDune(float s0, float s1, int zone)
    {
        // 赛道两侧 96m 外的高低沙丘脊带：与路侧地形材质共用，远景不再是平地 + 孤山。
        BuildDuneHills(s0, s1, zone);
        // 真实扫描箭袋树、干旱区岩块、多肉与灌木，全线均匀铺设并延长可见距离。
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            Def.IsEndless ? 8 : 24, new Vector3(10f, 5f, 9f), zone, 34f, 12f, false, 1100f, false);
        if (!Def.IsEndless)
        {
            PlacePolyHavenNearStations(18f, Mathf.Min(168f, s1), "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
                6, new Vector3(9f, 4.2f, 8f), zone, 29f, 11f, false, 900f, false, false);
        }
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            Def.IsEndless ? 30 : 88, new Vector3(5.2f, 6.4f, 5.2f), zone, 11.5f, 0f, true, 430f, false, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/quiver_tree_01/quiver_tree_01_2k.gltf",
            Def.IsEndless ? 26 : 68, new Vector3(4.6f, 4.8f, 4.6f), zone, 11.5f, 0f, true, 410f, false, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            Def.IsEndless ? 360 : 2300, new Vector3(1.8f, 1.35f, 1.8f), zone, 3.55f, 0f, false, 320f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            Def.IsEndless ? 380 : 2300, new Vector3(2.25f, 1.25f, 2.25f), zone, 3.5f, 0.1f, false, 340f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            Def.IsEndless ? 340 : 2100, new Vector3(2f, 1.05f, 2f), zone, 3.5f, 0f, false, 320f, false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            Def.IsEndless ? 10 : 28, new Vector3(5f, 3.2f, 5f), zone, 24f, 5f, false, 560f, false);
    }

    private struct DuneHillVertex
    {
        public Vector3 Pos;
        public Vector3 Normal;
        public Color Color;
        public Vector2 Uv;
        public float RawHeight;
    }

    /// <summary>赤漠外围沙丘脊带：沿赛道两侧延伸的高程网格，与近景地形带无缝衔接。</summary>
    private void BuildDuneHills(float s0, float s1, int zone)
    {
        if (s1 - s0 < 120f) return;
        // 无尽模式蛇形排距约 90m，520m 外围沙丘必然压到相邻路段；只在经典赤漠环线构建。
        if (Def.IsEndless) return;
        var st = GameData.Style(TrackTheme.Dune);
        const int step = NaturalTerrain.CanyonStep;
        float halfW = Route.HalfWidth;
        float[] lats = NaturalTerrain.CanyonRows;
        int vx = lats.Length;
        int rings = Mathf.Max(2, Mathf.CeilToInt((s1 - s0) / (Route.Ds * step)) + 1);
        Color sandTint = new Color("#e8ad83");
        Color crestTint = new Color("#ffd3a4");
        float maskStart = halfW + 14f;
        float maskEnd = halfW + 38f;
        float routeKeepRadius = halfW + 12f;
        const int maxSubdivDepth = 2;
        const float routeCell = 32f;

        // 回头弯处中心线最小间距仅约 51m，96–520m 偏移带会横穿另一段路面。
        // 用全路线网格做快速距离查询，只对被道路走廊碰到的三角面细分并裁切。
        var routeGrid = new Dictionary<(int, int), List<Vector2>>();
        for (int i = 0; i < Route.Samples.Length; i++)
        {
            RouteSample sample = Route.Samples[i];
            var rp = new Vector2(sample.Pos.X, sample.Pos.Z);
            var key = ((int)MathF.Floor(rp.X / routeCell), (int)MathF.Floor(rp.Y / routeCell));
            if (!routeGrid.TryGetValue(key, out var bucket))
                routeGrid[key] = bucket = new List<Vector2>();
            bucket.Add(rp);
        }

        float NearestRouteDistXZ(float x, float z)
        {
            int cx = (int)MathF.Floor(x / routeCell);
            int cz = (int)MathF.Floor(z / routeCell);
            float bestSq = float.MaxValue;
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                if (!routeGrid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    float qx = bucket[i].X - x, qz = bucket[i].Y - z;
                    float d2 = qx * qx + qz * qz;
                    if (d2 < bestSq) bestSq = d2;
                }
            }
            return bestSq == float.MaxValue ? 999f : MathF.Sqrt(bestSq);
        }

        float PointSegmentDistSqXZ(Vector2 p, float ax, float az, float bx, float bz)
        {
            float abx = bx - ax, abz = bz - az;
            float apx = p.X - ax, apz = p.Y - az;
            float lenSq = abx * abx + abz * abz;
            float t = lenSq > 1e-8f ? Mathf.Clamp((apx * abx + apz * abz) / lenSq, 0f, 1f) : 0f;
            float dx = p.X - (ax + abx * t), dz = p.Y - (az + abz * t);
            return dx * dx + dz * dz;
        }

        float PointTriangleDistSqXZ(Vector2 p, Vector3 a, Vector3 b, Vector3 c)
        {
            float ax = a.X, az = a.Z, bx = b.X, bz = b.Z, cx = c.X, cz = c.Z;
            float v0x = bx - ax, v0z = bz - az;
            float v1x = cx - ax, v1z = cz - az;
            float den = v0x * v1z - v1x * v0z;
            if (Mathf.Abs(den) > 1e-7f)
            {
                float v2x = p.X - ax, v2z = p.Y - az;
                float u = (v2x * v1z - v1x * v2z) / den;
                float v = (v0x * v2z - v2x * v0z) / den;
                if (u >= -1e-4f && v >= -1e-4f && u + v <= 1.0001f) return 0f;
            }
            float ab = PointSegmentDistSqXZ(p, ax, az, bx, bz);
            float bc = PointSegmentDistSqXZ(p, bx, bz, cx, cz);
            float ca = PointSegmentDistSqXZ(p, cx, cz, ax, az);
            return Mathf.Min(ab, Mathf.Min(bc, ca));
        }

        float MinRouteDistToTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            float minX = Mathf.Min(a.X, Mathf.Min(b.X, c.X)) - routeKeepRadius;
            float maxX = Mathf.Max(a.X, Mathf.Max(b.X, c.X)) + routeKeepRadius;
            float minZ = Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z)) - routeKeepRadius;
            float maxZ = Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z)) + routeKeepRadius;
            int cx0 = (int)MathF.Floor(minX / routeCell);
            int cx1 = (int)MathF.Floor(maxX / routeCell);
            int cz0 = (int)MathF.Floor(minZ / routeCell);
            int cz1 = (int)MathF.Floor(maxZ / routeCell);
            float bestSq = float.MaxValue;
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!routeGrid.TryGetValue((cx, cz), out var bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    Vector2 rp = bucket[i];
                    if (rp.X < minX || rp.X > maxX || rp.Y < minZ || rp.Y > maxZ) continue;
                    float d2 = PointTriangleDistSqXZ(rp, a, b, c);
                    if (d2 < bestSq) bestSq = d2;
                }
            }
            float keepSq = routeKeepRadius * routeKeepRadius;
            return bestSq > keepSq ? routeKeepRadius + 1f : MathF.Sqrt(bestSq);
        }

        Color DuneShade(float h)
        {
            float shade = Mathf.Clamp(h / 30f, 0f, 1f);
            return sandTint.Lerp(st.RockColor, (1f - shade) * 0.46f).Lerp(crestTint, shade * 0.30f)
                .Darkened(0.02f * (1f - shade));
        }

        int totalTris = 0;
        int totalTrimmed = 0;
        for (int side = -1; side <= 1; side += 2)
        {
            var baseVerts = new Vector3[rings * vx];
            var baseNormals = new Vector3[rings * vx];
            var baseColors = new Color[rings * vx];
            var baseUvs = new Vector2[rings * vx];
            var rawHeights = new float[rings * vx];
            for (int ring = 0; ring < rings; ring++)
            {
                float s = s0 + (s1 - s0) * ring / (rings - 1);
                float alongS = Route.WrapS(s);
                for (int j = 0; j < vx; j++)
                {
                    float latBeyond = lats[j];
                    Vector3 p = RoadPoint(alongS, side * (halfW + latBeyond));
                    float rawH = NaturalTerrain.CanyonHeight(p, latBeyond);
                    if (ring == 0 || ring == rings - 1 || j == 0 || j == vx - 1) rawH = 0f;
                    float h = rawH;
                    if (h > 0.01f)
                    {
                        float roadDist = NearestRouteDistXZ(p.X, p.Z);
                        h *= Mathf.Clamp((roadDist - maskStart) / Mathf.Max(1f, maskEnd - maskStart), 0f, 1f);
                    }
                    int vi = ring * vx + j;
                    rawHeights[vi] = rawH;
                    baseVerts[vi] = new Vector3(p.X, -7.5f + h, p.Z);
                    baseColors[vi] = DuneShade(h);
                    baseUvs[vi] = new Vector2(p.X / 10f, p.Z / 10f);
                }
            }
            for (int ring = 0; ring < rings; ring++)
            {
                int rPrev = Mathf.Max(0, ring - 1), rNext = Mathf.Min(rings - 1, ring + 1);
                for (int j = 0; j < vx; j++)
                {
                    int jPrev = Mathf.Max(0, j - 1), jNext = Mathf.Min(vx - 1, j + 1);
                    Vector3 along = baseVerts[rNext * vx + j] - baseVerts[rPrev * vx + j];
                    Vector3 across = baseVerts[ring * vx + jNext] - baseVerts[ring * vx + jPrev];
                    Vector3 normal = along.Cross(across);
                    if (normal.Y < 0f) normal = -normal;
                    baseNormals[ring * vx + j] = normal.LengthSquared() > 1e-10f ? normal.Normalized() : Vector3.Up;
                }
            }

            var gridVerts = new DuneHillVertex[rings * vx];
            for (int i = 0; i < gridVerts.Length; i++)
            {
                gridVerts[i] = new DuneHillVertex
                {
                    Pos = baseVerts[i],
                    Normal = baseNormals[i],
                    Color = baseColors[i],
                    Uv = baseUvs[i],
                    RawHeight = rawHeights[i],
                };
            }

            var outVerts = new List<Vector3>(rings * vx * 3);
            var outNormals = new List<Vector3>(rings * vx * 3);
            var outColors = new List<Color>(rings * vx * 3);
            var outUvs = new List<Vector2>(rings * vx * 3);
            int trimmedTris = 0;

            void AppendTriangle(DuneHillVertex a, DuneHillVertex b, DuneHillVertex c)
            {
                outVerts.Add(a.Pos); outVerts.Add(b.Pos); outVerts.Add(c.Pos);
                outNormals.Add(a.Normal); outNormals.Add(b.Normal); outNormals.Add(c.Normal);
                outColors.Add(a.Color); outColors.Add(b.Color); outColors.Add(c.Color);
                outUvs.Add(a.Uv); outUvs.Add(b.Uv); outUvs.Add(c.Uv);
            }

            DuneHillVertex MidEdge(DuneHillVertex a, DuneHillVertex b)
            {
                float x = (a.Pos.X + b.Pos.X) * 0.5f;
                float z = (a.Pos.Z + b.Pos.Z) * 0.5f;
                float rawH = (a.RawHeight + b.RawHeight) * 0.5f;
                float roadDist = NearestRouteDistXZ(x, z);
                float mask = Mathf.Clamp((roadDist - maskStart) / Mathf.Max(1f, maskEnd - maskStart), 0f, 1f);
                float h = rawH * mask;
                Vector3 normal = a.Normal + b.Normal;
                return new DuneHillVertex
                {
                    Pos = new Vector3(x, -7.5f + h, z),
                    Normal = normal.LengthSquared() > 1e-8f ? normal.Normalized() : Vector3.Up,
                    Color = DuneShade(h),
                    Uv = (a.Uv + b.Uv) * 0.5f,
                    RawHeight = rawH,
                };
            }

            void EmitTriangle(DuneHillVertex a, DuneHillVertex b, DuneHillVertex c, int depth)
            {
                if (MinRouteDistToTriangle(a.Pos, b.Pos, c.Pos) > routeKeepRadius)
                {
                    AppendTriangle(a, b, c);
                    return;
                }
                if (depth >= maxSubdivDepth)
                {
                    trimmedTris++;
                    return;
                }
                DuneHillVertex ab = MidEdge(a, b);
                DuneHillVertex bc = MidEdge(b, c);
                DuneHillVertex ca = MidEdge(c, a);
                EmitTriangle(a, ab, ca, depth + 1);
                EmitTriangle(ab, b, bc, depth + 1);
                EmitTriangle(ca, bc, c, depth + 1);
                EmitTriangle(ab, bc, ca, depth + 1);
            }

            for (int ring = 0; ring < rings - 1; ring++)
            {
                for (int j = 0; j < vx - 1; j++)
                {
                    int a = ring * vx + j, b = (ring + 1) * vx + j, d = a + 1, c = b + 1;
                    EmitTriangle(gridVerts[a], gridVerts[b], gridVerts[d], 0);
                    EmitTriangle(gridVerts[b], gridVerts[c], gridVerts[d], 0);
                }
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = outVerts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = outNormals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = outColors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = outUvs.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var mi = new MeshInstance3D
            {
                Name = side < 0 ? $"DuneHillsLeft_{zone}" : $"DuneHillsRight_{zone}",
                Mesh = mesh,
                MaterialOverride = _terrainMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(mi);
            totalTris += outVerts.Count / 3;
            totalTrimmed += trimmedTris;
        }
        GD.Print($"[RaceWorld] dune hills zone={zone} span={s1 - s0:0}m tris={totalTris} trimmed={totalTrimmed}");
    }

    private void BuildCity(float s0, float s1, int zone)
    {
        var rng = new System.Random(Def.Seed + 400 + zone * 53);
        int districtIndex = Def.IsEndless ? CityDistrictIndexForZone(zone) : 0;
        CloudBayDistrict district = CloudBayDistricts.Get(districtIndex);
        var st = Def.IsEndless ? CloudBayDistricts.StyleFor(districtIndex) : GameData.Style(TrackTheme.City);
        HighPolyCityTowerKit.Warmup(false);
        if (Def.IsEndless) st.BuildingBody = district.FacadeTint;
        HighPolyCityTowerKit.SetDaylightMode(true,
            st.BuildingBody.Lerp(new Color("#e0d9ca"), 0.55f),
            st.WindowCool.Lerp(new Color("#9bbbd1"), 0.45f), 0.16f);
        float len = s1 - s0;
        int baseTowers = Def.IsEndless ? Mathf.Clamp((int)(len / 160f), 14, 26) : Mathf.Clamp((int)(len / 110f), 80, 150);
        int towers = Def.IsEndless
            ? Mathf.Clamp(Mathf.RoundToInt(baseTowers * district.TowerDensity * 1.18f), 10, 34)
            : baseTowers;
        float footprintScale = Def.IsEndless ? district.FootprintScale : 1f;
        int placed = 0;
        int nearPlaced = 0;
        int farPlaced = 0;
        for (int attempt = 0; attempt < towers * 4 && placed < towers; attempt++)
        {
            float s = s0 + (float)rng.NextDouble() * len;
            int side = rng.NextDouble() > 0.5 ? 1 : -1;
            // 塔楼退到街墙之后（64m 起），把 0–26m 的黄金街面留给连续街屋、行道树与街具。
            float latDist = 64f + (float)rng.NextDouble() * (46f + footprintScale * 20f);
            float lat = side * (Route.HalfWidth + latDist);
            Vector3 pos = RoadPoint(s, lat);
            int idx = Mathf.Clamp(Mathf.RoundToInt(Route.WrapS(s) / Route.Ds), 0, Route.Samples.Length - 1);
            float w = (14f + (float)rng.NextDouble() * 15f) * footprintScale;
            float d = (12.5f + (float)rng.NextDouble() * 12.5f) * footprintScale;
            float footprintRadius = Mathf.Sqrt(w * w + d * d) * 0.5f;
            // 以完整占地半径校验所有路段：不仅看中心点，避免大体量航站楼/仓库在回弯处压到邻路。
            if (MinRouteDistXZ(pos) < Route.HalfWidth + footprintRadius + 7f) continue;
            pos.Y = pos.Y - 0.06f + TerrainRiseAt(idx, pos, latDist, true, st);
            float h;
            if (Def.IsEndless)
            {
                float span = district.HeightMax - district.HeightMin;
                h = district.HeightMin + (float)rng.NextDouble() * span;
                if (rng.NextDouble() < district.TallChance)
                    h = district.HeightMax * (1.12f + (float)rng.NextDouble() * 0.38f);
            }
            else
            {
                h = 34f + (float)rng.NextDouble() * (rng.NextDouble() > 0.72 ? 150f : 82f);
            }
            float yaw = Mathf.Atan2(RoadTangent(s).X, RoadTangent(s).Z) + ((float)rng.NextDouble() - 0.5f) * 0.28f;
            bool near = latDist <= 94f && nearPlaced < 3;
            string profile = HighPolyCityTowerKit.Profiles[(placed + district.ProfileOffset) % HighPolyCityTowerKit.ProfileCount];
            MeshInstance3D? inst = HighPolyCityTowerKit.CreateTower(profile, near, pos, w, h, d, yaw, this, near);
            if (inst == null) continue;
            inst.VisibilityRangeEnd = near ? 520f : 1180f;
            inst.VisibilityRangeEndMargin = near ? 48f : 72f;
            inst.ExtraCullMargin = near ? 44f : 68f;
            if (near) nearPlaced++; else farPlaced++;
            placed++;
        }

        const float chunkSpan = 240f;
        int chunkCount = Mathf.Max(1, Mathf.CeilToInt(len / chunkSpan));
        var chunkBatches = new CityTowerKit.Batches?[chunkCount];
        var chunkRoots = new Node3D?[chunkCount];
        CityTowerKit.Batches BatchAt(float atS)
        {
            int ci = Mathf.Clamp((int)((atS - s0) / chunkSpan), 0, chunkCount - 1);
            if (chunkBatches[ci] == null)
            {
                chunkBatches[ci] = new CityTowerKit.Batches();
                float midS = Mathf.Clamp(s0 + (ci + 0.5f) * chunkSpan, s0, s1);
                Vector3 center = RoadPoint(midS, 0f);
                var root = new Node3D { Name = $"CityStreetChunk_{zone}_{ci}", Position = center };
                root.SetMeta("apex_stream_chunk", true);
                root.SetMeta("apex_stream_center", center);
                root.SetMeta("apex_layer", "near");
                root.SetMeta("apex_preload_radius", SceneLayerPolicy.SpatialKeepRadius);
                AddChild(root);
                chunkRoots[ci] = root;
            }
            return chunkBatches[ci]!;
        }

        int wallPlaced = 0;
        int wallIndex = 0;
        var streetBatches = new Dictionary<string, List<CityStreetfrontKit.InstanceSpec>>(StringComparer.Ordinal);
        if (Def.IsEndless)
        {
            // 无尽都会的近景街墙全部使用 APSF 高细节实体楼群（橱窗、招牌灯箱、雨棚、
            // 阳台、空调外机与屋顶机电均为真实几何），通过 MultiMesh 按 260m 空间格合批。
            CityStreetfrontKit.EnsureLoaded();
            CityStreetfrontKit.SetDaylight(1.06f, 0.42f, 0.72f, 0.80f, 0.52f);
            string[] residentialPool =
            {
                "residential_sage", "residential_cream", "residential_rose", "residential_grey",
                "residential_blue", "awning_brick", "awning_cream", "awning_brown",
                "izakaya_brick", "izakaya_cream", "izakaya_wood", "market_brick", "market_ochre",
                "residential_sand_tower", "residential_sage_tower", "residential_brick_tower",
            };
            string[] commercialPool =
            {
                "flagship_slate", "flagship_sand", "flagship_teal", "flagship_plaza",
                "flagship_crown", "flagship_indigo", "flagship_copper", "residential_brick_tower",
                "residential_sand_tower", "residential_sage_tower", "flagship_crown", "flagship_indigo",
            };
            string[] wallPool = district.TowerDensity >= 0.78f ? commercialPool : residentialPool;
            Color[] wallTints =
            {
                new(1.00f, 0.96f, 0.86f), new(1.00f, 0.82f, 0.68f), new(0.88f, 0.95f, 0.88f),
                new(0.88f, 0.93f, 1.00f), new(1.00f, 0.90f, 0.78f), new(0.94f, 0.88f, 0.96f),
            };
            var wallRng = new System.Random(Def.Seed + 1700 + zone * 97);
            float zoneMid = s0 + len * 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                float s = s0 + 42f + (side > 0 ? 2.4f : 0f);
                while (s < s1 - 18f)
                {
                    float width = 14.2f + (float)wallRng.NextDouble() * 5.8f;
                    float depth = 11.8f + (float)wallRng.NextDouble() * 3.6f;
                    float gap = 0.35f + (float)wallRng.NextDouble() * 0.85f;
                    bool nearGate = Mathf.Abs(s + width * 0.5f - zoneMid) < width * 0.5f + 31f;
                    bool nearStart = s < 142f;
                    bool insideTunnel = false;
                    for (int ti = 0; ti < Tunnels.Count; ti++)
                    {
                        if (s + width > Tunnels[ti].S0 - 18f && s < Tunnels[ti].S1 + 18f) { insideTunnel = true; break; }
                    }
                    if (nearGate || nearStart || insideTunnel)
                    {
                        s += width + gap;
                        continue;
                    }
                    float setback = 6.2f + (float)wallRng.NextDouble() * 2.4f;
                    float lat = side * (Route.HalfWidth + 6.2f + setback + depth * 0.5f);
                    Vector3 tangent = RoadTangent(s + width * 0.5f);
                    Vector3 center = RoadPoint(s + width * 0.5f, lat);
                    float faceYaw = MathF.Atan2(-tangent.Z * side, tangent.X * side);
                    bool cornersClear = true;
                    for (int ix = -1; ix <= 1 && cornersClear; ix++)
                    {
                        for (int iz = -1; iz <= 1; iz++)
                        {
                            float lx = ix * width * 0.5f;
                            float lz = iz * depth * 0.5f;
                            Vector3 check = new(
                                center.X + lx * Mathf.Cos(faceYaw) + lz * Mathf.Sin(faceYaw),
                                center.Y,
                                center.Z - lx * Mathf.Sin(faceYaw) + lz * Mathf.Cos(faceYaw));
                            if (MinRouteDistXZ(check) < Route.HalfWidth + 5.6f)
                            {
                                cornersClear = false;
                                break;
                            }
                        }
                    }
                    if (!cornersClear)
                    {
                        s += width + gap;
                        continue;
                    }
                    string variant = wallPool[(wallIndex + rng.Next(wallPool.Length)) % wallPool.Length];
                    float height = variant switch
                    {
                        "flagship_indigo" => 44.5f,
                        "residential_brick_tower" => 42f,
                        "flagship_crown" => 36f,
                        "flagship_copper" => 31f,
                        "residential_sand_tower" => 33f,
                        "residential_sage_tower" => 29f,
                        "residential_rose" => 24.5f,
                        "flagship_teal" => 20f,
                        "flagship_slate" or "flagship_sand" => 16f,
                        "flagship_plaza" => 15f,
                        "awning_brown" or "awning_cream" or "awning_brick" => 12.2f,
                        "izakaya_wood" or "izakaya_brick" or "izakaya_cream" => 11.2f,
                        "market_slate" or "market_brick" or "market_ochre" => 8.8f,
                        _ => 20f,
                    };
                    height *= 0.94f + (float)wallRng.NextDouble() * 0.13f;
                    int idx = Mathf.Clamp(Mathf.RoundToInt(Route.WrapS(s + width * 0.5f) / Route.Ds), 0, Route.Samples.Length - 1);
                    center.Y = center.Y - 0.14f + TerrainRiseAt(idx, center, Route.HalfWidth + 6.2f + setback + depth * 0.5f, true, st);
                    Basis rot = Basis.FromEuler(new Vector3(0f, faceYaw, 0f));
                    Basis wallBasis = new(rot.X * width, rot.Y * height, rot.Z * depth);
                    Transform3D wallTransform = new(wallBasis, center);
                    Color tint = wallTints[(wallIndex * 7 + zone * 3) % wallTints.Length]
                        .Lerp(district.FacadeTint, 0.22f);
                    if (!streetBatches.TryGetValue(variant, out List<CityStreetfrontKit.InstanceSpec>? specs))
                        streetBatches[variant] = specs = new List<CityStreetfrontKit.InstanceSpec>();
                    specs.Add(new CityStreetfrontKit.InstanceSpec(wallTransform, tint));
                    wallIndex++;
                    wallPlaced++;
                    s += width + gap;
                }
            }
            const float streetCell = 260f;
            int streetNodes = 0;
            foreach (KeyValuePair<string, List<CityStreetfrontKit.InstanceSpec>> kv in streetBatches)
            {
                var cells = new Dictionary<(int X, int Z), List<CityStreetfrontKit.InstanceSpec>>();
                foreach (CityStreetfrontKit.InstanceSpec spec in kv.Value)
                {
                    Vector3 origin = spec.Transform.Origin;
                    var cell = ((int)MathF.Floor(origin.X / streetCell), (int)MathF.Floor(origin.Z / streetCell));
                    if (!cells.TryGetValue(cell, out List<CityStreetfrontKit.InstanceSpec>? bucket))
                        cells[cell] = bucket = new List<CityStreetfrontKit.InstanceSpec>();
                    bucket.Add(spec);
                }
                foreach (KeyValuePair<(int X, int Z), List<CityStreetfrontKit.InstanceSpec>> cell in cells)
                {
                    CityStreetfrontKit.CreateBatch(kv.Key, cell.Value, this,
                        $"EndlessStreet_{zone}_{kv.Key}_{cell.Key.X}_{cell.Key.Z}", 460f, true);
                    streetNodes++;
                }
            }
            GD.Print($"[RaceWorld] endless streetfront high-poly zone={zone} instances={wallPlaced} variants={streetBatches.Count} multimeshNodes={streetNodes}");
        }

        // 街灯与道路设施：按片区密度布置，老城/港区用暖钠灯，商务带用冷白灯。
        float lampStep = 56f / Mathf.Max(0.55f, district.StreetLampDensity);
        for (float s = s0 + 20f; s < s1; s += lampStep)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                CityTowerKit.Batches batch = BatchAt(s);
                MeshBatch lampBatch = district.WarmLamps ? batch.NeonA : batch.Cool;
                Vector3 basePos = RoadPoint(s + side * 10f, side * (Route.HalfWidth + 4.2f));
                Vector3 right = RoadRight(s);
                Vector3 inward = -right * side;
                float yaw = Mathf.Atan2(RoadTangent(s).X, RoadTangent(s).Z);
                batch.Furniture.Cylinder(basePos, 0.14f, 0.08f, 7.2f, 7, new Color("#1d2432"), 0f, false);
                batch.Furniture.Box(basePos + Vector3.Up * 7.05f + inward * 1.15f, new Vector3(2.6f, 0.14f, 0.16f), new Color("#1d2432"), yaw);
                lampBatch.Box(basePos + Vector3.Up * 6.94f + inward * 2.1f, new Vector3(0.7f, 0.12f, 0.42f), Colors.White, yaw);
            }
        }

        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/city/street_lamp_02/street_lamp_02_1k.gltf",
            Def.IsEndless ? Mathf.RoundToInt(46f * district.StreetLampDensity) : 72,
            new Vector3(1f, 8.2f, 1f), zone, 7.2f, 0.12f, useFixedHeight: true,
            visibilityEnd: 390f, castShadow: false);
        PlacePolyHavenNearStations(s0, s1, "res://assets/nature/city/planter_box_02/planter_box_02_1k.gltf",
            Def.IsEndless ? Mathf.RoundToInt(44f * district.FurnitureDensity) : 96,
            new Vector3(2.3f, 1.1f, 1.1f), zone, 5.6f, 0.28f,
            visibilityEnd: 360f, castShadow: false);
        if (Def.IsEndless)
        {
            // 近景行道树：沿用云湾都会同源的扫描树 + 预烘焙 LOD + MultiMesh 分块；只近档投影，
            // 远档切到树冠替身，用实例化合批换取浓密而不拖垮帧率。
            var treeSpecs = new List<CityTreeKit.TreeSpec>();
            var treeRng = new System.Random(Def.Seed + 2300 + zone * 31);
            int perSide = 70 + district.TreeCount * 2;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < perSide; i++)
                {
                    float s = s0 + ((i + 0.2f + (float)treeRng.NextDouble() * 0.6f) / perSide) * len;
                    if (s < 135f) continue;
                    if (Mathf.Abs(s - (s0 + len * 0.5f)) < 30f) continue;
                    bool inTunnel = false;
                    for (int ti = 0; ti < Tunnels.Count; ti++)
                        if (s > Tunnels[ti].S0 - 12f && s < Tunnels[ti].S1 + 12f) { inTunnel = true; break; }
                    if (inTunnel) continue;
                    float latDist = 6.65f + (float)treeRng.NextDouble() * 1.9f;
                    Vector3 pos = RoadPoint(s, side * (Route.HalfWidth + latDist));
                    if (MinRouteDistXZ(pos) < Route.HalfWidth + 5.9f) continue;
                    int tidx = Mathf.Clamp(Mathf.RoundToInt(Route.WrapS(s) / Route.Ds), 0, Route.Samples.Length - 1);
                    float y = pos.Y - 0.10f + TerrainRiseAt(tidx, pos, latDist, true, st);
                    CityTreeKit.TreeSpecies species = treeRng.NextDouble() < 0.74 ? CityTreeKit.TreeSpecies.Oak : CityTreeKit.TreeSpecies.Aspen;
                    treeSpecs.Add(new CityTreeKit.TreeSpec(
                        new Vector3(pos.X, y, pos.Z),
                        7.6f + (float)treeRng.NextDouble() * 3.2f,
                        2.75f + (float)treeRng.NextDouble() * 0.95f,
                        (float)treeRng.NextDouble() * Mathf.Tau,
                        species, treeRng.Next(2)));
                }
            }
            CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, treeSpecs, this);
        }
        // 写实街区招牌：按片区真实业态配置，不出现霓虹赛博词。
        string[] brands = Def.IsEndless
            ? district.SignBrands
            : new[] { "云湾银行", "海港书店", "白鹭酒店", "梧桐咖啡", "南站百货", "云湾日报", "西岸公寓", "滨水邮局" };
        int signCount = Def.IsEndless ? Mathf.RoundToInt(12f * district.FurnitureDensity) : 22;
        for (int i = 0; i < signCount; i++)
        {
            float s = Mathf.Lerp(s0 + 55f, s1 - 55f, (i + 0.35f) / signCount);
            int side = i % 2 == 0 ? 1 : -1;
            Vector3 tan = RoadTangent(s);
            Vector3 right = RoadRight(s);
            float yaw = Mathf.Atan2(-tan.X, -tan.Z);
            float latDist = 9.6f + (i % 3) * 0.35f;
            Vector3 ground = RoadPoint(s, side * (Route.HalfWidth + latDist));
            int sampleIdx = Mathf.Clamp(Mathf.RoundToInt(Route.WrapS(s) / Route.Ds), 0, Route.Samples.Length - 1);
            ground.Y = ground.Y - 0.06f + TerrainRiseAt(sampleIdx, ground, latDist, true, st);
            float signH = 6.8f + (i % 4) * 1.7f;
            Vector3 p = ground + Vector3.Up * signH;
            float yawBeam = Mathf.Atan2(tan.X, tan.Z);
            // 从地面落到招牌的钢柱与横梁，不再出现悬空发光条。
            CityTowerKit.Batches signBatch = BatchAt(s);
            signBatch.Furniture.Box(ground + right * side * 0.35f + Vector3.Up * (signH * 0.48f),
                new Vector3(0.24f, signH, 0.24f), new Color("#283247"), yawBeam);
            signBatch.Furniture.Box(p - Vector3.Up * 1.05f, new Vector3(4.8f, 0.18f, 0.28f), new Color("#263147"), yaw);
            signBatch.Body.Box(p, new Vector3(4.5f, 1.85f, 0.26f), new Color("#101728"), yaw);
            var edge = i % 2 == 0 ? signBatch.NeonA : signBatch.NeonB;
            edge.Box(p + Vector3.Up * 0.96f, new Vector3(4.65f, 0.08f, 0.12f), Colors.White, yaw);
            edge.Box(p - Vector3.Up * 0.96f, new Vector3(4.65f, 0.08f, 0.12f), Colors.White, yaw);
            var label = new Label3D
            {
                Text = brands[i % brands.Length],
                Font = LabelFont,
                FontSize = 110,
                PixelSize = 0.0145f,
                Modulate = i % 2 == 0 ? new Color("#f4d5a8") : new Color("#dbe6ea"),
                OutlineSize = 16,
                OutlineModulate = new Color(0.02f, 0.02f, 0.05f, 0.9f),
                Position = p - tan * 0.17f,
                Rotation = new Vector3(0f, yaw, 0f),
            };
            int chunkIndex = Mathf.Clamp((int)((s - s0) / chunkSpan), 0, chunkCount - 1);
            chunkRoots[chunkIndex]?.AddChild(label);
        }
        for (int ci = 0; ci < chunkCount; ci++)
        {
            if (chunkBatches[ci] == null) continue;
            chunkBatches[ci]!.Commit(chunkRoots[ci]!, zone * 100 + ci, st);
        }
        GD.Print($"[RaceWorld] city high-poly zone={zone} district={district.Name} towers={placed} near={nearPlaced} far={farPlaced} " +
                 $"streetwall={wallPlaced} chunks={chunkCount} nearTarget={HighPolyCityTowerKit.NearTargetTriangles} farTarget={HighPolyCityTowerKit.FarTargetTriangles}");
    }

    private static void AddFacadeWindow(MeshBatch batch, Vector3 center, Vector3 axis, Vector3 normal, float width, float height, float yaw)
    {
        Vector3 a = center - axis * (width * 0.5f) - Vector3.Up * (height * 0.5f);
        Vector3 b = center + axis * (width * 0.5f) - Vector3.Up * (height * 0.5f);
        Vector3 c = center + axis * (width * 0.5f) + Vector3.Up * (height * 0.5f);
        Vector3 d = center - axis * (width * 0.5f) + Vector3.Up * (height * 0.5f);
        batch.Quad(a, b, c, d, Colors.White, normal);
    }

    private void PlacePolyHavenNearStations(float s0, float s1, string resPath, int count, Vector3 targetSize, int zone,
        float minClearance, float extraFromStations = 0f, bool useFixedHeight = false,
        float visibilityEnd = 0f, bool castShadow = true, bool heroCorridor = true)
    {
        var rng = new System.Random(Def.Seed + 700 + zone * 59 + resPath.Length);
        float span = s1 - s0;
        count = Mathf.Max(1, Mathf.RoundToInt((float)count * RenderQuality.PropDensityScale));
        int placed = 0;
        bool flat = StyleAt((s0 + s1) * 0.5f).Theme == TrackTheme.City;
        // 起点前后 360m 是玩家对画质的第一印象：把一部分密度集中到发车走廊，
        // 其余按路线均匀铺开，避免整张图只有发车点孤零零几棵小树。
        // 起跑走廊只保留少量额外配额，其余全部按弧长分层抖动铺满整条路线，避免“起步很密、后面秃掉”。
        int heroQuota = heroCorridor ? Mathf.Min(count / 24, 10) : 0;
        float heroSpan = Mathf.Min(span - 8f, 360f);
        int regularCount = Mathf.Max(1, count - heroQuota);
        for (int attempt = 0; attempt < count * 5 && placed < count; attempt++)
        {
            float s;
            if (placed < heroQuota)
            {
                float slot = (placed + 0.15f + (float)rng.NextDouble() * 0.7f) / Mathf.Max(1, heroQuota);
                s = s0 + 10f + slot * Mathf.Max(12f, heroSpan - 10f);
            }
            else
            {
                int slot = placed - heroQuota;
                float u = Mathf.Clamp((slot + 0.1f + (float)rng.NextDouble() * 0.8f) / regularCount, 0f, 1f);
                s = s0 + u * span;
            }
            int side = ((placed + (placed >= heroQuota ? rng.Next(2) : 0)) % 2 == 0) ? -1 : 1;
            float latDist = Mathf.Clamp(minClearance + extraFromStations + (float)rng.NextDouble() * 9f, 3.45f, 62f);
            float lat = side * (Route.HalfWidth + latDist);
            Vector3 pos = RoadPoint(s, lat);
            if (MinRouteDistXZ(pos) < Route.HalfWidth + Mathf.Min(minClearance * 0.72f, latDist - 1.2f)) continue;
            var inst = RuntimeAssets.InstantiateFitted(resPath, targetSize, useFixedHeight, rng.Next(29));
            if (inst == null) continue;
            s = Route.WrapS(s);
            if (s > 22f && s < 97f && latDist < 21.5f)
            {
                latDist = 21.5f + (float)rng.NextDouble() * 3f;
                lat = side * (Route.HalfWidth + latDist);
                pos = RoadPoint(s, lat);
            }
            int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, Route.Samples.Length - 1);
            ThemeStyle st = StyleAt(s);
            float groundRise = TerrainRiseAt(idx, pos, latDist, flat, st);
            float sink = IsRoadsideTreeAsset(resPath) ? .12f : resPath.Contains("boulder") ? targetSize.Y * .23f : Mathf.Min(.08f, targetSize.Y * .04f);
            inst.Position = new Vector3(pos.X, pos.Y - 0.06f + groundRise - sink, pos.Z);
            inst.Rotation = new Vector3(0f, Mathf.Atan2(RoadTangent(s).X, RoadTangent(s).Z) + (float)rng.NextDouble() * Tau, 0f);
            if (IsRoadsideTreeAsset(resPath))
                inst.SetMeta("apex_street_tree", true);
            ApplyAssetRenderRange(inst, visibilityEnd, castShadow);
            AddChild(inst);
            placed++;
        }
    }

    private static bool IsRoadsideTreeAsset(string resPath)
    {
        return resPath.Contains("/fir_sapling", StringComparison.OrdinalIgnoreCase)
               || resPath.Contains("/pine_sapling", StringComparison.OrdinalIgnoreCase)
               || resPath.Contains("/island_tree", StringComparison.OrdinalIgnoreCase)
               || resPath.Contains("/quiver_tree", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyAssetRenderRange(Node node, float visibilityEnd, bool castShadow)
    {
        var root = node as Node3D;
        if (root != null && visibilityEnd > 0f)
        {
            root.SetMeta("apex_stream_chunk", true);
            root.SetMeta("apex_stream_center", root.Position);
            root.SetMeta("apex_layer", "near");
            root.SetMeta("apex_preload_radius", Mathf.Max(460f, visibilityEnd));
        }
        ApplyAssetRenderRangeRecursive(node, visibilityEnd, castShadow);
    }

    private static void ApplyAssetRenderRangeRecursive(Node node, float visibilityEnd, bool castShadow)
    {
        if (node is GeometryInstance3D gi)
        {
            gi.CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            if (visibilityEnd > 0f)
            {
                float range = SceneLayerPolicy.ActorVisibility(visibilityEnd);
                gi.VisibilityRangeEnd = range;
                gi.VisibilityRangeEndMargin = 0f;
                gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
                gi.ExtraCullMargin = 24f;
            }
        }
        foreach (Node child in node.GetChildren())
            ApplyAssetRenderRangeRecursive(child, visibilityEnd, castShadow);
    }

    /* ------------------------------------------------------------------ */
    /* 起点门架与检查点                                                     */
    /* ------------------------------------------------------------------ */

    private static Font LabelFont => AppFonts.Display;

    private void BuildGates()
    {
        Gates = CheckpointGateKit.BuildAll(this, Def, Route, CurrentStyle, StyleAt);
        foreach (CheckpointGate gate in Gates) ApplyGeometryRange(gate, 420f, 40f);
        if (UsesCityVisionCity) _cityVision?.AuditCheckpointGates(Gates);
    }

    private void BuildRoadsideDressing()
    {
        var gateInfos = new List<CheckpointGateInfo>(Gates.Count);
        foreach (CheckpointGate gate in Gates) gateInfos.Add(gate.Info);
        // 云湾都会使用城市自身的真实路灯/路牌/街具体系，避免通用路标与街景重叠。
        Roadside = UsesCityVisionCity || Def.IsWorld
            ? new List<Node3D>()
            : RoadsideKit.BuildAll(this, Route, Def, CurrentStyle, gateInfos);

        var grid = new MeshBatch();

        float startWidth = Route.HalfWidthAt(4f);
        // 起跑格纹带，铺在发车线前方路面。
        for (int row = 0; row < 2; row++)
        {
            const int cells = 24;
            for (int c = 0; c < cells; c++)
            {
                float lat = Mathf.Lerp(-(startWidth - 0.35f), startWidth - 0.35f, (c + 0.5f) / cells);
                float s = 3.55f + row * 0.66f;
                Vector3 p = RoadPoint(s, lat, 0.065f);
                float yaw = Mathf.Atan2(RoadTangent(s).X, RoadTangent(s).Z);
                Color col = ((c + row) % 2 == 0) ? new Color("#f1f2ee") : new Color("#080b11");
                grid.Box(p, new Vector3((startWidth * 2f - 0.65f) / cells, 0.025f, 0.64f), col, yaw);
            }
        }
        grid.Commit(this, "StartGridChecker", MeshBatch.VertexColorMaterial(0.5f), false);
    }

    private Aabb RouteBounds()
    {
        Vector3 min = Route.Samples[0].Pos, max = min;
        foreach (var s in Route.Samples)
        {
            min = min.Min(s.Pos);
            max = max.Max(s.Pos);
        }
        return new Aabb(min, max - min);
    }

    private static float Hash01(int v)
    {
        unchecked
        {
            uint x = (uint)v * 747796405u + 2891336453u;
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFFFFu) / 16777215f;
        }
    }
}

public enum RenderQualityMode
{
    Balanced,
    HarbourNight,
    Showcase,
    MultiplayerLite,
}

/// <summary>
/// 香港夜景单独降低渲染开销：大厅/单人使用均衡档，截图与展示可选择最高档，
/// 联机可启用低功耗高帧率裁切。只调整解析度、阴影和实例密度，不替换高模资产，也不裁掉远景轮廓。
/// </summary>
public static class RenderQuality
{
    public static RenderQualityMode Mode { get; private set; } = RenderQualityMode.Balanced;
    private static bool _endlessSoloCity;
    public static bool IsShowcase => Mode == RenderQualityMode.Showcase;
    public static bool IsMultiplayerLite => Mode == RenderQualityMode.MultiplayerLite;

    public static float SceneScale => Mode switch
    {
        RenderQualityMode.HarbourNight => 1f,
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => _endlessSoloCity ? 0.72f : 0.55f,
        _ => 0.90f,
    };
    public static float OutdoorShadowDistance => Mode switch
    {
        RenderQualityMode.Showcase => 150f,
        RenderQualityMode.MultiplayerLite => 64f,
        _ => 90f,
    };
    public const float LobbyShadowDistance = 30f;
    public const float CityCrownChance = 0.06f;
    public static float PropDensityScale => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 0.38f,
        _ => 0.45f,
    };
    public static float MidgroundSpacingScale => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 2.95f,
        _ => 2.4f,
    };
    public static float MidgroundVisibilityScale => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 0.58f,
        _ => 0.90f,
    };
    public static float MidgroundDensityRelief => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 1.22f,
        _ => 1.0f,
    };
    public static float FarDensityScale => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 0.86f,
        _ => 1.0f,
    };
    public static float CrowdDensityScale => Mode switch
    {
        RenderQualityMode.Showcase => 1.0f,
        RenderQualityMode.MultiplayerLite => 0.70f,
        _ => 1.0f,
    };

    public static void SetMode(RenderQualityMode mode) => Mode = mode;

    public static void SetEndlessSoloCity(bool enabled) => _endlessSoloCity = enabled;

    public static void SetMultiplayerLite(bool enabled, bool showcaseRequested = false)
    {
        Mode = showcaseRequested
            ? RenderQualityMode.Showcase
            : (enabled ? RenderQualityMode.MultiplayerLite : RenderQualityMode.Balanced);
    }

    public static void ApplyViewport(Viewport viewport)
    {
        if (viewport == null) return;
        viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        viewport.Scaling3DScale = SceneScale;
        viewport.Msaa3D = Mode switch
        {
            RenderQualityMode.Showcase => Viewport.Msaa.Msaa4X,
            RenderQualityMode.MultiplayerLite => Viewport.Msaa.Disabled,
            _ => Viewport.Msaa.Msaa2X,
        };
        viewport.ScreenSpaceAA = SceneScale >= .89f ? Viewport.ScreenSpaceAAEnum.Disabled : Viewport.ScreenSpaceAAEnum.Fxaa;
        viewport.UseDebanding = true;
        viewport.TextureMipmapBias = Mode == RenderQualityMode.HarbourNight ? -.32f : 0f;
        RenderingServer.ViewportSetAnisotropicFilteringLevel(
            viewport.GetViewportRid(),
            Mode is RenderQualityMode.Showcase or RenderQualityMode.HarbourNight
                ? RenderingServer.ViewportAnisotropicFiltering.Anisotropy8X
                : RenderingServer.ViewportAnisotropicFiltering.Anisotropy4X);
        RenderingServer.DirectionalShadowAtlasSetSize(
            Mode == RenderQualityMode.Showcase ? 4096 : (Mode == RenderQualityMode.MultiplayerLite ? 1024 : 2048), false);
        RenderingServer.ShadowQuality shadowQuality = Mode == RenderQualityMode.Showcase
            ? RenderingServer.ShadowQuality.SoftHigh
            : RenderingServer.ShadowQuality.SoftLow;
        RenderingServer.DirectionalSoftShadowFilterSetQuality(shadowQuality);
        RenderingServer.PositionalSoftShadowFilterSetQuality(shadowQuality);
    }

    public static void ApplyEnvironment(Godot.Environment environment)
    {
        environment.SsaoEnabled = Mode == RenderQualityMode.Showcase;
        environment.SsrEnabled = Mode == RenderQualityMode.Showcase;
        if (Mode == RenderQualityMode.Showcase)
        {
            environment.SsaoIntensity = 1.9f;
            environment.SsaoRadius = 1.45f;
            environment.SsrMaxSteps = 72;
            environment.SsrFadeIn = 0.12f;
            environment.SsrFadeOut = 4.0f;
        }
        environment.VolumetricFogEnabled = false;
        environment.FogEnabled = true;
    }
}
