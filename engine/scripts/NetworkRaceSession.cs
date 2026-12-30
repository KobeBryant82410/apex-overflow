using System;
using System.Collections.Generic;
using Godot;

namespace ApexOverflowNative;

// Recovered from local lightweight build ApexOverflowNative.dll (2026-12-23).
public sealed partial class NetworkRaceSession : Node
{
	public const int DefaultPort = 25641;

	private const int ProtocolVersion = 4;

	private const int PeerTimeoutFactor = 32;

	private const int PeerTimeoutMinimumMs = 15000;

	private const int PeerTimeoutMaximumMs = 120000;

	private const ulong ReconnectGraceMs = 15000;

	private const ulong ReconnectAttemptTimeoutMs = 2500;

	private const ulong ReconnectRetryDelayMs = 500;

	public const float CountdownSeconds = 5.0f;

	private bool _localLoaded;

	private bool _remoteLoaded;

	private ENetMultiplayerPeer? _peer;

	private string _lastAddress = "";

	private int _lastPort;

	private string _roomToken = "";

	private string _resumeToken = "";

	private bool _reconnecting;

	private bool _transportConnected;

	private ulong _reconnectDeadlineMsec;

	private ulong _nextReconnectMsec;

	private ulong _reconnectAttemptDeadlineMsec;

	private int _reconnectAttempts;

	private DriveInput _remoteInput;

	private uint _inputSequence;

	private uint _lastInputSequence;

	private ulong _lastInputMsec;

	private bool _countdownPrepared;

	private bool _localCountdownArmed;

	private bool _remoteCountdownArmed;

	private bool _countdownStarted;

	private double _countdownRemaining;

	public NetworkRaceState State { get; private set; }

	public bool IsHost { get; private set; }

	public bool Active => State != NetworkRaceState.Offline;

	public bool InRace => State == NetworkRaceState.Racing;

	public bool Reconnecting => _reconnecting;

	public int ReconnectsSucceeded { get; private set; }

	public bool RaceReady
	{
		get
		{
			if (InRace && _localLoaded)
			{
				return _remoteLoaded;
			}
			return false;
		}
	}

	public bool RaceRunning => InRace && _countdownStarted && _countdownRemaining <= 0.0;

	public bool IsCountdownPrepared => InRace && _countdownPrepared;

	public bool CountdownActive => InRace && _countdownStarted && _countdownRemaining > 0.0;

	public bool IsCountdownGo => InRace && _countdownStarted;

	public float CountdownRemaining => (float)Math.Max(0.0, _countdownRemaining);

	// Keep v3 RPC signatures and ordinary track IDs intact. A city workshop
	// route needs a positive acknowledgement before the host can start it.
	private const string CityRoutePrefix = "workshop:";
	private bool _cityRouteConfirmed;
	public TrackDef LobbyTrack { get; private set; } = GameData.Tracks[0];
	public string LobbyTrackId => LobbyTrack.CityRouteNumber > 0
		? $"{CityRoutePrefix}{LobbyTrack.Layout}:{LobbyTrack.CityRouteNumber}"
		: LobbyTrack.Id;
	public bool WaitingForCityRoute => IsHost && LobbyTrack.CityRouteNumber > 0 && !_cityRouteConfirmed;

	public int LobbyWeather { get; private set; }

	public string HostVehicleId { get; private set; } = GameData.Vehicles[0].Id;

	public int RemotePeerId { get; private set; }

	public string RemoteVehicleId { get; private set; } = GameData.Vehicles[1].Id;

	public int InputsReceived { get; private set; }

	public int SnapshotsSent { get; private set; }

	public int SnapshotsReceived { get; private set; }

	public string InviteCode { get; private set; } = "";

	public string InviteAddress { get; private set; } = "";

	public event Action? GuestJoined;

	public event Action? GuestLeft;

	public event Action<string>? ConnectionFailed;

	public event Action<NetworkRaceStart>? RaceStartReceived;

	public event Action<NetworkRaceSnapshot>? SnapshotReceived;

	public event Action<string>? ReconnectingStarted;

	public event Action<string>? Reconnected;

	public event Action? LobbyChanged;

