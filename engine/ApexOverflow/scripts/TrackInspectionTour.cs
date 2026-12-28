using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ApexOverflowNative;

/// <summary>
/// 全赛道多机位巡检器：沿整圈按等距站点切换追尾、高位、左路肩、右路肩四种机位，
/// 仅由环境变量 APEX_TRACK_TOUR_DIR 触发，用于逐图核对穿模、压路与渲染层叠。
/// </summary>
public sealed partial class TrackInspectionTour : Node3D
{
    public required TrackRoute Route { get; init; }
    public required string OutDir { get; init; }
    public string Prefix { get; init; } = "track";

    private int _steps = 12;
    private int _settleFrames = 2;
    private string[] _modes = { "chase", "elevated", "left", "right" };

    private static readonly string[] KnownModes = { "chase", "elevated", "left", "right", "overhead" };

    public override void _Ready()
    {
        if (int.TryParse(OS.GetEnvironment("APEX_TRACK_TOUR_STEPS"), out int parsed) && parsed >= 4)
            _steps = Math.Min(parsed, 96);
        if (int.TryParse(OS.GetEnvironment("APEX_TRACK_TOUR_SETTLE"), out int settle) && settle >= 1)
            _settleFrames = Math.Min(settle, 6);

        string requested = OS.GetEnvironment("APEX_TRACK_TOUR_MODES").Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(requested))
        {
            var modes = new List<string>();
            foreach (string raw in requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                foreach (string known in KnownModes)
                {
                    if (raw == known && !modes.Contains(known))
                    {
                        modes.Add(known);
                        break;
                    }
                }
            }
            if (modes.Count > 0) _modes = modes.ToArray();
        }
        CallDeferred(MethodName.RunTour);
    }

    private async void RunTour()
    {
        try
        {
            Directory.CreateDirectory(OutDir);
            var camera = new Camera3D
            {
                Name = "TrackInspectionTourCamera",
                Near = 0.1f,
                Far = 7600f,
                Fov = 62f,
            };
            AddChild(camera);
            Node? root = GetParent()?.GetParent();
            if (root != null)
            {
                int guard = 0;
                while (root.GetNodeOrNull("PlayerVehicle") == null && guard++ < 900)
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                for (int frame = 0; frame < 20; frame++)
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            camera.Current = true;
            var hongKong = GetParent().GetNodeOrNull<HongKongScenery>("HongKongOpen3Dhk");

            int count = Route.Samples.Length;
            var stations=new List<float>();
            foreach(var value in OS.GetEnvironment("APEX_TRACK_TOUR_STATIONS").Split(','))
                if(float.TryParse(value,System.Globalization.CultureInfo.InvariantCulture,out float m) && float.IsFinite(m))stations.Add(m);
            if(stations.Count>0)_steps=stations.Count;
            int total = _steps * _modes.Length;
            int shot = 0;
            for (int i = 0; i < _steps; i++)
            {
                float s = Route.WrapS(stations.Count>0?stations[i]:Route.Length * (i + 0.5f) / _steps);
                RouteSample p = SampleAt(s, count);
                foreach (string mode in _modes)
                {
                    Pose(camera, p, s, mode, count);
                    camera.Current = true;
                    for (int f = 0; f < _settleFrames; f++)
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (hongKong != null)
                    {
                        ulong deadline = Time.GetTicksMsec() + 2800;
                        while (!hongKong.Settled && Time.GetTicksMsec() < deadline)
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        if (!hongKong.Settled) GD.PushWarning($"[TrackInspectionTour] scenery still loading at {s:F0}m");
                    }
                    Image image = GetViewport().GetTexture().GetImage();
                    string file = Path.Combine(OutDir, $"{Prefix}_{i:00}_s{s:00000}_{mode}.png");
                    Error err = image.SavePng(file);
                    shot++;
                    GD.Print($"[TrackInspectionTour] shot={shot}/{total} s={s:0}m mode={mode} err={err} path={file}");
                }
            }
            GD.Print($"[TrackInspectionTour] DONE shots={total} prefix={Prefix} dir={OutDir}");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[TrackInspectionTour] FAILED {ex}");
        }
        GetTree().Quit(0);
    }

    private RouteSample SampleAt(float s, int count)
    {
        float wrapped = Route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(wrapped / Route.Ds), 0, count - 1);
        return Route.Samples[idx];
    }

    private void Pose(Camera3D camera, RouteSample p, float s, string mode, int count)
    {
        const float up = 1f;
        Vector3 right = new(p.Right.X, 0f, p.Right.Z);
        right = right.LengthSquared() > 1e-8f ? right.Normalized() : Vector3.Right;
        Vector3 eye, target;
        switch (mode)
        {
            case "elevated":
                camera.Fov = 58f;
                eye = p.Pos - p.Tan * 9.5f + Vector3.Up * 8.3f;
                target = SampleAt(s + 18f, count).Pos + Vector3.Up * 0.55f;
                break;
            case "left":
                camera.Fov = 64f;
                eye = p.Pos + right * (Route.HalfWidth * 0.55f) - p.Tan * 2.2f + Vector3.Up * 2.25f;
                RouteSample aheadLeft = SampleAt(s + 16f, count);
                target = aheadLeft.Pos - aheadLeft.Right * (Route.HalfWidth - 0.5f) + Vector3.Up * 0.45f;
                break;
            case "right":
                camera.Fov = 64f;
                eye = p.Pos - right * (Route.HalfWidth * 0.55f) - p.Tan * 2.2f + Vector3.Up * 2.25f;
                RouteSample aheadRight = SampleAt(s + 16f, count);
                target = aheadRight.Pos + aheadRight.Right * (Route.HalfWidth - 0.5f) + Vector3.Up * 0.45f;
                break;
            case "overhead":
                camera.Fov = 55f;
                eye = p.Pos - p.Tan * 2.5f + Vector3.Up * 25f * up;
                target = SampleAt(s + 2.5f, count).Pos + Vector3.Up * 0.2f;
                break;
            default:
                camera.Fov = 62f;
                eye = p.Pos + Vector3.Up * 2.55f - p.Tan * 7.2f;
                target = SampleAt(s + 24f, count).Pos + Vector3.Up * 1.15f;
                break;
        }
        camera.GlobalPosition = eye;
        camera.LookAt(target, Vector3.Up);
    }
}
