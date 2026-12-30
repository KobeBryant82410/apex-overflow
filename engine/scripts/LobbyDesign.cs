using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 赛事转播级主菜单：深空墨蓝摄影棚、中央实时车辆、左右单层毛玻璃、
/// 六张等高赛道卡、五车车库与真实个人最佳记录。
/// </summary>
public sealed partial class GameRoot
{
    private const string ScreenShaderCode = """
shader_type spatial;
render_mode unshaded, cull_disabled;

uniform sampler2D lobby_view : source_color, filter_linear_mipmap;
uniform int scene = 1;
uniform int conditions = 0;
uniform vec4 color_top : source_color = vec4(0.039, 0.086, 0.200, 1.0);
uniform vec4 color_bottom : source_color = vec4(0.018, 0.039, 0.102, 1.0);
uniform vec4 accent : source_color = vec4(0.18, 0.90, 0.84, 1.0);

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

void fragment() {
    vec2 uv = UV;
    vec3 col = mix(color_top.rgb, color_bottom.rgb, smoothstep(0.0, 1.0, uv.y));

    // 展屏纵深：中心稍亮，四角沉入深蓝。
    vec2 c = (uv - vec2(0.5)) * vec2(1.15, 1.0);
    float vignette = 1.0 - smoothstep(0.25, 0.76, length(c));
    col *= 0.68 + 0.32 * vignette;

    // 极淡测绘网格，仅用于暗示动态线路屏，不抢车辆焦点。
    vec2 grid_uv = uv * vec2(30.0, 12.0);
    vec2 grid_line = abs(fract(grid_uv) - 0.5);
    float grid = smoothstep(0.485, 0.5, max(grid_line.x, grid_line.y));
    float grid_fade = smoothstep(0.62, 0.12, abs(uv.x - 0.5) * 0.8 + abs(uv.y - 0.55) * 0.45);
    col += accent.rgb * grid * 0.007 * grid_fade;

    // 横向缓慢扫过的光带：屏幕的“动态光效”。
    float sweep_x = fract(uv.x - TIME * 0.034);
    float sweep = exp(-pow((sweep_x - 0.5) * 8.5, 2.0));
    col += accent.rgb * sweep * 0.022 * (0.35 + 0.65 * uv.y);

    // 底部极光地平线与细扫描纹。
    float horizon = exp(-pow((uv.y - 0.26) * 4.2, 2.0));
    col += accent.rgb * horizon * 0.018;
    col *= 0.985 + 0.015 * sin(uv.y * 72.0 + TIME * 0.7);

    // 1px 级别内发光边与轻微颗粒。
    float edge = max(smoothstep(0.014, 0.0, uv.y), smoothstep(0.986, 1.0, uv.y));
    col += accent.rgb * edge * 0.18;
    float n = hash12(floor(FRAGCOORD.xy * 0.5) + floor(TIME * 12.0) * 13.0);
    col += (n - 0.5) * 0.003;

    if (scene > 0) {
        vec2 p = scene == 2
            ? vec2(uv.x * 0.70 + 0.17, uv.y * 0.95 + 0.025)
            : vec2(uv.x * 0.82 + 0.18, uv.y * 0.77 + 0.10);
        vec3 view = texture(lobby_view, p).rgb;
        if (conditions == 1) view = mix(view, vec3(dot(view, vec3(0.30, 0.59, 0.11))), 0.42);
        if (conditions == 2) view = view * vec3(1.35, 0.85, 0.58) + vec3(0.065, 0.024, 0.01);
        col = mix(col, view * 0.86, smoothstep(0.0, 0.21, uv.y) * (1.0 - smoothstep(0.78, 1.0, uv.y)));
    }

    ALBEDO = col;
}
""";

    private LobbyGradeOverlay? _dGrade;
    private LobbyGlass? _dPbGlass;
    private LobbyGlass? _dTrackGlass;
    private LobbyGlass? _dGarageGlass;

    private Label? _dPbRecord;
    private Label? _dPbSummary;
    private Label? _dTrackMode;
    private Label? _dTrackName;
    private Label? _dTrackEn;
    private Label? _dTrackDesc;
    private Label? _dTrackLength;
    private Label? _dDifficultyText;
    private Label? _dRouteMeta;
    private Label? _dVehicleName;
    private Label? _dVehicleMeta;
    private Label? _dVehicleTagline;
    private Label? _dSource;
    private Label? _dGarageCount;

    private LobbyDifficultyDots? _dDifficultyDots;
    private LobbyTagsStrip? _dTags;
    private LobbyRouteProfile? _dRoute;
    private LobbyStatBars? _dStats;
    private LobbySpecList? _dSpecs;
    private LobbyCtaFill? _dCta;
    private Button? _dStartBtn;

    private readonly List<Button> _dTrackButtons = new();
    private readonly List<LobbyTrackCardPaint> _dTrackPaints = new();
    private readonly List<Button> _dVehicleButtons = new();
    private readonly List<LobbyVehicleRowPaint> _dVehiclePaints = new();

    private ImageTexture? _lobbyViewTexture;
    private string _lobbyViewPath = "";
    private ShaderMaterial? _dScreenMat;
    private Label3D? _dScreenTitle;
    private Label3D? _dScreenEn;
    private Label3D? _dScreenTagline;
    private Label3D? _dScreenMeta;

