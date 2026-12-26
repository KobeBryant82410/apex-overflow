using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ApexOverflowNative;

public struct AudioParams
{
    public float SpeedKmh;
    public float RpmNorm;
    public float Throttle;
    public float Slip;
    public float OffRoad;
    public bool NitroActive;
    public bool Grounded;
}

/// <summary>
/// 原生实时音频引擎：CC0 实录的逐车 RPM 引擎循环库作为燃烧声主体，
/// 叠加项目自研的逐缸瞬态、涡轮/进气、风噪、胎噪、越野路噪、氮气、碰撞与赛事提示音。
/// 所有混音均使用 44.1kHz 浮点缓冲 + 软限幅器，兼容无声卡的 headless/Dummy 设备。
/// </summary>
public sealed partial class GameAudio : Node
{
    public const int MixSampleRate = 44100;
    private const int GeneratorBufferMsFrames = 8192;
    private static readonly Dictionary<string, EngineLoopBank?> EngineBankCache = new();
    private static readonly object EngineBankLock = new();

    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = Mathf.Clamp(value, 0f, 1f);
    }

    public bool IsMuted => _muted;

    public string StatusSummary
    {
        get
        {
            string playback = _playback != null && _player != null && _player.Playing ? "on" : "off";
            string core = _core != null ? _core.Diagnostic : "core=uninitialized";
            return $"[GameAudio] vehicle={_core?.VehicleId ?? "none"} race={_raceActive} lobby={_lobbyActive} " +
                   $"muted={_muted} playback={playback} sr={MixSampleRate} {core}";
        }
    }

    private float _masterVolume = 0.68f;
    private bool _muted;
    private bool _raceActive;
    private bool _lobbyActive;
    private float _tailPump;
    private ulong _lastUpdateTicks;
    private AudioParams _lastParams = new() { Grounded = true, RpmNorm = 0.12f };
    private SynthCore? _core;

    private AudioStreamPlayer? _player;
    private AudioStreamGeneratorPlayback? _playback;
    private AudioStreamGenerator? _generator;
    private bool _loggedPlayback;
    private bool _loggedNoPlayback;
    private bool _audioPrimed;
    private int _generatorCapacityFrames = 4096;
    private ulong _lastVehicleLogTicks;

    private float[] _mixL = new float[GeneratorBufferMsFrames];
    private float[] _mixR = new float[GeneratorBufferMsFrames];

    public override void _Ready()
    {
        _core = new SynthCore(SynthCore.ProfileFor("apex-gt"), MixSampleRate);
        _core.SetBank(LoadEngineBank("apex-gt"));
        SetProcess(true);
        EnsurePlayback();
        string bankInfo = _core.BankDiagnostic;
        GD.Print($"[GameAudio] initialized sampleRate={MixSampleRate} vehicles=apex-gt,redwood-r5,c7-grand-sport,neon-rs,camaro-ls,mclaren-p1 " +
                 $"master={_masterVolume:0.00} playback={(_playback != null ? "on" : "dummy/deferred")} bank={bankInfo}");
    }

    public override void _ExitTree()
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player))
            {
                _player.Stop();
                _player.QueueFree();
            }
        }
        catch
        {
            // 退出阶段音频服务可能已关闭；忽略即可。
        }
        _player = null;
        _playback = null;
        _generator = null;
    }

    public void SetVehicle(string vehicleId)
    {
        _core ??= new SynthCore(SynthCore.ProfileFor(vehicleId), MixSampleRate);
        _core.SetProfile(SynthCore.ProfileFor(vehicleId));
        _core.SetBank(LoadEngineBank(vehicleId));
        ulong now = Time.GetTicksMsec();
        if (_lastVehicleLogTicks == 0 || now - _lastVehicleLogTicks > 1200)
        {
            _lastVehicleLogTicks = now;
            GD.Print($"[GameAudio] vehicle={_core.VehicleId} profile={_core.ProfileLabel} bank={_core.BankDiagnostic}");
        }
    }

    public void SetRaceActive(bool active)
    {
        _raceActive = active;
        if (active)
        {
            _lobbyActive = false;
            _tailPump = 0f;
            EnsurePlayback();
        }
        else
        {
            _tailPump = 0.35f;
        }
    }

    public void SetLobbyActive(bool active)
    {
        _lobbyActive = active;
        if (active)
        {
            _raceActive = false;
            _tailPump = 0f;
            EnsurePlayback();
        }
        else
        {
            _tailPump = 0.3f;
        }
    }

    public void UpdateAudio(float dt, float speedKmh, float rpmNorm, float throttle, float slip,
        float offRoad, bool nitroActive, bool grounded)
    {
        float safeDt = Mathf.Clamp(dt, 0.001f, 0.1f);
        _lastParams = new AudioParams
        {
            SpeedKmh = Mathf.Max(0f, sanitize(speedKmh)),
            RpmNorm = Mathf.Clamp(sanitize(rpmNorm), 0f, 1.25f),
            Throttle = Mathf.Clamp(sanitize(throttle), 0f, 1f),
            Slip = Mathf.Clamp(sanitize(slip), 0f, 1.6f),
            OffRoad = Mathf.Clamp(sanitize(offRoad), 0f, 1f),
            NitroActive = nitroActive,
            Grounded = grounded,
        };
        _lastUpdateTicks = Time.GetTicksMsec();
        Pump(safeDt, _lastParams);
    }

    public void PlayCheckpoint() => _core?.EnqueueEvent(SynthEventKind.Checkpoint, 0.72f, 0.9f);
    public void PlayNitroIgnite() => _core?.EnqueueEvent(SynthEventKind.NitroIgnite, 0.82f, 0.95f);

    public void PlayImpact(float strength)
    {
        float s = Mathf.Clamp(sanitize(strength) / 18f, 0.16f, 1.0f);
        _core?.EnqueueEvent(SynthEventKind.Impact, 0.42f, s);
    }

    public void PlayUiClick() => _core?.EnqueueEvent(SynthEventKind.UiClick, 0.07f, 0.65f);
    public void PlayUiConfirm() => _core?.EnqueueEvent(SynthEventKind.UiConfirm, 0.28f, 0.8f);

    public bool ToggleMute()
    {
        _muted = !_muted;
        GD.Print($"[GameAudio] muted={_muted}");
        return _muted;
    }

    public override void _Process(double delta)
    {
        float dt = Mathf.Clamp((float)delta, 0.001f, 0.1f);
        bool autoPump = false;
        if (_raceActive || _lobbyActive)
        {
            ulong now = Time.GetTicksMsec();
            if (_lastUpdateTicks == 0 || now - _lastUpdateTicks >= 65) autoPump = true;
        }
        else if (_tailPump > 0f)
        {
            _tailPump = Mathf.Max(0f, _tailPump - dt);
            autoPump = true;
        }
        if (autoPump) Pump(dt, _lastParams);
    }

    private void EnsurePlayback()
    {
        try
        {
            if (_player == null || !GodotObject.IsInstanceValid(_player))
            {
                _generator = new AudioStreamGenerator
                {
                    MixRate = MixSampleRate,
                    BufferLength = 0.08f,
                };
                _audioPrimed = false;
                _generatorCapacityFrames = Math.Max(2048, (int)MathF.Round(MixSampleRate * 0.08f));
                _player = new AudioStreamPlayer
                {
                    Name = "ProceduralAudioPlayer",
                    Stream = _generator,
                    VolumeDb = 0f,
                    Autoplay = false,
                };
                AddChild(_player);
            }
            if (!_player.Playing)
            {
                _player.Play();
                _playback = _player.GetStreamPlayback() as AudioStreamGeneratorPlayback;
            }
            if (_playback != null && !_loggedPlayback)
            {
                _loggedPlayback = true;
                GD.Print($"[GameAudio] playback=ready bufferFrames={_playback.GetFramesAvailable()} rate={_generator?.MixRate}");
            }
            else if (_playback == null && !_loggedNoPlayback)
            {
                _loggedNoPlayback = true;
                GD.Print("[GameAudio] playback=deferred (headless/audio device unavailable), synth core remains active");
            }
        }
        catch (Exception ex)
        {
            if (!_loggedNoPlayback)
            {
                _loggedNoPlayback = true;
                GD.Print($"[GameAudio] playback=unavailable ({ex.GetType().Name}); running null-safe without device");
            }
            _playback = null;
        }
    }

    private void Pump(float dt, AudioParams p)
    {
        _core ??= new SynthCore(SynthCore.ProfileFor("apex-gt"), MixSampleRate);
        EnsurePlayback();
        if (_playback == null) return;
        int avail;
        try
        {
            avail = _playback.GetFramesAvailable();
        }
        catch
        {
            _playback = null;
            return;
        }
        if (avail <= 0) return;

        if (!_audioPrimed) _generatorCapacityFrames = Math.Max(1024, avail);
        int wanted = Mathf.Max(128, (int)MathF.Round(MixSampleRate * Mathf.Clamp(dt, 0.001f, 0.1f)));
        int targetQueued = Mathf.Max(512, (int)MathF.Round(MixSampleRate * 0.046f));
        int queued = Mathf.Max(0, _generatorCapacityFrames - avail);
        int frames = wanted;
        if (!_audioPrimed)
        {
            frames = Mathf.Max(frames, targetQueued);
            _audioPrimed = true;
        }
        else if (queued < targetQueued / 3)
        {
            frames = Mathf.Max(frames, targetQueued - queued);
        }
        frames = Mathf.Min(avail, frames);
        if (frames <= 0) return;
        if (_mixL.Length < frames)
        {
            _mixL = new float[frames];
            _mixR = new float[frames];
        }

        _core.MasterTarget = _muted ? 0f : _masterVolume;
        _core.RenderBlock(p, _mixL, _mixR, 0, frames, _raceActive, _lobbyActive, dt);

        var buffer = new Vector2[frames];
        for (int i = 0; i < frames; i++)
        {
            float l = _mixL[i];
            float r = _mixR[i];
            if (!float.IsFinite(l)) l = 0f;
            if (!float.IsFinite(r)) r = 0f;
            buffer[i] = new Vector2(Mathf.Clamp(l, -0.985f, 0.985f), Mathf.Clamp(r, -0.985f, 0.985f));
        }
        try
        {
            _playback.PushBuffer(buffer);
        }
        catch
        {
            // 设备在运行中切换/拔出时不能打断游戏。
            _playback = null;
        }
    }

    private static EngineLoopBank? LoadEngineBank(string vehicleId)
    {
        string id = (vehicleId ?? "").Trim().ToLowerInvariant();
        if (id.Length == 0) id = "apex-gt";
        lock (EngineBankLock)
        {
            if (EngineBankCache.TryGetValue(id, out EngineLoopBank? cached)) return cached;
            EngineLoopBank? loaded = null;
            try
            {
                string? overrideDir = System.Environment.GetEnvironmentVariable("APEX_AUDIO_ENGINE_DIR");
                if (!string.IsNullOrWhiteSpace(overrideDir))
                {
                    loaded = EngineLoopBank.FromFile(id, Path.Combine(overrideDir, $"{id}.gab.gz"));
                }
                else
                {
                    string resPath = $"res://assets/audio/engines/{id}.gab.gz";
                    if (RuntimeAssets.Exists(resPath))
                    {
                        byte[] compressed = RuntimeAssets.GetBytes(resPath);
                        loaded = EngineLoopBank.FromCompressedBytes(id, compressed);
                    }
                }
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[GameAudio] engine bank {id} unavailable: {ex.Message}");
            }
            EngineBankCache[id] = loaded;
            return loaded;
        }
    }

    private static float sanitize(float v) => float.IsFinite(v) ? v : 0f;

    /// <summary>离线声学探针：不依赖音频设备渲染四台车与全部提示音，检查有限值/峰值/削波与差异性。</summary>
    public static string RunOfflineProbe()
    {
        string[] ids = { "apex-gt", "redwood-r5", "c7-grand-sport", "neon-rs", "camaro-ls", "mclaren-p1" };
        var fingerprints = new float[ids.Length][];
        var sb = new StringBuilder();
        sb.Append("[GameAudioProbe] ");
        bool ok = true;
        int nanCount = 0;
        int hardClips = 0;
        float worstPeak = 0f;
        float maxRmsFreq = 0f;
        float maxHfProxy = 0f;
        const float maxAllowedHfProxy = 0.22f;

        for (int vi = 0; vi < ids.Length; vi++)
        {
            var core = new SynthCore(SynthCore.ProfileFor(ids[vi]), MixSampleRate);
            core.SetBank(LoadEngineBank(ids[vi]));
            const int seconds = 2;
            int totalSamples = MixSampleRate * seconds;
            var mono = new float[totalSamples];
            var stereoL = new float[totalSamples];
            var stereoR = new float[totalSamples];
            var l = new float[1024];
            var r = new float[1024];
            double sumSq = 0;
            float peak = 0f;
            int rendered = 0;
            while (rendered < totalSamples)
            {
                int block = Mathf.Min(1024, totalSamples - rendered);
                float t = rendered / (float)MixSampleRate;
                float u = Mathf.Clamp(t / seconds, 0f, 1f);
                var p = new AudioParams
                {
                    SpeedKmh = Mathf.Lerp(8f, 205f, u),
                    RpmNorm = Mathf.Clamp(0.14f + 0.78f * u + 0.06f * Mathf.Sin(t * 7.5f), 0.08f, 1.05f),
                    Throttle = t < 1.55f ? 0.95f : 0.12f,
                    Slip = t > 1.1f && t < 1.55f ? 0.55f : 0.06f,
                    OffRoad = t > 1.62f ? 0.72f : 0.03f,
                    NitroActive = t > 1.18f && t < 1.5f,
                    Grounded = true,
                };
                core.MasterTarget = 0.72f;
                core.RenderBlock(p, l, r, 0, block, true, false, block / (float)MixSampleRate);
                for (int i = 0; i < block; i++)
                {
                    float fl = l[i];
                    float fr = r[i];
                    if (!float.IsFinite(fl) || !float.IsFinite(fr)) nanCount++;
                    if (MathF.Abs(fl) > 1.0001f || MathF.Abs(fr) > 1.0001f) hardClips++;
                    peak = MathF.Max(peak, MathF.Max(MathF.Abs(fl), MathF.Abs(fr)));
                    float m = (fl + fr) * 0.5f;
                    mono[rendered + i] = m;
                    stereoL[rendered + i] = fl;
                    stereoR[rendered + i] = fr;
                    sumSq += m * m;
                }
                rendered += block;
            }
            float rms = MathF.Sqrt((float)(sumSq / totalSamples));
            double diffSq = 0.0;
            int zeroCross = 0;
            for (int i = 1; i < totalSamples; i++)
            {
                float d = mono[i] - mono[i - 1];
                diffSq += d * d;
                if ((mono[i] >= 0f) != (mono[i - 1] >= 0f)) zeroCross++;
            }
            float hfProxy = (float)(diffSq / Math.Max(1e-12, sumSq));
            float rmsFreq = MathF.Sqrt(MathF.Max(0f, hfProxy)) * MixSampleRate / (2f * MathF.PI);
            float zcrHz = zeroCross / (float)totalSamples * MixSampleRate * 0.5f;
            maxRmsFreq = MathF.Max(maxRmsFreq, rmsFreq);
            maxHfProxy = MathF.Max(maxHfProxy, hfProxy);
            worstPeak = MathF.Max(worstPeak, peak);
            fingerprints[vi] = mono;
            DumpProbeWav(ids[vi], stereoL, stereoR);
            bool vehicleOk = rms > 0.03f && rms < 0.18f && peak > 0.16f && peak <= 0.93f
                             && float.IsFinite(rmsFreq) && float.IsFinite(zcrHz)
                             && hfProxy > 0.015f && hfProxy < maxAllowedHfProxy
                             && nanCount == 0 && hardClips == 0;
            if (!vehicleOk) ok = false;
            sb.Append(ids[vi]).Append("(rms=").Append(rms.ToString("0.000", CultureInfo.InvariantCulture))
              .Append(",peak=").Append(peak.ToString("0.000", CultureInfo.InvariantCulture))
              .Append(",freq=").Append(rmsFreq.ToString("0", CultureInfo.InvariantCulture))
              .Append("Hz,hf=").Append(hfProxy.ToString("0.00", CultureInfo.InvariantCulture)).Append(") ");
        }

        // 六车两两相关系数必须显著低于 1，确认不是同一套音色换名字。
        float maxCorr = 0f;
        for (int a = 0; a < ids.Length; a++)
        for (int b = a + 1; b < ids.Length; b++)
        {
            float corr = MathF.Abs(Correlation(fingerprints[a], fingerprints[b]));
            maxCorr = MathF.Max(maxCorr, corr);
        }
        bool distinct = maxCorr < 0.965f;
        if (!distinct || maxHfProxy >= maxAllowedHfProxy) ok = false;

        // 事件混音探针：检查点/氮气/碰撞/UI 全部叠加后仍被软限幅器控制。
        var evCore = new SynthCore(SynthCore.ProfileFor("neon-rs"), MixSampleRate);
        evCore.EnqueueEvent(SynthEventKind.Checkpoint, 0.72f, 0.85f);
        evCore.EnqueueEvent(SynthEventKind.NitroIgnite, 0.82f, 0.95f);
        evCore.EnqueueEvent(SynthEventKind.Impact, 0.42f, 1.0f);
        evCore.EnqueueEvent(SynthEventKind.UiClick, 0.07f, 0.8f);
        evCore.EnqueueEvent(SynthEventKind.UiConfirm, 0.28f, 0.8f);
        var el = new float[1024];
        var er = new float[1024];
        double eventSq = 0;
        int eventSamples = 0;
        float eventPeak = 0f;
        for (int b = 0; b < 44; b++)
        {
            evCore.MasterTarget = 0.72f;
            var quiet = new AudioParams { Grounded = true, RpmNorm = 0.12f };
            evCore.RenderBlock(quiet, el, er, 0, 1024, false, false, 1024f / MixSampleRate);
            for (int i = 0; i < 1024; i++)
            {
                if (!float.IsFinite(el[i]) || !float.IsFinite(er[i])) nanCount++;
                if (MathF.Abs(el[i]) > 1.0001f || MathF.Abs(er[i]) > 1.0001f) hardClips++;
                eventPeak = MathF.Max(eventPeak, MathF.Max(MathF.Abs(el[i]), MathF.Abs(er[i])));
                float m = (el[i] + er[i]) * 0.5f;
                eventSq += m * m;
                eventSamples++;
            }
        }
        float eventRms = MathF.Sqrt((float)(eventSq / Math.Max(1, eventSamples)));
        bool eventsOk = eventRms > 0.002f && eventPeak > 0.03f && eventPeak <= 0.986f;
        if (!eventsOk) ok = false;

        ok = ok && nanCount == 0 && hardClips == 0;
        sb.Append("events(rms=").Append(eventRms.ToString("0.000", CultureInfo.InvariantCulture))
          .Append(",peak=").Append(eventPeak.ToString("0.000", CultureInfo.InvariantCulture)).Append(") ")
          .Append("maxPairCorr=").Append(maxCorr.ToString("0.000", CultureInfo.InvariantCulture)).Append(' ')
          .Append("maxRmsFreq=").Append(maxRmsFreq.ToString("0", CultureInfo.InvariantCulture)).Append("Hz ")
          .Append("maxHf=").Append(maxHfProxy.ToString("0.000", CultureInfo.InvariantCulture)).Append(' ')
          .Append("finite=").Append(nanCount == 0 ? "yes" : "no").Append(' ')
          .Append("hardClip=").Append(hardClips).Append(' ')
          .Append("worstPeak=").Append(worstPeak.ToString("0.000", CultureInfo.InvariantCulture)).Append(' ')
          .Append(ok ? "PASS" : "FAIL");
        return sb.ToString();
    }

    private static void DumpProbeWav(string id, float[] left, float[] right)
    {
        string? dir = System.Environment.GetEnvironmentVariable("APEX_AUDIO_DUMP_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"{id}-runtime.wav");
            int frames = Math.Min(left.Length, right.Length);
            using var fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write);
            using var bw = new BinaryWriter(fs);
            int dataBytes = frames * 4;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)2);
            bw.Write(MixSampleRate);
            bw.Write(MixSampleRate * 4);
            bw.Write((short)4);
            bw.Write((short)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (int i = 0; i < frames; i++)
            {
                bw.Write((short)Mathf.RoundToInt(Mathf.Clamp(left[i], -1f, 1f) * 32767f));
                bw.Write((short)Mathf.RoundToInt(Mathf.Clamp(right[i], -1f, 1f) * 32767f));
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[GameAudio] probe wav dump failed: {ex.Message}");
        }
    }

    private static float Correlation(float[] a, float[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        double dot = 0, aa = 0, bb = 0;
        for (int i = 0; i < n; i += 3)
        {
            float x = a[i];
            float y = b[i];
            dot += x * y;
            aa += x * x;
            bb += y * y;
        }
        double denom = Math.Sqrt(aa * bb);
        return denom > 1e-12 ? (float)(dot / denom) : 0f;
    }
}

