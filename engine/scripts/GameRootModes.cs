using Godot;
using System;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private bool _galleryFromModes;
    private int _lastClassic;
    private int ClassicCount => Array.FindIndex(GameData.Tracks, track => track.IsWorld);

    private void OpenDestinations()
    {
        ReturnToModes();
        _modePicker!.OpenWorld();
    }

    private void ReturnToModes(bool animate = false)
    {
        if (_screen != RootScreen.Lobby || _fadePhase != 0) return;
        _galleryFromModes = false;
        _lobbyUi.Hide();
        ShowModes(animate);
    }

    private void CycleClassic(int direction)
    {
        int current = Array.FindIndex(GameData.Tracks, track => track.Id == _selectedTrack.Id);
        SelectTrack(Mathf.PosMod(current + direction, ClassicCount));
    }

    private void EnterMode(int index)
    {
        if (!_selectedTrack.IsWorld)
            _lastClassic = Array.FindIndex(GameData.Tracks, track => track.Id == _selectedTrack.Id);
        if(index==0) { _modePicker!.OpenWorld(); return; }
        if (index == 4)
        {
            _modePicker!.OpenWorkshop(_workshopSource);
            return;
        }
        HideModes();
        if (index == 3)
        {
            _galleryFromModes = true;
            OpenGallery();
            return;
        }
        if (index == 2)
        {
            OpenNetworkPanel();
            return;
        }
        SelectTrack(_lastClassic);
        _lobbyUi.Show();
        UpdateLobbyUi();
    }

    private ModePicker? _modePicker;
    private bool ModesVisible => _modePicker?.Visible == true;
    private Transform3D _garageView;
    private float _garageFov;
    private Vector3 _garageAngle;

    private void ShowModes(bool animate)
    {
        if (ModesVisible) return;
        GetViewport().Scaling3DScale = 1f;
        if (_modePicker == null)
        {
            _modePicker = new ModePicker { Name = "ModePicker" };
            _uiRoot.AddChild(_modePicker);
            _modePicker.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            _modePicker.Preview = FrameModeVehicle;
            _modePicker.Highlight = () => _audio?.PlayUiClick();
            _modePicker.Choose = index =>
            {
                _audio?.PlayUiConfirm();
                EnterMode(index);
            };
            _modePicker.ChooseWorld = id =>
            {
                HideModes();
                _audio?.PlayUiConfirm();
                if (id == "hongkong") _weatherVariant = 0;
                SelectTrack(Array.FindIndex(GameData.Tracks,t=>t.Id==id));
                _lobbyUi.Show();
                UpdateLobbyUi();
            };
            _modePicker.ChooseWorkshop = source =>
            {
                HideModes();
                _audio?.PlayUiConfirm();
                EnterWorkshop(source);
            };
        }
        _garageView = _camera.Transform;
        _garageFov = _camera.Fov;
        if (_turntable != null) _garageAngle = _turntable.Rotation;
        _modePicker.Present(_selectedVehicle, animate);
    }

    private void HideModes()
    {
        if (!ModesVisible) return;
        _modePicker!.Hide();
        _modePicker.SetProcess(false);
        _camera.Transform = _garageView;
        _camera.Fov = _garageFov;
        if (_turntable != null) _turntable.Rotation = _garageAngle;
    }

    private bool HandleModesKey(Key code)
    {
        if (!ModesVisible) return false;
        _modePicker!.Navigate(code);
        return true;
    }

    // Pull back from a low front detail to the passenger-side three-quarter view.
    private void FrameModeVehicle(float reveal, float time)
    {
        if (_turntable == null) return;
        float distance = 6.35f + Math.Max(0f, _selectedVehicle.CarLength - 4.6f);
        _camera.Position = new Vector3(0.65f, 0.85f, 3.65f).Lerp(new(-1.25f, 1.75f, distance), reveal);
        _camera.Fov = Mathf.Lerp(29f, 36f, reveal);
        _camera.LookAt(new Vector3(-1.25f * reveal, 0.98f, 0f), Vector3.Up);
        _turntable.Rotation = new Vector3(0f, Mathf.Lerp(-0.26f, -0.88f, reveal) + 0.17f * Mathf.Sin(time * 0.34f), 0f);
    }
}

