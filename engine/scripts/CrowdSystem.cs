using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// Microsoft Rocketbox 写实观众（MIT）与模块化看台。
/// 起点采用 5 排 × 10 列主看台；每个非起点检查点两侧各设 2 排 × 5 列小型看台。
/// 观众按组设置 170–230m 可见距离，兼顾远处门架氛围与运行开销。
/// </summary>
public static class CrowdSystem
{
    public const int StartRows = 5;
    public const int StartColumns = 10;
    public const int CheckpointRows = 2;
    public const int CheckpointColumns = 5;
    public const float StartVisibilityRange = 225f;
    public const float CheckpointVisibilityRange = 190f;

    private sealed class Variant
    {
        public string Id = "";
    }

    private sealed class BuildContext
    {
        public MeshBatch Body = new();
        public MeshBatch Trim = new();
        public MeshBatch Warm = new();
        public readonly Dictionary<TrackTheme, MeshBatch> Glow = new();
        public readonly Dictionary<TrackTheme, ThemeStyle> GlowStyles = new();
        public readonly HashSet<int> SeenVariants = new();
        public Node3D Root = null!;
        public int StartNominalSeats;
        public int CheckpointNominalSeats;
        public int CheckpointStandGroups;
    }

    private static readonly Variant[] Variants =
    {
        new() { Id = "Female_Adult_01" },
        new() { Id = "Female_Adult_03" },
        new() { Id = "Female_Adult_08" },
        new() { Id = "Female_Adult_12" },
        new() { Id = "Female_Adult_17" },
        new() { Id = "Female_Child_01" },
        new() { Id = "Male_Adult_01" },
        new() { Id = "Male_Adult_06" },
        new() { Id = "Male_Adult_09" },
        new() { Id = "Male_Adult_17" },
        new() { Id = "Male_Adult_20" },
        new() { Id = "Male_Child_01" },
    };

    public static int SpawnedCount { get; private set; }
    public static int SpawnedVariants { get; private set; }
    public static int SpawnedTriangles { get; private set; }

    /// <summary>保留原有起点观众入口：升级为 5×10 看台，不要求调用方先构造门架信息。</summary>
    public static Node3D Build(Node3D parent, TrackRoute route, ThemeStyle style)
        => BuildForGates(parent, route, style, Array.Empty<CheckpointGateInfo>(), null);

    /// <summary>
    /// 构建起点主看台与全部非起点检查点双侧小看台。gates 可包含起点与非起点门架；
    /// 若未提供起点信息则自动按 s=46m 生成。styleAt 可为无尽模式按弧长提供分章主题。
    /// </summary>
    public static Node3D BuildForGates(
        Node3D parent,
        TrackRoute route,
        ThemeStyle style,
        IReadOnlyList<CheckpointGateInfo>? gates,
        Func<float, ThemeStyle>? styleAt = null)
    {
        SpawnedCount = 0;
        SpawnedVariants = 0;
        SpawnedTriangles = 0;

        var root = new Node3D { Name = "RocketboxCrowd" };
        parent.AddChild(root);
        var ctx = new BuildContext { Root = root };

        CheckpointGateInfo? startInfo = null;
        var checkpoints = new List<CheckpointGateInfo>();
        if (gates != null)
        {
            for (int i = 0; i < gates.Count; i++)
            {
                var info = gates[i];
                if (info.IsStart)
                {
                    if (startInfo == null || info.Index < startInfo.Index) startInfo = info;
                }
                else
                {
                    checkpoints.Add(info);
                }
            }
        }
        startInfo ??= BuildSyntheticStartInfo(route, style);
        checkpoints.Sort((a, b) => a.S.CompareTo(b.S));

        ThemeStyle startStyle = ResolveStyle(startInfo, style, styleAt);
        StartStand(ctx, route, startStyle, startInfo);

        for (int i = 0; i < checkpoints.Count; i++)
        {
            var info = checkpoints[i];
            ThemeStyle gateStyle = ResolveStyle(info, style, styleAt);
            float visibility = Mathf.Clamp(
                CheckpointVisibilityRange + (info.Index % 4 - 1) * 7f,
                175f,
                212f);
            BuildStand(
                ctx,
                route,
                gateStyle,
                centerS: info.S,
                rows: CheckpointRows,
                columns: CheckpointColumns,
                frontLat: route.HalfWidth + 5.20f,
                rowStep: 1.10f,
                colStep: 2.10f,
                sideStagger: 0f,
                gateIndex: info.Index + 1,
                gateKey: $"CheckpointCrowd_G{info.Index:00}",
                isStart: false,
                seatSeed: route.Def.Seed ^ (info.Index * 104729),
                visibilityRange: visibility);
            ctx.CheckpointStandGroups += 2;
        }

        ctx.Body.Commit(root, "CrowdStandBodies", MeshBatch.VertexColorMaterial(0.79f, 0.04f));
        ctx.Trim.Commit(root, "CrowdStandFrames", MeshBatch.VertexColorMaterial(0.40f, 0.36f));
        ctx.Warm.Commit(root, "CrowdStandWarmLamps", MeshBatch.EmissiveMaterial(new Color("#ffd08a"), 1.5f), false);
        foreach (var pair in ctx.Glow)
        {
            ThemeStyle glowStyle = ctx.GlowStyles[pair.Key];
            pair.Value.Commit(root, $"CrowdStandGlow_{pair.Key}", MeshBatch.EmissiveMaterial(glowStyle.AccentA.Lerp(Colors.White, 0.10f), 2.25f), false);
        }

        GD.Print($"[CrowdSystem] gates={1 + checkpoints.Count} startSeats={ctx.StartNominalSeats} " +
                 $"checkpointStands={ctx.CheckpointStandGroups} checkpointSeats={ctx.CheckpointNominalSeats} " +
                 $"spawned={SpawnedCount} variants={SpawnedVariants} tris={SpawnedTriangles:N0} " +
                 $"ranges={StartVisibilityRange:0}m/{CheckpointVisibilityRange:0}m");
        return root;
    }