internal enum SynthEventKind
{
    None = 0,
    Checkpoint = 1,
    NitroIgnite = 2,
    Impact = 3,
    UiClick = 4,
    UiConfirm = 5,
}

internal sealed class SynthVehicleProfile
{
    public string VehicleId = "apex-gt";
    public string Label = "V8";
    public int Steps = 8;
    public float[] StepDurations = Array.Empty<float>();
    public float[] StepStrengths = Array.Empty<float>();
    public float RedlineRpm = 8200f;
    public float IdleRpm = 1000f;
    public float BassWeight = 0.8f;
    public float Brightness = 0.8f;
    public float Rasp = 0.3f;
    public float TurboAmount = 0f;
    public float TurboMinHz = 1800f;
    public float TurboMaxHz = 5000f;
    public float Subharmonic = 0.2f;
    public float Warble = 0.08f;
    public float EngineDrive = 1.25f;
    public float EngineGain = 0.58f;
    public float[] Harmonics = { 1f, 0.7f, 0.5f, 0.33f, 0.22f, 0.14f };
    public float NoiseColor = 0.5f;
    public float ExhaustResHz = 110f;
    public float ExhaustQ = 1.45f;
    public float HeaderBrightness = 0.55f;
    public float IntakeGain = 0.35f;
    public float PulseDecay = 1.0f;
}

internal sealed class LegacySynthCore
{
    private struct EventSlot
    {
        public SynthEventKind Kind;
        public float Time;
        public float Duration;
        public float Strength;
        public float Pan;
    }

    public int SampleRate { get; }
    public SynthVehicleProfile Profile { get; private set; }
    public string VehicleId => Profile.VehicleId;
    public string ProfileLabel => Profile.Label;
    public float MasterTarget { get; set; } = 0.68f;
    public float SmoothedRms { get; private set; }
    public float SmoothedPeak { get; private set; }
    public string Diagnostic => $"rms={SmoothedRms:0.0000} peak={SmoothedPeak:0.000} engineGain={_engineGain:0.00} turbo={_turbo:0.00}";

    private readonly float _invRate;
    private readonly EventSlot[] _events = new EventSlot[20];
    private int _activeEvents;
    private uint _rng = 0x9E3779B9u;

    // 平滑后的控制参数
    private float _rpmNorm = 0.14f;
    private float _throttle;
    private float _slip;
    private float _offroad;
    private float _nitro;
    private float _speedFrac;
    private float _grounded = 1f;
    private float _prevThrottle;
    private float _raceMix;
    private float _lobbyMix;
    private float _masterGain = 0.68f;

    // 引擎相位
    private double _patternPos;
    private int _patternIndex;
    private double _harmonicPhase;
    private double _crankPhase;
    private double _turboPhase;
    private double _timeSeconds;
    private double _lobbyPhase;
    private double _blowoffTime;
    private float _engineGain;
    private float _turbo;
    private float _blowoffStrength;
    private float _engineLp;
    private float _engineLpPrev;
    private float _dcPrevIn;
    private float _dcPrevOut;
    private float _windSlowL;
    private float _windSlowR;
    private float _windFastL;
    private float _windFastR;
    private float _tireLpL;
    private float _tireLpR;
    private float _rumbleLp;
    private float _rumblePhase;
    private float _popTimer;
    private float _popPhase;
    private float _popAmp;
    private float _smoothedPeakHold;

    public LegacySynthCore(SynthVehicleProfile profile, int sampleRate)
    {
        SampleRate = Mathf.Clamp(sampleRate, 16000, 96000);
        _invRate = 1f / SampleRate;
        Profile = profile;
    }

    public void SetProfile(SynthVehicleProfile profile)
    {
        Profile = profile;
        _patternIndex = 0;
        _patternPos = 0.0;
        _turbo *= 0.55f;
        _blowoffTime = 0f;
    }

    public void EnqueueEvent(SynthEventKind kind, float duration, float strength)
    {
        int slot = -1;
        for (int i = 0; i < _events.Length; i++)
        {
            if (_events[i].Time < 0f || _events[i].Kind == SynthEventKind.None) { slot = i; break; }
        }
        if (slot < 0)
        {
            slot = 0;
            float oldest = -1f;
            for (int i = 0; i < _events.Length; i++)
                if (_events[i].Time > oldest) { oldest = _events[i].Time; slot = i; }
        }
        _events[slot] = new EventSlot
        {
            Kind = kind,
            Time = 0f,
            Duration = Mathf.Max(0.02f, duration),
            Strength = Mathf.Clamp(float.IsFinite(strength) ? strength : 0.5f, 0.05f, 1.2f),
            Pan = 0f,
        };
        _activeEvents = Mathf.Min(_events.Length, _activeEvents + 1);
    }