internal sealed partial class ModePicker : Control
{
    internal Action<int> Choose = null!;
    internal Action<string> ChooseWorkshop = null!;
    internal Action Highlight = null!;
    internal Action<float, float> Preview = null!;
    private const float Opening = 2.15f;
    private static readonly Rect2[] Areas =
    {
        new(78, 232, 514, 194), new(78, 578, 282, 160),
        new(376, 578, 216, 160), new(1210, 738, 312, 86),
        new(104, 440, 514, 124),
    };
    private static readonly int[] ModeOrder = { 0, 4, 1, 2, 3 };
    private static readonly Rect2[] WorkshopAreas =
    {
        new(78, 236, 478, 146), new(102, 396, 478, 146),
        new(126, 556, 478, 146), new(78, 750, 206, 64),
    };
    private static readonly string[] Sources = { "classic", "geneva", "hongkong" };
    private readonly bool _hasHongKongWorld = Array.Exists(GameData.Tracks, track => track.Id == "hongkong");
    private readonly bool[] _sourceReady = Array.ConvertAll(Sources, source => source == "classic" || CityWorkshop.IsAvailable(source));
    internal bool ChoosingWorkshop { get; private set; }
    internal Action<string> ChooseWorld = null!;
    internal bool ChoosingWorld {get;private set;}
    private static readonly string[] Cities = { "geneva", "hongkong", "zurich", "lausanne" };
    private readonly Texture2D?[] _cityArt = new Texture2D?[Cities.Length];
    private static readonly Rect2[] CityAreas = { new(78,170,710,280), new(812,170,710,280),
        new(78,470,710,280), new(812,470,710,280), new(78,778,190,66) };
    private Rect2[] CurrentAreas => ChoosingWorld ? CityAreas : ChoosingWorkshop ? WorkshopAreas : Areas;
    private readonly float[] _glow = new float[Areas.Length];
    private readonly TrackDef _geneva = GameData.Track("geneva");
    private Vector2[] _profile = Array.Empty<Vector2>();
    private int _selection;
    private float _time;
    private string _vehicle = "";

    internal void Present(VehicleDef car, bool animate)
    {
        _vehicle = car.Name;
        _time = animate ? 0 : Opening;
        if (_profile.Length == 0 && RuntimeAssets.Exists("res://assets/models/geneva/circuit.path"))
        {
            var points = GenevaCircuit.BuildPath();
            if (points.Count > 1)
            {
                Rect2 bounds = new(points[0], Vector2.Zero);
                foreach (Vector2 point in points) bounds = bounds.Expand(point);
                float ratio = 162f / Mathf.Max(1f, Mathf.Max(bounds.Size.X, bounds.Size.Y));
                var profile = new System.Collections.Generic.List<Vector2>();
                for (int i = 0; i < points.Count; i += 8)
                    profile.Add((points[i] - bounds.GetCenter()) * ratio + new Vector2(481f, 329f));
                profile.Add(profile[0]);
                _profile = profile.ToArray();
            }
        }
        SetPage(false, ChoosingWorkshop ? 4 : _selection);
        Show();
        SetProcess(true);
        Preview(animate ? 0f : 1f, _time);
        QueueRedraw();
    }

    internal void OpenWorld()
    {
        SetPage(false,0);
        ChoosingWorld=true;
        _selection=0;
        Array.Clear(_glow);
        for(int i=0;i<Cities.Length;i++)
        {
            string file="res://assets/ui/lobby/"+Cities[i]+".jpg";
            if(_cityArt[i]!=null || !RuntimeAssets.Exists(file)) continue;
            using var img=new Image();
            if(img.LoadJpgFromBuffer(RuntimeAssets.GetBytes(file))!=Error.Ok)continue;
            img.GenerateMipmaps(); _cityArt[i]=ImageTexture.CreateFromImage(img);
        }
        QueueRedraw();
    }

