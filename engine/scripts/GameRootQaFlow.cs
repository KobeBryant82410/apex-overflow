using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace ApexOverflowNative;

/// <summary>
/// 端到端闭环 QA 驱动（通过 --qa-flow=modes / full / verify-profile 等显式启用）：
/// 使用与大厅按钮、热键完全相同的回调，串联 首页→选图/选车→设置→创意工坊重掷→开局→
/// 暂停/设置/继续→中途换车→自动跑完→结算写档→返回大厅→重开/返回大厅→设置持久化→冷启动回读。
/// 任一步骤不满足都会打印 [QaFlow] FAIL，并以退出码 1 结束；全部通过退出码为 0。
/// 可选 --qa-shots=D:/path 在窗口模式下保存关键页面截图。
/// </summary>
public sealed partial class GameRoot
{
    private string _qaFlow = "";
    private string _qaShots = "";
    private int _qaPasses;
    private int _qaFailures;
    private readonly List<string> _qaFailureLabels = new();
    private bool _qaMouseEntered;

    private void ParseQaArgs(string[] args)
    {
        string Val(string prefix)
        {
            foreach (string a in args)
                if (a.StartsWith(prefix, StringComparison.Ordinal)) return a[prefix.Length..];
            return "";
        }
        _qaFlow = Val("--qa-flow=").Trim().ToLowerInvariant();
        _qaShots = Val("--qa-shots=").Trim();
    }

    private void BeginQaFlowIfRequested()
    {
        if (string.IsNullOrEmpty(_qaFlow)) return;
        RunQaFlowAsync(_qaFlow);
    }

    private async void RunQaFlowAsync(string flow)
    {
        try
        {
            if (flow == "full") await QaRunFullAsync();
            else if (flow == "pause-hud") await QaRunPauseHudAsync();
            else if (flow == "modes") await QaRunModesAsync();
            else if (flow == "ai-grid") await QaAiGridAsync();
            else if (flow == "gallery") await QaRunGalleryAsync();
            else if (flow == "gallery-race")
            {
                await QaRunGalleryAsync();
                SelectVehicle(5);
                await QaPressKey(Key.Enter);
                bool ready = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
                QaCheck(ready && _world != null && _raceVehicle != null && _selectedVehicle.Id == GameData.DefaultGarageIds[5],
                    "gallery-to-race", _selectedVehicle.Id);
                QaCapture("gallery-race");
            }
            else if (flow == "verify-profile") await QaRunVerifyProfileAsync();
            else if (flow == "collision-recovery") await QaRunCollisionRecoveryAsync();
            else if (flow == "quit-smoke")
            {
                await QaRunQuitSmokeAsync();
                return;
            }
            else QaFail($"unknown-flow-{flow}");
        }
        catch (Exception ex)
        {
            QaFail($"exception-{ex.GetType().Name}-{ex.Message}");
            GD.PrintErr($"[QaFlow] exception {ex}");
        }
        int exit = _qaFailures == 0 && _qaPasses > 0 ? 0 : 1;
        GD.Print($"[QaFlow] RESULT {(exit == 0 ? "PASS" : "FAIL")} flow={flow} pass={_qaPasses} fail={_qaFailures}" +
                 (_qaFailureLabels.Count == 0 ? "" : " failed=" + string.Join(",", _qaFailureLabels)));
        GetTree().Quit(exit);
    }

    private void QaCheck(bool condition, string label, string detail = "")
    {
        if (condition)
        {
            _qaPasses++;
            GD.Print($"[QaFlow] PASS {label}{(detail.Length > 0 ? " · " + detail : "")}");
        }
        else
        {
            _qaFailures++;
            _qaFailureLabels.Add(label);
            GD.Print($"[QaFlow] FAIL {label}{(detail.Length > 0 ? " · " + detail : "")}");
        }
    }

    private void QaFail(string label) => QaCheck(false, label);

    private async Task QaRunModesAsync()
    {
        if (!ModesVisible) ReturnToModes(true);
        QaCheck(ModesVisible && !_lobbyUi.Visible, "opening-visible");
        await QaPressKey(Key.Space);
        await QaWaitFrames(3);
        QaCheck(ModesVisible && _screen == RootScreen.Lobby && _fadePhase == 0, "skip-opening-stays-in-menu");
        QaCapture("modes-home");

        await QaPressKey(Key.Key1);
        await QaWaitFrames(2);
        QaCheck(_modePicker!.ChoosingWorld,"world-split");
        _modePicker.Activate(0);
        await QaWaitFrames(2);
        QaCheck(!ModesVisible && _lobbyUi.Visible && _worldStrip.IsVisibleInTree() && !_classicStrip.Visible
            && _selectedTrack.Id == "geneva" && _worldWeather.All(button => button.IsVisibleInTree()), "world-geneva-weather");
        QaCapture("modes-world");
        await QaPressKey(Key.Right);
        QaCheck(_selectedTrack.Id=="geneva","world-keyboard-locked");
        OpenDestinations();
        TrackDef nextWorld = GameData.Tracks.Skip(ClassicCount + 1).FirstOrDefault() ?? GameData.Track("geneva");
        _modePicker.Activate(nextWorld.Id=="geneva"?0:1);
        QaCheck(_selectedTrack == nextWorld, "world-city-cycle", _selectedTrack.Id);
        await QaPressKey(Key.Key6);
        QaCheck(_selectedTrack == nextWorld, "world-stays-out-of-classic");
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_lobbyUi.Visible, "world-back");