    private static CheckpointGateInfo BuildSyntheticStartInfo(TrackRoute route, ThemeStyle style)
    {
        const float s = 46f;
        var smp = route.Samples[Mathf.Clamp(Mathf.RoundToInt(route.WrapS(s) / route.Ds), 0, route.Samples.Length - 1)];
        float halfSpan = route.HalfWidth + 2.95f;
        Vector3 center = new(smp.Pos.X, smp.Pos.Y + 0.035f, smp.Pos.Z);
        TrackTheme theme = route.Def.IsEndless ? route.ThemeAt(s) : route.Def.Theme;
        if (theme == TrackTheme.Endless) theme = style.Theme == TrackTheme.Endless ? TrackTheme.Alpine : style.Theme;
        return new CheckpointGateInfo
        {
            S = s,
            HalfSpan = halfSpan,
            PostRadius = 0.5f,
            PostHeight = 9.8f,
            CenterLateral = 0f,
            ArchClearance = 8f,
            Center = center,
            LeftBase = center - smp.Right * halfSpan,
            RightBase = center + smp.Right * halfSpan,
            IsStart = true,
            Title = "START",
            Index = 0,
            Count = 1,
            Theme = theme,
            TangentYaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z),
        };
    }

    private static ThemeStyle ResolveStyle(CheckpointGateInfo info, ThemeStyle fallback, Func<float, ThemeStyle>? styleAt)
    {
        if (styleAt != null) return styleAt(info.S);
        if (info.Theme != TrackTheme.Endless)
            return fallback.Theme == info.Theme ? fallback : GameData.Style(info.Theme);
        return fallback;
    }

    private static void StartStand(BuildContext ctx, TrackRoute route, ThemeStyle style, CheckpointGateInfo startInfo)
    {
        const float rowStep = 1.10f;
        const float colStep = 2.14f;
        float frontLat = route.HalfWidth + 5.20f;
        float centerS = startInfo.S + 1.5f;
        BuildStand(
            ctx,
            route,
            style,
            centerS: centerS,
            rows: StartRows,
            columns: StartColumns,
            frontLat: frontLat,
            rowStep: rowStep,
            colStep: colStep,
            sideStagger: 0.65f,
            gateIndex: 0,
            gateKey: "StartCrowd",
            isStart: true,
            seatSeed: route.Def.Seed ^ 0x51A7,
            visibilityRange: StartVisibilityRange);

        // 起点看台后方的开放式灯柱，按真实地形高度落地。
        float backLat = frontLat + StartRows * rowStep + 1.17f;
        int[] poleCols = { 0, 2, 5, 7, 9 };
        for (int side = -1; side <= 1; side += 2)
        {
            for (int p = 0; p < poleCols.Length; p++)
            {
                int col = poleCols[p];
                float s = centerS + (col - (StartColumns - 1) * 0.5f) * colStep + side * 0.65f;
                int idx = Mathf.Clamp(Mathf.RoundToInt(route.WrapS(s) / route.Ds), 0, route.Samples.Length - 1);
                var smp = route.Samples[idx];
                Vector3 pos = smp.Pos + smp.Right * side * backLat;
                float groundY = TerrainSurfaceY(route, idx, side, backLat, style, smp.Pos.Y);
                pos.Y = groundY;
                float yaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z);

                ctx.Body.Box(pos + Vector3.Up * 0.05f, new Vector3(0.46f, 0.62f, 0.46f), new Color("#171b23"), yaw);
                ctx.Trim.Box(pos + Vector3.Up * 2.42f, new Vector3(0.15f, 5.28f, 0.15f), TrimFor(style.Theme), yaw);
                ctx.Trim.Box(pos + Vector3.Up * 3.12f, new Vector3(0.62f, 0.12f, 0.62f), TrimFor(style.Theme).Lightened(0.14f), yaw);
                ctx.Trim.Box(pos + Vector3.Up * 5.08f, new Vector3(0.82f, 0.15f, 0.82f), TrimFor(style.Theme).Darkened(0.12f), yaw);
                ctx.Warm.Box(pos + Vector3.Up * 4.98f, new Vector3(0.54f, 0.075f, 0.54f), Colors.White, yaw);
                GlowBatch(ctx, style).Box(pos + Vector3.Up * 5.18f, new Vector3(0.38f, 0.045f, 0.38f), Colors.White, yaw);
            }
        }
    }

    private static void BuildStand(
        BuildContext ctx,
        TrackRoute route,
        ThemeStyle style,
        float centerS,
        int rows,
        int columns,
        float frontLat,
        float rowStep,
        float colStep,
        float sideStagger,
        int gateIndex,
        string gateKey,
        bool isStart,
        int seatSeed,
        float visibilityRange)
    {
        int densityColumns = Mathf.Max(2, Mathf.FloorToInt(columns * RenderQuality.CrowdDensityScale));
        columns = Mathf.Min(columns, densityColumns);
        Color trim = TrimFor(style.Theme);
        for (int side = -1; side <= 1; side += 2)
        {
            var group = new Node3D
            {
                Name = $"{gateKey}_{(side < 0 ? "Left" : "Right")}",
            };
            ctx.Root.AddChild(group);

            for (int row = 0; row < rows; row++)
            {
                float tierRise = 0.40f + row * 0.50f;
                float lat = frontLat + rowStep * 0.5f + row * rowStep;
                for (int col = 0; col < columns; col++)
                {
                    float s = centerS + (col - (columns - 1) * 0.5f) * colStep + side * sideStagger;
                    int idx = Mathf.Clamp(Mathf.RoundToInt(route.WrapS(s) / route.Ds), 0, route.Samples.Length - 1);
                    RouteSample smp = route.Samples[idx];
                    Vector3 basePos = smp.Pos + smp.Right * side * lat;
                    basePos.Y = 0f;
                    float groundY = TerrainSurfaceY(route, idx, side, lat, style, smp.Pos.Y);
                    float tierTopY = groundY + tierRise;
                    float yaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z);
                    bool nominalSeat = true;

                    if (isStart)
                    {
                        ctx.StartNominalSeats++;
                        nominalSeat = PositiveMod(col * 7 + row * 5 + side * 3 + gateIndex * 11 + seatSeed, 15) != 0;
                    }
                    else
                    {
                        ctx.CheckpointNominalSeats++;
                        nominalSeat = PositiveMod(col * 5 + row * 3 + side * 2 + gateIndex * 7 + seatSeed, 11) != 0;
                    }

                    // 深色混凝土基座从平台顶一直落到地形以下，避免坡面或沙丘上悬空。
                    float foundationBottom = groundY - 0.95f;
                    float foundationTop = tierTopY - 0.065f;
                    float foundationH = Mathf.Max(0.12f, foundationTop - foundationBottom);
                    Vector3 foundationCenter = basePos + Vector3.Up * ((foundationBottom + foundationTop) * 0.5f);
                    ctx.Body.Box(foundationCenter, new Vector3(rowStep + 0.08f, foundationH, colStep + 0.035f), new Color("#17191f"), yaw);

                    // 实木板 / 复合步道面，顶面与观众脚底齐平。
                    Color wood = WoodFor(style.Theme, Hash01(seatSeed + row * 37 + col * 23 + side * 11));
                    Vector3 treadCenter = basePos + Vector3.Up * (tierTopY - 0.045f);
                    ctx.Body.Box(treadCenter, new Vector3(rowStep + 0.18f, 0.09f, colStep + 0.055f), wood, yaw);
                    ctx.Body.Box(treadCenter + Vector3.Up * 0.012f + smp.Tan * (colStep * 0.47f),
                        new Vector3(rowStep + 0.22f, 0.034f, 0.052f), wood.Darkened(0.25f), yaw);
                    ctx.Body.Box(treadCenter + Vector3.Up * 0.012f - smp.Tan * (colStep * 0.47f),
                        new Vector3(rowStep + 0.22f, 0.034f, 0.052f), wood.Darkened(0.25f), yaw);

                    // 前沿立面金属饰板与分段灯条。
                    Vector3 outDir = smp.Right * side;
                    Vector3 fascia = basePos - outDir * (rowStep * 0.5f + 0.075f) + Vector3.Up * (tierTopY - 0.34f);
                    ctx.Trim.Box(fascia, new Vector3(0.075f, 0.34f, colStep - 0.055f), trim, yaw);
                    ctx.Trim.Box(fascia - outDir * 0.043f + Vector3.Up * 0.10f, new Vector3(0.055f, 0.105f, colStep - 0.22f), new Color("#111825"), yaw);
                    GlowBatch(ctx, style).Box(fascia - outDir * 0.076f + Vector3.Up * 0.10f,
                        new Vector3(0.034f, 0.052f, colStep - 0.27f), Colors.White, yaw);

                    AddRail(ctx, smp, basePos, outDir, rowStep, colStep, tierTopY, col, columns, row, yaw, style, trim, isBack: false);
                    if (row == rows - 1)
                        AddRail(ctx, smp, basePos, outDir, rowStep, colStep, tierTopY, col, columns, row, yaw, style, trim, isBack: true);

                    if (!nominalSeat) continue;
                    int vi = Mathf.Abs(seatSeed + side * 7 + row * 11 + col * 5 + gateIndex * 13) % Variants.Length;
                    Variant variant = Variants[vi];
                    float yawJitter = (Hash01(seatSeed + col * 53 + row * 29 + side * 17) - 0.5f) * 0.16f;
                    if (TrySpawnAvatar(group, variant, basePos + Vector3.Up * tierTopY, smp.Tan, outDir, vi, yawJitter, ctx.SeenVariants))
                        SpawnedCount++;
                }
            }
            ApplyVisibilityRange(group, visibilityRange);
        }
    }

    private static void AddRail(
        BuildContext ctx,
        RouteSample smp,
        Vector3 basePos,
        Vector3 outDir,
        float rowStep,
        float colStep,
        float tierTopY,
        int col,
        int columns,
        int row,
        float yaw,
        ThemeStyle style,
        Color trim,
        bool isBack)
    {
        float edgeOffset = rowStep * 0.5f + 0.075f;
        Vector3 railBase = basePos + outDir * (isBack ? edgeOffset : -edgeOffset);
        float postZ = -colStep * 0.5f + 0.055f;
        float postHeight = 0.65f;
        Vector3 postCenter = railBase + smp.Tan * postZ + Vector3.Up * (tierTopY + postHeight * 0.5f - 0.01f);
        ctx.Trim.Box(postCenter, new Vector3(0.07f, postHeight, 0.07f), trim.Darkened(0.06f), yaw);
        if (col == columns - 1)
        {
            Vector3 endPost = railBase + smp.Tan * (colStep * 0.5f - 0.055f) + Vector3.Up * (tierTopY + postHeight * 0.5f - 0.01f);
            ctx.Trim.Box(endPost, new Vector3(0.07f, postHeight, 0.07f), trim.Darkened(0.06f), yaw);
        }
        ctx.Trim.Box(railBase + Vector3.Up * (tierTopY + 0.60f), new Vector3(0.085f, 0.085f, colStep + 0.02f), trim, yaw);
        ctx.Trim.Box(railBase + Vector3.Up * (tierTopY + 0.33f), new Vector3(0.045f, 0.045f, colStep), trim.Darkened(0.12f), yaw);
        float outwardSign = isBack ? 1f : -1f;
        Vector3 glowPos = railBase + outDir * (outwardSign * 0.075f) + Vector3.Up * (tierTopY + 0.54f);
        GlowBatch(ctx, style).Box(glowPos, new Vector3(0.036f, 0.052f, colStep - 0.16f), Colors.White, yaw);

        // 起点及检查点前排护栏上的主题横幅。
        if (!isBack && row == 0 && col % 2 == (columns % 2 == 0 ? 0 : 1))
        {
            Vector3 bannerPos = railBase - outDir * 0.062f + Vector3.Up * (tierTopY + 0.36f);
            Color banner = BannerFor(style.Theme, (col + (smp.Theme == TrackTheme.City ? 1 : 0)) & 1);
            ctx.Body.Box(bannerPos, new Vector3(0.042f, 0.29f, colStep - 0.25f), banner, yaw);
            ctx.Trim.Box(bannerPos + Vector3.Up * 0.16f, new Vector3(0.058f, 0.042f, colStep - 0.19f), trim.Lightened(0.15f), yaw);
            ctx.Trim.Box(bannerPos - Vector3.Up * 0.16f, new Vector3(0.058f, 0.042f, colStep - 0.19f), trim.Lightened(0.15f), yaw);
        }
    }

    private static MeshBatch GlowBatch(BuildContext ctx, ThemeStyle style)
    {
        if (!ctx.Glow.TryGetValue(style.Theme, out var batch))
        {
            batch = new MeshBatch();
            ctx.Glow[style.Theme] = batch;
            ctx.GlowStyles[style.Theme] = style;
        }
        return batch;
    }

    /// <summary>
    /// 与 RaceWorld.TerrainRiseAt 相同的路侧地形公式，用于让看台基础、观众脚底和灯柱准确落地。
    /// idx 为路线采样索引，lateral 为相对道路中心的绝对横向距离。
    /// </summary>
    private static float TerrainSurfaceY(TrackRoute route, int idx, int side, float lateral, ThemeStyle style, float roadY)
    {
        float halfW = route.HalfWidth;
        float beyond = Mathf.Max(0f, lateral - halfW);
        int n = route.Samples.Length;
        idx = ((idx % n) + n) % n;
        RouteSample smp = route.Samples[idx];
        float s = route.WrapS(idx * route.Ds);
        const float planeY = -7.5f;
        float f = Mathf.Clamp((beyond - 3.2f) / 92.8f, 0f, 1f);
        float ease = f * f * (3f - 2f * f);
        float drop = planeY + 0.06f - roadY;
        float envelope = Mathf.Sin(f * Mathf.Pi);
        float envelope2 = envelope * envelope;
        Vector3 p = smp.Pos + smp.Right * side * lateral;
        float noise = Mathf.Sin(p.X * 0.013f + p.Z * 0.007f) * 0.52f
                      + Mathf.Sin(p.Z * 0.021f - p.X * 0.004f) * 0.31f
                      + Mathf.Sin((p.X + p.Z) * 0.043f) * 0.17f;
        bool flat = style.Theme == TrackTheme.City;
        float rollAmp = flat ? 0.32f : 1.85f * style.TerrainDetail;
        float rise = drop * ease + envelope2 * noise * rollAmp;
        if (style.Theme == TrackTheme.Dune)
        {
            float dEnv = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((beyond - 9f) / 22f, 0f, 1f))
                         * Mathf.SmoothStep(0f, 1f, Mathf.Clamp((93f - beyond) / 26f, 0f, 1f));
            float phase = s * 0.052f + p.X * 0.0038f + p.Z * 0.0031f;
            float ridgeA = 0.5f + 0.5f * Mathf.Sin(phase);
            float ridgeB = 0.5f + 0.5f * Mathf.Sin(phase * 2.17f + 1.4f + beyond * 0.03f);
            rise += dEnv * (Mathf.Pow(ridgeA, 1.7f) * 5.4f + ridgeB * ridgeB * 1.5f) * (0.88f + 0.24f * style.TerrainDetail);
        }
        float standAlong = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((s - 22f) / 10f, 0f, 1f))
                           * Mathf.SmoothStep(0f, 1f, Mathf.Clamp((97f - s) / 12f, 0f, 1f));
        if (standAlong > 0.001f)
        {
            float wide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((beyond - 13f) / 18f, 0f, 1f));
            rise *= Mathf.Lerp(1f, wide, standAlong);
        }
        return roadY - 0.06f + rise;
    }

    private static Color WoodFor(TrackTheme theme, float variation)
    {
        return theme switch
        {
            TrackTheme.Alpine => new Color("#5a4638").Lightened(0.02f + variation * 0.11f),
            TrackTheme.Redwood => new Color("#68432a").Lightened(0.03f + variation * 0.10f),
            TrackTheme.Dune => new Color("#805535").Lightened(0.02f + variation * 0.12f),
            _ => new Color("#26354d").Lightened(0.02f + variation * 0.12f),
        };
    }

    private static Color TrimFor(TrackTheme theme)
    {
        return theme switch
        {
            TrackTheme.Alpine => new Color("#8095aa"),
            TrackTheme.Redwood => new Color("#9b7446"),
            TrackTheme.Dune => new Color("#b08a58"),
            _ => new Color("#687e9e"),
        };
    }

    private static Color BannerFor(TrackTheme theme, int parity)
    {
        return theme switch
        {
            TrackTheme.Alpine => parity == 0 ? new Color("#17364f") : new Color("#68462f"),
            TrackTheme.Redwood => parity == 0 ? new Color("#3b281c") : new Color("#273f2c"),
            TrackTheme.Dune => parity == 0 ? new Color("#623126") : new Color("#6c4728"),
            _ => parity == 0 ? new Color("#152540") : new Color("#3b1738"),
        };
    }

    private static int PositiveMod(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private static float Hash01(int v)
    {
        unchecked
        {
            uint x = (uint)v * 747796405u + 2891336453u;
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFFFFu) / 16777215f;
        }
    }

    private static void ApplyVisibilityRange(Node node, float visibilityEnd)
    {
        if (node is GeometryInstance3D gi)
        {
            gi.VisibilityRangeEnd = visibilityEnd;
            gi.VisibilityRangeEndMargin = 0f;
            gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            gi.ExtraCullMargin = 8f;
        }
        foreach (Node child in node.GetChildren()) ApplyVisibilityRange(child, visibilityEnd);
    }

    private static bool TrySpawnAvatar(
        Node3D root,
        Variant variant,
        Vector3 position,
        Vector3 tangent,
        Vector3 outward,
        int variantIndex,
        float yawJitter,
        HashSet<int> seenVariants)
    {
        string path = $"res://assets/crowd/baked/{variant.Id}.glb";
        var avatar = RuntimeAssets.Instantiate(path);
        if (avatar == null) return false;
        Aabb raw = RuntimeAssets.ComputeAabb(avatar);
        if (raw.Size.Y < 0.1f)
        {
            avatar.Free();
            return false;
        }
        // 烘焙资产已按真实米制输出（儿童约 1.43m、成人约 1.74–1.92m），保留天然身高差。
        Vector3 center = raw.Position + raw.Size * 0.5f;
        var holder = new Node3D { Name = $"Spectator_{variant.Id}", Position = position };
        // Rocketbox 资产在 glTF 中面向 +Z；让观众面向赛道内侧，并叠加极小朝向扰动。
        Vector3 look = -outward;
        look.Y = 0f;
        float yaw = Mathf.Atan2(look.X, look.Z) + yawJitter;
        holder.Rotation = new Vector3(0f, yaw, 0f);
        avatar.Position = new Vector3(-center.X, -raw.Position.Y, -center.Z);
        holder.AddChild(avatar);
        root.AddChild(holder);

        if (seenVariants.Add(variantIndex)) SpawnedVariants = seenVariants.Count;
        SpawnedTriangles += RuntimeAssets.CountTriangles(avatar);
        return true;
    }
}
