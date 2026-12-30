using Godot;
using System;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// 联机对战与本地双人竞速的界面、ENet 会话协调、权威快照同步及联机 QA。
/// 从 2026-12-23 轻量版构建恢复，保持与现有 GameRoot 逻辑一致。
/// </summary>
public sealed partial class GameRoot : Node3D
{
    private NetworkRaceSession _network = null!;
    private Control _networkScrim = null!;
    private Panel _networkPanel = null!;
    private LineEdit _networkAddress = null!;
    private LineEdit _networkPort = null!;
    private LineEdit _networkInviteInput = null!;
    private Label _networkStatus = null!;
    private Button _networkCopyButton = null!;
    private OptionButton _networkTrackPicker = null!;
    private TrackDef? _networkCityRoute;

    private NetworkRaceOverlay _networkOverlay = null!;
    private Panel _networkRoomPanel = null!;
    private Label _roomRole = null!;
    private Label _roomInvite = null!;
    private Label _roomHostCar = null!;
    private Label _roomGuestCar = null!;
    private Label _roomWeather = null!;
    private Label _roomHint = null!;
    private readonly System.Collections.Generic.List<(Button Button, VehicleDef Car)> _roomCars = new();
    private ScrollContainer _roomScroll = null!;
    private SettingsWheelSelector _roomMusic = null!;
    private Button _roomSound = null!;
    private Button _roomWeatherCycle = null!;
    private Button _roomStart = null!;
    private string _networkRemoteVehicleId = GameData.Vehicles[1].Id;
    private float _networkSnapshotTimer;
    private Vector3 _networkLocalPosition;
    private Vector3 _networkLocalVelocity;
    private float _networkLocalYaw;
    private float _networkLocalSnapshotAge;
    private bool _networkLocalPoseReady;
    private bool _networkOpponentFinishNotified;
    private bool _networkOpponentFuelOut;
    private bool _networkAutoStart;
    private bool _networkQa;
    private string? _networkPendingLobbyMessage;
    private bool _networkQaStartSet;
    private bool _networkQaCollisionInjected;
    private bool _networkQaCompleted;
    private bool _networkQaDisconnectAtSix;
    private bool _networkQaExpectDisconnect;
    private bool _networkQaDisconnectObserved;
    private bool _networkQaFinish;
    private bool _roomReplayQa;
    private int _roomReplayRound;
    private bool _networkQaReconnectAtSix;
    private bool _networkQaReconnectTriggered;
    private bool _networkQaExpectReconnect;
    private bool _networkQaLobbyReconnectAtJoin;
    private bool _networkQaLobbyReconnectHost;
    private bool _networkQaLobbyReconnectTriggered;
    private Vector3 _networkQaStartPosition;
    private Vector3 _networkQaRemoteStartPosition;
    private float _networkQaMaxLocalError;
    private float _networkQaMaxRemoteError;
    private int _networkQaGuestHits;
    private int _networkQaHostHits;
    private Vector3 _networkLastHostPosition;

    private bool NetworkRacing => _network != null && _network.InRace;

    private string OpponentDisplayName => _opponent?.DisplayName ?? RaceOpponent.DriverName;

    private void InitializeNetwork()
    {
        _network = new NetworkRaceSession { Name = "NetworkRaceSession" };
        AddChild(_network);
        _network.RoomRestored += () =>
        {
            FreeRace();
            ShowLobby();
            _networkScrim.Visible = true;
            if (_network.IsHost) SyncHostLobbySelection();
            else ApplySynchronizedLobby();
            if (_roomReplayQa) _roomReplayRound++;
            GD.Print("[Network] room restored");
        };
        _network.GuestJoined += OnNetworkGuestJoined;
        _network.GuestLeft += OnNetworkGuestLeft;
        _network.ConnectionFailed += OnNetworkConnectionFailed;
        _network.RaceStartReceived += OnNetworkRaceStart;
        _network.SnapshotReceived += OnNetworkSnapshot;
        _network.ReconnectingStarted += OnNetworkReconnectingStarted;
        _network.Reconnected += OnNetworkReconnected;
        _network.LobbyChanged += OnNetworkLobbyChanged;
        _network.CountdownPrepared += OnNetworkCountdownPrepared;
        _network.CountdownStarted += OnNetworkCountdownStarted;
    }

    private void BuildNetworkUi()
    {
        _networkScrim = new ColorRect
        {
            Name = "NetworkScrim",
            Color = new Color(0.005f, 0.01f, 0.02f, 0.78f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false,
        };
        _networkScrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, Control.LayoutPresetMode.Minsize);
        _uiRoot.AddChild(_networkScrim);

        BuildNetworkLobbyPanelUi();
    }

