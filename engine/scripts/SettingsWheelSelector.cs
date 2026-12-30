using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>设置中心统一配色：延续大厅的深空墨蓝 + 极光青，金色仅用于隐藏车辆。</summary>
public static class SettingsPalette
{
    public static readonly Color Panel = new("#08111F");
    public static readonly Color PanelEdge = new("#7FB7F4");
    public static readonly Color Card = new("#0B1729");
    public static readonly Color CardBorder = new("#8DB8ED");
    public static readonly Color Track = new("#15273E");
    public static readonly Color Cyan = new("#2EE6D6");
    public static readonly Color CyanBright = new("#8AF7EF");
    public static readonly Color Blue = new("#63B6FF");
    public static readonly Color Gold = new("#FFD166");
    public static readonly Color Text = new("#EEF5FF");
    public static readonly Color Muted = new("#ADC2DB");
    public static readonly Color Dim = new("#8EA6C2");
    public static readonly Color Line = new Color(0.74f, 0.86f, 1f, 0.10f);
    public static readonly Color Off = new("#263B56");

    public static Color A(Color color, float alpha) => new(color.R, color.G, color.B, alpha);
    public static Color Mix(Color a, Color b, float t) => a.Lerp(b, Mathf.Clamp(t, 0f, 1f));
}

/// <summary>
/// 自绘滚轮选择器：支持鼠标滚轮、左右箭头、点击相邻项与上下拖拽，
/// 当前项居中高亮、相邻项淡显；歌曲 / 天气 / AI 策略均复用同一套手感。
/// </summary>
public sealed partial class SettingsWheelSelector : Control
{
    private string[] _items = Array.Empty<string>();
    private int _selectedIndex;
    private string _caption = "";
    private float _flash;
    private bool _hover;
    private bool _dragActive;
    private float _dragStartY;
    private bool _dragMoved;
    private int _hotArrow;

    private readonly StyleBoxFlat _containerStyle = new()
    {
        BgColor = new Color(0.030f, 0.066f, 0.118f, 0.94f),
        BorderColor = new Color(0.62f, 0.78f, 1f, 0.15f),
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
        ShadowColor = new Color(0, 0, 0, 0.24f),
        ShadowSize = 8,
        ShadowOffset = new Vector2(0, 3),
    };

    private readonly StyleBoxFlat _highlightStyle = new()
    {
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 9, CornerRadiusTopRight = 9, CornerRadiusBottomLeft = 9, CornerRadiusBottomRight = 9,
    };

    private readonly StyleBoxFlat _arrowStyle = new()
    {
        CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
    };

    public event Action<int>? SelectionChanged;
    public int Count => _items.Length;
    public int SelectedIndex => _items.Length == 0 ? 0 : ((_selectedIndex % _items.Length) + _items.Length) % _items.Length;
    public string Caption => _caption;

    public SettingsWheelSelector()
    {
        FocusMode = FocusModeEnum.None;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
    }

    public override void _Ready()
    {
        MouseEntered += OnMouseEnter;
        MouseExited += OnMouseExit;
        SetProcess(false);
    }

    public void SetCaption(string caption)
    {
        _caption = caption ?? "";
        QueueRedraw();
    }

    public void SetItems(string[]? items, int selectedIndex)
    {
        _items = items ?? Array.Empty<string>();
        if (_items.Length == 0)
        {
            _selectedIndex = 0;
        }
        else
        {
            int next = ((selectedIndex % _items.Length) + _items.Length) % _items.Length;
            if (next != SelectedIndex)
            {
                _flash = 0.55f;
                SetProcess(true);
            }
            _selectedIndex = next;
        }
        QueueRedraw();
    }

    public void SetSelectedWithoutNotify(int index)
    {
        if (_items.Length == 0) return;
        _selectedIndex = ((index % _items.Length) + _items.Length) % _items.Length;
        QueueRedraw();
    }

