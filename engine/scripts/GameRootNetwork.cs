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
    private Label _networkInviteCode = null!;
    private Label _networkStatus = null!;
    private Panel _networkInviteCard = null!;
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
    private Button _roomHostCarCycle = null!;
    private Button _roomGuestCarCycle = null!;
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
            "创建房间生成邀请码，第二位玩家输入邀请码即可加入。\n局域网直接可用；跨网需主机开放 UDP 端口，双方使用相同版本。",
            14, new Color("#a9bdd5"), new Vector2(36f, 108f), new Vector2(528f, 44f), false, HorizontalAlignment.Left, true);

        MakeLabel(_networkPanel, "通过邀请码加入", 19, new Color("#7fe4ff"),
            new Vector2(36f, 164f), new Vector2(528f, 28f), true, HorizontalAlignment.Left);
        _networkInviteInput = new LineEdit
        {
            Position = new Vector2(36f, 198f),
            Size = new Vector2(360f, 48f),
            MaxLength = 32,
            PlaceholderText = "粘贴邀请码，例如 APEX-7K2M-9Q4X-T8NB",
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
        MakeLabel(_networkPanel, "邀请地址（留空自动检测局域网 IP）", 13, new Color("#8ea7c8"),
            new Vector2(36f, 324f), new Vector2(348f, 20f), false, HorizontalAlignment.Left);
        _networkAddress = new LineEdit
        {
            Position = new Vector2(36f, 346f),
            Size = new Vector2(348f, 44f),
            Text = NetworkInviteCode.DetectLanAddress() ?? "127.0.0.1",
            PlaceholderText = "自动检测，或填写公网 IP",
        };
        _networkAddress.AddThemeFontSizeOverride("font_size", 16);
        _networkPanel.AddChild(_networkAddress);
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
        MakeButton(_networkPanel, "创建房间", new Vector2(36f, 400f), new Vector2(256f, 48f),
            HostNetworkFromUi, 17, HorizontalAlignment.Center);
        _networkCopyButton = MakeButton(_networkPanel, "复制邀请码", new Vector2(308f, 400f), new Vector2(256f, 48f),
            CopyNetworkInvite, 17, HorizontalAlignment.Center);
        _networkCopyButton.Disabled = true;
        _networkInviteCard = MakePanel(_networkPanel, new Vector2(36f, 458f), new Vector2(528f, 52f),
            new Color(0.035f, 0.07f, 0.115f, 0.98f), new Color(0.3f, 0.76f, 0.88f, 0.65f), 10);
        _networkInviteCard.Visible = false;
        _networkInviteCode = MakeLabel(_networkInviteCard, "", 27, new Color("#8ff3ff"),
            new Vector2(0f, 8f), new Vector2(528f, 38f), true, HorizontalAlignment.Center);
        UseFont(_networkInviteCode, _fontDisplay);
        _networkStatus = MakeLabel(_networkPanel, "输入邀请码加入，或创建房间生成邀请码。", 14, new Color("#a9bdd5"),
            new Vector2(36f, 518f), new Vector2(528f, 42f), false, HorizontalAlignment.Center, true);
        _networkStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        MakeButton(_networkPanel, "关闭 / 离开房间", new Vector2(176f, 626f), new Vector2(248f, 40f),
            CloseNetworkPanel, 14, HorizontalAlignment.Center);

        _networkRoomPanel = MakePanel(_networkScrim, new Vector2(500f, 96f), new Vector2(600f, 700f),
            new Color(0.022f, 0.038f, 0.068f, 0.992f), new Color(0.46f, 0.78f, 0.9f, 0.86f), 18);
        _networkRoomPanel.Visible = false;
        UseFont(MakeLabel(_networkRoomPanel, "RACE ROOM", 40, Colors.White,
            new Vector2(34f, 22f), new Vector2(340f, 54f), true), _fontDisplay);
        _roomRole = MakeLabel(_networkRoomPanel, "", 13, new Color("#7fe4ff"),
            new Vector2(350f, 38f), new Vector2(216f, 24f), true, HorizontalAlignment.Right);
        MakeLabel(_networkRoomPanel, "双端房间小窗 · 准备完成后自动进入同步倒计时", 14, new Color("#9db8d5"),
            new Vector2(36f, 78f), new Vector2(528f, 24f), false, HorizontalAlignment.Left);

        Panel inviteCard = MakePanel(_networkRoomPanel, new Vector2(36f, 116f), new Vector2(528f, 62f),
            new Color(0.035f, 0.075f, 0.12f, 0.96f), new Color(0.36f, 0.76f, 0.9f, 0.5f), 10);
        MakeLabel(inviteCard, "ROOM INVITE", 10, new Color("#7394b9"),
            new Vector2(16f, 9f), new Vector2(180f, 16f), true);
        _roomInvite = MakeLabel(inviteCard, "", 22, new Color("#8ff3ff"),
            new Vector2(16f, 27f), new Vector2(496f, 28f), true);
        UseFont(_roomInvite, _fontDisplay);

        MakeLabel(_networkRoomPanel, "01  房主选择比赛地图", 12, new Color("#8fb0d2"),
            new Vector2(36f, 202f), new Vector2(280f, 18f), true);

        MakeLabel(_networkRoomPanel, "02  房主赛车", 12, new Color("#8fb0d2"),
            new Vector2(36f, 292f), new Vector2(250f, 18f), true);
        _roomHostCar = MakeLabel(_networkRoomPanel, "", 19, Colors.White,
            new Vector2(36f, 318f), new Vector2(344f, 44f), true);
        _roomHostCarCycle = MakeButton(_networkRoomPanel, "更换赛车", new Vector2(402f, 314f), new Vector2(162f, 48f),
            CycleNetworkRoomHostCar, 16, HorizontalAlignment.Center);

        MakeLabel(_networkRoomPanel, "03  客人赛车 · 由客人自行调整", 12, new Color("#8fb0d2"),
            new Vector2(36f, 382f), new Vector2(360f, 18f), true);
        _roomGuestCar = MakeLabel(_networkRoomPanel, "", 19, Colors.White,
            new Vector2(36f, 408f), new Vector2(344f, 44f), true);
        _roomGuestCarCycle = MakeButton(_networkRoomPanel, "调整我的车", new Vector2(402f, 404f), new Vector2(162f, 48f),
            CycleNetworkRoomGuestCar, 16, HorizontalAlignment.Center);

        MakeLabel(_networkRoomPanel, "04  天气条件", 12, new Color("#8fb0d2"),
            new Vector2(36f, 472f), new Vector2(250f, 18f), true);
        _roomWeather = MakeLabel(_networkRoomPanel, "", 17, new Color("#d7e3f5"),
            new Vector2(36f, 496f), new Vector2(344f, 40f), true);
        _roomWeatherCycle = MakeButton(_networkRoomPanel, "切换天气", new Vector2(402f, 490f), new Vector2(162f, 46f),
            CycleNetworkRoomWeather, 15, HorizontalAlignment.Center);

        _roomHint = MakeLabel(_networkRoomPanel, "", 13, new Color("#a9bdd5"),
            new Vector2(36f, 552f), new Vector2(528f, 38f), false, HorizontalAlignment.Center, true);
        _roomHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _roomStart = MakeButton(_networkRoomPanel, "双方就绪 · 开始同步倒计时", new Vector2(72f, 598f), new Vector2(456f, 48f),
            BeginNetworkRace, 17, HorizontalAlignment.Center);
        MakeButton(_networkRoomPanel, "离开房间", new Vector2(192f, 654f), new Vector2(216f, 34f),
            CloseNetworkPanel, 13, HorizontalAlignment.Center);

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

        _networkOverlay = new NetworkRaceOverlay { Name = "NetworkRaceOverlay" };
        _uiRoot.AddChild(_networkOverlay);
        _networkOverlay.Configure(_fontDisplay, _fontBold, _fontNumeric);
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
            SetNetworkStatus("邀请地址无效，请填写 IPv4 地址，或留空自动检测局域网 IP。", true);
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
        bool inRoom = _network.Active && _network.State == NetworkRaceState.Lobby;
        _networkPanel.Visible = !inRoom;
        _networkRoomPanel.Visible = inRoom && _networkScrim.Visible;
        bool hasInvite = hosting && !string.IsNullOrEmpty(_network.InviteCode);
        _networkInviteCard.Visible = hasInvite;
        if (hasInvite) _networkInviteCode.Text = _network.InviteCode;
        _networkCopyButton.Disabled = !hasInvite;
        _networkTrackPicker.Position = inRoom
            ? _networkRoomPanel.Position + new Vector2(36f, 224f)
            : _networkPanel.Position + new Vector2(36f, 568f);
        _networkTrackPicker.Disabled = _network.Active && !hosting;
        RefreshNetworkTrackPicker();
        if (inRoom) RefreshRoomPanel();
    }

    private void RefreshNetworkTrackPicker()
    {
        int cityIndex = GameData.Tracks.Length;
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
        bool guestReady = _network.RemotePeerId != 0;
        _roomRole.Text = host ? "HOST · 房主" : "GUEST · 已加入";
        _roomInvite.Text = string.IsNullOrEmpty(_network.InviteCode) ? "邀请码由房主提供" : _network.InviteCode;
        VehicleDef hostCar = host ? _selectedVehicle : GameData.Vehicle(_network.HostVehicleId);
        VehicleDef guestCar = host ? GameData.Vehicle(_network.RemoteVehicleId) : _selectedVehicle;
        string[] weatherNames = { "晴朗", "多云", "雨雾" };
        _roomHostCar.Text = $"{hostCar.ShortName}\n{hostCar.ClassName} · {hostCar.Drive}";
        _roomGuestCar.Text = guestReady ? $"{guestCar.ShortName}\n{guestCar.ClassName} · {guestCar.Drive}" : "等待玩家 2 加入…";
        int weather = host ? _weatherVariant : _network.LobbyWeather;
        _roomWeather.Text = $"{weatherNames[Mathf.Clamp(weather, 0, 2)]}\n全局同步天气预设";
        _roomHostCarCycle.Disabled = !host || !guestReady;
        _roomWeatherCycle.Disabled = !host || !guestReady;
        _roomGuestCarCycle.Disabled = host || !guestReady;
        _roomHint.Text = host
            ? guestReady ? "地图、天气与房主赛车修改后会即时同步给客人；客人自行选择自己的赛车。"
                         : "邀请玩家 2 加入。双方都在房间后，才允许修改阵容与发车。"
            : "房主决定地图和天气；你可以自由更换自己的赛车，准备完成后等待房主发车。";
        _roomStart.Visible = host;
        _roomStart.Disabled = !guestReady || _network.WaitingForCityRoute;
        _roomStart.Text = guestReady ? "双方就绪 · 开始同步倒计时" : "等待玩家 2 加入";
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
        RebuildLobbyVehicle();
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

    private void CycleNetworkRoomHostCar()
    {
        if (!_network.IsHost || _network.RemotePeerId == 0 || _screen != RootScreen.Lobby) return;
        int index = Array.IndexOf(GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked), _selectedVehicle);
        SelectVehicle(index + 1);
        SyncHostLobbySelection();
    }

    private void CycleNetworkRoomGuestCar()
    {
        if (_network.IsHost || _network.RemotePeerId == 0 || _screen != RootScreen.Lobby) return;
        int index = Array.IndexOf(GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked), _selectedVehicle);
        SelectVehicle(index + 1);
        RefreshNetworkPanel();
    }

    private void CycleNetworkRoomWeather()
    {
        if (!_network.IsHost || _network.RemotePeerId == 0 || _screen != RootScreen.Lobby) return;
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
        if (!_network.IsHost || _network.State != NetworkRaceState.Lobby) return;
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
