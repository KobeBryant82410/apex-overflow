using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public struct DriveInput
{
    public float Throttle;
    public float Brake;
    public float Steer;
    public bool Handbrake;
    public bool Boost;
}

public struct RouteObstacle
{
    public Vector3 BasePosition;
    public float Radius;
    public float Height;
    public float S;
    public float Lateral;
    public string Label;
}

public struct RouteJumpRamp
{
    public float S;
    public float Length;
    public float Lateral;
    public float HalfWidth;
    public float Height;
    public string Label;
}

public struct RouteSpeedPad
{
    public float S;
    public float Length;
    public float Lateral;
    public float HalfWidth;
    public float Duration;
    public string Label;
}

/// <summary>
/// 原生 C# 街机/半模拟车辆动力学：
/// 纵向前进/倒车/制动、横向抓地衰减漂移、速度敏感转向、坡度重力、路肩越野减速、
/// 护栏约束、实体障碍物扫掠、飞坡抬升/腾空/落地、燃油消耗与自动驾驶输入生成。
/// 整套物理不依赖引擎碰撞体，确定性且易于调参。
/// </summary>
public sealed class VehiclePhysics
{
    public const float GuardMargin = 2.25f;
    public const float LaneOffset = 2.8f;
    public const float DefaultRailLateralOffset = 3.1f;
    public const float RailInnerFaceInset = 0.06f;
    public const float RailClearance = 0.05f;
    public float RailLateralOffset { get; set; } = DefaultRailLateralOffset;

