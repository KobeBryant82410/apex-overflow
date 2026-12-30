using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ApexOverflowNative;

public sealed partial class SwissPerfSweep : Node3D
{
    public required TrackRoute Route { get; init; }
    public string TrackId { get; init; } = "";
    public string ReportPath { get; init; } = "";

    private const double FrameBudgetMs = 1000.0 / 60;
    private readonly record struct Frame(float Station, double Wall, double Gpu, double Cpu, double Setup,
        double Draws, double Primitives, double Objects);
    private readonly record struct Timing(int Count, double Avg, double P50, double P95, double P99, double Max, int Over)
    {
        public double OverPercent => Count > 0 ? 100.0 * Over / Count : 0;
    }
    private sealed record Result(double Fps, double Wall95, double Gpu95, double Draws, double Primitives,
        bool Passed, object Data);

    private static float Number(string key, float fallback) =>
        float.TryParse(OS.GetEnvironment("APEX_PERF_" + key), CultureInfo.InvariantCulture, out float value)
        && float.IsFinite(value) ? value : fallback;

    private List<float> Stations()
    {
        var stations = new List<float>();
        foreach (string value in OS.GetEnvironment("APEX_PERF_S").Split(',',
                     StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!float.TryParse(value, CultureInfo.InvariantCulture, out float station) || !float.IsFinite(station))
                throw new ArgumentException($"Invalid APEX_PERF_S station '{value}'");
            stations.Add(Route.WrapS(station));
        }
        if (stations.Count == 0)
            for (int index = 0; index < 8; index++) stations.Add(Route.WrapS(150f + Route.Length * index / 8f));
        return stations;
    }

    private static Timing Measure(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        if (sorted.Length == 0) return default;
        double Rank(double fraction) => sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
        return new(sorted.Length, sorted.Average(), Rank(.5), Rank(.95), Rank(.99), sorted[^1],
            sorted.Count(value => value > FrameBudgetMs));
    }

    private Result Summarize(float start, double distance, float speed, List<Frame> samples)
    {
        Timing wall = Measure(samples.Select(frame => frame.Wall));
        Timing gpu = Measure(samples.Select(frame => frame.Gpu).Where(value => value > 0 && double.IsFinite(value)));
        Timing cpu = Measure(samples.Select(frame => frame.Cpu));
        double avgDraws = samples.Average(frame => frame.Draws), maxDraws = samples.Max(frame => frame.Draws);
        double avgPrims = samples.Average(frame => frame.Primitives), maxPrims = samples.Max(frame => frame.Primitives);
        bool wallPass = wall.P95 <= FrameBudgetMs;
        bool? gpuPass = gpu.Count > samples.Count / 2 ? gpu.P95 <= FrameBudgetMs : null;
        if (gpuPass == null) GD.PushWarning($"[PerfSweep] Insufficient GPU timings ({gpu.Count}/{samples.Count}) at {start:F0}m");
        bool passed = wallPass && gpuPass != false;
        double fps = 1000 / wall.Avg;
        float end = samples[^1].Station;
        GD.Print($"[PerfSweep] track={TrackId} s={start:F0}-{end:F0} mode={(speed > 0 ? "drive" : "static")} " +
                 $"fpsAvg={fps:F1} wallP50={wall.P50:F2}ms wallP95={wall.P95:F2}ms wallP99={wall.P99:F2}ms " +
                 $"gpuP95={gpu.P95:F2}ms cpuRenderAvg={cpu.Avg:F2}ms draws={avgDraws:F0} prims={avgPrims / 1e6:F2}M " +
                 $"over60Wall={wall.OverPercent:F1}% pass60={passed}");
        return new(fps, wall.P95, gpu.P95, maxDraws, maxPrims, passed, new
        {
            track = TrackId, s_start = start, s_end = end, distance_m = distance, speed_kmh = speed, frames = samples.Count,
            wall_avg_ms = wall.Avg, wall_p50_ms = wall.P50, wall_p95_ms = wall.P95, wall_p99_ms = wall.P99, wall_max_ms = wall.Max,
            worst_wall_s = samples.MaxBy(frame => frame.Wall).Station, fps_avg = fps, fps_at_p95 = 1000 / wall.P95,
            gpu_valid_frames = gpu.Count, gpu_avg_ms = gpu.Avg, gpu_p50_ms = gpu.P50, gpu_p95_ms = gpu.P95,
            gpu_p99_ms = gpu.P99, gpu_max_ms = gpu.Max, fps_gpu_p95 = gpu.P95 > 0 ? 1000 / gpu.P95 : 0,
            cpu_render_avg_ms = cpu.Avg, cpu_render_p95_ms = cpu.P95, setup_avg_ms = samples.Average(frame => frame.Setup),
            draw_calls_avg = avgDraws, draw_calls_max = maxDraws, primitives_avg = avgPrims, primitives_max = maxPrims,
            objects_avg = samples.Average(frame => frame.Objects),
            over60_wall_frames = wall.Over, over60_wall_pct = wall.OverPercent,
            over60_gpu_frames = gpu.Over, over60_gpu_pct = gpu.OverPercent,
            pass_60fps_wall_p95 = wallPass, pass_60fps_gpu_p95 = gpuPass, pass_60fps = passed,
        });
    }