    private void DrawWorld()
    {
        DrawRect(new Rect2(0,0,1600,900),new Color("#07131efb"));
        LobbyDraw.Text(this,LobbyFonts.CapsWide,"HORIZONS    /    WORLD MAP",78,51,17,LobbyPalette.CyanBright);
        LobbyDraw.Text(this,LobbyFonts.CjkHeavy,"选择目的地",76,92,49,Colors.White);
        LobbyDraw.Text(this,LobbyFonts.CjkMedium,"点击城市进入车库",1190,124,19,LobbyPalette.Muted,330,HorizontalAlignment.Right);
        for (int i=0; i<Cities.Length; i++)
        {
            Rect2 r = CityAreas[i];
            float x = r.Position.X, y = r.Position.Y;
            var track = GameData.Track(Cities[i]);
            bool installed = track.Id == Cities[i] && track.Available;
            Color accent = i switch { 1 => new("#ffc178"), 2 => new("#a8e3bf"), 3 => new("#79ebdd"), _ => LobbyPalette.CyanBright };
            DrawRect(r,new Color("#132539"));
            if (_cityArt[i] is Texture2D art)
            {
                Vector2 size = art.GetSize();
                Vector2 crop = r.Size / Mathf.Max(r.Size.X/size.X,r.Size.Y/size.Y);
                DrawTextureRectRegion(art,r,new Rect2((size-crop)*.5f,crop),Colors.White);
            }
            Color dark=new("#061321fa"),transparent=new("#06132100");
            DrawPolygon(new Vector2[]{new(x,y+68),new(r.End.X,y+68),r.End,new(x,r.End.Y)},new[]{transparent,transparent,dark,dark});
            DrawRect(new(x,y,710,3+3*_glow[i]),accent);
            Band(new(x+22,y+19,242,36),dark,dark,8);
            LobbyDraw.Text(this,LobbyFonts.CapsWide,$"0{i+1}    /    {Cities[i].ToUpperInvariant()}",x+36,y+28,15,accent);
            LobbyDraw.Text(this,LobbyFonts.CjkHeavy,installed ? track.Name : "地图未安装",x+26,y+176,34,Colors.White);
            LobbyDraw.Text(this,LobbyFonts.Numeric,installed ? track.LengthText.ToUpperInvariant() : "",x+468,y+184,28,Colors.White,212,HorizontalAlignment.Right);
            LobbyDraw.Text(this,LobbyFonts.CjkMedium,installed ? track.Tagline : "",x+28,y+232,16,Colors.White);
            LobbyDraw.Text(this,LobbyFonts.CjkHeavy,installed ? "进入车库  →" : "",x+490,y+230,18,accent,190,HorizontalAlignment.Right);
            if(_glow[i]>0) DrawRect(r,LobbyPalette.A(accent,_glow[i]),false,3);
        }
        Rect2 back = CityAreas[4];
        Color fill = new Color("#192d40").Lerp(new("#31516a"), _glow[4]);
        Band(back, fill, fill, 10);
        LobbyDraw.Text(this,LobbyFonts.CjkHeavy,"←  返回",78,795,21,Colors.White,190,HorizontalAlignment.Center);
        LobbyDraw.Text(this,LobbyFonts.CjkMedium,"滚轮或方向键选择    /    Enter 确认    /    1–4 直达",770,798,16,LobbyPalette.Muted,750,HorizontalAlignment.Right);
    }

    internal void OpenWorkshop(string source)
    {
        int index = Array.IndexOf(Sources, source);
        SetPage(true, index >= 0 && _sourceReady[index] ? index : 0);
    }

    private void SetPage(bool workshop, int selection)
    {
        ChoosingWorld=false;
        ChoosingWorkshop = workshop;
        FocusChoice(selection);
        Array.Clear(_glow);
        _glow[selection] = 1f;
        MouseDefaultCursorShape = CursorShape.Arrow;
        QueueRedraw();
    }

    private bool Enabled(int index) => !ChoosingWorkshop || index == Sources.Length || _sourceReady[index];