    public void RenderBlock(in AudioParams p, float[] outL, float[] outR, int offset, int frames,
        bool raceActive, bool lobbyActive, float externalDt)
    {
        if (frames <= 0) return;
        float dt = Mathf.Clamp(externalDt > 0f ? externalDt : frames * _invRate, 0.0005f, 0.25f);
        float smoothSlow = 1f - MathF.Exp(-dt * 8.5f);
        float smoothFast = 1f - MathF.Exp(-dt * 16f);
        float speed = float.IsFinite(p.SpeedKmh) ? Mathf.Max(0f, p.SpeedKmh) : 0f;
        float targetSpeedFrac = Mathf.Clamp(speed / 245f, 0f, 1.25f);
        float targetRpm = float.IsFinite(p.RpmNorm) ? Mathf.Clamp(p.RpmNorm, 0f, 1.25f) : 0.14f;
        float targetThrottle = float.IsFinite(p.Throttle) ? Mathf.Clamp(p.Throttle, 0f, 1f) : 0f;
        float targetSlip = float.IsFinite(p.Slip) ? Mathf.Clamp(p.Slip, 0f, 1.6f) : 0f;
        float targetOffroad = float.IsFinite(p.OffRoad) ? Mathf.Clamp(p.OffRoad, 0f, 1f) : 0f;
        float targetNitro = p.NitroActive ? 1f : 0f;
        float targetGrounded = p.Grounded ? 1f : 0f;

        if (_prevThrottle > 0.42f && targetThrottle < _prevThrottle - 0.26f && _turbo > 0.34f && Profile.TurboAmount > 0.01f)
        {
            _blowoffTime = 0.30;
            _blowoffStrength = Mathf.Clamp(_turbo, 0.35f, 1f);
        }
        _prevThrottle = targetThrottle;

        _speedFrac = Mathf.Lerp(_speedFrac, targetSpeedFrac, smoothSlow);
        _rpmNorm = Mathf.Lerp(_rpmNorm, targetRpm, smoothFast);
        _throttle = Mathf.Lerp(_throttle, targetThrottle, smoothFast);
        _slip = Mathf.Lerp(_slip, targetSlip, smoothFast);
        _offroad = Mathf.Lerp(_offroad, targetOffroad, smoothSlow);
        _nitro = Mathf.Lerp(_nitro, targetNitro, 1f - MathF.Exp(-dt * (p.NitroActive ? 14f : 4f)));
        _grounded = Mathf.Lerp(_grounded, targetGrounded, 1f - MathF.Exp(-dt * 10f));

        float targetRace = raceActive ? 1f : 0f;
        float targetLobby = lobbyActive ? 1f : 0f;
        _raceMix = Mathf.MoveToward(_raceMix, targetRace, dt * 6.5f);
        _lobbyMix = Mathf.MoveToward(_lobbyMix, targetLobby, dt * 3.4f);
        _masterGain = Mathf.Lerp(_masterGain, Mathf.Clamp(MasterTarget, 0f, 1f), 1f - MathF.Exp(-dt * 18f));

        float turboTarget = Profile.TurboAmount * Mathf.Clamp((_rpmNorm - 0.16f) / 0.58f, 0f, 1f) *
                            (0.28f + 0.72f * _throttle) + _nitro * 0.24f * Profile.TurboAmount;
        float turboRate = turboTarget > _turbo ? 2.15f : 3.6f;
        _turbo += (turboTarget - _turbo) * (1f - MathF.Exp(-dt * turboRate));
        _turbo = Mathf.Clamp(_turbo, 0f, 1.15f);

        float idleNorm = Profile.IdleRpm / Mathf.Max(1f, Profile.RedlineRpm);
        float rpm = Profile.RedlineRpm * Mathf.Max(idleNorm, Mathf.Clamp(_rpmNorm, 0f, 1.08f));
        float patternInc = (rpm / 120f) * _invRate; // 一个完整 720° 循环
        float harmonicInc = patternInc * Profile.Steps;
        float crankInc = (rpm / 60f) * _invRate;

        float turboFreq = Mathf.Lerp(Profile.TurboMinHz, Profile.TurboMaxHz,
            Mathf.Clamp(_rpmNorm + _turbo * 0.22f + _nitro * 0.12f, 0f, 1.15f)) * (1f + 0.045f * _nitro);
        float turboInc = turboFreq * _invRate;

        float slipAmt = _grounded * Mathf.Clamp(_slip, 0f, 1.5f);
        float offroadAmt = _grounded * _offroad * Mathf.Clamp(_speedFrac * 1.45f, 0f, 1f);
        float speedFrac = _speedFrac;
        float engineTargetGain = _grounded * (0.32f + 0.42f * _throttle + 0.16f * Mathf.Clamp(_rpmNorm, 0f, 1f));
        if (!p.Grounded) engineTargetGain *= 1.08f;
        _engineGain = Mathf.Lerp(_engineGain, engineTargetGain, smoothSlow);

        // 每个块计算一次滤波器系数，逐样本只做乘加。
        float cutEngine = 520f + 3100f * _throttle + 4400f * Mathf.Clamp(_rpmNorm, 0f, 1f);
        float aEngine = MathF.Exp(-2f * MathF.PI * cutEngine * _invRate);
        float windCut = 380f + 720f * Mathf.Clamp(speedFrac, 0f, 1f);
        float aWind = MathF.Exp(-2f * MathF.PI * windCut * _invRate);
        float windSlowCut = 150f;
        float aWindSlow = MathF.Exp(-2f * MathF.PI * windSlowCut * _invRate);
        float tireCut = 920f + 520f * Mathf.Clamp(slipAmt, 0f, 1f);
        float aTire = MathF.Exp(-2f * MathF.PI * tireCut * _invRate);
        float aRumble = MathF.Exp(-2f * MathF.PI * 210f * _invRate);

        float patternWarp = 1f + Profile.Warble * 0.05f * MathF.Sin((float)(_timeSeconds * 3.1));
        float exhaustDecay = Mathf.Lerp(9.2f, 5.6f, Mathf.Clamp(_rpmNorm, 0f, 1f));
        float attackNorm = 0.035f;
        double blockSumSq = 0;
        float blockPeak = 0f;
        float invFrames = 1f / frames;

        float stepDuration = Profile.StepDurations.Length > 0 ? Profile.StepDurations[0] : 0.125f;
        float stepStrength = Profile.StepStrengths.Length > 0 ? Profile.StepStrengths[0] : 1f;

        for (int i = 0; i < frames; i++)
        {
            _patternPos += patternInc * patternWarp;
            if (_patternPos >= 1.0)
            {
                _patternPos -= 1.0;
                _patternIndex = (_patternIndex + 1) % Profile.Steps;
                if (_patternIndex == 0 && _throttle < 0.12f && _rpmNorm > 0.42f && _grounded > 0.5f)
                {
                    _popTimer = 0.08f + NextNoise01() * 0.13f;
                    _popAmp = 0.05f + NextNoise01() * 0.055f;
                }
            }
            stepDuration = Profile.StepDurations[_patternIndex % Profile.StepDurations.Length];
            stepStrength = Profile.StepStrengths[_patternIndex % Profile.StepStrengths.Length];
            _harmonicPhase += harmonicInc;
            if (_harmonicPhase >= 1024.0) _harmonicPhase -= 1024.0;
            _crankPhase += crankInc;
            if (_crankPhase >= 1024.0) _crankPhase -= 1024.0;
            _turboPhase += turboInc;
            if (_turboPhase >= 1024.0) _turboPhase -= 1024.0;
            _timeSeconds += _invRate;

            float nA = NextNoise(); // [-1,1]
            float nB = NextNoise();
            float nC = NextNoise();
            float nD = NextNoise();

            // ── 引擎：不均匀/均匀点火脉冲 + 谐波 + 曲轴低频 + 排气噪声 ──
            float pos = (float)_patternPos;
            float pulseEnv = MathF.Min(1f, pos / attackNorm) * MathF.Exp(-pos * exhaustDecay) * stepStrength;
            float hPhase = (float)(_harmonicPhase * 2.0 * Math.PI);
            float engineRaw = 0f;
            for (int h = 0; h < Profile.Harmonics.Length; h++)
            {
                float weight = Profile.Harmonics[h];
                float bright = h > 1 ? Mathf.Lerp(0.55f, 1.2f, Profile.Brightness) : 1f;
                engineRaw += MathF.Sin(hPhase * (h + 1) + h * 0.41f) * weight * bright;
            }
            engineRaw *= 0.34f + 0.38f * _throttle;
            engineRaw += pulseEnv * (0.72f + 0.42f * Profile.Rasp);
            float crank = (float)(_crankPhase * 2.0 * Math.PI);
            float sub = MathF.Sin(crank * 0.5f + 0.31f) * Profile.Subharmonic +
                        MathF.Sin(crank * 0.25f + 0.8f) * Profile.BassWeight * 0.34f;
            engineRaw += sub * (0.56f + 0.34f * _throttle);
            float exhaustNoise = nA * pulseEnv * Profile.Rasp * (0.85f + 0.5f * _throttle) +
                                 nB * Profile.NoiseColor * (0.045f + 0.045f * _throttle);
            engineRaw += exhaustNoise;

            float driven = MathF.Tanh(engineRaw * Profile.EngineDrive);
            _engineLp = _engineLp * aEngine + driven * (1f - aEngine);
            float engineFiltered = _engineLp - _engineLpPrev * 0.87f;
            _engineLpPrev = _engineLp;
            float engineMono = engineFiltered * _engineGain * Profile.EngineGain * 1.52f;

            // 收油回火：少量低频 pop，不刺耳。
            if (_popTimer > 0f)
            {
                _popTimer -= _invRate;
                _popPhase += 95f * _invRate;
                if (_popPhase >= 1f) _popPhase -= 1f;
                float popEnv = MathF.Exp(-(_popPhase) * 9f) * MathF.Min(1f, _popPhase * 25f);
                engineMono += nC * popEnv * _popAmp * 1.2f + MathF.Sin(_popPhase * 2f * MathF.PI) * popEnv * _popAmp * 0.5f;
            }

            // ── 涡轮哨音 + 泄压 ──
            float turboMono = 0f;
            if (Profile.TurboAmount > 0.01f && _turbo > 0.015f)
            {
                float tp = (float)(_turboPhase * 2.0 * Math.PI);
                float whine = MathF.Sin(tp) + 0.34f * MathF.Sin(tp * 2f + 0.4f) + 0.16f * MathF.Sin(tp * 3f);
                whine *= 0.92f + 0.08f * MathF.Sin(tp * 0.27f);
                turboMono += whine * _turbo * (0.068f + 0.036f * _throttle) * Profile.TurboAmount;
            }
            if (_blowoffTime > 0.0)
            {
                float bt = 0.30f - (float)_blowoffTime;
                float env = MathF.Exp(-bt * 13f) * MathF.Min(1f, bt * 55f) * _blowoffStrength;
                float f = 2500f - 1450f * MathF.Min(1f, bt / 0.3f);
                float phase = 2f * MathF.PI * (f * bt - 0.5f * (1450f / 0.3f) * bt * bt);
                turboMono += (nD * 0.20f + MathF.Sin(phase) * 0.075f) * env;
                _blowoffTime -= _invRate;
            }

            // ── 氮气：低频推力轰鸣 + 高频气流嘶鸣 ──
            float nitroMono = 0f;
            if (_nitro > 0.004f)
            {
                float roar = MathF.Sin(crank * 1.0f) * 0.5f + MathF.Sin(crank * 1.5f + 0.7f) * 0.32f;
                nitroMono += (nA * 0.16f + nC * 0.10f + roar * 0.16f) * _nitro * (0.7f + 0.3f * _throttle);
            }

            // ── 风噪（立体声解相关）+ 低频风压 ──
            _windSlowL = _windSlowL * aWindSlow + nA * (1f - aWindSlow);
            _windSlowR = _windSlowR * aWindSlow + nB * (1f - aWindSlow);
            _windFastL = _windFastL * aWind + nC * (1f - aWind);
            _windFastR = _windFastR * aWind + nD * (1f - aWind);
            float windBase = Mathf.Pow(Mathf.Clamp(speedFrac, 0f, 1.25f), 1.42f) * 0.18f +
                             _nitro * 0.085f + (1f - Mathf.Clamp(_grounded, 0f, 1f)) * 0.055f * Mathf.Clamp(speedFrac + 0.2f, 0f, 1f);
            float windL = (_windFastL - _windSlowL * 1.35f) * windBase +
                          MathF.Sin((float)(_crankPhase * 1.1f)) * windBase * 0.14f;
            float windR = (_windFastR - _windSlowR * 1.35f) * windBase +
                          MathF.Sin((float)(_crankPhase * 1.1f + 0.9)) * windBase * 0.14f;

            // ── 胎噪/侧滑 + 越野路噪 ──
            float tireL = 0f, tireR = 0f;
            if (slipAmt > 0.015f && speedFrac > 0.06f)
            {
                _tireLpL = _tireLpL * aTire + nB * (1f - aTire);
                _tireLpR = _tireLpR * aTire + nC * (1f - aTire);
                float squealFreq = 520f + 300f * Mathf.Clamp(speedFrac, 0f, 1f) + 58f * MathF.Sin((float)(_timeSeconds * 5.1));
                float sp = (float)(_timeSeconds * squealFreq * 2.0 * Math.PI);
                float squeal = MathF.Sin(sp + 1.8f * MathF.Sin(sp * 0.23f));
                float amt = Mathf.Clamp(slipAmt, 0f, 1.5f) * (0.035f + 0.08f * Mathf.Clamp(speedFrac, 0f, 1f));
                tireL = (_tireLpL * 0.52f + nA * 0.10f + squeal * 0.42f) * amt;
                tireR = (_tireLpR * 0.52f + nD * 0.10f + squeal * 0.38f) * amt;
            }
            if (offroadAmt > 0.01f)
            {
                _rumbleLp = _rumbleLp * aRumble + nA * (1f - aRumble);
                float thumpFreq = 6.5f + speedFrac * 21f;
                _rumblePhase += thumpFreq * _invRate;
                if (_rumblePhase >= 1f) _rumblePhase -= 1f;
                float bump = MathF.Pow(Mathf.Max(0f, MathF.Sin(_rumblePhase * 2f * MathF.PI)), 5f);
                float rumble = (_rumbleLp * 1.8f + nD * 0.18f) * offroadAmt * (0.38f + bump * 0.72f);
                tireL += rumble;
                tireR += rumble * 0.97f;
            }

            // ── 大厅环境：低频驻留 + 空灵微光 ──
            float lobbyL = 0f, lobbyR = 0f;
            if (_lobbyMix > 0.002f)
            {
                _lobbyPhase += _invRate;
                double lt = _lobbyPhase;
                float lfo = 0.68f + 0.32f * MathF.Sin((float)(lt * 0.48));
                float drone = MathF.Sin((float)(lt * 55.0 * Math.PI * 2.0)) * 0.09f +
                              MathF.Sin((float)(lt * 82.41 * Math.PI * 2.0) + 0.4f) * 0.058f +
                              MathF.Sin((float)(lt * 110.0 * Math.PI * 2.0) + 1.1f) * 0.034f +
                              MathF.Sin((float)(lt * 164.81 * Math.PI * 2.0) + 2.0f) * 0.018f;
                float air = (_windSlowL * 0.65f + nA * 0.035f) * 0.085f;
                lobbyL = drone * lfo + air;
                lobbyR = drone * (0.91f + 0.09f * MathF.Sin((float)(lt * 0.37))) +
                         (_windSlowR * 0.65f + nB * 0.035f) * 0.085f;
            }

            // ── 一次性事件（独立于场景音，始终可听）──
            float eventL = 0f, eventR = 0f;
            if (_activeEvents > 0) RenderEvents(ref eventL, ref eventR, nA, nB);

            float raceMono = engineMono + turboMono + nitroMono;
            float monoL = raceMono + windL;
            float monoR = raceMono + windR;
            float left = monoL * _raceMix + lobbyL * _lobbyMix + eventL;
            float right = monoR * _raceMix + lobbyR * _lobbyMix + eventR;

            // 子音轨加总后可再次软限幅，主限幅器做最终保护。
            left = SoftClip(left);
            right = SoftClip(right);
            _dcPrevIn = (left + right) * 0.5f;
            float dc = _dcPrevIn - _dcPrevOut * 0.9992f;
            _dcPrevOut = _dcPrevIn;
            left -= dc * 0.02f;
            right -= dc * 0.02f;

            left *= _masterGain;
            right *= _masterGain;
            if (!float.IsFinite(left)) left = 0f;
            if (!float.IsFinite(right)) right = 0f;
            outL[offset + i] = Mathf.Clamp(left, -0.985f, 0.985f);
            outR[offset + i] = Mathf.Clamp(right, -0.985f, 0.985f);

            float m = (outL[offset + i] + outR[offset + i]) * 0.5f;
            blockSumSq += m * m;
            blockPeak = MathF.Max(blockPeak, MathF.Max(MathF.Abs(outL[offset + i]), MathF.Abs(outR[offset + i])));
        }

        float rms = MathF.Sqrt((float)(blockSumSq * invFrames));
        if (!float.IsFinite(rms)) rms = 0f;
        SmoothedRms = Mathf.Lerp(SmoothedRms, rms, 0.28f);
        _smoothedPeakHold = Mathf.Max(blockPeak, _smoothedPeakHold * 0.82f);
        SmoothedPeak = _smoothedPeakHold;
    }