	public event Action? CountdownPrepared;

	public event Action<float>? CountdownStarted;

	public override void _Ready()
	{
		Multiplayer.PeerConnected += OnPeerConnected;
		Multiplayer.PeerDisconnected += OnPeerDisconnected;
		Multiplayer.ConnectedToServer += OnConnectedToServer;
		Multiplayer.ConnectionFailed += OnConnectionFailed;
		Multiplayer.ServerDisconnected += OnServerDisconnected;
	}

	public override void _Process(double delta)
	{
		TickReconnect();
		if (InRace && _countdownStarted && _countdownRemaining > 0.0)
		{
			_countdownRemaining = Math.Max(0.0, _countdownRemaining - delta);
			if (_countdownRemaining <= 0.0)
				GD.Print($"[Network] countdown release role={(IsHost ? "host" : "client")}");
		}
	}

	public Error Host(int port, string? inviteAddress = null)
	{
		if ((port <= 0 || port > 65535) ? true : false)
		{
			return Error.InvalidParameter;
		}
		string? address = null;
		if (!string.IsNullOrWhiteSpace(inviteAddress) && !NetworkInviteCode.TryNormalizeAddress(inviteAddress, out address))
		{
			return Error.InvalidParameter;
		}
		Close();
		ENetMultiplayerPeer eNetMultiplayerPeer = new ENetMultiplayerPeer();
		Error error = eNetMultiplayerPeer.CreateServer(port, 1);
		if (error != Error.Ok)
		{
			return error;
		}
		_peer = eNetMultiplayerPeer;
		Multiplayer.MultiplayerPeer = eNetMultiplayerPeer;
		IsHost = true;
		_localLoaded = false;
		_remoteLoaded = false;
		State = NetworkRaceState.Hosting;
		InviteAddress = address ?? NetworkInviteCode.DetectLanAddress() ?? "127.0.0.1";
		InviteCode = NetworkInviteCode.Encode(InviteAddress, port);
		GD.Print($"[Network] hosting port={port} protocol={ProtocolVersion} invite={InviteCode} address={InviteAddress}");
		return Error.Ok;
	}

	public Error Join(string address, int port, string vehicleId)
	{
		Close();
		RemoteVehicleId = vehicleId;
		_lastAddress = address;
		_lastPort = port;
		ENetMultiplayerPeer eNetMultiplayerPeer = new ENetMultiplayerPeer();
		Error error = eNetMultiplayerPeer.CreateClient(address, port);
		if (error != Error.Ok)
		{
			return error;
		}
		_peer = eNetMultiplayerPeer;
		Multiplayer.MultiplayerPeer = eNetMultiplayerPeer;
		IsHost = false;
		_localLoaded = false;
		_remoteLoaded = false;
		ConfigurePeerTimeout(1);
		State = NetworkRaceState.Connecting;
		GD.Print($"[Network] joining address={address} port={port}");
		return Error.Ok;
	}

	public void UpdateVehicle(string vehicleId)
	{
		RemoteVehicleId = vehicleId;
		if (!IsHost && State == NetworkRaceState.Lobby)
		{
			RpcId(1L, "ReceiveVehicle", vehicleId);
		}
	}

	public void UpdateLobbySelection(TrackDef track, int weather, string hostVehicleId)
	{
		if (track.Layout != LobbyTrack.Layout || track.CityRouteNumber != LobbyTrack.CityRouteNumber)
			_cityRouteConfirmed = false;
		LobbyTrack = track;
		LobbyWeather = Mathf.Clamp(weather, 0, 2);
		HostVehicleId = GameData.Vehicle(hostVehicleId).Id;
		if (IsHost && State == NetworkRaceState.Lobby && RemotePeerId != 0)
			RpcId(RemotePeerId, "ReceiveLobbyState", LobbyTrackId, LobbyWeather, HostVehicleId, LobbyTrack.Seed, (int)LobbyTrack.Theme);
		LobbyChanged?.Invoke();
	}

	public bool ReturnRequested { get; private set; }
	private bool _peerReturning;
	public event Action? RoomRestored;

