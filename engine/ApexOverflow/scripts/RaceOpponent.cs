using System;
using System.Collections.Generic;
using Godot;

namespace ApexOverflowNative;

// Recovered from local lightweight build ApexOverflowNative.dll (2026-12-23).
public sealed partial class RaceOpponent : Node3D
{
	public const string DriverName = "APEX-01";

	private const float DefaultLaneOffset = -2.8f;

	private const float SpeedScale = 1f;

	private const float CornerAggression = 1.35f;

	private const float RecoveryDuration = 2.4f;

	private readonly IReadOnlyList<CheckpointGate> _gates;

	private readonly float _laneOffset;

	private Vector3 _networkPosition;

	private Vector3 _networkVelocity;

	private float _networkYaw;

	private float _networkSnapshotAge;

	private bool _networkPoseReady;

	private readonly Label3D _tag;

	private float _previousS;

	private int _nextGateIndex;

	private bool _leftStart;

	private float _recoveryTimer;

	private float _recoveryStableTime;

	public VehiclePhysics Physics { get; }

	public VehicleVisual Visual { get; }

	public float RaceS { get; private set; }

	public bool Finished { get; private set; }

	public float FinishTime { get; private set; }

	public bool IsRecovering { get; private set; }

	public int RecoveryCount { get; private set; }

	public string DisplayName { get; }

	public bool IsAi { get; }

	public float ProgressRatio => Mathf.Clamp(RaceS / Mathf.Max(1f, Physics.Route.Length), 0f, 1f);

	public RaceOpponent(TrackRoute route, VehicleDef vehicle, IReadOnlyList<CheckpointGate> gates, IEnumerable<RouteObstacle> obstacles, IEnumerable<RouteJumpRamp> jumpRamps, float startS, string? driverName = null, float laneOffset = -2.8f)
	{
		IsAi = driverName == null;
		DisplayName = driverName ?? "APEX-01";
		_laneOffset = laneOffset;
		Name = (IsAi ? "AiOpponent_APEX01" : "NetworkOpponent");
		_gates = gates;
		Physics = new VehiclePhysics(vehicle, route);
		Physics.ResetAt(startS, refuel: true, laneOffset);
		Physics.SetObstacles(obstacles);
		Physics.SetJumpRamps(jumpRamps);
		_previousS = Physics.Proj.S;
		RaceS = _previousS;
		while (_nextGateIndex < gates.Count && gates[_nextGateIndex].Info.S <= Physics.Proj.S + 2f)
		{
			_nextGateIndex++;
		}
		Visual = new VehicleVisual
		{
			Name = "OpponentVehicle"
		};
		AddChild(Visual, forceReadableName: false, InternalMode.Disabled);
		Visual.Build(vehicle);
		_tag = new Label3D
		{
			Name = "OpponentTag",
			Text = (IsAi ? ("AI · " + DisplayName) : ("ONLINE · " + DisplayName)),
			Font = AppFonts.SansBold,
			FontSize = 40,
			PixelSize = 0.007f,
			Position = new Vector3(0f, vehicle.CarHeight + 0.85f, 0f),
			Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
			Modulate = new Color("#7fe4ff"),
			OutlineModulate = new Color("#07101d"),
			OutlineSize = 8,
			VisibilityRangeEnd = 180f
		};
		Visual.AddChild(_tag, forceReadableName: false, InternalMode.Disabled);
	}

	public override void _Ready()
	{
		Visual.Sync(Physics, 0.016f);
	}

	public bool Advance(float dt, float raceTime, float playerRaceS = float.NaN)
	{
		if (!IsAi)
		{
			return AdvancePlayer(dt, raceTime, default);
		}
		if (Finished)
		{
			return false;
		}
		if (Physics.VehicleContact)
		{
			if (!IsRecovering)
			{
				RecoveryCount++;
			}
			_recoveryTimer = 2.4f;
			_recoveryStableTime = 0f;
		}
		float num = RecoveryHeadingError();
		float num2 = _laneOffset - Physics.Proj.Lateral;
		DriveInput input;
		if (IsRecovering = _recoveryTimer > 0f || Mathf.Abs(num) > 0.85f || Mathf.Abs(num2) > 4f)
		{
			input = RecoveryInput(num, num2);
			_recoveryTimer = Mathf.Max(0f, _recoveryTimer - dt);
			bool flag2 = Mathf.Abs(num) < 0.16f && Mathf.Abs(num2) < 1f && Mathf.Abs(Physics.SlipAngle) < 0.25f && !Physics.VehicleContact;
			_recoveryStableTime = (flag2 ? (_recoveryStableTime + dt) : 0f);
			if (_recoveryStableTime >= 0.45f)
			{
				_recoveryTimer = 0f;
			}
		}
		else
		{
			float num3 = 1f;
			if (float.IsFinite(playerRaceS))
			{
				num3 += Mathf.Clamp((playerRaceS - RaceS) / 900f, -0.05f, 0.07f);
			}
			input = Physics.AutoPilot(num3, 1.35f, _laneOffset);
			input.Boost = Physics.NitroReady;
			_recoveryStableTime = 0f;
		}
		_tag.Text = (IsRecovering ? ("AI · " + DisplayName + " · RECOVER") : ("AI · " + DisplayName));
		_tag.Modulate = (IsRecovering ? new Color("#ffd166") : new Color("#7fe4ff"));
		Physics.Update(dt, input);
		Visual.Sync(Physics, dt);
		return UpdateProgress(raceTime);
	}

