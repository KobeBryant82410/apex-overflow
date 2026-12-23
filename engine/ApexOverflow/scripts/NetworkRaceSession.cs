using System;
using System.Collections.Generic;
using Godot;

namespace ApexOverflowNative;

// Recovered from local lightweight build ApexOverflowNative.dll (2026-12-23).
public sealed partial class NetworkRaceSession : Node
{
	public const int DefaultPort = 25641;

	private const int ProtocolVersion = 1;

	private const int PeerTimeoutFactor = 32;

	private const int PeerTimeoutMinimumMs = 15000;

	private const int PeerTimeoutMaximumMs = 120000;

	private bool _localLoaded;

	private bool _remoteLoaded;

	private ENetMultiplayerPeer? _peer;

	private DriveInput _remoteInput;

	private uint _inputSequence;

	private uint _lastInputSequence;

	private ulong _lastInputMsec;

	public NetworkRaceState State { get; private set; }

	public bool IsHost { get; private set; }

	public bool Active => State != NetworkRaceState.Offline;

	public bool InRace => State == NetworkRaceState.Racing;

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

	public override void _Ready()
	{
		Multiplayer.PeerConnected += OnPeerConnected;
		Multiplayer.PeerDisconnected += OnPeerDisconnected;
		Multiplayer.ConnectedToServer += OnConnectedToServer;
		Multiplayer.ConnectionFailed += OnConnectionFailed;
		Multiplayer.ServerDisconnected += OnServerDisconnected;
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
		GD.Print($"[Network] hosting port={port} protocol={1} invite={InviteCode} address={InviteAddress}");
		return Error.Ok;
	}

	public Error Join(string address, int port, string vehicleId)
	{
		Close();
		RemoteVehicleId = vehicleId;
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

	public bool BeginRace(NetworkRaceStart start)
	{
		if (!IsHost || State != NetworkRaceState.Lobby || RemotePeerId == 0)
		{
			return false;
		}
		_localLoaded = false;
		_remoteLoaded = false;
		State = NetworkRaceState.Racing;
		_remoteInput = default;
		_lastInputMsec = Time.GetTicksMsec();
		RpcId(RemotePeerId, "ReceiveStart", start.TrackId, start.WorkshopSeed, start.WorkshopTheme, start.Weather, start.HostVehicleId, start.GuestVehicleId);
		return true;
	}

	public void SendInput(DriveInput input)
	{
		if (!IsHost && InRace)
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
		State = NetworkRaceState.Offline;
		RemotePeerId = 0;
		IsHost = false;
		_localLoaded = false;
		_remoteLoaded = false;
		_remoteInput = default;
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
			bool inRace = InRace;
			Close();
			GD.Print($"[Network] guest disconnected id={id}");
			if (inRace)
			{
				ConnectionFailed?.Invoke("对手已断开连接，比赛已结束");
			}
			else
			{
				GuestLeft?.Invoke();
			}
		}
	}

	private void OnConnectedToServer()
	{
		if (!IsHost && State == NetworkRaceState.Connecting)
		{
			State = NetworkRaceState.Lobby;
			RemotePeerId = 1;
			ConfigurePeerTimeout(1);
			GD.Print("[Network] connected to host");
			RpcId(1L, "ReceiveHello", 1, RemoteVehicleId);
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
			RpcId(RemotePeerId, "ReceiveAllReady");
		}
		GD.Print($"[Network] race ready host={IsHost}");
	}

	private void OnConnectionFailed()
	{
		if (!IsHost && State != NetworkRaceState.Offline)
		{
			Close();
			ConnectionFailed?.Invoke("无法连接主机，请检查 IP、端口和防火墙");
		}
	}

	private void OnServerDisconnected()
	{
		if (!IsHost && State != NetworkRaceState.Offline)
		{
			bool inRace = InRace;
			Close();
			ConnectionFailed?.Invoke(inRace ? "主机已断开连接，比赛已结束" : "与主机的连接已断开");
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveHello(int version, string vehicleId)
	{
		if (IsHost && State == NetworkRaceState.Hosting && Multiplayer.GetRemoteSenderId() == RemotePeerId)
		{
			if (version != 1)
			{
				RpcId(RemotePeerId, "ReceiveReject", "双方游戏版本不一致");
				return;
			}
			RemoteVehicleId = GameData.Vehicle(vehicleId).Id;
			State = NetworkRaceState.Lobby;
			GuestJoined?.Invoke();
			GD.Print("[Network] guest ready vehicle=" + RemoteVehicleId);
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ReceiveVehicle(string vehicleId)
	{
		if (IsHost && State == NetworkRaceState.Lobby && Multiplayer.GetRemoteSenderId() == RemotePeerId)
		{
			RemoteVehicleId = GameData.Vehicle(vehicleId).Id;
			GuestJoined?.Invoke();
		}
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
			_localLoaded = false;
			_remoteLoaded = false;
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