    private void BuildNetworkLobbyPanelUi()
    {
        _networkPanel = MakePanel(_networkScrim, new Vector2(500f, 96f), new Vector2(600f, 700f),
            new Color(0.025f, 0.04f, 0.075f, 0.99f), new Color(0.3f, 0.76f, 0.88f, 0.9f), 18);
        UseFont(MakeLabel(_networkPanel, "ONLINE DUEL", 42, Colors.White,
            new Vector2(34f, 20f), new Vector2(532f, 56f), true, HorizontalAlignment.Left), _fontDisplay);
        MakeLabel(_networkPanel, "邀请码联机  ·  主机权威物理与名次", 15, new Color("#7fe4ff"),
            new Vector2(36f, 78f), new Vector2(528f, 24f), false, HorizontalAlignment.Left);
        MakeLabel(_networkPanel,
            "创建房间生成邀请码，第二位玩家输入邀请码即可加入。\n同一 Tailnet 可直接使用 Tailscale IPv4。双方需使用相同版本。",
            14, new Color("#a9bdd5"), new Vector2(36f, 108f), new Vector2(528f, 44f), false, HorizontalAlignment.Left, true);

        MakeLabel(_networkPanel, "通过邀请码加入", 19, new Color("#7fe4ff"),
            new Vector2(36f, 164f), new Vector2(528f, 28f), true, HorizontalAlignment.Left);
        _networkInviteInput = new LineEdit
        {
            Position = new Vector2(36f, 198f),
            Size = new Vector2(360f, 48f),
            MaxLength = 32,
            PlaceholderText = "邀请码或 IPv4[:端口]",
        };
        _networkInviteInput.AddThemeFontOverride("font", _fontBold);
        _networkInviteInput.AddThemeFontSizeOverride("font_size", 16);
        _networkInviteInput.TextSubmitted += _ => JoinNetworkFromInviteUi();
        _networkPanel.AddChild(_networkInviteInput);
        MakeButton(_networkPanel, "加入房间", new Vector2(408f, 198f), new Vector2(156f, 48f),
            JoinNetworkFromInviteUi, 17, HorizontalAlignment.Center);
        MakeLabel(_networkPanel, "向房主索取邀请码，复制粘贴后点击加入或按 Enter。", 13, new Color("#8ea7c8"),
            new Vector2(36f, 252f), new Vector2(528f, 20f), false, HorizontalAlignment.Left);
        _networkPanel.AddChild(new ColorRect
        {
            Position = new Vector2(36f, 282f),
            Size = new Vector2(528f, 1f),
            Color = new Color(0.3f, 0.76f, 0.88f, 0.22f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        MakeLabel(_networkPanel, "创建房间", 19, new Color("#7fe4ff"),
            new Vector2(36f, 294f), new Vector2(528f, 28f), true, HorizontalAlignment.Left);
        MakeLabel(_networkPanel, "邀请 IPv4 · 自动优先 Tailscale，可手填", 13, new Color("#8ea7c8"),
            new Vector2(36f, 324f), new Vector2(348f, 20f), false, HorizontalAlignment.Left);
        _networkAddress = new LineEdit
        {
            Position = new Vector2(36f, 346f),
            Size = new Vector2(348f, 44f),
            Text = NetworkInviteCode.DetectLanAddress() ?? "",
            PlaceholderText = "自动检测，或填写公网 IP",
        };
        _networkAddress.AddThemeFontSizeOverride("font_size", 16);
        _networkPanel.AddChild(_networkAddress);
        void PickAddress(bool tail)
        {
            var ip = NetworkInviteCode.DetectAddress(tail);
            if (ip != null) _networkAddress.Text = ip;
            SetNetworkStatus(ip != null ? $"已选择 {ip}" : tail ? "未找到在线 Tailscale IPv4，请检查连接。" : "未找到可用局域网 IPv4。", ip == null);
        }
        MakeButton(_networkPanel, "读取 Tailscale IPv4", new(36,460), new(256,44), () => PickAddress(true), 15);
        MakeButton(_networkPanel, "读取局域网 IPv4", new(308,460), new(256,44), () => PickAddress(false), 15);
        MakeLabel(_networkPanel, "UDP 端口", 13, new Color("#8ea7c8"),
            new Vector2(408f, 324f), new Vector2(156f, 20f), false, HorizontalAlignment.Left);
        _networkPort = new LineEdit
        {
            Position = new Vector2(408f, 346f),
            Size = new Vector2(156f, 44f),
            Text = NetworkRaceSession.DefaultPort.ToString(),
        };
        _networkPort.AddThemeFontSizeOverride("font_size", 16);
        _networkPanel.AddChild(_networkPort);
        MakeButton(_networkPanel, "创建房间", new Vector2(36f, 400f), new Vector2(528f, 48f),
            HostNetworkFromUi, 17, HorizontalAlignment.Center);
        _networkStatus = MakeLabel(_networkPanel, "输入邀请码加入，或创建房间生成邀请码。", 14, new Color("#a9bdd5"),
            new Vector2(36f, 518f), new Vector2(528f, 42f), false, HorizontalAlignment.Center, true);
        _networkStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        MakeButton(_networkPanel, "关闭 / 离开房间", new Vector2(176f, 626f), new Vector2(248f, 40f),
            CloseNetworkPanel, 14, HorizontalAlignment.Center);

        _networkRoomPanel = MakePanel(_networkScrim, new(64, 42), new(1472, 816),
            new("#081324"), new("#32536c"), 18);
        _networkRoomPanel.Visible = false;
        var room = _networkRoomPanel;
        Color ice = new("#7fe4ff"), muted = new("#99b5cf");
        UseFont(MakeLabel(room, "RACE ROOM", 38, Colors.White, new(36,22), new(320,56), true), _fontDisplay);
        _roomRole = MakeLabel(room, "", 16, ice, new(360,36), new(240,28), true);
        _roomInvite = MakeLabel(room, "", 19, ice, new(690,30), new(364,42), true, HorizontalAlignment.Right);
        _networkCopyButton = MakeButton(room, "复制邀请码", new(1076,26), new(164,48), CopyNetworkInvite, 17);


        MakeButton(room, "离开房间  ESC", new(1256,26), new(180,48), CloseNetworkPanel, 16);
        MakeLabel(room, $"01    全部赛车    /    {GameData.AllVehicles.Length} 辆    ·    点击选择", 18, ice, new(36,106), new(820,32), true);
        _roomScroll = new ScrollContainer { Position = new(36,158), Size = new(852,610),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        room.AddChild(_roomScroll);
        MakePanel(room, new(904,104), new(532,668), new("#102238"), new("#244359"), 14);
        MakeLabel(room, "02    赛道    /    房主选择", 16, ice, new(928,122), new(480,26), true);
        _roomWeather = MakeLabel(room, "", 16, Colors.White, new(928,232), new(292,52), true);
        _roomWeatherCycle = MakeButton(room, "切换天气", new(1240,232), new(168,48), CycleNetworkRoomWeather, 16);
        MakeLabel(room, "房主   /   HOST", 13, muted, new(928,306), new(222,24), true);
        MakeLabel(room, "客人   /   GUEST", 13, muted, new(1178,306), new(222,24), true);
        _roomHostCar = MakeLabel(room, "", 16, Colors.White, new(928,336), new(236,56), true);
        _roomGuestCar = MakeLabel(room, "", 16, Colors.White, new(1178,336), new(236,56), true);
        MakeLabel(room, "03    比赛音乐    /    各自选择", 16, ice, new(928,424), new(316,32), true);
        _roomSound = MakeButton(room, "", new(1262,418), new(146,44), () => { ToggleMusicSetting(); RefreshRoomPanel(); }, 15);
        _roomMusic = MakeSettingsWheel(room, new(928,478), new(480,102), "");
        _roomMusic.SelectionChanged += SelectMusicSetting;
        _roomHint = MakeLabel(room, "", 14, muted, new(928,600), new(480,64), false, HorizontalAlignment.Center, true);
        _roomHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _roomStart = MakeButton(room, "", new(928,684), new(480,62), BeginNetworkRace, 19);
        ApplyCardStyle(_roomStart, true, ice);

        _networkTrackPicker = new OptionButton
        {
            Name = "NetworkTrackPicker",
            Size = new Vector2(528f, 46f),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FitToLongestItem = false,
        };
        _networkScrim.AddChild(_networkTrackPicker);
        ApplyCardStyle(_networkTrackPicker, true, new Color("#7fe4ff"));
        _networkTrackPicker.AddThemeFontOverride("font", _fontBold);
        _networkTrackPicker.AddThemeFontSizeOverride("font_size", 17);
        _networkTrackPicker.AddThemeColorOverride("font_disabled_color", new Color("#d7e3f5"));
        var popup = _networkTrackPicker.GetPopup();
        popup.AddThemeFontOverride("font", _fontBold);
        popup.AddThemeFontSizeOverride("font_size", 16);
        popup.AddThemeConstantOverride("v_separation", 12);
        foreach (var track in GameData.Tracks.OrderByDescending(track => track.IsWorld))
        {
            string group = track.IsWorld ? "世界地图" : "经典地图";
            string name = track.IsWorld ? track.Name : track.ShortName;
            string details = track.Id == "workshop" ? "随机生成" : track.LengthText;
            _networkTrackPicker.AddItem($"{group}   /   {name}   ·   {details}", Array.IndexOf(GameData.Tracks, track));
        }
        _networkTrackPicker.ItemSelected += SelectNetworkTrack;
        BindWheel(_networkTrackPicker, step =>
        {
            if (!_networkTrackPicker.Disabled) SelectNetworkTrack(Mathf.PosMod(_networkTrackPicker.Selected + step, _networkTrackPicker.ItemCount));
        });

        _networkOverlay = new NetworkRaceOverlay { Name = "NetworkRaceOverlay" };
        _uiRoot.AddChild(_networkOverlay);
        _networkOverlay.Configure(_fontDisplay, _fontBold);
    }

    private void OpenNetworkPanel()
    {
        if (_fadePhase != 0) return;
        _networkCityRoute = null;
        _networkScrim.Visible = true;
        RefreshNetworkPanel();
        _audio?.PlayUiClick();
    }

    private void CloseNetworkPanel()
    {
        _network.Close();
        if (!HomeGarageDeck().Contains(_selectedVehicle)) _selectedVehicle = HomeGarageDeck()[0];
        RebuildLobbyVehicle();
        UpdateLobbyUi();
        _networkScrim.Visible = false;
        ReturnToModes();
        _networkRoomPanel.Visible = false;
        _networkPanel.Visible = true;
        _networkStatus.Text = "输入邀请码加入，或创建房间生成邀请码。";
        RefreshNetworkPanel();
        _audio?.PlayUiClick();
    }

    private bool TryReadNetworkPort(out int port)
    {
        return int.TryParse(_networkPort.Text.Trim(), out port) && port > 0 && port <= 65535;
    }

    private void HostNetworkFromUi()
    {
        if (!TryReadNetworkPort(out int port))
        {
            SetNetworkStatus("UDP 端口格式无效，请输入 1–65535。", true);
            return;
        }
        string address = _networkAddress.Text.Trim();
        if (!string.IsNullOrEmpty(address) && !NetworkInviteCode.TryNormalizeAddress(address, out _))
        {
            SetNetworkStatus("邀请地址无效，请填写 IPv4 地址，或留空自动检测。", true);
            return;
        }
        Error error = HostNetworkSession(port, string.IsNullOrEmpty(address) ? null : address);
        switch (error)
        {
            case Error.InvalidParameter:
                SetNetworkStatus("创建失败：邀请地址或端口无效。", true);
                break;
            case Error.Ok:
                break;
            default:
                SetNetworkStatus($"创建失败：{error}。请更换端口后重试。", true);
                break;
        }
    }

    private Error HostNetworkSession(int port, string? inviteAddress = null)
    {
        Error error = _network.Host(port, inviteAddress);
        if (error == Error.Ok)
        {
            _networkScrim.Visible = true;
            _network.UpdateLobbySelection(_selectedTrack, _weatherVariant, _selectedVehicle.Id);
            SetNetworkStatus($"房间已创建 · UDP {port}\n邀请码已生成，复制后发给朋友即可加入。", false);
        }
        RefreshNetworkPanel();
        return error;
    }

    private void JoinNetworkFromInviteUi()
    {
        var fields = _networkInviteInput.Text.Trim().Split(':');
        if (fields.Length <= 2 && fields[0].Split('.').Length == 4 && NetworkInviteCode.TryNormalizeAddress(fields[0], out var ip))
        {
            if (!int.TryParse(fields.Length == 2 ? fields[1] : _networkPort.Text, out int port) || port is < 1 or > 65535)
            { SetNetworkStatus("请输入有效端口 1–65535", true); return; }
            JoinNetworkByInvite(NetworkInviteCode.Encode(ip, port), out _);
            return;
        }
        JoinNetworkByInvite(_networkInviteInput.Text, out _);
    }

    private Error JoinNetworkByInvite(string code, out string error)
    {
        error = "";
        if (!NetworkInviteCode.TryDecode(code, out string address, out int port, out error))
        {
            _networkScrim.Visible = true;
            SetNetworkStatus(error, true);
            return Error.InvalidParameter;
        }
        _networkInviteInput.Text = NetworkInviteCode.Encode(address, port);
        Error joinError = JoinNetworkSession(address, port);
        if (joinError == Error.Ok)
        {
            GD.Print($"[Network] joining via invite code={_networkInviteInput.Text} address={address} port={port}");
            return joinError;
        }
        error = $"加入失败：{joinError}";
        _networkScrim.Visible = true;
        SetNetworkStatus(error, true);
        return joinError;
    }

    private Error JoinNetworkSession(string address, int port)
    {
        Error error = _network.Join(address, port, _selectedVehicle.Id);
        if (error == Error.Ok)
        {
            _networkScrim.Visible = true;
            SetNetworkStatus($"正在连接主机 {address}:{port}……", false);
        }
        RefreshNetworkPanel();
        return error;
    }

    private void CopyNetworkInvite()
    {
        if (string.IsNullOrEmpty(_network.InviteCode)) return;
        DisplayServer.ClipboardSet(_network.InviteCode);
        SetNetworkStatus("邀请码已复制到剪贴板，发给朋友即可加入。", false);
        _roomHint.Text = "邀请码已复制";
        _audio?.PlayUiClick();
    }

    private void SetNetworkStatus(string text, bool error)
    {
        if (_networkStatus == null) return;
        _networkStatus.Text = text;
        _networkStatus.AddThemeColorOverride("font_color", error ? new Color("#ff9caa") : new Color("#a9bdd5"));
        RefreshNetworkPanel();
    }

    private void RefreshNetworkPanel()
    {
        if (_networkTrackPicker == null) return;
        bool hosting = _network.Active && _network.IsHost;
        bool inRoom = _network.Active && _network.State is NetworkRaceState.Lobby or NetworkRaceState.Hosting;
        _networkPanel.Visible = !inRoom;
        _networkRoomPanel.Visible = inRoom && _networkScrim.Visible;
        bool hasInvite = hosting && !string.IsNullOrEmpty(_network.InviteCode);
        _networkCopyButton.Disabled = !hasInvite;
        _networkTrackPicker.Position = inRoom
            ? _networkRoomPanel.Position + new Vector2(928, 162)
            : _networkPanel.Position + new Vector2(36f, 568f);
        _networkTrackPicker.Size = new(inRoom ? 480 : 528, 48);
        _networkTrackPicker.Disabled = _network.Active && !hosting;
        RefreshNetworkTrackPicker();
        if (inRoom) RefreshRoomPanel();
    }

    private void RefreshNetworkTrackPicker()
    {
        int cityIndex = GameData.Tracks.Length;
        var workshop = GameData.Track("workshop");
        int workshopItem = _networkTrackPicker.GetItemIndex(Array.IndexOf(GameData.Tracks, workshop));
        if (workshopItem >= 0) _networkTrackPicker.SetItemText(workshopItem,
            _selectedTrack == workshop ? $"工坊   /   {workshop.ModeLabel}   ·   {workshop.LengthText}  ·  R 换图" : "工坊   /   随机生成");
        if (_selectedTrack.CityRouteNumber > 0) _networkCityRoute = _selectedTrack;
        if (_networkCityRoute != null)
        {
            string city = _networkCityRoute.Layout == "hongkong" ? "香港" : "日内瓦";
            string label = $"城市工坊   /   {city} {_networkCityRoute.CityRouteNumber:00}   ·   {_networkCityRoute.LengthText}";
            if (_networkTrackPicker.ItemCount == cityIndex) _networkTrackPicker.AddItem(label, cityIndex);
            else _networkTrackPicker.SetItemText(cityIndex, label);
        }
        else if (_networkTrackPicker.ItemCount > cityIndex) _networkTrackPicker.RemoveItem(cityIndex);
        int trackIndex = _selectedTrack.CityRouteNumber > 0 ? cityIndex : Array.IndexOf(GameData.Tracks, _selectedTrack);
        _networkTrackPicker.Select(_networkTrackPicker.GetItemIndex(trackIndex));
    }

    private void RefreshRoomPanel()
    {
        bool host = _network.IsHost;
        bool guestReady = _network.RemotePeerId != 0 && _network.State == NetworkRaceState.Lobby;
        PopulateRoomCars();
        foreach (var (button, car) in _roomCars) ApplyCardStyle(button, car == _selectedVehicle, new("#65e0ef"));
        _roomMusic.SetItems(GameMusic.Tracks.Select(t => t.Title).ToArray(), _gameMusic.SelectedTrackIndex);
        _roomSound.Text = _gameMusic.Enabled ? "音乐已开" : "音乐已关";
        _roomRole.Text = host ? "HOST · 房主" : "GUEST · 已加入";
        _roomInvite.Text = string.IsNullOrEmpty(_network.InviteCode) ? "邀请码由房主提供" : _network.InviteCode;
        VehicleDef hostCar = host ? _selectedVehicle : GameData.Vehicle(_network.HostVehicleId);
        VehicleDef guestCar = host ? GameData.Vehicle(_network.RemoteVehicleId) : _selectedVehicle;
        string[] weatherNames = { "晴朗", "多云", "雨雾" };
        _roomHostCar.Text = $"{hostCar.ShortName}\n{hostCar.ClassName} · {hostCar.Drive}";
        _roomGuestCar.Text = guestReady ? $"{guestCar.ShortName}\n{guestCar.ClassName} · {guestCar.Drive}" : "等待玩家 2 加入…";
        int weather = host ? _weatherVariant : _network.LobbyWeather;
        _roomWeather.Text = $"{weatherNames[Mathf.Clamp(weather, 0, 2)]}\n全局同步天气预设";
        _roomWeatherCycle.Disabled = !host;
        _roomHint.Text = host ? guestReady ? "地图与天气同步给双方，确认选车后即可发车。" : "复制右上角邀请码发给朋友。等待时可选车和设置赛道。"
            : "地图与天气由房主选择。你可以更换自己的赛车和音乐。";
        _roomStart.Disabled = !host || !guestReady || _network.WaitingForCityRoute || !_selectedTrack.Available;
        _roomStart.Text = !_selectedTrack.Available ? "地图未安装" : !host ? "等待房主发车" : guestReady ? "开始比赛   →" : "等待玩家 2 加入";
        if (_network.WaitingForCityRoute)
        {
            _roomStart.Text = "等待客人确认城市线路";
            _roomHint.Text = "若客人版本较早，请切换至正式地图或经典工坊。";
        }
    }

    private void OnNetworkGuestJoined()
    {
        if (_network.IsHost)
        {
            SyncHostLobbySelection();
        }
        else
        {
            ApplySynchronizedLobby();
        }
        SetNetworkStatus(
            _network.IsHost
                ? "玩家 2 已加入 · " + _network.RemoteVehicleId + "\n赛道和天气由你决定，可以发车。"
                : "已连接主机。等待主机选择赛道并发车……",
            false);
        if (!_network.IsHost && _networkQaLobbyReconnectAtJoin && !_networkQaLobbyReconnectTriggered)
            CallDeferred("ForceLobbyReconnectQa");
    }

    private void SyncHostLobbySelection()
    {
        if (!_network.IsHost || _network.State is not (NetworkRaceState.Hosting or NetworkRaceState.Lobby)) return;
        _network.UpdateLobbySelection(_selectedTrack, _weatherVariant, _selectedVehicle.Id);
        _networkRemoteVehicleId = _network.RemoteVehicleId;
        RefreshNetworkPanel();
    }

    private void ApplySynchronizedLobby()
    {
        if (_network.IsHost || _screen != RootScreen.Lobby) return;
        _selectedTrack = _network.LobbyTrack;
        _workshopSource = _selectedTrack.CityRouteNumber > 0 ? _selectedTrack.Layout : "classic";
        _weatherVariant = Mathf.Clamp(_network.LobbyWeather, 0, 2);
        _networkRemoteVehicleId = _network.HostVehicleId;
        UpdateLobbyUi();
        RefreshNetworkPanel();
    }

    private void OnNetworkLobbyChanged()
    {
        if (!_network.Active || _screen != RootScreen.Lobby) return;
        if (_network.IsHost)
        {
            _networkRemoteVehicleId = _network.RemoteVehicleId;
            RefreshNetworkPanel();
            if (_network.State == NetworkRaceState.Lobby && !_network.WaitingForCityRoute &&
                (_networkAutoStart || (_networkQaLobbyReconnectHost && _network.ReconnectsSucceeded > 0)))
                CallDeferred("BeginNetworkRace");
            return;
        }
        ApplySynchronizedLobby();
    }

    private void SelectNetworkTrack(long item)
    {
        if (_network.Active && !_network.IsHost) return;
        int trackIndex = _networkTrackPicker.GetItemId((int)item);
        if (trackIndex == GameData.Tracks.Length && _networkCityRoute != null)
        {
            _selectedTrack = _networkCityRoute;
            _workshopSource = _selectedTrack.Layout;
            _workshopRolled = true;
            UpdateLobbyUi();
        }
        else SelectTrack(trackIndex);
        SyncHostLobbySelection();
    }

    private void PopulateRoomCars()
    {
        var deck = GameData.AllVehicles;
        if (_roomCars.Count == deck.Length) return;
        foreach (Node child in _roomScroll.GetChildren()) { _roomScroll.RemoveChild(child); child.QueueFree(); }
        _roomCars.Clear();
        var grid = new GridContainer { Columns = 5 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 12);
        _roomScroll.AddChild(grid);
        foreach (var car in deck)
        {
            var button = MakeButton(grid, "", Vector2.Zero, new(158,110), () =>
            {
                if (_selectedVehicle == car || _network.InRace) return;
                _selectedVehicle = car;
                _audio?.PlayUiClick();
                _audio?.SetVehicle(car.Id);
                if (_network.IsHost) SyncHostLobbySelection();
                else _network.UpdateVehicle(car.Id);
                RefreshRoomPanel();
            });
            button.CustomMinimumSize = new(158,110);
            button.TooltipText = car.Name + "  /  " + car.ClassName + "  ·  " + car.Drive;
            AddGalleryVehicleVisual(button, car, new(8,6), new(142,72), false, false);
            MakeLabel(button, car.ShortName, 13, Colors.White, new(2,80), new(154,24), true, HorizontalAlignment.Center).MouseFilter = Control.MouseFilterEnum.Ignore;
            _roomCars.Add((button, car));
        }
    }

    private void CycleNetworkRoomWeather()
    {
        if (!_network.IsHost || _screen != RootScreen.Lobby) return;
        _weatherVariant = (_weatherVariant + 1) % 3;
        PlayerProfile.SetWeatherVariant(_weatherVariant);
        SyncHostLobbySelection();
        _audio?.PlayUiClick();
    }

    private void OnNetworkCountdownPrepared()
    {
        if (_networkOverlay != null)
            _networkOverlay.UpdateFrom(_network, _selectedTrack.ShortName,
                _network.IsHost ? _selectedVehicle.ShortName : GameData.Vehicle(_network.HostVehicleId).ShortName,
                _network.IsHost ? GameData.Vehicle(_network.RemoteVehicleId).ShortName : _selectedVehicle.ShortName);
        _audio?.PlayUiClick();
    }

    private void OnNetworkCountdownStarted(float seconds)
    {
        GD.Print($"[Network] synchronized countdown armed seconds={seconds:0.00}");
        if (_networkOverlay != null)
            _networkOverlay.UpdateFrom(_network, _selectedTrack.ShortName,
                _network.IsHost ? _selectedVehicle.ShortName : GameData.Vehicle(_network.HostVehicleId).ShortName,
                _network.IsHost ? GameData.Vehicle(_network.RemoteVehicleId).ShortName : _selectedVehicle.ShortName);
    }

    private void ForceLobbyReconnectQa()
    {
        if (_networkQaLobbyReconnectTriggered || _screen != RootScreen.Lobby) return;
        _networkQaLobbyReconnectTriggered = _network.ForceReconnectForQa();
        if (_networkQaLobbyReconnectTriggered) GD.Print("[NetworkQa] intentional lobby transport reconnect");
    }

    private void OnNetworkGuestLeft()
    {
        SetNetworkStatus("玩家 2 已断开。房间保留，等待其重连或新玩家加入。", true);
        RefreshNetworkPanel();
    }

    private void OnNetworkReconnectingStarted(string message)
    {
        GD.Print("[Network] reconnect status: " + message);
        if (_screen == RootScreen.Lobby)
        {
            _networkScrim.Visible = true;
            SetNetworkStatus(message, true);
        }
        else
        {
            ShowToast(message, new Color("#ffd166"));
        }
    }

    private void OnNetworkReconnected(string message)
    {
        if (_network.ReturnRequested) _network.RequestRoom();
        GD.Print("[Network] reconnect restored: " + message);
        if (_screen == RootScreen.Lobby)
        {
            _networkScrim.Visible = true;
            SetNetworkStatus(message, false);
        }
        else
        {
            ShowToast(message, new Color("#7bf1a8"));
        }
    }

    private void BeginNetworkRace()
    {
        if (!_network.IsHost || _network.State != NetworkRaceState.Lobby || !_selectedTrack.Available) return;
        var start = new NetworkRaceStart(
            _network.LobbyTrackId, _selectedTrack.Seed, (int)_selectedTrack.Theme,
            _weatherVariant, _selectedVehicle.Id, _network.RemoteVehicleId);
        if (!_network.BeginRace(start)) return;
        _networkRemoteVehicleId = start.GuestVehicleId;
        _networkScrim.Visible = false;
        BeginFadeToRace();
    }

    private void OnNetworkRaceStart(NetworkRaceStart start)
    {
        _selectedTrack = _network.LobbyTrack;
        if (_selectedTrack.Id == "workshop")
        {
            if (_selectedTrack.CityRouteNumber == 0)
                GameData.PrepareWorkshopRun(start.WorkshopSeed, start.WorkshopTheme);
            _workshopRolled = true;
            _workshopVisited = true;
        }
        _weatherVariant = Mathf.Clamp(start.Weather, 0, 2);
        _selectedVehicle = GameData.Vehicle(start.GuestVehicleId);
        _networkRemoteVehicleId = start.HostVehicleId;
        _networkScrim.Visible = false;
        BeginFadeToRace();
    }

    private void OnNetworkConnectionFailed(string message)
    {
        GD.Print("[Network] disconnected: " + message);
        if (_raceLoad != null)
        {
            CancelRaceLoad();
            ShowLobby();
        }
        if (_networkQa && _networkQaExpectReconnect)
        {
            _networkQaCompleted = true;
            GD.Print("[NetworkQa] RECONNECT FAIL message=" + message);
            GetTree().Quit(1);
            return;
        }
        if (_fadePhase != 0)
        {
            _fadePhase = 0;
            _fadeMidAction = null;
            _fadeAlpha = 0f;
            _fadeRect.Color = new Color(0.008f, 0.012f, 0.024f, 0f);
        }
        if (_screen == RootScreen.Lobby)
        {
            _networkScrim.Visible = true;
            SetNetworkStatus(message, true);
            return;
        }
        _networkPendingLobbyMessage = message;
        if (_networkQa && _networkQaExpectDisconnect) _networkQaDisconnectObserved = true;
        BeginFadeToLobby();
    }

    private void OnNetworkSnapshot(NetworkRaceSnapshot snapshot)
    {
        if (_network.IsHost || !_network.InRace || _physics == null || _opponent == null) return;
        _raceTime = snapshot.RaceTime;
        _networkLastHostPosition = snapshot.HostPosition;
        _opponent.SetNetworkPose(snapshot.HostPosition, snapshot.HostVelocity, snapshot.HostYaw);
        _opponent.ApplyNetworkProgress(snapshot.HostRaceS, snapshot.HostFinished, snapshot.HostFinishTime);
        _playerRaceS = snapshot.GuestRaceS;
        _networkLocalPosition = snapshot.GuestPosition;
        _networkLocalVelocity = snapshot.GuestVelocity;
        _networkLocalYaw = snapshot.GuestYaw;
        _networkLocalSnapshotAge = 0f;
        _networkLocalPoseReady = true;
        _physics.Fuel = snapshot.GuestFuel;
        _physics.TotalDistance = snapshot.GuestDistance;
        _networkQaGuestHits = snapshot.GuestHits;
        _networkQaHostHits = snapshot.HostHits;
        if (snapshot.HostFinished && !_networkOpponentFinishNotified)
        {
            _networkOpponentFinishNotified = true;
            ShowToast("主机玩家已冲线 · 继续比赛争取完赛", new Color("#ffd166"));
        }
        if (snapshot.GuestFinished && _screen == RootScreen.Racing)
        {
            _playerFinishTime = snapshot.GuestFinishTime;
            _raceTime = snapshot.GuestFinishTime;
            ShowResults(snapshot.GuestFuelOut ? "燃油耗尽 · 未完赛" : "冲线完成", snapshot.GuestFuelOut);
        }
    }

    private void ApplyNetworkLocalCorrection(float dt)
    {
        if (!_networkLocalPoseReady || _physics == null) return;
        _networkLocalSnapshotAge += dt;
        Vector3 predicted = _networkLocalPosition + _networkLocalVelocity * Mathf.Min(_networkLocalSnapshotAge, 0.12f);
        float error = _physics.Position.DistanceTo(predicted);
        if (error > 14f)
        {
            _physics.Position = predicted;
            _physics.Velocity = _networkLocalVelocity;
            _physics.Yaw = _networkLocalYaw;
            _physics.Proj = _physics.Route.Project(predicted);
            _physics.HintIndex = _physics.Proj.Index;
            _prevRaceS = _physics.Proj.S;
        }
        else if (error > 0.9f)
        {
            float weight = 1f - Mathf.Exp(-dt * 5f);
            _physics.Position = _physics.Position.Lerp(predicted, weight);
            _physics.Velocity = _physics.Velocity.Lerp(_networkLocalVelocity, weight);
            _physics.Yaw = Mathf.LerpAngle(_physics.Yaw, _networkLocalYaw, weight);
        }
    }

    private void BroadcastNetworkSnapshot()
    {
        if (!_network.IsHost || !_network.InRace || _physics == null || _opponent == null) return;
        _network.SendSnapshot(
            _physics, _opponent.Physics, _playerRaceS, _screen == RootScreen.Results, _playerFinishTime,
            _opponent.RaceS, _opponent.Finished, _opponent.FinishTime, _raceTime, _networkOpponentFuelOut);
    }

    private void UpdateNetworkAfterLocalFinish(float dt)
    {
        if (_network.IsHost)
        {
            _raceTime += dt;
            if (_opponent != null && !_opponent.Finished)
            {
                _opponent.AdvancePlayer(dt, _raceTime, _network.RemoteInput());
                if (!_opponent.Finished && _opponent.Physics.FuelEmpty) _networkOpponentFuelOut = true;
                if (_opponent.Physics.FuelEmpty) _opponent.MarkFinished(_raceTime);
            }
            _networkSnapshotTimer -= dt;
            if (_networkSnapshotTimer <= 0f)
            {
                BroadcastNetworkSnapshot();
                _networkSnapshotTimer = 0.05f;
            }
        }
        else
        {
            _opponent?.AdvanceRemote(dt);
        }
    }

    private void ShowPendingNetworkMessage()
    {
        if (_networkPendingLobbyMessage == null) return;
        string message = _networkPendingLobbyMessage;
        _networkPendingLobbyMessage = null;
        _networkScrim.Visible = true;
        SetNetworkStatus(message, true);
        if (_networkQaDisconnectObserved) _captureFrame = _frameCounter + 4;
    }

    private void UpdateNetworkQa()
    {
        if (!_networkQa || _networkQaCompleted || !_network.InRace || _physics == null || _opponent == null) return;
        if (_roomReplayQa && _network.RaceRunning && _raceTime > 2f)
        {
            if (_roomReplayRound > 0)
            {
                if (_network.IsHost && _raceTime < 4f) return;
                GD.Print($"[RoomReplay] PASS round=2 peer={_network.RemotePeerId} vehicle={_selectedVehicle.Id}");
                _networkQaCompleted = true;
                GetTree().Quit();
                return;
            }
            if (_network.IsHost && _screen == RootScreen.Racing)
            {
                _opponent.MarkFinished(_raceTime);
                ShowResults("QA", true);
                BroadcastNetworkSnapshot();
            }
            if (_screen == RootScreen.Results && !_network.ReturnRequested && _resultsExit.Visible && _resultsRestartButton.Visible)
                BeginFadeToRace();
            return;
        }
        if (_networkQaDisconnectAtSix && _raceTime >= 6f)
        {
            GD.Print("[NetworkQa] intentional client disconnect");
            _networkQaCompleted = true;
            _network.Close();
            GetTree().Quit();
            return;
        }
        if (_networkQaFinish)
        {
            if (_screen == RootScreen.Results && _opponent.Finished)
            {
                _networkQaCompleted = true;
                _captureFrame = _frameCounter + 4;
            }
            return;
        }
        if (_networkQaReconnectAtSix && !_networkQaReconnectTriggered && _raceTime >= 6f && !_network.IsHost)
        {
            _networkQaReconnectTriggered = _network.ForceReconnectForQa();
            if (_networkQaReconnectTriggered) GD.Print("[NetworkQa] intentional transport reconnect at 6s");
        }
        bool transportRestored = !_network.Reconnecting && (!_network.IsHost || _network.RemotePeerId != 0);
        if (_raceTime >= 12f && transportRestored && (!_networkQaExpectReconnect || _network.ReconnectsSucceeded > 0))
        {
            _networkQaCompleted = true;
            SaveScreenshotAndQuit();
            return;
        }
        if (!_networkQaStartSet)
        {
            _networkQaStartPosition = _physics.Position;
            _networkQaRemoteStartPosition = _opponent.Physics.Position;
            _networkQaStartSet = true;
        }
        if (_network.IsHost && !_networkQaCollisionInjected && _raceTime >= 3f)
        {
            _networkQaCollisionInjected = true;
            Vector3 tangent = _opponent.Physics.Proj.Tangent;
            tangent.Y = 0f;
            tangent = tangent.Normalized();
            Vector3 side = new(tangent.Z, 0f, -tangent.X);
            float lateral = _opponent.Physics.Proj.Lateral;
            _physics.ResetAt(_opponent.Physics.Proj.S, refuel: true, lateral + 1.55f);
            _physics.Velocity = tangent * 22f - side * 12f;
            _opponent.Physics.Velocity = tangent * 20f;
            _prevRaceS = _physics.Proj.S;
            GD.Print("[NetworkQa] collision injected through authoritative host physics");
        }
        if (!_network.IsHost && _networkLocalPoseReady)
        {
            Vector3 predicted = _networkLocalPosition + _networkLocalVelocity * Mathf.Min(_networkLocalSnapshotAge, 0.12f);
            _networkQaMaxLocalError = Mathf.Max(_networkQaMaxLocalError, _physics.Position.DistanceTo(predicted));
            _networkQaMaxRemoteError = Mathf.Max(_networkQaMaxRemoteError, _opponent.Physics.Position.DistanceTo(_networkLastHostPosition));
        }
    }

    private int NetworkQaExitCode()
    {
        if (!_networkQa) return 0;
        if (_networkQaDisconnectObserved)
        {
            GD.Print($"[NetworkQa] DISCONNECT PASS returnedToLobby={_screen == RootScreen.Lobby} messageVisible={_networkScrim.Visible}");
            return _screen == RootScreen.Lobby && _networkScrim.Visible ? 0 : 1;
        }
        float moved = _physics?.Position.DistanceTo(_networkQaStartPosition) ?? 0f;
        float remoteMoved = _opponent?.Physics.Position.DistanceTo(_networkQaRemoteStartPosition) ?? 0f;
        if (_networkQaFinish)
        {
            bool finishOk = _screen == RootScreen.Results && _resultsPanel.Visible
                            && _opponent != null && _opponent.Finished && _playerFinishTime > 0f
                            && (_network.IsHost ? _network.SnapshotsSent > 30 : _network.SnapshotsReceived > 30)
                            && (!_networkQaExpectReconnect || _network.ReconnectsSucceeded > 0);
            GD.Print($"[NetworkQa] FINISH {(finishOk ? "PASS" : "FAIL")} role={(_network.IsHost ? "host" : "client")} " +
                     $"playerTime={_playerFinishTime:0.00} opponentTime={_opponent?.FinishTime:0.00} " +
                     $"position={PlayerPosition(true)} snapshots={_network.SnapshotsSent}/{_network.SnapshotsReceived}");
            return finishOk ? 0 : 1;
        }
        bool started = _networkQaStartSet && moved > 20f && remoteMoved > 20f;
        bool ok = _network.IsHost
            ? started && _network.InputsReceived > 20 && _network.SnapshotsSent > 30
              && _physics != null && _physics.VehicleHits > 0
              && _opponent != null && _opponent.Physics.VehicleHits > 0
            : started && _network.SnapshotsReceived > 30
              && _networkQaGuestHits > 0 && _networkQaHostHits > 0
              && _networkQaMaxLocalError < 24f && _networkQaMaxRemoteError < 15f;
        ok = ok && (!_networkQaExpectReconnect || _network.ReconnectsSucceeded > 0);
        GD.Print($"[NetworkQa] RESULT {(ok ? "PASS" : "FAIL")} role={(_network.IsHost ? "host" : "client")} " +
                 $"inputs={_network.InputsReceived} sent={_network.SnapshotsSent} received={_network.SnapshotsReceived} " +
                 $"moved={moved:0.0}m remoteMoved={remoteMoved:0.0}m hits={_physics?.VehicleHits}/{_opponent?.Physics.VehicleHits} " +
                 $"replicatedHits={_networkQaHostHits}/{_networkQaGuestHits} maxLocalError={_networkQaMaxLocalError:0.00}m " +
                 $"maxRemoteError={_networkQaMaxRemoteError:0.00}m reconnects={_network.ReconnectsSucceeded}");
        return ok ? 0 : 1;
    }

    private void StartNetworkFromCommandLine()
    {
        string[] args = OS.GetCmdlineUserArgs();
        _networkQa = args.Contains("--network-qa");
        _roomReplayQa = _networkQa && args.Contains("--room-replay-qa") && !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("APEX_PROFILE_PATH"));
        _networkQaFinish = args.Contains("--network-finish-qa");
        _networkQaDisconnectAtSix = args.Contains("--network-disconnect-client");
        _networkQaExpectDisconnect = args.Contains("--network-expect-disconnect");
        _networkQaReconnectAtSix = args.Contains("--network-reconnect-client");
        _networkQaExpectReconnect = _networkQaReconnectAtSix || args.Contains("--network-expect-reconnect");
        _networkQaLobbyReconnectAtJoin = args.Contains("--network-lobby-reconnect-client");
        _networkQaLobbyReconnectHost = args.Contains("--network-lobby-reconnect-host");
        _networkQaExpectReconnect = _networkQaExpectReconnect || _networkQaLobbyReconnectAtJoin || _networkQaLobbyReconnectHost;
        _networkAutoStart = (args.Contains("--network-autostart") || _networkQa)
                            && !(_networkQaLobbyReconnectAtJoin || _networkQaLobbyReconnectHost);
        int port = NetworkRaceSession.DefaultPort;
        string? portText = ArgValue("--network-port=");
        if (portText != null && (!int.TryParse(portText, out port) || port <= 0 || port > 65535))
        {
            GD.Print("[Network] invalid port=" + portText);
            return;
        }
        if (args.Contains("--network-host"))
        {
            Error error = HostNetworkSession(port, ArgValue("--network-advertise="));
            if (error != Error.Ok) GD.Print($"[Network] host failed error={error}");
            return;
        }
        string? invite = ArgValue("--network-invite=");
        if (invite != null)
        {
            if (JoinNetworkByInvite(invite, out string inviteError) != Error.Ok)
                GD.Print("[Network] invite failed: " + inviteError);
            return;
        }
        string? joinAddress = ArgValue("--network-join=");
        if (joinAddress != null)
        {
            Error error = JoinNetworkSession(joinAddress, port);
            if (error != Error.Ok) GD.Print($"[Network] join failed error={error}");
        }

        string? ArgValue(string prefix)
        {
            foreach (string arg in args)
                if (arg.StartsWith(prefix, StringComparison.Ordinal)) return arg[prefix.Length..];
            return null;
        }
    }
}
