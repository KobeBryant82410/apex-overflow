using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// Native Godot 4 GPU precipitation layer: three depth-graded rain volumes with
/// procedural velocity-aligned streaks, gusting wind and smooth theme blending.
/// </summary>
public sealed partial class WeatherFx : Node3D
{
    private sealed class RainLayer
    {
        public GpuParticles3D Node = null!;
        public ParticleProcessMaterial Process = null!;
        public ShaderMaterial Material = null!;
        public float DensityScale;
        public float Opacity;
        public float Brightness;
        public float Softness;
        public float Glow;
        public float ForwardOffset;
        public float HeightOffset;
        public Vector3 BoxExtents;
        public float SpeedMin;
        public float SpeedMax;
        public float Lifetime;
        public float SpreadDeg;
        public float WidthMin;
        public float WidthMax;
        public float LengthMin;
        public float LengthMax;
        public float WindFactor;
        public float AppliedAmountRatio = -1f;
        public float AppliedOpacity = -1f;
    }

    private readonly struct RainLook
    {
        public readonly Color Tint;
        public readonly Color VariationA;
        public readonly Color VariationB;
        public readonly Color VariationC;
        public readonly float Brightness;
        public readonly float Opacity;
        public readonly float Glow;
        public readonly float WindSlope;
        public readonly float Softness;
        public readonly float Density;
        public readonly float Speed;

        public RainLook(
            Color tint,
            Color variationA,
            Color variationB,
            Color variationC,
            float brightness,
            float opacity,
            float glow,
            float windSlope,
            float softness,
            float density,
            float speed)
        {
            Tint = tint;
            VariationA = variationA;
            VariationB = variationB;
            VariationC = variationC;
            Brightness = brightness;
            Opacity = opacity;
            Glow = glow;
            WindSlope = windSlope;
            Softness = softness;
            Density = density;
            Speed = speed;
        }
    }

    private const int NearAmount = 620;
    private const int MidAmount = 1080;
    private const int FarAmount = 640;
    private const int TotalMaxParticles = NearAmount + MidAmount + FarAmount;
    private const float LookBlendDuration = 2.2f;

    private const string RainShaderCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

        uniform vec3 tint = vec3(0.48, 0.64, 0.95);
        uniform float brightness = 1.0;
        uniform float opacity = 0.35;
        uniform float softness = 0.25;
        uniform float glow = 0.5;

        void vertex() {
            vec3 center = MODEL_MATRIX[3].xyz;
            vec3 to_camera = INV_VIEW_MATRIX[3].xyz - center;
            float camera_dist = max(length(to_camera), 0.5);

            vec3 axis_y = MODEL_MATRIX[1].xyz;
            float len_y = length(axis_y);
            if (len_y < 0.00001) {
                axis_y = vec3(0.0, -1.0, 0.0);
                len_y = 1.0;
            } else {
                axis_y /= len_y;
            }
            len_y = min(len_y, camera_dist * 0.28);

            float angular_width = max(length(MODEL_MATRIX[0].xyz), 0.0001);
            float world_width = angular_width * camera_dist;
            vec3 side = cross(axis_y, to_camera);
            float side_len = length(side);
            if (side_len < 0.00001) {
                side = vec3(1.0, 0.0, 0.0);
            } else {
                side /= side_len;
            }
            vec3 facing = normalize(cross(side, axis_y));

            mat4 billboard = mat4(
                vec4(side * world_width, 0.0),
                vec4(axis_y * len_y, 0.0),
                vec4(facing * world_width, 0.0),
                vec4(center, 1.0)
            );
            MODELVIEW_MATRIX = VIEW_MATRIX * billboard;
            MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
        }