    private void Step(int delta)
    {
        if (_items.Length <= 1) return;
        int next = ((SelectedIndex + delta) % _items.Length + _items.Length) % _items.Length;
        _selectedIndex = next;
        _flash = 1f;
        SetProcess(true);
        QueueRedraw();
        SelectionChanged?.Invoke(next);
    }

    private float CaptionHeight => string.IsNullOrEmpty(_caption) ? 0f : 17f;

    private bool ShowNeighbors => Size.Y - CaptionHeight >= 88f;
    private float CenterY => CaptionHeight + (Size.Y - CaptionHeight) * 0.5f;

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion)
        {
            if (_dragActive)
            {
                if ((motion.ButtonMask & MouseButtonMask.Left) == 0)
                {
                    _dragActive = false;
                    MouseDefaultCursorShape = CursorShape.PointingHand;
                }
                else
                {
                    float dragDy = motion.Position.Y - _dragStartY;
                    const float stepThreshold = 20f;
                    if (dragDy <= -stepThreshold)
                    {
                        _dragStartY = motion.Position.Y;
                        _dragMoved = true;
                        Step(1);
                    }
                    else if (dragDy >= stepThreshold)
                    {
                        _dragStartY = motion.Position.Y;
                        _dragMoved = true;
                        Step(-1);
                    }
                    AcceptEvent();
                    return;
                }
            }
            int hot = 0;
            if (_items.Length > 1 && Mathf.Abs(motion.Position.Y - CenterY) <= 18f)
            {
                if (motion.Position.X <= 40f) hot = -1;
                else if (motion.Position.X >= Size.X - 40f) hot = 1;
            }
            if (hot != _hotArrow)
            {
                _hotArrow = hot;
                QueueRedraw();
            }
            return;
        }

        if (@event is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
        {
            Step(-1);
            AcceptEvent();
            return;
        }
        if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
        {
            Step(1);
            AcceptEvent();
            return;
        }
        if (mb.ButtonIndex != MouseButton.Left) return;

        if (mb.Pressed)
        {
            if (_items.Length <= 1) return;
            if (mb.Position.X <= 40f && Mathf.Abs(mb.Position.Y - CenterY) <= 22f)
            {
                Step(-1);
                AcceptEvent();
            }
            else if (mb.Position.X >= Size.X - 40f && Mathf.Abs(mb.Position.Y - CenterY) <= 22f)
            {
                Step(1);
                AcceptEvent();
            }
            else if (ShowNeighbors && mb.Position.Y < CenterY - 15f)
            {
                Step(-1);
                AcceptEvent();
            }
            else if (ShowNeighbors && mb.Position.Y > CenterY + 15f)
            {
                Step(1);
                AcceptEvent();
            }
            else
            {
                _dragActive = true;
                _dragMoved = false;
                _dragStartY = mb.Position.Y;
                MouseDefaultCursorShape = CursorShape.Vsize;
                AcceptEvent();
            }
        }
        else if (_dragActive)
        {
            _dragActive = false;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            float dy = mb.Position.Y - _dragStartY;
            if (!_dragMoved)
            {
                if (dy <= -14f) Step(1);
                else if (dy >= 14f) Step(-1);
            }
            _dragMoved = false;
            AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        _flash = Mathf.Max(0f, _flash - (float)delta * 3.1f);
        QueueRedraw();
        if (_flash <= 0.001f)
        {
            _flash = 0f;
            SetProcess(false);
        }
    }

    private void OnMouseEnter()
    {
        _hover = true;
        QueueRedraw();
    }

    private void OnMouseExit()
    {
        _hover = false;
        _hotArrow = 0;
        if (_dragActive && !Input.IsMouseButtonPressed(MouseButton.Left))
        {
            _dragActive = false;
            _dragMoved = false;
            MouseDefaultCursorShape = CursorShape.PointingHand;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 40f || h < 32f) return;

        Color accent = SettingsPalette.Cyan;
        float flash = _flash * _flash;
        _containerStyle.BgColor = _hover
            ? new Color(0.038f, 0.082f, 0.142f, 0.97f)
            : new Color(0.029f, 0.063f, 0.113f, 0.94f);
        _containerStyle.BorderColor = new Color(accent.R, accent.G, accent.B, 0.17f + flash * 0.26f);
        DrawStyleBox(_containerStyle, new Rect2(0f, 0f, w, h));

        float ch = CaptionHeight;
        if (ch > 0f)
        {
            LobbyDraw.Text(this, LobbyFonts.Caps, _caption, 14f, 4f, 9, SettingsPalette.Muted,
                w - 70f);
        }
        if (_items.Length > 1 && (ch > 0f || ShowNeighbors))
        {
            string count = $"{SelectedIndex + 1:00}/{_items.Length:00}";
            LobbyDraw.Text(this, LobbyFonts.NumericCaps, count, w - 56f, ch > 0f ? 4f : 5f, 9,
                SettingsPalette.Dim, 42f, HorizontalAlignment.Right);
        }

        if (_items.Length == 0)
        {
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkRegular, "暂无选项", 40f, CenterY, 12,
                SettingsPalette.Dim, w - 80f, HorizontalAlignment.Center);
            return;
        }

        float cy = CenterY;
        int sel = SelectedIndex;
        int n = _items.Length;
        int prev = n > 1 ? ((sel - 1) % n + n) % n : sel;
        int next = n > 1 ? (sel + 1) % n : sel;
        float offset = 27f;

        // 相邻项保持低对比，当前项拥有独立高亮槽，滚轮切换时焦点清楚。
        if (n > 1 && ShowNeighbors)
        {
            string above = LobbyDraw.Fit(LobbyFonts.CjkMedium, _items[prev], 10, w - 104f);
            string below = LobbyDraw.Fit(LobbyFonts.CjkMedium, _items[next], 10, w - 104f);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, above, 52f, cy - offset, 10,
                new Color(SettingsPalette.Muted.R, SettingsPalette.Muted.G, SettingsPalette.Muted.B, 0.44f),
                w - 104f, HorizontalAlignment.Center);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, below, 52f, cy + offset, 10,
                new Color(SettingsPalette.Muted.R, SettingsPalette.Muted.G, SettingsPalette.Muted.B, 0.44f),
                w - 104f, HorizontalAlignment.Center);
        }

        float slotX = 40f;
        float slotW = w - 80f;
        float slotH = 32f;
        var slot = new Rect2(slotX, cy - slotH * 0.5f, slotW, slotH);
        _highlightStyle.BgColor = new Color(accent.R, accent.G, accent.B, 0.09f + flash * 0.18f);
        _highlightStyle.BorderColor = new Color(accent.R, accent.G, accent.B, 0.30f + flash * 0.45f);
        DrawStyleBox(_highlightStyle, slot);
        DrawRect(new Rect2(slot.Position.X + 5f, cy - 10f, 2.5f, 20f), SettingsPalette.A(accent, 0.88f));

        var centerFont = Size.X < 320f ? LobbyFonts.CjkHeavy : LobbyFonts.TitleMixed;
        int centerSize = Size.X < 320f ? 13 : 16;
        string current = LobbyDraw.Fit(centerFont, _items[sel], centerSize, slotW - 28f);
        LobbyDraw.TextCenteredV(this, centerFont, current, slotX + 14f, cy, centerSize, SettingsPalette.Text,
            slotW - 28f, HorizontalAlignment.Center);

        if (n > 1)
        {
            DrawArrow(new Vector2(22f, cy), -1f, _hotArrow == -1, accent);
            DrawArrow(new Vector2(w - 22f, cy), 1f, _hotArrow == 1, accent);

            // 底部位置刻度：让滚轮位置与曲目 / 选项数量一目了然。
            if (n <= 8 && h >= 76f)
            {
                float gap = n > 5 ? 7f : 9f;
                float total = (n - 1) * gap;
                float x0 = w * 0.5f - total * 0.5f;
                float dy = h - 5f;
                for (int i = 0; i < n; i++)
                {
                    float px = x0 + i * gap;
                    float pw = i == sel ? 8f : 3f;
                    Color dotColor = i == sel ? SettingsPalette.A(accent, 0.92f) : SettingsPalette.A(SettingsPalette.Dim, 0.52f);
                    DrawLine(new Vector2(px - pw * 0.5f, dy), new Vector2(px + pw * 0.5f, dy), dotColor, 2f, true);
                }
            }
        }
    }

    private void DrawArrow(Vector2 center, float dir, bool hot, Color accent)
    {
        _arrowStyle.BgColor = hot
            ? new Color(accent.R, accent.G, accent.B, 0.18f)
            : new Color(0.08f, 0.14f, 0.23f, 0.86f);
        _arrowStyle.BorderColor = hot
            ? new Color(accent.R, accent.G, accent.B, 0.68f)
            : new Color(0.74f, 0.86f, 1f, 0.18f);
        DrawStyleBox(_arrowStyle, new Rect2(center.X - 12f, center.Y - 12f, 24f, 24f));
        Color icon = hot ? SettingsPalette.CyanBright : SettingsPalette.Muted;
        float tipX = center.X + dir * 3f;
        float backX = center.X - dir * 3f;
        DrawPolyline(new[]
        {
            new Vector2(tipX, center.Y),
            new Vector2(backX, center.Y - 4.5f),
        }, icon, 1.6f, true);
        DrawPolyline(new[]
        {
            new Vector2(tipX, center.Y),
            new Vector2(backX, center.Y + 4.5f),
        }, icon, 1.6f, true);
    }
}