    private Label LobbyText(Node parent, string text, Vector2 pos, Vector2 size, Font font, int fontSize, Color color,
        HorizontalAlignment align = HorizontalAlignment.Left, TextServer.AutowrapMode wrap = TextServer.AutowrapMode.Off,
        int lineSpacing = 0)
    {
        var label = new Label
        {
            Text = text,
            Position = pos,
            Size = size,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Top,
            AutowrapMode = wrap,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0f));
        if (lineSpacing != 0) label.AddThemeConstantOverride("line_spacing", lineSpacing);
        label.Size = size;
        parent.AddChild(label);
        return label;
    }

    private static ColorRect LobbyRule(Node parent, Vector2 pos, Vector2 size, float alpha = 0.085f)
    {
        var line = new ColorRect
        {
            Position = pos,
            Size = size,
            Color = LobbyPalette.A(LobbyPalette.Text, alpha),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        parent.AddChild(line);
        return line;
    }

    private static LobbyGlass AddLobbyGlass(Control parent, string name, Vector2 pos, Vector2 size, float radius = 16f,
        Color? tint = null, float dim = 0.46f, float blur = 4.2f)
    {
        var glass = new LobbyGlass { Name = name, Position = pos };
        parent.AddChild(glass);
        glass.Configure(size, radius, tint ?? new Color(0.035f, 0.055f, 0.096f, 0.15f),
            LobbyPalette.A(LobbyPalette.Text, 0.15f), blur, dim, 0.022f);
        return glass;
    }

    private void StyleQuietLobbyButton(Button button, int fontSize = 14)
    {
        StyleBoxFlat Make(Color fill, Color border)
        {
            var style = LobbyDraw.Rounded(fill, border, 1f, 8);
            style.ContentMarginLeft = 10f;
            style.ContentMarginRight = 10f;
            return style;
        }
        Color fill = new(0.035f, 0.055f, 0.092f, 0.68f);
        button.AddThemeStyleboxOverride("normal", Make(fill, LobbyPalette.A(LobbyPalette.Text, 0.16f)));
        button.AddThemeStyleboxOverride("hover", Make(new Color(0.060f, 0.090f, 0.140f, 0.84f), LobbyPalette.A(LobbyPalette.Text, 0.34f)));
        button.AddThemeStyleboxOverride("pressed", Make(new Color(0.025f, 0.043f, 0.075f, 0.92f), LobbyPalette.A(LobbyPalette.Text, 0.46f)));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeFontOverride("font", LobbyFonts.CjkMedium);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.AddThemeColorOverride("font_color", LobbyPalette.Text);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", LobbyPalette.Text);
        button.AddThemeColorOverride("font_focus_color", LobbyPalette.Text);
        button.FocusMode = Control.FocusModeEnum.None;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    private void StyleGalleryNavButton(Button button, int fontSize = 11)
    {
        StyleBoxFlat Make(Color fill, Color border, float width)
        {
            var style = LobbyDraw.Rounded(fill, border, width, 9);
            style.ContentMarginLeft = 12f;
            style.ContentMarginRight = 12f;
            return style;
        }
        button.AddThemeStyleboxOverride("normal",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.115f), LobbyPalette.A(LobbyPalette.Cyan, 0.72f), 1.2f));
        button.AddThemeStyleboxOverride("hover",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.22f), LobbyPalette.CyanBright, 1.4f));
        button.AddThemeStyleboxOverride("pressed",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.075f), LobbyPalette.Cyan, 1.2f));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeFontOverride("font", LobbyFonts.CjkMedium);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.AddThemeColorOverride("font_color", LobbyPalette.CyanBright);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", LobbyPalette.Text);
        button.FocusMode = Control.FocusModeEnum.None;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    private static void ApplyDesignTrackButtonStyle(Button button, bool selected, Color accent)
    {
        StyleBoxFlat Make(Color fill, Color border, bool glow)
        {
            var style = LobbyDraw.Rounded(fill, border, 1f, 12);
            if (glow)
            {
                style.ShadowColor = LobbyPalette.A(accent, 0.15f);
                style.ShadowSize = 11;
                style.ShadowOffset = new Vector2(0f, 4f);
            }
            return style;
        }
        Color selectedFill = new(0.042f, 0.071f, 0.114f, 0.92f);
        Color idleFill = new(0.024f, 0.039f, 0.066f, 0.88f);
        Color selectedBorder = LobbyPalette.A(accent, 0.88f);
        Color idleBorder = LobbyPalette.A(LobbyPalette.Text, 0.14f);
        Color hoverBorder = LobbyPalette.A(LobbyPalette.Text, 0.32f);
        if (selected)
        {
            button.AddThemeStyleboxOverride("normal", Make(selectedFill, selectedBorder, true));
            button.AddThemeStyleboxOverride("hover", Make(selectedFill.Lightened(0.035f), accent.Lightened(.16f), false));
            button.AddThemeStyleboxOverride("pressed", Make(selectedFill.Darkened(0.03f), accent, false));
        }
        else
        {
            button.AddThemeStyleboxOverride("normal", Make(idleFill, idleBorder, false));
            button.AddThemeStyleboxOverride("hover", Make(idleFill.Lightened(0.045f), hoverBorder, false));
            button.AddThemeStyleboxOverride("pressed", Make(idleFill.Darkened(0.025f), LobbyPalette.A(LobbyPalette.Text, 0.40f), false));
        }
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
    }

    private static void ApplyDesignVehicleButtonStyle(Button button, bool selected)
    {
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("focus", empty);
        if (selected)
        {
            var selectedStyle = LobbyDraw.Rounded(
                new Color("#124451"),
                LobbyPalette.A(LobbyPalette.Cyan, 0.96f), 1f, 5);
            selectedStyle.BorderWidthLeft = 5;
            var hoverStyle = LobbyDraw.Rounded(
                LobbyPalette.A(LobbyPalette.Cyan, 0.125f),
                LobbyPalette.A(LobbyPalette.CyanBright, 0.92f), 1f, 8);
            button.AddThemeStyleboxOverride("normal", selectedStyle);
            button.AddThemeStyleboxOverride("hover", hoverStyle);
            button.AddThemeStyleboxOverride("pressed", selectedStyle);
        }
        else
        {
            var hoverStyle = LobbyDraw.Rounded(
                LobbyPalette.A(LobbyPalette.Text, 0.035f),
                LobbyPalette.A(LobbyPalette.Text, 0f), 0f, 8);
            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("hover", hoverStyle);
            button.AddThemeStyleboxOverride("pressed", hoverStyle);
        }
    }

    private static string LobbyRecordLine(TrackDef def)
    {
        TrackRecord? rec = PlayerProfile.GetRecord(def);
        if (rec == null || rec.CompletedRuns <= 0)
            return $"{def.ShortName}  ·  尚无战绩  ·  完成首跑后自动写入个人最佳";
        if (def.IsEndless)
            return $"{def.ShortName}  ·  最远 {rec.BestDistanceKm:0.00} km  ·  最高 {rec.BestScore:N0} 分  ·  {rec.CompletedRuns} 次挑战";
        string vehicle = string.IsNullOrEmpty(rec.VehicleName) ? "" : $"  ·  {rec.VehicleName}";
        return $"{def.ShortName}  ·  最佳 {PlayerProfile.FormatTime(rec.BestTimeSeconds)}  ·  极速 {rec.TopSpeedKph:0} km/h  ·  {rec.CompletedRuns} 次完赛{vehicle}";
    }

    private static (string text, string caption) LobbyCardRecord(TrackDef def)
    {
        TrackRecord? rec = PlayerProfile.GetRecord(def);
        if (rec == null || rec.CompletedRuns <= 0) return ("--:--.-", "PB");
        if (def.IsEndless)
        {
            if (rec.BestDistanceKm <= 0.001f) return ("--:--.-", "PB");
            return ($"{rec.BestDistanceKm:0.00} KM", "DIST");
        }
        if (!rec.HasTime) return ("--:--.-", "PB");
        return (PlayerProfile.FormatTime(rec.BestTimeSeconds), "PB");
    }

    private Control _classicStrip = null!;
    private Control _worldStrip = null!;
    private readonly Button[] _worldWeather = new Button[3];
    private readonly LobbyWeatherPreview[] _weatherArt = new LobbyWeatherPreview[3];
    private Button _worldDayButton = null!;
    private Button _worldNightButton = null!;
    private Label _worldTimeLabel = null!;
    private Control _swissFlag = null!;

    private Label _worldHeading = null!;
    private Button _worldCity = null!;
    private Label _worldHint = null!;
    private Label _worldCredit = null!;

    private void BuildWorldStrip()
    {
        _worldStrip = AddLobbyGlass(_lobbyUi, "WorldWeather", new Vector2(24, 682), new Vector2(1168, 190), 12,
            new Color("#071627a8"), 0.28f);
        _worldHeading = LobbyText(_worldStrip, "", new(22, 14), new(360, 24), LobbyFonts.Caps, 13, LobbyPalette.CyanBright);
        _worldCity = new Button { Position = new(22, 48), Size = new(355, 62) };
        StyleQuietLobbyButton(_worldCity, 22);
        _worldCity.AddThemeStyleboxOverride("disabled", LobbyDraw.Rounded(
            LobbyPalette.A(LobbyPalette.Cyan, 0.06f), LobbyPalette.A(LobbyPalette.Cyan, 0.24f), 1f, 8));
        _worldCity.AddThemeColorOverride("font_disabled_color", LobbyPalette.Text);
        _worldCity.Pressed += () =>
        {
            if (_selectedTrack.Id == "workshop") RerollWorkshopInLobby();
            else OpenDestinations();
        };
        _worldStrip.AddChild(_worldCity);
        _worldHint = LobbyText(_worldStrip, "", new(24, 118), new(350, 26), LobbyFonts.CjkMedium, 14, LobbyPalette.Muted);
        _worldCredit = LobbyText(_worldStrip, "", new(24, 155), new(365, 22), LobbyFonts.BarlowSemi, 14, LobbyPalette.Muted);
        LobbyRule(_worldStrip, new(392, 21), new(1, 148), 0.20f);
        LobbyText(_worldStrip, "比赛天气   /   WEATHER", new(409, 13), new(340, 28), LobbyFonts.Caps, 14, LobbyPalette.Text);
        LobbyText(_worldStrip, "Q 切换天气", new(632, 13), new(126, 26), LobbyFonts.CjkMedium, 13, LobbyPalette.CyanBright, HorizontalAlignment.Right);
        LobbyRule(_worldStrip, new(774, 20), new(1, 24), 0.20f);
        _worldTimeLabel = LobbyText(_worldStrip, "时段", new(790, 13), new(48, 26), LobbyFonts.CjkMedium, 13, LobbyPalette.Muted);
        _worldDayButton = MakeWorldTimeButton("白天", new(842, 8), new(140, 32), true);
        _worldNightButton = MakeWorldTimeButton("夜晚", new(990, 8), new(140, 32), false);
        for (int i = 0; i < _worldWeather.Length; i++)
        {
            int choice = i;
            var button = new Button { Position = new(408 + i * 247, 48), Size = new(232, 120),
                Flat = true, FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
            var art = new LobbyWeatherPreview { Variant = i, Size = button.Size, MouseFilter = Control.MouseFilterEnum.Ignore };
            button.AddChild(art);
            button.MouseEntered += () => art.Hover(true);
            button.MouseExited += () => art.Hover(false);
            _weatherArt[i] = art;
            button.Pressed += () => SelectWeatherSetting(choice);
            _worldWeather[i] = button;
            _worldStrip.AddChild(button);
        }
    }

    private Button MakeWorldTimeButton(string text, Vector2 position, Vector2 size, bool day)
    {
        var button = new Button
        {
            Text = text, Position = position, Size = size,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        button.AddThemeFontOverride("font", LobbyFonts.CjkHeavy);
        button.AddThemeFontSizeOverride("font_size", 14);
        button.Pressed += () =>
        {
            if (HarbourTime.Instance.IsDay == day) return;
            HarbourTime.Instance.SetDay(day);
            _audio?.PlayUiClick();
        };
        _worldStrip.AddChild(button);
        return button;
    }

    private static void ApplyWorldTimeButtonStyle(Button button, bool active)
    {
        Color fill = active
            ? LobbyPalette.A(LobbyPalette.Cyan, 0.24f)
            : new Color(0.035f, 0.055f, 0.092f, 0.68f);
        Color hover = active
            ? LobbyPalette.A(LobbyPalette.Cyan, 0.34f)
            : new Color(0.075f, 0.110f, 0.165f, 0.86f);
        Color border = active ? LobbyPalette.CyanBright : LobbyPalette.A(LobbyPalette.Text, 0.20f);
        Color hoverBorder = active ? LobbyPalette.CyanBright : LobbyPalette.A(LobbyPalette.Text, 0.40f);
        button.AddThemeStyleboxOverride("normal", LobbyDraw.Rounded(fill, border, active ? 1.6f : 1f, 8));
        button.AddThemeStyleboxOverride("hover", LobbyDraw.Rounded(hover, hoverBorder, active ? 1.6f : 1f, 8));
        button.AddThemeStyleboxOverride("pressed", LobbyDraw.Rounded(fill, border, active ? 1.6f : 1f, 8));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeColorOverride("font_color", active ? LobbyPalette.CyanBright : LobbyPalette.Text);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", Colors.White);
    }

    private void ToggleHarbourTimeFromLobby()
    {
        if (_selectedTrack.Id != "hongkong") return;
        HarbourTime.Instance.Activate();
        _audio?.PlayUiClick();
    }

    private void UpdateWorldWeather()
    {
        UpdateLobbyStageScreen(_selectedTrack);
        if (_worldStrip == null || !_worldStrip.Visible) return;
        bool workshop = _selectedTrack.Id == "workshop";
        bool harbour = _selectedTrack.Layout == "hongkong";
        bool canCycle = GameData.Tracks.Length - ClassicCount > 1;
        string city = _selectedTrack.Id == "lausanne" ? "洛桑" : _selectedTrack.Id == "zurich" ? "苏黎世" : harbour ? "香港" : "日内瓦";
        _worldHeading.Text = workshop ? "创意工坊   /   WORKSHOP" : "世界地图   /   DESTINATION";
        _worldCity.Text = workshop ? $"{city}路网    /    R 重掷"
            : _selectedTrack.Available ? $"{city}    /    {_selectedTrack.LengthText}" : $"{city}    /    待接入";
        _worldCity.Disabled = !workshop && !canCycle;
        _worldCity.MouseDefaultCursorShape = _worldCity.Disabled ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand;
        _worldHint.Text = workshop ? $"本次路线    {_selectedTrack.LengthText}    ·    种子 {_selectedTrack.Seed % 100000:0000}"
            : !_selectedTrack.Available ? "地图数据未安装"
            : canCycle ? "点击城市重新选择目的地" : "普兰帕莱广场出发    ·    瑞士";
        bool hongkong = _selectedTrack.Id == "hongkong";
        _worldTimeLabel.Visible = _worldDayButton.Visible = _worldNightButton.Visible = hongkong;
        if (hongkong)
        {
            bool day = HarbourTime.Instance.IsDay;
            ApplyWorldTimeButtonStyle(_worldDayButton, day);
            ApplyWorldTimeButtonStyle(_worldNightButton, !day);
            _worldHint.Text = day ? "中环穿城  ·  白天  ·  右上切换 [T]" : "中环穿城  ·  夜晚  ·  右上切换 [T]";
        }
        _worldCredit.Text = _selectedTrack.Id == "lausanne" ? "© OSM · OpenFreeMap · Freeze750 CC BY-SA 3.0" : _selectedTrack.Id == "zurich" ? "© OSM · © swisstopo · D. Kraft CC BY-SA 3.0" : harbour ? "© HKSAR Government · LandsD/TD/CEDD · DATA.GOV.HK"
            : "© OpenStreetMap contributors · SITG · © swisstopo";
        _worldCredit.TooltipText = _selectedTrack.Id == "lausanne" ? "洛桑实景：Freeze750 摄，Bogomolov.PL 调色，CC BY-SA 3.0。路网：OpenFreeMap / OpenMapTiles / © OpenStreetMap contributors。" : _selectedTrack.Id == "zurich" ? "苏黎世主题图：Daniel Kraft 摄（Wikimedia Commons，CC BY-SA 3.0，缩放适配）；地图数据 © OpenStreetMap contributors · Stadt Zürich · © swisstopo · 详见 THIRD_PARTY_NOTICES.md" : harbour ? "香港特别行政区政府地政总署、运输署及土木工程拓展署 · DATA.GOV.HK · 详见 THIRD_PARTY_NOTICES.md" : "";
        for (int i = 0; i < _weatherArt.Length; i++)
            _weatherArt[i].Refresh(i == _weatherVariant, harbour, harbour && !HarbourTime.Instance.IsDay);
    }

    private void UpdateLobbyStageScreen(TrackDef def)
    {
        bool harbour = def.Layout == "hongkong";
        string path = def.Id == "lausanne" ? "res://assets/ui/lobby/lausanne.jpg" : def.Id == "zurich" ? "res://assets/ui/lobby/zurich.jpg" : harbour ? "res://assets/ui/lobby/hongkong.jpg" : "res://assets/ui/lobby/geneva.jpg";
        if (_lobbyViewTexture == null || _lobbyViewPath != path)
        {
            _lobbyViewPath = path;
            _lobbyViewTexture = null;
            if (RuntimeAssets.Exists(path))
            {
                using var image = new Image();
                if (image.LoadJpgFromBuffer(RuntimeAssets.GetBytes(path)) == Error.Ok)
                {
                    image.GenerateMipmaps();
                    _lobbyViewTexture = ImageTexture.CreateFromImage(image);
                }
            }
        }
        if (_dScreenMat == null) return;
        if (_lobbyViewTexture != null) _dScreenMat.SetShaderParameter("lobby_view", _lobbyViewTexture);
        _dScreenMat.SetShaderParameter("scene", _lobbyViewTexture == null ? 0 : harbour ? 2 : 1);
        _dScreenMat.SetShaderParameter("conditions", _weatherVariant);
    }

    private void BuildLobbyUi()
    {
        _dTrackButtons.Clear();
        _dTrackPaints.Clear();
        _dVehicleButtons.Clear();
        _dVehiclePaints.Clear();

        _dGrade = new LobbyGradeOverlay { Name = "LobbyGradeOverlay", MouseFilter = Control.MouseFilterEnum.Ignore };
        _lobbyUi.AddChild(_dGrade);
        _dGrade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // 顶部统一停靠栏：品牌、个人最佳与入口按钮共享一条基线。
        _dPbGlass = AddLobbyGlass(_lobbyUi, "TopDockGlass", new Vector2(20f, 12f), new Vector2(1560f, 62f), 14f,
            new Color(0.032f, 0.052f, 0.090f, 0.15f), 0.34f, 4.6f);
        for (int stripe = 0; stripe < 3; stripe++)
        {
            var mark = LobbyRule(_dPbGlass, new(21 + stripe * 9, 31 - stripe * 6), new(6, 15 + stripe * 6));
            mark.Color = LobbyPalette.Cyan;
            mark.RotationDegrees = 18f;
        }
        LobbyText(_dPbGlass, "HORIZONS", new Vector2(57, 6), new Vector2(181, 52),
            LobbyFonts.Numeric, 39, LobbyPalette.Text);
        LobbyText(_dPbGlass, "GARAGE", new Vector2(218, 23), new Vector2(116, 26),
            LobbyFonts.CapsWide, 15, LobbyPalette.CyanBright);
        LobbyRule(_dPbGlass, new Vector2(340f, 10f), new Vector2(1f, 42f), 0.12f);
        LobbyText(_dPbGlass, "个人最佳  /  PERSONAL BEST", new Vector2(362f, 8f), new Vector2(300f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.Muted);
        _dPbSummary = LobbyText(_dPbGlass, "", new Vector2(690f, 9f), new Vector2(384f, 15f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.Muted, HorizontalAlignment.Right);
        _dPbRecord = LobbyText(_dPbGlass, "", new Vector2(362f, 27f), new Vector2(744f, 24f),
            LobbyFonts.CjkMedium, 13, LobbyPalette.Text);

        _galleryEntryButton = new Button
        {
            Name = "GalleryEntryButton",
            Position = new Vector2(1112f, 22f),
            Size = new Vector2(154f, 40f),
            Text = $"Gallery 图鉴  ·  {GameData.AllVehicles.Length:00}",
            TooltipText = "打开汽车 Gallery（快捷键 G）",
        };
        StyleGalleryNavButton(_galleryEntryButton, 13);
        _galleryEntryButton.Pressed += OpenGallery;
        _lobbyUi.AddChild(_galleryEntryButton);

        var modes = new Button
        {
            Position = new Vector2(1274f, 24f), Size = new Vector2(142f, 38f), Text = "模式选择  ·  Esc",
        };
        StyleQuietLobbyButton(modes, 13);
        modes.Pressed += () => ReturnToModes();
        _lobbyUi.AddChild(modes);
        var settingsButton = new Button
        {
            Name = "SettingsEntryButton",
            Position = new Vector2(1424f, 24f),
            Size = new Vector2(136f, 38f),
            Text = "设置  ·  O",
        };
        StyleQuietLobbyButton(settingsButton, 13);
        settingsButton.Pressed += () => OpenSettings(false);
        _lobbyUi.AddChild(settingsButton);

        // 左侧：赛道简报（紧凑信息层级，小字号、宽留白）。
        _dTrackGlass = AddLobbyGlass(_lobbyUi, "TrackBriefingGlass", new Vector2(24f, 88f), new Vector2(366f, 576f), 12f,
            new Color("#071628aa"), 0.32f);
        _swissFlag = new Control { Position = new(316, 50), Size = new(34, 34), MouseFilter = Control.MouseFilterEnum.Ignore };
        _dTrackGlass.AddChild(_swissFlag);
        var flag = LobbyRule(_swissFlag, Vector2.Zero, new(34, 34));
        flag.Color = new Color("#ED233B");
        LobbyRule(_swissFlag, new(14, 6), new(6, 22)).Color = Colors.White;
        LobbyRule(_swissFlag, new(6, 14), new(22, 6)).Color = Colors.White;
        LobbyText(_dTrackGlass, "赛道信息", new Vector2(16f, 12f), new Vector2(90f, 18f),
            LobbyFonts.CjkMedium, 10, LobbyPalette.Muted);
        LobbyText(_dTrackGlass, "CIRCUIT BRIEFING", new Vector2(106f, 14f), new Vector2(244f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim, HorizontalAlignment.Right);
        LobbyRule(_dTrackGlass, new Vector2(16f, 34f), new Vector2(334f, 1f), 0.09f);

        _dTrackMode = LobbyText(_dTrackGlass, "", new Vector2(16f, 40f), new Vector2(334f, 17f),
            LobbyFonts.CjkMedium, 10, LobbyPalette.Cyan);
        _dTrackName = LobbyText(_dTrackGlass, "", new Vector2(16f, 54f), new Vector2(334f, 45f),
            LobbyFonts.CjkHeavy, 25, LobbyPalette.Text);
        _dTrackEn = LobbyText(_dTrackGlass, "", new Vector2(16f, 96f), new Vector2(334f, 15f),
            LobbyFonts.Caps, 10, LobbyPalette.Muted);
        _dTrackDesc = LobbyText(_dTrackGlass, "", new Vector2(16f, 114f), new Vector2(334f, 96f),
            LobbyFonts.CjkRegular, 13, LobbyPalette.Text, HorizontalAlignment.Left,
            TextServer.AutowrapMode.Arbitrary, 5);

        LobbyText(_dTrackGlass, "里程  DISTANCE", new Vector2(16f, 214f), new Vector2(104f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        LobbyText(_dTrackGlass, "难度  LEVEL", new Vector2(248f, 214f), new Vector2(102f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        LobbyRule(_dTrackGlass, new Vector2(240f, 221f), new Vector2(1f, 42f), 0.075f);
        _dTrackLength = LobbyText(_dTrackGlass, "", new Vector2(16f, 235f), new Vector2(214f, 26f),
            LobbyFonts.Numeric, 22, LobbyPalette.Text);
        _dDifficultyDots = new LobbyDifficultyDots
        {
            Position = new Vector2(249f, 245f),
            Size = new Vector2(52f, 7f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dTrackGlass.AddChild(_dDifficultyDots);
        _dDifficultyText = LobbyText(_dTrackGlass, "", new Vector2(308f, 237f), new Vector2(42f, 22f),
            LobbyFonts.Numeric, 14, LobbyPalette.Text, HorizontalAlignment.Right);
        LobbyRule(_dTrackGlass, new Vector2(16f, 272f), new Vector2(334f, 1f), 0.075f);

        LobbyText(_dTrackGlass, "赛段特征  /  CHARACTER", new Vector2(16f, 279f), new Vector2(292f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        _dTags = new LobbyTagsStrip
        {
            Position = new Vector2(16f, 296f),
            Size = new Vector2(334f, 50f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dTrackGlass.AddChild(_dTags);
        LobbyRule(_dTrackGlass, new Vector2(16f, 352f), new Vector2(334f, 1f), 0.075f);

        LobbyText(_dTrackGlass, "路线轮廓", new Vector2(16f, 359f), new Vector2(62f, 17f),
            LobbyFonts.CjkMedium, 10, LobbyPalette.Muted);
        LobbyText(_dTrackGlass, "ROUTE PROFILE", new Vector2(80f, 361f), new Vector2(130f, 15f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        _dRouteMeta = LobbyText(_dTrackGlass, "", new Vector2(206f, 361f), new Vector2(144f, 15f),
            LobbyFonts.Caps, 10, LobbyPalette.Muted, HorizontalAlignment.Right);
        var chart = new Control { Position = new(16, 382), Size = new(334, 180), MouseFilter = Control.MouseFilterEnum.Ignore };
        chart.Draw += () =>
        {
            chart.DrawRect(new Rect2(Vector2.Zero, chart.Size), new Color("#04132586"));
            for (int x = 9; x < 334; x += 16)
            for (int y = 11; y < 179; y += 16)
                chart.DrawRect(new Rect2(x, y, 1, 1), LobbyPalette.A(Colors.White, 0.23f));
        };
        _dTrackGlass.AddChild(chart);
        _dRoute = new LobbyRouteProfile
        {
            Position = new Vector2(16f, 382f),
            Size = new Vector2(334f, 178f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dTrackGlass.AddChild(_dRoute);

        _classicStrip = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _lobbyUi.AddChild(_classicStrip);
        _classicStrip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        BuildWorldStrip();
        LobbyText(_classicStrip, "选择赛道", new Vector2(24f, 658f), new Vector2(68f, 17f),
            LobbyFonts.CjkMedium, 10, LobbyPalette.Muted);
        LobbyText(_classicStrip, "TRACK SELECT", new Vector2(96f, 660f), new Vector2(150f, 15f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        LobbyText(_classicStrip, "滚轮 / ← → 切换赛道   ·   R 重掷创意工坊   ·   ENTER 发车",
            new Vector2(600f, 660f), new Vector2(592f, 15f), LobbyFonts.Caps, 10,
            LobbyPalette.MutedDim, HorizontalAlignment.Right);

        const float cardH = 184f, cardX0 = 24f, cardY = 686f, gap = 12f;
        float cardStep = (1192f - cardX0 + gap) / Mathf.Max(1, ClassicCount);
        float cardW = cardStep - gap;
        for (int i = 0; i < GameData.Tracks.Length; i++)
        {
            int index = i;
            TrackDef def = GameData.Tracks[i];
            var button = new Button
            {
                Name = $"DesignTrackCard{index + 1}",
                Position = new Vector2(cardX0 + i * cardStep, cardY),
                Size = new Vector2(cardW, cardH),
                PivotOffset = new Vector2(cardW * 0.5f, cardH * 0.5f),
                Text = "",
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            };
            button.Pressed += () => SelectTrack(index);
            button.MouseEntered += () =>
            {
                if (_selectedTrack.Id != def.Id && _dTrackButtons.Count > index && _dTrackButtons[index] != null)
                    _dTrackButtons[index].Modulate = Colors.White;
            };
            button.MouseExited += () =>
            {
                if (_selectedTrack.Id != def.Id && _dTrackButtons.Count > index && _dTrackButtons[index] != null)
                    _dTrackButtons[index].Modulate = new Color(1f, 1f, 1f, 0.90f);
            };
            _lobbyUi.AddChild(button);
            var paint = new LobbyTrackCardPaint
            {
                Position = Vector2.Zero,
                Size = new Vector2(cardW, cardH),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            button.AddChild(paint);
            BindWheel(button, CycleClassic);
            _dTrackButtons.Add(button);
            _dTrackPaints.Add(paint);
        }

        // 右侧：首页六车编组（由 Gallery 从完整车辆目录中挑选，始终保持六辆不重复）。
        VehicleDef[] vehicleDeck = HomeGarageDeck();
        _dGarageGlass = AddLobbyGlass(_lobbyUi, "GarageGlass", new Vector2(1216f, 88f), new Vector2(360f, 784f), 12f,
            new Color("#08162aa6"), 0.32f);
        LobbyRule(_dGarageGlass, new(16, 12), new(4, 16)).Color = LobbyPalette.Cyan;
        LobbyText(_dGarageGlass, "我的车库", new Vector2(27f, 7f), new Vector2(90f, 25f),
            LobbyFonts.CjkHeavy, 15, LobbyPalette.Text);
        _dGarageCount = LobbyText(_dGarageGlass, $"LINEUP  /  {Mathf.Min(vehicleDeck.Length, GallerySlotCount):00}", new Vector2(176f, 14f), new Vector2(168f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim, HorizontalAlignment.Right);

        for (int i = 0; i < Mathf.Min(vehicleDeck.Length, GallerySlotCount); i++)
        {
            int index = i;
            var button = new Button
            {
                Name = $"DesignVehicleRow{index + 1}",
                Position = new Vector2(12f, 38f + i * 37f),
                Size = new Vector2(336f, 34f),
                Text = "",
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            };
            button.Pressed += () => SelectVehicle(index);
            _dGarageGlass.AddChild(button);
            var paint = new LobbyVehicleRowPaint
            {
                TextureFilter = Control.TextureFilterEnum.LinearWithMipmaps,
                Position = Vector2.Zero,
                Size = new Vector2(336f, 34f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            button.AddChild(paint);
            BindWheel(button, step => SelectVehicle(Array.IndexOf(HomeGarageDeck(), _selectedVehicle) + step));
            _dVehicleButtons.Add(button);
            _dVehiclePaints.Add(paint);
        }

        LobbyRule(_dGarageGlass, new Vector2(16f, 264f), new Vector2(328f, 1f), 0.085f);
        _dVehicleName = LobbyText(_dGarageGlass, "", new Vector2(16f, 266f), new Vector2(328f, 33f),
            LobbyFonts.TitleMixed, 21, LobbyPalette.Text);
        _dVehicleMeta = LobbyText(_dGarageGlass, "", new Vector2(16f, 299f), new Vector2(328f, 16f),
            LobbyFonts.CjkMedium, 10, LobbyPalette.Cyan);
        _dVehicleTagline = LobbyText(_dGarageGlass, "", new Vector2(16f, 315f), new Vector2(328f, 16f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.Muted);

        _dStats = new LobbyStatBars
        {
            Position = new Vector2(16f, 338f),
            Size = new Vector2(328f, 108f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dGarageGlass.AddChild(_dStats);
        LobbyRule(_dGarageGlass, new Vector2(16f, 455f), new Vector2(328f, 1f), 0.085f);

        LobbyText(_dGarageGlass, "车辆规格  /  SPECIFICATIONS", new Vector2(16f, 461f), new Vector2(328f, 16f),
            LobbyFonts.Caps, 10, LobbyPalette.MutedDim);
        _dSpecs = new LobbySpecList
        {
            Position = new Vector2(16f, 478f),
            Size = new Vector2(328f, 80f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dGarageGlass.AddChild(_dSpecs);
        LobbyRule(_dGarageGlass, new Vector2(16f, 568f), new Vector2(328f, 1f), 0.085f);
        _dSource = LobbyText(_dGarageGlass, "", new Vector2(16f, 575f), new Vector2(328f, 60f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.A(LobbyPalette.Muted, 0.90f), HorizontalAlignment.Left,
            TextServer.AutowrapMode.WordSmart, 1);

        _dStartBtn = new Button
        {
            Name = "StartRaceButton",
            Position = new Vector2(12f, 646f),
            Size = new Vector2(336f, 54f),
            Text = "",
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        var emptyStyle = new StyleBoxEmpty();
        _dStartBtn.AddThemeStyleboxOverride("normal", emptyStyle);
        _dStartBtn.AddThemeStyleboxOverride("hover", emptyStyle);
        _dStartBtn.AddThemeStyleboxOverride("pressed", emptyStyle);
        _dStartBtn.AddThemeStyleboxOverride("focus", emptyStyle);
        _dCta = LobbyCtaFill.Create(new Vector2(336f, 54f));
        _dStartBtn.AddChild(_dCta);
        _dStartBtn.MouseEntered += () => _dCta.SetHover(true);
        _dStartBtn.MouseExited += () => { _dCta.SetHover(false); _dCta.SetPressed(false); };
        _dStartBtn.ButtonDown += () => _dCta.SetPressed(true);
        _dStartBtn.ButtonUp += () => _dCta.SetPressed(false);
        _dStartBtn.Pressed += BeginFadeToRace;
        _dGarageGlass.AddChild(_dStartBtn);

        string hint1 = LobbyDraw.Fit(LobbyFonts.CjkRegular,
            "Esc 模式选择 · ↑/↓ 选车 · G 图鉴 · Enter 发车", 10, 328f);
        string hint2 = LobbyDraw.Fit(LobbyFonts.CjkRegular,
            "W/S 油门 · A/D 转向 · Space 手刹 · Shift 氮气", 10, 328f);
        LobbyText(_dGarageGlass, hint1, new Vector2(16f, 714f), new Vector2(328f, 15f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.MutedDim, HorizontalAlignment.Center);
        LobbyText(_dGarageGlass, hint2, new Vector2(16f, 732f), new Vector2(328f, 15f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.MutedDim, HorizontalAlignment.Center);
    }

    private void BuildLobbyStage()
    {
        if (_lobbyRoot != null) FreeLobbyStage();
        _lobbyRoot = new Node3D { Name = "LobbyStageDesign" };
        AddChild(_lobbyRoot);

        _lobbySky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color("#040810"),
            SkyHorizonColor = new Color("#152238"),
            GroundBottomColor = new Color("#04070C"),
            GroundHorizonColor = new Color("#0B1424"),
            SunAngleMax = 9f,
            SunCurve = 0.12f,
        };
        _lobbyEnvironment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _lobbySky },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("#7E93B4"),
            AmbientLightEnergy = 0.40f,
            AmbientLightSkyContribution = 0.28f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.02f,
            TonemapAgxWhite = 4.4f,
            TonemapAgxContrast = 1.20f,
            AdjustmentEnabled = true,
            AdjustmentBrightness = 1.03f,
            AdjustmentContrast = 1.08f,
            AdjustmentSaturation = 1.04f,
            GlowEnabled = true,
            GlowIntensity = 0.28f,
            GlowNormalized = true,
            GlowBloom = 0.10f,
            GlowStrength = 0.86f,
            GlowHdrThreshold = 1.16f,
            GlowHdrScale = 0.34f,
            SsaoEnabled = true,
            SsaoIntensity = 2.05f,
            SsaoRadius = 1.35f,
            SsaoPower = 1.45f,
            SsrEnabled = true,
            SsrMaxSteps = 112,
            SsrFadeIn = 0.08f,
            SsrFadeOut = 5.0f,
            SsrDepthTolerance = 0.16f,
            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.0028f,
            VolumetricFogAlbedo = new Color(0.84f, 0.91f, 1.0f),
            VolumetricFogEmission = new Color("#0B1528"),
            VolumetricFogEmissionEnergy = 0.026f,
            VolumetricFogAnisotropy = 0.46f,
            VolumetricFogLength = 42f,
            VolumetricFogDetailSpread = 1.25f,
            VolumetricFogAmbientInject = 0.20f,
            VolumetricFogSkyAffect = 0.0f,
            VolumetricFogTemporalReprojectionEnabled = true,
            VolumetricFogTemporalReprojectionAmount = 0.74f,
        };
        RenderQuality.ApplyEnvironment(_lobbyEnvironment);
        _lobbyEnv = new WorldEnvironment { Name = "LobbyStudioEnvironment", Environment = _lobbyEnvironment };
        _lobbyRoot.AddChild(_lobbyEnv);

        _lobbyKey = new DirectionalLight3D
        {
            Name = "StudioKey",
            RotationDegrees = new Vector3(-34f, -34f, 0f),
            LightColor = new Color("#FFF4E6"),
            LightEnergy = 1.62f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = RenderQuality.LobbyShadowDistance,
            LightVolumetricFogEnergy = 0.22f,
        };
        _lobbyRoot.AddChild(_lobbyKey);

        // 中性冷白补光 + 极光青轮廓光：不引入旧版粉紫霓虹。
        _lobbyCyan = new OmniLight3D
        {
            Name = "CyanRim",
            Position = new Vector3(3.85f, 2.55f, -2.75f),
            LightColor = LobbyPalette.Cyan,
            LightEnergy = 3.4f,
            LightSpecular = 0.04f,
            OmniRange = 9.5f,
            ShadowEnabled = false,
            LightVolumetricFogEnergy = 0.0f,
        };
        _lobbyRoot.AddChild(_lobbyCyan);
        _lobbyPink = new OmniLight3D
        {
            Name = "NeutralFill",
            Position = new Vector3(-3.6f, 2.55f, 3.8f),
            LightColor = new Color("#E3EDFF"),
            LightEnergy = 2.15f,
            LightSpecular = 0.04f,
            OmniRange = 13f,
            ShadowEnabled = false,
            LightVolumetricFogEnergy = 0.0f,
        };
        _lobbyRoot.AddChild(_lobbyPink);

        var topKey = new SpotLight3D
        {
            Name = "OverheadSoftKey",
            Position = new Vector3(0.9f, 4.85f, 1.65f),
            LightColor = new Color("#F4F7FF"),
            LightEnergy = 6.2f,
            LightSpecular = 0.55f,
            SpotRange = 15f,
            SpotAngle = 38f,
            SpotAngleAttenuation = 1.15f,
            SpotAttenuation = 0.95f,
            ShadowEnabled = false,
            LightVolumetricFogEnergy = 0.0f,
        };
        _lobbyRoot.AddChild(topKey);
        topKey.LookAt(new Vector3(-0.1f, 0.55f, 0.0f), Vector3.Up);

        // 正面柔光只提亮车头与车漆色相，不冲淡深色摄影棚背景。
        var frontFill = new SpotLight3D
        {
            Name = "ShowroomFrontFill",
            Position = new Vector3(0.45f, 2.35f, 6.2f),
            LightColor = new Color("#FFF8EE"),
            LightEnergy = 2.6f,
            LightSpecular = 0.68f,
            SpotRange = 13f,
            SpotAngle = 31f,
            SpotAngleAttenuation = 1.10f,
            SpotAttenuation = 1.06f,
            ShadowEnabled = false,
            LightVolumetricFogEnergy = 0.0f,
        };
        _lobbyRoot.AddChild(frontFill);
        frontFill.LookAt(new Vector3(0f, 0.72f, 0f), Vector3.Up);

        // 深色环氧地坪：高反射 + 清漆层，让车体与灯带形成真实倒影。
        var floorMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("#070C15"),
            Metallic = 0.80f,
            Roughness = 0.125f,
            ClearcoatEnabled = true,
            Clearcoat = 0.62f,
            ClearcoatRoughness = 0.10f,
        };
        _lobbyRoot.AddChild(new MeshInstance3D
        {
            Name = "EpoxyFloor",
            Mesh = new PlaneMesh { Size = new Vector2(96f, 96f) },
            MaterialOverride = floorMat,
            Position = new Vector3(0f, -0.015f, 0f),
        });

        var stageMetal = new StandardMaterial3D
        {
            AlbedoColor = new Color("#0C131F"),
            Metallic = 0.82f,
            Roughness = 0.24f,
        };
        var platformMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("#121B2B"),
            Metallic = 0.86f,
            Roughness = 0.17f,
            ClearcoatEnabled = true,
            Clearcoat = 0.34f,
            ClearcoatRoughness = 0.16f,
        };
        _lobbyRoot.AddChild(new MeshInstance3D
        {
            Name = "PlatformPlinth",
            Mesh = new CylinderMesh { TopRadius = 4.68f, BottomRadius = 4.80f, Height = 0.065f, RadialSegments = 128, Rings = 4 },
            MaterialOverride = stageMetal,
            Position = new Vector3(0f, 0.0325f, 0f),
        });
        _lobbyRoot.AddChild(new MeshInstance3D
        {
            Name = "TurntablePlatform",
            Mesh = new CylinderMesh { TopRadius = 4.20f, BottomRadius = 4.34f, Height = 0.16f, RadialSegments = 128, Rings = 8 },
            MaterialOverride = platformMat,
            Position = new Vector3(0f, 0.14f, 0f),
        });
        var platformInlay = new MeshInstance3D
        {
            Name = "PlatformInlay",
            Mesh = new TorusMesh { InnerRadius = 3.94f, OuterRadius = 4.00f, Rings = 128, RingSegments = 8 },
            MaterialOverride = stageMetal,
            Position = new Vector3(0f, 0.222f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _lobbyRoot.AddChild(platformInlay);

        // 环形 LED 仅作低亮度地平线引导，亮度明显低于车身高光。
        _lobbyGlowA = MeshBatch.EmissiveMaterial(LobbyPalette.Cyan, 0.42f, 0.34f);
        _lobbyGlowB = MeshBatch.EmissiveMaterial(new Color("#7FD8E8"), 0.10f, 0.40f);
        _lobbyRoot.AddChild(new MeshInstance3D
        {
            Name = "PlatformLedRing",
            Mesh = new TorusMesh { InnerRadius = 4.255f, OuterRadius = 4.375f, Rings = 144, RingSegments = 12 },
            MaterialOverride = _lobbyGlowA,
            Position = new Vector3(0f, 0.186f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _lobbyRoot.AddChild(new MeshInstance3D
        {
            Name = "FloorGuideRing",
            Mesh = new TorusMesh { InnerRadius = 6.72f, OuterRadius = 6.78f, Rings = 160, RingSegments = 8 },
            MaterialOverride = _lobbyGlowB,
            Position = new Vector3(0f, 0.014f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // 摄影棚建筑壳：暗色金属墙、顶梁与立柱，避免纯黑虚空。
        var wallMat = new StandardMaterial3D { AlbedoColor = new Color("#0B111C"), Metallic = 0.30f, Roughness = 0.56f };
        var trimMat = new StandardMaterial3D { AlbedoColor = new Color("#151F30"), Metallic = 0.72f, Roughness = 0.27f };
        var walls = new MeshBatch();
        walls.Box(new Vector3(0f, 3.25f, -5.72f), new Vector3(24f, 7.5f, 0.36f), Colors.White);
        walls.Box(new Vector3(-9.2f, 3.25f, -0.5f), new Vector3(0.36f, 7.5f, 13f), Colors.White);
        walls.Box(new Vector3(9.2f, 3.25f, -1.4f), new Vector3(0.36f, 7.5f, 13f), Colors.White);
        walls.Commit(_lobbyRoot, "StudioWalls", wallMat, false);

        var trims = new MeshBatch();
        trims.Box(new Vector3(0f, 5.92f, -1.0f), new Vector3(18.2f, 0.20f, 0.30f), Colors.White);
        trims.Box(new Vector3(0f, 5.92f, -2.6f), new Vector3(18.2f, 0.20f, 0.30f), Colors.White);
        trims.Box(new Vector3(0f, 5.92f, -4.2f), new Vector3(18.2f, 0.20f, 0.30f), Colors.White);
        trims.Box(new Vector3(-5.58f, 2.68f, -4.86f), new Vector3(0.32f, 5.36f, 0.52f), Colors.White);
        trims.Box(new Vector3(5.58f, 2.68f, -4.86f), new Vector3(0.32f, 5.36f, 0.52f), Colors.White);
        trims.Box(new Vector3(0f, 5.25f, -4.86f), new Vector3(11.48f, 0.30f, 0.52f), Colors.White);
        trims.Box(new Vector3(0f, 0.12f, -4.86f), new Vector3(11.48f, 0.24f, 0.52f), Colors.White);
        trims.Commit(_lobbyRoot, "StudioFrame", trimMat);

        // 巨幅赛道主题屏：动态光效由 shader 驱动，文字随选择即时更新。
        _dScreenMat = new ShaderMaterial
        {
            Shader = new Shader { Code = ScreenShaderCode },
            ResourceName = "StudioCircuitScreen",
        };
        UpdateLobbyStageScreen(_selectedTrack);
        var screen = new MeshInstance3D
        {
            Name = "CircuitScreen",
            Mesh = new QuadMesh { Size = new Vector2(10.55f, 4.22f) },
            MaterialOverride = _dScreenMat,
            Position = new Vector3(0f, 2.86f, -4.52f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _lobbyRoot.AddChild(screen);
        var screenBack = new MeshInstance3D
        {
            Name = "CircuitScreenBacking",
            Mesh = new BoxMesh { Size = new Vector3(10.82f, 4.48f, 0.14f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("#0A1220"), Metallic = 0.58f, Roughness = 0.34f },
            Position = new Vector3(0f, 2.86f, -4.62f),
        };
        _lobbyRoot.AddChild(screenBack);

        // 中央光幕只保留动态光影，不再叠加低分辨率 3D 文字，彻底消除发虚与重影。
        _dScreenTitle = null;
        _dScreenEn = null;
        _dScreenTagline = null;
        _dScreenMeta = null;

        // 顶部条形柔光灯箱：可见光源 + 体积光，不额外引入杂色。
        var softboxMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("#D8E4F7"),
            Roughness = 0.42f,
            EmissionEnabled = true,
            Emission = new Color("#EEF5FF"),
            EmissionEnergyMultiplier = 1.62f,
        };
        var lightBars = new MeshBatch();
        lightBars.Box(new Vector3(0f, 4.78f, -1.28f), new Vector3(6.0f, 0.09f, 0.34f), Colors.White);
        lightBars.Box(new Vector3(0f, 4.84f, -2.72f), new Vector3(6.7f, 0.09f, 0.38f), Colors.White);
        lightBars.Box(new Vector3(0f, 4.90f, -4.06f), new Vector3(5.6f, 0.09f, 0.34f), Colors.White);
        lightBars.Commit(_lobbyRoot, "OverheadSoftboxes", softboxMat, false);

        var barHousings = new MeshBatch();
        barHousings.Box(new Vector3(0f, 4.86f, -1.28f), new Vector3(6.28f, 0.10f, 0.50f), Colors.White);
        barHousings.Box(new Vector3(0f, 4.92f, -2.72f), new Vector3(7.0f, 0.10f, 0.54f), Colors.White);
        barHousings.Box(new Vector3(0f, 4.98f, -4.06f), new Vector3(5.88f, 0.10f, 0.50f), Colors.White);
        barHousings.Commit(_lobbyRoot, "SoftboxHousings", trimMat, false);

        for (int i = 0; i < 3; i++)
        {
            float z = i == 0 ? -1.28f : i == 1 ? -2.72f : -4.06f;
            float width = i == 0 ? 6.0f : i == 1 ? 6.7f : 5.6f;
            var spot = new SpotLight3D
            {
                Name = $"SoftboxBeam{i + 1}",
                Position = new Vector3(0f, 4.62f, z),
                RotationDegrees = new Vector3(-90f, 0f, 0f),
                LightColor = new Color("#E8F1FF"),
                LightEnergy = i == 1 ? 6.0f : 4.7f,
                LightSpecular = 1.0f,
                SpotRange = 15f,
                SpotAngle = 43f,
                SpotAngleAttenuation = 1.15f,
                SpotAttenuation = 1.05f,
                ShadowEnabled = false,
                LightVolumetricFogEnergy = i == 1 ? 1.9f : 1.45f,
            };
            _lobbyRoot.AddChild(spot);
            _ = width;
        }

        // 展车转台。
        _turntable = new Node3D
        {
            Name = "VehicleTurntable",
            Position = new Vector3(0f, 0.225f, 0f),
            Rotation = new Vector3(0f, -0.52f, 0f),
        };
        _lobbyRoot.AddChild(_turntable);
        _lobbyVehicle = new VehicleVisual { Name = "ShowcaseVehicle" };
        _turntable.AddChild(_lobbyVehicle);
        _lobbyVehicle.Build(_selectedVehicle);
        _lobbyVehicle.Scale = Vector3.One * 0.88f;

        _camera.Position = new Vector3(0.73f, 2.30f, 7.55f);
        _camera.Fov = 39f;
        _camera.LookAt(new Vector3(0f, 1.06f, 0f), Vector3.Up);
    }

    private void UpdateLobbyUi()
    {
        if (_dTrackName == null || _dTrackMode == null || _dPbRecord == null || _dTrackEn == null ||
            _dTrackDesc == null || _dTrackLength == null || _dRouteMeta == null) return;
        TrackDef td = _selectedTrack;
        int trackIndex = Array.FindIndex(GameData.Tracks, track => track.Id == td.Id);
        _classicStrip.Visible = !td.IsWorld;
        _worldStrip.Visible = !_classicStrip.Visible;
        UpdateWorldWeather();
        string source = td.Layout switch
        {
            "hongkong" => "香港路网",
            "geneva" => "日内瓦路网",
            _ => GameData.ThemeLabel(td.Theme),
        };
        _dTrackMode.AddThemeColorOverride("font_color",TrackArtwork.Accent(td.Id));
        _dTrackMode.Text = td.Id == "workshop"
            ? $"创意工坊  ·  {source}  ·  种子 {td.Seed % 100000:0000}"
            : $"{td.ModeLabel}  ·  {td.Region}  ·  #{trackIndex + 1:00}";
        _swissFlag.Visible = td.Layout is "geneva" or "zurich" or "lausanne";
        int nameSize = td.IsWorld ? 29 : 25;
        float availableWidth = _swissFlag.Visible ? 292f : 334f;
        while (nameSize > 19 && LobbyDraw.Measure(LobbyFonts.CjkHeavy, td.Name, nameSize) > availableWidth) nameSize--;
        _dTrackName.AddThemeFontSizeOverride("font_size", nameSize);
        _dTrackName.Text = LobbyDraw.Fit(LobbyFonts.CjkHeavy, td.Name, nameSize, availableWidth);
        _dTrackEn.Text = LobbyDraw.Fit(LobbyFonts.Caps, td.En.ToUpperInvariant(), 10, 334f);
        _dTrackDesc.AddThemeFontSizeOverride("font_size", td.IsWorld ? 12 : 13);
        _dTrackDesc.Text = td.Id == "workshop" && td.IsWorld
            ? td.Description.Replace("。", "。\n").TrimEnd()
            : LobbyTrackDescription(td);
        _dTrackLength.Text = td.Available ? td.LengthText.ToUpperInvariant() : "待接入";
        _dDifficultyDots?.SetValue(td.Difficulty, 6f, 3.6f);
        if (_dDifficultyText != null) _dDifficultyText.Text = $"{Mathf.Clamp(td.Difficulty, 0, 5)} / 5";
        _dTags?.SetTags(td.Tags);
        if (td.Available) _dRoute?.SetRoute(td);
        else _dRoute?.ClearRoute();
        _dRouteMeta.Text = td.Id == "workshop"
            ? $"SEED {td.Seed % 100000:0000}  ·  R 重掷"
            : (!td.Available ? "COMING SOON" : td.IsEndless ? "DYNAMIC ROUTE" : "LIVE ROUTE");

        TrackRecord? activeRec = PlayerProfile.GetRecord(td);
        bool hasActive = activeRec != null && activeRec.CompletedRuns > 0;
        _dPbRecord.Text = LobbyDraw.Fit(LobbyFonts.CjkMedium, LobbyRecordLine(td), 13, 726f);
        _dPbRecord.AddThemeColorOverride("font_color", hasActive ? LobbyPalette.Text : LobbyPalette.Muted);
        if (_dPbSummary != null)
            _dPbSummary.Text = $"自动存档  ·  已完成 {PlayerProfile.CompletedTrackCount}/{GameData.Tracks.Length} 项个人记录";

        for (int i = 0; i < _dTrackPaints.Count && i < GameData.Tracks.Length; i++)
        {
            TrackDef def = GameData.Tracks[i];
            bool selected = def.Id == td.Id;
            var button = _dTrackButtons[i];
            button.Visible = _classicStrip.Visible && i < ClassicCount;
            float baseX = button.Position.X;
            button.Position = new Vector2(baseX, 686f - (selected ? 4f : 0f));
            button.Scale = selected ? new Vector2(1.02f, 1.028f) : Vector2.One;
            button.Modulate = selected ? Colors.White : new Color(1f, 1f, 1f, 0.90f);
            ApplyDesignTrackButtonStyle(button, selected, TrackArtwork.Accent(def.Id));
            (string best, string caption) = LobbyCardRecord(def);
            _dTrackPaints[i].SetTrack(i, def, selected, best, caption);
        }

        VehicleDef vd = _selectedVehicle;
        if (_dVehicleName != null)
        {
            int titleSize = 25;
            while (titleSize > 16 && LobbyDraw.Measure(LobbyFonts.TitleMixed, vd.Name, titleSize) > 326f) titleSize--;
            _dVehicleName.AddThemeFontSizeOverride("font_size", titleSize);
            _dVehicleName.Text = vd.Name;
        }
        if (_dVehicleMeta != null)
            _dVehicleMeta.Text = LobbyDraw.Fit(LobbyFonts.CjkMedium, $"{vd.ClassName}  ·  {vd.Drive}", 10, 328f);
        if (_dVehicleTagline != null)
            _dVehicleTagline.Text = LobbyDraw.Fit(LobbyFonts.CjkRegular, vd.Tagline, 10, 328f);
        if (_dSource != null) _dSource.Text = SourceSummary(vd);
        _dStats?.SetVehicle(vd, LobbyPalette.Cyan, LobbyPalette.Cyan);
        _dSpecs?.SetVehicle(vd);

        VehicleDef[] vehicleDeck = HomeGarageDeck();
        if (_galleryEntryButton != null)
            _galleryEntryButton.Text = $"Gallery 图鉴  ·  {GameData.AllVehicles.Length:00}";
        if (_dGarageCount != null) _dGarageCount.Text = $"LINEUP  /  {Mathf.Min(vehicleDeck.Length, GallerySlotCount):00}";
        for (int i = 0; i < _dVehiclePaints.Count && i < vehicleDeck.Length; i++)
        {
            VehicleDef def = vehicleDeck[i];
            bool selected = def.Id == vd.Id;
            ApplyDesignVehicleButtonStyle(_dVehicleButtons[i], selected);
            _dVehiclePaints[i].SetVehicle(i, def, selected, LoadGalleryThumb(def));
        }

        ApplyLobbyTheme();
        if (_settingsOpen) RefreshSettingsUi();
    }

    private void RebuildLobbyUi()
    {
        if (_lobbyUi == null) return;
        foreach (Node child in _lobbyUi.GetChildren())
        {
            _lobbyUi.RemoveChild(child);
            child.QueueFree();
        }
        _dVehicleButtons.Clear();
        _dVehiclePaints.Clear();
        _dTrackButtons.Clear();
        _dTrackPaints.Clear();
        BuildLobbyUi();

        UpdateLobbyUi();
    }

    private void ApplyLobbyTheme()
    {
        // 首页始终遵守三色视觉体系，不随赛道主题切换强调色；
        // 旧的赛道主题染色仅保留在 Legacy 实现中，供历史对照。
    }
}
