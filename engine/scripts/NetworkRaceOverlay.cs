using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>
/// 联机双端同步发车提示。五盏发车灯直接读取比赛时钟，
/// 不参与物理模拟，也不会因为 UI 帧率影响发车时刻。
/// </summary>
public sealed partial class NetworkRaceOverlay : Control
{
    private Font _display = null!;
    private Font _bold = null!;
    private NetworkRaceState _state = NetworkRaceState.Offline;
    private bool _countdownStarted;
    private bool _raceRunning;
    private float _remaining;
    private float _total = NetworkRaceSession.CountdownSeconds;
    private float _goRemaining;
    private string _trackName = "";
    private string _hostCar = "";
    private string _guestCar = "";
    private bool _soloMode;

    public void Configure(Font display, Font bold)
    {
        _display = display;
        _bold = bold;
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
        if (!session.RaceRunning) _goRemaining = 0f;
        bool show = session.InRace && (!session.RaceRunning || _goRemaining > 0f || !_wasRunning);
        if (session.RaceRunning && !_wasRunning)
            _goRemaining = 1.15f;
        _wasRunning = session.RaceRunning;
        Visible = show;
        QueueRedraw();
    }

    /// <summary>AI 陪跑单人发车沿用同一套倒计时视觉，但不显示联机双端握手文案。</summary>
    public void UpdateSolo(string trackName, string playerCar, int fieldSize, float remaining, bool go, float goRemaining,
        float duration = NetworkRaceSession.CountdownSeconds)
    {
        _soloMode = true;
        _state = NetworkRaceState.Racing;
        _countdownStarted = true;
        _raceRunning = go;
        _remaining = Mathf.Max(0f, remaining);
        _total = Mathf.Max(0.5f, duration);
        _goRemaining = Mathf.Max(0f, goRemaining);
        _trackName = trackName;
        _hostCar = playerCar;
        _guestCar = $"{Mathf.Max(1, fieldSize)} 车同场";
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

    // Illuminate the first lamp on arming. Hold all five for the last fifth.
    internal static int LitCount(bool armed, bool running, float remaining, float duration)
    {
        if (!armed || running || remaining <= 0f) return 0;
        return Mathf.Clamp(6 - Mathf.CeilToInt(5f * remaining / duration), 1, 5);
    }

    public override void _Draw()
    {
        if (!Visible || _display == null || Size.X <= 0 || Size.Y <= 0) return;
        float ui = Mathf.Min(Size.X / 1600f, Size.Y / 900f);
        float fade = _raceRunning ? Mathf.SmoothStep(.5f, .88f, _goRemaining) : 1f;
        if (fade <= 0f) return;
        float scale = ui * .86f;
        DrawSetTransform(new Vector2(Size.X * .5f, 103f * ui), 0f, Vector2.One * scale);
        Color Ink(string hex, float alpha = 1f) => new(new Color(hex), alpha * fade);
        void Panel(float w, float h, float y, float cut, Color color)
        {
            DrawColoredPolygon(new Vector2[] { new(-w+cut,y-h), new(w-cut,y-h), new(w,y-h+cut),
                new(w,y+h-cut), new(w-cut,y+h), new(-w+cut,y+h), new(-w,y+h-cut), new(-w,y-h+cut) },color);
        }
        // Keep the vanishing point and both HUD corners clear.
        foreach (int side in new[] {-1, 1})
        {
            DrawRect(new Rect2(174*side-8,-103,16,55), Ink("#14171c"));
            DrawRect(new Rect2(174*side-6,-103,3,55), Ink("#505660"));
        }
        Panel(266,65,5,16,Ink("#05070a",.45f));
        Panel(264,64,0,15,Ink("#555c66"));
        Panel(262,62,0,14,Ink("#101318"));
        Panel(255,54,0,11,Ink("#050609"));
        int count = LitCount(_countdownStarted, _raceRunning, _remaining, _total);
        for (int i = 0; i < 5; i++)
        {
            Vector2 p = new(100f * (i-2), 0);
            bool on = i < count;
            if (i > 0) DrawLine(p + new Vector2(-50,-43), p + new Vector2(-50,43), Ink("#292c31"), 2);
            DrawCircle(p,46,Ink("#343941"),true,-1,true);
            DrawCircle(p,44,Ink("#090a0c"),true,-1,true);
            DrawArc(p,42,.25f,Mathf.Pi-.25f,48,Ink("#43454b"),2,true);
            if (on)
                for (int j = 6; j >= 1; j--) DrawCircle(p,37+j*3,Ink("#ff1005",.056f));
            DrawCircle(p,38,Ink(on ? "#ff160f" : "#25262a"),true,-1,true);
            DrawCircle(p,35,Ink(on ? "#cb0608" : "#16171b"),true,-1,true);
            if (on) DrawCircle(p,29,Ink("#ff2310"),true,-1,true);
            Color core = Ink(on ? "#ffa478" : "#303137"), rim = Ink(on ? "#ff6143" : "#303137");
            for (int row = -5; row <= 5; row++)
            for (int col = -5; col <= 5; col++)
            {
                var offset = new Vector2(col * 6f + (row & 1) * 3f, row * 5.5f);
                if (offset.LengthSquared() > 32*32) continue;
                DrawCircle(p+offset,2.05f,offset.LengthSquared() < 410 ? core : rim,true,-1,true);
            }
            DrawArc(p,36,3.75f,5.42f,24,Ink(on ? "#ffb68b" : "#51525a",.68f),1.5f,true);
        }

        // 倒计时数字与发车字样：把"灯灭"翻译成玩家可读的指令。
        if (_display != null)
        {
            string headline = _raceRunning ? "GO"
                : _countdownStarted ? Mathf.Clamp(Mathf.CeilToInt(_remaining), 1, 99).ToString()
                : "";
            if (!string.IsNullOrEmpty(headline))
            {
                DrawStringOutline(_display, new Vector2(-260, 232), headline, HorizontalAlignment.Center, 520, 84, 8,
                    Ink("#04070b", .72f));
                DrawString(_display, new Vector2(-260, 232), headline, HorizontalAlignment.Center, 520, 84,
                    Ink(_raceRunning ? "#6dffb4" : "#ffffff"));
            }
            if (_bold != null && !string.IsNullOrEmpty(_trackName))
            {
                string info = $"{_trackName}   ·   {_hostCar}   ·   {_guestCar}";
                DrawStringOutline(_bold, new Vector2(-420, 272), info, HorizontalAlignment.Center, 840, 17, 5,
                    Ink("#04070b", .72f));
                DrawString(_bold, new Vector2(-420, 272), info, HorizontalAlignment.Center, 840, 17, Ink("#cfe2f4"));
            }
        }
    }
}