	public void RequestRoom()
	{
		if (!InRace || _reconnecting || RemotePeerId == 0) return;
		ReturnRequested = true;
		if (!IsHost) RpcId(1L, nameof(ReceiveReturnRequest));
		else TryRestoreRoom();
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveReturnRequest()
	{
		if (!IsHost || !InRace || Multiplayer.GetRemoteSenderId() != RemotePeerId) return;
		_peerReturning = true;
		TryRestoreRoom();
	}

	private void TryRestoreRoom()
	{
		if (!ReturnRequested || !_peerReturning || _reconnecting) return;
		RpcId(RemotePeerId, nameof(ReceiveRestoreRoom));
		RestoreRoom();
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveRestoreRoom()
	{
		if (!IsHost && InRace && ReturnRequested) RestoreRoom();
	}

	private void RestoreRoom()
	{
		State = NetworkRaceState.Lobby;
		ReturnRequested = _peerReturning = false;
		_localLoaded = _remoteLoaded = _countdownPrepared = _countdownStarted = false;
		_countdownRemaining = 0;
		RoomRestored?.Invoke();
	}

	public bool BeginRace(NetworkRaceStart start)
	{
		if (!IsHost || State != NetworkRaceState.Lobby || RemotePeerId == 0 || WaitingForCityRoute)
		{
			return false;
		}
		_localLoaded = false;
		_remoteLoaded = false;
		_countdownPrepared = false;
		_localCountdownArmed = false;
		_remoteCountdownArmed = false;
		_countdownStarted = false;
		_countdownRemaining = 0.0;
		State = NetworkRaceState.Racing;
		_remoteInput = default;
		_lastInputMsec = Time.GetTicksMsec();
		RpcId(RemotePeerId, "ReceiveStart", start.TrackId, start.WorkshopSeed, start.WorkshopTheme, start.Weather, start.HostVehicleId, start.GuestVehicleId);
		return true;
	}

	public void SendInput(DriveInput input)
	{
		if (!IsHost && InRace && !_reconnecting && _transportConnected)
		{
			uint num = ++_inputSequence;
			RpcId(1L, "ReceiveInput", num, input.Throttle, input.Brake, input.Steer, input.Handbrake, input.Boost);
		}
	}

	public DriveInput RemoteInput()
	{
		if (Time.GetTicksMsec() - _lastInputMsec > 250)
		{
			return default;
		}
		return _remoteInput;
	}

	public void SendSnapshot(VehiclePhysics host, VehiclePhysics guest, float hostRaceS, bool hostFinished, float hostFinishTime, float guestRaceS, bool guestFinished, float guestFinishTime, float raceTime, bool guestFuelOut)
	{
		if (IsHost && InRace && RemotePeerId != 0)
		{
			RpcId(RemotePeerId, "ReceiveSnapshot", host.Position, host.Velocity, host.Yaw, hostRaceS, hostFinished, hostFinishTime, guest.Position, guest.Velocity, guest.Yaw, guestRaceS, guestFinished, guestFinishTime, raceTime, guest.Fuel, guest.TotalDistance, guestFuelOut, host.VehicleHits, guest.VehicleHits);
			SnapshotsSent++;
		}
	}

	public void Close()
	{
		if (_peer != null)
		{
			_peer.Close();
			_peer = null;
		}
		Multiplayer.MultiplayerPeer = null;
		ReturnRequested = _peerReturning = false;
		State = NetworkRaceState.Offline;
		RemotePeerId = 0;
		IsHost = false;
		_localLoaded = false;
		_remoteLoaded = false;
		_remoteInput = default;
		_reconnecting = false;
		_transportConnected = false;
		_countdownPrepared = false;
		_localCountdownArmed = false;
		_remoteCountdownArmed = false;
		_countdownStarted = false;
		_countdownRemaining = 0.0;
		LobbyTrack = GameData.Tracks[0];
		_cityRouteConfirmed = false;
		LobbyWeather = 0;
		HostVehicleId = GameData.Vehicles[0].Id;
		_lastAddress = "";
		_lastPort = 0;
		_roomToken = "";
		_resumeToken = "";
		_reconnectDeadlineMsec = 0;
		_nextReconnectMsec = 0;
		_reconnectAttemptDeadlineMsec = 0;
		_reconnectAttempts = 0;
		ReconnectsSucceeded = 0;
		_inputSequence = 0u;
		_lastInputSequence = 0u;
		InviteCode = "";
		InviteAddress = "";
	}

	public override void _ExitTree()
	{
		Close();
	}

	private void OnPeerConnected(long id)
	{
		if (IsHost && State != NetworkRaceState.Offline)
		{
			RemotePeerId = (int)id;
			ConfigurePeerTimeout((int)id);
			GD.Print($"[Network] peer connected id={id}");
		}
	}

	private void ConfigurePeerTimeout(int peerId)
	{
		if (_peer != null)
		{
			_peer.GetPeer(peerId)?.SetTimeout(32, 15000, 120000);
		}
	}

	private void OnPeerDisconnected(long id)
	{
		if (IsHost && State != NetworkRaceState.Offline && id == RemotePeerId)
		{
			RemotePeerId = 0;
			_remoteInput = default;
			_lastInputMsec = 0;
			if (InRace)
			{
				_reconnectDeadlineMsec = Time.GetTicksMsec() + ReconnectGraceMs;
				GD.Print($"[Network] guest disconnected in race id={id}; waiting {ReconnectGraceMs}ms for reconnect");
				ReconnectingStarted?.Invoke("对手连接中断，等待重连…");
			}
			else
			{
				State = NetworkRaceState.Hosting;
				_cityRouteConfirmed = false;
				_localLoaded = false;
				_remoteLoaded = false;
				_reconnectDeadlineMsec = 0;
				GD.Print($"[Network] guest left lobby id={id}; room remains open");
				GuestLeft?.Invoke();
			}
		}
	}

	private void OnConnectedToServer()
	{
		if (!IsHost && State != NetworkRaceState.Offline)
		{
			if (!_reconnecting) State = NetworkRaceState.Lobby;
			RemotePeerId = 1;
			_transportConnected = true;
			ConfigurePeerTimeout(1);
			if (_reconnecting)
			{
				GD.Print($"[Network] reconnect transport connected attempt={_reconnectAttempts} token={!string.IsNullOrEmpty(_resumeToken)}");
			}
			else
			{
				GD.Print("[Network] connected to host");
			}
			RpcId(1L, "ReceiveHello", ProtocolVersion, RemoteVehicleId, _reconnecting ? _resumeToken : "");
		}
	}

	public void MarkLocalLoaded()
	{
		if (State != NetworkRaceState.Racing || _localLoaded)
		{
			return;
		}
		_localLoaded = true;
		if (IsHost)
		{
			if (_remoteLoaded)
			{
				CompleteRaceReady();
			}
		}
		else
		{
			RpcId(1L, "ReceiveGuestLoaded");
		}
	}

	private void CompleteRaceReady()
	{
		if (IsHost)
		{
			if (State != NetworkRaceState.Racing || !_localLoaded || !_remoteLoaded)
			{
				return;
			}
			if (!_countdownPrepared)
			{
				_countdownPrepared = true;
				_localCountdownArmed = true;
				_remoteCountdownArmed = false;
				RpcId(RemotePeerId, "ReceiveAllReady");
				RpcId(RemotePeerId, "ReceiveCountdownPrepare");
				CountdownPrepared?.Invoke();
				GD.Print("[Network] countdown prepare sent after both racers loaded");
			}
			return;
		}
		GD.Print($"[Network] race ready host={IsHost}");
	}

	private void LaunchSynchronizedCountdown()
	{
		if (!IsHost || State != NetworkRaceState.Racing || !_countdownPrepared
			|| !_localCountdownArmed || !_remoteCountdownArmed || _countdownStarted)
		{
			return;
		}
		_countdownStarted = true;
		_countdownRemaining = CountdownSeconds;
		RpcId(RemotePeerId, "ReceiveCountdownGo", CountdownSeconds);
		CountdownStarted?.Invoke(CountdownSeconds);
		GD.Print($"[Network] countdown GO duration={CountdownSeconds:0.00}s");
	}

	private void OnConnectionFailed()
	{
		if (IsHost || State == NetworkRaceState.Offline)
		{
			return;
		}
		if (_reconnecting)
		{
			HandleReconnectAttemptFailed("连接尚未建立");
			return;
		}
		Close();
		ConnectionFailed?.Invoke("无法连接主机，请检查 IP、端口和防火墙");
	}

	private void OnServerDisconnected()
	{
		if (IsHost || State == NetworkRaceState.Offline)
		{
			return;
		}
		if (_reconnecting)
		{
			HandleReconnectAttemptFailed("重连握手期间连接关闭");
			return;
		}
		if (!string.IsNullOrEmpty(_resumeToken) && _lastPort > 0 && !string.IsNullOrEmpty(_lastAddress))
		{
			BeginReconnect("连接中断，正在自动重连…", closePeer: false);
			return;
		}
		bool inRace = InRace;
		Close();
		ConnectionFailed?.Invoke(inRace ? "主机已断开连接，比赛已结束" : "与主机的连接已断开");
	}

	public bool ForceReconnectForQa()
	{
		if (IsHost || State == NetworkRaceState.Offline || _reconnecting)
		{
			return false;
		}
		if (_lastPort <= 0 || string.IsNullOrEmpty(_lastAddress) || string.IsNullOrEmpty(_resumeToken))
		{
			return false;
		}
		BeginReconnect("网络波动，正在重连…", closePeer: true);
		return true;
	}

	private void BeginReconnect(string message, bool closePeer)
	{
		ulong now = Time.GetTicksMsec();
		_reconnecting = true;
		_transportConnected = false;
		RemotePeerId = 0;
		_remoteInput = default;
		_lastInputMsec = 0;
		_reconnectDeadlineMsec = now + ReconnectGraceMs;
		_nextReconnectMsec = now;
		_reconnectAttempts = 0;
		if (closePeer && _peer != null)
		{
			_peer.Close();
		}
		_peer = null;
		Multiplayer.MultiplayerPeer = null;
		GD.Print($"[Network] reconnect scheduled address={_lastAddress} port={_lastPort} grace={ReconnectGraceMs}ms");
		ReconnectingStarted?.Invoke(message);
		StartReconnectAttempt();
	}

	private void StartReconnectAttempt()
	{
		if (!_reconnecting)
		{
			return;
		}
		ulong now = Time.GetTicksMsec();
		_reconnectAttempts++;
		ENetMultiplayerPeer candidate = new ENetMultiplayerPeer();
		Error error = candidate.CreateClient(_lastAddress, _lastPort);
		if (error != Error.Ok)
		{
			_peer = null;
			Multiplayer.MultiplayerPeer = null;
			_nextReconnectMsec = now + ReconnectRetryDelayMs;
			GD.Print($"[Network] reconnect attempt={_reconnectAttempts} failed error={error}");
			return;
		}
		_peer = candidate;
		Multiplayer.MultiplayerPeer = candidate;
		_transportConnected = false;
		_reconnectAttemptDeadlineMsec = now + ReconnectAttemptTimeoutMs;
		GD.Print($"[Network] reconnect attempt={_reconnectAttempts} address={_lastAddress} port={_lastPort}");
	}

	private void HandleReconnectAttemptFailed(string reason)
	{
		if (!_reconnecting)
		{
			return;
		}
		DetachPeer();
		_nextReconnectMsec = Time.GetTicksMsec() + ReconnectRetryDelayMs;
		GD.Print($"[Network] reconnect attempt={_reconnectAttempts} failed reason={reason}");
	}

	private void DetachPeer()
	{
		ENetMultiplayerPeer? previous = _peer;
		_peer = null;
		Multiplayer.MultiplayerPeer = null;
		_transportConnected = false;
		previous?.Close();
	}

	private void TickReconnect()
	{
		ulong now = Time.GetTicksMsec();
		if (IsHost)
		{
			if (InRace && RemotePeerId == 0 && _reconnectDeadlineMsec > 0 && now >= _reconnectDeadlineMsec)
			{
				Close();
				ConnectionFailed?.Invoke("对手未在重连时限内回来，比赛已结束");
			}
			return;
		}
		if (!_reconnecting)
		{
			return;
		}
		if (now >= _reconnectDeadlineMsec)
		{
			bool wasRace = InRace;
			Close();
			ConnectionFailed?.Invoke(wasRace ? "重连超时，比赛已结束" : "重连超时，已退出房间");
			return;
		}
		if (_transportConnected)
		{
			return;
		}
		if (_peer != null && now >= _reconnectAttemptDeadlineMsec)
		{
			HandleReconnectAttemptFailed("连接超时");
			return;
		}
		if (_peer == null && now >= _nextReconnectMsec)
		{
			StartReconnectAttempt();
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveHello(int version, string vehicleId, string resumeToken)
	{
		if (!IsHost || Multiplayer.GetRemoteSenderId() != RemotePeerId)
		{
			return;
		}
		if (version != ProtocolVersion)
		{
			RpcId(RemotePeerId, "ReceiveReject", "双方游戏版本不一致");
			return;
		}
		if (State == NetworkRaceState.Racing)
		{
			if (string.IsNullOrEmpty(resumeToken) || resumeToken != _roomToken || string.IsNullOrEmpty(_roomToken))
			{
				RpcId(RemotePeerId, "ReceiveReject", "比赛进行中，仅允许原玩家重连");
				return;
			}
			_remoteInput = default;
			_lastInputMsec = Time.GetTicksMsec();
			_reconnectDeadlineMsec = 0;
			ReconnectsSucceeded++;
			RpcId(RemotePeerId, "ReceiveResumed");
			GD.Print($"[Network] guest reconnected in race id={RemotePeerId}");
			Reconnected?.Invoke("对手已重新连接，比赛继续");
			return;
		}
		if (State != NetworkRaceState.Hosting)
		{
			RpcId(RemotePeerId, "ReceiveReject", "房间当前无法加入");
			return;
		}
		bool resumed = !string.IsNullOrEmpty(resumeToken) && resumeToken == _roomToken;
		if (!string.IsNullOrEmpty(resumeToken) && !resumed)
		{
			RpcId(RemotePeerId, "ReceiveReject", "原房间已结束，请重新加入");
			return;
		}
		if (!resumed || string.IsNullOrEmpty(_roomToken))
		{
			_roomToken = Guid.NewGuid().ToString("N");
		}
		RemoteVehicleId = GameData.Vehicle(vehicleId).Id;
		_lastInputSequence = 0;
		_lastInputMsec = Time.GetTicksMsec();
		_remoteInput = default;
		_localLoaded = false;
		_remoteLoaded = false;
		State = NetworkRaceState.Lobby;
		if (resumed) ReconnectsSucceeded++;
		RpcId(RemotePeerId, "ReceiveWelcome", _roomToken, resumed);
		RpcId(RemotePeerId, "ReceiveLobbyState", LobbyTrackId, LobbyWeather, HostVehicleId, LobbyTrack.Seed, (int)LobbyTrack.Theme);
		GuestJoined?.Invoke();
		GD.Print($"[Network] guest ready vehicle={RemoteVehicleId} resumed={resumed}");
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveWelcome(string roomToken, bool resumed)
	{
		if (IsHost || State == NetworkRaceState.Offline || Multiplayer.GetRemoteSenderId() != 1)
		{
			return;
		}
		_resumeToken = roomToken;
		bool wasReconnecting = _reconnecting;
		_reconnecting = false;
		_transportConnected = true;
		_reconnectDeadlineMsec = 0;
		_nextReconnectMsec = 0;
		_reconnectAttemptDeadlineMsec = 0;
		if (wasReconnecting && resumed)
		{
			ReconnectsSucceeded++;
			GD.Print($"[Network] guest reconnected to lobby attempts={_reconnectAttempts}");
			Reconnected?.Invoke("重连成功，已恢复房间");
		}
		else
		{
			GuestJoined?.Invoke();
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveResumed()
	{
		if (IsHost || State != NetworkRaceState.Racing || !_reconnecting || Multiplayer.GetRemoteSenderId() != 1)
		{
			return;
		}
		_reconnecting = false;
		_transportConnected = true;
		_reconnectDeadlineMsec = 0;
		_reconnectAttemptDeadlineMsec = 0;
		ReconnectsSucceeded++;
		GD.Print($"[Network] guest reconnected in race attempts={_reconnectAttempts}");
		Reconnected?.Invoke("重连成功，比赛继续");
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveVehicle(string vehicleId)
	{
		if (IsHost && State == NetworkRaceState.Lobby && Multiplayer.GetRemoteSenderId() == RemotePeerId)
		{
			// v3 already carries reliable guest selections on this channel. A
			// delayed route confirmation must never replace the guest's vehicle.
			if (vehicleId.StartsWith(CityRoutePrefix, StringComparison.Ordinal))
			{
				if (WaitingForCityRoute && vehicleId == LobbyTrackId)
				{
					_cityRouteConfirmed = true;
					GD.Print($"[Network] guest confirmed route={LobbyTrackId}");
					LobbyChanged?.Invoke();
				}
				return;
			}
			RemoteVehicleId = GameData.Vehicle(vehicleId).Id;
			LobbyChanged?.Invoke();
			GD.Print($"[Network] guest vehicle updated vehicle={RemoteVehicleId}");
		}
	}

	private bool SelectLobbyTrack(string trackId)
	{
		if (!trackId.StartsWith(CityRoutePrefix, StringComparison.Ordinal))
		{
			LobbyTrack = GameData.Track(trackId);
			return LobbyTrack.Id == trackId;
		}
		if (trackId == LobbyTrackId) return true;
		string[] fields = trackId.Split(':');
		if (fields.Length != 3 || fields[1] is not ("geneva" or "hongkong") ||
			!int.TryParse(fields[2], out int number) || number is < 1 or > 99 || !CityWorkshop.IsAvailable(fields[1]))
			return false;
		try
		{
			LobbyTrack = CityWorkshop.Create(fields[1], number);
			return LobbyTrackId == trackId;
		}
		catch (Exception error)
		{
			GD.Print($"[Network] unavailable route={trackId} reason={error.Message}");
			return false;
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveLobbyState(string trackId, int weather, string hostVehicleId, int seed, int theme)
	{
		if (IsHost || State != NetworkRaceState.Lobby || Multiplayer.GetRemoteSenderId() != 1) return;
		if (!SelectLobbyTrack(trackId))
		{
			Close();
			ConnectionFailed?.Invoke("缺少房主选择的赛道，请更新地图后重新加入。");
			return;
		}
		if (trackId == "workshop") GameData.PrepareWorkshopRun(seed, theme);
        if (LobbyTrack.CityRouteNumber > 0) RpcId(1L, "ReceiveVehicle", trackId);
		LobbyWeather = Mathf.Clamp(weather, 0, 2);
		HostVehicleId = GameData.Vehicle(hostVehicleId).Id;
		LobbyChanged?.Invoke();
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveReject(string message)
	{
		if (!IsHost)
		{
			Close();
			ConnectionFailed?.Invoke(message);
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveStart(string trackId, int workshopSeed, int workshopTheme, int weather, string hostVehicleId, string guestVehicleId)
	{
		if (!IsHost && State == NetworkRaceState.Lobby && Multiplayer.GetRemoteSenderId() == 1)
		{
			if (trackId != LobbyTrackId)
			{
				Close();
				ConnectionFailed?.Invoke("赛道同步失败，请重新加入房间。");
				return;
			}
			_localLoaded = false;
			_remoteLoaded = false;
			_countdownPrepared = false;
			_localCountdownArmed = false;
			_remoteCountdownArmed = false;
			_countdownStarted = false;
			_countdownRemaining = 0.0;
			State = NetworkRaceState.Racing;
			RaceStartReceived?.Invoke(new NetworkRaceStart(trackId, workshopSeed, workshopTheme, weather, hostVehicleId, guestVehicleId));
			GD.Print($"[Network] race start track={trackId} host={hostVehicleId} guest={guestVehicleId}");
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveGuestLoaded()
	{
		if (IsHost && State == NetworkRaceState.Racing && Multiplayer.GetRemoteSenderId() == RemotePeerId)
		{
			_remoteLoaded = true;
			if (_localLoaded)
			{
				CompleteRaceReady();
			}
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveAllReady()
	{
		if (!IsHost && State == NetworkRaceState.Racing && Multiplayer.GetRemoteSenderId() == 1 && _localLoaded && !_remoteLoaded)
		{
			_remoteLoaded = true;
			CompleteRaceReady();
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveCountdownPrepare()
	{
		if (IsHost || State != NetworkRaceState.Racing || Multiplayer.GetRemoteSenderId() != 1
			|| !_localLoaded || !_remoteLoaded || _countdownPrepared)
		{
			return;
		}
		_countdownPrepared = true;
		_localCountdownArmed = true;
		RpcId(1L, "ReceiveCountdownArmed");
		CountdownPrepared?.Invoke();
		GD.Print("[Network] countdown prepared, client armed");
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveCountdownArmed()
	{
		if (IsHost && State == NetworkRaceState.Racing && Multiplayer.GetRemoteSenderId() == RemotePeerId
			&& _countdownPrepared && !_countdownStarted)
		{
			_remoteCountdownArmed = true;
			LaunchSynchronizedCountdown();
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveCountdownGo(float seconds)
	{
		if (IsHost || State != NetworkRaceState.Racing || Multiplayer.GetRemoteSenderId() != 1
			|| !_countdownPrepared || _countdownStarted)
		{
			return;
		}
		_countdownStarted = true;
		_countdownRemaining = Mathf.Clamp(seconds, 0.5f, 10f);
		CountdownStarted?.Invoke((float)_countdownRemaining);
		GD.Print($"[Network] countdown GO received duration={_countdownRemaining:0.00}s");
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 1)]
	private void ReceiveInput(uint sequence, float throttle, float brake, float steer, bool handbrake, bool boost)
	{
		if (IsHost && InRace && Multiplayer.GetRemoteSenderId() == RemotePeerId && sequence > _lastInputSequence)
		{
			_lastInputSequence = sequence;
			_lastInputMsec = Time.GetTicksMsec();
			_remoteInput = new DriveInput
			{
				Throttle = Mathf.Clamp(throttle, 0f, 1f),
				Brake = Mathf.Clamp(brake, 0f, 1f),
				Steer = Mathf.Clamp(steer, -1f, 1f),
				Handbrake = handbrake,
				Boost = boost
			};
			InputsReceived++;
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 2)]
	private void ReceiveSnapshot(Vector3 hostPosition, Vector3 hostVelocity, float hostYaw, float hostRaceS, bool hostFinished, float hostFinishTime, Vector3 guestPosition, Vector3 guestVelocity, float guestYaw, float guestRaceS, bool guestFinished, float guestFinishTime, float raceTime, float guestFuel, float guestDistance, bool guestFuelOut, int hostHits, int guestHits)
	{
		if (!IsHost && InRace && Multiplayer.GetRemoteSenderId() == 1)
		{
			SnapshotsReceived++;
			SnapshotReceived?.Invoke(new NetworkRaceSnapshot(hostPosition, hostVelocity, hostYaw, hostRaceS, hostFinished, hostFinishTime, guestPosition, guestVelocity, guestYaw, guestRaceS, guestFinished, guestFinishTime, raceTime, guestFuel, guestDistance, guestFuelOut, hostHits, guestHits));
		}
	}
}

public enum NetworkRaceState
{
	Offline,
	Hosting,
	Connecting,
	Lobby,
	Racing
}

public readonly record struct NetworkRaceStart(string TrackId, int WorkshopSeed, int WorkshopTheme, int Weather, string HostVehicleId, string GuestVehicleId);

public readonly record struct NetworkRaceSnapshot(Vector3 HostPosition, Vector3 HostVelocity, float HostYaw, float HostRaceS, bool HostFinished, float HostFinishTime, Vector3 GuestPosition, Vector3 GuestVelocity, float GuestYaw, float GuestRaceS, bool GuestFinished, float GuestFinishTime, float RaceTime, float GuestFuel, float GuestDistance, bool GuestFuelOut, int HostHits, int GuestHits);
