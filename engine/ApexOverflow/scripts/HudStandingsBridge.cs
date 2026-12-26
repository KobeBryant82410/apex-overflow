using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private void UpdateLiveStandingsUi(float routeLength)
    {
        if (_hudStandings == null) return;
        float safeLength = Mathf.Max(1f, routeLength);
        var rows = new List<HudStandingRow>(4)
        {
            new()
            {
                Name = _selectedVehicle.ShortName,
                Detail = $"{Mathf.Clamp(_playerRaceS / safeLength, 0f, 1f) * 100f:0}%",
                IsPlayer = true,
                Finished = false,
                RaceS = _playerRaceS,
                FinishTime = 0f,
                Accent = _world?.CurrentStyle.AccentA ?? _accentA,
            },
        };

        int opponentCount = NetworkRacing ? (_opponent == null ? 0 : 1) : SoloOpponentCount;
        for (int i = 0; i < opponentCount; i++)
        {
            RaceOpponent opponent = NetworkRacing ? _opponent! : SoloOpponentAt(i);
            rows.Add(new HudStandingRow
            {
                Name = opponent.Physics.Def.ShortName,
                Detail = $"{Mathf.Clamp(opponent.ProgressRatio, 0f, 1f) * 100f:0}%",
                IsPlayer = false,
                Finished = opponent.Finished,
                RaceS = opponent.RaceS,
                FinishTime = opponent.FinishTime,
                Accent = new Color("#8ea7c8"),
            });
        }

        static int CompareRank(HudStandingRow a, HudStandingRow b)
        {
            if (a.Finished != b.Finished) return a.Finished ? -1 : 1;
            if (a.Finished)
            {
                int timeOrder = a.FinishTime.CompareTo(b.FinishTime);
                if (timeOrder != 0) return timeOrder;
            }
            else
            {
                int progressOrder = b.RaceS.CompareTo(a.RaceS);
                if (progressOrder != 0) return progressOrder;
            }
            if (a.IsPlayer != b.IsPlayer) return a.IsPlayer ? -1 : 1;
            return string.CompareOrdinal(a.Name, b.Name);
        }

        rows.Sort(CompareRank);
        float leaderRaceS = rows.Count > 0 ? rows[0].RaceS : 0f;
        for (int i = 0; i < rows.Count; i++)
            rows[i].GapMeters = Mathf.Max(0f, leaderRaceS - rows[i].RaceS);
        int playerRank = 1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].IsPlayer)
            {
                playerRank = i + 1;
                break;
            }
        }
        _hudStandings.SetStandings(rows, playerRank, _world?.CurrentStyle.AccentA ?? _accentA);
    }
}