    private void RenderEvents(ref float outL, ref float outR, float noiseA, float noiseB)
    {
        float twoPi = 2f * MathF.PI;
        for (int i = 0; i < _events.Length; i++)
        {
            if (_events[i].Kind == SynthEventKind.None) continue;
            float t = _events[i].Time;
            float dur = _events[i].Duration;
            float s = _events[i].Strength;
            float mono = 0f;
            switch (_events[i].Kind)
            {
                case SynthEventKind.Checkpoint:
                {
                    float e1 = MathF.Exp(-t * 6.2f);
                    float e2 = t > 0.09f ? MathF.Exp(-(t - 0.09f) * 6.8f) : 0f;
                    mono = MathF.Sin(twoPi * 880f * t) * e1 * 0.72f +
                           MathF.Sin(twoPi * 1318.5f * (t - 0.09f)) * e2 * 0.62f +
                           MathF.Sin(twoPi * 1760f * t) * MathF.Exp(-t * 12f) * 0.18f;
                    mono *= 0.20f * s * MathF.Min(1f, t * 80f);
                    break;
                }
                case SynthEventKind.NitroIgnite:
                {
                    float env = MathF.Min(1f, t * 52f) * MathF.Exp(-t * 3.4f);
                    float sweep = 95f + 265f * (1f - MathF.Exp(-t * 7f));
                    float phase = twoPi * (95f * t + 265f * (t - (1f - MathF.Exp(-7f * t)) / 7f));
                    float jet = noiseA * 0.42f + noiseB * 0.16f + MathF.Sin(phase) * 0.42f +
                                MathF.Sin(sweep * 2.01f * t * 0.7f) * 0.1f;
                    mono = jet * env * 0.30f * s;
                    break;
                }
                case SynthEventKind.Impact:
                {
                    float fast = MathF.Exp(-t * 30f);
                    float mid = MathF.Exp(-t * 9.5f);
                    float modes = MathF.Sin(twoPi * 236f * t) * 0.26f * MathF.Exp(-t * 15f) +
                                  MathF.Sin(twoPi * 417f * t + 0.4f) * 0.19f * MathF.Exp(-t * 18f) +
                                  MathF.Sin(twoPi * 781f * t + 1.1f) * 0.13f * MathF.Exp(-t * 24f) +
                                  MathF.Sin(twoPi * 1230f * t + 0.2f) * 0.07f * MathF.Exp(-t * 31f);
                    mono = (noiseA * 0.62f * fast + MathF.Sin(twoPi * 68f * t) * mid * 0.78f + modes) * 0.30f * s;
                    mono *= MathF.Min(1f, t * 120f);
                    break;
                }
                case SynthEventKind.UiClick:
                {
                    float env = MathF.Exp(-t * 62f);
                    mono = (MathF.Sin(twoPi * 740f * t) * 0.72f + noiseB * 0.16f) * env * 0.22f * s;
                    break;
                }
                case SynthEventKind.UiConfirm:
                {
                    float a = MathF.Sin(twoPi * 659.25f * t) * MathF.Exp(-t * 14f) * 0.68f;
                    float b = t > 0.075f ? MathF.Sin(twoPi * 987.77f * (t - 0.075f)) * MathF.Exp(-(t - 0.075f) * 11f) * 0.78f : 0f;
                    mono = (a + b) * 0.21f * s * MathF.Min(1f, t * 90f);
                    break;
                }
            }
            float pan = _events[i].Pan;
            float lg = MathF.Cos((pan + 1f) * 0.25f * MathF.PI);
            float rg = MathF.Sin((pan + 1f) * 0.25f * MathF.PI);
            outL += mono * lg;
            outR += mono * rg;
            _events[i].Time += _invRate;
            if (_events[i].Time >= dur)
            {
                _events[i].Kind = SynthEventKind.None;
                _events[i].Time = 0f;
                _activeEvents = Mathf.Max(0, _activeEvents - 1);
            }
        }
    }

    private static float SoftClip(float x)
    {
        if (!float.IsFinite(x)) return 0f;
        // 平滑软限幅：峰值渐近 ±0.982，不产生数字削波。
        float ax = MathF.Abs(x);
        if (ax < 0.72f) return x;
        float sign = MathF.Sign(x);
        float over = ax - 0.72f;
        return sign * (0.72f + 0.262f * MathF.Tanh(over / 0.262f));
    }

    private float NextNoise()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return ((_rng & 0xFFFFFFu) / 8388607.5f) - 1f;
    }

    private float NextNoise01()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng & 0xFFFFFFu) / 16777215f;
    }

    public static SynthVehicleProfile ProfileFor(string vehicleId)
    {
        string id = (vehicleId ?? "").Trim().ToLowerInvariant();
        return id switch
        {
            "redwood-r5" => new SynthVehicleProfile
            {
                VehicleId = "redwood-r5",
                Label = "Inline-5 Turbo Group B",
                Steps = 5,
                // Audi 90 quattro GTO 五缸：1-2-4-5-3 不均匀点火，形成标志性的啁啾/咆哮。
                StepDurations = new[] { 0.26f, 0.16f, 0.28f, 0.14f, 0.16f },
                StepStrengths = new[] { 1.00f, 0.87f, 1.00f, 0.82f, 0.60f },
                RedlineRpm = 7900f,
                IdleRpm = 1080f,
                BassWeight = 0.54f,
                Brightness = 0.78f,
                Rasp = 0.58f,
                TurboAmount = 0.88f,
                TurboMinHz = 1750f,
                TurboMaxHz = 5650f,
                Subharmonic = 0.56f,
                Warble = 0.15f,
                EngineDrive = 1.42f,
                EngineGain = 0.56f,
                Harmonics = new[] { 1.00f, 0.61f, 0.50f, 0.39f, 0.27f, 0.16f },
                NoiseColor = 0.52f,
            },
            "camaro-ls" => new SynthVehicleProfile
            {
                VehicleId = "camaro-ls",
                Label = "6.2L Supercharged V8 Muscle",
                Steps = 6,
                StepDurations = new[] { 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f },
                StepStrengths = new[] { 1.00f, 0.92f, 0.98f, 0.90f, 0.97f, 0.91f },
                RedlineRpm = 6100f,
                IdleRpm = 690f,
                BassWeight = 1.18f,
                Brightness = 0.50f,
                Rasp = 0.33f,
                TurboAmount = 0.64f,
                TurboMinHz = 950f,
                TurboMaxHz = 3150f,
                Subharmonic = 0.28f,
                Warble = 0.045f,
                EngineDrive = 1.36f,
                EngineGain = 0.61f,
                Harmonics = new[] { 1.00f, 0.80f, 0.43f, 0.23f, 0.13f, 0.06f },
                NoiseColor = 0.62f,
            },
            "neon-rs" => new SynthVehicleProfile
            {
                VehicleId = "neon-rs",
                Label = "2JZ-GTE Inline-6 Turbo",
                Steps = 6,
                StepDurations = new[] { 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f },
                StepStrengths = new[] { 1.00f, 0.97f, 1.00f, 0.96f, 1.00f, 0.95f },
                RedlineRpm = 8300f,
                IdleRpm = 840f,
                BassWeight = 0.44f,
                Brightness = 1.02f,
                Rasp = 0.29f,
                TurboAmount = 0.98f,
                TurboMinHz = 2150f,
                TurboMaxHz = 6550f,
                Subharmonic = 0.07f,
                Warble = 0.085f,
                EngineDrive = 1.20f,
                EngineGain = 0.55f,
                Harmonics = new[] { 1.00f, 0.58f, 0.47f, 0.37f, 0.26f, 0.19f },
                NoiseColor = 0.42f,
            },
            "mclaren-p1" => new SynthVehicleProfile
            {
                VehicleId = "mclaren-p1",
                Label = "3.8L Twin-Turbo V8 Hybrid",
                Steps = 8,
                StepDurations = new[] { 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f },
                StepStrengths = new[] { 1.00f, 0.88f, 0.99f, 0.86f, 0.98f, 0.90f, 1.00f, 0.84f },
                RedlineRpm = 8500f,
                IdleRpm = 1020f,
                BassWeight = 0.76f,
                Brightness = 0.98f,
                Rasp = 0.30f,
                TurboAmount = 0.92f,
                TurboMinHz = 2000f,
                TurboMaxHz = 6900f,
                Subharmonic = 0.14f,
                Warble = 0.06f,
                EngineDrive = 1.32f,
                EngineGain = 0.56f,
                Harmonics = new[] { 1.00f, 0.68f, 0.54f, 0.41f, 0.28f, 0.19f },
                NoiseColor = 0.39f,
            },
            _ => new SynthVehicleProfile
            {
                VehicleId = "apex-gt",
                Label = "4.5L V8 Naturally Aspirated",
                Steps = 8,
                StepDurations = new[]
                {
                    0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f
                },
                // 90° 平面曲轴的高转 V8：紧凑、清晰、随转速攀升愈发凌厉。
                StepStrengths = new[] { 1.00f, 0.92f, 1.00f, 0.88f, 0.98f, 0.90f, 1.00f, 0.86f },
                RedlineRpm = 8700f,
                IdleRpm = 940f,
                BassWeight = 0.84f,
                Brightness = 0.92f,
                Rasp = 0.37f,
                TurboAmount = 0f,
                TurboMinHz = 1800f,
                TurboMaxHz = 5000f,
                Subharmonic = 0.19f,
                Warble = 0.05f,
                EngineDrive = 1.27f,
                EngineGain = 0.59f,
                Harmonics = new[] { 1.00f, 0.73f, 0.53f, 0.35f, 0.23f, 0.15f },
                NoiseColor = 0.46f,
            },
        };
    }
}

