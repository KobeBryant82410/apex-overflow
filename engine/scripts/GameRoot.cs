using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// Godot 4.8 原生主入口：车库大厅、五条赛道选择、四台高模载具、驾驶 HUD、无尽模式、淡出淡入转场与 CLI 验收。
/// </summary>
public sealed partial class GameRoot : Node3D
{
    private enum RootScreen { Lobby, Racing, Results }
    private RootScreen _screen = RootScreen.Lobby;

    private TrackDef _selectedTrack = GameData.Tracks[0];
    private VehicleDef _selectedVehicle = GameData.Vehicles[0];

    private bool _autoDrive;
    private float _timeScale = 1f;
    private int _captureFrame = -1;
    private ulong _previousCaptureTick;
    private readonly List<double> _frameTimes = new();
    private string _screenshotPath = "";
    private bool _raceArgs;
    private bool _openSettingsAtStart;
    private bool _openGalleryAtStart;
    private bool _showcaseQuality;
    private bool? _liteOverride;
    private bool _crowdQaCam;
    private float _startS = -1f;
    private int _weatherVariant = -1;
    private int _frameCounter;
    private ulong _captureStartUsec;
    private int _captureStartFrame;
    private ulong _totalCaptureStartUsec;
    private int _totalCaptureStartFrame;
    private ulong _diagLastUsec;

    private Node3D? _lobbyRoot;
    private Node3D? _turntable;
    private VehicleVisual? _lobbyVehicle;
    private Camera3D _camera = null!;
    private WorldEnvironment? _lobbyEnv;
    private Godot.Environment? _lobbyEnvironment;
    private ProceduralSkyMaterial? _lobbySky;
    private DirectionalLight3D? _lobbyKey;
    private OmniLight3D? _lobbyCyan;
    private OmniLight3D? _lobbyPink;
    private StandardMaterial3D? _lobbyGlowA;
    private StandardMaterial3D? _lobbyGlowB;

    private RaceWorld? _world;
    private IEnumerator<string>? _raceLoad;
    private Label _loadStatus = null!;
    private ulong _loadStart;
    private VehiclePhysics? _physics;
    private VehicleVisual? _raceVehicle;
    private RaceOpponent? _opponent;
    private GameAudio _audio = null!;
    private GameMusic _gameMusic = null!;
    private SpotLight3D? _headlightL;
    private SpotLight3D? _headlightR;
    private Node3D? _nitroOuterL, _nitroOuterR, _nitroInnerL, _nitroInnerR;
    private StandardMaterial3D? _nitroOuterMat, _nitroInnerMat;
    private OmniLight3D? _nitroLight;
    private bool _nitroWasReady;
    private bool _nitroWasActive;
    private int _lastNitroTriggers;
    private int _lastJumpLandings;
    private int _lastSpeedPadTriggers;
    private bool _autoNitro;
    private float _raceTime;
    private bool _soloLaunchCounting;
    private float _soloLaunchRemaining;
    private float _soloLaunchGoRemaining;
    private float _soloLaunchDuration = NetworkRaceSession.CountdownSeconds;
    private int _soloLaunchBeeps;
    private bool _retryLaunch;
    private float _finishCeremonyRemaining;
    private string _pendingResultTitle = "";
    private bool _pendingResultFuelOut;
    private bool _finalStretchAnnounced;
    private float _runTopSpeedKph;
    private int _nextGateIndex;
    private float _prevRaceS;
    private float _playerRaceS;
    private float _playerFinishTime;
    private bool _paused;
    private bool _leftStart;
    private int _lastZone = -1;
    private int _lastTunnelIndex = -1;
    private float _toastTimer;
    private float _camFov = 58f;
    private float _impactShake;
    private bool _settingsOpen;
    private bool _settingsFromPause;
    private bool _updatingSettings;
    private float _steerSensitivity = 1f;
    private int? _workshopForcedSeed;
    private int? _workshopForcedTheme;
    private bool _workshopRolled;
    private bool _workshopVisited;
    private bool _forceQuit;
    private bool _trayHidden;
    private bool _trayAvailable;
    private int _trayIndicatorId = -1;
    private Rid _trayMenu;

    private float _fadeAlpha;
    private int _fadePhase;
    private Action? _fadeMidAction;
    private ColorRect _fadeRect = null!;

    private Font _font = null!;
    private Font _fontBold = null!;
    private Font _fontDisplay = null!;
    private Font _fontNumeric = null!;
    private CanvasLayer _uiLayer = null!;
    private Control _uiRoot = null!;
    private Control _lobbyUi = null!;
    private Control _hud = null!;
    private Button _hudPauseButton = null!;
    private Control _pausePanel = null!;
    private Control _resultsPanel = null!;
    private Control _settingsScrim = null!;
    private Control _settingsPanel = null!;
    private HSlider _volumeSlider = null!;
    private HSlider _musicVolumeSlider = null!;
    private HSlider _sensitivitySlider = null!;
    private HSlider _aiSpeedSlider = null!;
    private Label _lblVolumeValue = null!;
    private Label _lblMusicVolumeValue = null!;
    private Label _lblSensitivityValue = null!;
    private Label _lblAiSpeedValue = null!;
    private Label _lblWeatherValue = null!;
    private Label _lblMusicInfo = null!;
    private Button _btnMusicToggle = null!;
    private Button _btnItemMode = null!;
    private Button _btnHongKongSettings = null!;
    private SettingsToggleButton _btnMultiplayerLite = null!;
    private Label _lblHongKongSettingTitle = null!;
    private Label _lblHongKongSettingDetail = null!;
    private SettingsSliderPaint _volumeRail = null!;
    private SettingsSliderPaint _musicVolumeRail = null!;
    private SettingsSliderPaint _sensitivityRail = null!;
    private SettingsSliderPaint _aiSpeedRail = null!;
    private SettingsWheelSelector _musicWheel = null!;
    private SettingsWheelSelector _weatherWheel = null!;
    private SettingsWheelSelector _aiCountWheel = null!;
    private readonly SettingsWheelSelector[] _aiVehicleWheels = new SettingsWheelSelector[PlayerProfile.AiSlotCount];
    private readonly SettingsWheelSelector[] _aiStrategyWheels = new SettingsWheelSelector[PlayerProfile.AiSlotCount];
    private readonly Label[] _aiDriverLabels = new Label[PlayerProfile.AiSlotCount];
    private Label _lblAiCountValue = null!;
    private Label _lblPbHome = null!;
    private Label _lblPbSummary = null!;
    private Button _btnSettingsReturnLobby = null!;
    private readonly List<Button> _trackButtons = new();
    private readonly List<Button> _vehicleButtons = new();
    private readonly List<TrackCardView> _trackCards = new();
    private readonly List<VehicleCardView> _vehicleCards = new();
    private readonly List<ColorRect> _trackMetricBars = new();
    private LobbyBackdrop _lobbyBackdrop = null!;
    private LobbyRoutePreview _lobbyTrackPreview = null!;
    private LobbyStatBars _lobbyVehStats = null!;
    private ColorRect _lobbyInfoAccent = null!;
    private Label _lblLobbyLive = null!;
    private Label _lblTrackBadge = null!, _lblTrackName = null!, _lblTrackDesc = null!, _lblTrackTags = null!;
    private Label _lblVehName = null!, _lblVehMeta = null!, _lblVehTagline = null!, _lblVehTris = null!, _lblVehRatings = null!, _lblVehSource = null!;
    private Button _startBtn = null!;
    private Label _hudTime = null!, _hudMode = null!;
    private Label _hudPosition = null!, _hudRivalName = null!, _hudRivalGap = null!, _hudCarCount = null!;
    private Panel _hudPosPanel = null!;
    private HudStandingsWidget _hudStandings = null!;
    private int _hudCarCountValue = -1;
    private Label _hudSpeed = null!, _hudGear = null!, _hudRpm = null!, _hudFuel = null!, _hudProgress = null!;
    private Label _nitroBrand = null!, _nitroMsg = null!, _nitroKey = null!;
    private Panel _nitroPanel = null!, _nitroBadge = null!, _nitroKeyBg = null!;
    private StyleBoxFlat _nitroPanelStyle = null!, _nitroBadgeStyle = null!, _nitroKeyStyle = null!;
    private ColorRect _nitroFill = null!, _nitroTip = null!;
    private Label _hudToast = null!;
    private Label _finishBanner = null!;
    private Label _finishBannerTime = null!;
    private ColorRect _fuelFill = null!, _rpmFill = null!, _progressFill = null!;
    private TrackMinimap _minimap = null!;
    private Label _resultsTitle = null!, _resultsBody = null!;
    private Button _resultsRestartButton = null!;
    private Label _pauseTitle = null!, _pauseSubtitle = null!;
    private Button _pauseRestartButton = null!;
    private Label _pauseTrackTitle = null!, _pauseMasterVolumeValue = null!, _pauseMusicVolumeValue = null!;
    private Button _pauseMusicToggle = null!;
    private HSlider _pauseMasterVolumeSlider = null!, _pauseMusicVolumeSlider = null!;
    private SettingsSliderPaint _pauseMasterVolumeRail = null!, _pauseMusicVolumeRail = null!;
    private Color _accentA = new("#56dff5");
    private Color _accentB = new("#ff54ad");

    private sealed class TrackCardView
    {
        public Button Button = null!;
        public ColorRect AccentBar = null!;
        public Label Index = null!, Region = null!, Name = null!, Spec = null!, Mode = null!, CarLabel = null!;
        public Label Best = null!;
        public LobbyRoutePreview Route = null!;
        public LobbyCarGlyph Car = null!;
    }

