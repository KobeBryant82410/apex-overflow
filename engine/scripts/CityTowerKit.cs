using Godot;
using System;

namespace ApexOverflowNative;

public static class CityTowerKit
{
    public const int ArchetypeCount = 8;
    public static readonly string[] Archetypes =
    {
        "tall", "mid", "low", "terraces", "cantilever", "slab", "twin", "spire",
    };

    public sealed class Batches
    {
        public readonly MeshBatch Body = new();
        public readonly MeshBatch Warm = new();
        public readonly MeshBatch WarmDim = new();
        public readonly MeshBatch Cool = new();
        public readonly MeshBatch CoolDim = new();
        public readonly MeshBatch NeonA = new();
        public readonly MeshBatch NeonB = new();
        public readonly MeshBatch Furniture = new();

        public void Commit(Node parent, int zone, ThemeStyle st, bool castShadow = true,
            bool daylight = false, float visibilityEnd = 0f)
        {
            MeshInstance3D body = Body.Commit(parent, $"CityTowerBodies_{zone}",
                MeshBatch.VertexColorMaterial(daylight ? 0.70f : 0.37f, daylight ? 0.04f : 0.42f), castShadow);
            MeshInstance3D warm = Warm.Commit(parent, $"CityWindowsWarm_{zone}",
                MeshBatch.EmissiveMaterial(st.WindowWarm, daylight ? 0.06f : 1.90f), false);
            MeshInstance3D warmDim = WarmDim.Commit(parent, $"CityWindowsWarmDim_{zone}",
                MeshBatch.EmissiveMaterial(st.WindowWarm, daylight ? 0.025f : 0.95f), false);
            MeshInstance3D cool = Cool.Commit(parent, $"CityWindowsCool_{zone}",
                MeshBatch.EmissiveMaterial(st.WindowCool, daylight ? 0.08f : 2.20f), false);
            MeshInstance3D coolDim = CoolDim.Commit(parent, $"CityWindowsCoolDim_{zone}",
                MeshBatch.EmissiveMaterial(st.WindowCool, daylight ? 0.035f : 1.10f), false);
            MeshInstance3D accentA = NeonA.Commit(parent, $"CityArchitecturalWarm_{zone}",
                daylight ? MeshBatch.SolidMaterial(new Color("#b8ac98"), 0.58f, 0.12f)
                    : MeshBatch.EmissiveMaterial(new Color("#efc384"), 1.08f), false);
            MeshInstance3D accentB = NeonB.Commit(parent, $"CityArchitecturalCool_{zone}",
                daylight ? MeshBatch.SolidMaterial(new Color("#9fadb4"), 0.56f, 0.16f)
                    : MeshBatch.EmissiveMaterial(new Color("#c7dbe3"), 1.00f), false);
            MeshInstance3D furniture = Furniture.Commit(parent, $"CityRoadFurniture_{zone}",
                MeshBatch.VertexColorMaterial(0.5f, 0.42f), castShadow);
            if (visibilityEnd > 0f)
            {
                MeshInstance3D[] nodes =
                {
                    body, warm, warmDim, cool, coolDim, accentA, accentB, furniture,
                };
                foreach (MeshInstance3D node in nodes)
                {
                    node.VisibilityRangeEnd = visibilityEnd;
                    node.VisibilityRangeEndMargin = 48f;
                    node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
                }
            }
        }
    }

    private readonly struct Site
    {
        public readonly Vector3 BasePos;
        public readonly Vector3 LocalX;
        public readonly Vector3 LocalZ;
        public readonly float Yaw;

        public Site(Vector3 basePos, float yaw)
        {
            BasePos = basePos;
            Yaw = yaw;
            LocalX = new Vector3(Mathf.Cos(yaw), 0f, -Mathf.Sin(yaw));
            LocalZ = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
        }

        public Vector3 P(float x, float y, float z)
            => new(BasePos.X + LocalX.X * x + LocalZ.X * z, BasePos.Y + y, BasePos.Z + LocalX.Z * x + LocalZ.Z * z);

        public void Box(MeshBatch batch, float x, float y, float z, float sx, float sy, float sz, Color color)
            => batch.Box(P(x, y, z), new Vector3(sx, sy, sz), color, Yaw);
    }

    private readonly struct TierSpec
    {
        public readonly float W;
        public readonly float D;
        public readonly float H;
        public readonly float Cx;
        public readonly float Cz;
        public readonly int Style;

        public TierSpec(float w, float d, float h, float cx = 0f, float cz = 0f, int style = 0)
        {
            W = w;
            D = d;
            H = h;
            Cx = cx;
            Cz = cz;
            Style = style;
        }
    }