/// <summary>
/// 物理建模发动机声学核心：逐缸排气脉冲激励 + 多级共鸣/低通网络 + 带通噪声，
/// 不再用连续方波/正弦堆叠模拟发动机。每台车保留独立点火时序、排气腔共振与涡轮/进气特征。
/// </summary>
internal sealed class SynthCore
{
    private struct EventSlot
    {
        public SynthEventKind Kind;
        public float Time;
        public float Duration;
        public float Strength;
        public float Pan;
    }

    public int SampleRate { get; }
    public SynthVehicleProfile Profile { get; private set; }
    public string VehicleId => Profile.VehicleId;
    public string ProfileLabel => Profile.Label;
    public float MasterTarget { get; set; } = 0.68f;
    public float SmoothedRms { get; private set; }
    public float SmoothedPeak { get; private set; }
    public string BankDiagnostic => _bank?.Diagnostic ?? "synth-fallback";
    public string Diagnostic =>
        $"rms={SmoothedRms:0.0000} peak={SmoothedPeak:0.000} engineGain={_engineGain:0.00} turbo={_turbo:0.00} bank={BankDiagnostic}";

    private readonly float _invRate;
    private readonly EventSlot[] _events = new EventSlot[24];
    private int _activeEvents;
    private uint _rng = 0x9E3779B9u;

    private float _rpmNorm = 0.13f;
    private float _throttle;
    private float _slip;
    private float _offroad;
    private float _nitro;
    private float _speedFrac;
    private float _grounded = 1f;
    private float _prevThrottle;
    private float _raceMix;
    private float _lobbyMix;
    private float _masterGain = 0.68f;
    private float _engineGain;
    private float _turbo;

    private double _cyclePos;
    private double _crankPhase;
    private double _firePhase;
    private double _turboPhase;
    private double _lobbyPhase;
    private double _timeSeconds;
    private int _cylinderIndex;
    private float[] _stepStart = Array.Empty<float>();
    private float[] _stepDur = Array.Empty<float>();
    private float[] _stepStrength = Array.Empty<float>();

    private float _noiseMidL;
    private float _noiseMidR;
    private float _noiseLowL;
    private float _noiseLowR;
    private float _noiseAirL;
    private float _noiseAirR;

    private float _bodyL1, _bodyL2, _bodyR1, _bodyR2;
    private float _resL1, _resL2, _resR1, _resR2;
    private float _headerL1, _headerL2, _headerR1, _headerR2;
    private float _hpDcL;
    private float _hpDcR;
    private float _engDcL;
    private float _engDcR;
    private float _idleLpL;
    private float _idleLpR;

    private float _windSlowL;
    private float _windSlowR;
    private float _windFastL;
    private float _windFastR;
    private float _tireLpL;
    private float _tireLpR;
    private float _rumbleLp;
    private float _rumblePhase;

    private float _popTimer;
    private float _popPhase;
    private float _popAmp;
    private float _blowoffTime;
    private float _blowoffStrength;
    private float _smoothedPeakHold;
    private EngineLoopBank? _bank;
    private double[] _bankCursors = Array.Empty<double>();

    public SynthCore(SynthVehicleProfile profile, int sampleRate)
    {
        SampleRate = Mathf.Clamp(sampleRate, 16000, 96000);
        _invRate = 1f / SampleRate;
        Profile = profile;
        PreparePattern();
    }

    public void SetProfile(SynthVehicleProfile profile)
    {
        Profile = profile;
        PreparePattern();
        _cyclePos = 0.0;
        _cylinderIndex = 0;
        ResetBankCursors();
        _turbo *= 0.45f;
        _blowoffTime = 0f;
    }

    public void SetBank(EngineLoopBank? bank)
    {
        _bank = bank;
        ResetBankCursors();
    }

    private void ResetBankCursors()
    {
        int count = _bank?.AnchorCount ?? 0;
        _bankCursors = new double[count];
        for (int i = 0; i < count; i++)
            _bankCursors[i] = 0.0;
    }

    private void PreparePattern()
    {
        int steps = Mathf.Max(1, Profile.Steps);
        Profile.Steps = steps;
        _stepStart = new float[steps];
        _stepDur = new float[steps];
        _stepStrength = new float[steps];
        float sum = 0f;
        for (int i = 0; i < steps; i++)
        {
            float d = Profile.StepDurations.Length > 0
                ? Profile.StepDurations[i % Profile.StepDurations.Length]
                : 1f / steps;
            d = Mathf.Max(0.02f, d);
            _stepDur[i] = d;
            sum += d;
            float s = Profile.StepStrengths.Length > 0
                ? Profile.StepStrengths[i % Profile.StepStrengths.Length]
                : 1f;
            _stepStrength[i] = Mathf.Clamp(s, 0.35f, 1.35f);
        }
        float cursor = 0f;
        float invSum = 1f / Mathf.Max(1e-4f, sum);
        for (int i = 0; i < steps; i++)
        {
            _stepDur[i] *= invSum;
            _stepStart[i] = cursor;
            cursor += _stepDur[i];
        }
        _stepStart[steps - 1] = Mathf.Min(_stepStart[steps - 1], 0.9995f);
    }

    public void EnqueueEvent(SynthEventKind kind, float duration, float strength)
    {
        int slot = -1;
        for (int i = 0; i < _events.Length; i++)
        {
            if (_events[i].Time < 0f || _events[i].Kind == SynthEventKind.None) { slot = i; break; }
        }
        if (slot < 0)
        {
            slot = 0;
            float oldest = -1f;
            for (int i = 0; i < _events.Length; i++)
                if (_events[i].Time > oldest) { oldest = _events[i].Time; slot = i; }
        }
        _events[slot] = new EventSlot
        {
            Kind = kind,
            Time = 0f,
            Duration = Mathf.Max(0.02f, duration),
            Strength = Mathf.Clamp(float.IsFinite(strength) ? strength : 0.5f, 0.05f, 1.2f),
            Pan = 0f,
        };
        _activeEvents = Mathf.Min(_events.Length, _activeEvents + 1);
    }