/// <summary>可复用的胶囊开关按钮：Text 保持开/关语义，右侧自绘滑动指示。</summary>
public sealed partial class SettingsToggleButton : Button
{
    public bool IsOn { get; private set; }
    private Color _accent = SettingsPalette.Cyan;
    private readonly StyleBoxFlat _pillStyle = new()
    {
        CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
    };

    public void SetOn(bool on, Color accent)
    {
        IsOn = on;
        _accent = accent;
        ApplyToggleStyles();
        QueueRedraw();
    }

    private void ApplyToggleStyles()
    {
        Color normalBg = IsOn ? new Color(0.060f, 0.135f, 0.205f, 0.96f) : new Color(0.070f, 0.105f, 0.155f, 0.92f);
        Color hoverBg = IsOn ? new Color(0.075f, 0.165f, 0.240f, 0.98f) : new Color(0.090f, 0.135f, 0.195f, 0.96f);
        Color border = IsOn ? SettingsPalette.A(_accent, 0.46f) : new Color(0.74f, 0.86f, 1f, 0.18f);
        AddThemeStyleboxOverride("normal", ToggleStyle(normalBg, border));
        AddThemeStyleboxOverride("hover", ToggleStyle(hoverBg, SettingsPalette.A(_accent, IsOn ? 0.72f : 0.36f)));
        AddThemeStyleboxOverride("pressed", ToggleStyle(new Color(0.045f, 0.085f, 0.135f, 0.98f), SettingsPalette.A(_accent, 0.62f)));
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        AddThemeColorOverride("font_color", IsOn ? SettingsPalette.CyanBright : SettingsPalette.Muted);
        AddThemeColorOverride("font_hover_color", IsOn ? Colors.White : SettingsPalette.Text);
        AddThemeColorOverride("font_pressed_color", Colors.White);
    }

