using Godot;

namespace ApexOverflowNative;

/// <summary>
/// 场景可见层的单一策略源。近景负责触手可及的扫描资产，中景承接高模林带/岩体，
/// 远景用同一批扫描网格生成的 ≥1 万面几何 LOD MultiMesh 闭环；相邻层必须重叠，
/// 禁止低面替身、纸片树或靠单一可见距离硬切。
/// </summary>
public static class SceneLayerPolicy
{
    public const float NearEnd = 150f;
    public const float MidBegin = 110f;
    public const float MidEnd = 620f;
    public const float FarBegin = 330f;
    public const float FarEnd = 1800f;

    public const float MidChunkCell = 280f;
    public const float FarChunkCell = 520f;
    public const float ActorCell = 320f;

    public const float PreloadAhead = 1350f;
    public const float RetainBehind = 420f;
    public const float VisibilityRefreshDistance = 24f;
    public const float CameraRefreshDistance = 10f;
    public const float PrewarmMargin = 260f;
    public const float SpatialKeepRadius = 680f;

    public const float NearForwardCoverage = 0.30f;
    public const float MidForwardCoverage = 0.48f;
    public const float FarForwardCoverage = 0.62f;

    private static float DensityVisibilityScale => RenderQuality.IsMultiplayerLite ? 0.86f : 1f;

    public static float MidgroundVisibility(float authoredDistance)
        => Mathf.Clamp(authoredDistance * 0.90f * DensityVisibilityScale, 320f, 1000f);

    public static float MidgroundFade(float visibility)
        => Mathf.Clamp(visibility * 0.15f, 52f, 150f);

    public static float ActorVisibility(float authoredDistance)
        => Mathf.Clamp(authoredDistance * 0.78f * DensityVisibilityScale, 300f, 820f);

    public static float ActorFade(float visibility)
        => Mathf.Clamp(visibility * 0.15f, 36f, 120f);

    public static Aabb WorldBounds(GeometryInstance3D geometry)
    {
        if (geometry.HasMeta("apex_world_aabb"))
            return geometry.GetMeta("apex_world_aabb").AsAabb();
        Aabb custom = geometry.CustomAabb;
        if (custom.Size.LengthSquared() > 1e-4f)
            return geometry.GlobalTransform * custom;
        return geometry.GlobalTransform * geometry.GetAabb();
    }

    public static Vector3 GroundPointForFarShell(TrackRoute route, float rawS, int side, float lateral)
    {
        float s = route.WrapS(rawS);
        int index = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
        RouteSample sample = route.Samples[index];
        Vector3 point = sample.Pos + sample.Right * side * (route.HalfWidth + lateral);
        point.Y = -7.5f;
        return point;
    }
}