        void fragment() {
            float x = (UV.x - 0.5) * 2.0;
            float y = UV.y;
            float soft = clamp(softness, 0.0, 1.0);

            float core_width = mix(0.22, 0.34, soft);
            float halo_width = mix(0.42, 0.92, soft);
            float core = exp(-(x * x) / (core_width * core_width * 2.0));
            float halo = exp(-(x * x) / (halo_width * halo_width * 2.0));
            float edge = smoothstep(0.0, 0.18, 1.0 - abs(x));
            float body = mix(core, halo, 0.18 + 0.62 * soft) * edge;

            float head_tip = smoothstep(0.0, 0.05, y);
            float tail = smoothstep(0.0, 0.48, 1.0 - y);
            float along = head_tip * tail;
            float head_boost = mix(1.26, 0.68, smoothstep(0.14, 0.94, y));
            float glint = pow(core, 2.2) * (1.0 - smoothstep(0.02, 0.30, y));

            vec3 tinted = tint * COLOR.rgb;
            vec3 color = tinted * brightness * (head_boost + glint * glow);
            float coverage = clamp(body * along * opacity * COLOR.a, 0.0, 1.0);
            ALBEDO = color * coverage;
            ALPHA = 1.0;
        }
        """;

    private readonly List<RainLayer> _layers = new();
    private readonly Shader _rainShader;
    private readonly Gradient _variationGradient;
    private readonly GradientTexture1D _variationTexture;
    private Camera3D? _cameraOverride;
    private TrackTheme _theme = TrackTheme.City;
    private bool _night = true;
    private RainLook _activeLook;
    private RainLook _targetLook;
    private RainLook _fromLook;
    private bool _lookBlending;
    private float _lookBlendTime;
    private float _targetRain;
    private float _currentRain;
    private float _time;
    private float _phase;
    private float _windTimer;
    private bool _hasProcessedFrame;
    private string _lastLogSignature = "";
    private string _pendingLog = "";

    /// <summary>Currently active weather preset, or null for dry weather.</summary>
    public WeatherPreset? CurrentPreset { get; private set; }

    /// <summary>Maximum GPU particle budget allocated across all rain depths.</summary>
    public int TotalParticles => TotalMaxParticles;

    /// <summary>Instantaneous number of particles scheduled for emission.</summary>
    public int EmittingParticles
    {
        get
        {
            int total = 0;
            foreach (RainLayer layer in _layers)
            {
                if (!layer.Node.Visible || !layer.Node.Emitting) continue;
                total += Mathf.RoundToInt(layer.Node.Amount * layer.Node.AmountRatio);
            }
            return total;
        }
    }

    public WeatherFx()
    {
        Name = "WeatherFx";
        ProcessPriority = 1000;
        SetProcess(true);
        _phase = GD.Randf() * Mathf.Tau;

        _variationGradient = new Gradient
        {
            Offsets = new[] { 0f, 0.5f, 1f },
            Colors = new[] { Colors.White, Colors.White, Colors.White },
            InterpolationMode = Gradient.InterpolationModeEnum.Linear,
            InterpolationColorSpace = Gradient.ColorSpace.LinearSrgb,
        };
        _variationTexture = new GradientTexture1D
        {
            Width = 24,
            UseHdr = true,
            Gradient = _variationGradient,
        };

        _rainShader = new Shader { Code = RainShaderCode };
        BuildLayers();
        _activeLook = LookFor(_theme, _night);
        _targetLook = _activeLook;
        _fromLook = _activeLook;
        ApplyActiveLook();
        UpdateRainVisuals(force: true);
    }

    public override void _Ready()
    {
        if (string.IsNullOrEmpty(_pendingLog)) return;
        GD.Print(_pendingLog);
        _pendingLog = "";
    }

    /// <summary>Assigns a viewport camera for rain-volume anchoring. Null restores automatic lookup.</summary>
    public void UpdateCamera(Camera3D? camera)
    {
        _cameraOverride = camera;
    }

    /// <summary>Applies theme, precipitation preset and lighting mood. Rain density fades smoothly at runtime.</summary>
    public void SetWeather(TrackTheme theme, WeatherPreset? preset, bool night)
    {
        float target = Mathf.Clamp(preset?.Rain ?? 0f, 0f, 1f);
        bool lookChanged = theme != _theme || night != _night;

        _theme = theme;
        _night = night;
        CurrentPreset = preset;
        _targetRain = target;

        if (lookChanged)
        {
            _targetLook = LookFor(theme, night);
            if (!_hasProcessedFrame)
            {
                _activeLook = _targetLook;
                _fromLook = _targetLook;
                _lookBlending = false;
                ApplyActiveLook();
            }
            else
            {
                _fromLook = _activeLook;
                _lookBlendTime = 0f;
                _lookBlending = true;
            }
        }

        if (!_hasProcessedFrame)
        {
            _currentRain = _targetRain;
            UpdateRainVisuals(force: true);
        }

        string presetName = string.IsNullOrWhiteSpace(preset?.Name) ? "Clear" : preset!.Name;
        int rainBucket = target <= 0.001f ? 0 : Mathf.Clamp(Mathf.CeilToInt(target * 4f), 1, 4);
        string signature = $"{theme}|{(night ? "night" : "day")}|{presetName}|{rainBucket}";
        if (signature == _lastLogSignature) return;

        _lastLogSignature = signature;
        string message = $"[WeatherFx] preset={presetName} theme={theme} night={(night ? "on" : "off")} " +
                         $"rain={target:0.00} layers={_layers.Count} maxParticles={TotalMaxParticles} " +
                         $"state={(target > 0.001f ? "gpu-rain" : "idle")}";
        if (IsInsideTree()) GD.Print(message);
        else _pendingLog = message;
    }

    public override void _Process(double delta)
    {
        float dt = Mathf.Clamp((float)delta, 0f, 0.1f);
        _hasProcessedFrame = true;
        _time += dt;

        if (_lookBlending)
        {
            _lookBlendTime += dt;
            float t = Mathf.Clamp(_lookBlendTime / LookBlendDuration, 0f, 1f);
            float smooth = Mathf.SmoothStep(0f, 1f, t);
            _activeLook = LerpLook(_fromLook, _targetLook, smooth);
            if (t >= 1f)
            {
                _activeLook = _targetLook;
                _lookBlending = false;
            }
            ApplyActiveLook();
        }

        if (Mathf.Abs(_currentRain - _targetRain) > 0.0005f)
        {
            float rate = _targetRain > _currentRain ? 2.1f : 1.45f;
            _currentRain = Mathf.Lerp(_currentRain, _targetRain, 1f - Mathf.Exp(-dt * rate));
            if (Mathf.Abs(_currentRain - _targetRain) < 0.0015f) _currentRain = _targetRain;
        }
        else
        {
            _currentRain = _targetRain;
        }

        UpdateCameraAnchor();
        UpdateWind(dt);
        UpdateRainVisuals();
    }

    private void BuildLayers()
    {
        AddLayer("NearRain",
            new RainLayer
            {
                DensityScale = 0.92f,
                Opacity = 0.26f,
                Brightness = 0.94f,
                Softness = 0.38f,
                Glow = 0.58f,
                ForwardOffset = 8.5f,
                HeightOffset = 2.4f,
                BoxExtents = new Vector3(14f, 5.0f, 15f),
                SpeedMin = 17.5f,
                SpeedMax = 24.0f,
                Lifetime = 0.62f,
                SpreadDeg = 2.6f,
                WidthMin = 0.0013f,
                WidthMax = 0.0028f,
                LengthMin = 0.38f,
                LengthMax = 0.86f,
                WindFactor = 1.00f,
            }, NearAmount, 0.48f);

        AddLayer("MidRain",
            new RainLayer
            {
                DensityScale = 1.06f,
                Opacity = 0.19f,
                Brightness = 0.82f,
                Softness = 0.62f,
                Glow = 0.26f,
                ForwardOffset = 14.0f,
                HeightOffset = 3.0f,
                BoxExtents = new Vector3(22f, 5.8f, 24f),
                SpeedMin = 15.5f,
                SpeedMax = 22.0f,
                Lifetime = 0.86f,
                SpreadDeg = 3.1f,
                WidthMin = 0.0018f,
                WidthMax = 0.0040f,
                LengthMin = 0.62f,
                LengthMax = 1.35f,
                WindFactor = 1.08f,
            }, MidAmount, 0.64f);

        AddLayer("FarRainCurtain",
            new RainLayer
            {
                DensityScale = 0.93f,
                Opacity = 0.085f,
                Brightness = 0.68f,
                Softness = 0.95f,
                Glow = 0.05f,
                ForwardOffset = 22.0f,
                HeightOffset = 3.9f,
                BoxExtents = new Vector3(31f, 7.4f, 36f),
                SpeedMin = 13.5f,
                SpeedMax = 19.5f,
                Lifetime = 1.18f,
                SpreadDeg = 2.2f,
                WidthMin = 0.0032f,
                WidthMax = 0.0078f,
                LengthMin = 1.60f,
                LengthMax = 3.35f,
                WindFactor = 1.15f,
            }, FarAmount, 0.84f);
    }

    private void AddLayer(string name, RainLayer layer, int amount, float preprocess)
    {
        layer.Material = new ShaderMaterial
        {
            Shader = _rainShader,
        };
        layer.Material.SetShaderParameter("tint", new Color(0.5f, 0.66f, 0.95f));
        layer.Material.SetShaderParameter("brightness", layer.Brightness);
        layer.Material.SetShaderParameter("opacity", 0f);
        layer.Material.SetShaderParameter("softness", layer.Softness);
        layer.Material.SetShaderParameter("glow", layer.Glow);

        layer.Process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = layer.BoxExtents,
            Direction = new Vector3(0.10f, -1f, 0.02f).Normalized(),
            Spread = Mathf.DegToRad(layer.SpreadDeg),
            InitialVelocityMin = layer.SpeedMin,
            InitialVelocityMax = layer.SpeedMax,
            Gravity = new Vector3(0f, -2.2f, 0f),
            LifetimeRandomness = 0.28f,
            DampingMin = 0.03f,
            DampingMax = 0.12f,
            UseScale3D = true,
            Scale3DMin = new Vector3(layer.WidthMin, layer.LengthMin, 1f),
            Scale3DMax = new Vector3(layer.WidthMax, layer.LengthMax, 1f),
            ParticleFlagAlignY = true,
            Color = Colors.White,
            ColorInitialRamp = _variationTexture,
        };

        var quad = new QuadMesh
        {
            Size = new Vector2(1f, 1f),
            Material = layer.Material,
        };

        layer.Node = new GpuParticles3D
        {
            Name = name,
            Amount = amount,
            AmountRatio = 0f,
            Lifetime = layer.Lifetime,
            Preprocess = preprocess,
            Randomness = 0.36f,
            Explosiveness = 0f,
            FixedFps = 60,
            Interpolate = true,
            LocalCoords = false,
            ProcessMaterial = layer.Process,
            DrawPass1 = quad,
            DrawPasses = 1,
            VisibilityAabb = new Aabb(new Vector3(-100f, -50f, -100f), new Vector3(200f, 110f, 200f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            IgnoreOcclusionCulling = true,
            Emitting = false,
            Visible = false,
        };
        AddChild(layer.Node);
        _layers.Add(layer);
    }

    private void UpdateCameraAnchor()
    {
        Camera3D? camera = _cameraOverride;
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            camera = GetViewport()?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera)) return;

        Vector3 camPos = camera.GlobalPosition;
        Vector3 forward = -camera.GlobalBasis.Z;
        forward.Y = 0f;
        forward = forward.LengthSquared() > 0.0001f ? forward.Normalized() : Vector3.Back;

        foreach (RainLayer layer in _layers)
        {
            layer.Node.GlobalPosition = camPos + forward * layer.ForwardOffset + Vector3.Up * layer.HeightOffset;
        }
    }

    private void UpdateWind(float dt)
    {
        _windTimer -= dt;
        if (_windTimer > 0f) return;
        _windTimer = 0.05f;

        float slope = _activeLook.WindSlope;
        float gust = 0.78f
                     + 0.22f * Mathf.Sin(_time * 0.61f + _phase)
                     + 0.10f * Mathf.Sin(_time * 0.23f + _phase * 1.7f);
        float windX = (0.72f + 0.28f * Mathf.Sin(_time * 0.19f + _phase * 0.8f)) * slope * gust;
        float windZ = (0.36f * Mathf.Sin(_time * 0.27f + _phase * 2.1f) + 0.18f) * slope * gust;

        foreach (RainLayer layer in _layers)
        {
            Vector3 direction = new(windX * layer.WindFactor, -1f, windZ * layer.WindFactor);
            layer.Process.Direction = direction.Normalized();
        }
    }

    private void UpdateRainVisuals(bool force = false)
    {
        float amountBase = Mathf.Clamp(_currentRain * 1.25f, 0f, 1f) * _activeLook.Density;
        float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp(_currentRain / 0.11f, 0f, 1f));
        float body = Mathf.Lerp(0.76f, 1f, Mathf.Clamp(_currentRain * 1.25f, 0f, 1f));
        bool active = _currentRain > 0.0015f;

        foreach (RainLayer layer in _layers)
        {
            float ratio = active ? Mathf.Clamp(amountBase * layer.DensityScale, 0f, 1f) : 0f;
            if (force || Mathf.Abs(ratio - layer.AppliedAmountRatio) > 0.002f)
            {
                layer.Node.AmountRatio = ratio;
                layer.AppliedAmountRatio = ratio;
            }
            if (layer.Node.Emitting != active) layer.Node.Emitting = active;
            if (layer.Node.Visible != active) layer.Node.Visible = active;

            float opacity = layer.Opacity * _activeLook.Opacity * fade * body;
            if (force || Mathf.Abs(opacity - layer.AppliedOpacity) > 0.0015f)
            {
                layer.Material.SetShaderParameter("opacity", opacity);
                layer.AppliedOpacity = opacity;
            }
        }
    }

    private void ApplyActiveLook()
    {
        _variationGradient.Colors = new[]
        {
            _activeLook.VariationA,
            _activeLook.VariationB,
            _activeLook.VariationC,
        };

        foreach (RainLayer layer in _layers)
        {
            layer.Process.InitialVelocityMin = layer.SpeedMin * _activeLook.Speed;
            layer.Process.InitialVelocityMax = layer.SpeedMax * _activeLook.Speed;
            layer.Material.SetShaderParameter("tint", _activeLook.Tint);
            layer.Material.SetShaderParameter("brightness", layer.Brightness * _activeLook.Brightness);
            layer.Material.SetShaderParameter("softness", Mathf.Clamp(layer.Softness * _activeLook.Softness, 0f, 1f));
            layer.Material.SetShaderParameter("glow", layer.Glow * _activeLook.Glow);
        }
    }

    private static RainLook LerpLook(RainLook a, RainLook b, float t)
    {
        return new RainLook(
            a.Tint.Lerp(b.Tint, t),
            a.VariationA.Lerp(b.VariationA, t),
            a.VariationB.Lerp(b.VariationB, t),
            a.VariationC.Lerp(b.VariationC, t),
            Mathf.Lerp(a.Brightness, b.Brightness, t),
            Mathf.Lerp(a.Opacity, b.Opacity, t),
            Mathf.Lerp(a.Glow, b.Glow, t),
            Mathf.Lerp(a.WindSlope, b.WindSlope, t),
            Mathf.Lerp(a.Softness, b.Softness, t),
            Mathf.Lerp(a.Density, b.Density, t),
            Mathf.Lerp(a.Speed, b.Speed, t));
    }

    private static RainLook LookFor(TrackTheme theme, bool night)
    {
        switch (theme)
        {
            case TrackTheme.Redwood:
                return night
                    ? new RainLook(
                        Linear("#a9c4b1"),
                        new Color(0.76f, 0.88f, 0.80f, 1f),
                        new Color(0.96f, 1.00f, 0.97f, 1f),
                        new Color(0.82f, 0.84f, 1.00f, 1f),
                        brightness: 0.82f, opacity: 1.00f, glow: 0.55f,
                        windSlope: 0.17f, softness: 1.28f, density: 1.06f, speed: 0.93f)
                    : new RainLook(
                        Linear("#c3d5c4"),
                        new Color(0.78f, 0.88f, 0.80f, 1f),
                        new Color(0.98f, 1.00f, 0.98f, 1f),
                        new Color(0.86f, 0.88f, 0.98f, 1f),
                        brightness: 0.88f, opacity: 0.95f, glow: 0.35f,
                        windSlope: 0.09f, softness: 1.32f, density: 1.06f, speed: 0.90f);

            case TrackTheme.Alpine:
                return night
                    ? new RainLook(
                        Linear("#d0e2fb"),
                        new Color(0.76f, 0.86f, 1.00f, 1f),
                        new Color(0.98f, 0.99f, 1.03f, 1f),
                        new Color(0.86f, 0.90f, 1.00f, 1f),
                        brightness: 0.96f, opacity: 0.82f, glow: 0.45f,
                        windSlope: 0.07f, softness: 0.92f, density: 0.78f, speed: 0.93f)
                    : new RainLook(
                        Linear("#d8e7f8"),
                        new Color(0.82f, 0.9f, 1.00f, 1f),
                        new Color(0.98f, 1.00f, 1.02f, 1f),
                        new Color(0.90f, 0.93f, 1.00f, 1f),
                        brightness: 0.92f, opacity: 0.78f, glow: 0.22f,
                        windSlope: 0.065f, softness: 0.94f, density: 0.78f, speed: 0.93f);

            case TrackTheme.Dune:
                return night
                    ? new RainLook(
                        Linear("#e7c6a4"),
                        new Color(0.86f, 0.78f, 0.70f, 1f),
                        new Color(1.00f, 0.95f, 0.88f, 1f),
                        new Color(0.90f, 0.82f, 0.86f, 1f),
                        brightness: 0.68f, opacity: 0.66f, glow: 0.22f,
                        windSlope: 0.18f, softness: 1.18f, density: 0.65f, speed: 0.90f)
                    : new RainLook(
                        Linear("#f0d1ac"),
                        new Color(0.88f, 0.80f, 0.72f, 1f),
                        new Color(1.00f, 0.96f, 0.90f, 1f),
                        new Color(0.92f, 0.84f, 0.86f, 1f),
                        brightness: 0.72f, opacity: 0.62f, glow: 0.12f,
                        windSlope: 0.18f, softness: 1.16f, density: 0.65f, speed: 0.90f);

            case TrackTheme.City:
                return night
                    ? new RainLook(
                        Linear("#bdd2ef"),
                        new Color(0.78f, 0.86f, 0.98f, 1f),
                        new Color(1.00f, 0.99f, 0.97f, 1f),
                        new Color(0.86f, 0.84f, 1.00f, 1f),
                        brightness: 0.96f, opacity: 0.92f, glow: 0.56f,
                        windSlope: 0.20f, softness: 1.04f, density: 1.00f, speed: 1.06f)
                    : new RainLook(
                        Linear("#c5d6e6"),
                        new Color(0.82f, 0.90f, 0.98f, 1f),
                        new Color(0.98f, 1.00f, 1.02f, 1f),
                        new Color(0.90f, 0.90f, 0.98f, 1f),
                        brightness: 0.86f, opacity: 0.82f, glow: 0.35f,
                        windSlope: 0.12f, softness: 1.08f, density: 0.92f, speed: 0.95f);

            default:
                return night
                    ? new RainLook(
                        Linear("#c2d8ef"),
                        new Color(0.76f, 0.86f, 1.00f, 1f),
                        new Color(0.98f, 1.00f, 1.03f, 1f),
                        new Color(0.88f, 0.86f, 1.00f, 1f),
                        brightness: 1.10f, opacity: 1.00f, glow: 0.75f,
                        windSlope: 0.13f, softness: 1.08f, density: 0.96f, speed: 1.00f)
                    : new RainLook(
                        Linear("#cfdeec"),
                        new Color(0.82f, 0.90f, 0.98f, 1f),
                        new Color(0.99f, 1.00f, 1.02f, 1f),
                        new Color(0.90f, 0.90f, 0.98f, 1f),
                        brightness: 0.88f, opacity: 0.84f, glow: 0.38f,
                        windSlope: 0.11f, softness: 1.10f, density: 0.94f, speed: 0.96f);
        }
    }

    private static Color Linear(string hex)
    {
        return new Color(hex).SrgbToLinear();
    }
}