    public override void _Ready()
    {
        if (string.IsNullOrWhiteSpace(OS.GetEnvironment("APEX_PERF_SWEEP"))) return;
        ProcessPriority = 100;
        CallDeferred(MethodName.RunSweep);
    }

    private async void RunSweep()
    {
        var viewport = GetViewport();
        Rid viewportRid = viewport.GetViewportRid();
        var oldVsync = DisplayServer.WindowGetVsyncMode(0);
        int oldMaxFps = Engine.MaxFps;
        bool uncap = OS.GetEnvironment("APEX_PERF_VSYNC") == "0";
        int exitCode = 1;
        try
        {
            string path = OS.GetEnvironment("APEX_PERF_SWEEP").Trim();
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path = ReportPath;
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(Path.GetTempPath(), $"swiss_perf_{TrackId}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string captureDir = OS.GetEnvironment("APEX_PERF_CAPTURE_DIR").Trim();
            if (captureDir.Length > 0) Directory.CreateDirectory(captureDir);
            var stations = Stations();
            float speed = Math.Max(0, Number("SPEED_KMH", 150));
            double metresPerSecond = speed / 3.6;
            double span = Math.Max(1, Number("SPAN_M", 450));
            int warmup = Math.Clamp((int)Number("WARMUP", 40), 0, 10000);
            int frameCount = Math.Clamp((int)Number("FRAMES", 180), 1, 120000);
            float ahead = Number("LOOKAHEAD", 26), height = Number("CAM_HEIGHT", 2.35f), back = Number("CAM_BACK", 7.5f);
            if (uncap)
            {
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, 0);
                Engine.MaxFps = 0;
            }
            RenderingServer.ViewportSetMeasureRenderTime(viewportRid, true);
            for (int wait = 0; GetTree().Root.FindChild("PlayerVehicle", true, false) == null; wait++)
            {
                if (wait >= 900) throw new TimeoutException("PlayerVehicle did not load");
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            for (int settle = 0; settle < 20; settle++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var camera = new Camera3D { Name = "SwissPerfCamera", Near = .12f, Far = 7600f, Fov = 62f };
            AddChild(camera);
            void Pose(float station)
            {
                camera.GlobalPosition = Route.SamplePosition(station) + Vector3.Up * height - Route.SampleTangent(station) * back;
                camera.LookAt(Route.SamplePosition(station + ahead) + Vector3.Up * 1.1f, Vector3.Up);
                if (!camera.Current) camera.Current = true;
            }

            var layers = captureDir.Length > 0
                ? GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(layer => layer.Visible).ToArray()
                : Array.Empty<CanvasLayer>();
            var results = new List<Result>();
            ulong deadline = Time.GetTicksMsec() + 30000UL + (ulong)stations.Count * (ulong)(warmup + frameCount + 10) * 100UL;
            foreach (float start in stations)
            {
                for (int remaining = warmup; remaining >= 0; remaining--)
                {
                    Pose(start - (float)(remaining * metresPerSecond / 60));
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                }
                if (captureDir.Length > 0)
                {
                    try
                    {
                        foreach (var layer in layers) layer.Visible = false;
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = viewport.GetTexture().GetImage();
                        string file = Path.Combine(captureDir, $"{TrackId}_s{start:00000}_{(speed > 0 ? "drive" : "static")}.png");
                        Error error = image.SavePng(file);
                        if (error != Error.Ok) throw new IOException($"{file} {error}");
                    }
                    finally
                    {
                        foreach (var layer in layers) if (IsInstanceValid(layer)) layer.Visible = true;
                    }
                    for (int flush = 0; flush < 5; flush++)
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                }
                var samples = new List<Frame>(frameCount);
                ulong previous = Time.GetTicksUsec();
                double distance = 0, seconds = 1.0 / 60;
                while (samples.Count < frameCount && distance < span && Time.GetTicksMsec() < deadline)
                {
                    distance = Math.Min(span, distance + metresPerSecond * seconds);
                    float station = Route.WrapS(start + (float)distance);
                    Pose(station);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    ulong now = Time.GetTicksUsec();
                    seconds = (now - previous) / 1e6;
                    previous = now;
                    samples.Add(new(station, seconds * 1000, RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewportRid),
                        RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewportRid), RenderingServer.GetFrameSetupTimeCpu(),
                        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame),
                        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame),
                        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame)));
                }
                if (samples.Count > 0) results.Add(Summarize(start, distance, speed, samples));
                if (Time.GetTicksMsec() >= deadline) break;
            }
            bool complete = results.Count == stations.Count && Time.GetTicksMsec() < deadline;
            var summary = new
            {
                min_fps_avg = results.Select(result => result.Fps).DefaultIfEmpty().Min(),
                worst_wall_p95_ms = results.Select(result => result.Wall95).DefaultIfEmpty().Max(),
                worst_gpu_p95_ms = results.Select(result => result.Gpu95).DefaultIfEmpty().Max(),
                max_draw_calls = results.Select(result => result.Draws).DefaultIfEmpty().Max(),
                max_primitives = results.Select(result => result.Primitives).DefaultIfEmpty().Max(),
                all_pass_60fps = complete && results.All(result => result.Passed),
            };
            var report = new
            {
                track = TrackId, track_length = Route.Length, complete, generated_at = DateTimeOffset.UtcNow,
                adapter = RenderingServer.GetVideoAdapterName(), quality = RenderQuality.Mode.ToString(),
                width = viewport.GetVisibleRect().Size.X, height = viewport.GetVisibleRect().Size.Y,
                render_scale = viewport.Scaling3DScale, msaa = viewport.Msaa3D.ToString(),
                vsync_disabled = DisplayServer.WindowGetVsyncMode(0) == DisplayServer.VSyncMode.Disabled,
                max_fps = Engine.MaxFps, hud_hidden = false, percentiles = "nearest_rank", frame_budget_ms = FrameBudgetMs,
                warmup_frames = warmup, frame_limit = frameCount, span_m = span,
                stations = results.Select(result => result.Data), summary,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            if (!complete) throw new TimeoutException($"Partial report saved to {path}");
            GD.Print($"[PerfSweep] DONE report={path} stations={results.Count} worstWallP95={summary.worst_wall_p95_ms:F2}ms " +
                     $"worstGpuP95={summary.worst_gpu_p95_ms:F2}ms allPass60={summary.all_pass_60fps}");
            exitCode = 0;
        }
        catch (Exception error)
        {
            GD.PrintErr($"[PerfSweep] FAILED {error}");
        }
        finally
        {
            RenderingServer.ViewportSetMeasureRenderTime(viewportRid, false);
            if (uncap)
            {
                DisplayServer.WindowSetVsyncMode(oldVsync, 0);
                Engine.MaxFps = oldMaxFps;
            }
        }
        GetTree().Quit(exitCode);
    }
}