        await QaPressKey(Key.Key2);
        await QaWaitFrames(2);
        QaCheck(!ModesVisible && _classicStrip.IsVisibleInTree() && !_worldStrip.Visible
            && !_selectedTrack.IsWorld && _dTrackButtons.Count(b => b.IsVisibleInTree()) == ClassicCount,
            "classic-cards-only");
        QaCheckLobbyLayout();
        QaCapture("modes-classic");
        await QaPressKey(Key.Key1);
        await QaPressKey(Key.Left);
        QaCheck(_selectedTrack.Id == "workshop", "classic-wrap-to-workshop");
        await QaPressKey(Key.Right);
        QaCheck(_selectedTrack == GameData.Tracks[0], "classic-wrap-to-first");
        await QaPressKey(Key.G);
        await QaPressKey(Key.Escape);
        QaCheck(!ModesVisible && !_galleryOpen && _classicStrip.IsVisibleInTree(), "garage-gallery-back");
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_lobbyUi.Visible, "classic-back");

        await QaPressKey(Key.Key3);
        await QaWaitFrames(2);
        QaCheck(!ModesVisible && !_lobbyUi.Visible && _networkPanel.IsVisibleInTree(), "online-panel");
        QaCapture("modes-online");
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_networkScrim.Visible && !_network.Active, "online-back");

        await QaPressKey(Key.G);
        await QaWaitFrames(2);
        QaCheck(!ModesVisible && _galleryOpen && _galleryScrim?.IsVisibleInTree() == true, "mode-gallery");
        QaCapture("modes-gallery");
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_galleryOpen && !_galleryFromModes, "mode-gallery-back");

        await QaPressKey(Key.Key5);
        await QaWaitFrames(2);
        QaCheck(ModesVisible && !_lobbyUi.Visible && _modePicker!.ChoosingWorkshop, "workshop-source-picker");
        QaCapture("modes-workshop");
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_modePicker!.ChoosingWorkshop, "workshop-picker-back");
        await QaWorkshopSourceAsync(Key.Key1, "workshop");
        await QaWorkshopSourceAsync(Key.Key2, "geneva");
        await QaWorkshopSourceAsync(Key.Key3, "hongkong");
        await QaPressKey(Key.Key2);
        await QaPressKey(Key.Key5);
        QaCheck(_classicStrip.IsVisibleInTree() && _selectedTrack == GameData.Track("workshop") && !_selectedTrack.IsWorld,
            "workshop-classic-entry-restored");
        await QaPressKey(Key.Escape);
    }

    private async Task QaWorkshopSourceAsync(Key shortcut, string layout)
    {
        await QaPressKey(Key.R);
        await QaPressKey(shortcut);
        bool city = layout != "workshop";
        if (city && !RuntimeAssets.Exists($"res://assets/models/{layout}/routes/01.path"))
        {
            QaCheck(ModesVisible && _modePicker!.ChoosingWorkshop, $"workshop-{layout}-unavailable");
            await QaPressKey(Key.Escape);
            return;
        }
        await QaWaitFrames(2);
        QaCheck(!ModesVisible && _lobbyUi.Visible && _selectedTrack.Id == "workshop" && _selectedTrack.Layout == layout
            && _worldStrip.IsVisibleInTree() == city && _classicStrip.IsVisibleInTree() != city,
            $"workshop-source-{layout}", $"{_selectedTrack.Id} / {_selectedTrack.Layout}");
        if (city)
        {
            string cityName = layout == "geneva" ? "日内瓦" : "香港";
            QaCheck(_worldWeather.All(button => button.IsVisibleInTree()) && !_worldCity.Disabled
                && _worldCity.Text.Contains(cityName) && QaTrackModeText.Contains(cityName), $"workshop-weather-{layout}");
        }
        QaCapture($"modes-workshop-{layout}");
        int seed = _selectedTrack.Seed;
        if (city && !string.IsNullOrEmpty(OS.GetEnvironment("APEX_PROFILE_PATH")))
        {
            int weather = _weatherVariant;
            await QaPressKey(Key.Q);
            QaCheck(_weatherVariant == (weather + 1) % _worldWeather.Length && _selectedTrack.Seed == seed,
                $"workshop-weather-change-{layout}");
            SelectWeatherSetting(weather);
        }
        await QaPressKey(Key.R);
        QaCheck(_selectedTrack.Id == "workshop" && _selectedTrack.Layout == layout && _selectedTrack.Seed != seed
            && QaRouteMetaText.Contains($"{_selectedTrack.Seed % 100000:0000}") && QaRouteMetaText.Contains("R 重掷")
            && (!city || _worldHint.Text.Contains(_selectedTrack.LengthText)), $"workshop-reroll-{layout}",
            $"seed={seed}->{_selectedTrack.Seed} route={_selectedTrack.LengthText}");
        if (city)
        {
            seed = _selectedTrack.Seed;
            _worldCity.EmitSignal(Button.SignalName.Pressed);
            QaCheck(_selectedTrack.Layout == layout && _selectedTrack.Id == "workshop" && _selectedTrack.Seed != seed,
                $"workshop-reroll-button-{layout}");
        }
        await QaPressKey(Key.Escape);
        QaCheck(ModesVisible && !_lobbyUi.Visible && !_modePicker!.ChoosingWorkshop, $"workshop-back-{layout}");
    }

    private async Task QaRunCollisionRecoveryAsync()
    {
        await QaWaitFrames(6);
        if (_screen != RootScreen.Racing || _physics == null || _opponent == null || _raceVehicle == null)
        {
            QaFail("collision-scene-ready");
            return;
        }
        _autoDrive = false;
        Vector3 tangent = _opponent.Physics.Proj.Tangent;
        tangent.Y = 0f;
        tangent = tangent.Normalized();
        Vector3 side = new(tangent.Z, 0f, -tangent.X);
        float lane = _opponent.Physics.Proj.Lateral;
        _physics.ResetAt(_opponent.Physics.Proj.S, refuel: true, lane + 1.55f);
        _physics.Velocity = tangent * 22f - side * 12f;
        _opponent.Physics.Velocity = tangent * 20f;
        _raceVehicle.Sync(_physics, 0.016f);
        _opponent.Visual.Sync(_opponent.Physics, 0.016f);
        await QaWaitFrames(2);
        QaCheck(_physics.VehicleHits > 0 && _opponent.Physics.VehicleHits > 0, "rendered-mutual-collision", $"hits={_physics.VehicleHits}/{_opponent.Physics.VehicleHits}");
        QaCheck(_opponent.IsRecovering && _opponent.RecoveryCount > 0, "rendered-recovery-started", $"count={_opponent.RecoveryCount}");
        QaCapture("ai-collision-contact");
        float recoveryStartedAt = _raceTime;
        bool recovered = await QaWaitUntil(() => !_opponent.IsRecovering, 600);
        float heading = Mathf.Wrap(Mathf.Atan2(_opponent.Physics.Proj.Tangent.X, _opponent.Physics.Proj.Tangent.Z) - _opponent.Physics.Yaw, -Mathf.Pi, Mathf.Pi);
        QaCheck(recovered && Mathf.Abs(heading) < 0.25f && Mathf.Abs(_opponent.Physics.Proj.Lateral - lane) < 1.8f,
            "rendered-recovery-complete", $"seconds={_raceTime - recoveryStartedAt:0.00} heading={heading:0.000}");
        QaCapture("ai-collision-recovered");
        float raceS = _opponent.RaceS;
        await QaWaitFrames(180);
        QaCheck(_opponent.RaceS > raceS + 20f && !_opponent.Physics.Offroad, "rendered-race-continues",
            $"advanced={_opponent.RaceS - raceS:0.0}m offroad={_opponent.Physics.Offroad}");
        QaCapture("ai-collision-continues");
    }

    private async Task QaWaitFrames(int frames)
    {
        for (int i = 0; i < frames; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task<bool> QaWaitUntil(Func<bool> condition, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++)
        {
            if (condition()) return true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return condition();
    }

    private async Task QaPressKey(Key code)
    {
        _UnhandledInput(new InputEventKey { Keycode = code, PhysicalKeycode = code, Pressed = true });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _UnhandledInput(new InputEventKey { Keycode = code, PhysicalKeycode = code, Pressed = false });
    }

    private async Task QaClickControl(Control control, float xRatio = 0.5f)
    {
        Viewport viewport = control.GetViewport();
        Vector2 point = control.GetGlobalTransformWithCanvas() * new Vector2(control.Size.X * xRatio, control.Size.Y * 0.5f);
        if (!_qaMouseEntered)
        {
            viewport.NotifyMouseEntered();
            _qaMouseEntered = true;
        }
        using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        viewport.PushInput(motion, true);
        foreach (bool pressed in new[] { true, false })
        {
            using var click = new InputEventMouseButton
            {
                Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                Pressed = pressed, ButtonMask = pressed ? MouseButtonMask.Left : 0,
            };
            viewport.PushInput(click, true);
        }
        await QaWaitFrames(2);
    }

    private void QaCapture(string name)
    {
        if (string.IsNullOrEmpty(_qaShots)) return;
        if (DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            Directory.CreateDirectory(_qaShots);
            string path = Path.Combine(_qaShots, name + ".png");
            Image image = GetViewport().GetTexture().GetImage();
            Error err = image.SavePng(path);
            GD.Print($"[QaFlow] shot {name} err={err} path={path}");
        }
        catch (Exception ex)
        {
            GD.Print($"[QaFlow] shot {name} skipped: {ex.Message}");
        }
    }

    private void QaCheckLobbyLayout()
    {
        Button? galleryEntry = _lobbyUi.FindChild("GalleryEntryButton", true, false) as Button;
        Button? modesEntry = _lobbyUi.GetChildren().OfType<Button>().FirstOrDefault(b => b.Text.Contains("模式选择"));
        Button? settingsEntry = _lobbyUi.FindChild("SettingsEntryButton", true, false) as Button;
        bool topEntriesPresent = galleryEntry != null && modesEntry != null && settingsEntry != null;
        QaCheck(topEntriesPresent && _lobbyUi.FindChild("NetworkEntryButton", true, false) == null,
            "top-navigation-has-gallery-modes-settings");
        if (topEntriesPresent)
        {
            Rect2 g = galleryEntry!.GetGlobalRect();
            Rect2 n = modesEntry!.GetGlobalRect();
            Rect2 s = settingsEntry!.GetGlobalRect();
            bool clear = !g.Intersects(n) && !n.Intersects(s) && !g.Intersects(s);
            bool inDock = g.Position.Y >= 12f && g.End.Y <= 75f && s.End.X <= 1580f && n.End.Y <= 75f;
            QaCheck(clear && inDock && g.End.X <= 1266f && n.Position.X >= 1270f,
                "top-navigation-gallery-independent-and-clear",
                $"gallery=({g.Position.X:0},{g.Position.Y:0} {g.Size.X:0}x{g.Size.Y:0}) " +
                $"modes=({n.Position.X:0},{n.Position.Y:0} {n.Size.X:0}x{n.Size.Y:0})");
        }
        var rects = new List<Rect2>();
        int trackCount = QaTrackCardCount;
        for (int i = 0; i < trackCount; i++)
        {
            if (!QaTrackButton(i).IsVisibleInTree()) continue;
            Rect2 r = QaTrackButton(i).GetGlobalRect();
            rects.Add(r);
            bool inside = r.Position.X >= -0.5f && r.Position.Y >= -0.5f && r.End.X <= 1601f && r.End.Y <= 901f;
            QaCheck(inside, $"card-{i + 1}-inside-viewport", $"rect=({r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0})");
        }
        string overlaps = "";
        for (int i = 0; i < rects.Count; i++)
        for (int j = i + 1; j < rects.Count; j++)
            if (rects[i].Intersects(rects[j])) overlaps += $" {i + 1}x{j + 1}";
        QaCheck(overlaps.Length == 0, "track-cards-no-overlap", overlaps);
        Button? startBtn = QaStartButton();
        if (startBtn != null)
        {
            Rect2 start = startBtn.GetGlobalRect();
            bool hitsStart = false;
            foreach (Rect2 r in rects) if (r.Intersects(start)) hitsStart = true;
            QaCheck(!hitsStart, "track-cards-clear-of-start-button", $"start=({start.Position.X:0},{start.Position.Y:0} {start.Size.X:0}x{start.Size.Y:0})");
        }

        int vehicleCount = QaVehicleCardCount;
        var vehicleRects = new List<Rect2>();
        for (int i = 0; i < vehicleCount; i++)
        {
            Rect2 r = QaVehicleButton(i).GetGlobalRect();
            vehicleRects.Add(r);
            bool inside = r.Position.X >= 1227f && r.End.X <= 1566f && r.Position.Y >= 125f && r.End.Y <= 352f;
            QaCheck(inside, $"vehicle-row-{i + 1}-inside-garage",
                $"rect=({r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0})");
        }
        string vehicleOverlaps = "";
        for (int i = 0; i < vehicleRects.Count; i++)
        for (int j = i + 1; j < vehicleRects.Count; j++)
            if (vehicleRects[i].Intersects(vehicleRects[j])) vehicleOverlaps += $" {i + 1}x{j + 1}";
        QaCheck(vehicleOverlaps.Length == 0, "vehicle-rows-no-overlap", vehicleOverlaps);
        if (startBtn != null)
        {
            Rect2 start = startBtn.GetGlobalRect();
            bool hitsStart = false;
            foreach (Rect2 r in vehicleRects) if (r.Intersects(start)) hitsStart = true;
            QaCheck(!hitsStart, "vehicle-rows-clear-of-start-button");
        }
    }

    private int QaTrackCardCount => _dTrackButtons.Count > 0 ? _dTrackButtons.Count : _trackCards.Count;
    private int QaVehicleCardCount => _dVehicleButtons.Count > 0 ? _dVehicleButtons.Count : _vehicleCards.Count;

    private Button QaTrackButton(int index) =>
        _dTrackButtons.Count > index ? _dTrackButtons[index] : _trackCards[index].Button;

    private Button QaVehicleButton(int index) =>
        _dVehicleButtons.Count > index ? _dVehicleButtons[index] : _vehicleCards[index].Button;

    private Button? QaStartButton()
    {
        if (_dStartBtn != null) return _dStartBtn;
        if (_startBtn != null) return _startBtn;
        return null;
    }

    private string QaTrackNameText => _dTrackName != null ? _dTrackName.Text : (_lblTrackName != null ? _lblTrackName.Text : "");
    private string QaTrackDescText => _dTrackDesc != null ? _dTrackDesc.Text : (_lblTrackDesc != null ? _lblTrackDesc.Text : "");
    private string QaTrackModeText => _dTrackMode != null ? _dTrackMode.Text : (_lblTrackBadge != null ? _lblTrackBadge.Text : "");
    private string QaRouteMetaText => _dRouteMeta != null ? _dRouteMeta.Text : (_lblTrackPreviewHint != null ? _lblTrackPreviewHint.Text : "");
    private string QaVehicleNameText => _dVehicleName != null ? _dVehicleName.Text : (_lblVehName != null ? _lblVehName.Text : "");
    private string QaPbRecordText => _dPbRecord != null ? _dPbRecord.Text : (_lblPbHome != null ? _lblPbHome.Text : "");
    private string QaPbSummaryText => _dPbSummary != null ? _dPbSummary.Text : (_lblPbSummary != null ? _lblPbSummary.Text : "");

    private string QaTrackTagsText()
    {
        if (_dTags != null)
        {
            string[]? tags = QaPrivateField<string[]>(_dTags, "_tags");
            return tags == null ? "" : string.Join("|", tags);
        }
        return _lblTrackTags != null ? _lblTrackTags.Text : "";
    }

    private (TrackDef? Def, string Best, string Caption, bool Selected) QaTrackCardState(int index)
    {
        if (_dTrackPaints.Count > index)
        {
            LobbyTrackCardPaint paint = _dTrackPaints[index];
            return (
                QaPrivateField<TrackDef>(paint, "_def"),
                QaPrivateField<string>(paint, "_best") ?? "",
                QaPrivateField<string>(paint, "_bestCaption") ?? "",
                QaPrivateBool(paint, "_selected"));
        }
        if (_trackCards.Count > index)
            return (GameData.Tracks[index], _trackCards[index].Best.Text, "PB", true);
        return (null, "", "", false);
    }

    private static T? QaPrivateField<T>(object instance, string name) where T : class
    {
        FieldInfo? field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(instance) as T;
    }

    private static bool QaPrivateBool(object instance, string name)
    {
        FieldInfo? field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        object? value = field?.GetValue(instance);
        return value is bool flag && flag;
    }

    private async Task QaRunFullAsync()
    {
        await QaWaitFrames(4);
        QaCheck(_screen == RootScreen.Lobby, "boot-into-lobby", $"screen={_screen}");
        QaCheck(_lobbyUi.Visible && _lobbyRoot != null && !_hud.Visible, "lobby-visible");
        QaCheck(ClassicCount == 5 && GameData.Tracks[ClassicCount].Id == "geneva"
                && GameData.Tracks.Skip(ClassicCount).All(track => track.IsWorld) && GameData.Vehicles.Length == 21
                && GameData.AllVehicles.Length == 22 && GameData.DefaultGarageIds.Length == 6
                && GameData.GarageSlotCount == 6, "catalog-counts",
            $"tracks={GameData.Tracks.Length} vehicles={GameData.Vehicles.Length} all={GameData.AllVehicles.Length}");
        QaCheck(QaTrackCardCount == GameData.Tracks.Length && QaVehicleCardCount == 6, "ui-card-counts",
            $"trackCards={QaTrackCardCount}(design={_dTrackButtons.Count}/legacy={_trackCards.Count}) " +
            $"vehicleCards={QaVehicleCardCount}(design={_dVehicleButtons.Count}/legacy={_vehicleCards.Count})");
        QaCheckLobbyLayout();
        await QaWaitFrames(3);
        QaCapture("01-lobby-initial");

        await QaRunGalleryAsync();
        await QaContinueFullAsync();
    }

    private async Task QaRunPauseHudAsync()
    {
        bool ready = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0
            && _world != null && _physics != null, 900);
        QaCheck(ready, "pause-hud-race-ready", $"screen={_screen} fade={_fadePhase}");
        if (!ready || _physics == null) return;

        _autoDrive = true;
        _autoNitro = true;
        _timeScale = 8f;
        _soloLaunchCounting = false;
        _soloLaunchGoRemaining = 0f;
        _networkOverlay?.HideSolo();
        VehiclePhysics phys = _physics;
        bool moving = await QaWaitUntil(() => _raceTime > 0.05f && phys.Proj.S > 1f, 300);
        QaCheck(moving, "pause-hud-race-running", $"t={_raceTime:0.00}s s={phys.Proj.S:0.0}m");
        await QaWaitFrames(2);
        bool online = NetworkRacing;

        Rect2 gear = _hudPauseButton.GetGlobalRect();
        Rect2 timer = _hudTime.GetParent<Control>().GetGlobalRect();
        Rect2 map = _minimap.GetGlobalRect();
        QaCheck(_hud.Visible && _hudPauseButton.IsVisibleInTree() && _hudPauseButton.Size == new Vector2(48, 48)
                && _hud.GetGlobalRect().Encloses(gear) && !gear.Intersects(timer) && !gear.Intersects(map),
            "pause-hud-gear-visible-and-clear", $"gear={gear} timer={timer} map={map}");
        QaCapture("pause-hud-gear");

        int initialTrack = _gameMusic.SelectedTrackIndex;
        await QaClickControl(_hudPauseButton);
        bool menuOpened = _pausePanel.IsVisibleInTree() && !_settingsOpen && !_hudPauseButton.IsVisibleInTree()
                          && !_pausePanel.GetGlobalRect().Intersects(timer)
                          && !_pausePanel.GetGlobalRect().Intersects(map);
        if (online)
            QaCheck(menuOpened && !_paused && _pauseTitle.Text == "ONLINE MENU" && _pauseRestartButton.Disabled,
                "pause-hud-online-menu-keeps-race-running",
                $"paused={_paused} panel={_pausePanel.Visible} title={_pauseTitle.Text} restartDisabled={_pauseRestartButton.Disabled}");
        else
            QaCheck(menuOpened && _paused, "pause-hud-gear-opens-menu",
                $"paused={_paused} panel={_pausePanel.Visible} gear={_hudPauseButton.Visible}");
        if (!_pausePanel.Visible || (online ? _paused : !_paused)) return;
        float pauseT = _raceTime;
        float pauseS = phys.Proj.S;

        Button nextTrack = (Button)_pausePanel.FindChild("PauseNextTrackButton", true, false);
        Button previousTrack = (Button)_pausePanel.FindChild("PausePreviousTrackButton", true, false);
        await QaClickControl(nextTrack);
        int nextIndex = GameMusic.NormalizeTrackIndex(initialTrack + 1);
        QaCheck(_gameMusic.TrackIndex == nextIndex && PlayerProfile.SelectedMusicTrack == nextIndex
                && _gameMusic.IsPlaying && _pauseTrackTitle.Text == GameMusic.Tracks[nextIndex].Title,
            "pause-hud-next-track", _gameMusic.StatusSummary);
        await QaClickControl(previousTrack);
        QaCheck(_gameMusic.TrackIndex == initialTrack && PlayerProfile.SelectedMusicTrack == initialTrack
                && _gameMusic.IsPlaying && _pauseTrackTitle.Text == GameMusic.Tracks[initialTrack].Title,
            "pause-hud-previous-track", _gameMusic.StatusSummary);

        await QaClickControl(_pauseMusicToggle);
        QaCheck(!_gameMusic.Enabled && !_gameMusic.IsPlaying && !PlayerProfile.MusicEnabled
                && _pauseMusicToggle.Text == "音乐关闭", "pause-hud-music-off", _gameMusic.StatusSummary);
        await QaClickControl(_pauseMusicToggle);
        QaCheck(_gameMusic.Enabled && _gameMusic.IsPlaying && PlayerProfile.MusicEnabled
                && _pauseMusicToggle.Text == "音乐开启", "pause-hud-music-on", _gameMusic.StatusSummary);

        await QaClickControl(_pauseMasterVolumeSlider, 0.35f);
        await QaClickControl(_pauseMusicVolumeSlider, 0.80f);
        float master = (float)_pauseMasterVolumeSlider.Value / 100f;
        float music = (float)_pauseMusicVolumeSlider.Value / 100f;
        QaCheck(MathF.Abs(master - 0.35f) < 0.06f && MathF.Abs(PlayerProfile.MasterVolume - master) < 0.001f
                && MathF.Abs(_audio.MasterVolume - master) < 0.001f
                && MathF.Abs(_gameMusic.MasterVolume - master) < 0.001f,
            "pause-hud-master-volume", $"slider={master} profile={PlayerProfile.MasterVolume} audio={_audio.MasterVolume}");
        QaCheck(MathF.Abs(music - 0.80f) < 0.06f && MathF.Abs(PlayerProfile.MusicVolume - music) < 0.001f
                && MathF.Abs(_gameMusic.MusicVolume - music) < 0.001f && _pausePanel.Visible && !_settingsOpen,
            "pause-hud-music-volume", $"slider={music} profile={PlayerProfile.MusicVolume} music={_gameMusic.MusicVolume}");
        if (online)
        {
            bool keptRunning = await QaWaitUntil(() => _raceTime > pauseT + 0.05f, 180);
            QaCheck(keptRunning && !_paused && _pausePanel.Visible && !_hudPauseButton.IsVisibleInTree(),
                "pause-hud-online-menu-race-keeps-ticking", $"dt={_raceTime - pauseT:0.000} paused={_paused}");
        }
        else
        {
            await QaWaitFrames(6);
            QaCheck(MathF.Abs(_raceTime - pauseT) < 1e-4f && MathF.Abs(phys.Proj.S - pauseS) < 1e-3f
                    && !_hudPauseButton.IsVisibleInTree(),
                "pause-hud-menu-freezes-time-and-car", $"dt={_raceTime - pauseT:0.0000} ds={phys.Proj.S - pauseS:0.0000}");
        }
        QaCapture("pause-hud-menu");

        OpenSettings(true);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _settingsScrim.Visible && !_pausePanel.Visible && _paused != online
                && _volumeSlider.Value == _pauseMasterVolumeSlider.Value
                && _musicVolumeSlider.Value == _pauseMusicVolumeSlider.Value
                && _lblMusicInfo.Text.Contains(GameMusic.Tracks[initialTrack].Title),
            "pause-hud-settings-stay-in-sync");
        _volumeSlider.Value = 60;
        _musicVolumeSlider.Value = 72;
        await QaWaitFrames(2);
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        QaCheck(!_settingsOpen && _paused != online && _pausePanel.Visible
                && _pauseMasterVolumeSlider.Value == 60 && _pauseMusicVolumeSlider.Value == 72
                && _pauseMasterVolumeValue.Text == "60%" && _pauseMusicVolumeValue.Text == "72%",
            "pause-hud-settings-values-return", $"master={_pauseMasterVolumeSlider.Value} music={_pauseMusicVolumeSlider.Value}");

        await QaClickControl((Button)_pausePanel.FindChild("PauseResumeButton", true, false));
        float resumeT = _raceTime;
        bool resumed = await QaWaitUntil(() => !_pausePanel.Visible && _hudPauseButton.IsVisibleInTree()
            && _raceTime > resumeT + 0.03f, 180);
        QaCheck(!_paused && resumed,
            "pause-hud-resume-restarts-clock", $"{resumeT:0.00}->{_raceTime:0.00}");
    }

    private async Task QaAiGridAsync()
    {
        if (string.IsNullOrEmpty(OS.GetEnvironment("APEX_PROFILE_PATH")))
            throw new InvalidOperationException("AI grid QA needs a separate profile");
        await QaWaitFrames(3);
        await QaPressKey(Key.O);
        void Scroll(SettingsWheelSelector wheel, int target)
        {
            using var input = new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true };
            for (int step = 0; wheel.SelectedIndex != target && step <= GameData.AllVehicles.Length; step++)
                wheel._GuiInput(input);
            QaCheck(wheel.SelectedIndex == target, $"wheel-{wheel.Name}-{target}");
        }
        Scroll(_aiCountWheel, 3);
        string[] cars = { "mclaren-720s", "mclaren-720s", "porsche-911-gt3" };
        string[] styles = { AiStrategies.Attack, AiStrategies.Pace, AiStrategies.Attack };
        for (int slot = 0; slot < 3; slot++)
        {
            Scroll(_aiVehicleWheels[slot], 1 + Array.FindIndex(AiVehicleDeck, vehicle => vehicle.Id == cars[slot]));
            Scroll(_aiStrategyWheels[slot], 1 + Array.IndexOf(AiStrategies.Ids, styles[slot]));
        }
        Scroll(_aiCountWheel, 0);
        QaCheck(AiCompanionRoster.Build(PlayerProfile.AiCompanionCount, _selectedVehicle.Id).Count == 0, "ai-disabled");
        Scroll(_aiCountWheel, 3);
        await QaWaitFrames(12);
        QaCapture("ai-settings");
        CloseSettings();
        QaCheck(AiTrafficAdvisor.RunSelfTestProbe().Contains("PASS"), "ai-traffic");
        await QaPressKey(Key.Enter);
        bool ready = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
        QaCheck(ready && SoloOpponentCount == 3, "ai-grid-ready");
        if (!ready || SoloOpponentCount != 3) return;
        for (int slot = 0; slot < 3; slot++)
        {
            RaceOpponent driver = SoloOpponentAt(slot);
            QaCheck(driver.Physics.Def.Id == cars[slot] && driver.Profile?.StrategyId == styles[slot], $"ai-match-{slot}");
        }
        QaCheck(await QaWaitUntil(() => _raceTime >= 8f, 1800), "ai-start");
        for (int slot = 0; slot < 3; slot++)
        {
            RaceOpponent driver = SoloOpponentAt(slot);
            QaCheck(driver.RaceS > 60f, $"ai-moving-{slot}", $"{driver.RaceS:0}m {driver.Physics.SpeedKph:0}km/h");
        }
        QaCapture("ai-race");
    }

    private async Task QaRunGalleryAsync()
    {
        await QaWaitFrames(3);
        await QaPressKey(Key.G);
        await QaWaitFrames(2);
        QaCheck(_galleryOpen && _galleryScrim != null && _galleryScrim.Visible, "gallery-open-hotkey-g");
        QaCheck(_galleryVehicleButtons.Count == GameData.AllVehicles.Length
                && _gallerySlotButtons.Count == GallerySlotCount,
            "gallery-full-catalog-and-six-slots",
            $"cars={_galleryVehicleButtons.Count} slots={_gallerySlotButtons.Count}");
        QaCheck(SelectedGarageCount == 6 && !_galleryDone.Disabled, "gallery-current-six");
        QaCheck(_galleryVehicleButtons.All(button =>
            button.GetChildren().OfType<TextureRect>().Any(thumb => thumb.Texture != null &&
                new Rect2(Vector2.Zero, button.Size).Encloses(thumb.GetRect()))),
            "gallery-thumbnails-loaded-and-contained");
        QaCheck(_galleryScroll != null && _galleryListHost != null
                && _galleryListHost.CustomMinimumSize.Y > _galleryScroll.Size.Y + 100f,
            "gallery-catalog-scrollable",
            $"content={_galleryListHost?.CustomMinimumSize.Y ?? 0:0} viewport={_galleryScroll?.Size.Y ?? 0:0}");
        if (_galleryScroll != null)
        {
            _galleryScroll.ScrollVertical = 360;
            await QaWaitFrames(1);
            QaCheck(_galleryScroll.ScrollVertical > 100, "gallery-mouse-scroll-range", $"{_galleryScroll.ScrollVertical}");
            _galleryScroll.ScrollVertical = 0;
        }
        VehicleDef[] galleryDefaultDeck = HomeGarageDeck();
        bool defaultGarageOk = galleryDefaultDeck.Length == 6;
        for (int i = 0; i < galleryDefaultDeck.Length; i++)
        {
            if (galleryDefaultDeck[i].Id != GameData.DefaultGarageIds[i]) defaultGarageOk = false;
        }
        QaCheck(defaultGarageOk && galleryDefaultDeck.All(v => v.Id != GameData.HiddenVehicle.Id),
            "gallery-default-six-excludes-hidden", string.Join(",", galleryDefaultDeck.Select(v => v.Id)));
        QaCapture("01a-auto-gallery");
        _galleryDraft.Clear();
        ToggleGalleryVehicle(GameData.HiddenVehicle);
        QaCheck(SelectedGarageCount == 1, "gallery-p1-open");
        ToggleGalleryVehicle(GameData.HiddenVehicle);
        _galleryVehicleButtons[0].EmitSignal(BaseButton.SignalName.Pressed);
        QaCheck(SelectedGarageCount == 1, "gallery-card-select");
        _galleryVehicleButtons[0].EmitSignal(BaseButton.SignalName.Pressed);
        QaCheck(SelectedGarageCount == 0, "gallery-card-deselect");
        string[] lineup = GameData.DefaultGarageIds.Reverse().ToArray();
        foreach (string id in lineup.Take(5)) ToggleGalleryVehicle(GameData.Vehicle(id));
        ConfirmGallery();
        QaCheck(_galleryOpen && _galleryDone.Disabled && SelectedGarageCount == 5, "gallery-five-cannot-commit");
        ToggleGalleryVehicle(GameData.Vehicle(lineup[5]));
        ToggleGalleryVehicle(GameData.Vehicle("lamborghini-aventador-svj"));
        QaCheck(!_galleryDone.Disabled && _galleryDraft.Select(vehicle => vehicle.Id).SequenceEqual(lineup), "gallery-six-limit");
        await QaWaitFrames(2);
        QaCapture("01a-auto-gallery-edited");
        await QaPressKey(Key.Enter);
        QaCheck(!_galleryOpen && _selectedVehicle.Id == lineup[0] && QaVehicleCardCount == 6 &&
            HomeGarageDeck().Select(vehicle => vehicle.Id).SequenceEqual(lineup), "gallery-confirm-ordered");
        await QaPressKey(Key.G);
        QaCheck(SelectedGarageCount == 6, "gallery-reopen-current");
        ToggleGalleryVehicle(GameData.Vehicle(lineup[1]));
        await QaPressKey(Key.Escape);
        QaCheck(!_galleryOpen && HomeGarageDeck().Select(vehicle => vehicle.Id).SequenceEqual(lineup), "gallery-esc-preserves-home");
        OpenGallery();
        _galleryDraft.Clear();
        foreach (string id in GameData.DefaultGarageIds) ToggleGalleryVehicle(GameData.Vehicle(id));
        ConfirmGallery();
        await QaWaitFrames(1);
    }

    private async Task QaContinueFullAsync()
    {

        // ---- 赛道卡逐个切换，检查大厅标题/说明/标签同步 ----
        for (int i = 0; i < GameData.Tracks.Length; i++)
        {
            SelectTrack(i);
            await QaWaitFrames(1);
            TrackDef d = GameData.Tracks[i];
            QaCheck(_selectedTrack.Id == d.Id && QaTrackNameText == d.Name, $"select-track-{i + 1}-{d.Id}", $"name={QaTrackNameText}");
            QaCheck(!string.IsNullOrWhiteSpace(QaTrackDescText), $"track-desc-{d.Id}");
        }

        // ---- 创意工坊：动态信息、R 重掷、数字键 5、连续重掷路线有效性 ----
        SelectTrack(Array.FindIndex(GameData.Tracks, t => t.Id == "workshop"));
        await QaWaitFrames(1);
        TrackDef w = GameData.Track("workshop");
        string themeLabel = GameData.ThemeLabel(w.Theme);
        QaCheck(_selectedTrack.Id == "workshop" && QaTrackNameText == w.Name, "workshop-selected", $"seed={w.Seed} theme={w.Theme} name=\"{w.Name}\"");
        string tagsText = QaTrackTagsText();
        QaCheck(QaTrackModeText.Contains(themeLabel) && tagsText.Contains(themeLabel), "workshop-lobby-sync",
            $"mode=\"{QaTrackModeText}\" tags=\"{tagsText}\"");
        QaCheck(QaRouteMetaText.Contains("SEED") && QaTrackDescText.Contains("重掷"), "workshop-hints", QaRouteMetaText);
        var wCard = QaTrackCardState(ClassicCount - 1);
        QaCheck(wCard.Def == w && wCard.Selected && wCard.Def?.ShortName == w.ShortName, "workshop-card-sync",
            $"def={wCard.Def?.ShortName ?? "null"} selected={wCard.Selected} best={wCard.Best}");
        int seedA = w.Seed;
        TrackTheme themeA = w.Theme;
        string nameA = w.Name;
        await QaPressKey(Key.R);
        await QaWaitFrames(1);
        QaCheck(w.Seed != seedA && w.Theme != themeA, "workshop-reroll-key-r",
            $"seed {seedA}->{w.Seed} theme {themeA}->{w.Theme} name \"{nameA}\"->\"{w.Name}\"");
        var wCardAfter = QaTrackCardState(ClassicCount - 1);
        QaCheck(QaTrackNameText == w.Name && wCardAfter.Def == w && wCardAfter.Def?.LengthMeters == w.LengthMeters
                && wCardAfter.Def?.Theme == w.Theme && QaTrackModeText.Contains(GameData.ThemeLabel(w.Theme)),
            "workshop-card-sync-after-reroll", $"def={wCardAfter.Def?.Name ?? "null"} len={(wCardAfter.Def?.LengthMeters ?? 0f):0}m");

        SelectTrack(1);
        await QaWaitFrames(1);
        await QaPressKey(Key.Key5);
        await QaWaitFrames(1);
        QaCheck(_selectedTrack.Id == "workshop", "key5-selects-workshop", $"track={_selectedTrack.Id}");

        bool rollsValid = true;
        float minLen = float.MaxValue, maxLen = 0f;
        var seenSeeds = new HashSet<int>();
        for (int r = 0; r < 12; r++)
        {
            RerollWorkshopInLobby();
            TrackDef wd = GameData.Track("workshop");
            seenSeeds.Add(wd.Seed);
            minLen = MathF.Min(minLen, wd.LengthMeters);
            maxLen = MathF.Max(maxLen, wd.LengthMeters);
            if (r < 2)
            {
                var rr = new TrackRoute(wd);
                if (rr.Closed != (wd.Mode == "lap") || MathF.Abs(rr.Length - wd.LengthMeters) > 1.5f) rollsValid = false;
            }
        }
        QaCheck(rollsValid && seenSeeds.Count == 12 && minLen >= 9000f && maxLen <= 27000f, "workshop-12-rerolls-valid",
            $"uniqueSeeds={seenSeeds.Count} len={minLen:0}-{maxLen:0}m");
        await QaWaitFrames(3);
        QaCapture("02-lobby-workshop");

        // ---- 首页六车编组逐个切换 ----
        VehicleDef[] lobbyDeck = HomeGarageDeck();
        for (int i = 0; i < lobbyDeck.Length; i++)
        {
            SelectVehicle(i);
            await QaWaitFrames(1);
            QaCheck(_selectedVehicle.Id == lobbyDeck[i].Id && QaVehicleNameText == lobbyDeck[i].Name,
                $"select-vehicle-{i + 1}-{_selectedVehicle.Id}", QaVehicleNameText);
        }
        SelectVehicle(0);
        await QaWaitFrames(1);

        // ---- 大厅设置：O 打开、滑杆、Q/B/N 热键、返回大厅禁用态 ----
        await QaPressKey(Key.O);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _settingsScrim.Visible, "settings-open-hotkey-o");
        QaCheck(PlayerProfile.HiddenVehicleUnlocked && QaVehicleCardCount == 6
                && HomeGarageDeck().All(v => v.Id != GameData.HiddenVehicle.Id),
            "hidden-vehicle-unlock-keeps-six-home-cars", $"cards={QaVehicleCardCount}");
        QaCheckLobbyLayout();
        CloseSettings();
        OpenGallery();
        _galleryDraft.Clear();
        ToggleGalleryVehicle(GameData.HiddenVehicle);
        foreach (string id in GameData.DefaultGarageIds.Take(5)) ToggleGalleryVehicle(GameData.Vehicle(id));
        ConfirmGallery();
        QaCheck(HomeGarageDeck()[0].Id == GameData.HiddenVehicle.Id, "hidden-vehicle-selectable-via-gallery");
        await QaWaitFrames(3);
        QaCheck(_selectedVehicle.Id == GameData.HiddenVehicle.Id && QaVehicleNameText == GameData.HiddenVehicle.Name
                && _selectedVehicle.PowerHp >= 900f,
            "hidden-vehicle-selectable-and-900hp", $"{_selectedVehicle.Id}/{_selectedVehicle.PowerHp:0}");
        QaCapture("01b-hidden-vehicle-unlocked");
        OpenGallery();
        _galleryDraft.Clear();
        foreach (string id in GameData.DefaultGarageIds) ToggleGalleryVehicle(GameData.Vehicle(id));
        ConfirmGallery();
        OpenSettings(false);
        await QaWaitFrames(1);

        await QaWaitFrames(2);
        QaCheck(PlayerProfile.HiddenVehicleUnlocked && QaVehicleCardCount == 6
                && _selectedVehicle.Id != GameData.HiddenVehicle.Id
                && HomeGarageDeck().All(v => v.Id != GameData.HiddenVehicle.Id),
            "default-garage-restores-six", $"{_selectedVehicle.Id}/{QaVehicleCardCount}");
        QaCheck(Mathf.Abs((float)_volumeSlider.Value - Mathf.Round(PlayerProfile.MasterVolume * 100f)) < 0.5f, "settings-slider-initial-sync",
            $"slider={_volumeSlider.Value} profile={PlayerProfile.MasterVolume:0.00}");
        QaCheck(Mathf.Abs((float)_musicVolumeSlider.Value - Mathf.Round(PlayerProfile.MusicVolume * 100f)) < 0.5f,
            "settings-music-slider-initial-sync",
            $"slider={_musicVolumeSlider.Value} profile={PlayerProfile.MusicVolume:0.00}");
        _volumeSlider.Value = 55;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.MasterVolume - 0.55f) < 0.011f && _lblVolumeValue.Text == "55%", "settings-volume-55",
            $"profile={PlayerProfile.MasterVolume:0.00} label={_lblVolumeValue.Text}");
        _musicVolumeSlider.Value = 66;
        await QaWaitFrames(1);
        QaCheck(Mathf.Abs(PlayerProfile.MusicVolume - 0.66f) < 0.011f
                && Mathf.Abs(_gameMusic.MusicVolume - 0.66f) < 0.011f
                && _lblMusicVolumeValue.Text == "66%"
                && (!_gameMusic.Enabled || _gameMusic.EffectiveGain > 0.28f),
            "settings-music-volume-66",
            $"profile={PlayerProfile.MusicVolume:0.00} game={_gameMusic.MusicVolume:0.00} gain={_gameMusic.EffectiveGain:0.000} label={_lblMusicVolumeValue.Text}");
        _sensitivitySlider.Value = 120;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.SteerSensitivity - 1.2f) < 0.011f && MathF.Abs(_steerSensitivity - 1.2f) < 0.011f
                && _lblSensitivityValue.Text == "120%", "settings-sensitivity-120",
            $"profile={PlayerProfile.SteerSensitivity:0.00} live={_steerSensitivity:0.00} label={_lblSensitivityValue.Text}");
        QaCheck(Mathf.Abs((float)_aiSpeedSlider.MinValue - 0f) < 0.01f && Mathf.Abs((float)_aiSpeedSlider.MaxValue - 10f) < 0.01f,
            "settings-ai-speed-range-0-10", $"min={_aiSpeedSlider.MinValue} max={_aiSpeedSlider.MaxValue}");
        QaCheck(PlayerProfile.MultiplayerLiteRendering && _btnMultiplayerLite != null
                && _btnMultiplayerLite.Text == "开 ON",
            "settings-multiplayer-lite-default-on", _btnMultiplayerLite?.Text ?? "null");
        ToggleMultiplayerLiteSetting();
        await QaWaitFrames(1);
        QaCheck(!PlayerProfile.MultiplayerLiteRendering && _btnMultiplayerLite?.Text == "关 OFF",
            "settings-multiplayer-lite-toggle-off", _btnMultiplayerLite?.Text ?? "null");
        ToggleMultiplayerLiteSetting();
        await QaWaitFrames(1);
        QaCheck(PlayerProfile.MultiplayerLiteRendering && _btnMultiplayerLite?.Text == "开 ON",
            "settings-multiplayer-lite-toggle-on", _btnMultiplayerLite?.Text ?? "null");
        _aiSpeedSlider.Value = 0;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.AiSpeedBoost - 0f) < 0.001f && _lblAiSpeedValue.Text == "+0%"
                && MathF.Abs(RaceOpponent.ConfiguredAiTopSpeedMultiplier - 1f) < 0.001f,
            "settings-ai-speed-zero", $"profile={PlayerProfile.AiSpeedBoost:0.000} label={_lblAiSpeedValue.Text}");
        _aiSpeedSlider.Value = 10;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.AiSpeedBoost - 0.10f) < 0.001f && _lblAiSpeedValue.Text == "+10%"
                && MathF.Abs(RaceOpponent.ConfiguredAiTopSpeedMultiplier - 1.10f) < 0.001f,
            "settings-ai-speed-ten", $"profile={PlayerProfile.AiSpeedBoost:0.000} label={_lblAiSpeedValue.Text}");
        int weather0 = _weatherVariant;
        await QaPressKey(Key.Q);
        await QaWaitFrames(1);
        QaCheck(_weatherVariant == (weather0 + 1) % 3 && PlayerProfile.WeatherVariant == _weatherVariant, "settings-weather-hotkey-q",
            $"{weather0}->{_weatherVariant} label={_lblWeatherValue.Text}");
        int ti0 = _gameMusic.SelectedTrackIndex;
        await QaPressKey(Key.N);
        await QaWaitFrames(1);
        int ti1 = _gameMusic.SelectedTrackIndex;
        QaCheck(ti1 == (ti0 + 1) % GameMusic.Tracks.Length
                && PlayerProfile.SelectedMusicTrack == ti1
                && _gameMusic.TrackIndex == GameMusic.LobbyTrackIndex
                && _gameMusic.IsLooping
                && _lblMusicInfo.Text.Contains(GameMusic.Tracks[ti1].Title),
            "music-next-selects-race-track-in-lobby",
            $"selected {ti0}->{ti1} {GameMusic.Tracks[ti1].Title} lobbyTrack={_gameMusic.CurrentTrack.Title}");
        bool m0 = _gameMusic.Enabled;
        await QaPressKey(Key.B);
        await QaWaitFrames(1);
        QaCheck(_gameMusic.Enabled != m0 && PlayerProfile.MusicEnabled == _gameMusic.Enabled, "music-toggle-hotkey-b",
            $"enabled={_gameMusic.Enabled}");
        await QaWaitFrames(4);
        QaCapture("03-settings-lobby");
        await QaPressKey(Key.Escape);
        await QaWaitFrames(1);
        QaCheck(!_settingsOpen && !_settingsScrim.Visible, "settings-close-esc");
        if (!_gameMusic.Enabled)
        {
            ToggleMusicSetting();
            await QaWaitFrames(2);
        }
        QaCheck(_gameMusic.Enabled && _gameMusic.IsPlaying, "music-on-playing-before-race", _gameMusic.StatusSummary);
        OpenSettings(false);
        await QaWaitFrames(1);
        QaCheck(_btnSettingsReturnLobby.Disabled && _btnSettingsReturnLobby.Text.Contains("已在"), "settings-return-lobby-disabled-in-lobby",
            _btnSettingsReturnLobby.Text);
        CloseSettings();
        await QaWaitFrames(1);

        // ---- 固定种子/主题的创意工坊预览，随后同一帧发车验证“所见即所跑” ----
        SelectTrack(0);
        await QaWaitFrames(1);
        _workshopForcedSeed = 7701;
        _workshopForcedTheme = 0;
        SelectTrack(Array.FindIndex(GameData.Tracks, t => t.Id == "workshop"));
        await QaWaitFrames(1);
        TrackDef racedDef = GameData.Track("workshop");
        string racedRecordKey = PlayerProfile.RecordKey(racedDef);
        QaCheck(_selectedTrack.Id == "workshop" && racedDef.Seed == 7701 && racedDef.Theme == TrackTheme.Alpine,
            "workshop-deterministic-preview", $"seed={racedDef.Seed} theme={racedDef.Theme} len={racedDef.LengthMeters:0}m name=\"{racedDef.Name}\"");
        float previewLen = racedDef.LengthMeters;
        await QaWaitFrames(3);
        QaCapture("04-lobby-workshop-ready");

        _autoDrive = true;
        _autoNitro = true;
        _timeScale = 8f;
        int raceMusicSelection = _gameMusic.SelectedTrackIndex;
        await QaPressKey(Key.Enter);
        bool reachedRace = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
        QaCheck(reachedRace && _world != null && _physics != null && _raceVehicle != null, "race-start-by-enter",
            $"screen={_screen} fade={_fadePhase}");
        if (!reachedRace || _world == null || _physics == null) return;
        RaceWorld world = _world;
        VehiclePhysics phys = _physics;
        QaCheck(world.Def.Id == "workshop" && world.Def.Seed == 7701 && world.Def.Theme == TrackTheme.Alpine, "race-world-uses-preview-def",
            $"seed={world.Def.Seed} theme={world.Def.Theme} len={world.Route.Length:0.0}m");
        QaCheck(MathF.Abs(world.Route.Length - previewLen) <= 2f, "race-route-length-matches-preview", $"{world.Route.Length:0.0}/{previewLen:0.0}m");
        QaCheck(world.Route.Closed && world.Gates.Count == 8, "race-route-closed-8-gates", $"closed={world.Route.Closed} gates={world.Gates.Count}");
        QaCheck(_hud.Visible && !_lobbyUi.Visible && _lobbyRoot == null, "race-ui-switched");
        QaCheck(_audio.StatusSummary.Contains("race=True"), "audio-race-mode", _audio.StatusSummary);
        QaCheck(_gameMusic.IsRaceMode && _gameMusic.TrackIndex == raceMusicSelection
                && _gameMusic.IsPlaying && _gameMusic.IsLooping,
            "music-race-loads-selected", _gameMusic.StatusSummary);
        await QaWaitFrames(8);
        QaCheck(_soloLaunchCounting && _networkOverlay != null && _networkOverlay.Visible,
            "solo-ai-launch-countdown-visible", $"counting={_soloLaunchCounting}");
        QaCapture("05-race-workshop-start");
        bool countdownDone = await QaWaitUntil(() => !_soloLaunchCounting, 900);
        QaCheck(countdownDone, "solo-ai-launch-countdown-released", $"counting={_soloLaunchCounting}");
        await QaWaitFrames(40);
        QaCheck(_raceTime > 0.05f && phys.Proj.S > 1f, "autopilot-moving", $"t={_raceTime:0.00}s s={phys.Proj.S:0.0}m speed={phys.SpeedKph:0}kph");
        bool rowsClean = true;
        bool gapsOk = _hudStandings.RowCount >= 1 && Mathf.Abs(_hudStandings.Rows[0].GapMeters) < 0.05f;
        string gapSummary = "";
        for (int i = 0; i < _hudStandings.RowCount; i++)
        {
            HudStandingRow row = _hudStandings.Rows[i];
            string name = row.Name;
            if (name.Contains("领先") || name.Contains("落后")) rowsClean = false;
            gapsOk &= row.GapMeters >= 0f && float.IsFinite(row.GapMeters);
            if (i > 0) gapsOk &= row.GapMeters + 0.05f >= _hudStandings.Rows[i - 1].GapMeters;
            if (i > 0) gapSummary += "/";
            gapSummary += row.GapMeters.ToString("0");
        }
        gapsOk &= HudStandingsWidget.FormatGap(0f, true).Contains("领跑")
                  && HudStandingsWidget.FormatGap(123.4f, false) == "落后 123 m"
                  && HudStandingsWidget.FormatGap(1234f, false).Contains("km");
        QaCheck(SoloOpponentCount >= 1 && _hudStandings.Visible && !_hudPosPanel.Visible
                && _hudStandings.RowCount == SoloOpponentCount + 1
                && _hudStandings.HighlightedRank >= 1 && _hudStandings.HighlightedRank <= _hudStandings.RowCount
                && rowsClean && gapsOk,
            "hud-multi-car-standings-highlight-player",
            $"rows={_hudStandings.RowCount} highlighted=P{_hudStandings.HighlightedRank} posPanel={_hudPosPanel.Visible} gaps={gapSummary}");
        QaCapture("05b-race-standings");

        // ---- 中途 1/2 键换车并换回 ----
        SwitchRaceVehicle(1);
        await QaWaitFrames(3);
        QaCheck(_selectedVehicle.Id == GameData.Vehicles[1].Id && phys.Def.Id == GameData.Vehicles[1].Id, "midrace-switch-vehicle-1", phys.Def.Id);
        SwitchRaceVehicle(0);
        await QaWaitFrames(3);
        QaCheck(_selectedVehicle.Id == GameData.Vehicles[0].Id && phys.Def.Id == GameData.Vehicles[0].Id, "midrace-switch-vehicle-back", phys.Def.Id);

        // ---- 暂停冻结 → 设置（音量/天气）→ 返回暂停 → 继续 ----
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        QaCheck(_paused && _pausePanel.Visible && !_settingsOpen, "pause-open-esc", $"paused={_paused}");
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        Rect2 gear = _hudPauseButton.GetGlobalRect();
        Rect2 timer = _hudTime.GetParent<Control>().GetGlobalRect();
        QaCheck(!_paused && _hudPauseButton.IsVisibleInTree() && _hud.GetGlobalRect().Encloses(gear)
                && !gear.Intersects(timer) && !gear.Intersects(_minimap.GetGlobalRect()),
            "hud-pause-clear-of-timer-and-map", $"gear={gear} timer={timer} map={_minimap.GetGlobalRect()}");
        await QaClickControl(_hudPauseButton);
        QaCheck(_paused && _pausePanel.IsVisibleInTree() && !_settingsOpen, "pause-open-hud-click");
        if (!_paused || !_pausePanel.Visible) return;
        float pauseT = _raceTime;
        float pauseS = phys.Proj.S;
        if (_pausePanel.FindChild("PauseNextTrackButton", true, false) is not Button nextTrack ||
            _pausePanel.FindChild("PausePreviousTrackButton", true, false) is not Button previousTrack)
        {
            QaFail("pause-track-buttons-missing");
            return;
        }
        await QaClickControl(nextTrack);
        int nextIndex = GameMusic.NormalizeTrackIndex(raceMusicSelection + 1);
        QaCheck(_gameMusic.TrackIndex == nextIndex && PlayerProfile.SelectedMusicTrack == nextIndex
                && _gameMusic.IsPlaying && _pauseTrackTitle.Text.Contains(GameMusic.Tracks[nextIndex].Title),
            "pause-next-track-live", _gameMusic.StatusSummary);
        await QaClickControl(previousTrack);
        QaCheck(_gameMusic.TrackIndex == raceMusicSelection && PlayerProfile.SelectedMusicTrack == raceMusicSelection
                && _gameMusic.IsPlaying && _pauseTrackTitle.Text.Contains(GameMusic.Tracks[raceMusicSelection].Title),
            "pause-previous-track-live", _gameMusic.StatusSummary);
        await QaClickControl(_pauseMasterVolumeSlider, 0.35f);
        await QaClickControl(_pauseMusicVolumeSlider, 0.80f);
        float master = (float)_pauseMasterVolumeSlider.Value / 100f;
        float music = (float)_pauseMusicVolumeSlider.Value / 100f;
        QaCheck(MathF.Abs(master - 0.35f) < 0.05f && MathF.Abs(PlayerProfile.MasterVolume - master) < 0.001f
                && MathF.Abs(_audio.MasterVolume - master) < 0.001f && MathF.Abs(_gameMusic.MasterVolume - master) < 0.001f,
            "pause-master-volume-live", $"slider={master} profile={PlayerProfile.MasterVolume} audio={_audio.MasterVolume}");
        QaCheck(MathF.Abs(music - 0.80f) < 0.05f && MathF.Abs(PlayerProfile.MusicVolume - music) < 0.001f
                && MathF.Abs(_gameMusic.MusicVolume - music) < 0.001f && _paused && _pausePanel.Visible && !_settingsOpen,
            "pause-music-volume-live", $"slider={music} profile={PlayerProfile.MusicVolume} music={_gameMusic.MusicVolume}");
        await QaWaitFrames(4);
        QaCheck(MathF.Abs(_raceTime - pauseT) < 1e-4f && MathF.Abs(phys.Proj.S - pauseS) < 1e-3f, "pause-freezes-time-and-car",
            $"dt={_raceTime - pauseT:0.0000} ds={phys.Proj.S - pauseS:0.0000}");
        QaCapture("06-pause");
        OpenSettings(true);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _settingsScrim.Visible && !_pausePanel.Visible && _paused, "settings-open-from-pause");
        QaCheck(_volumeSlider.Value == _pauseMasterVolumeSlider.Value && _musicVolumeSlider.Value == _pauseMusicVolumeSlider.Value
                && _lblMusicInfo.Text.Contains(GameMusic.Tracks[raceMusicSelection].Title), "pause-audio-sync-to-settings");
        _volumeSlider.Value = 60;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.MasterVolume - 0.60f) < 0.011f && MathF.Abs(_audio.MasterVolume - PlayerProfile.MasterVolume) < 0.011f,
            "race-settings-volume-live", $"profile={PlayerProfile.MasterVolume:0.00} audio={_audio.MasterVolume:0.00}");
        _musicVolumeSlider.Value = 72;
        await QaWaitFrames(1);
        QaCheck(MathF.Abs(PlayerProfile.MusicVolume - 0.72f) < 0.011f && Mathf.Abs(_gameMusic.MusicVolume - 0.72f) < 0.011f
                && _lblMusicVolumeValue.Text == "72%",
            "race-settings-music-volume-live",
            $"profile={PlayerProfile.MusicVolume:0.00} game={_gameMusic.MusicVolume:0.00} label={_lblMusicVolumeValue.Text}");
        int raceWeather0 = _weatherVariant;
        CycleWeatherSetting();
        await QaWaitFrames(1);
        QaCheck(_weatherVariant == (raceWeather0 + 1) % 3 && PlayerProfile.WeatherVariant == _weatherVariant, "race-settings-weather-live",
            $"{raceWeather0}->{_weatherVariant} preset={WeatherSystem.PresetAt(TrackTheme.Alpine, _weatherVariant).Name}");
        await QaWaitFrames(4);
        QaCapture("07-settings-in-race");
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        QaCheck(!_settingsOpen && !_settingsScrim.Visible && _paused && _pausePanel.Visible, "close-settings-back-to-pause");
        QaCheck(_pauseMasterVolumeSlider.Value == 60 && _pauseMusicVolumeSlider.Value == 72, "settings-audio-sync-to-pause");
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        QaCheck(!_paused && !_pausePanel.Visible, "resume-race-esc");
        float resumeT = _raceTime;
        await QaWaitFrames(6);
        QaCheck(_raceTime > resumeT + 0.01f, "race-time-resumes", $"{resumeT:0.00}->{_raceTime:0.00}");

        // ---- R 复位：氮气计数与音效记账保持一致 ----
        await QaPressKey(Key.R);
        await QaWaitFrames(3);
        QaCheck(_lastNitroTriggers == phys.NitroTriggers && !phys.FuelEmpty, "race-reset-r-bookkeeping",
            $"triggers={phys.NitroTriggers} last={_lastNitroTriggers} s={phys.Proj.S:0.0}m");

        // ---- 自动驾驶完整跑完 1 圈 ----
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int framesWaited = 0;
        int offroadFrames = 0;
        const int maxWaitFrames = 45000;
        ulong hardDeadline = Time.GetTicksMsec() + 240_000;
        while (_screen == RootScreen.Racing && framesWaited < maxWaitFrames && Time.GetTicksMsec() < hardDeadline)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            framesWaited++;
            if (_physics != null && _physics.Offroad) offroadFrames++;
            if (framesWaited % 2000 == 0 && _physics != null)
            {
                GD.Print($"[QaFlow] racing frames={framesWaited} t={_raceTime:0.0}s s={_physics.Proj.S:0.0}/{world.Route.Length:0.0} " +
                         $"speed={_physics.SpeedKph:0}kph fuel={_physics.Fuel:0.0}L");
            }
        }
        sw.Stop();
        float offroadPct = framesWaited > 0 ? offroadFrames * 100f / framesWaited : 0f;
        double kmDone = phys.TotalDistance / 1000.0;
        QaCheck(_screen == RootScreen.Results && _resultsPanel.Visible, "race-finish-results-visible",
            $"screen={_screen} frames={framesWaited} real={sw.Elapsed.TotalSeconds:0.0}s sim={_raceTime:0.0}s km={kmDone:0.00} " +
            $"fuel={phys.Fuel:0.00} offroad={offroadPct:0.00}% guard={phys.GuardrailHits} obst={phys.ObstacleHits}");
        if (_screen != RootScreen.Results) return;
        QaCheck(phys.GuardrailHits == 0 && phys.ObstacleHits == 0 && offroadPct < 1.0f, "autopilot-clean-lap",
            $"guardrailHits={phys.GuardrailHits} obstacleHits={phys.ObstacleHits} offroad={offroadPct:0.00}%");
        QaCheck(_resultsTitle.Text.StartsWith("冲线完成", StringComparison.Ordinal), "results-title-finish", _resultsTitle.Text);
        QaCheck(_resultsBody.Text.Contains("创意工坊") && _resultsBody.Text.Contains("雪峰高原") && _resultsBody.Text.Contains("7701"),
            "results-workshop-identity", _resultsBody.Text.Replace('\n', '|'));
        TrackRecord? recAfter = PlayerProfile.GetRecord(racedRecordKey);
        QaCheck(recAfter != null && recAfter.CompletedRuns == 1 && recAfter.BestTimeSeconds > 1f && recAfter.VehicleId == "apex-gt",
            "record-first-finish", recAfter == null ? "null" : $"runs={recAfter.CompletedRuns} best={recAfter.BestTimeSeconds:0.0}s vehicle={recAfter.VehicleId}");
        float bestTime = recAfter?.BestTimeSeconds ?? 0f;
        QaCheck(_finishRecord.Text.Contains(PlayerProfile.FormatTime(bestTime)), "results-shows-best-time", PlayerProfile.FormatTime(bestTime));
        await QaWaitFrames(5);
        QaCapture("08-results");
        QaCheckConfigRecord(racedRecordKey, 1, bestTime, 0.60f);

        // ---- 结算页“再来一次”（Enter）：重开同一预览，验证后从暂停设置返回大厅 ----
        await QaPressKey(Key.Enter);
        bool retryReached = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
        QaCheck(retryReached && _world != null && _physics != null, "results-retry-enter", $"screen={_screen} fade={_fadePhase}");
        if (!retryReached || _world == null || _physics == null) return;
        QaCheck(_world.Def.Id == "workshop" && _world.Def.Seed == 7701, "results-retry-replays-preview", $"seed={_world.Def.Seed} t={_raceTime:0.00}s");
        await QaWaitUntil(() => !_soloLaunchCounting, 900);
        await QaWaitFrames(12);
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        QaCheck(_paused && _pausePanel.Visible, "second-race-paused");
        OpenSettings(true);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _paused, "second-race-settings-open");
        QaCheck(!_btnSettingsReturnLobby.Disabled && _btnSettingsReturnLobby.Text == "返回大厅", "settings-return-lobby-enabled-in-race",
            _btnSettingsReturnLobby.Text);
        SettingsReturnToLobby();
        bool lobbyReached = await QaWaitUntil(() => _screen == RootScreen.Lobby && _fadePhase == 0, 1200);
        QaCheck(lobbyReached && _world == null && _physics == null, "settings-return-to-lobby",
            $"screen={_screen} world={(_world != null)} physics={(_physics != null)}");
        if (!lobbyReached) return;
        QaCheck(_lobbyUi.Visible && _lobbyRoot != null && !_hud.Visible && !_resultsPanel.Visible && !_pausePanel.Visible
                && !_settingsOpen && !_settingsScrim.Visible && !_paused, "lobby-state-clean-after-return");
        TrackDef fresh = GameData.Track("workshop");
        int freshSeed = fresh.Seed;
        QaCheck(_selectedTrack.Id == "workshop" && freshSeed != 7701 && fresh.Theme != TrackTheme.Alpine, "lobby-return-rolls-new-preview",
            $"seed={freshSeed} theme={fresh.Theme} name=\"{fresh.Name}\"");
        var cardAfterRace = QaTrackCardState(ClassicCount - 1);
        TrackRecord? priorSeedRec = PlayerProfile.GetRecord(racedRecordKey);
        QaCheck(priorSeedRec != null && priorSeedRec.CompletedRuns == 1 && MathF.Abs(priorSeedRec.BestTimeSeconds - bestTime) < 0.05f,
            "lobby-old-seed-record-retained", priorSeedRec == null ? "null" : $"runs={priorSeedRec.CompletedRuns} best={priorSeedRec.BestTimeSeconds:0.0}s");
        QaCheck(QaPbRecordText.Contains("尚无战绩"), "lobby-record-strip-new-preview-empty", QaPbRecordText);
        QaCheck(cardAfterRace.Best == "--:--.-" && cardAfterRace.Caption == "PB",
            "lobby-card-new-preview-empty", $"{cardAfterRace.Caption} {cardAfterRace.Best}");
        QaCheck(QaPbSummaryText.Contains($"已完成 1/{GameData.Tracks.Length}"), "lobby-completed-count", QaPbSummaryText);
        QaCheck(_audio.StatusSummary.Contains("lobby=True"), "audio-back-to-lobby-mode", _audio.StatusSummary);
        QaCheck(_gameMusic.IsLobbyMode && _gameMusic.TrackIndex == GameMusic.LobbyTrackIndex && _gameMusic.IsLooping,
            "music-lobby-returns-fixed", _gameMusic.StatusSummary);
        await QaWaitFrames(5);
        QaCapture("09-lobby-after-race");

        // ---- 新预览直接发车 → 暂停“重新开始”应复跑同一赛道 → 暂停“返回大厅”再掷新图 ----
        _autoDrive = true;
        _autoNitro = true;
        _timeScale = 8f;
        await QaPressKey(Key.Enter);
        bool racedAgain = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
        QaCheck(racedAgain && _world != null && _world.Def.Seed == freshSeed, "start-fresh-preview-enter",
            racedAgain && _world != null ? $"seed={_world.Def.Seed}" : "no-race");
        if (!racedAgain || _world == null) return;
        await QaWaitUntil(() => !_soloLaunchCounting, 900);
        await QaWaitFrames(30);
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        float restartSeedT = _raceTime;
        // 与暂停面板“重新开始”按钮完全一致的调用序列。
        _paused = false;
        _pausePanel.Visible = false;
        BeginFadeToRace();
        bool restarted = await QaWaitUntil(() => _screen == RootScreen.Racing && _fadePhase == 0, 900);
        QaCheck(restarted && _world != null && _world.Def.Seed == freshSeed && _raceTime < restartSeedT, "pause-restart-same-preview",
            restarted && _world != null ? $"seed={_world.Def.Seed} t={_raceTime:0.00}s (before={restartSeedT:0.00}s)" : "no-race");
        if (!restarted || _world == null) return;
        await QaWaitFrames(10);
        await QaPressKey(Key.Escape);
        await QaWaitFrames(2);
        // 与暂停面板“返回大厅”按钮完全一致的调用序列。
        _paused = false;
        _pausePanel.Visible = false;
        BeginFadeToLobby();
        bool lobbyAgain = await QaWaitUntil(() => _screen == RootScreen.Lobby && _fadePhase == 0, 1200);
        QaCheck(lobbyAgain && _world == null && _lobbyUi.Visible, "pause-return-to-lobby", $"screen={_screen}");
        if (!lobbyAgain) return;
        TrackDef fresh2 = GameData.Track("workshop");
        QaCheck(fresh2.Seed != freshSeed, "lobby-second-return-rerolls", $"seed {freshSeed}->{fresh2.Seed}");
        TrackRecord? recStill = PlayerProfile.GetRecord(racedRecordKey);
        QaCheck(recStill != null && recStill.CompletedRuns == 1, "aborted-races-do-not-write-record",
            $"runs={recStill?.CompletedRuns ?? -1}");

        // ---- 最终设置写入（供 verify-profile 冷启动进程回读） ----
        await QaWaitFrames(4);
        await QaPressKey(Key.O);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _settingsScrim.Visible, "final-settings-open");
        _volumeSlider.Value = 50;
        await QaWaitFrames(1);
        _volumeSlider.Value = 55;
        await QaWaitFrames(1);
        _musicVolumeSlider.Value = 66;
        await QaWaitFrames(1);
        _sensitivitySlider.Value = 125;
        await QaWaitFrames(1);
        _sensitivitySlider.Value = 120;
        await QaWaitFrames(1);
        int weatherGuard = 0;
        while (_weatherVariant != 1 && weatherGuard++ < 4)
        {
            await QaPressKey(Key.Q);
            await QaWaitFrames(1);
        }
        if (_gameMusic.Enabled)
        {
            await QaPressKey(Key.B);
            await QaWaitFrames(1);
        }
        QaCheck(MathF.Abs(PlayerProfile.MasterVolume - 0.55f) < 0.011f && _lblVolumeValue.Text == "55%", "final-settings-volume-55",
            $"{PlayerProfile.MasterVolume:0.00} / {_lblVolumeValue.Text}");
        QaCheck(Mathf.Abs(PlayerProfile.MusicVolume - 0.66f) < 0.011f && _lblMusicVolumeValue.Text == "66%"
                && Mathf.Abs(_gameMusic.MusicVolume - 0.66f) < 0.011f,
            "final-settings-music-volume-66",
            $"{PlayerProfile.MusicVolume:0.00} / {_lblMusicVolumeValue.Text} / {_gameMusic.MusicVolume:0.00}");
        QaCheck(MathF.Abs(PlayerProfile.SteerSensitivity - 1.2f) < 0.011f && _lblSensitivityValue.Text == "120%", "final-settings-sensitivity-120",
            $"{PlayerProfile.SteerSensitivity:0.00} / {_lblSensitivityValue.Text}");
        QaCheck(PlayerProfile.WeatherVariant == 1 && _weatherVariant == 1 && _lblWeatherValue.Text.StartsWith("多云"), "final-settings-weather-cloudy",
            _lblWeatherValue.Text);
        QaCheck(!_gameMusic.Enabled && !PlayerProfile.MusicEnabled && !_gameMusic.IsPlaying, "final-settings-music-off", _gameMusic.StatusSummary);
        QaCheck(MathF.Abs(PlayerProfile.AiSpeedBoost - 0.10f) < 0.001f && _lblAiSpeedValue.Text == "+10%",
            "final-settings-ai-speed-ten", $"{PlayerProfile.AiSpeedBoost:0.000} / {_lblAiSpeedValue.Text}");
        await QaWaitFrames(4);
        QaCapture("10-settings-final");
        await QaPressKey(Key.Escape);
        await QaWaitFrames(1);
        QaCheck(!_settingsOpen && !_settingsScrim.Visible, "final-settings-closed");
        QaCheck(QaConfigNumber("settings", "master_volume", out float cfgVol) && MathF.Abs(cfgVol - 0.55f) < 0.011f, "config-volume-persisted", $"{cfgVol:0.00}");
        QaCheck(QaConfigNumber("settings", "steer_sensitivity", out float cfgSens) && MathF.Abs(cfgSens - 1.2f) < 0.011f, "config-sensitivity-persisted", $"{cfgSens:0.00}");
        QaCheck(QaConfigNumber("settings", "music_volume", out float cfgMusicVol) && MathF.Abs(cfgMusicVol - 0.66f) < 0.011f,
            "config-music-volume-persisted", $"{cfgMusicVol:0.00}");
        QaCheck(QaConfigNumber("settings", "weather_variant", out float cfgWeather) && MathF.Abs(cfgWeather - 1f) < 0.01f, "config-weather-persisted", $"{cfgWeather:0}");
        QaCheck(QaConfigBool("settings", "music_enabled", out bool cfgMusic) && !cfgMusic, "config-music-persisted-off");
        QaCheck(QaConfigNumber("settings", "music_track_index", out float cfgMusicTrack)
                && MathF.Abs(cfgMusicTrack - _gameMusic.SelectedTrackIndex) < 0.01f,
            "config-music-track-persisted", $"{cfgMusicTrack:0}/{_gameMusic.SelectedTrackIndex}");
        QaCheck(QaConfigNumber("settings", "ai_speed_boost", out float cfgAiBoost) && MathF.Abs(cfgAiBoost - 0.10f) < 0.005f,
            "config-ai-speed-persisted", $"{cfgAiBoost:0.000}");
        QaCheck(QaConfigBool("settings", "multiplayer_lite_rendering", out bool cfgMultiplayerLite) && cfgMultiplayerLite,
            "config-multiplayer-lite-persisted", $"{cfgMultiplayerLite}");
    }

    private async Task QaRunVerifyProfileAsync()
    {
        await QaWaitFrames(4);
        QaCheck(_screen == RootScreen.Lobby && _lobbyUi.Visible, "verify-boot-lobby");
        QaCheck(PlayerProfile.HiddenVehicleUnlocked && QaVehicleCardCount == 6
                && HomeGarageDeck().All(v => v.Id != GameData.HiddenVehicle.Id),
            "verify-p1-remains-available", $"cards={QaVehicleCardCount}");
        QaCheck(MathF.Abs(PlayerProfile.MasterVolume - 0.55f) < 0.011f, "verify-loaded-volume", $"{PlayerProfile.MasterVolume:0.00}");
        QaCheck(Mathf.Abs(PlayerProfile.MusicVolume - 0.66f) < 0.011f
                && Mathf.Abs(_gameMusic.MusicVolume - 0.66f) < 0.011f,
            "verify-loaded-music-volume",
            $"profile={PlayerProfile.MusicVolume:0.00} game={_gameMusic.MusicVolume:0.00}");
        QaCheck(PlayerProfile.WeatherVariant == 1 && _weatherVariant == 1, "verify-loaded-weather", $"{PlayerProfile.WeatherVariant}/{_weatherVariant}");
        QaCheck(MathF.Abs(PlayerProfile.SteerSensitivity - 1.2f) < 0.011f && MathF.Abs(_steerSensitivity - 1.2f) < 0.011f, "verify-loaded-sensitivity",
            $"{PlayerProfile.SteerSensitivity:0.00}/{_steerSensitivity:0.00}");
        QaCheck(MathF.Abs(PlayerProfile.AiSpeedBoost - 0.10f) < 0.005f
                && Mathf.Abs((float)_aiSpeedSlider.MinValue - 0f) < 0.01f
                && Mathf.Abs((float)_aiSpeedSlider.MaxValue - 10f) < 0.01f,
            "verify-loaded-ai-speed-range", $"{PlayerProfile.AiSpeedBoost:0.000} min={_aiSpeedSlider.MinValue} max={_aiSpeedSlider.MaxValue}");
        QaCheck(PlayerProfile.MultiplayerLiteRendering && _btnMultiplayerLite != null
                && _btnMultiplayerLite.Text == "开 ON",
            "verify-loaded-multiplayer-lite", $"{PlayerProfile.MultiplayerLiteRendering}/{_btnMultiplayerLite?.Text}");
        QaCheck(!PlayerProfile.MusicEnabled && !_gameMusic.Enabled && !_gameMusic.IsPlaying, "verify-loaded-music-off", _gameMusic.StatusSummary);
        QaCheck(PlayerProfile.SelectedMusicTrack == _gameMusic.SelectedTrackIndex
                && _gameMusic.IsLobbyMode && _gameMusic.TrackIndex == GameMusic.LobbyTrackIndex && _gameMusic.IsLooping,
            "verify-loaded-lobby-music-context", _gameMusic.StatusSummary);
        TrackDef workshopProof = new()
        {
            Id = "workshop",
            Seed = 7701,
            Theme = TrackTheme.Alpine,
            LengthMeters = WorkshopRoute.SpecForSeed(7701, 0).LengthMeters,
        };
        TrackRecord? rec = PlayerProfile.GetRecord(workshopProof);
        QaCheck(rec != null && rec.CompletedRuns == 1 && rec.BestTimeSeconds > 1f && rec.VehicleId == "apex-gt", "verify-loaded-record",
            rec == null ? "null" : $"runs={rec.CompletedRuns} best={rec.BestTimeSeconds:0.0}s vehicle={rec.VehicleId}");
        _workshopForcedSeed = 7701;
        _workshopForcedTheme = 0;
        SelectTrack(Array.FindIndex(GameData.Tracks, t => t.Id == "workshop"));
        await QaWaitFrames(1);
        QaCheck(_selectedTrack.Id == "workshop", "verify-workshop-selected", _selectedTrack.Id);
        QaCheck(QaPbRecordText.Contains("最佳") && QaPbRecordText.Contains(PlayerProfile.FormatTime(rec?.BestTimeSeconds ?? 0f)),
            "verify-lobby-record-strip", QaPbRecordText);
        QaCheck(QaPbSummaryText.Contains($"已完成 1/{GameData.Tracks.Length}"), "verify-lobby-completed-summary", QaPbSummaryText);
        var verifyCard = QaTrackCardState(ClassicCount - 1);
        QaCheck(QaTrackCardCount == GameData.Tracks.Length && verifyCard.Best.Contains(PlayerProfile.FormatTime(rec?.BestTimeSeconds ?? 0f)),
            "verify-lobby-card-best", $"{verifyCard.Caption} {verifyCard.Best}");
        await QaWaitFrames(3);
        QaCapture("11-verify-profile-lobby");
        await QaPressKey(Key.O);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && Mathf.Abs((float)_volumeSlider.Value - 55f) < 0.5f
                && Mathf.Abs((float)_musicVolumeSlider.Value - 66f) < 0.5f
                && Mathf.Abs((float)_sensitivitySlider.Value - 120f) < 0.5f
                && _lblVolumeValue.Text == "55%" && _lblMusicVolumeValue.Text == "66%" && _lblSensitivityValue.Text == "120%",
            "verify-settings-controls",
            $"vol={_volumeSlider.Value} music={_musicVolumeSlider.Value} sens={_sensitivitySlider.Value} " +
            $"labels={_lblVolumeValue.Text}/{_lblMusicVolumeValue.Text}/{_lblSensitivityValue.Text}");
        QaCheck(_lblWeatherValue.Text.StartsWith("多云"), "verify-settings-weather-label", _lblWeatherValue.Text);
        QaCheck(!_gameMusic.Enabled && _btnMusicToggle.Text.Contains("关"), "verify-settings-music-label", _btnMusicToggle.Text);
        await QaWaitFrames(3);
        QaCapture("12-verify-profile-settings");
        // 冷启动即关闭的音乐，用 B 开启后必须真正开始播放（覆盖 Playing=false 死角）。
        await QaPressKey(Key.B);
        await QaWaitFrames(3);
        QaCheck(_gameMusic.Enabled && PlayerProfile.MusicEnabled && _gameMusic.IsPlaying, "verify-music-enable-plays", _gameMusic.StatusSummary);
        int verifyMusic0 = _gameMusic.SelectedTrackIndex;
        await QaPressKey(Key.N);
        await QaWaitFrames(2);
        int verifyMusic1 = _gameMusic.SelectedTrackIndex;
        QaCheck(verifyMusic1 == (verifyMusic0 + 1) % GameMusic.Tracks.Length
                && PlayerProfile.SelectedMusicTrack == verifyMusic1
                && _gameMusic.IsLobbyMode && _gameMusic.TrackIndex == GameMusic.LobbyTrackIndex
                && _gameMusic.IsPlaying && _gameMusic.IsLooping
                && _lblMusicInfo.Text.Contains(GameMusic.Tracks[verifyMusic1].Title),
            "verify-lobby-select-keeps-fixed-and-persists", _gameMusic.StatusSummary);
        await QaPressKey(Key.B);
        await QaWaitFrames(2);
        QaCheck(!_gameMusic.Enabled && !_gameMusic.IsPlaying && !PlayerProfile.MusicEnabled, "verify-music-disable-pauses", _gameMusic.StatusSummary);
        await QaPressKey(Key.Escape);
        await QaWaitFrames(1);
        QaCheck(!_settingsOpen && !_settingsScrim.Visible, "verify-settings-close");
        await QaWaitFrames(1);
        QaCheck(QaConfigBool("settings", "music_enabled", out bool cfgMusic) && !cfgMusic, "verify-music-off-persisted-again");
    }

    private async Task QaRunQuitSmokeAsync()
    {
        await QaWaitFrames(4);
        QaCheck(_screen == RootScreen.Lobby && _lobbyUi.Visible, "quit-smoke-boot-lobby");
        OpenSettings(false);
        await QaWaitFrames(2);
        QaCheck(_settingsOpen && _settingsScrim.Visible, "quit-smoke-settings-open");
        QaCheck(_btnSettingsReturnLobby != null && _btnSettingsReturnLobby.Disabled, "quit-smoke-lobby-return-disabled");
        GD.Print("[QaFlow] PASS quit-smoke-invoking-settings-quit");
        QuitGame();
        // 正常情况下 QuitGame 会在本帧结束退出；若仍回到这里，说明退出按钮失效。
        await QaWaitFrames(1);
        QaFail("quit-smoke-did-not-exit");
        GetTree().Quit(1);
    }

    private void QaCheckConfigRecord(string id, int expectedRuns, float expectedBest, float expectedVolume)
    {
        var cfg = new ConfigFile();
        bool loadOk = cfg.Load(PlayerProfile.ActiveConfigPath) == Error.Ok;
        string sec = "record_" + id;
        int cfgRuns = -1;
        float cfgBest = -1f;
        if (loadOk && cfg.HasSectionKey(sec, "completed_runs"))
        {
            Variant v = cfg.GetValue(sec, "completed_runs");
            cfgRuns = v.VariantType == Variant.Type.Int ? v.AsInt32() : Mathf.RoundToInt(v.AsSingle());
        }
        if (loadOk && cfg.HasSectionKey(sec, "best_time"))
        {
            Variant v = cfg.GetValue(sec, "best_time");
            cfgBest = v.VariantType == Variant.Type.Float ? v.AsSingle() : v.AsInt32();
        }
        QaCheck(loadOk && cfgRuns == expectedRuns && MathF.Abs(cfgBest - expectedBest) < 0.05f, $"config-record-{id}",
            $"file={PlayerProfile.ActiveConfigPath} runs={cfgRuns} best={cfgBest:0.0}s");
        QaCheck(QaConfigNumber("settings", "master_volume", out float vol) && MathF.Abs(vol - expectedVolume) < 0.011f, "config-volume-after-race", $"{vol:0.00}");
    }

    private static bool QaConfigNumber(string section, string key, out float value)
    {
        value = 0f;
        var cfg = new ConfigFile();
        if (cfg.Load(PlayerProfile.ActiveConfigPath) != Error.Ok) return false;
        if (!cfg.HasSectionKey(section, key)) return false;
        Variant v = cfg.GetValue(section, key);
        if (v.VariantType == Variant.Type.Float) { value = v.AsSingle(); return float.IsFinite(value); }
        if (v.VariantType == Variant.Type.Int) { value = v.AsInt32(); return true; }
        return float.TryParse(v.AsString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static bool QaConfigBool(string section, string key, out bool value)
    {
        value = false;
        var cfg = new ConfigFile();
        if (cfg.Load(PlayerProfile.ActiveConfigPath) != Error.Ok) return false;
        if (!cfg.HasSectionKey(section, key)) return false;
        Variant v = cfg.GetValue(section, key);
        if (v.VariantType == Variant.Type.Bool) { value = v.AsBool(); return true; }
        if (v.VariantType == Variant.Type.Int) { value = v.AsInt32() != 0; return true; }
        return bool.TryParse(v.AsString(), out value);
    }
}