    internal void Activate(int index)
    {
        if (!Enabled(index)) return;
        if(ChoosingWorld)
        {
            if(index==4) SetPage(false,0);
            else if (index >= 0 && index < Cities.Length && GameData.Track(Cities[index]).Id == Cities[index] && GameData.Track(Cities[index]).Available)
            { SetPage(false,0); ChooseWorld(Cities[index]); }
            return;
        }
        _selection = index;
        if (!ChoosingWorkshop) Choose(index);
        else if (index < Sources.Length) ChooseWorkshop(Sources[index]);
        else SetPage(false, 4);
    }

    private void Select(int index)
    {
        if (_selection == index) return;
        FocusChoice(index);
        Highlight();
    }

    private void FocusChoice(int index)
    {
        _selection = index;
    }

    private void StepSelection(int direction)
    {
        if (ChoosingWorld) { Select(Mathf.PosMod(_selection + direction, Cities.Length)); return; }
        if (!ChoosingWorkshop)
        {
            int position = Array.IndexOf(ModeOrder, _selection);
            Select(ModeOrder[Mathf.PosMod(position + direction, ModeOrder.Length)]);
            return;
        }
        int next = _selection;
        do next = Mathf.PosMod(next + direction, WorkshopAreas.Length);
        while (!Enabled(next));
        Select(next);
    }

