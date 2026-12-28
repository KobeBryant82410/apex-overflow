using Godot;
using System;
using System.IO;
using System.Text.Json;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    // Opt-in single-player QA. Keep the normal chase camera, simulation and race rules.
    private async void StartLapAudit()
    {
        string directory = OS.GetEnvironment("HORIZONS_LAP_DIR");
        if (string.IsNullOrWhiteSpace(directory) || !_autoDrive || NetworkRacing) return;
        var world = _world;
        var player = _physics;
        if (world == null || player == null) return;

        try
        {
            Directory.CreateDirectory(directory);
            using var log = new StreamWriter(Path.Combine(directory, "lap.jsonl")) { AutoFlush = true };
            void Record(string kind, object data)
            {
                log.WriteLine(JsonSerializer.Serialize(new
                {
                    kind, frame = _frameCounter, seconds = _raceTime, metres = _playerRaceS,
                    x = player.Position.X, y = player.Position.Y, z = player.Position.Z,
                    lateral = player.Proj.Lateral, speedKph = player.SpeedKph, gates = _nextGateIndex,
                    guardrails = player.GuardrailHits, vehicles = player.VehicleHits, obstacles = player.ObstacleHits,
                    data,
                }));
            }

            const int spacing = 250;
            float length = world.Route.Length;
            int nextStation = 0, shots = 0, gates = 0, hits = 0;
            float lastProgress = _playerRaceS, lastProgressTime = _raceTime;
            float maxLateral = 0;
            Record("start", new
            {
                track = world.Def.Id, layout = world.Def.Layout, seed = world.Def.Seed, length,
                vehicle = _selectedVehicle.Id, weather = _weatherVariant, spacing,
                scale = GetViewport().Scaling3DScale, simulationRate = _timeScale,
            });
            while (true)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!IsInsideTree() || _world != world || _physics != player) return;
                maxLateral = MathF.Max(maxLateral, MathF.Abs(player.Proj.Lateral));
                if (_playerRaceS > lastProgress + 5f)
                {
                    lastProgress = _playerRaceS;
                    lastProgressTime = _raceTime;
                }
                while (gates < _nextGateIndex)
                {
                    var gate = world.Gates[gates++];
                    Record("gate", new { number = gates, gate.Info.Title, gate.Info.S, gate.Passed });
                    GD.Print($"[LapAudit] gate={gates}/{world.Gates.Count} passed={gate.Passed} s={_playerRaceS:F1}m");
                }
                int contacts = player.GuardrailHits + player.VehicleHits + player.ObstacleHits;
                bool impact = contacts > hits;
                if (impact)
                {
                    Record("impact", new { count = contacts - hits, player.LastImpactLabel });
                    hits = contacts;
                }

                bool finished = _screen == RootScreen.Results;
                bool stalled = _raceTime - lastProgressTime > 45f || _playerRaceS > length + 100f;
                bool station = _playerRaceS >= nextStation && nextStation < length;
                if (station || impact || finished || stalled)
                {
                    using var image = GetViewport().GetTexture().GetImage();
                    string name = $"{shots:D3}_s{Mathf.RoundToInt(_playerRaceS):D5}.png";
                    Error error = image.SavePng(Path.Combine(directory, name));
                    if (error != Error.Ok) throw new IOException($"{name} {error}");
                    Record("shot", new { name, width = image.GetWidth(), height = image.GetHeight(), station });
                    shots++;
                    if (station) nextStation += spacing;
                }
                if (!finished && !stalled) continue;

                int passed = world.Gates.FindAll(gate => gate.Passed).Count;
                bool complete = finished && !player.FuelEmpty && passed == world.Gates.Count &&
                    _playerRaceS >= length - 2f && nextStation >= length;
                Record("result", new { complete, stalled, passed, shots, maxLateral, player.Fuel, player.TotalDistance });
                GD.Print($"[LapAudit] RESULT {(complete ? "PASS" : "FAIL")} gates={passed}/{world.Gates.Count} " +
                    $"shots={shots} s={_playerRaceS:F1}/{length:F1}m t={_raceTime:F1}s " +
                    $"guardrails={player.GuardrailHits} vehicles={player.VehicleHits} obstacles={player.ObstacleHits}");
                GetTree().Quit(complete ? 0 : 1);
                return;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"[LapAudit] FAILED {e}");
            GetTree().Quit(1);
        }
    }
}