	public bool AdvancePlayer(float dt, float raceTime, DriveInput input)
	{
		if (Finished)
		{
			return false;
		}
		_tag.Text = "ONLINE · " + DisplayName;
		_tag.Modulate = new Color("#7fe4ff");
		Physics.Update(dt, input);
		Visual.Sync(Physics, dt);
		return UpdateProgress(raceTime);
	}

	public void SetNetworkPose(Vector3 position, Vector3 velocity, float yaw)
	{
		_networkPosition = position;
		_networkVelocity = velocity;
		_networkYaw = yaw;
		_networkSnapshotAge = 0f;
		if (!_networkPoseReady || Physics.Position.DistanceTo(position) > 18f)
		{
			Physics.Position = position;
			Physics.Velocity = velocity;
			Physics.Yaw = yaw;
			Physics.Proj = Physics.Route.Project(position);
			Physics.HintIndex = Physics.Proj.Index;
			_networkPoseReady = true;
			Visual.Sync(Physics, 0.016f);
		}
	}

	public void AdvanceRemote(float dt)
	{
		if (_networkPoseReady)
		{
			_networkSnapshotAge += dt;
			Vector3 to = _networkPosition + _networkVelocity * Mathf.Min(_networkSnapshotAge, 0.12f);
			float weight = 1f - Mathf.Exp((0f - dt) * 18f);
			Physics.Position = Physics.Position.Lerp(to, weight);
			Physics.Velocity = _networkVelocity;
			Physics.Yaw = Mathf.LerpAngle(Physics.Yaw, _networkYaw, weight);
			Physics.Proj = Physics.Route.Project(Physics.Position, Physics.HintIndex);
			Physics.HintIndex = Physics.Proj.Index;
			Visual.Sync(Physics, dt);
		}
	}

	public void ApplyNetworkProgress(float raceS, bool finished, float finishTime)
	{
		RaceS = raceS;
		Finished = finished;
		FinishTime = finishTime;
		if (finished)
		{
			_tag.Text = "ONLINE · " + DisplayName + " · FINISH";
			_tag.Modulate = new Color("#ffd166");
		}
	}

	public void MarkFinished(float raceTime)
	{
		if (!Finished)
		{
			Finished = true;
			FinishTime = raceTime;
			_tag.Text = "ONLINE · " + DisplayName + " · FINISH";
			_tag.Modulate = new Color("#ffd166");
		}
	}

	private DriveInput RecoveryInput(float headingError, float laneError)
	{
		float steer = Mathf.Clamp(headingError * 1.7f + laneError * 0.14f, -1f, 1f);
		float num = Mathf.Lerp(30f, 10f, Mathf.Clamp(Mathf.Abs(headingError) / 1.2f, 0f, 1f));
		if (Mathf.Abs(laneError) > 3f)
		{
			num = Mathf.Min(num, 20f);
		}
		float forwardSpeed = Physics.ForwardSpeed;
		float throttle = 0f;
		float brake = 0f;
		if (forwardSpeed < num - 0.8f)
		{
			throttle = Mathf.Clamp((num - forwardSpeed) / 5f + 0.3f, 0.25f, 1f);
		}
		else if (forwardSpeed > num + 1.2f)
		{
			brake = Mathf.Clamp((forwardSpeed - num) / 8f, 0.18f, 0.75f);
		}
		else
		{
			throttle = 0.25f;
		}
		return new DriveInput
		{
			Throttle = throttle,
			Brake = brake,
			Steer = steer,
			Boost = false
		};
	}

	private float RecoveryHeadingError()
	{
		Vector3 tangent = Physics.Proj.Tangent;
		tangent.Y = 0f;
		return Mathf.Wrap(Mathf.Atan2(tangent.X, tangent.Z) - Physics.Yaw, -(float)Math.PI, (float)Math.PI);
	}

	private bool UpdateProgress(float raceTime)
	{
		TrackRoute route = Physics.Route;
		float s = Physics.Proj.S;
		float length = route.Length;
		float num = s - _previousS;
		if (route.Closed)
		{
			if (num < (0f - length) * 0.5f)
			{
				num += length;
			}
			else if (num > length * 0.5f)
			{
				num -= length;
			}
		}
		RaceS += num;
		while (_nextGateIndex < _gates.Count)
		{
			float s2 = _gates[_nextGateIndex].Info.S;
			bool flag;
			if (route.Closed)
			{
				float num2 = s2 - _previousS;
				if (num2 < (0f - length) * 0.5f)
				{
					num2 += length;
				}
				else if (num2 > length * 0.5f)
				{
					num2 -= length;
				}
				flag = num >= -0.0001f && num2 >= -0.05f && num2 <= num + 0.35f;
			}
			else
			{
				flag = _previousS < s2 && s >= s2;
			}
			if (!flag)
			{
				break;
			}
			_nextGateIndex++;
		}
		_previousS = s;
		bool flag2 = false;
		if (!route.Closed)
		{
			flag2 = (route.Def.IsEndless ? (s >= length - 1.5f) : (_nextGateIndex >= _gates.Count || s >= length - 1.5f));
		}
		else
		{
			if (!_leftStart && s > Mathf.Min(length * 0.15f, 140f))
			{
				_leftStart = true;
			}
			flag2 = _leftStart && _nextGateIndex >= _gates.Count && s < Mathf.Min(length * 0.025f, 32f);
		}
		if (!flag2)
		{
			return false;
		}
		Finished = true;
		FinishTime = raceTime;
		_tag.Text = (IsAi ? ("AI · " + DisplayName + " · FINISH") : ("ONLINE · " + DisplayName + " · FINISH"));
		_tag.Modulate = new Color("#ffd166");
		GD.Print($"[ApexNative] opponent finished driver={DisplayName} time={FinishTime:0.0}s track={route.Def.Id}");
		return true;
	}
}