    public void RenderBlock(in AudioParams p, float[] outL, float[] outR, int offset, int frames,
        bool raceActive, bool lobbyActive, float externalDt)
    {
        if (frames <= 0) return;
        float dt = Mathf.Clamp(externalDt > 0f ? externalDt : frames * _invRate, 0.0005f, 0.25f);
        float smoothSlow = 1f - MathF.Exp(-dt * 8.5f);
        float smoothFast = 1f - MathF.Exp(-dt * 16f);
        float speed = float.IsFinite(p.SpeedKmh) ? Mathf.Max(0f, p.SpeedKmh) : 0f;
        float targetSpeedFrac = Mathf.Clamp(speed / 245f, 0f, 1.25f);
        float targetRpm = float.IsFinite(p.RpmNorm) ? Mathf.Clamp(p.RpmNorm, 0f, 1.25f) : 0.13f;
        float targetThrottle = float.IsFinite(p.Throttle) ? Mathf.Clamp(p.Throttle, 0f, 1f) : 0f;
        float targetSlip = float.IsFinite(p.Slip) ? Mathf.Clamp(p.Slip, 0f, 1.6f) : 0f;
        float targetOffroad = float.IsFinite(p.OffRoad) ? Mathf.Clamp(p.OffRoad, 0f, 1f) : 0f;
        float targetNitro = p.NitroActive ? 1f : 0f;
        float targetGrounded = p.Grounded ? 1f : 0f;

        if (_prevThrottle > 0.42f && targetThrottle < _prevThrottle - 0.26f &&
            _turbo > 0.34f && Profile.TurboAmount > 0.01f)
        {
            _blowoffTime = 0.26f;
            _blowoffStrength = Mathf.Clamp(_turbo, 0.35f, 1f);
        }
        _prevThrottle = targetThrottle;

        _speedFrac = Mathf.Lerp(_speedFrac, targetSpeedFrac, smoothSlow);
        _rpmNorm = Mathf.Lerp(_rpmNorm, targetRpm, smoothFast);
        _throttle = Mathf.Lerp(_throttle, targetThrottle, smoothFast);
        _slip = Mathf.Lerp(_slip, targetSlip, smoothFast);
        _offroad = Mathf.Lerp(_offroad, targetOffroad, smoothSlow);
        _nitro = Mathf.Lerp(_nitro, targetNitro, 1f - MathF.Exp(-dt * (p.NitroActive ? 14f : 4f)));
        _grounded = Mathf.Lerp(_grounded, targetGrounded, 1f - MathF.Exp(-dt * 10f));
        _raceMix = Mathf.MoveToward(_raceMix, raceActive ? 1f : 0f, dt * 6.5f);
        _lobbyMix = Mathf.MoveToward(_lobbyMix, lobbyActive ? 1f : 0f, dt * 3.2f);
        _masterGain = Mathf.Lerp(_masterGain, Mathf.Clamp(MasterTarget, 0f, 1f), 1f - MathF.Exp(-dt * 18f));

        float turboTarget = Profile.TurboAmount * Mathf.Clamp((_rpmNorm - 0.14f) / 0.58f, 0f, 1f) *
                            (0.24f + 0.76f * _throttle) + _nitro * 0.20f * Profile.TurboAmount;
        float turboRate = turboTarget > _turbo ? 1.75f : 3.1f;
        _turbo += (turboTarget - _turbo) * (1f - MathF.Exp(-dt * turboRate));
        _turbo = Mathf.Clamp(_turbo, 0f, 1.12f);

        float idleNorm = Profile.IdleRpm / Mathf.Max(1f, Profile.RedlineRpm);
        float rpm = Profile.RedlineRpm * Mathf.Max(idleNorm, Mathf.Clamp(_rpmNorm, 0f, 1.08f));
        rpm = Mathf.Clamp(rpm, 560f, 10500f);
        float cycleHz = rpm / 120f;
        float cycleIncBase = cycleHz * _invRate;
        float crankInc = (rpm / 60f) * _invRate;
        float turboFreq = Mathf.Lerp(Profile.TurboMinHz, Profile.TurboMaxHz,
            Mathf.Clamp(_rpmNorm + _turbo * 0.18f + _nitro * 0.10f, 0f, 1.12f)) * (1f + 0.035f * _nitro);
        float turboInc = turboFreq * _invRate;

        float slipAmt = _grounded * Mathf.Clamp(_slip, 0f, 1.5f);
        float offroadAmt = _grounded * _offroad * Mathf.Clamp(_speedFrac * 1.45f, 0f, 1f);
        float speedFrac = _speedFrac;
        float grounded = Mathf.Clamp(_grounded, 0f, 1f);
        float engineTargetGain = grounded * (0.62f + 0.28f * _throttle + 0.10f * Mathf.Clamp(_rpmNorm, 0f, 1f));
        if (!p.Grounded) engineTargetGain *= 1.08f;
        _engineGain = Mathf.Lerp(_engineGain, engineTargetGain, smoothSlow);

        float resBaseHz = Profile.ExhaustResHz * (0.86f + 0.21f * Mathf.Clamp(_rpmNorm, 0f, 1f) + 0.075f * _throttle);
        float resHzL = resBaseHz * 0.988f;
        float resHzR = resBaseHz * 1.012f;
        float bodyHz = Mathf.Clamp(54f + 58f * Profile.BassWeight + 25f * Mathf.Clamp(_rpmNorm, 0f, 1f), 44f, 185f);
        float headerHz = Mathf.Clamp(resBaseHz * 2.72f + 72f * Profile.Brightness, 210f, 1180f);
        SvfCoeffsAt(bodyHz, 0.86f, out float b1, out float b2, out float b3);
        SvfCoeffsAt(resHzL, Profile.ExhaustQ, out float rl1, out float rl2, out float rl3);
        SvfCoeffsAt(resHzR, Profile.ExhaustQ * 1.035f, out float rr1, out float rr2, out float rr3);
        SvfCoeffsAt(headerHz, 1.15f + 0.5f * Profile.HeaderBrightness, out float h1, out float h2, out float h3);

        float aMid = MathF.Exp(-2f * MathF.PI * 1280f * _invRate);
        float aLow = MathF.Exp(-2f * MathF.PI * 310f * _invRate);
        float aAir = MathF.Exp(-2f * MathF.PI * 3150f * _invRate);
        float windCut = 360f + 640f * Mathf.Clamp(speedFrac, 0f, 1f);
        float aWind = MathF.Exp(-2f * MathF.PI * windCut * _invRate);
        float aWindSlow = MathF.Exp(-2f * MathF.PI * 155f * _invRate);
        float tireCut = 820f + 450f * Mathf.Clamp(slipAmt, 0f, 1f);
        float aTire = MathF.Exp(-2f * MathF.PI * tireCut * _invRate);
        float aRumble = MathF.Exp(-2f * MathF.PI * 190f * _invRate);

        float patternWarp = 1f + Profile.Warble * 0.022f * MathF.Sin((float)(_timeSeconds * 2.7));
        float cycleInc = cycleIncBase * patternWarp;
        float invCycleHz = 1f / Mathf.Max(4f, cycleHz);
        float decayBase = Profile.PulseDecay * (178f + 6.7f * cycleHz * (0.78f + 0.28f * Profile.BassWeight));
        decayBase = Mathf.Clamp(decayBase, 175f, 840f);
        float headerResHz = Profile.ExhaustResHz * 1.62f;
        int steps = Mathf.Max(1, Profile.Steps);
        float fireInc = cycleInc * steps;
        float hpAlpha = 1f - MathF.Exp(-2f * MathF.PI * 62f * _invRate);
        float noiseColorRasp = 0.50f + 0.55f * Profile.Rasp;
        float highRpm = Mathf.Clamp((_rpmNorm - 0.68f) / 0.32f, 0f, 1f);
        float screamAmt = highRpm * highRpm * (0.35f + 0.65f * Profile.Brightness);
        float idleMix = Mathf.Clamp((0.30f - _rpmNorm) / 0.20f, 0f, 1f);
        float idleLpCut = Mathf.Lerp(6300f, 2100f, idleMix);
        float idleLpA = 1f - MathF.Exp(-2f * MathF.PI * idleLpCut * _invRate);

        bool useBank = _bank != null;
        int bankA = 0;
        int bankB = 0;
        float bankWeightB = 0f;
        float bankGain = 0f;
        float bankTravelLoad = Smooth01(Mathf.Clamp((_throttle - 0.02f) / 0.64f, 0f, 1f));
        float bankIdleBlend = 1f - Mathf.Clamp((_rpmNorm - idleNorm) / 0.24f, 0f, 1f);
        float bankLoad = Mathf.Clamp(bankTravelLoad + 0.34f * bankIdleBlend, 0f, 1f);
        if (useBank)
        {
            EngineLoopBank bank = _bank!;
            float rawBankRpm = rpm;
            float targetBankRpm = Mathf.Clamp(rawBankRpm, bank.AnchorsRpm[0], bank.AnchorsRpm[bank.AnchorCount - 1]);
            int lo = 0;
            while (lo + 1 < bank.AnchorCount && targetBankRpm > bank.AnchorsRpm[lo + 1]) lo++;
            int hi = Mathf.Min(lo + 1, bank.AnchorCount - 1);
            float intervalW = hi > lo
                ? Mathf.Clamp((targetBankRpm - bank.AnchorsRpm[lo]) /
                              Mathf.Max(1f, bank.AnchorsRpm[hi] - bank.AnchorsRpm[lo]), 0f, 1f)
                : 1f;
            const float crossHalf = 0.11f;
            if (hi > lo && intervalW >= 0.5f - crossHalf && intervalW <= 0.5f + crossHalf)
            {
                bankA = lo;
                bankB = hi;
                bankWeightB = Smooth01((intervalW - (0.5f - crossHalf)) / (2f * crossHalf));
            }
            else if (intervalW < 0.5f || hi <= lo)
            {
                bankA = lo;
                bankB = lo;
                bankWeightB = 0f;
            }
            else
            {
                bankA = hi;
                bankB = hi;
                bankWeightB = 0f;
            }
            float rpmFrac = Mathf.Clamp((_rpmNorm - 0.10f) / 0.90f, 0f, 1f);
            bankGain = Mathf.Lerp(0.90f, 0.72f, rpmFrac) * Mathf.Lerp(0.92f, 1f, grounded) *
                       (1f - 0.28f * bankIdleBlend * (1f - bankTravelLoad));
        }
        float bankGainA = MathF.Cos(bankWeightB * MathF.PI * 0.5f);
        float bankGainB = MathF.Sin(bankWeightB * MathF.PI * 0.5f);

        double blockSumSq = 0;
        float blockPeak = 0f;
        float invFrames = 1f / frames;
        float twoPi = 2f * MathF.PI;
        for (int i = 0; i < frames; i++)
        {
            _cyclePos += cycleInc;
            bool wrapped = false;
            while (_cyclePos >= 1.0)
            {
                _cyclePos -= 1.0;
                wrapped = true;
            }
            if (wrapped) _cylinderIndex = 0;
            int guard = 0;
            while (_cylinderIndex + 1 < steps && _cyclePos >= _stepStart[_cylinderIndex + 1] && guard++ < steps)
                _cylinderIndex++;
            while (_cylinderIndex > 0 && _cyclePos < _stepStart[_cylinderIndex] && guard++ < steps)
                _cylinderIndex--;

            float dur = _stepDur[Mathf.Clamp(_cylinderIndex, 0, steps - 1)];
            float localU = Mathf.Clamp(((float)_cyclePos - _stepStart[_cylinderIndex]) / Mathf.Max(0.01f, dur), 0f, 1f);
            float durSec = dur * invCycleHz;
            float localSec = localU * durSec;
            float attack = 1f - MathF.Exp(-localSec * 1450f);
            float decay = MathF.Exp(-localSec * decayBase);
            float headerWave = 0.5f + 0.5f * MathF.Cos(localSec * twoPi * headerResHz - 0.35f);
            float pulse = attack * decay * (0.72f + 0.28f * headerWave) * _stepStrength[_cylinderIndex];

            if (wrapped && _throttle < 0.12f && _rpmNorm > 0.42f && grounded > 0.5f)
            {
                _popTimer = 0.065f + NextNoise01() * 0.10f;
                _popAmp = 0.035f + NextNoise01() * 0.04f;
            }

            _crankPhase += crankInc;
            if (_crankPhase >= 1024.0) _crankPhase -= 1024.0;
            _firePhase += fireInc;
            if (_firePhase >= 1024.0) _firePhase -= 1024.0;
            _turboPhase += turboInc;
            if (_turboPhase >= 1024.0) _turboPhase -= 1024.0;
            _timeSeconds += _invRate;

            float nA = NextNoise();
            float nB = NextNoise();
            float nC = NextNoise();
            float nD = NextNoise();

            _noiseMidL = _noiseMidL * aMid + nA * (1f - aMid);
            _noiseMidR = _noiseMidR * aMid + nB * (1f - aMid);
            _noiseLowL = _noiseLowL * aLow + nA * (1f - aLow);
            _noiseLowR = _noiseLowR * aLow + nB * (1f - aLow);
            _noiseAirL = _noiseAirL * aAir + nC * (1f - aAir);
            _noiseAirR = _noiseAirR * aAir + nD * (1f - aAir);

            float exhaustNoiseL = _noiseMidL - _noiseLowL;
            float exhaustNoiseR = _noiseMidR - _noiseLowR;
            float intakeBandL = _noiseAirL - _noiseMidL * 0.72f;
            float intakeBandR = _noiseAirR - _noiseMidR * 0.72f;

            float throttleDrive = 0.30f + 0.70f * _throttle;
            float pulseDrive = pulse * throttleDrive;
            float raspAmt = Profile.Rasp * (0.42f + 0.56f * _throttle);
            float intakeAmt = Profile.IntakeGain * (0.018f + 0.052f * _throttle) *
                              (0.34f + 0.78f * Mathf.Clamp(_rpmNorm, 0f, 1f));
            float idleWobble = 1f + idleMix * (0.14f * MathF.Sin((float)(_timeSeconds * 3.3)) +
                                                0.07f * MathF.Sin((float)(_timeSeconds * 7.9)));
            float driveL = (pulseDrive * 0.88f +
                           exhaustNoiseL * (pulse * 1.65f + 0.035f) * raspAmt +
                           intakeBandL * intakeAmt) * idleWobble;
            float driveR = (pulseDrive * 0.88f +
                           exhaustNoiseR * (pulse * 1.65f + 0.035f) * raspAmt +
                           intakeBandR * intakeAmt) *
                           (1f + idleMix * (0.13f * MathF.Sin((float)(_timeSeconds * 3.1)) +
                                            0.06f * MathF.Sin((float)(_timeSeconds * 7.3))));

            float airHiL = nC - _noiseAirL;
            float airHiR = nD - _noiseAirR;
            float resBandL = SvfBandLow(driveL, ref _resL1, ref _resL2, rl1, rl2, rl3, out float resLowL);
            float resBandR = SvfBandLow(driveR, ref _resR1, ref _resR2, rr1, rr2, rr3, out float resLowR);
            float bodyL = SvfLowOnly(driveL, ref _bodyL1, ref _bodyL2, b1, b2, b3);
            float bodyR = SvfLowOnly(driveR, ref _bodyR1, ref _bodyR2, b1, b2, b3);
            float headerL = SvfBand(driveL, ref _headerL1, ref _headerL2, h1, h2, h3);
            float headerR = SvfBand(driveR, ref _headerR1, ref _headerR2, h1, h2, h3);

            float bright = 0.42f + 0.58f * Mathf.Clamp(_throttle + _rpmNorm * 0.35f, 0f, 1f);
            float load = 0.40f + 0.60f * _throttle;
            float rev = 0.45f + 0.55f * Mathf.Clamp(_rpmNorm, 0f, 1f);
            float firePhase = (float)(_firePhase * 2.0 * Math.PI);
            float fireTone = 0f;
            float[] harmonics = Profile.Harmonics;
            for (int h = 0; h < harmonics.Length && h < 7; h++)
            {
                float harmonicHz = cycleHz * steps * (h + 1);
                if (harmonicHz > 0.42f * SampleRate) continue;
                float hb = h > 1 ? Mathf.Lerp(0.42f, 1.05f, Profile.Brightness) : 1f;
                fireTone += MathF.Sin(firePhase * (h + 1) + h * 0.37f) * harmonics[h] * hb;
            }
            fireTone *= (0.25f + 0.23f * Profile.Brightness) * load * rev * (1f - 0.78f * idleMix);
            fireTone += MathF.Sin(firePhase * 0.5f + 0.8f) * 0.40f * idleMix * load;

            float rawL = driveL * 1.16f;
            float rawR = driveR * 1.16f;
            float hpL = rawL - _hpDcL;
            float hpR = rawR - _hpDcR;
            _hpDcL += hpAlpha * hpL;
            _hpDcR += hpAlpha * hpR;

            float noiseGate = (0.58f + 0.62f * pulse) * noiseColorRasp *
                              (0.40f + 0.60f * _throttle) * (0.45f + 0.55f * rev) *
                              (1f + 0.9f * idleMix);
            float noiseDriveL = (exhaustNoiseL * 1.25f + intakeBandL * 0.58f +
                                 airHiL * (0.08f + 0.12f * screamAmt)) * noiseGate;
            float noiseDriveR = (exhaustNoiseR * 1.25f + intakeBandR * 0.58f +
                                 airHiR * (0.08f + 0.12f * screamAmt)) * noiseGate;
            float pulseAmt = (1.20f + 0.58f * _throttle + 0.24f * rev) * (1f + 0.12f * idleMix);
            float pulseShapeL = MathF.Tanh(hpL * pulseAmt);
            float pulseShapeR = MathF.Tanh(hpR * pulseAmt);
            float resMix = (0.22f + 0.07f * Profile.ExhaustQ) * (1f - 0.25f * idleMix);
            float bodyMix = (0.03f + 0.04f * Profile.BassWeight) * (1f - 0.62f * idleMix);
            float headerMix = (0.28f + 0.30f * Profile.HeaderBrightness) *
                              (0.62f + 0.38f * bright) * (1f + 0.75f * idleMix);
            float fireToneMix = useBank ? 0.18f : 1f;
            float preDriveL = pulseShapeL * 0.72f + fireTone * 0.72f * fireToneMix + noiseDriveL * 1.45f +
                              resBandL * resMix + bodyL * bodyMix + headerL * headerMix;
            float preDriveR = pulseShapeR * 0.72f + fireTone * 0.72f * fireToneMix + noiseDriveR * 1.45f +
                              resBandR * resMix + bodyR * bodyMix + headerR * headerMix;
            float engHpL = preDriveL - _engDcL;
            float engHpR = preDriveR - _engDcR;
            _engDcL += hpAlpha * engHpL;
            _engDcR += hpAlpha * engHpR;
            float finalDrive = (0.44f + 0.14f * _throttle + 0.08f * rev) * (1f + 0.02f * idleMix);
            float shapedL = MathF.Tanh(engHpL * finalDrive);
            float shapedR = MathF.Tanh(engHpR * finalDrive);
            _idleLpL += idleLpA * (shapedL - _idleLpL);
            _idleLpR += idleLpA * (shapedR - _idleLpR);
            shapedL = _idleLpL;
            shapedR = _idleLpR;
            float crank = (float)(_crankPhase * 2.0 * Math.PI);
            float subMono = (MathF.Sin(crank) * 0.012f + MathF.Sin(crank * 2f + 0.45f) * 0.005f) *
                            Profile.BassWeight * grounded * (0.42f + 0.58f * _throttle) * (1f - 0.8f * idleMix);
            float engineMono = (shapedL + shapedR) * 0.5f + subMono;
            float stereo = 0.18f + 0.16f * Profile.Brightness;
            float engineDiff = (shapedL - shapedR) * stereo;
            float engineL = engineMono + engineDiff;
            float engineR = engineMono - engineDiff;
            float loudComp = Mathf.Lerp(1.95f, 0.85f, Mathf.Clamp((_rpmNorm - 0.15f) / 0.85f, 0f, 1f));
            float engineScale = _engineGain * Profile.EngineGain * loudComp * 0.66f * (1f + 0.85f * idleMix);
            engineL *= engineScale;
            engineR *= engineScale;
            if (useBank)
            {
                EngineLoopBank bank = _bank!;
                if (_bankCursors.Length != bank.AnchorCount) ResetBankCursors();
                double cursorA = _bankCursors[bankA];
                ReadBankStereo(bank, bankA, cursorA, bankLoad, out float bankAL, out float bankAR);
                float bankL;
                float bankR;
                if (bankA == bankB)
                {
                    bankL = bankAL;
                    bankR = bankAR;
                }
                else
                {
                    double cursorB = _bankCursors[bankB];
                    ReadBankStereo(bank, bankB, cursorB, bankLoad, out float bankBL, out float bankBR);
                    bankL = bankAL * bankGainA + bankBL * bankGainB;
                    bankR = bankAR * bankGainA + bankBR * bankGainB;
                }
                // All four vehicles use the phase-locked sample bank exclusively;
                // the procedural core remains only as a fallback when loading fails.
                engineL = bankL * bankGain;
                engineR = bankR * bankGain;
                float bankRateScale = bank.SampleRate / (float)SampleRate;
                for (int a = 0; a < bank.AnchorCount; a++)
                {
                    double step = rpm / Mathf.Max(100f, bank.AnchorsRpm[a]) * bankRateScale;
                    double next = _bankCursors[a] + step;
                    if (next >= bank.Frames)
                        next -= bank.Frames * Math.Floor(next / bank.Frames);
                    _bankCursors[a] = next;
                }
            }

            if (_popTimer > 0f)
            {
                _popTimer -= _invRate;
                _popPhase += 102f * _invRate;
                if (_popPhase >= 1f) _popPhase -= 1f;
                float popEnv = MathF.Exp(-_popPhase * 8.5f) * MathF.Min(1f, _popPhase * 28f);
                float pop = (exhaustNoiseL * 0.9f + MathF.Sin(_popPhase * twoPi) * 0.26f) * popEnv * _popAmp;
                engineL += pop;
                engineR += pop * 0.96f;
            }

            float turboMono = 0f;
            if (_turbo > 0.012f && Profile.TurboAmount > 0.01f)
            {
                float tp = (float)(_turboPhase * 2.0 * Math.PI);
                float whine = MathF.Sin(tp) + 0.26f * MathF.Sin(tp * 2f + 0.35f) + 0.09f * MathF.Sin(tp * 3.02f);
                whine *= 0.94f + 0.06f * MathF.Sin(tp * 0.21f);
                float spoolNoise = (_noiseAirL - _noiseMidL * 0.8f) * 0.56f;
                float turboGain = _turbo * Profile.TurboAmount * (0.042f + 0.036f * _throttle);
                turboMono = (whine * 0.095f + spoolNoise * 0.105f) * turboGain * 4.2f;
            }
            if (_blowoffTime > 0f)
            {
                float bt = 0.26f - _blowoffTime;
                float env = MathF.Exp(-bt * 14f) * MathF.Min(1f, bt * 60f) * _blowoffStrength;
                float pressure = (exhaustNoiseL * 0.7f + exhaustNoiseR * 0.3f) * 1.8f;
                turboMono += pressure * env * 0.16f;
                _blowoffTime -= _invRate;
            }

            float nitroL = 0f, nitroR = 0f;
            if (_nitro > 0.004f)
            {
                float roar = MathF.Sin(crank * 0.5f) * 0.16f + MathF.Sin(crank) * 0.11f;
                float push = _nitro * (0.60f + 0.40f * _throttle);
                float jetL = intakeBandL * 1.05f + airHiL * 0.48f + exhaustNoiseL * 0.45f +
                             _noiseLowL * 0.10f + roar * 0.10f;
                float jetR = intakeBandR * 1.05f + airHiR * 0.48f + exhaustNoiseR * 0.45f +
                             _noiseLowR * 0.10f + roar * 0.10f;
                nitroL = jetL * push * 0.095f;
                nitroR = jetR * push * 0.095f;
            }

            _windSlowL = _windSlowL * aWindSlow + nA * (1f - aWindSlow);
            _windSlowR = _windSlowR * aWindSlow + nB * (1f - aWindSlow);
            _windFastL = _windFastL * aWind + nC * (1f - aWind);
            _windFastR = _windFastR * aWind + nD * (1f - aWind);
            float windBase = Mathf.Pow(Mathf.Clamp(speedFrac, 0f, 1.25f), 1.48f) * 0.082f +
                             _nitro * 0.040f +
                             (1f - grounded) * 0.030f * Mathf.Clamp(speedFrac + 0.18f, 0f, 1f);
            float windL = (_windFastL - _windSlowL * 1.22f) * windBase;
            float windR = (_windFastR - _windSlowR * 1.22f) * windBase;

            float tireL = 0f, tireR = 0f;
            if (slipAmt > 0.018f && speedFrac > 0.06f)
            {
                _tireLpL = _tireLpL * aTire + nB * (1f - aTire);
                _tireLpR = _tireLpR * aTire + nC * (1f - aTire);
                float slipFrac = Mathf.Clamp(slipAmt, 0f, 1.4f);
                float squealFreq = 430f + 185f * Mathf.Clamp(speedFrac, 0f, 1f) +
                                   26f * MathF.Sin((float)(_timeSeconds * 4.7));
                float sp = (float)(_timeSeconds * squealFreq * 2.0 * Math.PI);
                float squeal = MathF.Sin(sp + 1.1f * MathF.Sin(sp * 0.17f)) +
                               0.20f * MathF.Sin(sp * 2f + 0.6f);
                float squealAmt = slipFrac * (0.012f + 0.026f * Mathf.Clamp(speedFrac, 0f, 1f));
                float roadTireL = (_tireLpL * 0.90f + nA * 0.07f) * slipFrac * 0.040f;
                float roadTireR = (_tireLpR * 0.90f + nD * 0.07f) * slipFrac * 0.040f;
                tireL = roadTireL + squeal * squealAmt;
                tireR = roadTireR + squeal * squealAmt * 0.88f;
            }
            if (offroadAmt > 0.01f)
            {
                _rumbleLp = _rumbleLp * aRumble + nA * (1f - aRumble);
                float thumpFreq = 6.5f + speedFrac * 20f;
                _rumblePhase += thumpFreq * _invRate;
                if (_rumblePhase >= 1f) _rumblePhase -= 1f;
                float bump = MathF.Pow(Mathf.Max(0f, MathF.Sin(_rumblePhase * twoPi)), 5f);
                float rumble = (_rumbleLp * 1.55f + nD * 0.055f) * offroadAmt * (0.24f + bump * 0.40f);
                tireL += rumble;
                tireR += rumble * 0.96f;
            }

            float lobbyL = 0f, lobbyR = 0f;
            if (_lobbyMix > 0.002f)
            {
                _lobbyPhase += _invRate;
                double lt = _lobbyPhase;
                float lt32 = (float)lt;
                float chordMix = 0.5f + 0.5f * MathF.Sin(lt32 * 0.34f - 0.8f);
                float lfoA = 1f + 0.16f * MathF.Sin(lt32 * 0.61f);
                float lfoB = 1f + 0.14f * MathF.Sin(lt32 * 0.47f + 1.4f);
                float aL = MathF.Sin(lt32 * 110.03f * twoPi) * 0.18f +
                           MathF.Sin(lt32 * 164.81f * twoPi + 0.35f) * 0.24f +
                           MathF.Sin(lt32 * 220.08f * twoPi + 1.05f) * 0.34f +
                           MathF.Sin(lt32 * 329.63f * twoPi + 2.05f) * 0.32f +
                           MathF.Sin(lt32 * 440.12f * twoPi + 0.75f) * 0.24f +
                           MathF.Sin(lt32 * 554.37f * twoPi + 1.75f) * 0.10f +
                           MathF.Sin(lt32 * 659.26f * twoPi + 0.40f) * 0.06f;
                float aR = MathF.Sin(lt32 * 110.03f * twoPi) * 0.18f +
                           MathF.Sin(lt32 * 164.81f * twoPi + 0.35f) * 0.22f +
                           MathF.Sin(lt32 * 220.08f * twoPi + 1.05f) * 0.31f +
                           MathF.Sin(lt32 * 329.63f * twoPi + 2.05f) * 0.29f +
                           MathF.Sin(lt32 * 439.90f * twoPi + 1.12f) * 0.22f +
                           MathF.Sin(lt32 * 554.10f * twoPi + 2.15f) * 0.09f +
                           MathF.Sin(lt32 * 659.05f * twoPi + 0.85f) * 0.055f;
                float bL = MathF.Sin(lt32 * 87.31f * twoPi + 0.22f) * 0.15f +
                           MathF.Sin(lt32 * 130.81f * twoPi + 0.70f) * 0.26f +
                           MathF.Sin(lt32 * 174.61f * twoPi + 1.52f) * 0.32f +
                           MathF.Sin(lt32 * 261.63f * twoPi + 2.18f) * 0.35f +
                           MathF.Sin(lt32 * 349.23f * twoPi + 0.50f) * 0.26f +
                           MathF.Sin(lt32 * 440.18f * twoPi + 1.40f) * 0.16f +
                           MathF.Sin(lt32 * 523.25f * twoPi + 0.35f) * 0.09f;
                float bR = MathF.Sin(lt32 * 87.31f * twoPi + 0.22f) * 0.15f +
                           MathF.Sin(lt32 * 130.81f * twoPi + 0.70f) * 0.24f +
                           MathF.Sin(lt32 * 174.61f * twoPi + 1.52f) * 0.29f +
                           MathF.Sin(lt32 * 261.63f * twoPi + 2.18f) * 0.32f +
                           MathF.Sin(lt32 * 349.05f * twoPi + 0.90f) * 0.24f +
                           MathF.Sin(lt32 * 439.95f * twoPi + 1.85f) * 0.15f +
                           MathF.Sin(lt32 * 523.05f * twoPi + 0.85f) * 0.08f;
                float padL = (aL * lfoA * chordMix + bL * lfoB * (1f - chordMix)) * 0.108f;
                float padR = (aR * lfoA * chordMix + bR * lfoB * (1f - chordMix)) * 0.108f;
                float airL = (_noiseAirL * 0.28f + _noiseMidL * 0.10f + _windSlowL * 0.15f) * 0.11f;
                float airR = (_noiseAirR * 0.28f + _noiseMidR * 0.10f + _windSlowR * 0.15f) * 0.11f;
                lobbyL = padL + airL;
                lobbyR = padR + airR;
            }

            float eventL = 0f, eventR = 0f;
            if (_activeEvents > 0) RenderEvents(ref eventL, ref eventR, nA, nB);

            float left = (engineL + turboMono + nitroL + windL + tireL) * _raceMix + lobbyL * _lobbyMix + eventL;
            float right = (engineR + turboMono + nitroR + windR + tireR) * _raceMix + lobbyR * _lobbyMix + eventR;

            left = SoftClip(left);
            right = SoftClip(right);
            left *= _masterGain;
            right *= _masterGain;
            if (!float.IsFinite(left)) left = 0f;
            if (!float.IsFinite(right)) right = 0f;
            outL[offset + i] = Mathf.Clamp(left, -0.985f, 0.985f);
            outR[offset + i] = Mathf.Clamp(right, -0.985f, 0.985f);

            float m = (outL[offset + i] + outR[offset + i]) * 0.5f;
            blockSumSq += m * m;
            blockPeak = MathF.Max(blockPeak, MathF.Max(MathF.Abs(outL[offset + i]), MathF.Abs(outR[offset + i])));
        }

        float rms = MathF.Sqrt((float)(blockSumSq * invFrames));
        if (!float.IsFinite(rms)) rms = 0f;
        SmoothedRms = Mathf.Lerp(SmoothedRms, rms, 0.28f);
        _smoothedPeakHold = Mathf.Max(blockPeak, _smoothedPeakHold * 0.82f);
        SmoothedPeak = _smoothedPeakHold;
    }

