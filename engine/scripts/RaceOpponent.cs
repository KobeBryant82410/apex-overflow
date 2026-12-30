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
	public const float AiTopSpeedBonusMin = PlayerProfile.AiSpeedBoostMin;
	public const float AiTopSpeedBonusMax = PlayerProfile.AiSpeedBoostMax;
	public static float AiTopSpeedMultiplierFor(float bonus) => 1f + Mathf.Clamp(bonus, AiTopSpeedBonusMin, AiTopSpeedBonusMax);
	public static float ConfiguredAiTopSpeedMultiplier => FairRace ? 1f : AiTopSpeedMultiplierFor(PlayerProfile.AiSpeedBoost);
	public static readonly bool FairRace = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()))?.Equals("rival", StringComparison.OrdinalIgnoreCase) == true;
	private float _apexLane;
	private float _trafficOffset;
	private readonly List<AiTrafficNeighbor> _neighbors = new(3);
	private readonly AiStrategy? _effectiveStrategy;
	private readonly AiTrackTuning _trackTuning;

	private const float CornerAggression = 1.52f;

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

	private float _strategyClock;

	private string _trafficAction = AiTrafficAdvisor.ActionClear;
	private float _trafficAggressionDelta;
	private AiTrafficDecision _trafficDecision;

	public VehiclePhysics Physics { get; }

	public VehicleVisual Visual { get; }

	public float RaceS { get; private set; }

	public bool Finished { get; private set; }

	public float FinishTime { get; private set; }

	public bool IsRecovering { get; private set; }

	public int RecoveryCount { get; private set; }

	public string DisplayName { get; }

	public bool IsAi { get; }

	public AiCompanionProfile? Profile { get; }

	public AiStrategy? EffectiveStrategy => _effectiveStrategy;

	public AiTrackTuning TrackTuning => _trackTuning;

	public string StrategyLabel => Profile?.Strategy.Name ?? "经典节奏";

	public float ProgressRatio => Mathf.Clamp(RaceS / Mathf.Max(1f, Physics.Route.Length), 0f, 1f);

	public RaceOpponent(TrackRoute route, VehicleDef vehicle, IReadOnlyList<CheckpointGate> gates, IEnumerable<RouteObstacle> obstacles, IEnumerable<RouteJumpRamp> jumpRamps, float startS, string? driverName = null, float laneOffset = -2.8f, AiCompanionProfile? companionProfile = null, IEnumerable<RouteSpeedPad>? speedPads = null)
	{
		Profile = companionProfile;
		IsAi = driverName == null || companionProfile != null;
		DisplayName = companionProfile?.DriverName ?? driverName ?? "APEX-01";
		_laneOffset = laneOffset;
		if (companionProfile?.Strategy.Id == AiStrategies.Attack)
			_style = AiOvertakeTrainer.LoadStyle(route.Def);
		_trackTuning = AiTrackTuning.ForDef(route.Def);
		if (Profile != null)
		{
			_effectiveStrategy = Profile.Strategy.AdaptTo(_trackTuning);
		}
		Name = (IsAi ? "AiOpponent_" + DisplayName.Replace("-", "") : "NetworkOpponent");
		_gates = gates;
		Physics = new VehiclePhysics(vehicle, route);
		if (IsAi) Physics.TopSpeedScale = ConfiguredAiTopSpeedMultiplier;
		Physics.ResetAt(startS, refuel: true, laneOffset);
		Physics.SetObstacles(obstacles);
		Physics.SetJumpRamps(jumpRamps);
		Physics.SetSpeedPads(speedPads);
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
			Text = (IsAi ? ("AI · " + DisplayName + (Profile == null ? "" : " · " + Profile.Strategy.Name)) : ("ONLINE · " + DisplayName)),
			Font = AppFonts.SansBold,
			FontSize = 40,
			PixelSize = route.Def.IsWorld ? 0.0032f : 0.007f,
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
		DriveInput input = ComputeAiInput(dt, playerRaceS);
		string trafficSuffix = _trafficAction switch
		{
			AiTrafficAdvisor.ActionOvertake => " · 超车",
			AiTrafficAdvisor.ActionSurge or AiTrafficAdvisor.ActionFlatOut => " · 冲刺",
			AiTrafficAdvisor.ActionApex => " · 压弯",
			_ => "",
		};
		_tag.Text = (IsRecovering ? ("AI · " + DisplayName + " · RECOVER") : ("AI · " + DisplayName + (Profile == null ? "" : " · " + Profile.Strategy.Name + trafficSuffix)));
		_tag.Modulate = (IsRecovering ? new Color("#ffd166") : new Color("#7fe4ff"));
		Physics.Update(dt, input);
		Visual.Sync(Physics, dt);
		return UpdateProgress(raceTime);
	}

	private DriveInput ComputeAiInput(float dt, float playerRaceS)
	{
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
		float laneOrigin = _laneOffset;
		if (Physics.Route.Def.IsWorld)
		{
			// 连弯收窄基准走线。恢复驾驶与正常驾驶共用当前目标，防止交替抢方向。
			float horizon = Mathf.Clamp(Physics.ForwardSpeed * 1.8f, 50f, 145f);
			float bend = Physics.Route.MaxCurvatureAhead(Physics.Proj.S, horizon, 24);
			laneOrigin *= Mathf.Lerp(1f, 0.48f, Mathf.SmoothStep(0.002f, 0.011f, bend));
		}
		float num2 = laneOrigin + _trafficOffset - Physics.Proj.Lateral;
		DriveInput input;
		float lateralRecoveryLimit = _effectiveStrategy?.Id == AiStrategies.Attack ? 6.5f : 4f;
		if (IsRecovering = _recoveryTimer > 0f || Mathf.Abs(num) > 0.85f || Mathf.Abs(num2) > lateralRecoveryLimit)
		{
			input = RecoveryInput(num, num2);
			_trafficAction = AiTrafficAdvisor.ActionClear;
			_trafficAggressionDelta = 0f;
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
			if (Profile == null)
			{
				float num3 = 1f;
				if (float.IsFinite(playerRaceS))
				{
					num3 += Mathf.Clamp((playerRaceS - RaceS) / 900f, -0.05f, 0.07f);
				}
				input = Physics.AutoPilot(num3, 1.35f, laneOrigin);
				input.Boost = Physics.NitroReady;
			}
			else
			{
				input = CompanionInput(dt, playerRaceS, laneOrigin);
			}
			_recoveryStableTime = 0f;
		}
		if (Physics.Route.Def.IsWorld) KeepFollowingDistance(ref input);
		return input;
	}

	// Detached physics-only opponent. Never added to a scene or advanced through rendering.
	private readonly RaceStyle _style = RaceStyle.Default;
	private RaceOpponent(TrackRoute route, VehicleDef vehicle, RaceStyle style, float lane)
	{
		_style = style;
		_laneOffset = lane;
		Profile = new AiCompanionProfile(DriverName, vehicle.Id, AiStrategies.Attack, 0, lane);
		DisplayName = DriverName;
		IsAi = true;
		_trackTuning = AiTrackTuning.ForDef(route.Def);
		_effectiveStrategy = Profile.Strategy.AdaptTo(_trackTuning);
		_gates = [];
		Visual = null!;
		_tag = null!;
		Physics = new VehiclePhysics(vehicle, route) { TopSpeedScale = 1f };
		Physics.SetFuelTankScale(RaceRules.FuelTankScale(route.Def), refuel: true);
		Physics.ResetAt(8f, true, lane);
	}

	internal static RaceResult TimeTrial(TrackRoute route, VehicleDef vehicle, RaceStyle style, float lane, bool traffic)
	{
		var driver = new RaceOpponent(route, vehicle, style, lane);
		try
		{
			var car = driver.Physics;
			var rival = traffic ? new VehiclePhysics(vehicle, route) : null;
			rival?.ResetAt(22f, true, lane);
			const float dt = 1f / 60f;
			float previous = car.Proj.S, progress = previous, offroad = 0, contact = 0;
			int limit = (int)((route.Length / 15f + 30f) / dt);
			for (int tick = 1; tick <= limit; tick++)
			{
				driver._neighbors.Clear();
				if (rival != null) driver.AddNeighbor(rival, 0);
				car.Update(dt, driver.ComputeAiInput(dt, float.NaN));
				if (rival != null)
				{
					rival.Update(dt, rival.AutoPilot(0.94f, 1.35f, lane, planBraking: true));
					if (VehiclePhysics.ResolveVehicleCollision(car, rival)) contact += dt;
				}
				if (car.Offroad) offroad += dt;
				float current = car.Proj.S, delta = current - previous;
				if (route.Closed) delta = Mathf.Wrap(delta, -route.Length / 2f, route.Length / 2f);
				if (!float.IsFinite(delta) || Mathf.Abs(delta) > 10f) break;
				progress += delta;
				if (progress >= route.Length - (route.Closed ? 0f : 1.5f))
					return new(tick * dt, car.GuardrailHits, offroad, contact);
				previous = current;
			}
			return new(float.PositiveInfinity, 0, 0, 0);
		}
		finally { driver.Free(); }
	}

	private DriveInput CompanionInput(float dt, float playerRaceS, float laneOrigin)
	{
		AiStrategy strategy = _effectiveStrategy!;
		_strategyClock += dt;
		float relative = float.IsFinite(playerRaceS) ? playerRaceS - RaceS : 0f;
		float pace = strategy.SpeedScale;
		if (float.IsFinite(playerRaceS))
		{
			// 只在有限范围内追随领跑节奏，避免突然加速破坏可预测性。
			// 落后时积极追近，领先时只轻微收油，保持激进但不突兀的节奏。
			pace += Mathf.Clamp(relative / 90f, -0.35f, 1f) * strategy.RubberBandStrength;
		}

		float routeLimit = Mathf.Max(2.4f, Physics.Route.HalfWidth - 2.35f);
		float weave = Mathf.Sin(_strategyClock * (0.42f + strategy.LaneWeave * 0.21f) + Profile!.GridSlot * 1.7f);
		float lane = laneOrigin;
		float lookMeters = Mathf.Clamp(Physics.ForwardSpeed * 1.35f * _trackTuning.LookAheadScale, 26f, 124f);
		float kNear = SignedCurvatureAt(Physics.Proj.S + lookMeters * 0.55f);
		float kFar = SignedCurvatureAt(Physics.Proj.S + lookMeters);
		float kTurn = Mathf.Abs(kFar) > Mathf.Abs(kNear) ? kFar : kNear;
		float apexFactor = strategy.Id == AiStrategies.Attack ? 1.06f : 0.84f;
		float apexTarget = -Mathf.Sign(kTurn) * Mathf.Clamp(Mathf.Abs(kTurn) / 0.011f, 0f, 1f)
			* apexFactor * _trackTuning.ApexScale;
		_apexLane = Mathf.Lerp(_apexLane, apexTarget, 1f - Mathf.Exp(-dt * 1.85f * _trackTuning.ApexScale));
		lane += _apexLane * _style.Apex;
		float tacticalWindow = _trackTuning.OvertakeWindowScale;
		if (strategy.Id == AiStrategies.Attack)
		{
			// 车道选择交给强化学习交通策略，避免正弦摆线覆盖超车动作。
			if (float.IsFinite(playerRaceS) && relative > -20f * tacticalWindow && relative < 165f * tacticalWindow)
				pace += 0.03f;
		}
		else
		{
			lane += weave * strategy.LaneWeave;
		}
		float trafficPace = ApplyTrafficAwareness(dt, strategy, ref lane, routeLimit);
		lane = Mathf.Clamp(lane, -routeLimit, routeLimit);
		if (strategy.Id == AiStrategies.Attack)
			return AiOvertakePolicy.ComputeAttackDrive(Physics, lane, _trafficDecision, _trackTuning, _style);
		float maxPace = strategy.Id == AiStrategies.Attack ? 1.15f : 1.0f;
		pace = Mathf.Clamp(pace * trafficPace, 0.68f, maxPace);
		DriveInput input = Physics.AutoPilot(pace, strategy.CornerAggression + _trafficAggressionDelta, lane, planBraking: true);

		float ahead = Mathf.Clamp(Physics.ForwardSpeed * 2.8f * _trackTuning.LookAheadScale, 56f, 240f);
		float curveAhead = Physics.Route.MaxCurvatureAhead(Physics.Proj.S, ahead, 16);
		float straightLimit = (strategy.Id == AiStrategies.Attack ? 0.00360f : 0.00240f) * _trackTuning.StraightLimitScale;
		bool rivalClose = float.IsFinite(playerRaceS) && relative > -130f * tacticalWindow && relative < 180f * tacticalWindow;
		bool useNitro = Physics.ForwardSpeed > 16f
		                && curveAhead <= straightLimit
		                && (rivalClose || strategy.NitroAggression >= 0.54f)
		                && strategy.NitroAggression >= 0.32f;
		input.Boost = Physics.NitroReady && useNitro && input.Brake == 0f && !Physics.Offroad
			&& !input.Handbrake && _trafficAction != AiTrafficAdvisor.ActionFollow;
		return input;
	}

	internal void UpdateTraffic(VehiclePhysics player, RaceOpponent primary, List<RaceOpponent> companions)
	{
		_neighbors.Clear();
		AddNeighbor(player, -1);
		if (primary != this && !primary.Finished) AddNeighbor(primary.Physics, 0);
		foreach (RaceOpponent other in companions)
			if (other != this && !other.Finished) AddNeighbor(other.Physics, other.Profile!.GridSlot);
	}

	private void AddNeighbor(VehiclePhysics other, int slot)
	{
		float gap = other.Proj.S - Physics.Proj.S;
		if (Physics.Route.Closed)
		{
			float length = Physics.Route.Length;
			if (gap < -length * 0.5f) gap += length;
			else if (gap > length * 0.5f) gap -= length;
		}
		if (gap > -25f && gap < 60f)
			_neighbors.Add(new AiTrafficNeighbor(gap, other.Proj.Lateral, other.ForwardSpeed, slot));
	}

	private void KeepFollowingDistance(ref DriveInput input)
	{
		// 双排起步和窄道出弯时，恢复驾驶也要给前车留出刹车空间。
		float speed = Physics.ForwardSpeed;
		if (speed < 1f) return;
		float spacing = 6.5f + speed * 0.12f;
		foreach (var other in _neighbors)
		{
			if (other.DeltaS < 0.5f || other.DeltaS > 24f) continue;
			if (Mathf.Abs(other.Lateral - Physics.Proj.Lateral) > 2.35f) continue;
			float closingSpeed = speed - other.ForwardSpeed;
			float excessSpeed = closingSpeed + (spacing - other.DeltaS) * 1.25f;
			if (excessSpeed <= 0f) continue;
			input.Boost = false;
			input.Throttle = 0f;
			input.Brake = Mathf.Max(input.Brake, Mathf.Clamp(excessSpeed * 0.12f, 0f, 1f));
		}
	}

	private float ApplyTrafficAwareness(float dt, AiStrategy strategy, ref float lane, float routeLimit)
	{
		float curvature = Physics.Route.MaxCurvatureAhead(Physics.Proj.S,
			Mathf.Clamp(Physics.ForwardSpeed * 2.2f, 48f, 165f), 16);
		float signedCurvature = SignedCurvatureAt(Physics.Proj.S + Mathf.Clamp(Physics.ForwardSpeed * 1.25f, 22f, 75f));
		if (strategy.Id == AiStrategies.Attack)
		{
			float baseLane = lane;
			float currentLateral = Mathf.Clamp(baseLane + _trafficOffset, -routeLimit, routeLimit);
			AiTrafficDecision attackDecision = AiTrafficAdvisor.Evaluate(strategy, currentLateral, routeLimit,
				Mathf.Max(0f, Physics.ForwardSpeed), _neighbors, dt, _trackTuning, curvature, signedCurvature);
			if (attackDecision.Action == AiTrafficAdvisor.ActionOvertake)
			{
				float step = attackDecision.LaneDelta * _style.Pass;
				float limit = Mathf.Abs(attackDecision.TargetOffset);
				attackDecision = attackDecision with { LaneDelta = Mathf.Clamp(step, -limit, limit) };
			}
			_trafficOffset = AiOvertakePolicy.NextTrafficOffset(_trafficOffset, attackDecision, dt);
			lane = Mathf.Clamp(baseLane + _trafficOffset, -routeLimit, routeLimit);
			_trafficAction = attackDecision.Action;
			_trafficAggressionDelta = attackDecision.AggressionDelta;
			_trafficDecision = attackDecision;
			return attackDecision.PaceScale;
		}
		AiTrafficDecision decision = AiTrafficAdvisor.Evaluate(strategy, lane, routeLimit,
			Mathf.Max(0f, Physics.ForwardSpeed), _neighbors, dt, _trackTuning, curvature, signedCurvature);
		_trafficOffset = AiTrafficAdvisor.SmoothTrafficOffset(_trafficOffset, decision, lane, dt, _neighbors);
		lane += _trafficOffset;
		_trafficAction = decision.Action;
		_trafficAggressionDelta = decision.AggressionDelta;
		return decision.PaceScale;
	}

	private float SignedCurvatureAt(float rawS)
	{
		float s = Physics.Route.WrapS(rawS);
		int index = Mathf.Clamp(Mathf.RoundToInt(s / Physics.Route.Ds), 0, Physics.Route.Samples.Length - 1);
		return Physics.Route.Samples[index].Curvature;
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

	public void SetSpeedPads(IEnumerable<RouteSpeedPad>? speedPads) => Physics.SetSpeedPads(speedPads);

	public void RefreshAiSpeedScale()
	{
		if (IsAi) Physics.TopSpeedScale = ConfiguredAiTopSpeedMultiplier;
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
