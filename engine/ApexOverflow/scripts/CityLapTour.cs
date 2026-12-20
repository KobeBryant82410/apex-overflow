using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

namespace ApexOverflowNative;

/// <summary>
/// 云湾都会全圈自动巡检：按弧长在整圈赛道等距机位渲染并落盘截图，
/// 仅由环境变量 APEX_CITY_TOUR_DIR 触发，用于逐段核对穿模与渲染层叠。
/// </summary>
public sealed partial class CityLapTour : Node3D
{
    public required TrackRoute Route { get; init; }
    public required string OutDir { get; init; }

    private int _steps = 24;
    private int _settleFrames = 3;

    public override void _Ready()
    {
        if (int.TryParse(OS.GetEnvironment("APEX_CITY_TOUR_STEPS"), out int parsed) && parsed >= 4)
            _steps = Math.Min(parsed, 120);
        if (int.TryParse(OS.GetEnvironment("APEX_CITY_TOUR_SETTLE"), out int settle) && settle >= 1)
            _settleFrames = Math.Min(settle, 8);
        CallDeferred(MethodName.RunTour);
    }

    private async void RunTour()
    {
        try
        {
            Directory.CreateDirectory(OutDir);
            var camera = new Camera3D
            {
                Name = "CityLapTourCamera",
                Near = 0.12f,
                Far = 7600f,
                Fov = 62f,
            };
            AddChild(camera);
            camera.Current = true;
            float offset = 120f;
            int count = Route.Samples.Length;
            for (int i = 0; i < _steps; i++)
            {
                float s = Route.WrapS(offset + Route.Length * i / _steps);
                int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, count - 1);
                RouteSample smp = Route.Samples[idx];
                Vector3 eye = smp.Pos + Vector3.Up * 2.55f - smp.Tan * 7.2f;
                Vector3 target = smp.Pos + smp.Tan * 24f + Vector3.Up * 1.15f;
                camera.GlobalPosition = eye;
                camera.LookAt(target, Vector3.Up);
                camera.Current = true;
                for (int f = 0; f < _settleFrames; f++)
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Image image = GetViewport().GetTexture().GetImage();
                string file = Path.Combine(OutDir, $"tour_{i:00}_s{s:00000}.png");
                Error err = image.SavePng(file);
                GD.Print($"[CityLapTour] shot={i + 1}/{_steps} s={s:0}m err={err} path={file}");
            }
            GD.Print($"[CityLapTour] DONE shots={_steps} dir={OutDir}");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CityLapTour] FAILED {ex}");
        }
        GetTree().Quit(0);
    }
}