    private static void ReadBankStereo(EngineLoopBank bank, int anchor, double cursor, float loadMix,
        out float l, out float r)
    {
        EngineLoopBank.ReadStereo(bank.OnL, bank.OnR, anchor, bank.Frames, cursor, out float onL, out float onR);
        EngineLoopBank.ReadStereo(bank.OffL, bank.OffR, anchor, bank.Frames, cursor, out float offL, out float offR);
        l = offL + (onL - offL) * loadMix;
        r = offR + (onR - offR) * loadMix;
    }

    private static float Smooth01(float x)
    {
        x = Mathf.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    private void SvfCoeffsAt(float hz, float q, out float a1, out float a2, out float a3)
    {
        float fc = Mathf.Clamp(hz, 24f, 0.44f * SampleRate);
        float g = MathF.Tan(MathF.PI * fc * _invRate);
        float k = 1f / Mathf.Max(0.4f, q);
        a1 = 1f / (1f + g * (g + k));
        a2 = g * a1;
        a3 = g * a2;
    }

    private static float SvfBand(float input, ref float ic1, ref float ic2, float a1, float a2, float a3)
    {
        float x = float.IsFinite(input) ? Mathf.Clamp(input, -8f, 8f) : 0f;
        float v3 = x - ic2;
        float v1 = a1 * ic1 + a2 * v3;
        float v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2f * v1 - ic1;
        ic2 = 2f * v2 - ic2;
        if (!float.IsFinite(ic1) || !float.IsFinite(ic2)) { ic1 = 0f; ic2 = 0f; return 0f; }
        return v1;
    }

    private static float SvfLowOnly(float input, ref float ic1, ref float ic2, float a1, float a2, float a3)
    {
        float x = float.IsFinite(input) ? Mathf.Clamp(input, -8f, 8f) : 0f;
        float v3 = x - ic2;
        float v1 = a1 * ic1 + a2 * v3;
        float v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2f * v1 - ic1;
        ic2 = 2f * v2 - ic2;
        if (!float.IsFinite(ic1) || !float.IsFinite(ic2)) { ic1 = 0f; ic2 = 0f; return 0f; }
        return v2;
    }

    private static float SvfBandLow(float input, ref float ic1, ref float ic2, float a1, float a2, float a3, out float low)
    {
        float x = float.IsFinite(input) ? Mathf.Clamp(input, -8f, 8f) : 0f;
        float v3 = x - ic2;
        float v1 = a1 * ic1 + a2 * v3;
        float v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2f * v1 - ic1;
        ic2 = 2f * v2 - ic2;
        if (!float.IsFinite(ic1) || !float.IsFinite(ic2))
        {
            ic1 = 0f;
            ic2 = 0f;
            low = 0f;
            return 0f;
        }
        low = v2;
        return v1;
    }

    private void RenderEvents(ref float outL, ref float outR, float noiseA, float noiseB)
    {
        float twoPi = 2f * MathF.PI;
        for (int i = 0; i < _events.Length; i++)
        {
            if (_events[i].Kind == SynthEventKind.None) continue;
            float t = _events[i].Time;
            float dur = _events[i].Duration;
            float s = _events[i].Strength;
            float mono = 0f;
            switch (_events[i].Kind)
            {
                case SynthEventKind.Checkpoint:
                {
                    float env1 = MathF.Min(1f, t * 90f) * MathF.Exp(-t * 7.6f);
                    float env2 = t > 0.085f ? MathF.Min(1f, (t - 0.085f) * 90f) * MathF.Exp(-(t - 0.085f) * 7.9f) : 0f;
                    float n1 = MathF.Sin(twoPi * 659.25f * t) + 0.16f * MathF.Sin(twoPi * 1977.75f * t);
                    float n2 = MathF.Sin(twoPi * 987.77f * (t - 0.085f)) + 0.14f * MathF.Sin(twoPi * 2963.31f * (t - 0.085f));
                    mono = (n1 * env1 * 0.65f + n2 * env2 * 0.58f) * 0.58f * s;
                    break;
                }
                case SynthEventKind.NitroIgnite:
                {
                    float env = MathF.Min(1f, t * 45f) * MathF.Exp(-t * 3.8f);
                    float phase = twoPi * (85f * t + 155f * (t - (1f - MathF.Exp(-6.5f * t)) / 6.5f));
                    float jet = noiseA * 0.28f + noiseB * 0.14f + MathF.Sin(phase) * 0.34f;
                    mono = jet * env * 0.76f * s;
                    break;
                }
                case SynthEventKind.Impact:
                {
                    float fast = MathF.Exp(-t * 36f);
                    float mid = MathF.Exp(-t * 12f);
                    float modes = MathF.Sin(twoPi * 196f * t) * 0.25f * MathF.Exp(-t * 17f) +
                                  MathF.Sin(twoPi * 352f * t + 0.5f) * 0.14f * MathF.Exp(-t * 22f) +
                                  MathF.Sin(twoPi * 610f * t + 0.9f) * 0.07f * MathF.Exp(-t * 29f);
                    mono = (noiseA * 0.42f * fast + MathF.Sin(twoPi * 62f * t) * mid * 0.68f + modes) *
                           0.68f * s * MathF.Min(1f, t * 120f);
                    break;
                }
                case SynthEventKind.UiClick:
                {
                    float env = MathF.Exp(-t * 58f);
                    mono = (MathF.Sin(twoPi * 587.33f * t) * 0.72f + noiseB * 0.10f) * env * 0.38f * s;
                    break;
                }
                case SynthEventKind.UiConfirm:
                {
                    float envA = MathF.Min(1f, t * 100f) * MathF.Exp(-t * 14f);
                    float envB = t > 0.075f ? MathF.Min(1f, (t - 0.075f) * 100f) * MathF.Exp(-(t - 0.075f) * 11f) : 0f;
                    float a = (MathF.Sin(twoPi * 523.25f * t) + 0.12f * MathF.Sin(twoPi * 1569.75f * t)) * envA * 0.64f;
                    float b = (MathF.Sin(twoPi * 783.99f * (t - 0.075f)) + 0.10f * MathF.Sin(twoPi * 2351.97f * (t - 0.075f))) * envB * 0.72f;
                    mono = (a + b) * 0.50f * s;
                    break;
                }
            }
            float pan = _events[i].Pan;
            float lg = MathF.Cos((pan + 1f) * 0.25f * MathF.PI);
            float rg = MathF.Sin((pan + 1f) * 0.25f * MathF.PI);
            outL += mono * lg;
            outR += mono * rg;
            _events[i].Time += _invRate;
            if (_events[i].Time >= dur)
            {
                _events[i].Kind = SynthEventKind.None;
                _events[i].Time = 0f;
                _activeEvents = Mathf.Max(0, _activeEvents - 1);
            }
        }
    }

    private static float SoftClip(float x)
    {
        if (!float.IsFinite(x)) return 0f;
        float ax = MathF.Abs(x);
        if (ax < 0.76f) return x;
        float sign = MathF.Sign(x);
        float over = ax - 0.76f;
        return sign * (0.76f + 0.222f * MathF.Tanh(over / 0.222f));
    }

    private float NextNoise()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return ((_rng & 0xFFFFFFu) / 8388607.5f) - 1f;
    }