    public VehicleDef Def { get; private set; }
    public TrackRoute Route { get; private set; }
    public float TopSpeedScale { get; set; } = 1f;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Yaw;
    public float Steer;
    public float Fuel;
    public float FuelUsed;
    public float FuelTankScale { get; private set; } = 1f;
    public float TankCapacity => Def.TankLiters * FuelTankScale;
    public float TotalDistance;
    public float DriftScore;
    public float DriftTime;
    public int HintIndex = -1;
    public RouteProjection Proj;
    public bool Offroad { get; private set; }
    public bool FuelEmpty => Fuel <= 0.0001f;
    public float SpeedKph => Velocity.Length() * 3.6f;
    public float ForwardSpeed => Velocity.Dot(new Vector3(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw)));
    public float SlipAngle
    {
        get
        {
            Vector3 fwd = new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
            Vector3 right = new(fwd.Z, 0f, -fwd.X);
            float vLong = Velocity.Dot(fwd);
            float vLat = Velocity.Dot(right);
            return Mathf.Atan2(vLat, Mathf.Abs(vLong) + 0.35f);
        }
    }
    public float FuelRatio => TankCapacity > 0f ? Mathf.Clamp(Fuel / TankCapacity, 0f, 1f) : 0f;
    public float IdleRpm => Def.Id switch
    {
        "camaro-ls" => 720f,
        "c7-grand-sport" => 820f,
        "redwood-r5" => 1000f,
        "neon-rs" => 860f,
        "mclaren-p1" => 1020f,
        _ => 940f,
    };
    public float RedlineRpm => Def.Id switch
    {
        "camaro-ls" => 6100f,
        "c7-grand-sport" => 6800f,
        "redwood-r5" => 7900f,
        "neon-rs" => 8300f,
        "mclaren-p1" => 8500f,
        _ => 8700f,
    };
    public int Gear
    {
        get
        {
            float kmh = SpeedKph;
            if (ForwardSpeed < -0.6f) return -1;
            if (kmh < 1.5f) return 0;
            float frac = Mathf.Clamp(kmh / (Def.TopSpeed * 3.6f), 0f, 1f);
            return Mathf.Clamp(1 + (int)(frac * 6f), 1, 6);
        }
    }
    public float Rpm
    {
        get
        {
            float idle = IdleRpm;
            float redline = RedlineRpm;
            int gear = Gear;
            if (gear < 0)
            {
                float reverseFrac = Mathf.Clamp(-ForwardSpeed / Mathf.Max(1f, Def.ReverseTop), 0f, 1f);
                return Mathf.Clamp(idle + (redline - idle) * reverseFrac * 0.42f, idle, redline * 0.9f);
            }
            if (gear == 0)
            {
                float blip = idle + (redline - idle) * (ThrottleSmoothed * 0.44f + Mathf.Abs(Steer) * 0.04f);
                return Mathf.Clamp(blip + _nitroEnvelope * 180f, idle, redline * 0.92f);
            }
            float frac = Mathf.Clamp(SpeedKph / (Def.TopSpeed * 3.6f), 0f, 1f);
            float span = 1f / 6f;
            float local = Mathf.Clamp((frac - (gear - 1) * span) / span, 0f, 1f);
            float lowFrac = gear == 1
                ? 0.28f + 0.22f * ThrottleSmoothed
                : 0.56f + 0.08f * ThrottleSmoothed;
            float rpmFrac = lowFrac + (0.98f - lowFrac) * Mathf.Pow(local, 0.72f);
            float rpm = idle + (redline - idle) * rpmFrac;
            rpm += Mathf.Abs(Steer) * 140f + _nitroEnvelope * 260f;
            return Mathf.Clamp(rpm, idle, redline * 1.02f);
        }
    }
    public bool ImpactThisFrame { get; private set; }
    public float ImpactStrength { get; private set; }
    public bool GuardrailContact { get; private set; }
    public bool ObstacleContact { get; private set; }
    public int ObstacleHits { get; private set; }
    public bool VehicleContact { get; private set; }
    public int VehicleHits { get; private set; }
    public int GuardrailHits { get; private set; }
    public string LastImpactLabel { get; private set; } = "";
    public float ScrapeCooldown;
    public float WheelAngle;
    private float _steerInputSmoothed;
    public float ThrottleSmoothed { get; private set; }
    public float BrakeSmoothed { get; private set; }
    public float LateralG { get; private set; }
    private readonly List<RouteObstacle> _obstacles = new();
    private readonly List<RouteJumpRamp> _jumpRamps = new();
    private readonly List<RouteSpeedPad> _speedPads = new();
    private const float RampEaseFraction = 0.30f;
    private const float JumpGravity = 9.81f;
    private const float MaxLaunchVerticalSpeed = 6.6f;
    private const float AirTrajectoryFollow = 7.5f;
    private const float AirLaneHold = 0.72f;
    private bool _airborne;
    private bool _onRampState;
    private int _activeRampIndex = -1;
    private float _verticalVelocity;
    private float _airTime;
    private float _airPeakHeight;
    private string _jumpLabel = "";
    public bool OnRamp { get; private set; }
    public bool Airborne => _airborne;
    public float AirHeight { get; private set; }
    public float VerticalVelocity => _verticalVelocity;
    public int JumpLaunches { get; private set; }
    public int JumpLandings { get; private set; }
    public float LastJumpAirtime { get; private set; }
    public float LastJumpPeakHeight { get; private set; }
    public string LastJumpLabel { get; private set; } = "";
    public const float JumpBoostDuration = 5f;
    private float _jumpBoostRemaining;
    public bool JumpBoostActive => _jumpBoostRemaining > 0f;
    public float JumpBoostRemaining => _jumpBoostRemaining;
    public int JumpBoostTriggers { get; private set; }

    public const float SpeedPadBoostDuration = 6f;
    private float _speedPadBoostRemaining;
    private int _speedPadInsideIndex = -1;
    public bool SpeedPadActive => _speedPadBoostRemaining > 0f;
    public float SpeedPadRemaining => _speedPadBoostRemaining;
    public int SpeedPadTriggers { get; private set; }
    public int SpeedPadCount => _speedPads.Count;
    public bool AssistNitroActive => JumpBoostActive || SpeedPadActive;
    public float AssistNitroRemaining => Mathf.Max(_jumpBoostRemaining, _speedPadBoostRemaining);

    // ── 氮气加速 NITRO SURGE（移植自旧版 Abilities.js 的 3s 加速 + 16s 冷却设计）──
    public const float NitroDuration = 3.0f;
    public const float NitroCooldownTotal = 16.0f;
    private const float NitroRampIn = 0.12f;
    private const float NitroRampOut = 0.30f;
    private const float NitroJetForce = 4200f;
    private const float NitroWheelTorque = 1800f;
    private float _nitroCharge;
    private float _nitroCooldown;
    private float _nitroActiveRemaining;
    private float _nitroEnvelope;
    public float NitroCharge => _nitroCharge;
    public float NitroCooldownRemaining => _nitroCooldown;
    public bool ManualNitroActive => _nitroActiveRemaining > 0f;
    public float ManualNitroRemaining => _nitroActiveRemaining;
    public float NitroActiveRemaining => ManualNitroActive ? _nitroActiveRemaining : AssistNitroRemaining;
    public float NitroActiveDuration => ManualNitroActive
        ? NitroDuration
        : (JumpBoostActive && _jumpBoostRemaining >= _speedPadBoostRemaining ? JumpBoostDuration : SpeedPadBoostDuration);
    public float AssistNitroEnvelope
    {
        get
        {
            float envelope = 0f;
            if (JumpBoostActive) envelope = Mathf.Max(envelope, BoostEnvelope(_jumpBoostRemaining, JumpBoostDuration));
            if (SpeedPadActive) envelope = Mathf.Max(envelope, BoostEnvelope(_speedPadBoostRemaining, SpeedPadBoostDuration));
            return envelope;
        }
    }
    public float NitroEnvelope => Mathf.Max(_nitroEnvelope, AssistNitroEnvelope);
    public bool NitroActive => ManualNitroActive || AssistNitroActive;
    public bool NitroReady => !NitroActive && _nitroCharge >= 1f - 1e-4f && _nitroCooldown <= 0f;
    public float NitroRatio => NitroActive ? Mathf.Clamp(NitroActiveRemaining / NitroActiveDuration, 0f, 1f) : Mathf.Clamp(_nitroCharge, 0f, 1f);
    public float NitroBoostAccel => (NitroJetForce + NitroWheelTorque / Mathf.Max(0.15f, Def.WheelRadius)) / Mathf.Max(600f, Def.Mass);
    public float ActiveNitroAccel => NitroBoostAccel * NitroEnvelope;
    public int NitroTriggers { get; private set; }
    public float NitroBoostedTime { get; private set; }

    public VehiclePhysics(VehicleDef def, TrackRoute route, float fuelTankScale = 1f)
    {
        Def = def;
        Route = route;
        FuelTankScale = Mathf.Max(0.1f, fuelTankScale);
        RailLateralOffset = route.Def.Layout switch
        {
            "city-vision" => 0.22f,
            "geneva" or "zurich" or "lausanne" => GenevaCircuit.Shoulder,
            "hongkong" => route.Def.Id == "hongkong" ? .65f : HongKongCircuit.Shoulder,
            _ => DefaultRailLateralOffset,
        };
        Fuel = TankCapacity;
        ResetAt(8f, true);
    }

    public void SetObstacles(IEnumerable<RouteObstacle> obstacles)
    {
        _obstacles.Clear();
        if (obstacles != null) _obstacles.AddRange(obstacles);
        ObstacleHits = 0;
    }

    public int ObstacleCount => _obstacles.Count;

    public void SetJumpRamps(IEnumerable<RouteJumpRamp> ramps)
    {
        _jumpRamps.Clear();
        if (ramps != null)
        {
            foreach (RouteJumpRamp ramp in ramps)
            {
                if (!float.IsFinite(ramp.S) || !float.IsFinite(ramp.Length) || !float.IsFinite(ramp.Lateral)
                    || !float.IsFinite(ramp.HalfWidth) || !float.IsFinite(ramp.Height)) continue;
                if (ramp.Length < 2f || ramp.HalfWidth < 0.5f || ramp.Height <= 0.05f) continue;
                var safe = ramp;
                safe.Length = Mathf.Clamp(safe.Length, 2f, 60f);
                safe.HalfWidth = Mathf.Clamp(safe.HalfWidth, 0.5f, 12f);
                safe.Height = Mathf.Clamp(safe.Height, 0.05f, 5f);
                safe.Label ??= "";
                _jumpRamps.Add(safe);
            }
            _jumpRamps.Sort((a, b) => a.S.CompareTo(b.S));
        }
        JumpLaunches = 0;
        JumpLandings = 0;
        LastJumpAirtime = 0f;
        LastJumpPeakHeight = 0f;
        LastJumpLabel = "";
        _jumpBoostRemaining = 0f;
        JumpBoostTriggers = 0;
        _speedPadBoostRemaining = 0f;
        _speedPadInsideIndex = -1;
        SpeedPadTriggers = 0;
        _airborne = false;
        _onRampState = false;
        _activeRampIndex = -1;
        OnRamp = false;
        AirHeight = 0f;
        _verticalVelocity = 0f;
    }

    public int JumpRampCount => _jumpRamps.Count;

    public void SetSpeedPads(IEnumerable<RouteSpeedPad>? pads)
    {
        _speedPads.Clear();
        if (pads != null)
        {
            foreach (RouteSpeedPad pad in pads)
            {
                if (!float.IsFinite(pad.S) || !float.IsFinite(pad.Length) || !float.IsFinite(pad.Lateral)
                    || !float.IsFinite(pad.HalfWidth) || !float.IsFinite(pad.Duration)) continue;
                if (pad.Length < 1.5f || pad.HalfWidth < 0.5f || pad.Duration <= 0.05f) continue;
                RouteSpeedPad safe = pad;
                safe.Length = Mathf.Clamp(safe.Length, 1.5f, 16f);
                safe.HalfWidth = Mathf.Clamp(safe.HalfWidth, 0.5f, 4f);
                safe.Duration = Mathf.Clamp(safe.Duration, 0.1f, 20f);
                safe.Label ??= "";
                _speedPads.Add(safe);
            }
            _speedPads.Sort((a, b) => a.S.CompareTo(b.S));
        }
        _speedPadBoostRemaining = 0f;
        _speedPadInsideIndex = -1;
        SpeedPadTriggers = 0;
    }

    /// <summary>坡面高度（米）：s 为路线绝对弧长，坡外严格为 0，入口一阶平滑、坡顶保持正斜率形成抛台。</summary>
    public static float RampHeightAt(in RouteJumpRamp ramp, float s)
    {
        if (ramp.Length <= 1e-4f || ramp.Height <= 0f) return 0f;
        float u = Mathf.Clamp((s - ramp.S) / ramp.Length, 0f, 1f);
        float norm = 1f - RampEaseFraction * 0.5f;
        if (u <= RampEaseFraction)
            return ramp.Height * (u * u) / (2f * RampEaseFraction * norm);
        return ramp.Height * (u - RampEaseFraction * 0.5f) / norm;
    }

    /// <summary>坡面沿路线方向的坡度 dh/ds，用于车辆爬坡重力分量与判读。</summary>
    public static float RampSlopeAt(in RouteJumpRamp ramp, float s)
    {
        if (ramp.Length <= 1e-4f || ramp.Height <= 0f) return 0f;
        float u = (s - ramp.S) / ramp.Length;
        if (u < 0f || u > 1f) return 0f;
        float norm = 1f - RampEaseFraction * 0.5f;
        float lipSlope = ramp.Height / (ramp.Length * norm);
        if (u <= RampEaseFraction) return lipSlope * (u / RampEaseFraction);
        return lipSlope;
    }

    public static float RampLipSlope(in RouteJumpRamp ramp)
    {
        if (ramp.Length <= 1e-4f || ramp.Height <= 0f) return 0f;
        return ramp.Height / (ramp.Length * (1f - RampEaseFraction * 0.5f));
    }

    /// <summary>护栏内侧碰撞面所允许的车辆中心横向范围（随车宽变化，和可视 W 型护栏对齐）。</summary>
    private float CourseInset => Route.Def.Id == "hongkong" ? .155f : RailInnerFaceInset;
    public float GuardCenterLimit => Route.HalfWidthAt(Proj.S) + RailLateralOffset - CourseInset - RailClearance - Def.CarWidth * 0.5f;

    public void SetVehicle(VehicleDef def, bool refuel = true)
    {
        float ratio = FuelRatio;
        Def = def;
        Fuel = refuel ? TankCapacity : ratio * TankCapacity;
        Velocity = Vector3.Zero;
        Steer = 0f;
    }

    public void SetRoute(TrackRoute route, float startS, bool refuel = true)
    {
        Route = route;
        ResetAt(startS, refuel);
    }

    public void ResetAt(float s, bool refuel = false, float lateral = LaneOffset)
    {
        s = Route.WrapS(s);
        int idx = Mathf.Clamp((int)Mathf.Round(s / Route.Ds), 0, Route.Samples.Length - 1);
        var smp = Route.Samples[idx];
        Position = smp.Pos + smp.Right * lateral;
        Yaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z);
        Velocity = Vector3.Zero;
        Steer = 0f;
        _steerInputSmoothed = 0f;
        ThrottleSmoothed = 0f;
        BrakeSmoothed = 0f;
        LateralG = 0f;
        HintIndex = idx;
        Proj = Route.Project(Position, idx);
        Proj.Lateral = lateral;
        Offroad = false;
        ImpactThisFrame = false;
        VehicleContact = false;
        VehicleHits = 0;
        ScrapeCooldown = 0f;
        _nitroCharge = 0f;
        _nitroCooldown = 0f;
        _nitroActiveRemaining = 0f;
        _nitroEnvelope = 0f;
        NitroTriggers = 0;
        NitroBoostedTime = 0f;
        _airborne = false;
        _onRampState = false;
        _activeRampIndex = -1;
        OnRamp = false;
        AirHeight = 0f;
        _verticalVelocity = 0f;
        _airTime = 0f;
        _airPeakHeight = 0f;
        _jumpLabel = "";
        JumpLaunches = 0;
        JumpLandings = 0;
        LastJumpAirtime = 0f;
        LastJumpPeakHeight = 0f;
        LastJumpLabel = "";
        _jumpBoostRemaining = 0f;
        JumpBoostTriggers = 0;
        _speedPadBoostRemaining = 0f;
        _speedPadInsideIndex = -1;
        SpeedPadTriggers = 0;
        if (refuel) { Fuel = TankCapacity; FuelUsed = 0f; }
    }

    public void SetFuelTankScale(float scale, bool refuel = true)
    {
        float ratio = FuelRatio;
        FuelTankScale = Mathf.Max(0.1f, scale);
        Fuel = refuel ? TankCapacity : ratio * TankCapacity;
        if (refuel) FuelUsed = 0f;
    }

    public void Update(float rawDt, DriveInput input)
    {
        float dt = Mathf.Clamp(rawDt, 0f, 0.05f);
        if (dt <= 0f) return;
        if (_jumpBoostRemaining > 0f) _jumpBoostRemaining = Mathf.Max(0f, _jumpBoostRemaining - dt);
        if (_speedPadBoostRemaining > 0f) _speedPadBoostRemaining = Mathf.Max(0f, _speedPadBoostRemaining - dt);
        if (AssistNitroActive && !ManualNitroActive) NitroBoostedTime += dt;
        ImpactThisFrame = false;
        ImpactStrength = 0f;
        GuardrailContact = false;
        ObstacleContact = false;
        VehicleContact = false;
        LastImpactLabel = "";
        ScrapeCooldown = Mathf.Max(0f, ScrapeCooldown - dt);
        bool wasAirborne = _airborne;
        bool wasOnRamp = _onRampState;
        int wasRampIndex = _activeRampIndex;
        OnRamp = false;

        var p = Route.Project(Position, HintIndex);
        HintIndex = p.Index;

        float throttle = Mathf.Clamp(input.Throttle, 0f, 1f);
        float brake = Mathf.Clamp(input.Brake, 0f, 1f);
        if (FuelEmpty) throttle = 0f;
        ThrottleSmoothed = Mathf.Lerp(ThrottleSmoothed, throttle, 1f - Mathf.Exp(-dt * 10f));
        BrakeSmoothed = Mathf.Lerp(BrakeSmoothed, brake, 1f - Mathf.Exp(-dt * 12f));
        _steerInputSmoothed = Mathf.Lerp(_steerInputSmoothed, Mathf.Clamp(input.Steer, -1f, 1f), 1f - Mathf.Exp(-dt * 6.5f));

        Vector3 fwd = new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
        Vector3 right = new(fwd.Z, 0f, -fwd.X);
        float vLong = Velocity.Dot(fwd);
        float vLat = Velocity.Dot(right);
        float absSpeed = Mathf.Abs(vLong);
        float effectiveTop = Def.TopSpeed * TopSpeedScale;
        float speedFrac = Mathf.Clamp(absSpeed / Mathf.Max(1f, Def.TopSpeed * TopSpeedScale), 0f, 1.25f);

        bool offroad = !wasAirborne && Mathf.Abs(p.Lateral) > Route.HalfWidthAt(p.S) + 0.25f;
        Offroad = offroad;
        float offroadDepth = offroad ? Mathf.Clamp((Mathf.Abs(p.Lateral) - Route.HalfWidthAt(p.S)) / (GuardMargin + 0.6f), 0f, 1f) : 0f;
        float offroadGrip = Mathf.Lerp(0.62f, 0.92f, Def.OffroadRetention);
        UpdateNitro(dt, input.Boost, vLong, absSpeed, offroad);

        // 转向：随速度收窄最大转角，模拟高速稳定。
        float steerLimit = Def.SteerMaxDeg * (Mathf.Pi / 180f) * (1f - 0.60f * Mathf.Clamp(speedFrac, 0f, 1f));
        float steerTarget = _steerInputSmoothed * steerLimit;
        Steer = Mathf.Lerp(Steer, steerTarget, 1f - Mathf.Exp(-dt * 7.5f));

        // 纵向加速度
        float longAccel = 0f;
        if (throttle > 0.005f)
        {
            if (vLong < -0.8f) longAccel += Def.BrakeDecel * throttle;
            else
            {
                float curve = Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Clamp(vLong / effectiveTop, 0f, 1f), 1.75f));
                float offroadPower = offroad ? Mathf.Lerp(0.42f, 1f, Def.OffroadRetention) : 1f;
                longAccel += Def.Accel * throttle * curve * offroadPower;
            }
        }
        if (brake > 0.005f)
        {
            if (vLong > 0.7f) longAccel -= Def.BrakeDecel * brake;
            else if (vLong > -Def.ReverseTop) longAccel -= Def.Accel * 0.5f * brake * (1f - Mathf.Clamp(-vLong / Def.ReverseTop, 0f, 1f));
        }
        bool handbrake = input.Handbrake && !FuelEmpty;
        if (handbrake && absSpeed > 0.4f) longAccel -= Mathf.Sign(vLong) * 7.5f;
        if (throttle < 0.005f && brake < 0.005f && absSpeed > 0.15f)
        {
            // 松油滑行：滚阻 + 风阻
            longAccel -= Mathf.Sign(vLong) * (0.75f + 0.28f * vLong * vLong / Mathf.Max(1f, Def.TopSpeed));
        }
        if (offroad)
        {
            longAccel -= Mathf.Sign(vLong) * (0.6f + 1.9f * (1f - Def.OffroadRetention) * (0.5f + offroadDepth) + 0.035f * absSpeed);
        }
        // 手动氮气、飞坡氮气与路块氮气共用同一条喷气推力链路；同时触发时只取最高包络，不叠加。
        float activeNitroEnvelope = NitroEnvelope;
        if (activeNitroEnvelope > 0f && !FuelEmpty && vLong > -0.5f)
        {
            float nitroOffroad = offroad ? Mathf.Lerp(0.55f, 1f, Def.OffroadRetention) : 1f;
            longAccel += NitroBoostAccel * activeNitroEnvelope * nitroOffroad;
        }
        // 氮气结束后超过极速的部分平滑回落，避免松油后长期停留在超速状态。
        if (vLong > effectiveTop) longAccel -= (vLong - effectiveTop) * 1.35f + 0.6f;
        // 坡度（沿路线切线的高度梯度在当前车头方向上的分量）
        int n = Route.Samples.Length;
        int i0 = p.Index;
        int ia = Route.Closed ? (i0 - 2 + n) % n : Mathf.Max(0, i0 - 2);
        int ib = Route.Closed ? (i0 + 2) % n : Mathf.Min(n - 1, i0 + 2);
        float sGrad = (Route.Samples[ib].Pos.Y - Route.Samples[ia].Pos.Y) / Mathf.Max(1e-4f, (ib - ia + (Route.Closed ? n : 0)) % n * Route.Ds);
        longAccel -= 9.81f * sGrad * fwd.Dot(p.Tangent);
        if (wasAirborne)
        {
            longAccel = -0.028f * vLong;
        }
        else if (wasOnRamp && wasRampIndex >= 0 && wasRampIndex < _jumpRamps.Count)
        {
            RouteJumpRamp activeRamp = _jumpRamps[wasRampIndex];
            longAccel -= JumpGravity * RampSlopeAt(activeRamp, p.S) * fwd.Dot(p.Tangent);
        }

        vLong += longAccel * dt;

        // 横向抓地与漂移
        float gripRate = wasAirborne ? 0f : (offroad ? Def.Grip * offroadGrip : Def.Grip);
        if (handbrake && !wasAirborne) gripRate = Def.HandbrakeGrip;
        float latAccel = -vLat * gripRate;
        LateralG = latAccel;
        vLat += latAccel * dt;

        // 航向角速度（自行车模型 + 手刹甩尾增益）
        float yawRate = 0f;
        if (absSpeed > 0.3f && !wasAirborne)
        {
            yawRate = vLong * Mathf.Tan(Steer) / Def.WheelBase * Def.YawGrip;
            if (handbrake) yawRate *= Def.HandbrakeYawBoost;
            if (offroad) yawRate *= Mathf.Lerp(0.82f, 1f, Def.OffroadRetention);
            float maxYaw = Mathf.Min(2.0f, 24f / Mathf.Max(9f, absSpeed));
            yawRate = Mathf.Clamp(yawRate, -maxYaw, maxYaw);
        }
        Yaw += yawRate * dt;
        Yaw = Mathf.Wrap(Yaw, -Mathf.Pi, Mathf.Pi);

        Velocity = fwd * vLong + right * vLat;
        if (throttle < 0.005f && brake < 0.005f && Velocity.LengthSquared() < 0.04f) Velocity = Vector3.Zero;
        Vector3 previousPosition = Position;
        Position += Velocity * dt;

        var q = Route.Project(Position, HintIndex);
        HintIndex = q.Index;
        if (!wasAirborne)
        {
            // 先做实体障碍物（检查点门柱等）连续碰撞：按车身三个圆近似 OBB 并做线段扫掠，
            // 即使单帧位移较大也不会从立柱中穿过去。
            ResolveObstacles(previousPosition);
            q = Route.Project(Position, HintIndex);
            HintIndex = q.Index;

            // 重新投影并约束护栏：按旋转后车身在赛道横向的真实投影宽度计算，漂移横摆时车角也不穿钢板。
            float halfW = Def.CarWidth * 0.5f;
            float halfL = Def.CarLength * 0.5f;
            Vector3 cfwd = new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
            Vector3 cright = new(cfwd.Z, 0f, -cfwd.X);
            float lateralExtent = halfW * Mathf.Abs(cright.Dot(q.Right)) + halfL * Mathf.Abs(cfwd.Dot(q.Right));
            float guardCenter = Route.HalfWidthAt(q.S) + RailLateralOffset - CourseInset - RailClearance - lateralExtent;
            if (Mathf.Abs(q.Lateral) > guardCenter)
            {
                float sign = Mathf.Sign(q.Lateral);
                float over = Mathf.Abs(q.Lateral) - guardCenter;
                Position -= q.Right * sign * over;
                GuardrailContact = true;
                float vOut = Velocity.Dot(q.Right) * sign;
                if (vOut > 0f)
                {
                    // 钢板护栏低弹性：移除法向速度并保留少量回弹，避免撞墙后被弹飞。
                    Velocity -= q.Right * sign * vOut * 1.22f;
                    if (ScrapeCooldown <= 0f)
                    {
                        ImpactThisFrame = true;
                        ImpactStrength = Mathf.Abs(vOut);
                        GuardrailHits++;
                        LastImpactLabel = "guardrail";
                        ScrapeCooldown = 0.36f;
                    }
                }
                float loss = Mathf.Clamp(Mathf.Abs(vOut) * 0.020f, 0.035f, 0.34f);
                Velocity *= 1f - loss * Mathf.Clamp(dt * 30f, 0f, 1f);
                q = Route.Project(Position, HintIndex);
                HintIndex = q.Index;
            }
            // 开放路线（无尽）起点不可倒退越过
            if (!Route.Closed && q.S <= 0.02f)
            {
                float back = Velocity.Dot(q.Tangent);
                if (back < 0f) Velocity -= q.Tangent * back;
            }
        }

        if (wasAirborne)
        {
            UpdateAirborne(dt, ref q, input.Steer);
        }
        else
        {
            bool launchedThisFrame = false;
            if (wasOnRamp && wasRampIndex >= 0 && wasRampIndex < _jumpRamps.Count)
            {
                RouteJumpRamp oldRamp = _jumpRamps[wasRampIndex];
                float endS = oldRamp.S + oldRamp.Length;
                bool crossedLip = q.S >= endS - 0.04f && q.S <= endS + 30f;
                bool insideLateral = Mathf.Abs(q.Lateral - oldRamp.Lateral) <= oldRamp.HalfWidth + 0.20f;
                float forward = ForwardSpeed;
                if (crossedLip && insideLateral && forward > 8f)
                {
                    _airborne = true;
                    _onRampState = false;
                    _activeRampIndex = -1;
                    OnRamp = false;
                    float launchVertical = forward * RampLipSlope(oldRamp) + 0.28f;
                    _verticalVelocity = Mathf.Clamp(launchVertical, 0f, MaxLaunchVerticalSpeed);
                    _airTime = 0f;
                    Position = new Vector3(Position.X, q.Point.Y + oldRamp.Height, Position.Z);
                    AirHeight = oldRamp.Height;
                    _airPeakHeight = oldRamp.Height;
                    _jumpLabel = oldRamp.Label ?? "";
                    LastJumpLabel = _jumpLabel;
                    JumpLaunches++;
                    launchedThisFrame = true;
                }
            }
            if (!launchedThisFrame)
            {
                int rampIndex = FindRampIndex(q.S, q.Lateral);
                if (rampIndex >= 0)
                {
                    RouteJumpRamp ramp = _jumpRamps[rampIndex];
                    _onRampState = true;
                    _activeRampIndex = rampIndex;
                    OnRamp = true;
                    float rampH = RampHeightAt(ramp, q.S);
                    Position = new Vector3(Position.X, q.Point.Y + rampH, Position.Z);
                    AirHeight = rampH;
                    _verticalVelocity = RampSlopeAt(ramp, q.S) * Mathf.Max(0f, ForwardSpeed);
                    _jumpLabel = ramp.Label ?? "";
                }
                else
                {
                    _onRampState = false;
                    _activeRampIndex = -1;
                    OnRamp = false;
                    float targetY = q.Point.Y;
                    float groundY = Route.Def.Id == "hongkong" ? targetY : Mathf.Lerp(Position.Y, targetY, 1f - Mathf.Exp(-dt * 18f));
                    Position = new Vector3(Position.X, groundY, Position.Z);
                    if (Mathf.Abs(Position.Y - targetY) > 2.5f) Position.Y = targetY;
                    AirHeight = 0f;
                    _verticalVelocity = 0f;
                }
            }
        }
        q = Route.Project(Position, HintIndex);
        Proj = q;
        HintIndex = q.Index;
        if (!wasAirborne && !_airborne && !_onRampState && ForwardSpeed > 3f)
            EvaluateSpeedPads(q);
        else if (wasAirborne || _airborne)
            _speedPadInsideIndex = -1;

        // 里程、漂移分与燃油
        float dist = Velocity.Length() * dt;
        TotalDistance += dist;
        float slip = Mathf.Abs(SlipAngle);
        if (slip > 0.16f && Velocity.Length() > 8f)
        {
            DriftScore += dt * Velocity.Length() * slip * 11f;
            DriftTime += dt;
        }
        float load = 0.22f + 0.78f * Mathf.Max(ThrottleSmoothed, Mathf.Abs(Steer) * Mathf.Clamp(speedFrac, 0f, 1f) * 0.3f);
        if (throttle < 0.005f && brake > 0.05f) load = 0.2f;
        float burn = Def.BurnBase * load * (1f + 0.12f * Mathf.Clamp(speedFrac, 0f, 1f) * Mathf.Clamp(speedFrac, 0f, 1f) + (offroad ? 0.3f : 0f));
        if (!FuelEmpty)
        {
            float used = Mathf.Min(Fuel, burn * dt);
            Fuel -= used;
            FuelUsed += used;
            if (Fuel <= 0f) { Fuel = 0f; }
        }
        WheelAngle += (vLong / Mathf.Max(0.15f, Def.WheelRadius)) * dt;
    }

    private int FindRampIndex(float s, float lateral)
    {
        for (int i = 0; i < _jumpRamps.Count; i++)
        {
            RouteJumpRamp ramp = _jumpRamps[i];
            if (s < ramp.S || s > ramp.S + ramp.Length) continue;
            if (Mathf.Abs(lateral - ramp.Lateral) > ramp.HalfWidth) continue;
            return i;
        }
        return -1;
    }

    private void EvaluateSpeedPads(in RouteProjection q)
    {
        if (_speedPads.Count == 0) return;
        int found = -1;
        for (int i = 0; i < _speedPads.Count; i++)
        {
            RouteSpeedPad pad = _speedPads[i];
            if (q.S < pad.S - 0.25f || q.S > pad.S + pad.Length + 0.25f) continue;
            if (Mathf.Abs(q.Lateral - pad.Lateral) > pad.HalfWidth + 0.35f) continue;
            found = i;
            break;
        }
        if (found >= 0 && found != _speedPadInsideIndex)
        {
            RouteSpeedPad pad = _speedPads[found];
            _speedPadBoostRemaining = pad.Duration;
            SpeedPadTriggers++;
        }
        _speedPadInsideIndex = found;
    }

    private void UpdateAirborne(float dt, ref RouteProjection q, float steerInput)
    {
        _verticalVelocity -= JumpGravity * dt;
        float groundY = q.Point.Y;
        Position.Y += _verticalVelocity * dt;
        _airTime += dt;

        // 腾空后保留可控的循迹升力：沿路线前方落点修正水平速度，允许轻微空中转向，
        // 避免长滞空在弯道中沿切线飞出护栏，同时让落地姿态自然贴近路面方向。
        float horizontalSpeed = Mathf.Sqrt(Velocity.X * Velocity.X + Velocity.Z * Velocity.Z);
        if (horizontalSpeed > 2f)
        {
            float halfW = Def.CarWidth * 0.5f;
            float safeLateral = Mathf.Max(1.2f, Route.HalfWidthAt(q.S) + RailLateralOffset
                                                   - CourseInset - RailClearance - halfW - 0.85f);
            float heldLateral = Mathf.Clamp(q.Lateral * AirLaneHold + steerInput * 1.8f, -safeLateral, safeLateral);
            float lookahead = Mathf.Clamp(horizontalSpeed * 0.20f, 7f, 24f);
            float lookS = Mathf.Clamp(q.S + lookahead, 0f, Route.Length);
            Vector3 lookPoint = Route.SamplePosition(lookS);
            int lookIdx = Mathf.Clamp(Mathf.RoundToInt(lookS / Route.Ds), 0, Route.Samples.Length - 1);
            lookPoint += Route.Samples[lookIdx].Right * heldLateral;
            Vector3 flatPos = new(Position.X, 0f, Position.Z);
            Vector3 targetVec = new(lookPoint.X - flatPos.X, 0f, lookPoint.Z - flatPos.Z);
            if (targetVec.LengthSquared() > 1e-6f)
            {
                Vector3 currentDir = new Vector3(Velocity.X, 0f, Velocity.Z) / horizontalSpeed;
                Vector3 desiredDir = targetVec.Normalized();
                float blend = 1f - Mathf.Exp(-dt * AirTrajectoryFollow);
                Vector3 guidedDir = currentDir.Lerp(desiredDir, blend);
                if (guidedDir.LengthSquared() > 1e-6f)
                {
                    guidedDir = guidedDir.Normalized();
                    Velocity = new Vector3(guidedDir.X * horizontalSpeed, Velocity.Y, guidedDir.Z * horizontalSpeed);
                    Yaw = Mathf.Atan2(guidedDir.X, guidedDir.Z);
                }
            }
        }

        float height = Position.Y - groundY;
        if (height > _airPeakHeight) _airPeakHeight = height;
        if (Position.Y <= groundY && _verticalVelocity <= 0f)
        {
            float impactSpeed = Mathf.Max(0f, -_verticalVelocity);
            Position.Y = groundY;
            _airborne = false;
            _verticalVelocity = 0f;
            AirHeight = 0f;
            OnRamp = false;
            JumpLandings++;
            LastJumpAirtime = _airTime;
            LastJumpPeakHeight = _airPeakHeight;
            LastJumpLabel = _jumpLabel;
            _jumpBoostRemaining = JumpBoostDuration;
            JumpBoostTriggers++;
            ImpactThisFrame = true;
            ImpactStrength = Mathf.Max(ImpactStrength, 3.0f + impactSpeed * 1.15f);
            if (ScrapeCooldown <= 0f)
            {
                LastImpactLabel = "jump-landing";
                ScrapeCooldown = 0.22f;
            }
            float halfW = Def.CarWidth * 0.5f;
            float halfL = Def.CarLength * 0.5f;
            Vector3 cfwd = new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
            Vector3 cright = new(cfwd.Z, 0f, -cfwd.X);
            float lateralExtent = halfW * Mathf.Abs(cright.Dot(q.Right)) + halfL * Mathf.Abs(cfwd.Dot(q.Right));
            float guardCenter = Route.HalfWidthAt(q.S) + RailLateralOffset - CourseInset - RailClearance - lateralExtent;
            if (Mathf.Abs(q.Lateral) > guardCenter)
                Position -= q.Right * Mathf.Sign(q.Lateral) * (Mathf.Abs(q.Lateral) - guardCenter);
            q = Route.Project(Position, q.Index);
            HintIndex = q.Index;
            float landingLoss = Mathf.Clamp(impactSpeed * 0.012f, 0.02f, 0.16f);
            Velocity *= 1f - landingLoss;
        }
        else
        {
            AirHeight = Mathf.Max(0f, height);
        }
    }

    private void ResolveObstacles(Vector3 previousPosition)
    {
        if (_obstacles.Count == 0) return;
        Vector3 fwd = new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
        Vector3 right = new(fwd.Z, 0f, -fwd.X);
        float carRadius = Mathf.Max(0.55f, Def.CarWidth * 0.5f);
        float halfL = Def.CarLength * 0.5f;
        float endOffset = Mathf.Max(0f, halfL - carRadius);
        float[] offsets = { -endOffset, 0f, endOffset };
        Vector3 move = Position - previousPosition;
        if (move.LengthSquared() < 1e-10f)
        {
            ResolveObstacleOverlap(fwd, right, carRadius, offsets, false);
            return;
        }

        float bestT = 1.01f;
        int bestObstacle = -1;
        Vector3 bestNormal = Vector3.Zero;
        float bestLever = 0f;
        for (int oi = 0; oi < _obstacles.Count; oi++)
        {
            var obs = _obstacles[oi];
            if (obs.Radius <= 0.01f) continue;
            // 只在同一高度层/附近路段检测，避免立交/回环处隔层误碰。
            if (Mathf.Abs(Position.Y - obs.BasePosition.Y) > obs.Height + 2.2f) continue;
            float r = carRadius + obs.Radius;
            Vector3 c = new(obs.BasePosition.X, 0f, obs.BasePosition.Z);
            for (int k = 0; k < offsets.Length; k++)
            {
                Vector3 circleOffset = fwd * offsets[k];
                Vector3 a = Flatten(previousPosition) + circleOffset;
                Vector3 d = move;
                Vector3 f = a - c;
                float qa = d.X * d.X + d.Z * d.Z;
                if (qa < 1e-10f) continue;
                float qb = 2f * (f.X * d.X + f.Z * d.Z);
                float qc = f.X * f.X + f.Z * f.Z - r * r;
                if (qc <= 0f)
                {
                    float t0 = 0f;
                    Vector3 n0 = Flatten(a - c);
                    if (n0.LengthSquared() < 1e-8f) n0 = -fwd;
                    TryObstacleHit(oi, t0, n0.Normalized(), offsets[k], ref bestT, ref bestObstacle, ref bestNormal, ref bestLever);
                    continue;
                }
                float disc = qb * qb - 4f * qa * qc;
                if (disc < 0f) continue;
                float t = (-qb - Mathf.Sqrt(disc)) / (2f * qa);
                if (t < 0f || t > 1f || t >= bestT) continue;
                Vector3 hitPos = Flatten(a + d * t);
                Vector3 n = hitPos - c;
                if (n.LengthSquared() < 1e-8f) n = -fwd;
                TryObstacleHit(oi, t, n.Normalized(), offsets[k], ref bestT, ref bestObstacle, ref bestNormal, ref bestLever);
            }
        }

        if (bestObstacle >= 0)
        {
            var obs = _obstacles[bestObstacle];
            Vector3 contact = previousPosition + move * Mathf.Clamp(bestT, 0f, 1f);
            // 找到该障碍物与车身圆的接触法线，停在接触点而不是穿入立柱。
            Vector3 obstacleCenter = new(obs.BasePosition.X, contact.Y, obs.BasePosition.Z);
            Vector3 pushDir = bestNormal;
            float overlapAfterStop = 0f;
            ResolveObstaclePair(obs, obstacleCenter, fwd, right, carRadius, offsets, contact, pushDir, out overlapAfterStop);
            ApplyObstacleResponse(obs, pushDir, bestLever, carRadius);
            ObstacleContact = true;
            // 处理同时接触的第二个门柱/障碍物，防止被推入另一侧。
            ResolveObstacleOverlap(fwd, right, carRadius, offsets, true);
        }
    }

    private void TryObstacleHit(int index, float t, Vector3 normal, float lever,
        ref float bestT, ref int bestObstacle, ref Vector3 bestNormal, ref float bestLever)
    {
        if (t >= bestT) return;
        bestT = t;
        bestObstacle = index;
        bestNormal = normal;
        bestLever = lever;
    }

    private void ResolveObstacleOverlap(Vector3 fwd, Vector3 right, float carRadius, float[] offsets, bool suppressImpact)
    {
        for (int iter = 0; iter < 2; iter++)
        {
            bool any = false;
            for (int oi = 0; oi < _obstacles.Count; oi++)
            {
                var obs = _obstacles[oi];
                if (obs.Radius <= 0.01f) continue;
                if (Mathf.Abs(Position.Y - obs.BasePosition.Y) > obs.Height + 2.2f) continue;
                float r = carRadius + obs.Radius;
                Vector3 c = new(obs.BasePosition.X, 0f, obs.BasePosition.Z);
                for (int k = 0; k < offsets.Length; k++)
                {
                    Vector3 center = Flatten(Position) + fwd * offsets[k];
                    Vector3 d = center - c;
                    float distSq = d.X * d.X + d.Z * d.Z;
                    if (distSq >= r * r) continue;
                    float dist = Mathf.Sqrt(distSq);
                    Vector3 n = dist > 1e-4f ? d / dist : -fwd;
                    Position += new Vector3(n.X, 0f, n.Z) * (r - dist + 0.002f);
                    if (!suppressImpact) ApplyObstacleResponse(obs, n, offsets[k], carRadius);
                    ObstacleContact = true;
                    any = true;
                }
            }
            if (!any) break;
        }
    }

    private void ResolveObstaclePair(RouteObstacle obs, Vector3 obstacleCenter, Vector3 fwd, Vector3 right,
        float carRadius, float[] offsets, Vector3 fromPosition, Vector3 preferredNormal, out float overlap)
    {
        overlap = 0f;
        float r = carRadius + obs.Radius;
        Vector3 c = Flatten(obstacleCenter);
        Vector3 pos = fromPosition;
        for (int iter = 0; iter < 3; iter++)
        {
            for (int k = 0; k < offsets.Length; k++)
            {
                Vector3 circle = Flatten(pos) + fwd * offsets[k];
                Vector3 d = circle - c;
                float len = d.Length();
                if (len >= r) continue;
                Vector3 n = len > 1e-4f ? d / len : preferredNormal;
                float pen = r - len + 0.003f;
                pos += new Vector3(n.X, 0f, n.Z) * pen;
                overlap = Mathf.Max(overlap, pen);
            }
        }
        Position = new Vector3(pos.X, Position.Y, pos.Z);
    }

    private void ApplyObstacleResponse(RouteObstacle obs, Vector3 normal, float lever, float carRadius)
    {
        float vn = Velocity.Dot(normal);
        if (vn >= 0f)
        {
            // 已被推离障碍物时只清掉残余穿入速度。
            if (vn < 0.25f) Velocity -= normal * Mathf.Min(0f, vn);
            return;
        }
        float approach = -vn;
        // 低弹性金属立柱：法向速度基本清零，正面撞击大幅吸收动能；擦碰保留大部分切向速度。
        Velocity -= normal * vn * 1.06f;
        float speedDrop = Mathf.Clamp(approach / Mathf.Max(500f, Def.Mass * 0.045f), 0.08f, 0.88f);
        Velocity *= 1f - speedDrop;
        float leverSign = Mathf.Abs(lever) > 0.35f ? Mathf.Sign(lever) : 0f;
        Vector3 right = new(Mathf.Cos(Yaw), 0f, -Mathf.Sin(Yaw));
        float side = Mathf.Sign(normal.Dot(right));
        if (leverSign != 0f && Mathf.Abs(side) > 0.05f)
            Yaw = Mathf.Wrap(Yaw + side * leverSign * Mathf.Clamp(approach * 0.0055f, 0.012f, 0.11f), -Mathf.Pi, Mathf.Pi);

        if (ScrapeCooldown <= 0f || approach > 4.5f)
        {
            ImpactThisFrame = true;
            ImpactStrength = Mathf.Max(ImpactStrength, approach);
            ScrapeCooldown = 0.30f;
            ObstacleHits++;
            LastImpactLabel = string.IsNullOrEmpty(obs.Label) ? "obstacle" : obs.Label;
        }
    }

    private static Vector3 Flatten(Vector3 v) => new(v.X, 0f, v.Z);

    private static float NitroSmooth(float x)
    {
        x = Mathf.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    private static float BoostEnvelope(float remaining, float duration)
    {
        if (remaining <= 0f) return 0f;
        float elapsed = Mathf.Max(0f, duration - remaining);
        return NitroSmooth(elapsed / NitroRampIn) * NitroSmooth(remaining / NitroRampOut);
    }

    private void UpdateNitro(float dt, bool wantBoost, float vLong, float absSpeed, bool offroad)
    {
        if (_nitroActiveRemaining > 0f)
        {
            float used = Mathf.Min(dt, _nitroActiveRemaining);
            NitroBoostedTime += used;
            _nitroActiveRemaining -= dt;
            if (_nitroActiveRemaining <= 1e-5f)
            {
                _nitroActiveRemaining = 0f;
                _nitroCooldown = NitroCooldownTotal;
            }
        }
        else if (_nitroCooldown > 0f)
        {
            _nitroCooldown = Mathf.Max(0f, _nitroCooldown - dt);
        }

        // 按住 Shift：就绪瞬间立即点火；点按同样有效。
        if (wantBoost && !AssistNitroActive && _nitroActiveRemaining <= 0f && _nitroCooldown <= 0f && _nitroCharge >= 1f - 1e-4f && !FuelEmpty)
        {
            _nitroCharge = 0f;
            _nitroActiveRemaining = NitroDuration;
            _nitroCooldown = 0f;
            NitroTriggers++;
        }

        // 充能：高速行驶为主（120 km/h ≈ 8 s 充满），漂移显著加速，氮气喷射期间暂停充能。
        if (_nitroActiveRemaining <= 0f)
        {
            float gain = 0f;
            float kmh = absSpeed * 3.6f;
            if (kmh > 30f) gain += 0.125f * Mathf.Clamp(kmh / 120f, 0.5f, 1.25f) * dt;
            float slip = Mathf.Abs(SlipAngle);
            if (kmh > 22f && slip > 0.12f) gain += 0.22f * Mathf.Clamp(slip / 0.30f, 0.6f, 1.8f) * dt;
            if (gain > 0f) _nitroCharge = Mathf.Min(1f, _nitroCharge + gain);
        }

        if (_nitroActiveRemaining > 1e-5f)
        {
            float elapsed = NitroDuration - _nitroActiveRemaining;
            _nitroEnvelope = NitroSmooth(elapsed / NitroRampIn) * NitroSmooth(_nitroActiveRemaining / NitroRampOut);
        }
        else _nitroEnvelope = 0f;
    }

    /// <summary>两车接触时的确定性冲量分离与碰撞计数，由 RaceOpponent / 联机会话按帧调用。</summary>
    public static bool ResolveVehicleCollision(VehiclePhysics a, VehiclePhysics b)
    {
        if (a == null || b == null || a == b) return false;
        float maxHeightDiff = Mathf.Max(a.Def.CarHeight, b.Def.CarHeight) + 0.55f;
        if (Mathf.Abs(a.Position.Y - b.Position.Y) > maxHeightDiff) return false;
        Vector3 delta = Flatten(a.Position - b.Position);
        float maxDist = (a.Def.CarLength + b.Def.CarLength) * 0.5f + 0.25f;
        if (delta.LengthSquared() > maxDist * maxDist) return false;

        float invMassA = 1f / Mathf.Max(500f, a.Def.Mass);
        float invMassB = 1f / Mathf.Max(500f, b.Def.Mass);
        float invMassSum = invMassA + invMassB;
        bool contacted = false;
        bool appliedImpulse = false;
        for (int iter = 0; iter < 2; iter++)
        {
            if (!FindVehicleContact(a, b, out Vector3 normal, out Vector3 contactPoint, out float penetration))
                break;
            contacted = true;
            float correction = penetration + 0.003f;
            a.Position += normal * (correction * invMassA / invMassSum);
            b.Position -= normal * (correction * invMassB / invMassSum);
            a.VehicleContact = true;
            b.VehicleContact = true;
            if (appliedImpulse) continue;
            appliedImpulse = true;

            Vector3 relVel = a.Velocity - b.Velocity;
            float vn = relVel.Dot(normal);
            float approach = Mathf.Max(0f, -vn);
            Vector3 impulse = Vector3.Zero;
            if (vn < 0f)
            {
                float jn = -1.22f * vn / invMassSum;
                Vector3 tangentVec = relVel - normal * vn;
                Vector3 tangentDir = tangentVec.LengthSquared() > 1e-8f ? tangentVec.Normalized() : Vector3.Zero;
                float jt = 0f;
                if (tangentDir != Vector3.Zero)
                {
                    jt = -relVel.Dot(tangentDir) / invMassSum;
                    float maxFriction = jn * 0.32f;
                    jt = Mathf.Clamp(jt, -maxFriction, maxFriction);
                }
                impulse = normal * jn + tangentDir * jt;
                a.Velocity += impulse * invMassA;
                b.Velocity -= impulse * invMassB;
                ApplyVehicleYaw(a, contactPoint - a.Position, impulse);
                ApplyVehicleYaw(b, contactPoint - b.Position, -impulse);
            }
            a.RegisterVehicleImpact(approach);
            b.RegisterVehicleImpact(approach);
        }
        if (!contacted) return false;
        a.Proj = a.Route.Project(a.Position, a.HintIndex);
        a.HintIndex = a.Proj.Index;
        b.Proj = b.Route.Project(b.Position, b.HintIndex);
        b.HintIndex = b.Proj.Index;
        return true;
    }

    private static bool FindVehicleContact(VehiclePhysics a, VehiclePhysics b, out Vector3 normal, out Vector3 contactPoint, out float penetration)
    {
        Vector3 fwdA = new(Mathf.Sin(a.Yaw), 0f, Mathf.Cos(a.Yaw));
        Vector3 fwdB = new(Mathf.Sin(b.Yaw), 0f, Mathf.Cos(b.Yaw));
        float radiusA = Mathf.Max(0.55f, a.Def.CarWidth * 0.5f);
        float radiusB = Mathf.Max(0.55f, b.Def.CarWidth * 0.5f);
        float halfSpanA = Mathf.Max(0f, a.Def.CarLength * 0.5f - radiusA);
        float halfSpanB = Mathf.Max(0f, b.Def.CarLength * 0.5f - radiusB);
        float[] offsetsA = { -halfSpanA, 0f, halfSpanA };
        float[] offsetsB = { -halfSpanB, 0f, halfSpanB };
        normal = Vector3.Zero;
        contactPoint = Vector3.Zero;
        penetration = 0f;
        float combinedRadius = radiusA + radiusB;
        for (int i = 0; i < offsetsA.Length; i++)
        {
            Vector3 centerA = Flatten(a.Position) + fwdA * offsetsA[i];
            for (int j = 0; j < offsetsB.Length; j++)
            {
                Vector3 centerB = Flatten(b.Position) + fwdB * offsetsB[j];
                Vector3 diff = centerA - centerB;
                float sqrDist = diff.LengthSquared();
                if (sqrDist >= combinedRadius * combinedRadius) continue;
                float dist = Mathf.Sqrt(Mathf.Max(0f, sqrDist));
                float depth = combinedRadius - dist;
                if (depth <= penetration) continue;
                penetration = depth;
                normal = dist > 0.0001f ? diff / dist : new Vector3(fwdA.Z, 0f, -fwdA.X);
                contactPoint = centerB + normal * radiusB;
                contactPoint.Y = (a.Position.Y + b.Position.Y) * 0.5f;
            }
        }
        return penetration > 0f;
    }

    private static void ApplyVehicleYaw(VehiclePhysics vehicle, Vector3 lever, Vector3 impulse)
    {
        float inertia = vehicle.Def.Mass * (vehicle.Def.CarLength * vehicle.Def.CarLength + vehicle.Def.CarWidth * vehicle.Def.CarWidth) / 12f;
        float deltaYaw = lever.Cross(impulse).Y / Mathf.Max(1f, inertia) * 0.018f;
        vehicle.Yaw = Mathf.Wrap(vehicle.Yaw + Mathf.Clamp(deltaYaw, -0.16f, 0.16f), -Mathf.Pi, Mathf.Pi);
    }

    private void RegisterVehicleImpact(float approach)
    {
        if (approach < 0.35f || ScrapeCooldown > 0f) return;
        ImpactThisFrame = true;
        ImpactStrength = Mathf.Max(ImpactStrength, approach);
        VehicleHits++;
        LastImpactLabel = "vehicle";
        ScrapeCooldown = 0.28f;
    }

    /// <summary>纯追踪自动驾驶：根据前瞻曲率控速、按前瞻点控向，用于演示、截图与回归。</summary>
    public DriveInput AutoPilot(float speedScale = 0.72f, float aggression = 1f, float laneOffset = 0f,
        bool planBraking = false)
    {
        if (FuelEmpty)
        {
            return new DriveInput { Throttle = 0f, Brake = ForwardSpeed > 0.3f ? 0.35f : 0f, Steer = 0f };
        }
        var p = Proj;
        float speed = Mathf.Max(0f, ForwardSpeed);
        float look = Mathf.Clamp(9f + speed * 0.58f, 10f, 48f);
        float targetS = p.S + look;
        if (!Route.Closed) targetS = Mathf.Min(targetS, Route.Length - 0.5f);
        Vector3 target = Route.SamplePosition(targetS);
        Vector3 tangent = Route.SampleTangent(targetS);
        Vector3 dir = target + new Vector3(tangent.Z, 0f, -tangent.X) * laneOffset - Position;
        dir.Y = 0f;
        float desiredYaw = Mathf.Atan2(dir.X, dir.Z);
        float angErr = Mathf.Wrap(desiredYaw - Yaw, -Mathf.Pi, Mathf.Pi);
        float steerMax = Def.SteerMaxDeg * (Mathf.Pi / 180f);
        float steer = Mathf.Clamp(angErr / (steerMax * 1.15f), -1f, 1f);

        float latGrip = 21f * aggression;
        float topLimit = Def.TopSpeed * TopSpeedScale * (NitroActive ? 1.12f : 1f);
        float desiredSpeed = topLimit * speedScale;
        if (planBraking)
        {
            float horizon = Mathf.Clamp(speed * 3.4f, 50f, 240f);
            float margin = 6f + speed * 0.48f;
            float brakeDecel = Def.BrakeDecel * 0.62f;
            int samples = 30;
            if (Route.Def.IsWorld)
            {
                // 湖岸高速直道接窄弯。按刹停距离延长前瞻，采样间隔控制在 4 米内。
                horizon = Mathf.Max(horizon, margin + speed * speed / (2f * brakeDecel));
                samples = Mathf.Max(samples, Mathf.CeilToInt(horizon / 4f));
                // 在窄弯给跟车、变线和漂移预留横向抓地余量。
                latGrip = Mathf.Min(latGrip * 0.52f, 16f);
            }
            float safeSquared = desiredSpeed * desiredSpeed;
            for (int sample = 0; sample <= samples; sample++)
            {
                float distance = horizon * sample / samples;
                float position = p.S + distance;
                if (!Route.Closed && position >= Route.Length) break;
                int index = Mathf.Clamp(Mathf.RoundToInt(Route.WrapS(position) / Route.Ds), 0, Route.Samples.Length - 1);
                float curvature = Mathf.Max(0.0012f, Mathf.Abs(Route.Samples[index].Curvature));
                float brakeDistance = Mathf.Max(0f, distance - margin);
                float allowed = latGrip * 0.85f / curvature + 2f * brakeDecel * brakeDistance;
                safeSquared = Mathf.Min(safeSquared, allowed);
            }
            desiredSpeed = Mathf.Sqrt(safeSquared);
        }
        else
        {
            float kFar = Route.MaxCurvatureAhead(p.S, Mathf.Clamp(speed * 3.4f, 50f, 240f), 18);
            float kNear = Route.MaxCurvatureAhead(p.S, Mathf.Clamp(speed * 1.25f, 18f, 110f), 14);
            float safeFar = Mathf.Sqrt(latGrip / Mathf.Max(0.0008f, kFar));
            float safeNear = Mathf.Sqrt(latGrip * 0.85f / Mathf.Max(0.0012f, kNear));
            desiredSpeed = Mathf.Min(desiredSpeed, Mathf.Min(safeFar, safeNear));
        }
        if (Offroad) desiredSpeed *= Mathf.Lerp(0.55f, 0.85f, Def.OffroadRetention);
        if (Mathf.Abs(angErr) > 0.55f) desiredSpeed = Mathf.Min(desiredSpeed, 16f);

        float throttle = 0f, brake = 0f;
        if (speed < desiredSpeed - 0.6f) throttle = Mathf.Clamp((desiredSpeed - speed) / 3.5f + 0.35f, 0f, 1f);
        else if (speed > desiredSpeed + 1.2f) brake = Mathf.Clamp((speed - desiredSpeed) / 6f, 0f, 1f);
        else throttle = 0.25f;
        return new DriveInput { Throttle = throttle, Brake = brake, Steer = steer, Handbrake = false };
    }
}
