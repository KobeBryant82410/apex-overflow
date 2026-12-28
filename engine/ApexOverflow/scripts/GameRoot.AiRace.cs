using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private readonly List<RaceOpponent> _aiCompanions = new();

    private int SoloOpponentCount => (_opponent == null ? 0 : 1) + _aiCompanions.Count;

    private RaceOpponent SoloOpponentAt(int index)
    {
        return index == 0 ? _opponent! : _aiCompanions[index - 1];
    }

    private void ClearRaceOpponents()
    {
        if (_opponent != null)
        {
            _opponent.QueueFree();
            _opponent = null;
        }
        foreach (RaceOpponent companion in _aiCompanions) companion.QueueFree();
        _aiCompanions.Clear();
    }

    private RaceOpponent AttachOpponent(TrackRoute route, VehicleDef vehicle, List<RouteObstacle> obstacles,
        float startS, string? driverName, float laneOffset, AiCompanionProfile? profile)
    {
        var opponent = new RaceOpponent(route, vehicle, _world!.Gates, obstacles, _world.JumpRamps,
            startS, driverName, laneOffset, profile, _world.SpeedPads);
        AddChild(opponent);
        float scale = RaceRules.FuelTankScale(_world.Def);
        opponent.Physics.SetFuelTankScale(scale, refuel: true);
        opponent.Physics.ResetAt(startS, refuel: true, laneOffset);
        return opponent;
    }

    private void BuildRaceOpponents(List<RouteObstacle> obstacles)
    {
        ClearRaceOpponents();
        float startS = _physics!.Proj.S;
        if (NetworkRacing)
        {
            VehicleDef vehicle = GameData.Vehicle(_networkRemoteVehicleId);
            _opponent = AttachOpponent(_world!.Route, vehicle, obstacles, startS,
                _network.IsHost ? "PLAYER 2" : "PLAYER 1", _network.IsHost ? -2.8f : 2.8f, null);
            return;
        }

        IReadOnlyList<AiCompanionEntrant> roster = AiCompanionRoster.Build(
            PlayerProfile.AiCompanionCount, _selectedVehicle.Id, _weatherVariant, _selectedTrack.Seed);
        for (int i = 0; i < roster.Count; i++)
        {
            AiCompanionEntrant entrant = roster[i];
            // 窄路上两车一排，第二排保留整车长度与转向余量。
            bool backRow = _selectedTrack.IsWorld && i > 0;
            float gridS = backRow ? Mathf.Max(0f, startS - 6f) : startS;
            float lane = backRow ? (i == 1 ? -VehiclePhysics.LaneOffset : VehiclePhysics.LaneOffset) : entrant.Profile.LaneOffset;
            RaceOpponent opponent = AttachOpponent(_world!.Route, entrant.Vehicle, obstacles, gridS,
                entrant.Profile.DriverName, lane, entrant.Profile);
            if (i == 0) _opponent = opponent;
            else _aiCompanions.Add(opponent);
        }
        if (roster.Count > 0)
            GD.Print($"[ApexNative] AI roster count={roster.Count} {AiCompanionRoster.Describe(roster)}");
        else
            GD.Print("[ApexNative] AI roster count=0 (solo time attack)");
    }

    private bool AdvanceSoloOpponents(float dt, float raceTime)
    {
        bool anyPrimaryFinished = false;
        for (int i = 0; i < SoloOpponentCount; i++)
        {
            RaceOpponent opponent = SoloOpponentAt(i);
            opponent.UpdateTraffic(_physics!, _opponent!, _aiCompanions);
            bool finished = opponent.Advance(dt, raceTime, _playerRaceS);
            if (!opponent.Finished && VehiclePhysics.ResolveVehicleCollision(_physics!, opponent.Physics))
                opponent.Visual.Sync(opponent.Physics, dt);
            if (finished && i == 0) anyPrimaryFinished = true;
        }
        for (int i = 0; i < SoloOpponentCount; i++)
        {
            RaceOpponent a = SoloOpponentAt(i);
            for (int j = i + 1; j < SoloOpponentCount; j++)
            {
                RaceOpponent b = SoloOpponentAt(j);
                if (a.Finished || b.Finished) continue;
                if (VehiclePhysics.ResolveVehicleCollision(a.Physics, b.Physics))
                {
                    a.Visual.Sync(a.Physics, dt);
                    b.Visual.Sync(b.Physics, dt);
                }
            }
        }
        return anyPrimaryFinished;
    }

    private string RaceOpponentSummary()
    {
        if (NetworkRacing)
        {
            if (_opponent == null) return "等待联机对手";
            return _opponent.Finished
                ? $"{OpponentDisplayName}  ·  {FormatTime(_opponent.FinishTime)}"
                : $"{OpponentDisplayName}  ·  进度 {_opponent.ProgressRatio * 100f:0.0}%";
        }
        if (SoloOpponentCount == 0) return "AI 陪跑已关闭  ·  单人计时";
        var lines = new List<string>();
        for (int i = 0; i < SoloOpponentCount; i++)
        {
            RaceOpponent opponent = SoloOpponentAt(i);
            string result = opponent.Finished ? FormatTime(opponent.FinishTime) : $"{opponent.ProgressRatio * 100f:0.0}%";
            lines.Add($"{opponent.DisplayName} {opponent.Physics.Def.ShortName}/{opponent.StrategyLabel}  {result}");
        }
        return string.Join("\n", lines);
    }
}