    private float NextNoise01()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng & 0xFFFFFFu) / 16777215f;
    }

    public static SynthVehicleProfile ProfileFor(string vehicleId)
    {
        SynthVehicleProfile p = LegacySynthCore.ProfileFor(vehicleId);
        string id = (vehicleId ?? "").Trim().ToLowerInvariant();
        switch (id)
        {
            case "c7-grand-sport":
                p.VehicleId = id;
                p.Label = "6.2L V8 Cross-Plane GT";
                p.IdleRpm = 820f;
                p.RedlineRpm = 6800f;
                p.BassWeight = 0.98f;
                p.TurboAmount = 0f;
                p.ExhaustResHz = 74f;
                p.ExhaustQ = 1.28f;
                p.HeaderBrightness = 0.48f;
                p.IntakeGain = 0.47f;
                p.PulseDecay = 0.96f;
                p.StepDurations = new[] { 0.155f, 0.125f, 0.140f, 0.120f, 0.148f, 0.118f, 0.142f, 0.152f };
                p.StepStrengths = new[] { 1.00f, 0.86f, 0.97f, 0.84f, 0.95f, 0.88f, 0.98f, 0.82f };
                p.Warble = 0.075f;
                break;
            case "redwood-r5":
                p.ExhaustResHz = 132f;
                p.ExhaustQ = 1.68f;
                p.HeaderBrightness = 0.78f;
                p.IntakeGain = 0.44f;
                p.PulseDecay = 0.94f;
                p.StepDurations = new[] { 0.214f, 0.186f, 0.216f, 0.184f, 0.200f };
                p.StepStrengths = new[] { 1.00f, 0.84f, 0.98f, 0.80f, 0.62f };
                p.Warble = 0.13f;
                break;
            case "camaro-ls":
                p.ExhaustResHz = 66f;
                p.ExhaustQ = 1.34f;
                p.HeaderBrightness = 0.34f;
                p.IntakeGain = 0.32f;
                p.PulseDecay = 0.90f;
                p.StepDurations = new[] { 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f };
                p.StepStrengths = new[] { 1.00f, 0.93f, 0.98f, 0.91f, 0.96f, 0.92f };
                break;
            case "neon-rs":
                p.ExhaustResHz = 121f;
                p.ExhaustQ = 1.58f;
                p.HeaderBrightness = 0.70f;
                p.IntakeGain = 0.38f;
                p.PulseDecay = 1.00f;
                p.StepDurations = new[] { 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f, 1f / 6f };
                p.StepStrengths = new[] { 1.00f, 0.97f, 1.00f, 0.96f, 0.99f, 0.95f };
                break;
            case "mclaren-p1":
                p.VehicleId = id;
                p.Label = "3.8L Twin-Turbo V8 Hybrid";
                p.ExhaustResHz = 104f;
                p.ExhaustQ = 1.52f;
                p.HeaderBrightness = 0.74f;
                p.IntakeGain = 0.41f;
                p.PulseDecay = 0.98f;
                p.IdleRpm = 1020f;
                p.RedlineRpm = 8500f;
                p.TurboAmount = 0.92f;
                p.StepDurations = new[] { 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f };
                p.StepStrengths = new[] { 1.00f, 0.88f, 0.99f, 0.86f, 0.98f, 0.90f, 1.00f, 0.84f };
                p.Warble = 0.06f;
                break;
            default:
                p.ExhaustResHz = 89f;
                p.ExhaustQ = 1.44f;
                p.HeaderBrightness = 0.62f;
                p.IntakeGain = 0.36f;
                p.PulseDecay = 1.00f;
                p.StepDurations = new[] { 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f };
                p.StepStrengths = new[] { 1.00f, 0.93f, 0.99f, 0.89f, 0.97f, 0.91f, 0.99f, 0.87f };
                break;
        }
        return p;
    }
}