    public static void Build(Batches b, Vector3 basePos, float w, float d, float h, float yaw,
        System.Random rng, ThemeStyle st, int index)
    {
        var site = new Site(basePos, yaw);
        int archetype = ((index % ArchetypeCount) + ArchetypeCount) % ArchetypeCount;
        bool preferWarm = rng.NextDouble() > 0.42;
        Color baseCol = st.BuildingBody
            .Lightened(0.09f + (float)rng.NextDouble() * 0.16f)
            .Lerp(new Color("#46576a"), (float)rng.NextDouble() * 0.24f);
        if (index % 7 == 0) baseCol = baseCol.Lerp(new Color("#7c5d4d"), 0.30f);
        else if (index % 11 == 0) baseCol = baseCol.Lerp(new Color("#8b8779"), 0.26f);
        bool accentA = index % 2 == 0;
        MeshBatch accent = accentA ? b.NeonA : b.NeonB;
        Color accentColor = accentA ? new Color("#b98855") : new Color("#7f9da8");

        float targetH = h;
        if (archetype == 2) targetH = Mathf.Max(30f, h * 0.64f);
        else if (archetype == 7) targetH = h * 1.16f;
        else if (archetype == 6) targetH = h * 1.08f;
        else if (archetype == 0) targetH = h * 1.04f;
        else if (archetype == 5) targetH = h * 0.98f;

        float startY = AddPodium(b, site, w, d, targetH, rng, baseCol, preferWarm, accent, index);
        float span = Mathf.Max(24f, targetH - startY);
        float y = startY;

        switch (archetype)
        {
            case 0:
            {
                float W = w * 0.94f, D = d * 0.94f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.56f, 0, 0, 0), y, baseCol, rng, preferWarm, accent, true, true, index);
                float y2 = AddTier(b, site, new TierSpec(W * 0.80f, D * 0.80f, span * 0.25f, 0, 0, 0), y1, baseCol.Lightened(0.035f), rng, preferWarm, accent, true, true, index + 1);
                float y3 = AddTier(b, site, new TierSpec(W * 0.58f, D * 0.58f, span * 0.13f, 0, 0, 2), y2, baseCol.Lightened(0.07f), rng, preferWarm, accent, true, true, index + 2);
                AddRoof(b, site, y3, W * 0.58f, D * 0.58f, 0f, 0f, rng, baseCol.Lightened(0.09f), accent, accentColor, 0, span);
                break;
            }
            case 1:
            {
                float W = w * 0.98f, D = d * 0.98f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.58f, 0, 0, 0), y, baseCol, rng, preferWarm, accent, index % 3 != 1, true, index);
                float y2 = AddTier(b, site, new TierSpec(W * 0.78f, D * 0.78f, span * 0.25f, 1.1f, 0f, 0), y1, baseCol.Lightened(0.04f), rng, preferWarm, accent, true, true, index + 1);
                float y3 = AddTier(b, site, new TierSpec(W * 0.56f, D * 0.56f, span * 0.09f, 1.1f, 0f, 1), y2, baseCol.Lightened(0.08f), rng, preferWarm, accent, false, true, index + 2);
                AddRoof(b, site, y3, W * 0.56f, D * 0.56f, 1.1f, 0f, rng, baseCol.Lightened(0.10f), accent, accentColor, 1, span);
                if (index % 4 != 0) AddBanner(b, site, span, W, D, startY, 1.1f, 0f, rng, accent);
                break;
            }
            case 2:
            {
                float W = w * 1.08f, D = d * 1.03f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.72f, 0, 0, 1), y, baseCol, rng, preferWarm, accent, false, true, index);
                float y2 = AddTier(b, site, new TierSpec(W * 0.84f, D * 0.84f, span * 0.28f, 0, 0, 1), y1, baseCol.Lightened(0.05f), rng, preferWarm, accent, true, true, index + 1);
                AddRoof(b, site, y2, W * 0.84f, D * 0.84f, 0f, 0f, rng, baseCol.Lightened(0.09f), accent, accentColor, 2, span);
                break;
            }
            case 3:
            {
                float W = w * 0.98f, D = d * 0.98f;
                float[] heights = { 0.42f, 0.25f, 0.17f, 0.12f };
                float[] scales = { 1f, 0.85f, 0.70f, 0.56f };
                float cy = y;
                float lastW = W, lastD = D;
                for (int tier = 0; tier < heights.Length; tier++)
                {
                    float tw = W * scales[tier], td = D * scales[tier];
                    float th = span * heights[tier];
                    cy = AddTier(b, site, new TierSpec(tw, td, th, 0, 0, tier == 3 ? 2 : 0), cy,
                        baseCol.Lightened(tier * 0.035f), rng, preferWarm, accent, false, true, index + tier);
                    lastW = tw;
                    lastD = td;
                    float railY = cy + 0.46f;
                    accent.Box(site.P(0f, railY, td * 0.5f + 0.42f), new Vector3(tw + 0.82f, 0.12f, 0.13f), Colors.White, yaw);
                    accent.Box(site.P(0f, railY, -td * 0.5f - 0.42f), new Vector3(tw + 0.82f, 0.12f, 0.13f), Colors.White, yaw);
                    if (tier < heights.Length - 1)
                    {
                        site.Box(b.Body, 0f, cy + 0.68f, td * 0.26f, tw * 0.24f, 0.52f, td * 0.12f, baseCol.Darkened(0.12f));
                        site.Box(b.Body, 0f, cy + 0.68f, -td * 0.26f, tw * 0.24f, 0.52f, td * 0.12f, baseCol.Darkened(0.12f));
                    }
                }
                AddRoof(b, site, cy, lastW, lastD, 0f, 0f, rng, baseCol.Lightened(0.10f), accent, accentColor, 3, span);
                break;
            }
            case 4:
            {
                float W = w * 0.76f, D = d * 0.86f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.42f, 0, 0, 0), y, baseCol.Darkened(0.04f), rng, preferWarm, accent, true, true, index);
                float overX = w * 0.13f;
                float y2 = AddTier(b, site, new TierSpec(w * 1.02f, d * 1.02f, span * 0.38f, overX, 0, 2), y1, baseCol.Lightened(0.03f), rng, preferWarm, accent, true, true, index + 1);
                for (int brace = -1; brace <= 1; brace++)
                {
                    site.Box(b.Body, w * 0.44f, y1 - 0.35f, brace * d * 0.30f, w * 0.34f, 0.58f, 0.42f, baseCol.Lightened(0.13f));
                }
                float y3 = AddTier(b, site, new TierSpec(w * 0.68f, d * 0.72f, span * 0.14f, overX, 0, 0), y2, baseCol.Lightened(0.07f), rng, preferWarm, accent, true, true, index + 2);
                AddRoof(b, site, y3, w * 0.68f, d * 0.72f, overX, 0f, rng, baseCol.Lightened(0.09f), accent, accentColor, 4, span);
                break;
            }
            case 5:
            {
                float W = w * 1.10f, D = d * 0.68f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.77f, 0, 0, 2), y, baseCol, rng, preferWarm, accent, false, true, index);
                float y2 = AddTier(b, site, new TierSpec(W * 0.78f, D * 0.82f, span * 0.14f, 0, 0, 1), y1, baseCol.Lightened(0.05f), rng, preferWarm, accent, false, true, index + 1);
                float ribTop = y2 + 3.8f + (float)rng.NextDouble() * 2.4f;
                float ribBottom = y - 0.25f;
                int ribs = 5;
                for (int r = 0; r < ribs; r++)
                {
                    float rx = (r + 0.5f - ribs * 0.5f) * (W / ribs);
                    float rw = r == 0 || r == ribs - 1 ? 0.56f : 0.40f;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        site.Box(b.Body, rx, (ribBottom + ribTop) * 0.5f, side * (D * 0.5f + 0.26f),
                            rw, ribTop - ribBottom, 0.62f, baseCol.Lightened(0.18f));
                    }
                }
                site.Box(b.Body, 0f, y2 + 0.75f, 0f, W + 1.2f, 0.48f, D + 1.4f, baseCol.Lightened(0.22f));
                accent.Box(site.P(-W * 0.5f + 0.45f, (ribBottom + ribTop) * 0.5f, D * 0.5f + 0.62f),
                    new Vector3(0.16f, ribTop - ribBottom - 0.4f, 0.14f), Colors.White, yaw);
                accent.Box(site.P(W * 0.5f - 0.45f, (ribBottom + ribTop) * 0.5f, D * 0.5f + 0.62f),
                    new Vector3(0.16f, ribTop - ribBottom - 0.4f, 0.14f), Colors.White, yaw);
                AddRoof(b, site, y2, W * 0.78f, D * 0.82f, 0f, 0f, rng, baseCol.Lightened(0.10f), accent, accentColor, 5, span);
                break;
            }
            case 6:
            {
                float towerW = w * 0.40f, towerD = d * 0.82f;
                float sep = w * 0.265f;
                float hA = span * 0.94f, hB = span * 0.80f;
                float yA1 = AddTier(b, site, new TierSpec(towerW, towerD, hA * 0.70f, -sep, 0, 2), y, baseCol, rng, preferWarm, accent, true, true, index);
                float yA2 = AddTier(b, site, new TierSpec(towerW * 0.82f, towerD * 0.84f, hA * 0.24f, -sep, 0, 0), yA1, baseCol.Lightened(0.04f), rng, preferWarm, accent, true, true, index + 1);
                float yB1 = AddTier(b, site, new TierSpec(towerW, towerD, hB * 0.70f, sep, 0, 2), y, baseCol.Lightened(0.02f), rng, preferWarm, accent, true, true, index + 2);
                float yB2 = AddTier(b, site, new TierSpec(towerW * 0.82f, towerD * 0.84f, hB * 0.24f, sep, 0, 0), yB1, baseCol.Lightened(0.06f), rng, preferWarm, accent, true, true, index + 3);
                float bridgeY = y + span * 0.53f;
                site.Box(b.Body, 0f, bridgeY, 0f, w * 0.25f, 2.8f, towerD * 0.44f, baseCol.Lightened(0.14f));
                AddWindow(b.CoolDim, site.P(0f, bridgeY, towerD * 0.22f + 0.04f), site.LocalX, site.LocalZ, w * 0.19f, 1.3f);
                AddWindow(b.CoolDim, site.P(0f, bridgeY, -towerD * 0.22f - 0.04f), site.LocalX, -site.LocalZ, w * 0.19f, 1.3f);
                AddRoof(b, site, yA2, towerW * 0.82f, towerD * 0.84f, -sep, 0f, rng, baseCol.Lightened(0.09f), accent, accentColor, 6, span);
                AddRoof(b, site, yB2, towerW * 0.82f, towerD * 0.84f, sep, 0f, rng, baseCol.Lightened(0.09f), accent, accentColor, 1, span * 0.8f);
                break;
            }
            default:
            {
                float W = w * 0.86f, D = d * 0.88f;
                float y1 = AddTier(b, site, new TierSpec(W, D, span * 0.48f, 0, 0, 0), y, baseCol, rng, preferWarm, accent, true, true, index);
                float y2 = AddTier(b, site, new TierSpec(W * 0.78f, D * 0.78f, span * 0.25f, 0, 0, 2), y1, baseCol.Lightened(0.04f), rng, preferWarm, accent, true, true, index + 1);
                float y3 = AddTier(b, site, new TierSpec(W * 0.56f, D * 0.56f, span * 0.15f, 0, 0, 2), y2, baseCol.Lightened(0.08f), rng, preferWarm, accent, true, true, index + 2);
                AddRoof(b, site, y3, W * 0.56f, D * 0.56f, 0f, 0f, rng, baseCol.Lightened(0.10f), accent, accentColor, 7, span);
                break;
            }
        }
    }

    private static float AddPodium(Batches b, Site site, float w, float d, float h, System.Random rng,
        Color baseCol, bool preferWarm, MeshBatch accent, int index)
    {
        float ph = Mathf.Clamp(h * 0.075f, 6.8f, 10.4f);
        float pw = w * 1.16f, pd = d * 1.16f;
        Color podiumCol = baseCol.Darkened(0.10f);
        site.Box(b.Body, 0f, ph * 0.5f, 0f, pw, ph, pd, podiumCol);
        site.Box(b.Body, 0f, 0.45f, 0f, pw + 0.36f, 0.90f, pd + 0.36f, podiumCol.Lightened(0.12f));
        site.Box(b.Body, 0f, ph + 0.28f, 0f, pw + 0.76f, 0.58f, pd + 0.76f, baseCol.Lightened(0.20f));

        float tenantWarmChance = preferWarm ? 0.68f : 0.34f;
        for (int face = 0; face < 4; face++)
        {
            bool vertical = face < 2;
            float faceW = vertical ? pw : pd;
            float normalSign = face == 0 || face == 2 ? 1f : -1f;
            Vector3 axis = vertical ? site.LocalX : site.LocalZ;
            Vector3 normal = vertical ? site.LocalZ * normalSign : site.LocalX * normalSign;
            int bays = Mathf.Clamp(Mathf.RoundToInt(faceW / 3.6f), 3, 14);
            float bayW = faceW / bays;
            for (int bay = 0; bay < bays; bay++)
            {
                float offset = (bay + 0.5f - bays * 0.5f) * bayW;
                float fx = vertical ? offset : normalSign * (pw * 0.5f + 0.10f);
                float fz = vertical ? normalSign * (pd * 0.5f + 0.10f) : offset;
                if (rng.NextDouble() > 0.14)
                {
                    bool warm = rng.NextDouble() < tenantWarmChance;
                    bool bright = rng.NextDouble() < 0.42;
                    MeshBatch batch = warm ? (bright ? b.Warm : b.WarmDim) : (bright ? b.Cool : b.CoolDim);
                    AddWindow(batch, site.P(fx, 2.9f, fz), axis, normal, bayW * 0.73f, 2.45f);
                    if (rng.NextDouble() < 0.72)
                    {
                        MeshBatch upper = rng.NextDouble() < tenantWarmChance
                            ? (rng.NextDouble() < 0.28 ? b.Warm : b.WarmDim)
                            : (rng.NextDouble() < 0.28 ? b.Cool : b.CoolDim);
                        AddWindow(upper, site.P(fx, ph - 1.55f, fz), axis, normal, bayW * 0.66f, 1.10f);
                    }
                }
                if (bay % 3 == 1)
                {
                    float ax = vertical ? offset : normalSign * (pw * 0.5f + 0.45f);
                    float az = vertical ? normalSign * (pd * 0.5f + 0.45f) : offset;
                    site.Box(b.Body, ax, 4.55f, az,
                        vertical ? bayW * 0.86f : 0.90f, 0.18f, vertical ? 0.90f : bayW * 0.86f,
                        podiumCol.Darkened(0.16f));
                }
            }
            for (int pier = 0; pier <= bays; pier++)
            {
                float offset = (pier - bays * 0.5f) * bayW;
                float px = vertical ? offset : normalSign * (pw * 0.5f + 0.10f);
                float pz = vertical ? normalSign * (pd * 0.5f + 0.10f) : offset;
                float pierH = ph - 0.80f;
                site.Box(b.Body, px, 0.72f + pierH * 0.5f, pz,
                    vertical ? 0.42f : 0.48f, pierH, vertical ? 0.48f : 0.42f,
                    baseCol.Lightened(0.10f));
            }
        }

        if (index % 3 != 2)
        {
            float stripW = pw + 0.92f, stripD = pd + 0.92f;
            accent.Box(site.P(0f, ph + 0.34f, stripD * 0.5f), new Vector3(stripW, 0.14f, 0.14f), Colors.White, site.Yaw);
            accent.Box(site.P(-stripW * 0.5f, ph + 0.34f, 0f), new Vector3(0.14f, 0.14f, stripD), Colors.White, site.Yaw);
            if (index % 3 == 0)
            {
                accent.Box(site.P(0f, ph + 0.34f, -stripD * 0.5f), new Vector3(stripW, 0.14f, 0.14f), Colors.White, site.Yaw);
                accent.Box(site.P(stripW * 0.5f, ph + 0.34f, 0f), new Vector3(0.14f, 0.14f, stripD), Colors.White, site.Yaw);
            }
        }
        return ph + 0.58f;
    }

    private static float AddTier(Batches b, Site site, TierSpec tier, float y, Color bodyCol, System.Random rng,
        bool preferWarm, MeshBatch accent, bool edgeNeon, bool fins, int seed)
    {
        float x = tier.Cx, z = tier.Cz;
        float w = tier.W, d = tier.D, h = tier.H;
        site.Box(b.Body, x, y + h * 0.5f, z, w, h, d, bodyCol);

        for (float bandY = y + 7.3f; bandY < y + h - 3.0f; bandY += 7.3f)
        {
            site.Box(b.Body, x, bandY, z, w + 0.38f, 0.20f, d + 0.38f, bodyCol.Lightened(0.19f));
        }

        if (fins)
        {
            for (int face = 0; face < 4; face++)
            {
                bool vertical = face < 2;
                float faceW = vertical ? w : d;
                int finCount = Mathf.Clamp(Mathf.RoundToInt(faceW / 5.8f), 2, 7);
                float normalSign = face == 0 || face == 2 ? 1f : -1f;
                float finStep = faceW / finCount;
                for (int f = 0; f < finCount; f++)
                {
                    float off = (f + 0.5f - finCount * 0.5f) * finStep;
                    float fx = vertical ? x + off : x + normalSign * (w * 0.5f + 0.18f);
                    float fz = vertical ? z + normalSign * (d * 0.5f + 0.18f) : z + off;
                    site.Box(b.Body, fx, y + h * 0.5f, fz,
                        vertical ? 0.30f : 0.46f, h - 0.42f, vertical ? 0.46f : 0.30f,
                        bodyCol.Lightened(0.16f));
                }
            }
        }

        AddTierWindows(b, site, tier, y, rng, preferWarm);

        if (edgeNeon)
        {
            float ny = y + h * 0.5f, nh = h - 0.55f;
            accent.Box(site.P(x - w * 0.5f - 0.06f, ny, z + d * 0.5f + 0.06f),
                new Vector3(0.22f, nh, 0.22f), Colors.White, site.Yaw);
            accent.Box(site.P(x + w * 0.5f + 0.06f, ny, z - d * 0.5f - 0.06f),
                new Vector3(0.22f, nh, 0.22f), Colors.White, site.Yaw);
        }

        site.Box(b.Body, x, y + h + 0.19f, z, w + 0.72f, 0.42f, d + 0.72f, bodyCol.Lightened(0.23f));
        return y + h;
    }

    private static void AddTierWindows(Batches b, Site site, TierSpec tier, float y, System.Random rng, bool preferWarm)
    {
        float h = tier.H;
        int style = tier.Style;
        float usable = Mathf.Max(1.2f, h - 4.5f);
        int floors = Mathf.Clamp((int)(h / 3.65f), 2, 38);
        float floorStep = floors > 1 ? usable / (floors - 1) : 0f;
        float tenantWarmChance = preferWarm ? 0.68f : 0.32f;

        for (int floor = 0; floor < floors; floor++)
        {
            float fy = floors > 1 ? y + 2.25f + floor * floorStep : y + h * 0.5f;
            if (rng.NextDouble() < (style == 2 ? 0.045 : 0.065)) continue;
            bool ribbonRow = style == 1
                ? rng.NextDouble() < 0.60
                : style == 2 || rng.NextDouble() < 0.10;
            for (int face = 0; face < 4; face++)
            {
                bool vertical = face < 2;
                float faceW = vertical ? tier.W : tier.D;
                float normalSign = face == 0 || face == 2 ? 1f : -1f;
                Vector3 axis = vertical ? site.LocalX : site.LocalZ;
                Vector3 normal = vertical ? site.LocalZ * normalSign : site.LocalX * normalSign;
                if (!ribbonRow && rng.NextDouble() < 0.18) continue;
                if (ribbonRow && rng.NextDouble() < 0.07) continue;

                float colDiv = style switch { 2 => 1.88f, 1 => 1.90f, 3 => 2.30f, _ => 2.15f };
                int cols = Mathf.Clamp(Mathf.RoundToInt(faceW / colDiv), 3, 28);
                float colStep = faceW / cols;
                int runLeft = 0;
                bool runWarm = true;
                bool runBright = true;
                float rowDarkChance = ribbonRow ? 0.26f : 0.28f;
                if (rng.NextDouble() < rowDarkChance) continue;

                for (int col = 0; col < cols; col++)
                {
                    if (runLeft <= 0)
                    {
                        if (rng.NextDouble() < rowDarkChance) continue;
                        runLeft = ribbonRow ? 2 + rng.Next(6) : 1 + rng.Next(4);
                        runWarm = rng.NextDouble() < tenantWarmChance;
                        runBright = rng.NextDouble() < 0.30;
                    }
                    runLeft--;
                    if (rng.NextDouble() < (ribbonRow ? 0.13 : 0.085)) continue;

                    float centerOff = (col + 0.5f - cols * 0.5f) * colStep;
                    float fx = vertical ? tier.Cx + centerOff : tier.Cx + normalSign * (tier.W * 0.5f + 0.11f);
                    float fz = vertical ? tier.Cz + normalSign * (tier.D * 0.5f + 0.11f) : tier.Cz + centerOff;
                    float winW = colStep * (ribbonRow ? 0.72f : style == 3 ? 0.44f : 0.58f + (float)rng.NextDouble() * 0.07f);
                    float winH = ribbonRow
                        ? 1.38f + (float)rng.NextDouble() * 0.20f
                        : style == 2 ? 1.25f + (float)rng.NextDouble() * 0.25f
                        : style == 3 ? 1.16f + (float)rng.NextDouble() * 0.24f
                        : 0.96f + (float)rng.NextDouble() * 0.28f;
                    MeshBatch batch = runWarm
                        ? (runBright ? b.Warm : b.WarmDim)
                        : (runBright ? b.Cool : b.CoolDim);
                    AddWindow(batch, site.P(fx, fy, fz), axis, normal, winW, winH);
                }
            }
        }
    }

    private static void AddWindow(MeshBatch batch, Vector3 center, Vector3 axis, Vector3 normal, float width, float height)
    {
        Vector3 halfAxis = axis * (width * 0.5f);
        Vector3 halfUp = Vector3.Up * (height * 0.5f);
        batch.Quad(center - halfAxis - halfUp, center + halfAxis - halfUp,
            center + halfAxis + halfUp, center - halfAxis + halfUp, Colors.White, normal);
    }

    private static void AddBanner(Batches b, Site site, float span, float w, float d, float startY,
        float cx, float cz, System.Random rng, MeshBatch accent)
    {
        float signW = Mathf.Min(w * 0.62f, 11.5f);
        float signH = 6.4f + (float)rng.NextDouble() * 4.2f;
        float sy = startY + span * (0.52f + (float)rng.NextDouble() * 0.18f);
        float side = rng.NextDouble() > 0.5 ? 1f : -1f;
        float faceZ = cz + side * (d * 0.5f + 0.30f);
        float glowZ = faceZ + side * 0.16f;
        site.Box(b.Body, cx, sy, faceZ, signW, signH, 0.26f, new Color("#111a2c"));
        accent.Box(site.P(cx, sy + signH * 0.5f, glowZ), new Vector3(signW + 0.30f, 0.17f, 0.15f), Colors.White, site.Yaw);
        accent.Box(site.P(cx, sy - signH * 0.5f, glowZ), new Vector3(signW + 0.30f, 0.17f, 0.15f), Colors.White, site.Yaw);
        accent.Box(site.P(cx - signW * 0.5f, sy, glowZ), new Vector3(0.17f, signH + 0.28f, 0.15f), Colors.White, site.Yaw);
        accent.Box(site.P(cx + signW * 0.5f, sy, glowZ), new Vector3(0.17f, signH + 0.28f, 0.15f), Colors.White, site.Yaw);
        accent.Box(site.P(cx - signW * 0.10f, sy + signH * 0.12f, glowZ + side * 0.02f),
            new Vector3(signW * 0.54f, 0.42f, 0.11f), Colors.White, site.Yaw);
        accent.Box(site.P(cx + signW * 0.16f, sy - signH * 0.16f, glowZ + side * 0.02f),
            new Vector3(signW * 0.30f, 0.28f, 0.11f), Colors.White, site.Yaw);
    }

    private static void AddRoof(Batches b, Site site, float topY, float w, float d, float cx, float cz,
        System.Random rng, Color bodyCol, MeshBatch accent, Color accentColor, int kind, float span)
    {
        float deckY = topY + 0.40f;
        float mw = w * (0.28f + (float)rng.NextDouble() * 0.10f);
        float md = d * (0.26f + (float)rng.NextDouble() * 0.10f);
        float mh = 1.55f + (float)rng.NextDouble() * 1.65f;
        float mx = cx - w * 0.17f;
        float mz = cz - d * 0.12f;
        site.Box(b.Body, mx, deckY + mh * 0.5f, mz, mw, mh, md, bodyCol.Lightened(0.06f));
        for (int slat = 0; slat < 3; slat++)
        {
            site.Box(b.Body, mx - mw * 0.08f, deckY + 0.54f + slat * 0.40f, mz + md * 0.5f + 0.05f,
                mw * 0.55f, 0.10f, 0.13f, bodyCol.Darkened(0.32f));
        }
        float mw2 = w * (0.16f + (float)rng.NextDouble() * 0.08f);
        float md2 = d * (0.18f + (float)rng.NextDouble() * 0.08f);
        site.Box(b.Body, cx + w * 0.24f, deckY + 0.55f, cz + d * 0.18f, mw2, 1.10f, md2, bodyCol.Lightened(0.11f));
        b.Body.Cylinder(site.P(mx + mw * 0.22f, deckY + mh, mz), 0.42f, 0.30f, 0.95f, 8, bodyCol.Lightened(0.14f), site.Yaw, true);

        if (kind == 2 && rng.NextDouble() < 0.65 || kind == 1 && rng.NextDouble() < 0.30)
        {
            float tankR = 0.95f + (float)rng.NextDouble() * 0.35f;
            float tankH = 2.0f + (float)rng.NextDouble() * 1.1f;
            b.Body.Cylinder(site.P(cx + w * 0.22f, deckY, cz - d * 0.18f), tankR, tankR * 0.92f, tankH, 12,
                bodyCol.Lightened(0.15f), site.Yaw, true);
        }

        if (kind == 0 || kind == 7 || kind == 4 || kind == 6)
        {
            float cw = w * 0.74f, cd = d * 0.74f;
            float ch = kind == 7 ? 3.6f + (float)rng.NextDouble() * 1.6f : 2.0f + (float)rng.NextDouble() * 1.0f;
            float[] px = { -cw * 0.5f, cw * 0.5f, cw * 0.5f, -cw * 0.5f };
            float[] pz = { cd * 0.5f, cd * 0.5f, -cd * 0.5f, -cd * 0.5f };
            for (int c = 0; c < 4; c++)
            {
                site.Box(b.Body, cx + px[c], deckY + ch * 0.5f, cz + pz[c], 0.26f, ch, 0.26f, bodyCol.Lightened(0.15f));
            }
            float ringY = deckY + ch;
            accent.Box(site.P(cx, ringY, cz + cd * 0.5f), new Vector3(cw + 0.34f, 0.16f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx, ringY, cz - cd * 0.5f), new Vector3(cw + 0.34f, 0.16f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx + cw * 0.5f, ringY, cz), new Vector3(0.16f, 0.16f, cd + 0.34f), Colors.White, site.Yaw);
            accent.Box(site.P(cx - cw * 0.5f, ringY, cz), new Vector3(0.16f, 0.16f, cd + 0.34f), Colors.White, site.Yaw);
        }

        if (kind == 5)
        {
            float bw = Mathf.Min(w * 0.86f, 18f);
            float bh = Mathf.Clamp(span * 0.055f, 3.2f, 6.2f);
            float by = deckY + 2.1f + bh * 0.5f;
            float bz = cz + d * 0.14f + 0.40f;
            for (int side = -1; side <= 1; side += 2)
            {
                site.Box(b.Body, cx + side * bw * 0.36f, deckY + 2.1f, bz - 0.12f, 0.28f, 4.2f, 0.28f, bodyCol.Lightened(0.12f));
            }
            site.Box(b.Body, cx, by, bz, bw, bh, 0.26f, new Color("#101a2c"));
            accent.Box(site.P(cx, by + bh * 0.5f, bz + 0.17f), new Vector3(bw + 0.34f, 0.19f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx, by - bh * 0.5f, bz + 0.17f), new Vector3(bw + 0.34f, 0.19f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx - bw * 0.5f, by, bz + 0.17f), new Vector3(0.19f, bh + 0.30f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx + bw * 0.5f, by, bz + 0.17f), new Vector3(0.19f, bh + 0.30f, 0.16f), Colors.White, site.Yaw);
            accent.Box(site.P(cx - bw * 0.08f, by + 0.25f, bz + 0.19f), new Vector3(bw * 0.56f, 0.44f, 0.11f), Colors.White, site.Yaw);
        }

        float mastH = kind switch
        {
            7 => span * 0.20f + 8f,
            0 => 8f + (float)rng.NextDouble() * 9f,
            4 => 5f + (float)rng.NextDouble() * 8f,
            6 => 6f + (float)rng.NextDouble() * 8f,
            1 => 4f + (float)rng.NextDouble() * 7f,
            3 => 2.5f + (float)rng.NextDouble() * 5f,
            _ => 0f,
        };
        if (mastH > 0.1f)
        {
            float mastX = cx + (kind == 5 ? 0f : w * 0.12f);
            float mastZ = cz - d * 0.12f;
            float mastBase = kind == 7 ? topY - 1.2f : deckY + 0.4f;
            b.Body.Cylinder(site.P(mastX, mastBase, mastZ), kind == 7 ? 0.74f : 0.40f, 0.07f, mastH, 8,
                new Color("#465772"), site.Yaw, false);
            if (kind == 7)
            {
                for (int ring = 0; ring < 3; ring++)
                {
                    float ry = mastBase + mastH * (0.32f + ring * 0.16f);
                    float rr = 0.96f - ring * 0.26f;
                    site.Box(b.Body, mastX, ry, mastZ, rr * 2f, 0.16f, rr * 2f, bodyCol.Lightened(0.19f));
                }
            }
            if (kind == 7 || kind == 0 || rng.NextDouble() < 0.55)
            {
                b.NeonB.Box(site.P(mastX, mastBase + mastH + 0.22f, mastZ), new Vector3(0.50f, 0.50f, 0.50f), Colors.White, site.Yaw);
            }
        }
    }
}