    private static StyleBoxFlat ToggleStyle(Color bg, Color border)
    {
        return new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            ContentMarginLeft = 13f,
            ContentMarginRight = 52f,
            ContentMarginTop = 0f,
            ContentMarginBottom = 0f,
        };
    }

    public override void _Draw()
    {
        float trackW = 38f;
        float trackH = 20f;
        var track = new Rect2(Size.X - trackW - 10f, (Size.Y - trackH) * 0.5f, trackW, trackH);
        _pillStyle.BgColor = IsOn ? _accent : new Color(0.115f, 0.175f, 0.265f, 0.98f);
        _pillStyle.BorderColor = IsOn ? SettingsPalette.A(Colors.White, 0.34f) : new Color(0.72f, 0.83f, 1f, 0.24f);
        DrawStyleBox(_pillStyle, track);
        float knobX = IsOn ? track.Position.X + track.Size.X - 10.5f : track.Position.X + 10.5f;
        Vector2 knob = new(knobX, track.Position.Y + track.Size.Y * 0.5f);
        DrawCircle(knob + new Vector2(0f, 1.2f), 7.2f, new Color(0f, 0.02f, 0.04f, 0.28f));
        DrawCircle(knob, 6.7f, IsOn ? new Color("#F4FFFF") : new Color("#D9E8FA"));
        DrawCircle(knob, 2.2f, IsOn ? new Color(_accent.R, _accent.G, _accent.B, 0.56f) : new Color(0.36f, 0.48f, 0.63f, 0.52f));
    }
}