    private sealed class VehicleCardView
    {
        public Button Button = null!;
        public ColorRect AccentBar = null!;
        public Label Index = null!, Name = null!, ClassName = null!;
        public LobbyCarGlyph Glyph = null!;
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length == 0 && GetWindow().Mode == Window.ModeEnum.Windowed)
            GetWindow().Mode = Window.ModeEnum.Maximized;
        if (args.Contains("--train-ai-overtake"))
        {
            string outPath = "", bakeCs = "";
            string? compareAgainst = null;
            int rounds = 10, episodes = 48;
            foreach (string a in args)
            {
                if (a.StartsWith("--out=", StringComparison.Ordinal)) outPath = a[6..];
                else if (a.StartsWith("--compare-against=", StringComparison.Ordinal)) compareAgainst = a[18..];
                else if (a.StartsWith("--bake-cs=", StringComparison.Ordinal)) bakeCs = a[10..];
                else if (a.StartsWith("--rounds=", StringComparison.Ordinal) && int.TryParse(a[9..], out int r)) rounds = r;
                else if (a.StartsWith("--episodes=", StringComparison.Ordinal) && int.TryParse(a[11..], out int ep)) episodes = ep;
            }
            if (string.IsNullOrWhiteSpace(outPath))
                outPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".",
                    "assets/ai/overtake_policy.json");
            int rlExit = args.Contains("--personal-best")
                ? AiOvertakeTrainer.TrainPersonal(Mathf.Clamp(rounds, 1, 100))
                : AiOvertakeTrainer.Run(outPath, Mathf.Clamp(rounds, 1, 100), Mathf.Clamp(episodes, 8, 256),
                bakeCsPath: bakeCs, compareAgainst: compareAgainst);
            GD.Print($"[RL] exit={rlExit}");
            GetTree().Quit(rlExit);
            return;
        }
        if (args.Contains("--probe-ai"))
        {
            string[] probes =
            {
                AiCompanionRoster.RunSelfTestProbe(),
                AiTrafficAdvisor.RunSelfTestProbe(),
                AiOvertakeTrainer.RunPolicyAudit(),
                FeatureAudit.RunProbe(),
            };
            int aiExit = 0;
            foreach (string p in probes)
            {
                GD.Print($"[ApexAiProbe] {p}");
                if (!p.Contains("PASS", StringComparison.Ordinal)) aiExit = 1;
            }
            GetTree().Quit(aiExit);
            return;
        }
        if (args.Contains("--endless-audit"))
        {
            int exit = NativeSelfTest.RunEndlessAudit(this);
            GD.Print($"[EndlessAudit] exit={exit}");
            GetTree().Quit(exit);
            return;
        }
        if (args.Contains("--selftest"))
        {
            int exit = NativeSelfTest.Run(this);
            GD.Print($"[ApexSelfTest] exit={exit}");
            GetTree().Quit(exit);
            return;
        }
        if (args.Contains("--bgm-probe"))
        {
            string result = GameMusic.RunLibraryLifecycleProbe();
            GD.Print($"[BgmProbe] {result}");
            GetTree().Quit(result.Contains("PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }
        if (args.Contains("--generate-gallery-thumbs"))
        {
            RunGalleryThumbnailCaptureFromCli();
            return;
        }
        PlayerProfile.EnsureLoaded();
        ParseArgs(args);
        if (args.Contains("--track=hongkong") && _selectedTrack.Id != "hongkong")
        {
            GD.PushError($"[{_selectedTrack.Id}] {_selectedTrack.ShortName}地图数据尚未就绪");
            GetTree().Quit(1);
            return;
        }
        RenderQuality.SetMultiplayerLite(false, _showcaseQuality);
        RenderQuality.ApplyViewport(GetViewport());
        if (_captureFrame < 0 &&
            !DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase))
        {
            GetTree().AutoAcceptQuit = false;
            InitializeTray();
        }
        _steerSensitivity = PlayerProfile.SteerSensitivity;
        _audio = new GameAudio { Name = "GameAudio" };
        AddChild(_audio);
        _audio.MasterVolume = PlayerProfile.MasterVolume;
        _audio.SetVehicle(_selectedVehicle.Id);
        _gameMusic = new GameMusic { Name = "GameMusic" };
        _gameMusic.ConfigureSelection(PlayerProfile.SelectedMusicTrack);
        _gameMusic.SetMasterVolume(PlayerProfile.MasterVolume);
        _gameMusic.SetMusicVolume(PlayerProfile.MusicVolume);
        _gameMusic.SetEnabled(PlayerProfile.MusicEnabled);
        AddChild(_gameMusic);
        InitializeNetwork();
        HongKongSettingsBridge.Register(HarbourTime.Instance);
        HongKongSettingsBridge.Changed += OnHongKongSettingsChanged;
        BuildUi();
        BuildNetworkUi();
        EnsureOverlayLayerOrder();
        BuildEnvironmentAndCamera();
        if (_raceArgs) StartRaceImmediate(true);
        else
        {
            ShowLobby();
            if (_openSettingsAtStart) OpenSettings(false);
            else if (_openGalleryAtStart) OpenGallery();
            else if (args.Contains("--world-picker")) OpenDestinations();
            else if (args.Length == 0 || args.Contains("--modes")) ReturnToModes(true);
        }
        BeginQaFlowIfRequested();
        CallDeferred("StartNetworkFromCommandLine");
    }

    private void ParseArgs(string[] args)
    {
        string Val(string prefix, string fallback = "")
        {
            foreach (var a in args)
                if (a.StartsWith(prefix, StringComparison.Ordinal)) return a[prefix.Length..];
            return fallback;
        }
        string trackId = Val("--track=");
        if (!string.IsNullOrEmpty(trackId)) _selectedTrack = GameData.Track(trackId);
        string vehicleId = Val("--vehicle=");
        _selectedVehicle = string.IsNullOrEmpty(vehicleId) ? HomeGarageDeck()[0] : GameData.Vehicle(vehicleId);
        string screen = Val("--screen=");
        _raceArgs = screen == "race";
        _autoDrive = args.Contains("--auto");
        _autoNitro = args.Contains("--auto-nitro");
        _timeScale = Mathf.Clamp(float.TryParse(Val("--time-scale=", "1"), out var ts) ? ts : 1f, 0.25f, 8f);
        _captureFrame = int.TryParse(Val("--frames=", "-1"), out var fr) ? fr : -1;
        _screenshotPath = Val("--screenshot=");
        _startS = float.TryParse(Val("--s=", "-1"), out var ss) ? ss : -1f;
        _crowdQaCam = Val("--camera=") == "crowd";
        if (int.TryParse(Val("--weather=", ""), out var wv))
            _weatherVariant = Mathf.Clamp(wv, 0, 2);
        else
            _weatherVariant = _selectedTrack.Id == "hongkong" ? 0 : PlayerProfile.WeatherVariant;
        _openSettingsAtStart = args.Contains("--open-settings");
        _openGalleryAtStart = args.Contains("--open-gallery");
        string quality = Val("--quality=").Trim().ToLowerInvariant();
        _showcaseQuality = quality is "showcase" or "max" or "high" or "ultra";
        _liteOverride = quality switch { "lite" => true, "balanced" => false, _ => null };
        if (int.TryParse(Val("--workshop-seed=", ""), out int ws)) _workshopForcedSeed = ws;
        if (int.TryParse(Val("--workshop-theme=", ""), out int wt)) _workshopForcedTheme = Mathf.Clamp(wt, 0, 3);
        ParseQaArgs(args);
    }

    /* ------------------------------------------------------------------ */
    /* UI 基础设施                                                          */
    /* ------------------------------------------------------------------ */

    private void BuildUi()
    {
        _font = AppFonts.Sans;
        _fontBold = AppFonts.SansBold;
        _fontDisplay = AppFonts.Display;
        _fontNumeric = AppFonts.Numeric;
        _uiLayer = new CanvasLayer { Layer = 20, Name = "NativeUI" };
        AddChild(_uiLayer);
        _uiRoot = new Control { Name = "Root", MouseFilter = Control.MouseFilterEnum.Ignore };
        _uiRoot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiLayer.AddChild(_uiRoot);

        _lobbyUi = new Control { Name = "LobbyUI", MouseFilter = Control.MouseFilterEnum.Ignore };
        _lobbyUi.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiRoot.AddChild(_lobbyUi);
        BuildLobbyUi();
        BuildHudUi();
        BuildPauseUi();
        BuildResultsUi();
        BuildSettingsUi();
        BuildGalleryUi();
        _fadeRect = new ColorRect
        {
            Name = "FadeOverlay",
            Color = new Color(0.01f, 0.015f, 0.03f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _fadeRect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiRoot.AddChild(_fadeRect);
        _loadStatus = MakeLabel(_fadeRect, "", 22, new Color("#B6E9FF"), Vector2.Zero,
            Vector2.Zero, true, HorizontalAlignment.Center);
        _loadStatus.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _loadStatus.VerticalAlignment = VerticalAlignment.Center;
        _loadStatus.Hide();
    }

    private void EnsureOverlayLayerOrder()
    {
        // 联机 UI 在基础 UI 之后创建；将暂停 / 结算 / 设置 / 转场统一提到最上层，避免倒计时浮层压住设置面板。
        foreach (Control overlay in new Control[] { _pausePanel, _resultsPanel, _galleryScrim!, _settingsScrim, _fadeRect })
        {
            if (overlay != null && overlay.GetParent() == _uiRoot)
                _uiRoot.MoveChild(overlay, _uiRoot.GetChildCount() - 1);
        }
    }

    private Label MakeLabel(Node parent, string text, int fontSize, Color color, Vector2 pos, Vector2 size,
        bool bold = false, HorizontalAlignment align = HorizontalAlignment.Left, bool wrap = false)
    {
        var lbl = new Label
        {
            Text = text,
            Position = pos,
            Size = size,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Top,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        lbl.AddThemeFontOverride("font", bold ? _fontBold : _font);
        lbl.AddThemeFontSizeOverride("font_size", fontSize);
        lbl.AddThemeColorOverride("font_color", color);
        lbl.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.45f));
        lbl.AddThemeConstantOverride("shadow_offset_x", 0);
        lbl.AddThemeConstantOverride("shadow_offset_y", 2);
        parent.AddChild(lbl);
        return lbl;
    }

    private static Label UseFont(Label label, Font font, int size = -1)
    {
        label.AddThemeFontOverride("font", font);
        if (size > 0) label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private Panel MakePanel(Node parent, Vector2 pos, Vector2 size, Color bg, Color border, int radius = 14)
    {
        var style = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
        };
        var p = new Panel { Position = pos, Size = size, MouseFilter = Control.MouseFilterEnum.Stop };
        p.AddThemeStyleboxOverride("panel", style);
        parent.AddChild(p);
        return p;
    }

    private static void BindWheel(Control control, Action<int> step)
    {
        control.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true } mouse ||
                mouse.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown)) return;
            step(mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
            control.AcceptEvent();
        };
    }

    private Button MakeButton(Node parent, string text, Vector2 pos, Vector2 size, Action onPressed, int fontSize = 17,
        HorizontalAlignment align = HorizontalAlignment.Center)
    {
        var btn = new Button
        {
            Text = text,
            Position = pos,
            Size = size,
            FocusMode = Control.FocusModeEnum.None,
            Alignment = align,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        btn.AddThemeFontOverride("font", _fontBold);
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", new Color("#edf4ff"));
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", Colors.White);
        btn.Pressed += onPressed;
        btn.AddThemeColorOverride("font_disabled_color", new Color("#8da4be"));
        btn.MouseEntered += () => { if (!btn.Disabled) btn.SelfModulate = new Color(1.12f, 1.14f, 1.16f); };
        btn.MouseExited += () => btn.SelfModulate = Colors.White;
        parent.AddChild(btn);
        ApplyCardStyle(btn, false, _accentA);
        return btn;
    }

    private static StyleBoxFlat CardStyle(Color bg, Color border, float borderWidth = 1f, int radius = 10)
    {
        return new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = (int)MathF.Round(borderWidth),
            BorderWidthRight = (int)MathF.Round(borderWidth),
            BorderWidthTop = (int)MathF.Round(borderWidth),
            BorderWidthBottom = (int)MathF.Round(borderWidth),
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = 12,
            ContentMarginRight = 10,
            ContentMarginTop = 8,
            ContentMarginBottom = 8,
        };
    }

    private static void ApplyCardStyle(Button btn, bool selected, Color accent)
    {
        Color bg = selected
            ? new Color(0.035f + accent.R * 0.11f, 0.048f + accent.G * 0.11f, 0.082f + accent.B * 0.11f, 0.97f)
            : new Color(0.034f, 0.052f, 0.092f, 0.94f);
        Color border = selected ? accent : new Color(0.25f, 0.35f, 0.52f, 0.60f);
        Color shadow = selected ? new Color(accent.R, accent.G, accent.B, 0.22f) : new Color(0f, 0f, 0f, 0.34f);

        StyleBoxFlat Make(Color fill, Color stroke, float width, float shadowSize)
        {
            var style = CardStyle(fill, stroke, width, 14);
            style.ShadowColor = shadow;
            style.ShadowSize = (int)MathF.Round(shadowSize);
            style.ShadowOffset = new Vector2(0f, shadowSize * 0.38f);
            return style;
        }

        btn.AddThemeStyleboxOverride("normal", Make(bg, border, selected ? 1.8f : 1f, selected ? 12f : 6f));
        btn.AddThemeStyleboxOverride("hover", Make(bg.Lightened(0.12f), accent.Lerp(Colors.White, 0.18f), 1.6f, 10f));
        btn.AddThemeStyleboxOverride("pressed", Make(bg.Lightened(0.2f), accent, 2f, 4f));
        btn.AddThemeColorOverride("font_color", selected ? Colors.White : new Color("#c9d7eb"));
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
    }

    private static string RecommendedVehicleId(string trackId) => trackId switch
    {
        "redwood-rally" => "redwood-r5",
        "dune-canyon" => "camaro-ls",
        "neon-metropolis" => "c7-grand-sport",
        _ => "c7-grand-sport",
    };

    private static string SourceSummary(VehicleDef def) => def.Id switch
    {
        "apex-gt" => "开源高模 / Ferrari 458\n完整内饰 · 独立材质分区",
        "redwood-r5" => "开源高模 / Audi 90 quattro GTO\nSketchfab Tiaan.Pretorius · CC-BY-4.0",
        "c7-grand-sport" => "开源高模 / Corvette C7 Grand Sport\nMartin Trafas (TinoD2) · CC-BY-4.0",
        "neon-rs" => "开源高模 / Toyota GR Supra A90\nSketchfab 社区高模 · CC-BY-4.0",
        "camaro-ls" => "开源高模 / Camaro LS-DC\nSDC PERFORMANCE · CC-BY-4.0",
        "mclaren-p1" => "混动旗舰 / McLaren P1 900HP\nhartwelkisaka · CC-BY-4.0 · 231,449 面",
        _ => def.SourceNote,
    };

    private static string LobbyTrackDescription(TrackDef def) => def.Id switch
    {
        "redwood-rally" => "从赤杉林场沿溪谷上行，穿过巨杉拱门后迎来连续反向发卡弯。入弯前先在直线上减速，第一弯留宽出口，为下一弯争取更直的加速线。出林后再用氮气冲刺。",
        "dune-canyon" => "从峡谷入口的高速弧弯切入红岩台地，连续回头弯会打断加速节奏。先收油把车摆正，再贴着弯心转向。越过最后一道山脊，保留一段氮气跑完落日直道。",
        "neon-metropolis" => "沿港湾大道加速，在宽阔路段完成超车。进入仓库区前提早刹车，老城街口的连续变向需要控制车尾。回到主直道时拉直方向，冲过起终点线完成一圈。",
        "endless-horizon" => "54 公里、日内瓦/香港/苏黎世/洛桑四城实景代表切片与冷杉林、赤漠弯道过渡段交替，弯道更多更具挑战。双倍油箱仍有上限，燃油耗尽按已跑里程结算。",
        "workshop" when !def.IsWorld => $"{GameData.ThemeLabel(def.Theme)} · {def.ModeLabel} · 种子 {def.Seed % 100000:0000}。沿预览中的青色起点查看路线，留意相邻急弯和高差。按 R 重掷生成新赛道，比赛中重开或赛后再来一次会保留本次路线。",
        _ => def.Description,
    };

    private Label MakeMetricTile(Node parent, Vector2 pos, Vector2 size, string caption, Color accent, bool numericValue)
    {
        var tile = MakePanel(parent, pos, size, new Color(1f, 1f, 1f, 0.032f), new Color(0.45f, 0.62f, 0.82f, 0.17f), 9);
        tile.MouseFilter = Control.MouseFilterEnum.Ignore;
        var bar = new ColorRect
        {
            Position = new Vector2(0f, 10f),
            Size = new Vector2(2.5f, size.Y - 20f),
            Color = accent,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        tile.AddChild(bar);
        _trackMetricBars.Add(bar);
        MakeLabel(tile, caption, 9, new Color("#7089a8"), new Vector2(11f, 5f), new Vector2(size.X - 16f, 13f), true);
        Label value = MakeLabel(tile, "", 16, new Color("#f2f7ff"), new Vector2(11f, 20f), new Vector2(size.X - 16f, 22f), true);
        UseFont(value, numericValue ? _fontNumeric : _fontBold, 16);
        return value;
    }

    private void BuildLobbyUiLegacy()
    {
        _trackButtons.Clear();
        _vehicleButtons.Clear();
        _trackCards.Clear();
        _vehicleCards.Clear();
        _trackMetricBars.Clear();

        _lobbyBackdrop = new LobbyBackdrop { Name = "LobbyBackdrop", MouseFilter = Control.MouseFilterEnum.Ignore };
        _lobbyUi.AddChild(_lobbyBackdrop);
        _lobbyBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _lobbyUi.AddChild(new ColorRect
        {
            Position = new Vector2(40f, 27f),
            Size = new Vector2(28f, 3f),
            Color = _accentA,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        UseFont(MakeLabel(_lobbyUi, "HORIZONS", 58, new Color("#f7faff"), new Vector2(38, 30), new Vector2(700, 66), true), _fontDisplay);
        MakeLabel(_lobbyUi, "原生高模竞速  ·  动态天气  ·  四城九境 54km 无尽远征", 15, new Color("#a8c0dd"),
            new Vector2(42, 96), new Vector2(680, 24));

        var livePanel = MakePanel(_lobbyUi, new Vector2(1208, 34), new Vector2(356, 42),
            new Color(0.025f, 0.045f, 0.08f, 0.86f), new Color(0.32f, 0.46f, 0.66f, 0.46f), 21);
        livePanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        _lblLobbyLive = MakeLabel(livePanel, "LIVE 3D SHOWROOM", 12, _accentA, new Vector2(18, 12), new Vector2(182, 18), true);
        MakeLabel(livePanel, "GODOT 4.8  /  .NET 10", 11, new Color("#7894b6"), new Vector2(172, 13), new Vector2(166, 18), true, HorizontalAlignment.Right);

        var pbPanel = MakePanel(_lobbyUi, new Vector2(696, 28), new Vector2(480, 88),
            new Color(0.025f, 0.045f, 0.08f, 0.90f), new Color(0.32f, 0.48f, 0.68f, 0.54f), 14);
        pbPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        pbPanel.AddChild(new ColorRect
        {
            Position = new Vector2(0f, 16f),
            Size = new Vector2(4f, 56f),
            Color = _accentA,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        MakeLabel(pbPanel, "个人记录  /  PERSONAL BEST", 10, new Color("#88a6c8"), new Vector2(18, 10), new Vector2(300, 16), true);
        _lblPbSummary = MakeLabel(pbPanel, "", 10, new Color("#6f8bab"), new Vector2(254, 10), new Vector2(208, 16), true, HorizontalAlignment.Right);
        _lblPbHome = MakeLabel(pbPanel, "", 15, new Color("#edf5ff"), new Vector2(18, 34), new Vector2(444, 24), true);
        MakeLabel(pbPanel, "每次冲线 / 燃油耗尽结算后自动保存", 10, new Color("#718aa8"), new Vector2(18, 61), new Vector2(360, 16));
        MakeButton(_lobbyUi, "设置  [O]", new Vector2(1444, 88), new Vector2(120, 36), () => OpenSettings(false), 13);

        var trackPanel = MakePanel(_lobbyUi, new Vector2(36, 136), new Vector2(372, 490),
            new Color(0.028f, 0.046f, 0.082f, 0.93f), new Color(0.30f, 0.43f, 0.62f, 0.52f));
        trackPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        _lobbyInfoAccent = new ColorRect
        {
            Position = new Vector2(18f, 0f),
            Size = new Vector2(76f, 3f),
            Color = _accentA,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        trackPanel.AddChild(_lobbyInfoAccent);
        _lblTrackBadge = MakeLabel(trackPanel, "", 12, _accentA, new Vector2(20, 15), new Vector2(332, 22), true);
        _lblTrackName = UseFont(MakeLabel(trackPanel, "", 32, new Color("#f5f9ff"), new Vector2(20, 39), new Vector2(334, 46), true), _fontDisplay);
        _lblTrackDesc = MakeLabel(trackPanel, "", 13, new Color("#b8cbe3"), new Vector2(18, 86), new Vector2(336, 68), false, HorizontalAlignment.Left, true);
        _lblTrackDesc.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _lblTrackDesc.AddThemeConstantOverride("line_spacing", 2);
        _lblTrackLength = MakeMetricTile(trackPanel, new Vector2(18, 160), new Vector2(102, 46), "赛程 DISTANCE", _accentA, true);
        _lblTrackDifficulty = MakeMetricTile(trackPanel, new Vector2(244, 160), new Vector2(110, 46), "难度 LEVEL", new Color("#f1cc78"), false);
        MakeLabel(trackPanel, "赛段特征  /  CHARACTER", 10, new Color("#7089a8"), new Vector2(20, 218), new Vector2(240, 14), true);
        _lblTrackTags = MakeLabel(trackPanel, "", 12, new Color("#7fe1f1"), new Vector2(20, 236), new Vector2(332, 38), false, HorizontalAlignment.Left, true);
        _lblTrackTags.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _lblTrackTags.AddThemeConstantOverride("line_spacing", 2);

        var routeBox = MakePanel(trackPanel, new Vector2(18, 282), new Vector2(336, 190),
            new Color(0.012f, 0.026f, 0.052f, 0.78f), new Color(0.35f, 0.50f, 0.72f, 0.24f), 12);
        routeBox.MouseFilter = Control.MouseFilterEnum.Ignore;
        MakeLabel(routeBox, "路线轮廓  /  ROUTE PROFILE", 10, new Color("#89a9cc"), new Vector2(12, 10), new Vector2(220, 14), true);
        _lblTrackPreviewHint = MakeLabel(routeBox, "LIVE ROUTE", 10, _accentA, new Vector2(208, 10), new Vector2(116, 14), true, HorizontalAlignment.Right);
        _lobbyTrackPreview = new LobbyRoutePreview { Position = new Vector2(8, 27), Size = new Vector2(320, 154), MouseFilter = Control.MouseFilterEnum.Ignore };
        routeBox.AddChild(_lobbyTrackPreview);

        MakeLabel(_lobbyUi, "选择赛道  /  TRACK SELECT", 13, new Color("#819cbd"), new Vector2(38, 645), new Vector2(320, 20), true);
        MakeLabel(_lobbyUi, "← / → 或 1–6 切换赛道    ·    R 重掷创意工坊    ·    ENTER 发车", 11, new Color("#6682a3"),
            new Vector2(660, 647), new Vector2(548, 18), false, HorizontalAlignment.Right);
        // 六张赛道卡（含创意工坊）等宽排成一列，右缘止于 1200px，避开 x=1232 的右侧车库面板。
        const float cardW = 184f;
        const float cardGap = 12f;
        const float cardX0 = 36f;
        const float cardY = 674f;
        const float cardH = 188f;
        for (int i = 0; i < GameData.Tracks.Length; i++)
        {
            int index = i;
            var def = GameData.Tracks[i];
            var defStyle = GameData.Style(def.Theme);
            var rec = GameData.Vehicles.FirstOrDefault(v => v.Id == RecommendedVehicleId(def.Id)) ?? GameData.Vehicles[0];
            var btn = MakeButton(_lobbyUi, "", new Vector2(cardX0 + i * (cardW + cardGap), cardY), new Vector2(cardW, cardH),
                () => SelectTrack(index), 12);
            var view = new TrackCardView { Button = btn };
            view.AccentBar = new ColorRect
            {
                Position = new Vector2(0f, 16f),
                Size = new Vector2(3f, 44f),
                Color = defStyle.AccentA,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            btn.AddChild(view.AccentBar);
            view.Index = UseFont(MakeLabel(btn, $"{i + 1:00}", 13, defStyle.AccentA, new Vector2(12, 10), new Vector2(30, 18), true), _fontNumeric, 14);
            view.Region = MakeLabel(btn, def.Region, 10, new Color("#7087a5"), new Vector2(48, 12), new Vector2(124, 16), false, HorizontalAlignment.Right);
            view.Name = MakeLabel(btn, def.ShortName, 18, new Color("#d6e2f2"), new Vector2(12, 34), new Vector2(160, 26), true);
            view.Route = new LobbyRoutePreview { Position = new Vector2(106, 64), Size = new Vector2(66, 46), MouseFilter = Control.MouseFilterEnum.Ignore };
            view.Route.SetRoute(def, defStyle.AccentA, defStyle.AccentB, true);
            btn.AddChild(view.Route);
            view.Car = new LobbyCarGlyph { Position = new Vector2(10, 66), Size = new Vector2(92, 42), MouseFilter = Control.MouseFilterEnum.Ignore };
            view.Car.SetVehicle(rec, defStyle.AccentA, false);
            btn.AddChild(view.Car);
            view.CarLabel = MakeLabel(btn, $"推荐 · {rec.ShortName}", 9, new Color("#8099b8"), new Vector2(10, 113), new Vector2(104, 14), true);
            view.Spec = MakeLabel(btn, $"{def.LengthText}", 11, new Color("#9eb4ce"), new Vector2(12, 134), new Vector2(160, 18), true);
            view.Mode = MakeLabel(btn, $"{def.ModeLabel}  ·  {new string('◆', def.Difficulty)}{new string('◇', 5 - def.Difficulty)}", 9,
                new Color("#7a91ad"), new Vector2(12, 152), new Vector2(160, 14));
            view.Best = MakeLabel(btn, "", 9, new Color("#8aa7c8"), new Vector2(12, 169), new Vector2(160, 14), true);
            _trackButtons.Add(btn);
            _trackCards.Add(view);
        }

        var vehPanel = MakePanel(_lobbyUi, new Vector2(1232, 136), new Vector2(332, 728),
            new Color(0.028f, 0.046f, 0.082f, 0.94f), new Color(0.30f, 0.43f, 0.62f, 0.52f));
        MakeLabel(vehPanel, "选择载具  /  GARAGE", 13, new Color("#819cbd"), new Vector2(18, 15), new Vector2(190, 20), true);
        MakeLabel(vehPanel, $"{GameData.Vehicles.Length:00} HIGH-POLY CARS", 10, new Color("#6682a3"), new Vector2(176, 17), new Vector2(138, 16), true, HorizontalAlignment.Right);

        for (int i = 0; i < GameData.Vehicles.Length; i++)
        {
            int index = i;
            var def = GameData.Vehicles[i];
            var btn = MakeButton(vehPanel, "", new Vector2(16, 44 + i * 62), new Vector2(300, 56),
                () => SelectVehicle(index), 13);
            var view = new VehicleCardView { Button = btn };
            view.AccentBar = new ColorRect
            {
                Position = new Vector2(0f, 12f),
                Size = new Vector2(3f, 32f),
                Color = def.Primary,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            btn.AddChild(view.AccentBar);
            view.Glyph = new LobbyCarGlyph { Position = new Vector2(10, 9), Size = new Vector2(72, 36), MouseFilter = Control.MouseFilterEnum.Ignore };
            view.Glyph.SetVehicle(def, _accentA, false);
            btn.AddChild(view.Glyph);
            view.Name = MakeLabel(btn, def.ShortName, 15, new Color("#d6e2f2"), new Vector2(90, 6), new Vector2(170, 22), true);
            view.ClassName = MakeLabel(btn, def.ClassName, 11, new Color("#8099b8"), new Vector2(90, 29), new Vector2(170, 16));
            view.Index = UseFont(MakeLabel(btn, $"{i + 1:00}", 10, new Color("#7893b4"), new Vector2(262, 18), new Vector2(28, 16), true, HorizontalAlignment.Right), _fontNumeric, 11);
            _vehicleButtons.Add(btn);
            _vehicleCards.Add(view);
        }

        vehPanel.AddChild(new ColorRect { Position = new Vector2(16, 298), Size = new Vector2(300, 1), Color = new Color(1f, 1f, 1f, 0.10f), MouseFilter = Control.MouseFilterEnum.Ignore });
        _lblVehName = UseFont(MakeLabel(vehPanel, "", 26, new Color("#f5f9ff"), new Vector2(18, 310), new Vector2(296, 36), true), _fontDisplay);
        _lblVehMeta = MakeLabel(vehPanel, "", 12, new Color("#6fdcf0"), new Vector2(18, 346), new Vector2(296, 18), true);
        _lblVehTagline = MakeLabel(vehPanel, "", 11, new Color("#9db4d0"), new Vector2(18, 365), new Vector2(296, 18));
        _lobbyVehStats = new LobbyStatBars { Position = new Vector2(18, 390), Size = new Vector2(296, 100), MouseFilter = Control.MouseFilterEnum.Ignore };
        vehPanel.AddChild(_lobbyVehStats);
        vehPanel.AddChild(new ColorRect { Position = new Vector2(18, 498), Size = new Vector2(296, 1), Color = new Color(1f, 1f, 1f, 0.09f), MouseFilter = Control.MouseFilterEnum.Ignore });
        _lblVehTris = MakeLabel(vehPanel, "", 12, new Color("#6fdcf0"), new Vector2(18, 506), new Vector2(296, 18), true);
        _lblVehRatings = MakeLabel(vehPanel, "", 11, new Color("#c2d3e7"), new Vector2(18, 526), new Vector2(296, 34));
        _lblVehRatings.AddThemeConstantOverride("line_spacing", 2);
        _lblVehSource = MakeLabel(vehPanel, "", 10, new Color("#758ca9"), new Vector2(18, 564), new Vector2(296, 42), false, HorizontalAlignment.Left, true);
        _lblVehSource.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _startBtn = MakeButton(vehPanel, "开始比赛    ENTER →", new Vector2(16, 614), new Vector2(300, 64), () => BeginFadeToRace(), 20);
        MakeLabel(vehPanel, "←/→ 选赛道  ·  ↑/↓ 选载具  ·  Enter 发车  ·  R 复位", 11, new Color("#7b91ae"),
            new Vector2(16, 686), new Vector2(300, 18), false, HorizontalAlignment.Center);
        MakeLabel(vehPanel, "W/S 油门 · A/D 转向 · Space 手刹 · Shift 氮气", 9, new Color("#657b98"),
            new Vector2(16, 706), new Vector2(300, 16), false, HorizontalAlignment.Center);
    }

    private void BuildHudUi()
    {
        _hud = new Control { Name = "RaceHUD", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiRoot.AddChild(_hud);
        _hkCaption = MakeLabel(_hud, "", 15, new Color("#eef2f5"), new Vector2(30, 500), new Vector2(270, 24), false, HorizontalAlignment.Left);
        _hkCaption.AddThemeColorOverride("font_shadow_color",new Color(0,0,0,.68f));
        _hkCaption.AddThemeConstantOverride("shadow_offset_y",1);
        _hkCaption.Visible=false;

        Color ice = new Color("#dcecff");
        Color muted = new Color("#8ea7c8");
        Color panelBorder = WithAlpha(Colors.White, 0.13f);

        // 顶部中央：计时核心。
        var tc = MakeHudPanel(_hud, new Vector2(650, 16), new Vector2(300, 76), WithAlpha(Colors.White, 0.15f), 12);
        tc.AddChild(new ColorRect { Position = new Vector2(62, 0), Size = new Vector2(176, 1), Color = WithAlpha(Colors.White, 0.24f), MouseFilter = Control.MouseFilterEnum.Ignore });
        MakeLabel(tc, "R A C E   T I M E", 9, muted, new Vector2(0, 7), new Vector2(300, 14), true, HorizontalAlignment.Center);
        _hudTime = UseFont(MakeLabel(tc, "00:00.0", 38, Colors.White, new Vector2(0, 14), new Vector2(300, 44), true, HorizontalAlignment.Center), _fontNumeric);
        _hudMode = MakeLabel(tc, "", 10, muted, new Vector2(0, 58), new Vector2(300, 16), false, HorizontalAlignment.Center);

        // 左上：实时名次与对手差距。
        var posPanel = MakeHudPanel(_hud, new Vector2(24, 20), new Vector2(286, 112), WithAlpha(_accentA, 0.34f), 12);
        _hudPosPanel = posPanel;
        posPanel.AddChild(new ColorRect { Position = new Vector2(0, 16), Size = new Vector2(3, 28), Color = _accentA, MouseFilter = Control.MouseFilterEnum.Ignore });
        _hudCarCount = MakeLabel(posPanel, "LIVE POSITION  ·  1 CAR", 9, muted, new Vector2(16, 8), new Vector2(250, 14), true, HorizontalAlignment.Left);
        _hudPosition = UseFont(MakeLabel(posPanel, "P1", 44, Colors.White, new Vector2(16, 23), new Vector2(92, 56), true, HorizontalAlignment.Left), _fontNumeric);
        posPanel.AddChild(new ColorRect { Position = new Vector2(110, 29), Size = new Vector2(1, 48), Color = WithAlpha(Colors.White, 0.15f), MouseFilter = Control.MouseFilterEnum.Ignore });
        _hudRivalName = MakeLabel(posPanel, "P2 · APEX-01", 13, new Color("#7fe4ff"), new Vector2(124, 29), new Vector2(146, 22), true, HorizontalAlignment.Left);
        _hudRivalGap = UseFont(MakeLabel(posPanel, "并排起步", 12, new Color("#d7e3f5"), new Vector2(124, 54), new Vector2(146, 20), true, HorizontalAlignment.Left), _fontNumeric);
        MakeLabel(posPanel, "YOU  ·  HUMAN DRIVER", 9, muted, new Vector2(16, 87), new Vector2(250, 14), true, HorizontalAlignment.Left);
        _hudStandings = new HudStandingsWidget
        {
            Name = "MultiCarStandings",
            Position = new Vector2(24, 20),
            Size = new Vector2(HudStandingsWidget.DefaultWidth, 224f),
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hud.AddChild(_hudStandings);

        // 右上：实时赛道地图。
        _minimap = new TrackMinimap
        {
            Name = "TrackMinimap",
            Position = new Vector2(1324, 20),
            Size = new Vector2(252, 196),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hud.AddChild(_minimap);

        _hudPauseButton = MakeButton(_hud, "", new Vector2(1260, 20), new Vector2(48, 48), () =>
        {
            if (!_pausePanel.Visible && !_settingsOpen) TogglePause();
        });
        _hudPauseButton.Name = "RacePauseButton";
        _hudPauseButton.TooltipText = "打开比赛菜单（Esc）";
        _hudPauseButton.Draw += () =>
        {
            Vector2 center = _hudPauseButton.Size * 0.5f;
            _hudPauseButton.DrawArc(center, 8f, 0f, Mathf.Tau, 32, ice, 2.8f, true);
            for (int tooth = 0; tooth < 8; tooth++)
            {
                Vector2 direction = Vector2.Right.Rotated(tooth * Mathf.Tau / 8f);
                _hudPauseButton.DrawLine(center + direction * 8f, center + direction * 12f, ice, 3.6f, true);
            }
        };

        // 左下：氮气仪表，与下方仪表台组成同一套驾驶单元（充能 / 就绪 / 喷射 / 冷却）。
        _nitroPanelStyle = HudGlassStyle(WithAlpha(_accentA, 0.42f), 12, true);
        _nitroPanelStyle.BgColor = new Color(0.014f, 0.027f, 0.05f, 0.84f);
        _nitroPanel = new Panel
        {
            Name = "NitroGauge",
            Position = new Vector2(24, 664),
            Size = new Vector2(390, 46),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _nitroPanel.AddThemeStyleboxOverride("panel", _nitroPanelStyle);
        _hud.AddChild(_nitroPanel);
        _nitroPanel.AddChild(new ColorRect { Position = new Vector2(0, 10), Size = new Vector2(3, 26), Color = _accentA, MouseFilter = Control.MouseFilterEnum.Ignore });
        _nitroPanel.AddChild(new ColorRect { Position = new Vector2(16, 0), Size = new Vector2(358, 1), Color = WithAlpha(Colors.White, 0.2f), MouseFilter = Control.MouseFilterEnum.Ignore });

        _nitroBadgeStyle = new StyleBoxFlat
        {
            BgColor = new Color("#39c6ff"),
            CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5, CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5,
        };
        _nitroBadge = new Panel { Position = new Vector2(14, 11), Size = new Vector2(44, 24), MouseFilter = Control.MouseFilterEnum.Ignore };
        _nitroBadge.AddThemeStyleboxOverride("panel", _nitroBadgeStyle);
        _nitroPanel.AddChild(_nitroBadge);
        _nitroBrand = UseFont(MakeLabel(_nitroBadge, "NOS", 13, new Color("#04121c"), new Vector2(0, 2), new Vector2(44, 20), true, HorizontalAlignment.Center), _fontNumeric);
        _nitroBrand.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0f));

        MakeLabel(_nitroPanel, "氮气加速", 10, new Color("#b9cce4"), new Vector2(66, 14), new Vector2(68, 18), true);
        _nitroPanel.AddChild(new ColorRect { Color = new Color(0.055f, 0.09f, 0.145f, 0.98f), Position = new Vector2(138, 19), Size = new Vector2(130, 8), MouseFilter = Control.MouseFilterEnum.Ignore });
        _nitroFill = new ColorRect { Color = new Color("#42d3ff"), Position = new Vector2(138, 19), Size = new Vector2(0, 8), MouseFilter = Control.MouseFilterEnum.Ignore };
        _nitroPanel.AddChild(_nitroFill);
        _nitroTip = new ColorRect { Color = Colors.White, Position = new Vector2(138, 17), Size = new Vector2(2, 12), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _nitroPanel.AddChild(_nitroTip);
        for (int n = 1; n < 4; n++)
        {
            _nitroPanel.AddChild(new ColorRect { Color = WithAlpha(new Color("#07101d"), 0.86f), Position = new Vector2(138 + n * 32.5f, 19), Size = new Vector2(2, 8), MouseFilter = Control.MouseFilterEnum.Ignore });
        }
        _nitroMsg = UseFont(MakeLabel(_nitroPanel, "充能 0%", 11, new Color("#8ea7c8"), new Vector2(274, 13), new Vector2(68, 20), true, HorizontalAlignment.Right), _fontNumeric);
        _nitroKeyStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.09f, 0.14f, 0.9f),
            BorderColor = WithAlpha(Colors.White, 0.18f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
        };
        _nitroKeyBg = new Panel { Position = new Vector2(348, 11), Size = new Vector2(32, 24), MouseFilter = Control.MouseFilterEnum.Ignore };
        _nitroKeyBg.AddThemeStyleboxOverride("panel", _nitroKeyStyle);
        _nitroPanel.AddChild(_nitroKeyBg);
        _nitroKey = UseFont(MakeLabel(_nitroKeyBg, "SHIFT", 8, new Color("#9fb3cd"), new Vector2(0, 3), new Vector2(32, 18), true, HorizontalAlignment.Center), _fontNumeric);

        // 左下：参数仪表台（速度 / 挡位 / 转速 / 燃油 / 操作）。
        var bl = MakeHudPanel(_hud, new Vector2(24, 720), new Vector2(390, 158), WithAlpha(Colors.White, 0.16f), 12);
        bl.AddChild(new ColorRect { Position = new Vector2(0, 14), Size = new Vector2(4, 130), Color = _accentA, MouseFilter = Control.MouseFilterEnum.Ignore });
        bl.AddChild(new ColorRect { Position = new Vector2(18, 0), Size = new Vector2(356, 1), Color = WithAlpha(Colors.White, 0.2f), MouseFilter = Control.MouseFilterEnum.Ignore });
        MakeLabel(bl, "SPEED", 9, muted, new Vector2(20, 8), new Vector2(90, 14), true);
        _hudSpeed = UseFont(MakeLabel(bl, "000", 76, Colors.White, new Vector2(18, 6), new Vector2(170, 82), true), _fontNumeric);
        MakeLabel(bl, "KM/H", 11, muted, new Vector2(176, 57), new Vector2(60, 18), true);

        var gearBox = MakeHudPanel(bl, new Vector2(260, 16), new Vector2(64, 64), WithAlpha(_accentA, 0.55f), 9, false);
        gearBox.AddChild(new ColorRect { Position = new Vector2(0, 0), Size = new Vector2(64, 3), Color = _accentA, MouseFilter = Control.MouseFilterEnum.Ignore });
        MakeLabel(gearBox, "GEAR", 8, muted, new Vector2(0, 8), new Vector2(64, 12), true, HorizontalAlignment.Center);
        _hudGear = UseFont(MakeLabel(gearBox, "N", 35, Colors.White, new Vector2(0, 16), new Vector2(64, 44), true, HorizontalAlignment.Center), _fontNumeric);

        _hudRpm = UseFont(MakeLabel(bl, "1000 RPM", 13, new Color("#d7e3f5"), new Vector2(176, 84), new Vector2(176, 20), true), _fontNumeric);
        var rpmBg = new ColorRect { Color = new Color(0.11f, 0.16f, 0.24f, 0.95f), Position = new Vector2(176, 109), Size = new Vector2(176, 6), MouseFilter = Control.MouseFilterEnum.Ignore };
        bl.AddChild(rpmBg);
        _rpmFill = new ColorRect { Color = _accentA, Position = new Vector2(176, 109), Size = new Vector2(0, 6), MouseFilter = Control.MouseFilterEnum.Ignore };
        bl.AddChild(_rpmFill);
        for (int r = 1; r < 5; r++)
        {
            bl.AddChild(new ColorRect { Color = WithAlpha(new Color("#07101d"), 0.75f), Position = new Vector2(176 + r * 35.2f, 109), Size = new Vector2(2, 6), MouseFilter = Control.MouseFilterEnum.Ignore });
        }

        _hudFuel = MakeLabel(bl, "燃油 95.0 / 95 L", 11, new Color("#d7e3f5"), new Vector2(20, 88), new Vector2(150, 18), true);
        var fuelBg = new ColorRect { Color = new Color(0.11f, 0.16f, 0.24f, 0.95f), Position = new Vector2(20, 111), Size = new Vector2(142, 7), MouseFilter = Control.MouseFilterEnum.Ignore };
        bl.AddChild(fuelBg);
        _fuelFill = new ColorRect { Color = new Color("#52e7bc"), Position = new Vector2(20, 111), Size = new Vector2(142, 7), MouseFilter = Control.MouseFilterEnum.Ignore };
        bl.AddChild(_fuelFill);
        MakeLabel(bl, "W/S 油门 · A/D 转向 · SPACE 手刹 · SHIFT 氮气 · R 复位 · ESC 暂停", 9, new Color("#7891b1"),
            new Vector2(20, 132), new Vector2(350, 16));

        // 底部中央：赛程进度。
        var bc = MakeHudPanel(_hud, new Vector2(560, 848), new Vector2(480, 36), panelBorder, 9);
        var progBg = new ColorRect { Color = new Color(0.11f, 0.16f, 0.24f, 0.95f), Position = new Vector2(14, 25), Size = new Vector2(452, 5), MouseFilter = Control.MouseFilterEnum.Ignore };
        bc.AddChild(progBg);
        _progressFill = new ColorRect { Color = _accentA, Position = new Vector2(14, 25), Size = new Vector2(0, 5), MouseFilter = Control.MouseFilterEnum.Ignore };
        bc.AddChild(_progressFill);
        _hudProgress = UseFont(MakeLabel(bc, "", 12, new Color("#dbe8f9"), new Vector2(14, 3), new Vector2(452, 20), true), _font);

        _hudToast = UseFont(MakeLabel(_hud, "", 34, Colors.White, new Vector2(520, 124), new Vector2(560, 50), true, HorizontalAlignment.Center), _fontDisplay);
        _hudToast.Modulate = new Color(1, 1, 1, 0);
        _finishBanner = UseFont(MakeLabel(_hud, "", 72, new Color("#ffe9a8"), new Vector2(400, 236), new Vector2(800, 88), true, HorizontalAlignment.Center), _fontDisplay);
        _finishBanner.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.78f));
        _finishBanner.AddThemeConstantOverride("shadow_offset_y", 4);
        _finishBanner.Visible = false;
        _finishBannerTime = UseFont(MakeLabel(_hud, "", 34, Colors.White, new Vector2(400, 326), new Vector2(800, 46), true, HorizontalAlignment.Center), _fontNumeric);
        _finishBannerTime.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.78f));
        _finishBannerTime.AddThemeConstantOverride("shadow_offset_y", 3);
        _finishBannerTime.Visible = false;
    }

    private static Color WithAlpha(Color color, float alpha) => new(color.R, color.G, color.B, alpha);

    private static StyleBoxFlat HudGlassStyle(Color border, int radius, bool raised)
    {
        return new StyleBoxFlat
        {
            BgColor = raised ? new Color(0.012f, 0.021f, 0.04f, 0.76f) : new Color(0.025f, 0.042f, 0.075f, 0.76f),
            BorderColor = border,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ShadowColor = new Color(0f, 0f, 0f, raised ? 0.46f : 0.26f),
            ShadowSize = raised ? 10 : 6,
            ShadowOffset = new Vector2(0f, raised ? 4f : 2f),
        };
    }

    private Panel MakeHudPanel(Node parent, Vector2 pos, Vector2 size, Color border, int radius = 16, bool raised = true)
    {
        var panel = new Panel
        {
            Position = pos,
            Size = size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddThemeStyleboxOverride("panel", HudGlassStyle(border, radius, raised));
        parent.AddChild(panel);
        return panel;
    }

    private void BuildPauseUi()
    {
        _pausePanel = MakePanel(_uiRoot, new Vector2(560, 186), new Vector2(480, 548), new Color(0.025f, 0.04f, 0.075f, 0.97f), new Color(0.34f, 0.56f, 0.8f, 0.8f), 18);
        _pausePanel.Visible = false;
        _pauseTitle = UseFont(MakeLabel(_pausePanel, "PAUSED", 46, Colors.White, new Vector2(0, 22), new Vector2(480, 56), true, HorizontalAlignment.Center), _fontDisplay);
        _pauseSubtitle = MakeLabel(_pausePanel, "比赛已暂停 · 时间与燃油冻结", 15, new Color("#9bb4d2"), new Vector2(0, 84), new Vector2(480, 24), false, HorizontalAlignment.Center);
        BuildPauseAudioUi();
        var resume = MakeButton(_pausePanel, "继续比赛  ESC", new Vector2(34, 340), new Vector2(412, 48), TogglePause, 17);
        resume.Name = "PauseResumeButton";
        ApplyCardStyle(resume, true, new("#65e0ef"));
        _pauseRestartButton = MakeButton(_pausePanel, "重新开始", new Vector2(34, 402), new Vector2(200, 42), () => { _paused = false; _pausePanel.Visible = false; BeginFadeToRace(); }, 15);
        MakeButton(_pausePanel, "完整设置", new Vector2(246, 402), new Vector2(200, 42), () => OpenSettings(true), 15);
        MakeButton(_pausePanel, "返回车库", new Vector2(34, 456), new Vector2(200, 42), () => { _paused = false; _pausePanel.Visible = false; BeginFadeToLobby(); }, 15);
        MakeButton(_pausePanel, "退出游戏", new Vector2(246, 456), new Vector2(200, 42), QuitGame, 15);
        MakeLabel(_pausePanel, "单人比赛中按 1–5 可即时更换座驾", 12, new Color("#7f95b0"),
            new Vector2(34, 508), new Vector2(412, 20), false, HorizontalAlignment.Center);
    }

    private void BuildPauseAudioUi()
    {
        Panel card = MakeHudPanel(_pausePanel, new Vector2(34, 116), new Vector2(412, 204), WithAlpha(_accentA, 0.30f), 12, false);
        Color labelColor = new("#c8d9ed");
        MakeLabel(card, "背景音乐", 14, labelColor, new Vector2(14, 15), new Vector2(160, 22), true);
        _pauseMusicToggle = MakeButton(card, "音乐开启", new Vector2(298, 10), new Vector2(100, 30), ToggleMusicSetting, 11);

        Button previous = MakeButton(card, "上一首", new Vector2(14, 48), new Vector2(82, 36),
            () => SelectMusicSetting(_gameMusic.SelectedTrackIndex - 1), 12);
        previous.Name = "PausePreviousTrackButton";
        _pauseTrackTitle = MakeLabel(card, "", 16, Colors.White, new Vector2(104, 48), new Vector2(204, 36), true, HorizontalAlignment.Center);
        _pauseTrackTitle.VerticalAlignment = VerticalAlignment.Center;
        _pauseTrackTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        Button next = MakeButton(card, "下一首", new Vector2(316, 48), new Vector2(82, 36), NextMusicSetting, 12);
        next.Name = "PauseNextTrackButton";

        MakeLabel(card, "总音量", 12, labelColor, new Vector2(14, 106), new Vector2(82, 22), true);
        _pauseMasterVolumeSlider = MakeSettingsSlider(card, new Vector2(94, 100), new Vector2(254, 30),
            0, 100, 1, Mathf.Round(PlayerProfile.MasterVolume * 100f), "PauseMasterVolumeSlider", OnVolumeChanged, out _pauseMasterVolumeRail);
        _pauseMasterVolumeValue = UseFont(MakeLabel(card, "", 13, _accentA, new Vector2(350, 105), new Vector2(48, 22), true, HorizontalAlignment.Right), _fontNumeric);

        MakeLabel(card, "音乐音量", 12, labelColor, new Vector2(14, 155), new Vector2(82, 22), true);
        _pauseMusicVolumeSlider = MakeSettingsSlider(card, new Vector2(94, 149), new Vector2(254, 30),
            0, 100, 1, Mathf.Round(PlayerProfile.MusicVolume * 100f), "PauseMusicVolumeSlider", OnMusicVolumeChanged, out _pauseMusicVolumeRail);
        _pauseMusicVolumeValue = UseFont(MakeLabel(card, "", 13, _accentA, new Vector2(350, 154), new Vector2(48, 22), true, HorizontalAlignment.Right), _fontNumeric);
    }

    private Label _finishTime=null!, _finishScore=null!, _finishRank=null!, _finishRecord=null!;
    private readonly Label[] _finishStats=new Label[4], _finishNames=new Label[3], _finishGaps=new Label[3];
    private Button _resultsExit=null!;
    private void BuildResultsUi()
    {
        _resultsPanel=MakePanel(_uiRoot,new(326,146),new(948,608),new("#07111bf7"),new("#35505e"),16);
        _resultsPanel.Hide();
        Color cyan=new("#62eee0"),gold=new("#ffbb60"),muted=new("#aac0cf");
        Label Line(string text,int x,int y,int w,int h,int size,Color color,bool right=false)
        {
            var line=MakeLabel(_resultsPanel,text,size,color,new(x,y),new(w,h),true,
                right?HorizontalAlignment.Right:HorizontalAlignment.Left);
            line.VerticalAlignment=VerticalAlignment.Center;
            line.ClipText=true;line.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            return line;
        }
        Line("H O R I Z O N S     /     R A C E   R E S U L T S",42,24,570,26,15,cyan);
        _resultsTitle=Line("",42,53,735,64,38,Colors.White);
        _finishRank=Line("",720,42,185,70,42,gold,true);
        MakePanel(_resultsPanel,new(40,128),new(868,112),new("#112431"),new("#213c4c"),9);
        Line("比赛用时",64,138,220,28,16,muted);
        _finishTime=Line("",64,164,350,64,42,Colors.White);
        Line("最终评分",500,138,382,28,16,muted,true);
        _finishScore=Line("",502,164,380,64,42,gold,true);
        string[] labels={"行驶里程","极速","燃油","漂移得分"};
        for(int i=0;i<4;i++)
        {
            Line(labels[i],46+218*i,254,208,26,16,muted);
            _finishStats[i]=Line("",46+218*i,280,208,38,22,Colors.White);
        }
        MakePanel(_resultsPanel,new(42,334),new(864,1),muted.Darkened(.72f),Colors.Transparent,0);
        _resultsBody=Line("",46,351,399,106,17,Colors.White);
        _resultsBody.AddThemeConstantOverride("line_spacing",5);
        Line("对手成绩",476,346,240,24,15,muted);
        for(int i=0;i<3;i++)
        {
            _finishNames[i]=Line("",476,374+30*i,315,29,16,Colors.White);
            _finishGaps[i]=Line("",798,374+30*i,105,29,16,cyan,true);
        }
        _finishRecord=Line("",46,467,850,36,18,cyan);
        _resultsRestartButton=MakeButton(_resultsPanel,"再来一次   ENTER",new(42,516),new(420,58),BeginFadeToRace,18);
        _resultsRestartButton.AddThemeStyleboxOverride("normal",CardStyle(new("#136463"),cyan));
        _resultsExit=MakeButton(_resultsPanel,"返回车库   ESC",new(486,516),new(420,58),BeginFadeToLobby,18);
    }

    private void BuildSettingsUi()
    {
        var scrim = new ColorRect
        {
            Name = "SettingsScrim",
            Color = new Color(0.003f, 0.008f, 0.016f, 0.78f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false,
        };
        scrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiRoot.AddChild(scrim);
        _settingsScrim = scrim;

        // 1600×900 虚拟画布下的双栏设置中心：头部 / 左侧声音与环境 / 右侧 AI 与解锁 / 底部操作区。
        var panel = new Panel
        {
            Name = "SettingsPanel",
            Position = new Vector2(240f, 8f),
            Size = new Vector2(1120f, 884f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.027f, 0.056f, 0.105f, 0.992f),
            BorderColor = new Color(0.46f, 0.71f, 0.98f, 0.50f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 22, CornerRadiusTopRight = 22, CornerRadiusBottomLeft = 22, CornerRadiusBottomRight = 22,
            ShadowColor = new Color(0f, 0f, 0f, 0.58f),
            ShadowSize = 28,
            ShadowOffset = new Vector2(0f, 10f),
        });
        scrim.AddChild(panel);
        _settingsPanel = panel;

        panel.AddChild(new SettingsAmbientPaint
        {
            Name = "SettingsAmbient",
            Position = Vector2.Zero,
            Size = panel.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        UseFont(MakeSettingsLabel(panel, "CONTROL ROOM  /  PIT SETUP", 9, SettingsPalette.Cyan,
            new Vector2(24f, 14f), new Vector2(420f, 14f)), LobbyFonts.Caps, 9);
        UseFont(MakeSettingsLabel(panel, "设置中心", 32, Colors.White, new Vector2(24f, 28f), new Vector2(220f, 44f), true),
            _fontDisplay, 32);
        MakeSettingsLabel(panel, "用滚轮、拖动或左右箭头切换选项", 11,
            new Color("#9BB3D0"), new Vector2(198f, 45f), new Vector2(670f, 20f));
        panel.AddChild(new SettingsSyncBadge
        {
            Name = "SettingsSaveBadge",
            Position = new Vector2(906f, 23f),
            Size = new Vector2(188f, 36f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        // ---------- 左栏 01：声音与音乐 ----------
        Panel audioCard = MakeSettingsCard(panel, new Vector2(24f, 94f), new Vector2(528f, 396f),
            "01", "声音与音乐", "");
        _btnBgmManage = MakeSettingsFooterButton(audioCard, "曲库管理", new Vector2(382f, 11f),
            new Vector2(128f, 28f), OpenBgmManager, false);
        _btnBgmManage.Name = "BgmManagerButton";
        _btnBgmManage.AddThemeFontSizeOverride("font_size", 10);
        MakeSettingsLabel(audioCard, "总音量  ·  引擎与提示音", 11, new Color("#C8D9ED"),
            new Vector2(18f, 42f), new Vector2(300f, 18f), true);
        _lblVolumeValue = UseFont(MakeSettingsLabel(audioCard, "68%", 15, SettingsPalette.CyanBright,
            new Vector2(410f, 39f), new Vector2(100f, 22f), true, HorizontalAlignment.Right), _fontNumeric, 15);
        _volumeSlider = MakeSettingsSlider(audioCard, new Vector2(18f, 66f), new Vector2(492f, 26f),
            0, 100, 1, Mathf.Round(PlayerProfile.MasterVolume * 100f), "MasterVolumeSlider", OnVolumeChanged, out _volumeRail);
        MakeSettingsLabel(audioCard, "静音", 9, SettingsPalette.Dim, new Vector2(18f, 94f), new Vector2(100f, 14f));
        MakeSettingsLabel(audioCard, "50%", 9, SettingsPalette.Dim, new Vector2(214f, 94f), new Vector2(100f, 14f), false, HorizontalAlignment.Center);
        MakeSettingsLabel(audioCard, "100%", 9, SettingsPalette.Dim, new Vector2(392f, 94f), new Vector2(100f, 14f), false, HorizontalAlignment.Right);
        audioCard.AddChild(SettingsRule(new Vector2(18f, 112f), new Vector2(492f, 1f)));

        MakeSettingsLabel(audioCard, "背景音乐", 12, new Color("#DCE9F8"),
            new Vector2(18f, 122f), new Vector2(290f, 20f), true);
        MakeSettingsLabel(audioCard, "主页固定纯音乐  ·  关卡内循环播放所选曲目", 9, SettingsPalette.Dim,
            new Vector2(18f, 142f), new Vector2(340f, 16f));
        _btnMusicToggle = MakeSettingsToggle(audioCard, "MusicToggleButton", "开 ON",
            new Vector2(372f, 124f), new Vector2(138f, 34f), true, SettingsPalette.Cyan, ToggleMusicSetting);
        MakeSettingsLabel(audioCard, "背景音乐音量  ·  内置 +6 dB 补偿", 10, new Color("#C8D9ED"),
            new Vector2(18f, 164f), new Vector2(300f, 18f), true);
        _lblMusicVolumeValue = UseFont(MakeSettingsLabel(audioCard, "90%", 14, SettingsPalette.CyanBright,
            new Vector2(410f, 161f), new Vector2(100f, 22f), true, HorizontalAlignment.Right), _fontNumeric, 14);
        _musicVolumeSlider = MakeSettingsSlider(audioCard, new Vector2(18f, 188f), new Vector2(492f, 26f),
            0, 100, 1, Mathf.Round(PlayerProfile.MusicVolume * 100f), "MusicVolumeSlider", OnMusicVolumeChanged,
            out _musicVolumeRail);
        _musicWheel = MakeSettingsWheel(audioCard, new Vector2(18f, 218f), new Vector2(492f, 102f), "");
        _musicWheel.SelectionChanged += SelectMusicSetting;
        _lblMusicInfo = MakeSettingsLabel(audioCard, "", 10, new Color("#AFC9E5"),
            new Vector2(18f, 324f), new Vector2(492f, 46f), false, HorizontalAlignment.Left, true);

        // ---------- 左栏 02：天气与氛围 ----------
        Panel weatherCard = MakeSettingsCard(panel, new Vector2(24f, 502f), new Vector2(528f, 142f),
            "02", "天气与氛围", "");
        _lblWeatherValue = MakeSettingsLabel(weatherCard, "", 10, SettingsPalette.CyanBright,
            new Vector2(268f, 12f), new Vector2(242f, 20f), true, HorizontalAlignment.Right);
        _weatherWheel = MakeSettingsWheel(weatherCard, new Vector2(18f, 44f), new Vector2(492f, 90f), "");
        _weatherWheel.SelectionChanged += SelectWeatherSetting;

        // ---------- 左栏 03：驾驶手感 ----------
        Panel handlingCard = MakeSettingsCard(panel, new Vector2(24f, 656f), new Vector2(528f, 144f),
            "03", "驾驶手感", "STEERING");
        MakeSettingsLabel(handlingCard, "转向灵敏度  ·  前轮响应", 11, new Color("#C8D9ED"),
            new Vector2(18f, 42f), new Vector2(320f, 18f), true);
        _lblSensitivityValue = UseFont(MakeSettingsLabel(handlingCard, "100%", 15, SettingsPalette.CyanBright,
            new Vector2(410f, 39f), new Vector2(100f, 22f), true, HorizontalAlignment.Right), _fontNumeric, 15);
        _sensitivitySlider = MakeSettingsSlider(handlingCard, new Vector2(18f, 66f), new Vector2(492f, 26f),
            50, 150, 5, Mathf.Round(PlayerProfile.SteerSensitivity * 100f), "SteeringSensitivitySlider",
            OnSensitivityChanged, out _sensitivityRail);
        MakeSettingsLabel(handlingCard, "稳健 50%", 9, SettingsPalette.Dim, new Vector2(18f, 94f), new Vector2(120f, 14f));
        MakeSettingsLabel(handlingCard, "标准 100%", 9, SettingsPalette.Dim, new Vector2(204f, 94f), new Vector2(120f, 14f), false, HorizontalAlignment.Center);
        MakeSettingsLabel(handlingCard, "灵敏 150%", 9, SettingsPalette.Dim, new Vector2(372f, 94f), new Vector2(120f, 14f), false, HorizontalAlignment.Right);
        MakeSettingsLabel(handlingCard, "数值越高，A / D 转向输入响应越快；默认 100%。", 10,
            SettingsPalette.Dim, new Vector2(18f, 116f), new Vector2(492f, 20f));

        // ---------- 右栏 04：AI 陪跑 ----------
        Panel aiCard = MakeSettingsCard(panel, new Vector2(568f, 94f), new Vector2(528f, 386f),
            "04", "AI 陪跑阵容", "");
        _lblAiCountValue = MakeSettingsLabel(aiCard, "", 10, SettingsPalette.CyanBright,
            new Vector2(268f, 14f), new Vector2(242f, 18f), true, HorizontalAlignment.Right);
        BuildAiWheels(aiCard);
        aiCard.AddChild(SettingsRule(new Vector2(18f, 268f), new Vector2(492f, 1f)));
        MakeSettingsLabel(aiCard, "AI 极速增幅  /  AI SPEED BOOST", 11, new Color("#C8D9ED"),
            new Vector2(18f, 276f), new Vector2(350f, 16f), true);
        _lblAiSpeedValue = UseFont(MakeSettingsLabel(aiCard, "+10%", 15, SettingsPalette.CyanBright,
            new Vector2(410f, 272f), new Vector2(100f, 20f), true, HorizontalAlignment.Right), _fontNumeric, 15);
        _aiSpeedSlider = MakeSettingsSlider(aiCard, new Vector2(18f, 299f), new Vector2(492f, 24f),
            0, 10, 1, Mathf.Round(PlayerProfile.AiSpeedBoost * 100f), "AiSpeedBoostSlider",
            OnAiSpeedBoostChanged, out _aiSpeedRail);
        MakeSettingsLabel(aiCard, "+0% 原始", 9, SettingsPalette.Dim, new Vector2(18f, 326f), new Vector2(120f, 14f));
        MakeSettingsLabel(aiCard, "+5% 均衡", 9, SettingsPalette.Dim, new Vector2(204f, 326f), new Vector2(120f, 14f), false, HorizontalAlignment.Center);
        MakeSettingsLabel(aiCard, "+10% 激进", 9, SettingsPalette.Dim, new Vector2(372f, 326f), new Vector2(120f, 14f), false, HorizontalAlignment.Right);
        MakeSettingsLabel(aiCard, "对所有陪跑车辆生效。设为 0% 时，AI 使用车辆原始极速。", 10,
            new Color("#8299B6"), new Vector2(18f, 348f), new Vector2(492f, 28f), false, HorizontalAlignment.Left, true);

        // ---------- 右栏 05：玩法与性能 ----------
        Panel extrasCard = MakeSettingsCard(panel, new Vector2(568f, 492f), new Vector2(528f, 304f),
            "05", "玩法与性能", "GAMEPLAY");
        MakeSettingsLabel(extrasCard, "道具模式", 12, new Color("#DCE9F8"),
            new Vector2(18f, 40f), new Vector2(338f, 20f), true);
        MakeSettingsLabel(extrasCard, "驶过加速路块，获得 6 秒氮气加速。", 10, new Color("#8299B6"),
            new Vector2(18f, 61f), new Vector2(332f, 26f), false, HorizontalAlignment.Left, true);
        _btnItemMode = MakeSettingsToggle(extrasCard, "ItemModeButton", "关 OFF",
            new Vector2(368f, 44f), new Vector2(142f, 36f), false, SettingsPalette.Cyan, ToggleItemModeSetting);
        extrasCard.AddChild(SettingsRule(new Vector2(18f, 92f), new Vector2(492f, 1f)));
        MakeSettingsLabel(extrasCard, "McLaren P1  ·  900 HP", 12, SettingsPalette.Gold,
            new Vector2(18f, 100f), new Vector2(338f, 20f), true);
        MakeSettingsLabel(extrasCard, "已开放，可在图鉴编入车库或在联机房间直接选择。", 10, new Color("#8299B6"),
            new Vector2(18f, 121f), new Vector2(332f, 26f), false, HorizontalAlignment.Left, true);
        extrasCard.AddChild(SettingsRule(new Vector2(18f, 152f), new Vector2(492f, 1f)));
        MakeSettingsLabel(extrasCard, "低负载模式 · 单人 / 联机", 12, SettingsPalette.CyanBright,
            new Vector2(18f, 160f), new Vector2(338f, 20f), true);
        MakeSettingsLabel(extrasCard,
            "优化视野外渲染与远景，3D 渲染比例 55%（无尽单人 72%），下次开赛生效。",
            10, new Color("#8299B6"), new Vector2(18f, 181f), new Vector2(332f, 28f),
            false, HorizontalAlignment.Left, true);
        _btnMultiplayerLite = MakeSettingsToggle(extrasCard, "MultiplayerLiteButton", "开 ON",
            new Vector2(368f, 164f), new Vector2(142f, 36f), true, SettingsPalette.Cyan, ToggleMultiplayerLiteSetting);
        extrasCard.AddChild(SettingsRule(new Vector2(18f, 216f), new Vector2(492f, 1f)));
        _lblHongKongSettingTitle = MakeSettingsLabel(extrasCard, HongKongSettingsBridge.Title, 12, SettingsPalette.Blue,
            new Vector2(18f, 224f), new Vector2(338f, 20f), true);
        _lblHongKongSettingDetail = MakeSettingsLabel(extrasCard, HongKongSettingsBridge.Detail, 10, new Color("#8299B6"),
            new Vector2(18f, 245f), new Vector2(332f, 28f), false, HorizontalAlignment.Left, true);
        _btnHongKongSettings = MakeSettingsFooterButton(extrasCard, HongKongSettingsBridge.ActionText,
            new Vector2(368f, 228f), new Vector2(142f, 36f), ActivateHongKongSetting, false);
        _btnHongKongSettings.Name = "HongKongSettingsButton";
        _btnHongKongSettings.AddThemeFontSizeOverride("font_size", 11);

        // ---------- 底部操作区 ----------
        _btnSettingsReturnLobby = MakeSettingsFooterButton(panel, "返回车库", new Vector2(24f, 810f),
            new Vector2(196f, 46f), SettingsReturnToLobby, false);
        MakeSettingsFooterButton(panel, "退出游戏", new Vector2(230f, 810f), new Vector2(132f, 46f), QuitGame, false, true);
        MakeSettingsFooterButton(panel, "关闭并继续  ESC", new Vector2(858f, 810f), new Vector2(238f, 46f), CloseSettings, true);
        MakeSettingsLabel(panel, "O 设置  ·  Q 天气  ·  B 音乐  ·  N 切歌  ·  ESC 返回", 10, SettingsPalette.Muted,
            new Vector2(386f, 824f), new Vector2(446f, 18f), false, HorizontalAlignment.Center);
        MakeSettingsLabel(panel, "设置自动保存在本机", 9,
            SettingsPalette.Dim, new Vector2(24f, 862f), new Vector2(1072f, 14f), false, HorizontalAlignment.Center);
        BuildBgmManagerUi();
        RefreshSettingsUi();
    }

    private Label MakeSettingsLabel(Node parent, string text, int fontSize, Color color, Vector2 pos, Vector2 size,
        bool bold = false, HorizontalAlignment align = HorizontalAlignment.Left, bool wrap = false)
    {
        int readableSize = fontSize < 12 ? Math.Min(fontSize + 1, (int)(size.Y / 1.4f)) : fontSize;
        Label label = MakeLabel(parent, text, readableSize, color, pos, size, bold, align, wrap);
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.Size = size;
        label.VerticalAlignment = VerticalAlignment.Center;
        if (wrap)
        {
            label.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
            label.AddThemeConstantOverride("line_spacing", 2);
            label.MaxLinesVisible = Math.Max(1, (int)((size.Y + 2f) / (label.GetLineHeight() + 2f)));
        }
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.28f));
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        return label;
    }

    private Panel MakeSettingsCard(Control parent, Vector2 pos, Vector2 size, string index, string title, string cap)
    {
        var card = new Panel
        {
            Name = "SettingsCard" + index,
            Position = pos,
            Size = size,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.043f, 0.086f, 0.151f, 0.91f),
            BorderColor = new Color(0.62f, 0.78f, 1f, 0.13f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ShadowColor = new Color(0f, 0f, 0f, 0.24f),
            ShadowSize = 8,
            ShadowOffset = new Vector2(0f, 3f),
        });
        parent.AddChild(card);
        UseFont(MakeSettingsLabel(card, index, 9, SettingsPalette.CyanBright, new Vector2(18f, 16f),
            new Vector2(24f, 14f), true), _fontNumeric, 9);
        card.AddChild(new ColorRect
        {
            Position = new Vector2(42f, 15f),
            Size = new Vector2(1f, 18f),
            Color = SettingsPalette.Line,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        MakeSettingsLabel(card, title, 16, SettingsPalette.Text, new Vector2(54f, 9f),
            new Vector2(205f, 26f), true);
        if (!string.IsNullOrWhiteSpace(cap))
        {
            UseFont(MakeSettingsLabel(card, cap, 9, SettingsPalette.Dim, new Vector2(size.X - 260f, 16f),
                new Vector2(242f, 14f), false, HorizontalAlignment.Right), LobbyFonts.Caps, 9);
        }
        return card;
    }

    private static ColorRect SettingsRule(Vector2 pos, Vector2 size) => new()
    {
        Position = pos,
        Size = size,
        Color = SettingsPalette.Line,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    private SettingsWheelSelector MakeSettingsWheel(Control parent, Vector2 pos, Vector2 size, string caption)
    {
        var wheel = new SettingsWheelSelector
        {
            Name = "SettingsWheel",
            Position = pos,
            Size = size,
        };
        wheel.SetCaption(caption);
        parent.AddChild(wheel);
        return wheel;
    }

    private SettingsToggleButton MakeSettingsToggle(Control parent, string name, string text, Vector2 pos, Vector2 size,
        bool initialOn, Color accent, Action onPressed)
    {
        var btn = new SettingsToggleButton
        {
            Name = name,
            Text = text,
            Position = pos,
            Size = size,
            FocusMode = Control.FocusModeEnum.None,
            Alignment = HorizontalAlignment.Left,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        btn.AddThemeFontOverride("font", LobbyFonts.CjkMedium);
        btn.AddThemeFontSizeOverride("font_size", 11);
        btn.Pressed += onPressed;
        btn.AddThemeColorOverride("font_disabled_color", new Color("#8da4be"));
        btn.MouseEntered += () => { if (!btn.Disabled) btn.SelfModulate = new Color(1.12f, 1.14f, 1.16f); };
        btn.MouseExited += () => btn.SelfModulate = Colors.White;
        parent.AddChild(btn);
        btn.SetOn(initialOn, accent);
        return btn;
    }

    private HSlider MakeSettingsSlider(Control parent, Vector2 pos, Vector2 size, double min, double max, double step,
        double value, string name, Action<double> onChanged, out SettingsSliderPaint rail)
    {
        var railPaint = new SettingsSliderPaint
        {
            Name = name + "Rail",
            Position = pos,
            Size = size,
        };
        railPaint.Configure(min, max, SettingsPalette.Cyan);
        railPaint.SetValue(value);
        parent.AddChild(railPaint);
        rail = railPaint;

        var slider = new HSlider
        {
            Name = name,
            Position = pos,
            Size = size,
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        var empty = new StyleBoxEmpty();
        slider.AddThemeStyleboxOverride("slider", empty);
        slider.AddThemeStyleboxOverride("grabber_area", empty);
        slider.AddThemeStyleboxOverride("grabber_area_highlight", empty);
        Texture2D grabber = SettingsVisualFactory.CreateGrabber(SettingsPalette.Cyan, false);
        Texture2D grabberHover = SettingsVisualFactory.CreateGrabber(SettingsPalette.Cyan, true);
        slider.AddThemeIconOverride("grabber", grabber);
        slider.AddThemeIconOverride("grabber_highlight", grabberHover);
        slider.AddThemeIconOverride("grabber_disabled", grabber);
        parent.AddChild(slider);
        slider.ValueChanged += value => onChanged(value);
        return slider;
    }

    private Button MakeSettingsFooterButton(Control parent, string text, Vector2 pos, Vector2 size, Action onPressed,
        bool primary, bool danger = false)
    {
        Color accent = danger ? new Color("#FF7A7A") : SettingsPalette.Cyan;
        var btn = new Button
        {
            Name = "SettingsFooter" + text,
            Text = text,
            Position = pos,
            Size = size,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        btn.AddThemeFontOverride("font", LobbyFonts.CjkMedium);
        btn.AddThemeFontSizeOverride("font_size", primary ? 14 : 12);
        btn.AddThemeColorOverride("font_color", primary ? new Color("#04151A") : (danger ? new Color("#FFC1C1") : new Color("#DCE9F8")));
        btn.AddThemeColorOverride("font_hover_color", primary ? new Color("#021013") : Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", primary ? new Color("#021013") : Colors.White);
        btn.AddThemeColorOverride("font_focus_color", primary ? new Color("#021013") : Colors.White);
        btn.AddThemeColorOverride("font_disabled_color", new Color(0.56f, 0.66f, 0.79f, 0.50f));

        StyleBoxFlat FooterStyle(Color bg, Color border, Color shadow)
        {
            return new StyleBoxFlat
            {
                BgColor = bg,
                BorderColor = border,
                BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
                ShadowColor = shadow,
                ShadowSize = primary ? 12 : 0,
                ShadowOffset = new Vector2(0f, 4f),
            };
        }

        if (primary)
        {
            btn.AddThemeStyleboxOverride("normal", FooterStyle(new Color(0.18f, 0.90f, 0.84f, 0.96f), new Color(0.70f, 1f, 0.96f, 0.66f), new Color(0.08f, 0.74f, 0.70f, 0.20f)));
            btn.AddThemeStyleboxOverride("hover", FooterStyle(new Color(0.46f, 0.98f, 0.92f, 1f), Colors.White, new Color(0.18f, 0.88f, 0.82f, 0.28f)));
            btn.AddThemeStyleboxOverride("pressed", FooterStyle(new Color(0.12f, 0.72f, 0.68f, 1f), new Color(0.62f, 0.96f, 0.92f, 0.82f), new Color(0f, 0f, 0f, 0f)));
            btn.AddThemeStyleboxOverride("disabled", FooterStyle(new Color(0.12f, 0.22f, 0.29f, 0.72f), new Color(0.48f, 0.68f, 0.78f, 0.24f), new Color(0f, 0f, 0f, 0f)));
        }
        else
        {
            btn.AddThemeStyleboxOverride("normal", FooterStyle(new Color(0.060f, 0.108f, 0.178f, 0.92f), new Color(0.62f, 0.78f, 1f, 0.18f), new Color(0f, 0f, 0f, 0f)));
            btn.AddThemeStyleboxOverride("hover", FooterStyle(new Color(0.085f, 0.148f, 0.238f, 0.98f), SettingsPalette.A(accent, 0.58f), new Color(0f, 0f, 0f, 0f)));
            btn.AddThemeStyleboxOverride("pressed", FooterStyle(new Color(0.045f, 0.082f, 0.138f, 1f), SettingsPalette.A(accent, 0.44f), new Color(0f, 0f, 0f, 0f)));
            btn.AddThemeStyleboxOverride("disabled", FooterStyle(new Color(0.042f, 0.068f, 0.108f, 0.68f), new Color(0.55f, 0.68f, 0.84f, 0.10f), new Color(0f, 0f, 0f, 0f)));
        }
        btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        btn.Pressed += onPressed;
        btn.AddThemeColorOverride("font_disabled_color", new Color("#8da4be"));
        btn.MouseEntered += () => { if (!btn.Disabled) btn.SelfModulate = new Color(1.12f, 1.14f, 1.16f); };
        btn.MouseExited += () => btn.SelfModulate = Colors.White;
        parent.AddChild(btn);
        return btn;
    }

    /* ------------------------------------------------------------------ */
    /* 大厅环境与 3D 展台                                                    */
    /* ------------------------------------------------------------------ */

    private void BuildEnvironmentAndCamera()
    {
        _camera = new Camera3D { Name = "MainCamera", Fov = 52f, Near = 0.1f, Far = 16000f, Current = true };
        AddChild(_camera);
    }

    private void BuildLobbyStageLegacy()
    {
        _lobbyRoot = new Node3D { Name = "LobbyStage" };
        AddChild(_lobbyRoot);
        var st = GameData.Style(_selectedTrack.IsEndless ? TrackTheme.Redwood : _selectedTrack.Theme);
        _accentA = st.AccentA;
        _accentB = st.AccentB;

        _lobbySky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color("#050912"),
            SkyHorizonColor = st.AccentA.Darkened(0.76f).Lerp(new Color("#131c35"), 0.6f),
            GroundBottomColor = new Color("#03050a"),
            GroundHorizonColor = st.AccentB.Darkened(0.78f).Lerp(new Color("#0d1428"), 0.6f),
            SunAngleMax = 12f,
        };
        _lobbyEnvironment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _lobbySky },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#7f98c4"),
            AmbientLightEnergy = 0.5f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.05f,
            GlowEnabled = true,
            GlowIntensity = 0.85f,
            GlowBloom = 0.16f,
            GlowHdrThreshold = 1.35f,
            SsaoEnabled = true,
            SsaoIntensity = 1.8f,
            SsrEnabled = true,
            SsrMaxSteps = 96,
            FogEnabled = true,
            FogLightColor = new Color("#0b1326"),
            FogDensity = 0.0045f,
        };
        RenderQuality.ApplyEnvironment(_lobbyEnvironment);
        _lobbyEnv = new WorldEnvironment { Environment = _lobbyEnvironment };
        _lobbyRoot.AddChild(_lobbyEnv);
        _lobbyKey = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-34f, -38f, 0f),
            LightColor = new Color("#fff3dd"),
            LightEnergy = 1.75f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = RenderQuality.LobbyShadowDistance,
        };
        _lobbyRoot.AddChild(_lobbyKey);
        _lobbyCyan = new OmniLight3D { Position = new Vector3(-5.8f, 3.6f, 2.4f), LightColor = st.AccentA, LightEnergy = 6.5f, OmniRange = 14f, ShadowEnabled = false };
        _lobbyRoot.AddChild(_lobbyCyan);
        _lobbyPink = new OmniLight3D { Position = new Vector3(5.8f, 3.2f, -1.8f), LightColor = st.AccentB, LightEnergy = 5.5f, OmniRange = 13f, ShadowEnabled = false };
        _lobbyRoot.AddChild(_lobbyPink);

        var floorMat = new StandardMaterial3D { AlbedoColor = new Color("#080d17"), Metallic = 0.72f, Roughness = 0.17f };
        var floor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(90f, 90f) },
            MaterialOverride = floorMat,
            Position = new Vector3(0f, -0.02f, 0f),
        };
        _lobbyRoot.AddChild(floor);
        var platformMat = new StandardMaterial3D { AlbedoColor = new Color("#141c2d"), Metallic = 0.82f, Roughness = 0.2f };
        var platform = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 4.2f, BottomRadius = 4.38f, Height = 0.22f, RadialSegments = 96, Rings = 6 },
            MaterialOverride = platformMat,
            Position = new Vector3(0f, 0.09f, 0f),
        };
        _lobbyRoot.AddChild(platform);
        _lobbyGlowA = MeshBatch.EmissiveMaterial(st.AccentA, 1.9f);
        _lobbyGlowB = MeshBatch.EmissiveMaterial(st.AccentB, 2.0f);
        var ringA = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 4.33f, OuterRadius = 4.41f, Rings = 96, RingSegments = 12 },
            MaterialOverride = _lobbyGlowA,
            Position = new Vector3(0f, 0.2f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _lobbyRoot.AddChild(ringA);
        var frame = new MeshBatch();
        frame.Box(new Vector3(-4.95f, 2.05f, -4.2f), new Vector3(0.36f, 4.1f, 0.36f), Colors.White);
        frame.Box(new Vector3(4.95f, 2.05f, -4.2f), new Vector3(0.36f, 4.1f, 0.36f), Colors.White);
        frame.Box(new Vector3(0f, 4.08f, -4.2f), new Vector3(10.3f, 0.36f, 0.36f), Colors.White);
        frame.Commit(_lobbyRoot, "GarageArch", new StandardMaterial3D { AlbedoColor = new Color("#101725"), Metallic = 0.75f, Roughness = 0.25f });
        var strips = new MeshBatch();
        strips.Box(new Vector3(-4.95f, 2.05f, -3.96f), new Vector3(0.07f, 3.82f, 0.07f), Colors.White);
        strips.Box(new Vector3(4.95f, 2.05f, -3.96f), new Vector3(0.07f, 3.82f, 0.07f), Colors.White);
        strips.Commit(_lobbyRoot, "GarageNeonA", _lobbyGlowA, false);
        var stripsB = new MeshBatch();
        stripsB.Box(new Vector3(0f, 4.08f, -3.96f), new Vector3(9.9f, 0.07f, 0.07f), Colors.White);
        stripsB.Box(new Vector3(-8.2f, 0.22f, -1.8f), new Vector3(2.8f, 0.06f, 0.14f), Colors.White);
        stripsB.Box(new Vector3(8.2f, 0.22f, -1.8f), new Vector3(2.8f, 0.06f, 0.14f), Colors.White);
        stripsB.Commit(_lobbyRoot, "GarageNeonB", _lobbyGlowB, false);

        var wallTitle = new Label3D
        {
            Text = "HORIZONS",
            Font = AppFonts.Display,
            FontSize = 86,
            PixelSize = 0.0065f,
            Modulate = new Color("#93b2d2"),
            OutlineSize = 14,
            OutlineModulate = new Color("#111c32"),
            Position = new Vector3(0f, 3.25f, -4.42f),
        };
        _lobbyRoot.AddChild(wallTitle);

        _turntable = new Node3D { Name = "VehicleTurntable", Position = new Vector3(0f, 0.22f, 0f) };
        _lobbyRoot.AddChild(_turntable);
        _lobbyVehicle = new VehicleVisual { Name = "ShowcaseVehicle" };
        _turntable.AddChild(_lobbyVehicle);
        _lobbyVehicle.Build(_selectedVehicle);
        _lobbyVehicle.Scale = Vector3.One * 0.88f;

        _camera.Position = new Vector3(6.4f, 2.72f, 7.7f);
        _camera.Fov = 44f;
        _camera.LookAt(new Vector3(0.0f, 0.9f, 0f), Vector3.Up);
    }

    private void FreeLobbyStage()
    {
        if (_lobbyRoot != null)
        {
            _lobbyRoot.QueueFree();
            _lobbyRoot = null;
        }
        _turntable = null;
        _lobbyVehicle = null;
    }

    private void RebuildLobbyVehicle()
    {
        if (_turntable == null) return;
        if (_lobbyVehicle != null) _lobbyVehicle.QueueFree();
        _lobbyVehicle = new VehicleVisual { Name = "ShowcaseVehicle" };
        _turntable.AddChild(_lobbyVehicle);
        _lobbyVehicle.Build(_selectedVehicle);
        _lobbyVehicle.Scale = Vector3.One * 0.88f;
    }

    private void ApplyLobbyThemeLegacy()
    {
        var st = GameData.Style(_selectedTrack.IsEndless ? TrackTheme.Redwood : _selectedTrack.Theme);
        _accentA = st.AccentA;
        _accentB = st.AccentB;
        if (_lobbySky != null)
        {
            _lobbySky.SkyHorizonColor = st.AccentA.Darkened(0.76f).Lerp(new Color("#131c35"), 0.6f);
            _lobbySky.GroundHorizonColor = st.AccentB.Darkened(0.78f).Lerp(new Color("#0d1428"), 0.6f);
        }
        if (_lobbyCyan != null) _lobbyCyan.LightColor = st.AccentA;
        if (_lobbyPink != null) _lobbyPink.LightColor = st.AccentB;
        if (_lobbyGlowA != null) { _lobbyGlowA.Emission = st.AccentA; _lobbyGlowA.AlbedoColor = st.AccentA.Darkened(0.35f); }
        if (_lobbyGlowB != null) { _lobbyGlowB.Emission = st.AccentB; _lobbyGlowB.AlbedoColor = st.AccentB.Darkened(0.35f); }
        if (_lobbyBackdrop != null) _lobbyBackdrop.SetAccent(st.AccentA, st.AccentB);
        if (_lobbyInfoAccent != null) _lobbyInfoAccent.Color = st.AccentA;
        _lblLobbyLive?.AddThemeColorOverride("font_color", st.AccentA);
        _lblTrackPreviewHint?.AddThemeColorOverride("font_color", st.AccentA);
        if (_trackMetricBars.Count >= 3)
        {
            _trackMetricBars[0].Color = st.AccentA;
            _trackMetricBars[1].Color = st.AccentB;
            _trackMetricBars[2].Color = new Color("#f1cc78");
        }
        _lblTrackLength?.AddThemeColorOverride("font_color", st.AccentA.Lightened(0.16f));
        if (_startBtn != null) ApplyStartButtonStyle(_startBtn, st.AccentA);
    }

    private static void ApplyStartButtonStyle(Button btn, Color accent)
    {
        Color fill = new(0.045f + accent.R * 0.08f, 0.09f + accent.G * 0.08f, 0.15f + accent.B * 0.08f, 0.98f);
        StyleBoxFlat Make(Color bg, Color border, float shadowSize)
        {
            var style = CardStyle(bg, border, 2f, 14);
            style.ShadowColor = new Color(accent.R, accent.G, accent.B, 0.28f);
            style.ShadowSize = (int)MathF.Round(shadowSize);
            style.ShadowOffset = new Vector2(0f, 5f);
            return style;
        }
        btn.AddThemeStyleboxOverride("normal", Make(fill, accent, 14f));
        btn.AddThemeStyleboxOverride("hover", Make(fill.Lightened(0.13f), Colors.White, 18f));
        btn.AddThemeStyleboxOverride("pressed", Make(fill.Lightened(0.22f), Colors.White, 4f));
    }

    private static Font LabelFont => AppFonts.Display;

    /* ------------------------------------------------------------------ */
    /* 大厅交互与选择                                                        */
    /* ------------------------------------------------------------------ */

    private Label _lblTrackLength = null!, _lblTrackDifficulty = null!, _lblTrackPreviewHint = null!;

    private void ShowLobby()
    {
        RenderQuality.SetMultiplayerLite(false, _showcaseQuality);
        RenderQuality.ApplyViewport(GetViewport());
        if (_selectedTrack.Id == "workshop")
        {
            // 首次进入或从比赛返回大厅：生成一张全新随机赛道并展示；
            // 停在大厅里切换载具不会反复重掷，保证所见即所跑。
            if (!_network.Active && (_workshopVisited || !_workshopRolled))
                RollWorkshopPreview(_workshopVisited ? "lobby-return" : "lobby-enter");
            _workshopVisited = true;
        }
        _audio?.SetVehicle(_selectedVehicle.Id);
        _audio?.SetRaceActive(false);
        _audio?.SetLobbyActive(true);
        _gameMusic?.EnterLobbyMode();
        _screen = RootScreen.Lobby;
        _settingsOpen = false;
        _settingsFromPause = false;
        if (_settingsScrim != null) _settingsScrim.Visible = false;
        _galleryOpen = false;
        if (_galleryScrim != null) _galleryScrim.Visible = false;
        _hud.Visible = false;
        _pausePanel.Visible = false;
        _resultsPanel.Visible = false;
        _lobbyUi.Visible = true;
        BuildLobbyStage();
        GetViewport().Scaling3DScale = 1f;
        UpdateLobbyUi();
        CallDeferred("ShowPendingNetworkMessage");
    }

    private void UpdateLobbyUiLegacy()
    {
        var td = _selectedTrack;
        var st = GameData.Style(td.IsEndless ? TrackTheme.Redwood : td.Theme);
        _lblTrackBadge.Text = td.Id == "workshop"
            ? $"{td.ModeLabel}  ·  {GameData.ThemeLabel(td.Theme)}  ·  种子 {td.Seed % 100000:0000}"
            : $"{td.ModeLabel}  ·  {td.Region}";
        _lblTrackBadge.AddThemeColorOverride("font_color", st.AccentA);
        _lblTrackName.Text = td.Name;
        _lblTrackLength.Text = td.LengthText;
        _lblTrackDifficulty.Text = $"{new string('◆', td.Difficulty)}{new string('◇', 5 - td.Difficulty)}";
        _lblTrackDesc.Text = LobbyTrackDescription(td);
        _lblTrackTags.Text = "# " + string.Join("   # ", td.Tags);
        _lblPbHome.Text = PlayerProfile.FormatSelectedRecord(td);
        _lblPbSummary.Text = $"已完成 {PlayerProfile.CompletedTrackCount}/{GameData.Tracks.Length} 项个人记录";
        _lobbyTrackPreview.SetRoute(td, st.AccentA, st.AccentB, false);
        _lblTrackPreviewHint.Text = td.Id == "workshop"
            ? $"SEED {td.Seed % 100000:0000} · R 重掷"
            : (td.IsEndless ? "DYNAMIC ROUTE" : "LIVE ROUTE");

        for (int i = 0; i < _trackCards.Count; i++)
        {
            var def = GameData.Tracks[i];
            var view = _trackCards[i];
            var defStyle = GameData.Style(def.Theme);
            bool selected = def.Id == td.Id;
            var rec = GameData.Vehicles.FirstOrDefault(v => v.Id == RecommendedVehicleId(def.Id)) ?? GameData.Vehicles[0];
            view.Region.Text = def.Id == "workshop" ? GameData.ThemeLabel(def.Theme) : def.Region;
            view.Name.Text = def.ShortName;
            view.Spec.Text = $"{def.LengthText}";
            view.Mode.Text = $"{def.ModeLabel}  ·  {new string('◆', Mathf.Clamp(def.Difficulty, 0, 5))}{new string('◇', Mathf.Max(0, 5 - def.Difficulty))}";
            if (def.Id == "workshop") view.Route.SetRoute(def, defStyle.AccentA, defStyle.AccentB, true);
            ApplyCardStyle(view.Button, selected, defStyle.AccentA);
            view.AccentBar.Color = WithAlpha(defStyle.AccentA, selected ? 1f : 0.32f);
            view.Index.AddThemeColorOverride("font_color", selected ? defStyle.AccentA : new Color("#6e87a7"));
            view.Region.AddThemeColorOverride("font_color", selected ? new Color("#bfd3e9") : new Color("#6d84a1"));
            view.Name.AddThemeColorOverride("font_color", selected ? Colors.White : new Color("#cbd9eb"));
            view.Spec.AddThemeColorOverride("font_color", selected ? new Color("#e1edf9") : new Color("#99afc9"));
            view.Mode.AddThemeColorOverride("font_color", selected ? defStyle.AccentB : new Color("#748ba7"));
            view.Best.Text = PlayerProfile.FormatTrackRecord(def);
            view.Best.AddThemeColorOverride("font_color", selected ? new Color("#dcecff") : new Color("#809bb9"));
            view.Car.SetVehicle(rec, defStyle.AccentA, selected);
            view.CarLabel.AddThemeColorOverride("font_color", selected ? defStyle.AccentA : new Color("#7a92b0"));
        }

        var vd = _selectedVehicle;
        _lblVehName.Text = vd.Name;
        _lblVehMeta.Text = $"{vd.ClassName}  ·  {vd.Drive}";
        _lblVehMeta.AddThemeColorOverride("font_color", st.AccentA);
        _lblVehTagline.Text = vd.Tagline;
        _lobbyVehStats.SetVehicle(vd, st.AccentA, st.AccentB);
        _lblVehTris.Text = $"{(vd.TriCount > 0 ? $"{vd.TriCount:N0} 三角面" : vd.Badge)}   ·   {vd.TankLiters:0} L 油箱";
        _lblVehTris.AddThemeColorOverride("font_color", st.AccentA);
        _lblVehRatings.Text = $"{vd.EngineLabel}  ·  {vd.Drive}\n{vd.LiveryName}";
        _lblVehSource.Text = SourceSummary(vd);
        for (int i = 0; i < _vehicleCards.Count; i++)
        {
            var def = GameData.Vehicles[i];
            var view = _vehicleCards[i];
            bool selected = def.Id == vd.Id;
            ApplyCardStyle(view.Button, selected, st.AccentA);
            view.AccentBar.Color = selected ? st.AccentA : WithAlpha(def.Primary.Lerp(new Color("#7893b4"), 0.35f), 0.62f);
            view.Glyph.SetVehicle(def, selected ? st.AccentA : def.Accent, selected);
            view.Name.AddThemeColorOverride("font_color", selected ? Colors.White : new Color("#cbd9eb"));
            view.ClassName.AddThemeColorOverride("font_color", selected ? new Color("#c0d3e8") : new Color("#7f97b5"));
            view.Index.AddThemeColorOverride("font_color", selected ? st.AccentA : new Color("#7189a8"));
        }
        ApplyLobbyTheme();
        if (_settingsOpen) RefreshSettingsUi();
    }

    private void SelectTrack(int index)
    {
        if (_screen != RootScreen.Lobby || _fadePhase != 0) return;
        index = (index % GameData.Tracks.Length + GameData.Tracks.Length) % GameData.Tracks.Length;
        if (_selectedTrack == GameData.Tracks[index]) return;
        if (_selectedTrack.Id == "hongkong") _weatherVariant = PlayerProfile.WeatherVariant;
        _selectedTrack = GameData.Tracks[index];
        if (_selectedTrack.Id == "hongkong") _weatherVariant = 0;
        if (_selectedTrack.Id == "workshop")
        {
            RollWorkshopPreview("select");
            _workshopVisited = true;
        }
        _audio?.PlayUiClick();
        UpdateLobbyUi();
    }

    private void EnterWorkshop()
    {
        _selectedTrack = GameData.Track("workshop");
        RollWorkshopPreview("menu");
        _workshopVisited = true;
        _lobbyUi.Show();
        UpdateLobbyUi();
    }

    private void RollWorkshopPreview(string reason)
    {
        int? seed = _workshopForcedSeed;
        int? theme = _workshopForcedTheme;
        _workshopForcedSeed = null;
        _workshopForcedTheme = null;
        GameData.PrepareWorkshopRun(seed, theme);
        _selectedTrack = GameData.Track("workshop");
        _workshopRolled = true;
        TrackDef def = _selectedTrack;
        GD.Print($"[Workshop] roll reason={reason} seed={def.Seed} theme={def.Theme}({GameData.ThemeLabel(def.Theme)}) " +
                 $"length={def.LengthMeters:0}m halfWidth={def.HalfWidth:0.0}m target={def.TargetTimeSeconds:0}s name=\"{def.Name}\"");
    }

    private void RerollWorkshopInLobby()
    {
        if (_screen != RootScreen.Lobby || _fadePhase != 0 || _selectedTrack.Id != "workshop") return;
        RollWorkshopPreview("reroll");
        _workshopVisited = true;
        _audio?.PlayUiClick();
        UpdateLobbyUi();
    }

    private void SelectVehicle(int index)
    {
        if (_screen != RootScreen.Lobby || _fadePhase != 0) return;
        if (_galleryOpen) return;
        VehicleDef[] deck = HomeGarageDeck();
        index = (index % deck.Length + deck.Length) % deck.Length;
        if (_selectedVehicle.Id == deck[index].Id) return;
        _selectedVehicle = deck[index];
        if (_network.Active && !_network.IsHost) _network.UpdateVehicle(_selectedVehicle.Id);
        _audio?.PlayUiClick();
        _audio?.SetVehicle(_selectedVehicle.Id);
        UpdateLobbyUi();
        RebuildLobbyVehicle();
    }

    private void BeginFadeToRace()
    {
        if (_galleryOpen) return;
        if (NetworkRacing && _screen == RootScreen.Results)
        {
            _network.RequestRoom();
            if (_network.ReturnRequested) _resultsRestartButton.Text = "等待对手返回房间…";
            return;
        }
        if ((NetworkRacing && _screen == RootScreen.Racing) || _fadePhase != 0) return;
        if (_screen == RootScreen.Lobby && !_selectedTrack.Available)
        {
            ShowToast($"{_selectedTrack.ShortName}地图数据未安装", new Color("#7fe4ff"));
            return;
        }
        _retryLaunch = _screen == RootScreen.Results;
        _audio?.PlayUiConfirm();
        _fadePhase = 1;
        _fadeMidAction = () =>
        {
            FreeLobbyStage();
            _lobbyUi.Visible = false;
            StartRaceImmediate(false);
        };
    }

    private void BeginFadeToLobby()
    {
        if (_fadePhase != 0) return;
        if (_network.Active) _network.Close();
        _fadePhase = 1;
        _fadeMidAction = () =>
        {
            FreeRace();
            ShowLobby();
        };
    }

    /* ------------------------------------------------------------------ */
    /* 比赛初始化与主循环                                                    */
    /* ------------------------------------------------------------------ */

    private void FreeRace()
    {
        if (_headlightL != null) { _headlightL.QueueFree(); _headlightL = null; }
        if (_headlightR != null) { _headlightR.QueueFree(); _headlightR = null; }
        if (_raceVehicle != null) { _raceVehicle.QueueFree(); _raceVehicle = null; }
        ClearRaceOpponents();
        _nitroOuterL = _nitroOuterR = _nitroInnerL = _nitroInnerR = null;
        _nitroOuterMat = _nitroInnerMat = null;
        _nitroLight = null;
        if (_world != null) { _world.QueueFree(); _world = null; }
        _physics = null;
        _paused = false;
        _pausePanel.Visible = false;
        _resultsPanel.Visible = false;
        _hud.Visible = false;
    }

    private void StartRaceImmediate(bool fromCli)
    {
        if (!_selectedTrack.Available)
        {
            if (fromCli)
            {
                GD.PushError($"[{_selectedTrack.Id}] {_selectedTrack.ShortName}地图数据尚未就绪");
                GetTree().Quit(1);
                return;
            }
            ShowLobby();
            ShowToast($"{_selectedTrack.ShortName}地图数据未安装", new Color("#7fe4ff"));
            return;
        }
        FreeRace();
        _loadStart = Time.GetTicksMsec();
        _fadeRect.Color = new Color(0.008f, 0.012f, 0.024f);
        _loadStatus.Text = "正在准备赛道\n\nEsc 取消";
        _loadStatus.Show();
        _raceLoad = LoadRace(fromCli).GetEnumerator();
    }

    private void CancelRaceLoad()
    {
        _raceLoad?.Dispose();
        _raceLoad = null;
        _loadStatus.Hide();
        FreeRace();
        _fadeAlpha = 0f;
        _fadePhase = 0;
        _fadeRect.Color = Colors.Transparent;
    }

    private void LogFirstRaceDraw()
    {
        RenderingServer.FramePostDraw -= LogFirstRaceDraw;
        GD.Print($"[RaceLoad] firstDraw={Time.GetTicksMsec() - _loadStart}ms process={Time.GetTicksMsec()}ms");
    }

    private void AdvanceRaceLoad()
    {
        try
        {
            if (_raceLoad!.MoveNext())
            {
                double elapsed = (Time.GetTicksMsec() - _loadStart) / 1000.0;
                _loadStatus.Text = $"{_raceLoad.Current}\n\n已用 {elapsed:0.0} 秒   ·   Esc 取消";
                GD.Print($"[RaceLoad] {Time.GetTicksMsec() - _loadStart}ms {_raceLoad.Current}");
                return;
            }
            _raceLoad.Dispose();
            _raceLoad = null;
            _loadStatus.Hide();
            if (_captureFrame >= 0) RenderingServer.FramePostDraw += LogFirstRaceDraw;
            GD.Print($"[RaceLoad] ready={Time.GetTicksMsec() - _loadStart}ms");
        }
        catch (Exception error)
        {
            GD.PushError($"[RaceLoad] {_loadStatus.Text}: {error}");
            CancelRaceLoad();
            if (_raceArgs) { GetTree().Quit(1); return; }
            if (_network.Active) _network.Close();
            ShowLobby();
            ShowToast("赛道加载失败，请重试", new Color("#FFBA85"));
        }
    }

    private IEnumerable<string> LoadRace(bool fromCli)
    {
        bool fullWorld = _selectedTrack.IsWorld && !NetworkRacing && _liteOverride == null;
        if (_selectedTrack.Id == "hongkong")
            RenderQuality.SetMode(_liteOverride == true ? RenderQualityMode.MultiplayerLite : RenderQualityMode.HarbourNight);
        else
            RenderQuality.SetMultiplayerLite(_liteOverride ?? PlayerProfile.MultiplayerLiteRendering, _showcaseQuality || fullWorld);
        RenderQuality.SetEndlessSoloCity(_selectedTrack.IsEndless && !NetworkRacing);
        GD.Print($"[RaceLoad] mode={RenderQuality.Mode} start={Time.GetTicksMsec()}ms");
        RenderQuality.ApplyViewport(GetViewport());
        if (_selectedTrack.Id == "zurich" && RenderQuality.IsShowcase && !_showcaseQuality)
        {
            // Retain full geometry and native HUD. Limit the cost of multisampling wet streets.
            GetViewport().Msaa3D = Viewport.Msaa.Disabled;
            GetViewport().Scaling3DScale = .88f;
            RenderingServer.DirectionalShadowAtlasSetSize(2048, false);
        }
        if (_selectedTrack.Id == "workshop" && !_workshopRolled)
        {
            // CLI 直接开赛或跳过大厅选图时，先掷出与预览一致的随机赛程。
            RollWorkshopPreview(fromCli ? "cli-race" : "race-auto");
            _workshopVisited = true;
        }
        _lobbyUi.Visible = false;
        if (fromCli) FreeLobbyStage();
        if (RenderQuality.IsMultiplayerLite) VehicleVisual.TrimGlbCache(_selectedVehicle.Id, 1);
        _world = new RaceWorld(_selectedTrack, staged: true);
        _hkPassed.Clear(); _hkAge=3; _hkPrevious=0; _hkCaption.Visible=false;
        foreach (string stage in _world.BuildStages(_startS >= 0f ? _startS : 8f)) yield return stage;
        yield return "检查赛道与场景";
        _world.SetWeatherVariant(_weatherVariant);
        AddChild(_world);
        yield return "布置观众与起点";
        _world.BuildCrowd();
        _minimap.Configure(
            _world.Route,
            _world.Gates,
            _font,
            _world.CurrentStyle.AccentA,
            _world.CurrentStyle.AccentB);
        _physics = new VehiclePhysics(_selectedVehicle, _world.Route, RaceRules.FuelTankScale(_world.Def));
        _physics.SetJumpRamps(_world.JumpRamps);
        _physics.SetSpeedPads(_world.SpeedPads);
        if (_startS >= 0f) _physics.ResetAt(_startS, true);
        if (NetworkRacing && !_network.IsHost) _physics.ResetAt(_physics.Proj.S, true, -2.8f);
        var gateObstacles = new List<RouteObstacle>();
        foreach (CheckpointGate gate in _world.Gates)
        {
            foreach (Vector3 postBase in new[] { gate.Info.LeftBase, gate.Info.RightBase })
            {
                gateObstacles.Add(new RouteObstacle
                {
                    BasePosition = postBase,
                    Radius = gate.Info.PostRadius,
                    Height = gate.Info.PostHeight,
                    S = gate.Info.S,
                    Lateral = gate.Info.HalfSpan * (postBase == gate.Info.LeftBase ? -1f : 1f),
                    Label = gate.Info.IsStart ? "起点门柱" : gate.Info.IsFinish ? "终点门柱" : $"检查点 {gate.Info.Index} 门柱",
                });
            }
        }
        _physics.SetObstacles(gateObstacles);
        yield return "加载参赛车辆";
        BuildRaceOpponents(gateObstacles);
        yield return "准备发车";
        _nextGateIndex = 0;
        while (_nextGateIndex < _world.Gates.Count &&
               _world.Gates[_nextGateIndex].Info.S <= _physics.Proj.S + 2f)
            _nextGateIndex++;
        _prevRaceS = _physics.Proj.S;
        _playerRaceS = _prevRaceS;
        _audio?.SetVehicle(_selectedVehicle.Id);
        _audio?.SetLobbyActive(false);
        _audio?.SetRaceActive(true);
        _gameMusic?.EnterRaceMode();
        _lastNitroTriggers = 0;
        _lastJumpLandings = 0;
        _lastSpeedPadTriggers = 0;
        _raceVehicle = new VehicleVisual { Name = "PlayerVehicle" };
        AddChild(_raceVehicle);
        _raceVehicle.Build(_selectedVehicle);
        BuildNitroVfx();
        _nitroWasReady = false;
        _nitroWasActive = false;
        _raceVehicle.Sync(_physics, 0.016f);
        BuildHeadlights();
        if (!string.IsNullOrWhiteSpace(OS.GetEnvironment("APEX_PERF_SWEEP")))
        {
            AddChild(new SwissPerfSweep
            {
                Route = _world.Route,
                TrackId = _selectedTrack.Id,
                ReportPath = OS.GetEnvironment("APEX_PERF_SWEEP").Trim(),
            });
        }
        _screen = RootScreen.Racing;
        _raceTime = 0f;
        bool tourCapture = !string.IsNullOrEmpty(OS.GetEnvironment("APEX_CITY_TOUR_DIR")) ||
                           !string.IsNullOrEmpty(OS.GetEnvironment("APEX_TRACK_TOUR_DIR"));
        _soloLaunchCounting = !NetworkRacing && !tourCapture &&
                              !(_autoDrive && _captureFrame >= 0);
        _soloLaunchDuration = _retryLaunch ? 3f : NetworkRaceSession.CountdownSeconds;
        _soloLaunchRemaining = _soloLaunchDuration;
        _soloLaunchGoRemaining = 0f;
        _soloLaunchBeeps = 0;
        _retryLaunch = false;
        _finishCeremonyRemaining = 0f;
        _finalStretchAnnounced = false;
        _finishBanner.Visible = false;
        _finishBannerTime.Visible = false;
        _networkOverlay?.HideSolo();
        _playerFinishTime = 0f;
        _networkSnapshotTimer = 0f;
        _networkLocalPoseReady = false;
        _networkOpponentFinishNotified = false;
        _networkOpponentFuelOut = false;
        _networkQaStartSet = false;
        _networkQaCollisionInjected = false;
        _networkQaMaxLocalError = 0f;
        _networkQaMaxRemoteError = 0f;
        _networkQaGuestHits = 0;
        _networkQaHostHits = 0;
        _runTopSpeedKph = 0f;
        _leftStart = false;
        _lastZone = _world.Route.ZoneAt(_physics.Proj.S);
        _lastTunnelIndex = -1;
        _paused = false;
        _hud.Visible = !(_captureFrame > 0 && Array.IndexOf(OS.GetCmdlineUserArgs(), "--clean-frame") >= 0);
        _pausePanel.Visible = false;
        _resultsPanel.Visible = false;
        _world.UpdateAtmosphere(_physics.Proj.S);
        SnapCameraBehind();
        UpdateHeadlights();
        if (_crowdQaCam) SnapCrowdQaCamera();
        UpdateHud(0f);
        _camFov = CurrentChaseProfile().FovBase;
        _fadeAlpha = fromCli ? 0f : 1f;
        _fadePhase = fromCli ? 0 : 2;
        if (fromCli) _fadeRect.Color = new Color(0.01f, 0.015f, 0.03f, 0f);
        GD.Print($"[ApexNative] race ready track={_selectedTrack.Id} vehicle={_selectedVehicle.Id} " +
                 $"length={_world.Route.Length:0.0}m glb={_raceVehicle.UsingGlb} tris={_raceVehicle.RenderedTriangles} " +
                 $"crowd={CrowdSystem.SpawnedCount} crowdTris={CrowdSystem.SpawnedTriangles} " +
                 $"gates={_world.Gates.Count} obstacles={_physics.ObstacleCount} opponents={SoloOpponentCount}");
        StartLapAudit();
        if (NetworkRacing)
        {
            _network.MarkLocalLoaded();
            if (!_network.RaceReady) ShowToast("等待对手载入赛道…", new Color("#7fe4ff"));
        }
    }

    private void SnapCameraBehind()
    {
        if (_physics == null) return;
        Vector3 fwd = new(Mathf.Sin(_physics.Yaw), 0f, Mathf.Cos(_physics.Yaw));
        ChaseCameraPose pose = ComputeChaseCameraPose(0f);
        _camera.Fov = pose.Fov;
        _camera.Position = _physics.Position - fwd * pose.Dist + Vector3.Up * pose.Height;
        _camera.LookAt(_physics.Position + fwd * pose.LookAhead + Vector3.Up * pose.LookY, Vector3.Up);
        _camFov = pose.Fov;
    }

    private void BuildHeadlights()
    {
        SpotLight3D Make(string name, float energy)
        {
            var light = new SpotLight3D
            {
                Name = name,
                LightColor = new Color("#fff0d4"),
                LightEnergy = energy,
                LightSpecular = 1.25f,
                ShadowEnabled = false,
                SpotRange = 42f,
                SpotAngle = 21f,
                SpotAngleAttenuation = 0.85f,
                SpotAttenuation = 0.82f,
            };
            AddChild(light);
            return light;
        }
        _headlightL = Make("HeadlightLeft", 0f);
        _headlightR = Make("HeadlightRight", 0f);
    }

    private void UpdateHeadlights()
    {
        if (_physics == null || _world == null || _headlightL == null || _headlightR == null) return;
        bool night = _world.CurrentStyle.Night;
        bool inTunnel = _world.IsInsideTunnel(_physics.Proj.S);
        float energy = night ? 11f : inTunnel ? 16f : 0f;
        if (_headlightL.LightEnergy != energy)
        {
            _headlightL.LightEnergy = energy;
            _headlightR.LightEnergy = energy;
        }
        if (energy <= 0f) return;
        Vector3 fwd = new(Mathf.Sin(_physics.Yaw), 0f, Mathf.Cos(_physics.Yaw));
        Vector3 right = new(fwd.Z, 0f, -fwd.X);
        void Aim(SpotLight3D light, float side)
        {
            Vector3 origin = _physics.Position + fwd * 2.05f + right * side * 0.68f + Vector3.Up * 0.62f;
            light.GlobalPosition = origin;
            light.LookAt(origin + fwd * 24f + Vector3.Down * 1.65f + right * side * 1.2f, Vector3.Up);
        }
        Aim(_headlightL, -1f);
        Aim(_headlightR, 1f);
    }

    private void SnapCrowdQaCamera()
    {
        if (_world == null) return;
        var route = _world.Route;
        const float s = 50.2f;
        var smp = route.Samples[Mathf.Clamp(Mathf.RoundToInt(route.WrapS(s) / route.Ds), 0, route.Samples.Length - 1)];
        const int side = -1;
        Vector3 eye = smp.Pos + smp.Right * side * (route.HalfWidth - 3.0f) + Vector3.Up * 2.25f;
        Vector3 target = smp.Pos + smp.Right * side * (route.HalfWidth + 6.15f) + Vector3.Up * 1.75f;
        _camera.Fov = 64f;
        _camera.Position = eye;
        _camera.LookAt(target, Vector3.Up);
        _camFov = 64f;
    }

    private void SwitchRaceVehicle(int index)
    {
        if (_screen != RootScreen.Racing || _paused || _physics == null || _raceVehicle == null) return;
        var vd = GameData.Vehicles[(index % GameData.Vehicles.Length + GameData.Vehicles.Length) % GameData.Vehicles.Length];
        if (vd.Id == _selectedVehicle.Id) return;
        _selectedVehicle = vd;
        _physics.SetVehicle(vd, refuel: false);
        _raceVehicle.Build(vd);
        _audio?.SetVehicle(vd.Id);
        BuildNitroVfx();
        _nitroWasReady = false;
        _nitroWasActive = false;
        ShowToast($"切换载具 · {vd.ShortName}", new Color("#7fe4ff"));
    }

    private void UpdateRace(double delta)
    {
        if (_physics == null || _world == null || _raceVehicle == null) return;
        float dt = Mathf.Clamp((float)delta, 0.0001f, 0.05f);
        if (_screen != RootScreen.Racing)
        {
            if (NetworkRacing) UpdateNetworkAfterLocalFinish(dt);
            return;
        }
        if (_paused) return;
        if (_finishCeremonyRemaining > 0f)
        {
            _finishCeremonyRemaining = Mathf.Max(0f, _finishCeremonyRemaining - dt);
            _world.UpdateAtmosphere(_physics.Proj.S);
            _raceVehicle.Sync(_physics, 0f);
            UpdateHeadlights();
            UpdateChaseCamera(dt);
            UpdateHud(dt);
            if (_finishCeremonyRemaining <= 0f) ShowResults(_pendingResultTitle, _pendingResultFuelOut);
            return;
        }
        if (NetworkRacing && !_network.RaceReady)
        {
            _world.UpdateAtmosphere(_physics.Proj.S);
            _raceVehicle.Sync(_physics, dt);
            UpdateHeadlights();
            UpdateChaseCamera(dt);
            UpdateHud(dt);
            return;
        }
        if (NetworkRacing && !_network.RaceRunning)
        {
            _world.UpdateAtmosphere(_physics.Proj.S);
            _raceVehicle.Sync(_physics, 0f);
            UpdateHeadlights();
            UpdateChaseCamera(dt);
            UpdateHud(0f);
            return;
        }
        if (!NetworkRacing && _soloLaunchCounting)
        {
            _soloLaunchRemaining = Mathf.Max(0f, _soloLaunchRemaining - dt);
            _world.UpdateAtmosphere(_physics.Proj.S);
            _raceVehicle.Sync(_physics, 0f);
            UpdateHeadlights();
            UpdateChaseCamera(dt);
            UpdateHud(0f);
            int lit = NetworkRaceOverlay.LitCount(true, false, _soloLaunchRemaining, _soloLaunchDuration);
            if (lit > _soloLaunchBeeps)
            {
                _soloLaunchBeeps = lit;
                _audio?.PlayUiClick();
            }
            if (_soloLaunchRemaining <= 0f)
            {
                _soloLaunchCounting = false;
                _soloLaunchGoRemaining = 1.6f;
                _audio?.PlayUiConfirm();
                _networkOverlay?.UpdateSolo(_selectedTrack.ShortName, _selectedVehicle.ShortName,
                    SoloOpponentCount + 1, 0f, true, _soloLaunchGoRemaining, _soloLaunchDuration);
            }
            else
            {
                _networkOverlay?.UpdateSolo(_selectedTrack.ShortName, _selectedVehicle.ShortName,
                    SoloOpponentCount + 1, _soloLaunchRemaining, false, 0f, _soloLaunchDuration);
            }
            return;
        }
        if (!NetworkRacing && _soloLaunchGoRemaining > 0f)
        {
            _soloLaunchGoRemaining = Mathf.Max(0f, _soloLaunchGoRemaining - dt);
            if (_soloLaunchGoRemaining <= 0f) _networkOverlay?.HideSolo();
            else
                _networkOverlay?.UpdateSolo(_selectedTrack.ShortName, _selectedVehicle.ShortName,
                    SoloOpponentCount + 1, 0f, true, _soloLaunchGoRemaining, _soloLaunchDuration);
        }
        bool onlineHost = NetworkRacing && _network.IsHost;
        bool onlineGuest = NetworkRacing && !_network.IsHost;
        int steps = Mathf.Clamp(Mathf.CeilToInt(_timeScale), 1, 8);
        DriveInput input = ReadDriveInput();
        for (int s = 0; s < steps; s++)
        {
            // 倍速自动驾驶时每个物理子步都重算走线，避免复用过期转向冲出弯道。
            DriveInput stepInput = _autoDrive ? ReadDriveInput() : input;
            if (onlineGuest)
            {
                _network.SendInput(stepInput);
                ApplyNetworkLocalCorrection(dt);
            }
            _physics.Update(dt, stepInput);
            _raceTime += dt;
            UpdateGateProgress();
            if (_opponent != null)
            {
                bool opponentFinishedEvent;
                if (onlineHost)
                {
                    opponentFinishedEvent = _opponent.AdvancePlayer(dt, _raceTime, _network.RemoteInput());
                    if (!_opponent.Finished && VehiclePhysics.ResolveVehicleCollision(_physics, _opponent.Physics))
                        _opponent.Visual.Sync(_opponent.Physics, dt);
                    if (!_opponent.Finished && _opponent.Physics.FuelEmpty) _networkOpponentFuelOut = true;
                    if (_opponent.Physics.FuelEmpty) _opponent.MarkFinished(_raceTime);
                }
                else if (onlineGuest)
                {
                    _opponent.AdvanceRemote(dt);
                    opponentFinishedEvent = false;
                }
                else
                {
                    opponentFinishedEvent = AdvanceSoloOpponents(dt, _raceTime);
                }
                if (opponentFinishedEvent)
                    ShowToast(OpponentDisplayName + " 已冲线 · 继续比赛争取完赛", new Color("#ffd166"));
            }
            if (_physics.ImpactThisFrame)
            {
                _impactShake = Mathf.Max(_impactShake, Mathf.Clamp(_physics.ImpactStrength * 0.025f, 0.04f, 0.22f));
                _audio?.PlayImpact(_physics.ImpactStrength);
            }
            if (!onlineGuest) CheckRaceFinish();
            if (onlineHost)
            {
                _networkSnapshotTimer -= dt;
                if (_networkSnapshotTimer <= 0f)
                {
                    BroadcastNetworkSnapshot();
                    _networkSnapshotTimer = 0.05f;
                }
            }
            if (_screen != RootScreen.Racing) break;
        }
        if (_physics.NitroTriggers > _lastNitroTriggers)
        {
            _lastNitroTriggers = _physics.NitroTriggers;
            _audio?.PlayNitroIgnite();
        }
        if (_physics.JumpLandings > _lastJumpLandings)
        {
            _lastJumpLandings = _physics.JumpLandings;
            _audio?.PlayNitroIgnite();
            ShowToast("飞坡氮气 · 5s 喷射加速", new Color("#ffd166"));
        }
        if (_physics.SpeedPadTriggers > _lastSpeedPadTriggers)
        {
            _lastSpeedPadTriggers = _physics.SpeedPadTriggers;
            _audio?.PlayNitroIgnite();
            ShowToast("加速路块 · 氮气 6s", new Color("#36e6ff"));
        }
        _audio?.UpdateAudio(dt * steps, _physics.SpeedKph,
            Mathf.Clamp(_physics.Rpm / Mathf.Max(1000f, _physics.RedlineRpm), 0f, 1.02f),
            _physics.ThrottleSmoothed, Mathf.Abs(_physics.SlipAngle), _physics.Offroad ? 0.85f : 0f,
            _physics.NitroActive, !_physics.Airborne);
        _runTopSpeedKph = Mathf.Max(_runTopSpeedKph, _physics.SpeedKph);
        _world.UpdateAtmosphere(_physics.Proj.S);
        UpdateTunnelCue();
        _raceVehicle.Sync(_physics, dt * steps);
        UpdateNitroVfx();
        UpdateHeadlights();
        UpdateChaseCamera(dt);
        UpdateHud(dt);
    }

    private void UpdateTunnelCue()
    {
        if (_world == null || _physics == null) return;
        int current = -1;
        float s = _world.Route.WrapS(_physics.Proj.S);
        for (int i = 0; i < _world.Tunnels.Count; i++)
        {
            TunnelInfo t = _world.Tunnels[i];
            if (s >= t.S0 && s <= t.S1) { current = i; break; }
        }
        if (current == _lastTunnelIndex) return;
        _lastTunnelIndex = current;
        if (current >= 0)
        {
            TunnelInfo tunnel = _world.Tunnels[current];
            ShowToast($"驶入隧道 · {tunnel.Name}", new Color("#ffe2a8"));
        }
    }

    private void UpdateGateProgress()
    {
        if (_world == null || _physics == null) return;
        var gates = _world.Gates;
        float curS = _physics.Proj.S;
        float length = _world.Route.Length;
        bool closed = _world.Route.Closed;
        float delta = curS - _prevRaceS;
        if (closed)
        {
            if (delta < -length * 0.5f) delta += length;
            else if (delta > length * 0.5f) delta -= length;
        }
        _playerRaceS += delta;
        while (_nextGateIndex >= 0 && _nextGateIndex < gates.Count)
        {
            CheckpointGate gate = gates[_nextGateIndex];
            float gateS = gate.Info.S;
            bool crossed;
            if (closed)
            {
                float dist = gateS - _prevRaceS;
                if (dist < -length * 0.5f) dist += length;
                else if (dist > length * 0.5f) dist -= length;
                crossed = delta >= -1e-4f && dist >= -0.05f && dist <= delta + 0.35f;
            }
            else
            {
                crossed = _prevRaceS < gateS && curS >= gateS;
            }
            if (!crossed) break;
            gate.SetPassed(true, true);
            _minimap.MarkGatePassed(gate.Info.Index);
            _audio?.PlayCheckpoint();
            if (gate.Info.IsStart)
                ShowToast($"出发 · {gate.Info.Title}", new Color("#fff3d3"));
            else if (gate.Info.IsFinish)
                ShowToast($"冲线 · {gate.Info.Title}", new Color("#ffe9a8"));
            else
                ShowToast($"检查点 {gate.Info.Index}/{Mathf.Max(1, gate.Info.Count - 1)} · {gate.Info.Title}",
                    _world.CurrentStyle.AccentA.Lerp(new Color("#ffd166"), 0.65f));
            _nextGateIndex++;
        }
        _prevRaceS = curS;
    }

    private void BuildNitroVfx()
    {
        if (_raceVehicle == null) return;
        var def = _selectedVehicle;
        _nitroOuterMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = new Color(0.24f, 0.62f, 1.0f, 0.86f),
            EmissionEnabled = true,
            Emission = new Color(0.22f, 0.58f, 1.0f),
            EmissionEnergyMultiplier = 4.2f,
        };
        _nitroInnerMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = new Color(1.0f, 0.83f, 0.52f, 0.94f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.76f, 0.38f),
            EmissionEnergyMultiplier = 5.4f,
        };
        float exhaustZ = -def.CarLength * 0.5f + 0.06f;
        float spread = Mathf.Clamp(def.CarWidth * 0.235f, 0.36f, 0.58f);
        float exhaustY = Mathf.Max(0.22f, def.WheelRadius * 0.64f);
        _nitroOuterL = MakeNitroFlame(_raceVehicle, _nitroOuterMat, new Vector3(-spread, exhaustY, exhaustZ), 1.28f, 0.085f);
        _nitroOuterR = MakeNitroFlame(_raceVehicle, _nitroOuterMat, new Vector3(spread, exhaustY, exhaustZ), 1.28f, 0.085f);
        _nitroInnerL = MakeNitroFlame(_raceVehicle, _nitroInnerMat, new Vector3(-spread, exhaustY, exhaustZ + 0.02f), 0.78f, 0.043f);
        _nitroInnerR = MakeNitroFlame(_raceVehicle, _nitroInnerMat, new Vector3(spread, exhaustY, exhaustZ + 0.02f), 0.78f, 0.043f);
        _nitroLight = new OmniLight3D
        {
            Name = "NitroGlow",
            Position = new Vector3(0f, exhaustY + 0.18f, exhaustZ - 0.55f),
            LightColor = new Color("#5ac8ff"),
            LightEnergy = 0f,
            OmniRange = 5.5f,
            ShadowEnabled = false,
            Visible = false,
        };
        _raceVehicle.AddChild(_nitroLight);
    }

    private static Node3D MakeNitroFlame(Node3D parent, Material material, Vector3 basePosition, float length, float radius)
    {
        // 尾焰以排气口为锚点，向车后（-Z）喷出；缩放枢轴即可保持根部贴合车尾。
        var pivot = new Node3D
        {
            Name = "NitroFlame",
            Position = basePosition,
            Rotation = new Vector3(-Mathf.Pi * 0.5f, 0f, 0f),
            Visible = false,
        };
        var mesh = new CylinderMesh
        {
            TopRadius = 0.002f,
            BottomRadius = radius,
            Height = length,
            RadialSegments = 10,
            Rings = 1,
            CapTop = false,
            CapBottom = false,
        };
        var mi = new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = material,
            Position = new Vector3(0f, length * 0.5f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        pivot.AddChild(mi);
        parent.AddChild(pivot);
        return pivot;
    }

    private void UpdateNitroVfx()
    {
        if (_physics == null || _nitroOuterL == null || _nitroOuterR == null || _nitroInnerL == null || _nitroInnerR == null) return;
        float env = _physics.NitroEnvelope;
        bool show = _physics.NitroActive && env > 0.012f;
        _nitroOuterL.Visible = show;
        _nitroOuterR.Visible = show;
        _nitroInnerL.Visible = show;
        _nitroInnerR.Visible = show;
        if (_nitroLight != null)
        {
            _nitroLight.Visible = show;
            _nitroLight.LightEnergy = show ? env * 3.2f : 0f;
        }
        if (!show) return;
        float flicker = 0.91f + 0.09f * Mathf.Sin(_raceTime * 47f);
        float length = 0.32f + 0.98f * env;
        float girth = (0.72f + 0.34f * env) * flicker;
        var outerScale = new Vector3(girth, length, girth);
        _nitroOuterL.Scale = outerScale;
        _nitroOuterR.Scale = outerScale;
        var innerScale = new Vector3(girth * 0.9f, length * 0.68f, girth * 0.9f);
        _nitroInnerL.Scale = innerScale;
        _nitroInnerR.Scale = innerScale;
        if (_nitroOuterMat != null) _nitroOuterMat.AlbedoColor = new Color(0.24f, 0.62f, 1.0f, 0.5f + 0.42f * env);
        if (_nitroInnerMat != null) _nitroInnerMat.AlbedoColor = new Color(1.0f, 0.83f, 0.52f, 0.62f + 0.36f * env);
        if (_nitroLight != null) _nitroLight.LightColor = new Color(0.35f, 0.72f, 1.0f).Lerp(new Color(1.0f, 0.58f, 0.28f), 0.25f + 0.25f * flicker);
    }

    private DriveInput ReadDriveInput()
    {
        if (_autoDrive && _physics != null)
        {
            var auto = _physics.AutoPilot(0.86f, 1.02f);
            auto.Boost = _autoNitro && _physics.NitroReady;
            return auto;
        }
        float throttle = (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) ? 1f : 0f;
        float brake = (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) ? 1f : 0f;
        bool leftPressed = Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left);
        bool rightPressed = Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right);
        float steer = Mathf.Clamp(KeyboardSteer(leftPressed, rightPressed) * 0.80f * _steerSensitivity, -1f, 1f);
        return new DriveInput
        {
            Throttle = throttle,
            Brake = brake,
            Steer = steer,
            Handbrake = Input.IsKeyPressed(Key.Space),
            Boost = Input.IsKeyPressed(Key.Shift),
        };
    }

    internal static float KeyboardSteer(bool leftPressed, bool rightPressed)
        => (leftPressed ? 1f : 0f) - (rightPressed ? 1f : 0f);

    internal readonly record struct ChaseCameraPose(float Dist, float Height, float LookAhead, float LookY, float Fov);

    private readonly record struct ChaseCameraProfile(float DistBase, float DistGain, float HeightBase, float HeightGain,
        float LookBase, float LookGain, float LookY, float FovBase, float FovGain);

    private bool IsNeonChase()
    {
        if (_selectedTrack.Id == "neon-metropolis" || _selectedTrack.IsWorld) return true;
        return _selectedTrack.Id == "endless-horizon" && _world != null && _world.CurrentStyle.Theme == TrackTheme.City;
    }

    private static ChaseCameraProfile ChaseProfile(bool neon) => neon
        ? new ChaseCameraProfile(5.27f, 0.74f, 1.95f, 0.14f, 7.35f, 1.82f, 0.96f, 49f, 5.6f)
        : new ChaseCameraProfile(5.60f, 0.92f, 2.12f, 0.18f, 8.00f, 2.20f, 1.03f, 50f, 6.1f);

    private ChaseCameraProfile CurrentChaseProfile() => ChaseProfile(IsNeonChase());

    private ChaseCameraPose ComputeChaseCameraPose(float frac)
    {
        VehicleDef def = _physics?.Def ?? _selectedVehicle;
        var pose = ComputeChaseCameraPose(IsNeonChase(), def.CarLength, def.CarHeight, frac);
        if (_selectedTrack.Id != "hongkong") return pose;
        return pose with { Height=pose.Height+.27f, LookY=pose.LookY+.83f, Fov=pose.Fov+3f };
    }

    internal static ChaseCameraPose ComputeChaseCameraPose(bool neon, float carLength, float carHeight, float speedFrac)
    {
        ChaseCameraProfile p = ChaseProfile(neon);
        float frac = Mathf.Clamp(speedFrac, 0f, 1f);
        float tallExtra = Mathf.Max(0f, carHeight - 1.28f);
        float dist = p.DistBase + frac * p.DistGain + Mathf.Max(0f, carLength - 4.56f) * 0.78f + tallExtra * 0.55f;
        float height = p.HeightBase + frac * p.HeightGain + tallExtra * 0.55f + Mathf.Max(0f, carLength - 4.56f) * .16f;
        float lookAhead = p.LookBase + frac * p.LookGain;
        float lookY = p.LookY + tallExtra * 0.22f;
        float fov = p.FovBase + frac * p.FovGain;
        return new ChaseCameraPose(dist, height, lookAhead, lookY, fov);
    }

    private void UpdateChaseCamera(float dt)
    {
        if (_physics == null) return;
        if (_crowdQaCam) return;
        Vector3 fwd = new(Mathf.Sin(_physics.Yaw), 0f, Mathf.Cos(_physics.Yaw));
        float frac = Mathf.Clamp(_physics.SpeedKph / 300f, 0f, 1f);
        ChaseCameraPose pose = ComputeChaseCameraPose(frac);
        float nitroEnv = _physics.NitroEnvelope;
        float followRate = 6.5f;
        Vector3 target = _physics.Position - fwd * (pose.Dist + nitroEnv * 0.18f) + Vector3.Up * (pose.Height + nitroEnv * 0.03f);
        // 位置平滑必须补偿车速，否则稳态下镜头会落后目标 v/k 米：车速越高，跟车越远。
        // 把 lead 加进平滑目标后，匀速直行时镜头精确落在目标点，只保留转向时的柔和跟随。
        Vector3 velocityLead = fwd * (Mathf.Clamp(_physics.ForwardSpeed, 0f, 125f) / followRate);
        _camera.Position = _camera.Position.Lerp(target + velocityLead, 1f - Mathf.Exp(-dt * followRate));
        // 硬上限：任何速度、转向或瞬态下，镜头沿车后方向的拉距都不能超过设定跟车距离。
        Vector3 rel = _camera.Position - _physics.Position;
        float back = -rel.Dot(fwd);
        float maxBack = pose.Dist + nitroEnv * 0.18f + 0.30f;
        if (back > maxBack) _camera.Position += fwd * (back - maxBack);
        float minBack = Mathf.Max(2.2f, pose.Dist - 0.85f);
        if (back < minBack) _camera.Position -= fwd * (minBack - back);
        if (nitroEnv > 0.01f)
        {
            _camera.Position += new Vector3((float)Math.Sin(_raceTime * 91f), (float)Math.Cos(_raceTime * 77f), 0f) * (0.006f * nitroEnv);
        }
        if (_impactShake > 0.001f)
        {
            _camera.Position += new Vector3((float)Math.Sin(_raceTime * 73f), (float)Math.Cos(_raceTime * 61f), 0f) * _impactShake;
            _impactShake = Mathf.Max(0f, _impactShake - dt * 1.7f);
        }
        Vector3 look = _physics.Position + fwd * pose.LookAhead + Vector3.Up * pose.LookY;
        _camera.LookAt(look, Vector3.Up);
        _camFov = Mathf.Lerp(_camFov, pose.Fov + (_physics.Offroad ? 2f : 0f) + nitroEnv * 2.8f, 1f - Mathf.Exp(-dt * (3.5f + nitroEnv * 4.5f)));
        _camera.Fov = _camFov;
        HarbourView();
    }

    private void CheckRaceFinish()
    {
        if (_physics == null || _world == null || _screen != RootScreen.Racing) return;
        var p = _physics.Proj;
        if (_world.Route.Closed)
        {
            if (!_leftStart && p.S > Mathf.Min(_world.Route.Length * 0.15f, 140f)) _leftStart = true;
            if (_leftStart && _nextGateIndex >= _world.Gates.Count &&
                p.S < Mathf.Min(_world.Route.Length * 0.025f, 32f))
            {
                BeginFinishCeremony("冲线完成", false);
                return;
            }
        }
        else if (!_world.Def.IsEndless)
        {
            // 开放点对点赛段：通过最后一扇 FINISH 门（或抵达终点线）即结算。
            if (_nextGateIndex >= _world.Gates.Count || p.S >= _world.Route.Length - 1.5f)
            {
                BeginFinishCeremony("冲线完成", false);
                return;
            }
        }
        else if (_playerRaceS >= _world.Route.Length - 1.5f || p.S >= _world.Route.Length - 1.5f)
        {
            BeginFinishCeremony("抵达地平线尽头 · 远征结算", _physics.FuelEmpty);
            return;
        }
        if (_physics.FuelEmpty) BeginFinishCeremony(_world.Def.IsEndless ? "燃油耗尽 · 远征结算" : "燃油耗尽 · 未完赛", true);
    }

    /// <summary>
    /// 冲线后先留一段演出窗口：冻结输入、保留 HUD、亮出 FINISH 与用时，再切到结算页。
    /// 联机保持即时结算，避免本地冻结期间对手看到车辆停摆。
    /// </summary>
    private void BeginFinishCeremony(string title, bool fuelOut)
    {
        if (NetworkRacing)
        {
            ShowResults(title, fuelOut);
            return;
        }
        _pendingResultTitle = title;
        _pendingResultFuelOut = fuelOut;
        _finishCeremonyRemaining = 2.2f;
        _finishBanner.Text = fuelOut ? "DNF" : "FINISH";
        _finishBanner.AddThemeColorOverride("font_color", fuelOut ? new Color("#ff8f7a") : new Color("#ffe9a8"));
        _finishBannerTime.Text = FormatTime(_raceTime);
        _finishBanner.Visible = true;
        _finishBannerTime.Visible = true;
        _audio?.PlayUiConfirm();
    }

    private void ShowResults(string title, bool fuelOut)
    {
        if (_physics == null || _world == null) return;
        _audio?.SetRaceActive(false);
        _audio?.SetLobbyActive(false);
        _playerFinishTime = _raceTime;
        _settingsOpen = _settingsFromPause = false;
        _settingsScrim.Hide();
        _screen = RootScreen.Results;
        _resultsPanel.Visible = true;
        _hud.Visible = false;
        _pausePanel.Visible = false;
        _resultsRestartButton.Text = NetworkRacing ? "返回房间  ENTER" : "再来一次  ENTER";
        int position = PlayerPosition(!fuelOut);
        _resultsTitle.Text = fuelOut ? title : $"{title} · 第 {position} 名";
        float km = _physics.TotalDistance / 1000f;
        bool completedStage = !fuelOut && !_world.Def.IsEndless;
        int score = Mathf.RoundToInt(_physics.TotalDistance * 0.45f + _physics.DriftScore + _physics.SpeedKph * 1.2f + (completedStage ? 5000f : 0f));
        float previousBest = PlayerProfile.GetRecord(_world.Def)?.BestTimeSeconds ?? 0f;
        RunRecordResult recordResult = PlayerProfile.RecordRun(
            _world.Def, _raceTime, fuelOut, score, km, _runTopSpeedKph, _selectedVehicle.Id, _selectedVehicle.Name);
        string recordLine;
        if (fuelOut && !_world.Def.IsEndless)
            recordLine = $"未完赛不写入最佳  ·  当前最佳 {PlayerProfile.FormatTime(recordResult.Record.BestTimeSeconds)}";
        else if (recordResult.IsNewBest)
            recordLine = _world.Def.IsEndless
                ? $"个人最佳已刷新  ·  {recordResult.Record.BestDistanceKm:0.00} km / {recordResult.Record.BestScore:N0} 分"
                : $"个人最佳已刷新  ·  {PlayerProfile.FormatTime(recordResult.Record.BestTimeSeconds)}";
        else
            recordLine = _world.Def.IsEndless
                ? $"个人最佳  ·  {recordResult.Record.BestDistanceKm:0.00} km / {recordResult.Record.BestScore:N0} 分"
                : $"个人最佳  ·  {PlayerProfile.FormatTime(recordResult.Record.BestTimeSeconds)}";
        if (!fuelOut && !_world.Def.IsEndless && previousBest > 0f)
        {
            float delta = _raceTime - previousBest;
            recordLine += delta <= 0f
                ? $"   ·   比个人最佳快 {-delta:0.0} 秒"
                : $"   ·   距个人最佳 +{delta:0.0} 秒";
        }
        string resultHeader = _world.Def.Id == "workshop"
            ? $"赛道  {_world.Def.Name}\n主题  {GameData.ThemeLabel(_world.Def.Theme)}  ·  种子 {_world.Def.Seed % 100000:0000}  ·  {_world.Def.LengthMeters / 1000f:0.0} km\n载具  {_selectedVehicle.Name}\n"
            : $"赛道  {_world.Def.Name}\n载具  {_selectedVehicle.Name}\n\n";
        int participants = (NetworkRacing ? (_opponent == null ? 0 : 1) : SoloOpponentCount) + 1;
        _resultsBody.Text=resultHeader.TrimEnd();
        _finishTime.Text=FormatTime(_raceTime);
        _finishRank.Text=fuelOut?"DNF":$"P{position} / {participants}";
        _finishScore.Text=score.ToString("N0");
        _finishStats[0].Text=$"{km:0.00} km";
        _finishStats[1].Text=$"{_runTopSpeedKph:0} km/h";
        _finishStats[2].Text=fuelOut?$"已用 {_physics.FuelUsed:0.0} L":$"剩余 {_physics.Fuel:0.0} L";
        _finishStats[3].Text=$"{_physics.DriftScore:N0}";
        _finishRecord.Text=recordLine;
        _resultsExit.Visible=true;
        _resultsExit.TooltipText = NetworkRacing ? "离开比赛并断开联机" : "返回车库";
        _resultsRestartButton.TooltipText = NetworkRacing ? "双方确认后回到同一房间，保留车辆和赛道" : "保留当前赛道重新发车";
        var rivals=Enumerable.Range(0,participants-1).Select(SoloOpponentAt)
            .OrderByDescending(o=>o.Finished).ThenBy(o=>o.Finished?o.FinishTime:-o.RaceS).ToArray();
        for(int i=0;i<_finishNames.Length;i++)
        {
            _finishNames[i].Text=_finishGaps[i].Text="";
            if(i>=rivals.Length)continue;
            var o=rivals[i];
            _finishNames[i].Text=NetworkRacing?OpponentDisplayName:$"{o.DisplayName}   {o.Physics.Def.ShortName} · {o.StrategyLabel}";
            _finishGaps[i].Text=o.Finished?FormatTime(o.FinishTime):$"{o.ProgressRatio*100:0.0}%";
        }
        if(rivals.Length==0)_finishNames[0].Text=NetworkRacing?"等待联机对手":"单人计时";
        GD.Print($"[ApexNative] result title={title} track={_world.Def.Id} theme={_world.Def.Theme} seed={_world.Def.Seed} " +
                 $"time={_raceTime:0.0}s km={km:0.00} fuel={_physics.Fuel:0.0} drift={_physics.DriftScore:0} score={score} " +
                 $"position={position}/{participants} opponent_time={_opponent?.FinishTime:0.0} " +
                 $"record_new_best={recordResult.IsNewBest} runs={(PlayerProfile.GetRecord(_world.Def)?.CompletedRuns ?? 0)}");
    }

    private int PlayerPosition(bool playerFinished = false)
    {
        int ahead = 0;
        for (int i = 0; i < SoloOpponentCount; i++)
        {
            RaceOpponent opponent = SoloOpponentAt(i);
            if (playerFinished)
            {
                if (opponent.Finished && !(_playerFinishTime <= opponent.FinishTime)) ahead++;
            }
            else if (opponent.Finished || _playerRaceS < opponent.RaceS)
            {
                ahead++;
            }
        }
        return ahead + 1;
    }

    private void UpdateHud(float dt)
    {
        if (_physics == null || _world == null) return;
        var p = _physics.Proj;
        UpdateHarbourCaption(p.S,dt);
        int fieldCars = (NetworkRacing ? (_opponent == null ? 0 : 1) : SoloOpponentCount) + 1;
        if (fieldCars != _hudCarCountValue)
        {
            _hudCarCountValue = fieldCars;
            _hudCarCount.Text = $"LIVE POSITION  ·  {fieldCars} CAR{(fieldCars == 1 ? "" : "S")}";
        }
        _hudTime.Text = FormatTime(_raceTime);
        string modeLine = _world.Def.Id == "workshop"
            ? $"{_world.Def.ModeLabel}  ·  {GameData.ThemeLabel(_world.Def.Theme)}  ·  难度 {_world.Def.Difficulty}"
            : _world.Def.ModeLabel + "  ·  难度 " + _world.Def.Difficulty;
        _hudMode.Text = NetworkRacing
            ? "ONLINE DUEL  ·  " + (_network.IsHost ? "HOST" : "CLIENT") + "  ·  " + modeLine
            : _autoDrive ? "AUTOPILOT QA  ·  " + modeLine : modeLine;
        _hudSpeed.Text = Mathf.RoundToInt(_physics.SpeedKph).ToString("000");
        _hudGear.Text = _physics.Gear == 0 ? "N" : _physics.Gear == -1 ? "R" : _physics.Gear.ToString();
        _hudRpm.Text = $"{Mathf.RoundToInt(_physics.Rpm):N0} RPM";
        float rpmRatio = Mathf.Clamp(_physics.Rpm / Mathf.Max(1000f, _physics.RedlineRpm), 0f, 1f);
        _rpmFill.Size = new Vector2(176f * rpmRatio, 6f);
        _rpmFill.Color = _physics.Rpm > _physics.RedlineRpm * 0.86f ? new Color("#ff6b7b") : _world.CurrentStyle.AccentA;
        _hudFuel.Text = $"燃油  {_physics.Fuel:0.0} / {_physics.TankCapacity:0} L";
        float fr = _physics.FuelRatio;
        _fuelFill.Size = new Vector2(142f * fr, 7f);
        _fuelFill.Color = fr > 0.35f ? new Color("#4fe5b5") : fr > 0.15f ? new Color("#ffc857") : new Color("#ff4d68");
        UpdateNitroGauge(dt);
        bool multiCarField = fieldCars > 1;
        if (_hudStandings != null && _hudStandings.Visible != multiCarField)
        {
            _hudStandings.Visible = multiCarField;
            if (_hudPosPanel != null) _hudPosPanel.Visible = !multiCarField;
        }
        if (multiCarField)
        {
            UpdateLiveStandingsUi(_world.Route.Length);
        }
        else
        {
            _hudPosition.Text = "P1";
            _hudPosition.AddThemeColorOverride("font_color", new Color("#fff3c4"));
            _hudRivalName.Text = "SOLO · 单人计时";
            _hudRivalGap.Text = "AI 陪跑已关闭";
        }
        float progress = Mathf.Clamp(p.S / _world.Route.Length, 0f, 1f);
        _progressFill.Size = new Vector2(452f * progress, 5f);
        _progressFill.Color = _world.CurrentStyle.AccentA;
        _minimap.AccentA = _world.CurrentStyle.AccentA;
        _minimap.AccentB = _world.CurrentStyle.AccentB;
        if (_world.Def.IsEndless)
        {
            int zone = _world.Route.ZoneAt(p.S);
            var theme = _world.Route.ThemeAt(p.S);
            string chapterName = _world.Def.CheckpointNames.Length > 0
                ? _world.Def.CheckpointNames[zone % _world.Def.CheckpointNames.Length]
                : theme.ToString();
            string terrainLabel = theme switch
            {
                TrackTheme.Alpine => "雪峰",
                TrackTheme.Redwood => "红杉",
                TrackTheme.Dune => "赤漠",
                TrackTheme.City => "实景都会",
                _ => "全地形",
            };
            _hudProgress.Text = $"四城九境 54km · 第 {zone + 1:00}/{_world.Route.ZoneCount} 章 {chapterName} · {terrainLabel} · 检查点 {_nextGateIndex}/{_world.Gates.Count} · {progress * 100f:0.0}% · 余 {(_world.Route.Length - p.S) / 1000f:0.0} km";
            _minimap.SetProgress(_world.Route, p.S, $"CH.{zone + 1:00} · {chapterName}", _opponent?.Physics.Proj.S);
            if (zone != _lastZone)
            {
                _lastZone = zone;
                ShowToast($"进入 · {chapterName} · {terrainLabel}", _world.CurrentStyle.AccentA);
            }
        }
        else
        {
            int checkpointTotal = Mathf.Max(0, _world.Gates.Count - 1);
            int checkpointDone = Mathf.Clamp(_nextGateIndex - 1, 0, checkpointTotal);
            float remainingKm = Mathf.Max(0f, _world.Route.Length - p.S) / 1000f;
            _hudProgress.Text = $"赛程进度 {progress * 100f:0.0}%   ·   检查点 {checkpointDone}/{checkpointTotal}   ·   剩余 {remainingKm:0.00} km";
            _minimap.SetProgress(_world.Route, p.S, $"{progress * 100f:0.0}%", _opponent?.Physics.Proj.S);
            float finalStretch = Mathf.Max(1200f, _world.Route.Length * 0.06f);
            if (!_finalStretchAnnounced && progress > 0.5f && remainingKm * 1000f <= finalStretch)
            {
                _finalStretchAnnounced = true;
                ShowToast($"终点将至 · 剩余 {remainingKm:0.0} km", new Color("#ffe9a8"));
            }
        }
        if (_toastTimer > 0f)
        {
            _toastTimer -= dt;
            _hudToast.Modulate = new Color(1, 1, 1, Mathf.Clamp(_toastTimer / 0.4f, 0f, 1f));
        }
    }

    private void UpdateNitroGauge(float dt)
    {
        if (_physics == null) return;
        const float railW = 130f;
        Color cyan = new("#42d3ff");
        Color gold = new("#ffb347");
        Color orange = new("#ff6b35");
        Color muted = new("#8ea7c8");
        float charge = Mathf.Clamp(_physics.NitroCharge, 0f, 1f);
        float env = Mathf.Clamp(_physics.NitroEnvelope, 0f, 1f);
        bool active = _physics.NitroActive;
        bool ready = _physics.NitroReady;
        bool cooling = !active && _physics.NitroCooldownRemaining > 0f;

        float ratio;
        string msg;
        Color fillColor;
        Color msgColor;
        Color badgeBg;
        Color badgeFg;
        Color keyBg;
        Color keyFg;
        Color panelBorder;
        Color panelGlow;

        if (active)
        {
            ratio = Mathf.Clamp(_physics.NitroActiveRemaining / Mathf.Max(0.1f, _physics.NitroActiveDuration), 0f, 1f);
            msg = _physics.AssistNitroActive && !_physics.ManualNitroActive
                ? $"氮气 {_physics.NitroActiveRemaining:0.0}s"
                : $"喷射 {_physics.NitroActiveRemaining:0.0}s";
            fillColor = orange.Lerp(new Color("#ffe2a8"), env * 0.72f);
            msgColor = new Color("#ffd2a1").Lerp(Colors.White, env * 0.35f);
            badgeBg = orange.Lerp(new Color("#ffd08a"), env * 0.4f);
            badgeFg = new Color("#1b0803");
            keyBg = orange.Lerp(new Color("#ffd08a"), env * 0.32f);
            keyFg = new Color("#1b0803");
            panelBorder = WithAlpha(orange, 0.58f + 0.26f * env);
            panelGlow = WithAlpha(orange, 0.18f + 0.2f * env);
        }
        else if (ready)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(_raceTime * 6.2f);
            ratio = 1f;
            msg = "就绪";
            fillColor = cyan.Lerp(gold, 0.5f + 0.5f * pulse);
            msgColor = gold.Lerp(Colors.White, 0.12f * pulse);
            badgeBg = cyan.Lerp(gold, 0.45f + 0.55f * pulse);
            badgeFg = new Color("#1a1002");
            keyBg = cyan.Lerp(gold, 0.35f + 0.65f * pulse);
            keyFg = new Color("#1a1002");
            panelBorder = WithAlpha(gold, 0.5f + 0.3f * pulse);
            panelGlow = WithAlpha(gold, 0.14f + 0.14f * pulse);
        }
        else if (cooling)
        {
            ratio = charge;
            msg = $"冷却 {_physics.NitroCooldownRemaining:0.0}s";
            fillColor = new Color("#285f86").Lerp(cyan, charge * 0.42f);
            msgColor = muted;
            badgeBg = new Color("#215272");
            badgeFg = new Color("#d5e5f5");
            keyBg = new Color(0.06f, 0.09f, 0.14f, 0.9f);
            keyFg = new Color("#7088a6");
            panelBorder = WithAlpha(Colors.White, 0.15f);
            panelGlow = new Color(0f, 0f, 0f, 0.26f);
        }
        else
        {
            ratio = charge;
            msg = $"充能 {Mathf.RoundToInt(charge * 100f)}%";
            fillColor = cyan.Lerp(new Color("#a7efff"), charge * 0.42f);
            msgColor = muted.Lerp(new Color("#d9ecff"), charge * 0.75f);
            badgeBg = new Color("#2ea8ff").Lerp(cyan, 0.25f + 0.75f * charge);
            badgeFg = new Color("#04121c");
            keyBg = new Color(0.06f, 0.09f, 0.14f, 0.9f);
            keyFg = new Color("#839ab7");
            panelBorder = WithAlpha(cyan, 0.3f + 0.18f * charge);
            panelGlow = new Color(0f, 0f, 0f, 0.26f);
        }

        _nitroFill.Size = new Vector2(railW * ratio, 8f);
        _nitroFill.Color = fillColor;
        _nitroTip.Visible = ratio > 0.02f;
        _nitroTip.Position = new Vector2(138f + Mathf.Clamp(railW * ratio - 1.5f, 0f, railW - 2f), 17f);
        _nitroTip.Color = fillColor.Lerp(Colors.White, 0.72f);
        _nitroMsg.Text = msg;
        _nitroMsg.AddThemeColorOverride("font_color", msgColor);
        _nitroBadgeStyle.BgColor = badgeBg;
        _nitroBrand.AddThemeColorOverride("font_color", badgeFg);
        _nitroKeyStyle.BgColor = keyBg;
        _nitroKeyStyle.BorderColor = WithAlpha(keyFg.Lerp(Colors.White, 0.55f), active || ready ? 0f : 0.2f);
        _nitroKey.AddThemeColorOverride("font_color", keyFg);
        _nitroPanelStyle.BorderColor = panelBorder;
        _nitroPanelStyle.ShadowColor = panelGlow;

        if (active && !_nitroWasActive)
        {
            ShowToast("氮气喷射 · NITRO SURGE", orange);
        }
        else if (ready && !_nitroWasReady && _toastTimer <= 0.2f)
        {
            ShowToast("氮气就绪 · SHIFT 释放", gold);
        }
        _nitroWasActive = active;
        _nitroWasReady = ready;
    }

    private void ShowToast(string text, Color color)
    {
        if (_hudToast == null) return;
        _hudToast.Text = text;
        _hudToast.AddThemeColorOverride("font_color", color);
        _toastTimer = 2.8f;
        _hudToast.Modulate = Colors.White;
    }

    private static string FormatTime(float t)
    {
        int min = (int)(t / 60f);
        float sec = t - min * 60f;
        return $"{min:00}:{sec:00.0}";
    }

    private void TogglePause()
    {
        if (_screen != RootScreen.Racing || _fadePhase != 0 || _raceLoad != null) return;
        if (_finishCeremonyRemaining > 0f) return;
        if (_settingsOpen)
        {
            CloseSettings();
            return;
        }
        bool online = NetworkRacing;
        bool open = !_pausePanel.Visible;
        _paused = open && !online;
        _pausePanel.Visible = open;
        if (open)
        {
            _pauseTitle.Text = online ? "ONLINE MENU" : "PAUSED";
            _pauseSubtitle.Text = online ? "联机比赛仍在继续 · 返回车库将断开连接" : "比赛已暂停 · 时间与燃油冻结";
            _pauseRestartButton.Text = online ? "联机比赛无法重开" : "重新开始";
            _pauseRestartButton.Disabled = online;
            RefreshPauseAudioUi();
        }
        _audio?.PlayUiClick();
        if (_paused && _physics != null)
            _audio?.UpdateAudio(0f, 0f, 0f, 0f, 0f, 0f, false, true);
    }

    private void OpenSettings(bool fromPause)
    {
        if (_settingsOpen || _galleryOpen || _fadePhase != 0) return;
        _settingsOpen = true;
        _settingsFromPause = fromPause && _screen == RootScreen.Racing;
        if (_settingsFromPause)
        {
            _paused = !NetworkRacing;
            _pausePanel.Visible = false;
            if (_paused && _physics != null)
                _audio?.UpdateAudio(0f, 0f, 0f, 0f, 0f, 0f, false, true);
        }
        _settingsScrim.Visible = true;
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void CloseSettings()
    {
        if (!_settingsOpen) return;
        if (_bgmManagerOverlay?.Visible == true)
        {
            CloseBgmManager();
            return;
        }
        _settingsOpen = false;
        _settingsScrim.Visible = false;
        if (_settingsFromPause && _screen == RootScreen.Racing)
        {
            _paused = !NetworkRacing;
            _pausePanel.Visible = true;
        }
        _settingsFromPause = false;
        _audio?.PlayUiClick();
    }

    private void RefreshPauseAudioUi()
    {
        int masterPercent = Mathf.RoundToInt(PlayerProfile.MasterVolume * 100f);
        int musicPercent = Mathf.RoundToInt(PlayerProfile.MusicVolume * 100f);
        _pauseMasterVolumeSlider.SetValueNoSignal(masterPercent);
        _pauseMusicVolumeSlider.SetValueNoSignal(musicPercent);
        _pauseMasterVolumeRail.SetValue(masterPercent);
        _pauseMusicVolumeRail.SetValue(musicPercent);
        _pauseMasterVolumeValue.Text = $"{masterPercent}%";
        _pauseMusicVolumeValue.Text = $"{musicPercent}%";
        _pauseTrackTitle.Text = _gameMusic.SelectedTrack.Title;
        _pauseMusicToggle.Text = _gameMusic.Enabled ? "音乐开启" : "音乐关闭";
    }

    private void RefreshSettingsUi()
    {
        if (_volumeSlider == null || _musicVolumeSlider == null || _sensitivitySlider == null || _aiSpeedSlider == null) return;
        _updatingSettings = true;
        _volumeSlider.Value = Mathf.Round(PlayerProfile.MasterVolume * 100f);
        _musicVolumeSlider.Value = Mathf.Round(PlayerProfile.MusicVolume * 100f);
        _sensitivitySlider.Value = Mathf.Round(PlayerProfile.SteerSensitivity * 100f);
        _aiSpeedSlider.Editable = !RaceOpponent.FairRace;
        _aiSpeedSlider.Value = RaceOpponent.FairRace ? 0 : Mathf.Round(PlayerProfile.AiSpeedBoost * 100f);
        _updatingSettings = false;
        _volumeRail?.SetValue(_volumeSlider.Value);
        _musicVolumeRail?.SetValue(_musicVolumeSlider.Value);
        _sensitivityRail?.SetValue(_sensitivitySlider.Value);
        _aiSpeedRail?.SetValue(_aiSpeedSlider.Value);
        _lblVolumeValue.Text = $"{Mathf.RoundToInt(PlayerProfile.MasterVolume * 100f)}%";
        _lblMusicVolumeValue.Text = $"{Mathf.RoundToInt(PlayerProfile.MusicVolume * 100f)}%";
        _lblSensitivityValue.Text = $"{Mathf.RoundToInt(PlayerProfile.SteerSensitivity * 100f)}%";
        _lblAiSpeedValue.Text = RaceOpponent.FairRace ? "+0%" : $"+{Mathf.RoundToInt(PlayerProfile.AiSpeedBoost * 100f)}%";

        TrackTheme theme = _selectedTrack.IsEndless ? TrackTheme.Redwood : _selectedTrack.Theme;
        string[] labels = { "晴朗", "多云", "雨雾" };
        int weatherIndex = Mathf.Clamp(_weatherVariant, 0, 2);
        var weatherItems = new string[3];
        WeatherPreset Preset(int variant) => _selectedTrack.Id == "hongkong"
            ? HongKongCircuit.Weather(variant) : WeatherSystem.PresetAt(theme, variant);
        for (int i = 0; i < 3; i++)
            weatherItems[i] = $"{labels[i]}  ·  {Preset(i).Name}";
        _weatherWheel?.SetItems(weatherItems, weatherIndex);
        WeatherPreset preset = Preset(weatherIndex);
        _lblWeatherValue.Text = $"{labels[weatherIndex]}  ·  {preset.Name}";

        if (_btnItemMode != null)
        {
            bool itemOn = PlayerProfile.ItemModeEnabled;
            _btnItemMode.Text = itemOn ? "开 ON" : "关 OFF";
            if (_btnItemMode is SettingsToggleButton itemToggle)
                itemToggle.SetOn(itemOn, SettingsPalette.Cyan);
        }

        if (_btnMultiplayerLite != null)
        {
            bool liteOn = PlayerProfile.MultiplayerLiteRendering;
            _btnMultiplayerLite.Text = liteOn ? "开 ON" : "关 OFF";
            _btnMultiplayerLite.SetOn(liteOn, SettingsPalette.Cyan);
        }

        bool musicOn = _gameMusic?.Enabled ?? PlayerProfile.MusicEnabled;
        int selectedMusicIndex = _gameMusic?.SelectedTrackIndex ?? PlayerProfile.SelectedMusicTrack;
        selectedMusicIndex = GameMusic.NormalizeTrackIndex(selectedMusicIndex);
        var musicItems = new string[GameMusic.Tracks.Length];
        for (int i = 0; i < GameMusic.Tracks.Length; i++)
        {
            MusicTrackInfo info = GameMusic.Tracks[i];
            musicItems[i] = $"{i + 1:00}  {info.Title}  ·  {info.Artist}";
        }
        _musicWheel?.SetItems(musicItems, selectedMusicIndex);
        if (_btnMusicToggle != null)
        {
            _btnMusicToggle.Text = musicOn ? "开 ON" : "关 OFF";
            if (_btnMusicToggle is SettingsToggleButton musicToggle)
                musicToggle.SetOn(musicOn, SettingsPalette.Cyan);
        }
        if (_lblMusicInfo != null)
        {
            MusicTrackInfo lobbyTrack = GameMusic.Tracks[GameMusic.LobbyTrackIndex];
            MusicTrackInfo selectedTrack = GameMusic.Tracks[selectedMusicIndex];
            bool raceMode = _gameMusic?.IsRaceMode == true;
            string raceLabel = !musicOn ? "比赛选曲 · 已静音" : raceMode ? "正在循环" : "比赛循环";
            _lblMusicInfo.Text = $"车库音乐    {lobbyTrack.Title}\n{raceLabel}    {selectedTrack.Title}  ·  {selectedTrack.Artist}";
            _lblMusicInfo.AddThemeColorOverride("font_color", musicOn ? new Color("#AFC9E5") : new Color("#6F829B"));
        }
        RefreshPauseAudioUi();

        if (_btnSettingsReturnLobby != null)
        {
            bool inLobby = _screen == RootScreen.Lobby;
            _btnSettingsReturnLobby.Disabled = inLobby;
            _btnSettingsReturnLobby.Text = inLobby ? "已在车库" : "返回车库";
        }
        RefreshHongKongSettingsSlot();
        RefreshAiSettingsUi();
    }

    private void RefreshHongKongSettingsSlot()
    {
        if (_lblHongKongSettingTitle == null || _lblHongKongSettingDetail == null || _btnHongKongSettings == null) return;
        _lblHongKongSettingTitle.Text = HongKongSettingsBridge.Title;
        _lblHongKongSettingDetail.Text = HongKongSettingsBridge.Detail;
        _btnHongKongSettings.Text = HongKongSettingsBridge.ActionText;
        _btnHongKongSettings.Disabled = !HongKongSettingsBridge.CanActivate;
        _btnHongKongSettings.MouseDefaultCursorShape = _btnHongKongSettings.Disabled
            ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand;
    }

    private void ActivateHongKongSetting()
    {
        if (!HongKongSettingsBridge.Activate()) return;
        _audio?.PlayUiClick();
        RefreshHongKongSettingsSlot();
    }

    private void OnHongKongSettingsChanged()
    {
        RefreshHongKongSettingsSlot();
        UpdateWorldWeather();
    }

    private void OnVolumeChanged(double value)
    {
        if (_updatingSettings) return;
        float volume = Mathf.Clamp((float)value / 100f, 0f, 1f);
        if (_audio != null) _audio.MasterVolume = volume;
        if (_gameMusic != null) _gameMusic.SetMasterVolume(volume);
        PlayerProfile.SetMasterVolume(volume);
        _volumeSlider.SetValueNoSignal(value);
        _volumeRail?.SetValue(value);
        if (_lblVolumeValue != null) _lblVolumeValue.Text = $"{Mathf.RoundToInt(volume * 100f)}%";
        RefreshPauseAudioUi();
    }

    private void OnMusicVolumeChanged(double value)
    {
        if (_updatingSettings) return;
        float volume = Mathf.Clamp((float)value / 100f, 0f, 1f);
        if (_gameMusic != null) _gameMusic.SetMusicVolume(volume);
        PlayerProfile.SetMusicVolume(volume);
        _musicVolumeSlider.SetValueNoSignal(value);
        _musicVolumeRail?.SetValue(value);
        if (_lblMusicVolumeValue != null) _lblMusicVolumeValue.Text = $"{Mathf.RoundToInt(volume * 100f)}%";
        RefreshPauseAudioUi();
    }

    private void ToggleMusicSetting()
    {
        if (_gameMusic == null) return;
        bool enabled = !_gameMusic.Enabled;
        _gameMusic.SetEnabled(enabled);
        PlayerProfile.SetMusicEnabled(enabled);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void NextMusicSetting()
    {
        SelectMusicSetting((_gameMusic?.SelectedTrackIndex ?? PlayerProfile.SelectedMusicTrack) + 1);
    }

    private void SelectMusicSetting(int index)
    {
        if (_gameMusic == null) return;
        _gameMusic.SelectTrack(GameMusic.NormalizeTrackIndex(index));
        PlayerProfile.SetSelectedMusicTrack(_gameMusic.SelectedTrackIndex);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void OnSensitivityChanged(double value)
    {
        if (_updatingSettings) return;
        _steerSensitivity = Mathf.Clamp((float)value / 100f, 0.5f, 1.5f);
        PlayerProfile.SetSteerSensitivity(_steerSensitivity);
        _sensitivityRail?.SetValue(value);
        if (_lblSensitivityValue != null) _lblSensitivityValue.Text = $"{Mathf.RoundToInt(_steerSensitivity * 100f)}%";
    }

    private void OnAiSpeedBoostChanged(double value)
    {
        if (RaceOpponent.FairRace) return;
        if (_updatingSettings) return;
        float bonus = Mathf.Clamp((float)value / 100f, PlayerProfile.AiSpeedBoostMin, PlayerProfile.AiSpeedBoostMax);
        PlayerProfile.SetAiSpeedBoost(bonus);
        _aiSpeedRail?.SetValue(value);
        if (_lblAiSpeedValue != null) _lblAiSpeedValue.Text = RaceOpponent.FairRace ? "+0%" : $"+{Mathf.RoundToInt(bonus * 100f)}%";
        if (_screen == RootScreen.Racing && !NetworkRacing)
        {
            _opponent?.RefreshAiSpeedScale();
            foreach (RaceOpponent companion in _aiCompanions) companion.RefreshAiSpeedScale();
        }
    }

    private void CycleWeatherSetting()
    {
        SelectWeatherSetting(_weatherVariant + 1);
    }

    private void SelectWeatherSetting(int index)
    {
        int next = ((index % 3) + 3) % 3;
        if (next == _weatherVariant)
        {
            RefreshSettingsUi();
            return;
        }
        _weatherVariant = next;
        UpdateWorldWeather();
        if (_selectedTrack.Id != "hongkong") PlayerProfile.SetWeatherVariant(_weatherVariant);
        if (_world != null && _screen != RootScreen.Lobby)
            _world.SetWeatherVariant(_weatherVariant);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void ToggleMultiplayerLiteSetting()
    {
        bool enabled = !PlayerProfile.MultiplayerLiteRendering;
        PlayerProfile.SetMultiplayerLiteRendering(enabled);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void ToggleItemModeSetting()
    {
        bool enabled = !PlayerProfile.ItemModeEnabled;
        PlayerProfile.SetItemModeEnabled(enabled);
        if (_world != null && (_screen == RootScreen.Racing || _screen == RootScreen.Results))
        {
            _world.RebuildSpeedPads();
            _physics?.SetSpeedPads(_world.SpeedPads);
            _lastSpeedPadTriggers = 0;
            _opponent?.SetSpeedPads(_world.SpeedPads);
            foreach (RaceOpponent companion in _aiCompanions) companion.SetSpeedPads(_world.SpeedPads);
            ShowToast(enabled ? "道具模式已开启 · 加速路块上线" : "道具模式已关闭 · 加速路块已收起",
                enabled ? new Color("#36e6ff") : new Color("#8fa3bf"));
        }
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void SettingsReturnToLobby()
    {
        if (_screen == RootScreen.Lobby) return;
        _settingsOpen = false;
        _settingsFromPause = false;
        _settingsScrim.Visible = false;
        _pausePanel.Visible = false;
        _paused = false;
        _audio?.PlayUiConfirm();
        BeginFadeToLobby();
    }

    private void QuitGame()
    {
        _forceQuit = true;
        CleanupTray();
        PlayerProfile.Save();
        _audio?.PlayUiConfirm();
        GD.Print("[ApexNative] quit requested");
        GetTree().Quit(0);
    }

    private void InitializeTray()
    {
        try
        {
            Texture2D icon = BuildFallbackTrayIcon();
            _trayIndicatorId = DisplayServer.CreateStatusIndicator(
                icon, "HORIZONS · 左键恢复窗口 · 右键退出游戏",
                Callable.From<int, Vector2I>(OnTrayActivated));
            if (_trayIndicatorId < 0)
            {
                GetTree().AutoAcceptQuit = true;
                GD.PushWarning("[ApexNative] tray unavailable; close button will quit normally");
                return;
            }
            _trayAvailable = true;
            if (NativeMenu.HasFeature(NativeMenu.Feature.PopupMenu))
            {
                _trayMenu = NativeMenu.CreateMenu();
                NativeMenu.AddItem(_trayMenu, "显示主窗口", Callable.From<int>(OnTrayMenuShow));
                NativeMenu.AddSeparator(_trayMenu);
                NativeMenu.AddItem(_trayMenu, "退出游戏", Callable.From<int>(OnTrayMenuQuit));
                DisplayServer.StatusIndicatorSetMenu(_trayIndicatorId, _trayMenu);
            }
            GD.Print($"[ApexNative] tray ready indicator={_trayIndicatorId} nativeMenu={_trayMenu.IsValid}");
        }
        catch (Exception ex)
        {
            _trayAvailable = false;
            _trayIndicatorId = -1;
            GetTree().AutoAcceptQuit = true;
            GD.PushWarning($"[ApexNative] tray init failed: {ex.Message}");
        }
    }

    private static Texture2D BuildFallbackTrayIcon()
    {
        var image = Image.CreateEmpty(32, 32, false, Image.Format.Rgba8);
        image.Fill(new Color("#0a0f1a"));
        for (int y = 6; y < 26; y++)
        {
            int halfWidth = Math.Max(1, (y - 6) / 2);
            for (int x = 16 - halfWidth; x <= 16 + halfWidth; x++)
            {
                image.SetPixel(x, y, y > 19 ? new Color("#ff6a2b") : new Color("#2ee6d6"));
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    private void OnTrayActivated(int button, Vector2I clickPosition)
    {
        if (button == (int)MouseButton.Left)
        {
            RestoreFromTray();
        }
        else if (button == (int)MouseButton.Right && !_trayMenu.IsValid)
        {
            QuitGame();
        }
    }

    private void OnTrayMenuShow(int tag) => RestoreFromTray();

    private void OnTrayMenuQuit(int tag) => QuitGame();

    private void MinimizeToTray()
    {
        if (!_trayAvailable || _trayIndicatorId < 0)
        {
            QuitGame();
            return;
        }
        if (_trayHidden) return;
        _trayHidden = true;
        if (_screen == RootScreen.Racing && !_paused)
        {
            _paused = true;
            if (_pausePanel != null) _pausePanel.Visible = true;
            if (_physics != null)
                _audio?.UpdateAudio(0f, 0f, 0f, 0f, 0f, 0f, false, true);
        }
        PlayerProfile.Save();
        Input.MouseMode = Input.MouseModeEnum.Visible;
        GetWindow().Visible = false;
        GD.Print("[ApexNative] window minimized to tray");
    }

    private void RestoreFromTray()
    {
        if (!_trayHidden)
        {
            GetWindow().GrabFocus();
            return;
        }
        _trayHidden = false;
        GetWindow().Visible = true;
        GetWindow().GrabFocus();
        GD.Print("[ApexNative] window restored from tray");
    }

    private void CleanupTray()
    {
        if (_trayIndicatorId >= 0)
        {
            DisplayServer.DeleteStatusIndicator(_trayIndicatorId);
            _trayIndicatorId = -1;
        }
        if (_trayMenu.IsValid)
        {
            NativeMenu.FreeMenu(_trayMenu);
            _trayMenu = default;
        }
        _trayAvailable = false;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
        {
            if (_forceQuit || !_trayAvailable || _trayIndicatorId < 0)
                QuitGame();
            else
                MinimizeToTray();
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (_raceLoad != null)
        {
            if (key.Keycode == Key.Escape)
            {
                CancelRaceLoad();
                ShowLobby();
                ShowToast("已取消加载", new Color("#7fe4ff"));
            }
            return;
        }
        var code = key.Keycode;
        if (HandleModesKey(code)) return;
        if (_settingsOpen)
        {
            if (_bgmManagerOverlay?.Visible == true)
            {
                if (code == Key.Escape) CloseBgmManager();
                return;
            }
            if (code is Key.Escape or Key.O) CloseSettings();
            else if (code == Key.Q) CycleWeatherSetting();
            else if (code == Key.B) ToggleMusicSetting();
            else if (code == Key.N) NextMusicSetting();
            return;
        }
        if (_galleryOpen)
        {
            if (code is Key.Escape or Key.G) CloseGallery();
            else if (code is Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4 or Key.Key5 or Key.Key6)
                RemoveGallerySlot((int)code - (int)Key.Key1);
            else if (code is Key.Enter or Key.KpEnter) ConfirmGallery();
            return;
        }
        if (_networkScrim.Visible)
        {
            if (code == Key.Escape) CloseNetworkPanel();
            else if (_networkRoomPanel.Visible && code == Key.Q) CycleNetworkRoomWeather();
            else if (_networkRoomPanel.Visible && code == Key.N) { NextMusicSetting(); RefreshRoomPanel(); }
            else if (_networkRoomPanel.Visible && code == Key.B) { ToggleMusicSetting(); RefreshRoomPanel(); }
            else if (_networkRoomPanel.Visible && code == Key.R && _network.IsHost && _selectedTrack.Id == "workshop")
            { RerollWorkshopInLobby(); SyncHostLobbySelection(); }
            return;
        }
        if (code == Key.M)
        {
            _audio?.ToggleMute();
            _gameMusic?.SetMuted(_audio?.IsMuted == true);
            if (_screen == RootScreen.Racing)
                ShowToast(_audio?.IsMuted == true ? "音频已静音 · M 恢复" : "音频已开启", new Color("#7fe4ff"));
            return;
        }
        if (code == Key.B)
        {
            ToggleMusicSetting();
            return;
        }
        if (code == Key.N)
        {
            NextMusicSetting();
            return;
        }
        if (_screen == RootScreen.Lobby && _fadePhase == 0)
        {
            VehicleDef[] lobbyDeck = HomeGarageDeck();
            if (code == Key.Escape) ReturnToModes();
            else if (code == Key.O) OpenSettings(false);
            else if (_selectedTrack.IsWorld && code == Key.Q) CycleWeatherSetting();
            else if (_selectedTrack.Id == "hongkong" && code == Key.T) ToggleHarbourTimeFromLobby();
            else if (_selectedTrack.IsWorld && code is Key.Left or Key.Right or Key.A or Key.D) return;
            else if (_selectedTrack.IsWorld && code is Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4 or Key.Key5 or Key.Key6) return;
            else if (code == Key.G) OpenGallery();
            else if (code is Key.Left or Key.A) CycleClassic(-1);
            else if (code is Key.Right or Key.D) CycleClassic(1);
            else if (code is Key.Up or Key.W) SelectVehicle(Array.IndexOf(lobbyDeck, _selectedVehicle) - 1);
            else if (code is Key.Down or Key.S or Key.Tab) SelectVehicle(Array.IndexOf(lobbyDeck, _selectedVehicle) + 1);
            else if (code is Key.Enter or Key.KpEnter or Key.Space) BeginFadeToRace();
            else if (code == Key.R) RerollWorkshopInLobby();
            else if (code is Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4 or Key.Key5 or Key.Key6)
            {
                int idx = (int)code - (int)Key.Key1;
                if (idx < ClassicCount) SelectTrack(idx);
            }
            return;
        }
        if (_screen == RootScreen.Racing)
        {
            if (code == Key.Escape) TogglePause();
            else if (code == Key.R && _physics != null && !_paused && !NetworkRacing && _finishCeremonyRemaining <= 0f)
            {
                _physics.ResetAt(_physics.Proj.S, false);
                // ResetAt 会把氮气计数清零；同步声音/VFX 记账，避免复位后氮气点火音效丢失。
                _lastNitroTriggers = _physics.NitroTriggers;
                _lastJumpLandings = _physics.JumpLandings;
                _lastSpeedPadTriggers = _physics.SpeedPadTriggers;
                _nitroWasReady = false;
                _nitroWasActive = false;
                _prevRaceS = _physics.Proj.S;
            }
            else if (!NetworkRacing && !_soloLaunchCounting && _finishCeremonyRemaining <= 0f &&
                     code is Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4 or Key.Key5)
                SwitchRaceVehicle((int)code - (int)Key.Key1);
            return;
        }
        if (_screen == RootScreen.Results)
        {
            if (code is Key.Enter or Key.KpEnter) BeginFadeToRace();
            else if (code == Key.Escape) BeginFadeToLobby();
        }
    }

    public override void _Process(double delta)
    {
        if (_raceLoad != null)
        {
            AdvanceRaceLoad();
            return;
        }
        _frameCounter++;
        if (_captureFrame >= 0 && _frameCounter <= 120)
        {
            // CLI 性能采样使用轻量探针，直接观察 GPU 提交量从首帧到稳定态的爬升。
            ulong probeNow = Time.GetTicksUsec();
            double probeMs = _diagLastUsec == 0 ? 0.0 : (probeNow - _diagLastUsec) / 1000.0;
            _diagLastUsec = probeNow;
            if (_frameCounter <= 8 || (_frameCounter & (_frameCounter - 1)) == 0 || _frameCounter % 30 == 0)
            {
                GD.Print($"[PerfProbe] frame={_frameCounter} ms={probeMs:F1} fps={1000.0 / Math.Max(0.001, probeMs):F1} " +
                         $"primitives={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} " +
                         $"drawCalls={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} " +
                         $"objects={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame)} " +
                         $"textureMiB={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed) / 1048576}");
            }
        }
        if (_captureFrame >= 0 && _captureStartUsec == 0 && _frameCounter >= 4)
        {
            _totalCaptureStartUsec = _captureStartUsec = Time.GetTicksUsec();
            _totalCaptureStartFrame = _captureStartFrame = _frameCounter;
        }
        else if (_captureFrame >= 30 && _captureStartUsec != 0 && _frameCounter == _captureFrame / 2)
        {
            // 后半段窗口用于观察剔除着色器首帧编译尖峰后的稳定帧耗。
            _captureStartUsec = Time.GetTicksUsec();
            _captureStartFrame = _frameCounter;
        }
        if (_captureFrame >= 30 && _frameCounter >= _captureFrame / 2 && _raceLoad == null)
        {
            ulong now = Time.GetTicksUsec();
            if (_frameCounter == _captureFrame / 2) _frameTimes.Clear();
            else if (_previousCaptureTick != 0) _frameTimes.Add((now - _previousCaptureTick) / 1000.0);
            _previousCaptureTick = now;
        }
        UpdateFade((float)delta);
        if (_raceLoad != null) return;
        if (_screen == RootScreen.Lobby)
        {
            if (!ModesVisible && _turntable != null) _turntable.RotateY((float)delta * 0.27f);
        }
        else if (_screen == RootScreen.Racing || _screen == RootScreen.Results)
        {
            UpdateRace(delta);
            UpdateNetworkQa();
        }
        if (_networkOverlay != null && _network != null && _network.Active)
        {
            string hostCar = _network.IsHost ? _selectedVehicle.ShortName : GameData.Vehicle(_network.HostVehicleId).ShortName;
            string guestCar = _network.IsHost ? GameData.Vehicle(_networkRemoteVehicleId).ShortName : _selectedVehicle.ShortName;
            _networkOverlay.UpdateFrom(_network, _selectedTrack.ShortName, hostCar, guestCar);
        }
        if (_screen == RootScreen.Racing)
        {
            bool launchOverlayVisible = _networkOverlay?.Visible == true;
            bool menuOpen = _settingsOpen || _pausePanel.Visible;
            _hudTime.GetParent<Control>().Visible = !launchOverlayVisible;
            _hudToast.Visible = !launchOverlayVisible && !menuOpen;
            _hudPauseButton.Visible = _fadePhase == 0 && !menuOpen;
        }
        if (_captureFrame >= 0 && _frameCounter >= _captureFrame && !string.IsNullOrEmpty(_screenshotPath))
            SaveScreenshotAndQuit();
    }

    public override void _ExitTree()
    {
        HongKongSettingsBridge.Changed -= OnHongKongSettingsChanged;
        _raceLoad?.Dispose();
        if (IsInstanceValid(_world) && !_world!.IsInsideTree()) _world.Free();
        CleanupTray();
        VehicleVisual.ClearGlbCache();
        RuntimeAssets.Clear();
    }

    private void UpdateFade(float dt)
    {
        if (_fadePhase == 1)
        {
            _fadeAlpha = MoveToward(_fadeAlpha, 1f, dt / 0.26f);
            if (_fadeAlpha >= 0.999f)
            {
                _fadeMidAction?.Invoke();
                _fadeMidAction = null;
                _fadePhase = 2;
            }
        }
        else if (_fadePhase == 2)
        {
            _fadeAlpha = MoveToward(_fadeAlpha, 0f, dt / 0.4f);
            if (_fadeAlpha <= 0.001f) { _fadeAlpha = 0f; _fadePhase = 0; }
        }
        if (_fadeRect != null) _fadeRect.Color = new Color(0.008f, 0.012f, 0.024f, _fadeAlpha);
    }

    private static float MoveToward(float value, float target, float delta)
        => value < target ? MathF.Min(target, value + delta) : MathF.Max(target, value - delta);

    private void SaveScreenshotAndQuit()
    {
        if (!string.IsNullOrEmpty(_screenshotPath))
        {
            try
            {
                string? dir = System.IO.Path.GetDirectoryName(_screenshotPath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                ulong end = Time.GetTicksUsec();
                if (_frameTimes.Count > 0)
                {
                    _frameTimes.Sort();
                    int n = _frameTimes.Count;
                    double Percentile(double q) => _frameTimes[(int)Math.Ceiling(n * q) - 1];
                    GD.Print($"[Frames] samples={n} fps={1000 / _frameTimes.Average():F1} p95={Percentile(.95):F2} p99={Percentile(.99):F2} max={_frameTimes[^1]:F2} over60Budget={_frameTimes.Count(ms => ms > 1000.0 / 60)} s={_physics?.Proj.S:F0} textureMiB={RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed) / 1048576}");
                }
                var img = GetViewport().GetTexture().GetImage();
                Error err = _screenshotPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? img.SaveJpg(_screenshotPath, .96f) : img.SavePng(_screenshotPath);
                double avgMs = _captureStartUsec > 0 && _frameCounter > _captureStartFrame
                    ? (end - _captureStartUsec) / 1000.0 / (_frameCounter - _captureStartFrame)
                    : 0.0;
                double totalAvgMs = _totalCaptureStartUsec > 0 && _frameCounter > _totalCaptureStartFrame
                    ? (end - _totalCaptureStartUsec) / 1000.0 / (_frameCounter - _totalCaptureStartFrame)
                    : avgMs;
                long primitives = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
                long drawCalls = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
                long objects = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame);
                GD.Print($"[ApexNative] screenshot frame={_frameCounter} err={err} path={_screenshotPath} size={img.GetWidth()}x{img.GetHeight()} " +
                         $"avgFrameMs={avgMs:0.0} totalAvgFrameMs={totalAvgMs:0.0} steadyStart={_captureStartFrame} " +
                         $"primitives={primitives} drawCalls={drawCalls} objects={objects}");
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ApexNative] screenshot failed: {ex.Message}");
            }
        }
        GetTree().Quit(NetworkQaExitCode());
    }
}

/// <summary>右上角实时赛道图：真实路线轮廓、章节检查点、当前车辆位置与朝向。</summary>
public sealed partial class TrackMinimap : Control
{
    public Color AccentA = new("#56dff5");
    public Color AccentB = new("#ff54ad");

    private Font? _font;
    private Vector2[] _routePts = Array.Empty<Vector2>();
    private sealed class MapGate
    {
        public Vector2 Pos;
        public bool IsStart;
        public bool Passed;
    }
    private readonly List<MapGate> _gates = new();
    private Rect2 _mapRect;
    private ImageTexture? _kowloon;
    // Pixel bounds inside the supplied 1500x1000 plot, excluding axes and labels.
    private static readonly Rect2 KowloonPixels = new(0, 0, 750, 750);
    private static readonly Rect2 KowloonWorld = new(-3000, -2000, 6000, 6000);
    private float _minX, _minZ, _centerX, _centerZ, _scale = 1f;
    private TrackRoute? _route;
    private Vector2 _carPoint;
    private Vector2 _carDir = Vector2.Up;
    private Vector2 _opponentPoint;
    private bool _hasOpponent;
    private float _progress;
    private string _statusText = "LIVE";
    private StyleBoxFlat? _outerStyle;
    private StyleBoxFlat? _innerStyle;

    private static Color Alpha(Color c, float a) => new(c.R, c.G, c.B, a);

    public void Configure(TrackRoute route, IReadOnlyList<CheckpointGate> gates, Font font, Color accentA, Color accentB)
    {
        _route = route;
        _font = font;
        AccentA = accentA;
        AccentB = accentB;
        _mapRect = new Rect2(20f, 46f, Size.X - 40f, Size.Y - 96f);

        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var sample in route.Samples)
        {
            minX = MathF.Min(minX, sample.Pos.X);
            maxX = MathF.Max(maxX, sample.Pos.X);
            minZ = MathF.Min(minZ, sample.Pos.Z);
            maxZ = MathF.Max(maxZ, sample.Pos.Z);
        }
        _minX = minX; _minZ = minZ;
        _centerX = (minX + maxX) * 0.5f;
        _centerZ = (minZ + maxZ) * 0.5f;
        float rangeX = MathF.Max(1f, maxX - minX);
        float rangeZ = MathF.Max(1f, maxZ - minZ);
        _scale = MathF.Min(_mapRect.Size.X / rangeX, _mapRect.Size.Y / rangeZ) * 0.94f;

        _kowloon = null;
        const string chart = HongKongCircuit.Root + "routes/night-chart.png";
        if (route.Def.Id == "hongkong" && RuntimeAssets.Exists(chart))
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(RuntimeAssets.GetBytes(chart)) == Error.Ok)
            {
                image.GenerateMipmaps();
                _kowloon = ImageTexture.CreateFromImage(image);
                float side = Mathf.Min(Size.X-24,Size.Y-75);
                _mapRect = new Rect2((Size.X-side)*.5f,38,side,side);
            }
        }
        int stride = Math.Max(1, route.Samples.Length / (_kowloon == null ? 190 : 500));
        var pts = new List<Vector2>();
        for (int i = 0; i < route.Samples.Length; i += stride) pts.Add(MapWorld(route.Samples[i].Pos));
        if (route.Closed && pts.Count > 0) pts.Add(pts[0]);
        else if (!route.Closed && route.Samples.Length > 0)
        {
            Vector2 tail = MapWorld(route.Samples[^1].Pos);
            if (pts.Count == 0 || pts[^1].DistanceTo(tail) > 0.5f) pts.Add(tail);
        }
        _routePts = pts.ToArray();

        _gates.Clear();
        for (int i = 0; i < gates.Count; i++)
        {
            CheckpointGate gate = gates[i];
            _gates.Add(new MapGate
            {
                Pos = MapWorld(gate.Info.Center),
                IsStart = gate.Info.IsStart,
                Passed = gate.Passed,
            });
        }
        SetProgress(route, 0f, "0.0%");
    }

    public void MarkGatePassed(int gateIndex)
    {
        if (gateIndex < 0 || gateIndex >= _gates.Count) return;
        _gates[gateIndex].Passed = true;
        QueueRedraw();
    }

    public void SetProgress(TrackRoute route, float s, string status, float? opponentS = null)
    {
        _route = route;
        _progress = Mathf.Clamp(s / MathF.Max(1f, route.Length), 0f, 1f);
        _statusText = status;
        Vector3 pos = route.SamplePosition(s);
        Vector3 tan = route.SampleTangent(s);
        _carPoint = MapWorld(pos);
        Vector2 dir = new(tan.X, tan.Z);
        _carDir = dir.LengthSquared() > 1e-6f ? dir.Normalized() : Vector2.Up;
        _hasOpponent = opponentS.HasValue;
        if (opponentS.HasValue) _opponentPoint = MapWorld(route.SamplePosition(opponentS.Value));
        QueueRedraw();
    }

    private Vector2 MapWorld(Vector3 p)
    {
        if (_kowloon != null)
            return _mapRect.Position + (new Vector2(p.X, p.Z) - KowloonWorld.Position) / KowloonWorld.Size * _mapRect.Size;
        return new Vector2(
            _mapRect.Position.X + _mapRect.Size.X * 0.5f + (p.X - _centerX) * _scale,
            _mapRect.Position.Y + _mapRect.Size.Y * 0.5f + (p.Z - _centerZ) * _scale);
    }

    public override void _Draw()
    {
        if (_font == null) return;
        _outerStyle ??= new StyleBoxFlat
        {
            BgColor = new Color(0.016f, 0.026f, 0.048f, 0.9f),
            BorderColor = new Color(1f, 1f, 1f, 0.15f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16, CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
            ShadowColor = new Color(0f, 0f, 0f, 0.46f), ShadowSize = 16, ShadowOffset = new Vector2(0f, 6f),
        };
        _innerStyle ??= new StyleBoxFlat
        {
            BgColor = new Color(0.028f, 0.052f, 0.09f, 0.66f),
            BorderColor = new Color(0.55f, 0.72f, 0.95f, 0.1f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        };

        DrawStyleBox(_outerStyle, new Rect2(Vector2.Zero, Size));
        DrawRect(new Rect2(0f, 16f, 3f, 16f), AccentA);
        DrawString(_font, new Vector2(15f, 24f), "TRACK MAP", HorizontalAlignment.Left, 150f, 11, AccentA);
        DrawString(_font, new Vector2(90f, 24f), _statusText, HorizontalAlignment.Right, Size.X - 106f, 11, new Color(0.88f, 0.94f, 1f, 0.82f));

        DrawStyleBox(_innerStyle, new Rect2(10f, 35f, Size.X - 20f, Size.Y - 69f));
        Color grid = new(0.62f, 0.78f, 1f, 0.055f);
        for (int i = 1; i < 4; i++)
        {
            float gx = _mapRect.Position.X + _mapRect.Size.X * i / 4f;
            DrawLine(new Vector2(gx, _mapRect.Position.Y + 4f), new Vector2(gx, _mapRect.End.Y - 4f), grid, 1f);
        }
        for (int i = 1; i < 3; i++)
        {
            float gy = _mapRect.Position.Y + _mapRect.Size.Y * i / 3f;
            DrawLine(new Vector2(_mapRect.Position.X + 4f, gy), new Vector2(_mapRect.End.X - 4f, gy), grid, 1f);
        }

        if (_kowloon != null)
        {
            DrawTextureRectRegion(_kowloon, _mapRect, KowloonPixels, new Color(.88f,.93f,.96f,.89f));
            DrawCircle(new Vector2(Size.X - 26, 58), 13, new Color("#112536"));
        }
        // 指北针。
        float nx = Size.X - 26f, ny = 58f;
        DrawLine(new Vector2(nx, ny + 10f), new Vector2(nx, ny - 7f), new Color(0.85f, 0.93f, 1f, 0.55f), 1.3f, true);
        DrawColoredPolygon(new[] { new Vector2(nx, ny - 11f), new Vector2(nx - 3.6f, ny - 4f), new Vector2(nx + 3.6f, ny - 4f) }, AccentB);
        DrawString(_font, new Vector2(nx - 5f, ny + 23f), "N", HorizontalAlignment.Left, -1f, 9, new Color(0.78f, 0.88f, 1f, 0.65f));

        if (_routePts.Length >= 2)
        {
            DrawPolyline(_routePts, new Color(0f, 0f, 0f, 0.48f), 8f, true);
            DrawPolyline(_routePts, new Color(0.055f, 0.09f, 0.15f, 0.98f), 5.2f, true);
            DrawPolyline(_routePts, _kowloon != null ? new Color("#ff6025") : new Color(0.62f, 0.78f, 0.96f, 0.58f), _kowloon != null ? 3f : 2.1f, true);
        }

        foreach (MapGate gate in _gates)
        {
            Vector2 cp = gate.Pos;
            DrawCircle(cp, gate.IsStart ? 4.6f : 4.0f, new Color(0.025f, 0.045f, 0.08f, 0.98f));
            Color ring = gate.Passed ? new Color("#ffd166") : (gate.IsStart ? Colors.White : AccentA);
            DrawArc(cp, gate.IsStart ? 4.6f : 4.0f, 0f, MathF.Tau, 20, Alpha(ring, 0.92f), gate.Passed ? 2.0f : 1.45f, true);
            if (gate.Passed)
                DrawCircle(cp, 1.75f, ring);
        }
        if (_routePts.Length > 0)
        {
            Vector2 start = _routePts[0];
            DrawCircle(start, 4.2f, new Color(0.98f, 0.94f, 0.82f, 0.95f));
            DrawCircle(start, 2.2f, new Color(0.025f, 0.04f, 0.075f, 0.98f));
        }

        // 对手标记（AI 或联机对手）。
        if (_hasOpponent)
        {
            DrawCircle(_opponentPoint, 9f, Alpha(AccentB, 0.16f));
            DrawCircle(_opponentPoint, 5.5f, Alpha(AccentB, 0.95f));
            DrawCircle(_opponentPoint, 2f, Colors.White);
            DrawString(_font, _opponentPoint + new Vector2(7f, -5f), "AI", HorizontalAlignment.Left, 24f, 9, AccentB);
        }

        // 当前车辆：光晕 + 朝向箭头。
        DrawCircle(_carPoint, 12f, Alpha(AccentA, 0.12f));
        DrawCircle(_carPoint, 7.5f, Alpha(AccentA, 0.24f));
        DrawArc(_carPoint, 7.5f, 0f, MathF.Tau, 24, Alpha(AccentA, 0.8f), 1.4f, true);
        Vector2 side = new(-_carDir.Y, _carDir.X);
        Vector2 tip = _carPoint + _carDir * 8.5f;
        Vector2 back = _carPoint - _carDir * 5.2f;
        DrawColoredPolygon(new[] { tip, back + side * 4.4f, back - side * 4.4f }, AccentA);
        DrawCircle(_carPoint, 2.2f, Colors.White);

        // 页脚进度条。
        string left = _route?.Def.IsEndless == true ? "ENDLESS PROGRESS" : _route?.Closed == false ? "SPRINT PROGRESS" : "LAP PROGRESS";
        DrawString(_font, new Vector2(15f, Size.Y - 27f), left, HorizontalAlignment.Left, 150f, 9, new Color(0.62f, 0.74f, 0.9f, 0.72f));
        DrawString(_font, new Vector2(110f, Size.Y - 27f), $"{_progress * 100f:0.0}%", HorizontalAlignment.Right, Size.X - 126f, 10, new Color(0.92f, 0.96f, 1f, 0.9f));
        var bar = new Rect2(15f, Size.Y - 20f, Size.X - 30f, 4f);
        DrawRect(bar, new Color(0.12f, 0.17f, 0.25f, 0.95f));
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * _progress, bar.Size.Y)), AccentA);
    }
}
