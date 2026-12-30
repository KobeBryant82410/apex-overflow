namespace ApexOverflowNative;

/// <summary>
/// 跨车辆、AI 与联机同步共享的比赛规则常量。无尽模式的额外油量必须由所有权威与预测物理实例
/// 一致采用，否则客户端 HUD 与主机燃油状态会失配。
/// </summary>
public static class RaceRules
{
    public const float EndlessFuelMultiplier = 2f;
    public const int EndlessChapterCount = 9;

    public static float FuelTankScale(TrackDef track)
    {
        return track != null && track.IsEndless ? EndlessFuelMultiplier : 1f;
    }

    public static float FuelTankLiters(TrackDef track, VehicleDef vehicle)
    {
        return vehicle.TankLiters * FuelTankScale(track);
    }
}
