using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>
/// 联机双端同步发车提示。倒计时数字、环形进度与起跑灯光全部由同一个会话时钟驱动，
/// 不参与物理模拟，也不会因为 UI 帧率影响发车时刻。
/// </summary>
public sealed partial class NetworkRaceOverlay : Control
{
    private Font _display = null!;
    private Font _bold = null!;
    private Font _numeric = null!;
    private NetworkRaceState _state = NetworkRaceState.Offline;
    private bool _countdownStarted;
    private bool _raceRunning;
    private float _remaining;
    private float _total = NetworkRaceSession.CountdownSeconds;
    private float _goRemaining;
    private string _trackName = "";
    private string _hostCar = "";
    private string _guestCar = "";
    private int _lastBeat = -1;
    private bool _soloMode;
    private int _soloField = 1;

    public void Configure(Font display, Font bold, Font numeric)
    {
        _display = display;
        _bold = bold;
        _numeric = numeric;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    public void UpdateFrom(NetworkRaceSession session, string trackName, string hostCar, string guestCar)
    {
        _soloMode = false;
        _state = session.State;
        _countdownStarted = session.IsCountdownGo;
        _raceRunning = session.RaceRunning;
        _remaining = session.CountdownRemaining;
        _total = Mathf.Max(0.5f, NetworkRaceSession.CountdownSeconds);
        _trackName = trackName;
        _hostCar = hostCar;
        _guestCar = guestCar;
        bool show = session.InRace && (!session.RaceRunning || _goRemaining > 0f || !_wasRunning);
        if (session.RaceRunning && !_wasRunning)
            _goRemaining = 1.15f;
        _wasRunning = session.RaceRunning;
        Visible = show;
        QueueRedraw();
    }

    /// <summary>AI 陪跑单人发车沿用同一套倒计时视觉，但不显示联机双端握手文案。</summary>
    public void UpdateSolo(string trackName, string playerCar, int fieldSize, float remaining, bool go, float goRemaining)
    {
        _soloMode = true;
        _state = NetworkRaceState.Racing;
        _countdownStarted = true;
        _raceRunning = go;
        _remaining = Mathf.Max(0f, remaining);
        _total = Mathf.Max(0.5f, NetworkRaceSession.CountdownSeconds);
        _goRemaining = Mathf.Max(0f, goRemaining);
        _trackName = trackName;
        _hostCar = playerCar;
        _guestCar = $"{Mathf.Max(1, fieldSize)} 车同场";
        _soloField = Mathf.Max(1, fieldSize);
        Visible = true;
        QueueRedraw();
    }

    public void HideSolo()
    {
        if (_soloMode)
        {
            _soloMode = false;
            Visible = false;
        }
    }

    private bool _wasRunning;

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (!_soloMode && _goRemaining > 0f)
        {
            _goRemaining = Mathf.Max(0f, _goRemaining - (float)delta);
            if (_goRemaining <= 0f) Visible = false;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_display == null || !Visible) return;
        Vector2 size = Size;
        Vector2 center = size * 0.5f;
        float compact = Mathf.Clamp(size.X / 1600f, 0.72f, 1.25f);
        bool go = _raceRunning;
        bool armed = _countdownStarted;
        Color accent = go ? new Color("#79f2c0") : armed ? new Color("#ffd166") : new Color("#7fe4ff");
        Color ink = new Color("#f5f8fc");

        float headerW = Mathf.Min(860f * compact, Mathf.Max(420f, size.X - 640f * compact));
        float headerH = 106f * compact;
        var headerRect = new Rect2(center.X - headerW * 0.5f, 10f * compact, headerW, headerH);
        DrawStyleBox(new StyleBoxFlat
        {
            BgColor = new Color(0.012f, 0.024f, 0.045f, 0.86f),
            BorderColor = new Color(accent, 0.42f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 16,
            CornerRadiusTopRight = 16,
            CornerRadiusBottomLeft = 16,
            CornerRadiusBottomRight = 16,
        }, headerRect);
        DrawLine(new Vector2(headerRect.Position.X + 26f, headerRect.End.Y - 1f),
            new Vector2(headerRect.End.X - 26f, headerRect.End.Y - 1f), new Color(accent, 0.55f), 1.5f);

        string header = _soloMode
            ? (go ? "GREEN LIGHT" : "STARTING GRID")
            : (go ? "GREEN LIGHT" : armed ? "FORMATION LOCKED" : "SYNCHRONIZING GRID");
        DrawCentered(_bold, header, 15f * compact, new Vector2(0f, 27f * compact), size.X, accent, 1.4f);
        string chapter = _soloMode
            ? (go ? "同时发车 · 比赛计时已启动" : $"AI 陪跑 {_soloField - 1} 名 · 全员就位 · 绿灯前禁止起步")
            : (go ? "同时发车 · 比赛计时已启动" : armed ? "双端同步 · 绿灯前禁止起步" : "双端载入确认中 · 倒计时即将开始");
        DrawCentered(_bold, chapter, 18f * compact, new Vector2(0f, 54f * compact), size.X, ink);
        string pairing = $"{_trackName}   ·   {_hostCar}  VS  {_guestCar}";
        DrawCentered(_bold, pairing, 13f * compact, new Vector2(0f, 82f * compact), size.X, new Color("#a9bdd5"));

        float radius = 116f * compact;
        Vector2 dial = new(center.X, 116f * compact + 150f * compact);
        DrawCircle(dial, radius + 13f * compact, new Color(0.015f, 0.032f, 0.06f, 0.82f));
        DrawArc(dial, radius, 0f, Mathf.Tau, 96, new Color(1f, 1f, 1f, 0.10f), 4f * compact, true);
        float progress = go ? 1f : armed ? Mathf.Clamp(1f - _remaining / _total, 0f, 1f) : 0f;
        if (progress > 0.001f)
        {
            DrawArc(dial, radius, -Mathf.Pi * 0.5f, -Mathf.Pi * 0.5f + Mathf.Tau * progress, 96,
                new Color(accent, 0.94f), 7f * compact, true);
            DrawArc(dial, radius - 12f * compact, -Mathf.Pi * 0.5f, -Mathf.Pi * 0.5f + Mathf.Tau * progress, 96,
                new Color(accent, 0.18f), 2f * compact, true);
        }
        for (int i = 0; i < 12; i++)
        {
            float angle = Mathf.Tau * i / 12f;
            Vector2 a = dial + Vector2.FromAngle(angle) * (radius - 22f * compact);
            Vector2 b = dial + Vector2.FromAngle(angle) * (radius - 29f * compact);
            DrawLine(a, b, new Color(1f, 1f, 1f, i % 3 == 0 ? 0.34f : 0.15f), 2f * compact, true);
        }

        if (go)
        {
            float pulse = Mathf.Clamp(_goRemaining / 1.15f, 0f, 1f);
            DrawCircle(dial, radius + 6f * compact, new Color(accent, 0.11f * pulse));
            DrawCentered(_display, "GO!", 86f * compact, dial + new Vector2(0f, 29f * compact), 0f, ink, 0f, true);
            DrawCentered(_bold, "LIGHTS OUT", 13f * compact, dial + new Vector2(0f, 64f * compact), 0f, accent, 1.2f, true);
        }
        else if (armed)
        {
            float fraction = _remaining - Mathf.Floor(_remaining);
            float pulse = 1f - Mathf.Clamp(fraction, 0f, 1f);
            int number = Mathf.Clamp(Mathf.CeilToInt(_remaining), 1, 9);
            DrawCircle(dial, radius * (0.93f + 0.04f * pulse), new Color(accent, 0.055f + 0.055f * pulse));
            _lastBeat = number;
            DrawCentered(_numeric, number.ToString(), 100f * compact + 10f * pulse, dial + new Vector2(0f, 36f * compact), 0f, ink, 0f, true);
            DrawCentered(_bold, $"{_remaining:0.0}s", 14f * compact, dial + new Vector2(0f, 69f * compact), 0f, accent, 0f, true);
        }
        else
        {
            DrawArc(dial, radius - 6f * compact, 0.25f, 2.2f, 28, new Color("#7fe4ff"), 5f * compact, true);
            DrawCentered(_bold, "SYNC", 31f * compact, dial + new Vector2(0f, 10f * compact), 0f, accent, 0f, true);
            DrawCentered(_bold, "等待对手完成装备", 13f * compact, dial + new Vector2(0f, 42f * compact), 0f, new Color("#b8cbe0"), 0f, true);
        }

        float cardW = Mathf.Min(540f * compact, size.X - 80f);
        float cardX = center.X - cardW * 0.5f;
        float cardY = dial.Y + radius + 34f * compact;
        DrawStyleBox(new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.045f, 0.08f, 0.9f),
            BorderColor = new Color(accent, 0.38f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12,
            CornerRadiusBottomRight = 12,
        }, new Rect2(cardX, cardY, cardW, 58f * compact));
        DrawCentered(_bold, _soloMode ? "FAIR GRID START" : "FAIR START PROTOCOL", 11f * compact, new Vector2(cardX, cardY + 12f * compact), cardW, accent, 1.2f);
        DrawCentered(_bold, _soloMode
                ? "玩家与 AI 同场就位后统一倒计时；归零前所有车辆、物理与比赛计时均冻结。"
                : "双方场景载入完成后才启动同一倒计时；倒计时归零前物理与计时均冻结。",
            12f * compact, new Vector2(cardX, cardY + 32f * compact), cardW, new Color("#a9bdd5"));
    }

    private void DrawCentered(Font font, string text, float fontSize, Vector2 position, float width,
        Color color, float outline = 0f, bool centeredAtPoint = false)
    {
        int pixels = Mathf.Max(1, Mathf.RoundToInt(fontSize));
        Vector2 measured = font.GetStringSize(text, HorizontalAlignment.Left, -1, pixels);
        Vector2 origin = centeredAtPoint
            ? position - new Vector2(measured.X * 0.5f, 0f)
            : new Vector2(position.X + (width - measured.X) * 0.5f, position.Y);
        if (outline > 0f)
            DrawStringOutline(font, origin, text, HorizontalAlignment.Left, -1, pixels,
                Mathf.Max(2, Mathf.RoundToInt(outline * 2f)), color);
        DrawString(font, origin, text, HorizontalAlignment.Left, -1, pixels, color);
    }
}