/// <summary>滑杆底轨：轨道 / 进度 / 刻度自绘，HSlider 只负责输入与抓取圆点。</summary>
public sealed partial class SettingsSliderPaint : Control
{
    private double _value;
    private double _min;
    private double _max = 100;
    private Color _accent = SettingsPalette.Cyan;
    private readonly StyleBoxFlat _trackStyle = new()
    {
        BgColor = new Color(0.075f, 0.135f, 0.215f, 0.96f),
        BorderColor = new Color(0.62f, 0.78f, 1f, 0.12f),
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
    };
    private readonly StyleBoxFlat _fillStyle = new()
    {
        CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
    };

    public SettingsSliderPaint()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void Configure(double min, double max, Color accent)
    {
        _min = min;
        _max = Math.Max(max, min + 0.0001);
        _accent = accent;
        QueueRedraw();
    }

    public void SetValue(double value)
    {
        _value = Mathf.Clamp(value, _min, _max);
        QueueRedraw();
    }

    public override void _Draw()
    {
        float x = 12f;
        float w = Math.Max(0f, Size.X - 24f);
        float cy = Size.Y * 0.5f;
        float ratio = (float)Mathf.Clamp((_value - _min) / (_max - _min), 0.0, 1.0);

        DrawStyleBox(_trackStyle, new Rect2(x, cy - 3.5f, w, 7f));
        float fillW = w * ratio;
        if (fillW > 0.5f)
        {
            _fillStyle.BgColor = SettingsPalette.A(_accent, 0.90f);
            DrawStyleBox(_fillStyle, new Rect2(x, cy - 2.5f, Math.Min(fillW, w), 5f));
            DrawLine(new Vector2(x + 4f, cy - 1.5f), new Vector2(Math.Min(x + fillW - 4f, x + w - 4f), cy - 1.5f),
                new Color(1f, 1f, 1f, 0.34f), 1f, true);
        }
        for (int i = 0; i <= 4; i++)
        {
            float tx = x + w * i / 4f;
            DrawCircle(new Vector2(tx, cy), i % 2 == 0 ? 2.1f : 1.5f, new Color(0.74f, 0.86f, 1f, 0.24f));
        }
        float kx = x + w * ratio;
        DrawCircle(new Vector2(kx, cy), 11.5f, SettingsPalette.A(_accent, 0.10f));
        DrawCircle(new Vector2(kx, cy), 9.8f, SettingsPalette.A(_accent, 0.07f));
    }
}