    internal void Navigate(Key key)
    {
        if (_time < Opening)
        {
            _time = Opening;
            return;
        }
        if(ChoosingWorld)
        {
            if(key==Key.Escape) Activate(4);
            else if(key is Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4) Activate((int)key - (int)Key.Key1);
            else if(key is Key.Enter or Key.KpEnter or Key.Space) Activate(_selection);
            else if(key is Key.Up or Key.Down or Key.W or Key.S) Select((_selection % 4) ^ 2);
            else if(key is Key.Left or Key.Right or Key.A or Key.D) Select((_selection % 4) ^ 1);
            else if(key == Key.Tab) StepSelection(1);
            return;
        }
        switch (key)
        {
            case Key.Enter: case Key.KpEnter: case Key.Space: Activate(_selection); break;
            case Key.Escape when ChoosingWorkshop: Activate(3); break;
            case Key.G when !ChoosingWorkshop: Activate(3); break;
            case Key.R or Key.Key5 when !ChoosingWorkshop: Activate(4); break;
            case Key.Key1: case Key.Key2: case Key.Key3: case Key.Key4: Activate((int)key - (int)Key.Key1); break;
            case Key.Up: case Key.W: case Key.Left: case Key.A: StepSelection(-1); break;
            case Key.Down: case Key.S: case Key.Right: case Key.D: case Key.Tab: StepSelection(1); break;
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouse mouse) return;
        bool click = mouse is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true };
        if (_time < Opening)
        {
            if (click) _time = Opening;
            return;
        }
        if (mouse is InputEventMouseButton { Pressed:true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            StepSelection(wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
            AcceptEvent();
            return;
        }
        Rect2[] areas = CurrentAreas;
        for (int i = 0; i < areas.Length; i++)
        {
            if (!Enabled(i) || !areas[i].HasPoint(mouse.Position)) continue;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            if (mouse is InputEventMouseMotion) Select(i);
            if (click)
            {
                AcceptEvent();
                Activate(i);
            }
            return;
        }
        MouseDefaultCursorShape = CursorShape.Arrow;
    }

    public override void _Process(double delta)
    {
        float lastTime = _time;
        _time += (float)delta;
        Preview(Mathf.SmoothStep(0f, Opening, _time), _time);
        bool changed = lastTime <= Opening;
        for (int i = 0; i < _glow.Length; i++)
        {
            float value = Mathf.MoveToward(_glow[i], _selection == i ? 1f : 0f, (float)delta * 6f);
            changed |= value != _glow[i];
            _glow[i] = value;
        }
        if (changed) QueueRedraw();
    }

    private void Band(Rect2 r, Color left, Color right, float slant = 0f)
    {
        var a = r.Position;
        var b = r.End;
        DrawPolygon(new Vector2[] { new(a.X + slant, a.Y), new(b.X, a.Y), new(b.X - slant, b.Y), new(a.X, b.Y) },
            new[] { left, right, right, left });
    }

    private void Brand(float reveal)
    {
        float scale = Mathf.Lerp(1.44f, 1f, reveal);
        float width = 76f + LobbyDraw.Measure(LobbyFonts.Numeric, "HORIZONS", 72);
        var origin = new Vector2((Size.X - width * scale) * 0.5f, 406).Lerp(new(78, 80), reveal);
        DrawSetTransform(origin, 0f, Vector2.One * scale);
        for (int i = 0; i < 3; i++)
        {
            float h = (22f + 14f * i) * Mathf.SmoothStep(0.08f * i, 0.52f + 0.08f * i, _time);
            if (h <= 0f) continue;
            Band(new(15 * i, 64 - h, 10 + h * 0.36f, h), LobbyPalette.Cyan, LobbyPalette.CyanBright, h * 0.36f);
        }
        float alpha = Mathf.SmoothStep(0.20f, 0.76f, _time);
        LobbyDraw.Text(this, LobbyFonts.Numeric, "HORIZONS", 76 + (1 - alpha) * 46, -10, 72,
            LobbyPalette.A(Colors.White, alpha));
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
    }

    public override void _Draw()
    {
        if(ChoosingWorld) { DrawWorld(); return; }
        float reveal = Mathf.SmoothStep(0.97f, 1.89f, _time);
        Color dark = LobbyPalette.BgDeep;
        Band(new(0, 0, 820, 900), dark, LobbyPalette.A(dark, 0f));
        DrawPolygon(new Vector2[] { new(0, 562), new(1600, 562), new(1600, 900), new(0, 900) },
            new[] { LobbyPalette.A(dark, 0f), LobbyPalette.A(dark, 0f), dark, dark });
        float mask = 1f - Mathf.SmoothStep(0.45f, 1.66f, _time);
        if (mask > 0f)
        {
            DrawRect(new(Vector2.Zero, Size), LobbyPalette.A(dark, mask));
            float shutter = (1f - reveal) * Size.Y * 0.5f;
            DrawRect(new(0f, 0f, Size.X, shutter), dark);
            DrawRect(new(0f, Size.Y - shutter, Size.X, shutter), dark);
            float pulse = Mathf.SmoothStep(0.48f, 1.12f, _time);
            float x = Mathf.Lerp(-520f, Size.X, pulse);
            Band(new(x, 512f, 520f, 3f), LobbyPalette.A(LobbyPalette.Cyan, 0f), LobbyPalette.Cyan);
        }
        Brand(reveal);
        if (_time < 1.48f)
        {
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, "按任意键跳过", 1370, 810, 14, LobbyPalette.Muted, 150f, HorizontalAlignment.Right);
            return;
        }
        float enter = Mathf.SmoothStep(1.48f, Opening, _time);
        DrawSetTransform(new Vector2(-680f * (1f - enter), 0), 0f, Vector2.One);
        LobbyDraw.Text(this, LobbyFonts.CjkMedium, ChoosingWorkshop ? "创意工坊" : "选择模式", 78, 193, 17, LobbyPalette.Text);
        LobbyDraw.Text(this, LobbyFonts.CapsWide, ChoosingWorkshop ? "WORKSHOP" : "SELECT MODE", 172, 197, 14, LobbyPalette.MutedDim);
        DrawLine(new(324, 205), new(592, 205), LobbyPalette.A(LobbyPalette.Text, 0.22f));
        if (ChoosingWorkshop)
        {
            DrawChoice(0, "传统随机", "PROCEDURAL", "随机地貌  ·  环线或点对点");
            DrawChoice(1, "日内瓦路网", "GENEVA", Enabled(1) ? "瑞士  ·  湖岸与跨河街区" : "尚未安装日内瓦路网");
            DrawChoice(2, "香港路网", "HONG KONG", Enabled(2) ? "中国香港  ·  海港与城市街道" : "尚未安装香港路网");
            DrawChoice(3, "返回", "ESC", "");
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, "Enter   生成路线     /     车库内按 R 重掷", 308, 771, 16, LobbyPalette.Muted);
        }
        else
        {
            DrawChoice(0, "世界地图", "WORLD MAP", _hasHongKongWorld ? "日内瓦  /  香港  /  苏黎世  /  洛桑" : _geneva.Name + "   /   " + _geneva.LengthText);
            DrawChoice(4, "创意工坊", "WORKSHOP", "随机生成赛道  ·  自选路网");
            DrawChoice(1, "经典地图", "CLASSIC", "官方赛道  ·  创意工坊");
            DrawChoice(2, "联机竞速", "ONLINE", "创建或加入房间");
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, "滚轮 / 方向键   切换模式     /     Enter   进入     /     R   工坊     /     G   图鉴", 78, 796, 16, LobbyPalette.Muted);
        }
        DrawSetTransform(new Vector2(820f * (1f - enter), 0), 0f, Vector2.One);
        LobbyDraw.Text(this, LobbyFonts.TitleMixed, _vehicle, 848, 669, 37, Colors.White, 674f, HorizontalAlignment.Right);
        if (!ChoosingWorkshop) DrawChoice(3, "图鉴", "GALLERY", "");
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
    }

    private void DrawChoice(int index, string title, string english, string detail)
    {
        float focus = _glow[index];
        Rect2 rect = CurrentAreas[index];
        Vector2 p = rect.Position;
        bool world = index == 0 && !ChoosingWorkshop;
        Color ink = LobbyPalette.BgDeep;
        Color text = LobbyPalette.Text.Lerp(ink, focus);
        Color secondary = LobbyPalette.Muted.Lerp(new Color("#0b3e49"), focus);
        Color accent = LobbyPalette.Cyan.Lerp(new Color("#0a3542"), focus);
        if (!Enabled(index)) text = accent = LobbyPalette.MutedDim;
        Color panel = index == 4 ? new Color("#124249") : new Color("#162638");
        Band(rect, panel.Lerp(LobbyPalette.Cyan, focus),
            new Color("#142234cf").Lerp(LobbyPalette.CyanBright, focus), 12f);
        float x = p.X + 28 + 6f * focus;
        if (index == 3)
        {
            float center = rect.GetCenter().Y;
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkHeavy, title, x, center, 25, text);
            LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, english, x + 76, center + 2, 16, accent);
        }
        else if (index == 4)
        {
            LobbyDraw.Text(this, LobbyFonts.CjkHeavy, title, x - 1, p.Y + 20, 32, text);
            LobbyDraw.Text(this, LobbyFonts.Caps, english, x + 150, p.Y + 35, 16, accent);
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, detail, x, p.Y + 76, 16, secondary);
            Vector2[] knots = { p + new Vector2(344, 85), p + new Vector2(373, 43), p + new Vector2(415, 77), p + new Vector2(442, 38) };
            DrawPolyline(knots, LobbyPalette.A(accent, 0.75f), 3f, true);
            foreach (Vector2 knot in knots) DrawCircle(knot, 5f, accent);
        }
        else
        {
            LobbyDraw.Text(this, LobbyFonts.Caps, english, x, p.Y + 21, 16, accent);
            LobbyDraw.Text(this, LobbyFonts.CjkHeavy, title, x - 1, p.Y + (world ? 55 : 49), world ? 46 : 30, text);
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, detail, x, rect.End.Y - 45, 16, secondary);
        }
        if (world && _profile.Length > 1)
        {
            DrawPolyline(_profile, LobbyPalette.A(accent, 0.17f), 11f, true);
            DrawPolyline(_profile, accent, 3.5f, true);
            DrawCircle(_profile[0], 7f, text);
            DrawCircle(_profile[0], 3f, Colors.White);
        }
        else if (Enabled(index))
        {
            var head = new Vector2(rect.End.X - 36f + focus * 6f, index is 3 or 4 ? rect.GetCenter().Y : p.Y + 32f);
            if (ChoosingWorkshop && index == 3)
            {
                head = new Vector2(head.X - 16f, head.Y);
                DrawLine(head, head + new Vector2(24f, 0), accent, 2f, true);
                DrawPolyline(new[] { head + new Vector2(8, -8), head, head + new Vector2(8, 8) }, accent, 2f, true);
                return;
            }
            DrawLine(head - new Vector2(24f, 0), head, accent, 2f, true);
            DrawPolyline(new[] { head + new Vector2(-8, -8), head, head + new Vector2(-8, 8) }, accent, 2f, true);
        }
    }
}