/// <summary>设置面板的柔和环境光与细网格，替代平涂大底。</summary>
public sealed partial class SettingsAmbientPaint : Control
{
    public SettingsAmbientPaint()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        for (int i = 0; i < 7; i++)
        {
            DrawCircle(new Vector2(96f, 42f), 250f - i * 31f,
                new Color(SettingsPalette.Cyan.R, SettingsPalette.Cyan.G, SettingsPalette.Cyan.B, 0.011f));
        }
        for (int i = 0; i < 6; i++)
        {
            DrawCircle(new Vector2(w - 76f, h - 32f), 230f - i * 34f,
                new Color(0.34f, 0.57f, 0.98f, 0.012f));
        }
        for (int i = 0; i < 34; i++)
        {
            Color c = SettingsPalette.A(SettingsPalette.Cyan, 0.34f * (1f - i / 34f));
            DrawRect(new Rect2(24f + i * 4f, 0f, 4f, 2f), c);
        }
        for (float x = w - 280f; x < w - 26f; x += 20f)
        for (float y = 16f; y < 70f; y += 20f)
            DrawCircle(new Vector2(x, y), 0.85f, new Color(0.72f, 0.86f, 1f, 0.065f));
        DrawLine(new Vector2(24f, 82f), new Vector2(w - 24f, 82f), SettingsPalette.Line, 1f);
    }
}

/// <summary>右上角自动保存状态胶囊。</summary>
public sealed partial class SettingsSyncBadge : Control
{
    private readonly StyleBoxFlat _style = new()
    {
        BgColor = new Color(0.055f, 0.118f, 0.165f, 0.72f),
        BorderColor = new Color(0.18f, 0.90f, 0.84f, 0.28f),
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 11, CornerRadiusTopRight = 11, CornerRadiusBottomLeft = 11, CornerRadiusBottomRight = 11,
    };

    public SettingsSyncBadge()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        DrawStyleBox(_style, new Rect2(0f, 0f, Size.X, Size.Y));
        Vector2 dot = new(17f, Size.Y * 0.5f);
        DrawCircle(dot, 7f, SettingsPalette.A(SettingsPalette.Cyan, 0.13f));
        DrawCircle(dot, 3.2f, SettingsPalette.CyanBright);
        DrawLine(new Vector2(30f, 9f), new Vector2(30f, Size.Y - 9f), new Color(0.74f, 0.86f, 1f, 0.16f), 1f);
        LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, "LIVE SAVE  ·  自动保存", 40f, Size.Y * 0.5f, 9,
            SettingsPalette.CyanBright, Size.X - 48f);
    }
}

public static class SettingsVisualFactory
{
    public static Texture2D CreateGrabber(Color accent, bool hover)
    {
        const int size = 24;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float center = (size - 1) * 0.5f;
        Color fresh = SettingsPalette.Mix(accent, Colors.White, 0.72f);
        Color edge = hover ? SettingsPalette.Mix(accent, Colors.White, 0.22f) : accent;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x - center;
            float dy = y - center;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            Color c = new(0f, 0f, 0f, 0f);
            if (d <= 10.6f)
            {
                float shadow = Mathf.Clamp(1f - Mathf.Abs(d - 8.8f) / 1.8f, 0f, 1f) * 0.24f;
                c = new Color(0f, 0.02f, 0.04f, shadow);
            }
            if (d <= 8.6f)
            {
                float aa = Mathf.Clamp(8.6f - d, 0f, 1f);
                c = new Color(edge.R, edge.G, edge.B, aa);
            }
            if (d <= 6.6f)
            {
                float t = Mathf.Clamp((d - 2.2f) / 4.4f, 0f, 1f);
                Color inner = fresh.Lerp(edge, t * 0.38f);
                inner.A = Mathf.Clamp(6.6f - d, 0f, 1f);
                c = inner;
            }
            image.SetPixel(x, y, c);
        }
        return ImageTexture.CreateFromImage(image);
    }
}
