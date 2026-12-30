using Godot;

namespace ApexOverflowNative;

internal static class GenevaStreet
{
    // Metres beyond the driving surface. The nearest façades start at 2.1 m.
    private const float RailOffset = GenevaCircuit.Shoulder;
    private const float FurnitureOffset = RailOffset + 0.43f;
    private const float PavementHeight = 0.15f;
    private static readonly Color Iron = new("#35464d");
    private static readonly Color Zinc = new("#879598");
    private static readonly Color Enamel = new("#ca262d");
    private static readonly Color Granite = new("#a79f94");

    public static void Build(RaceWorld world)
    {
        TrackRoute route = world.Route;
        var fittings = PbrMaterialLibrary.StreetFinish("satin_brushed_metal", .36f);
        var lenses = MeshBatch.EmissiveMaterial(new Color("#fff1cf"), 1.35f);
        var paving = PbrMaterialLibrary.StreetFinish(world.Def.Id == "lausanne" ? "historic_fan_cobble" : "modern_granite_paving");
        var random = new System.Random(world.Def.Seed);
        int chunkSize = Mathf.RoundToInt(210f / route.Ds);
        int lamps = 0, arrows = 0;
        float nextLamp = 8f, nextArrow = 0f;
        int lampSide = 1;
        for (int start = 0; start < route.Samples.Length; start += chunkSize)
        {
            var stone = new MeshBatch();
            var steel = new MeshBatch();
            var light = new MeshBatch();
            int lampsBefore = lamps, arrowsBefore = arrows;
            int end = Mathf.Min(start + chunkSize, route.Samples.Length);
            for (int i = start; i < end; i++)
            {
                RouteSample sample = route.Samples[i];
                RouteSample next = route.Samples[(i + 1) % route.Samples.Length];
                AddPavement(stone, sample, next, route.HalfWidth, -1, i);
                AddPavement(stone, sample, next, route.HalfWidth, 1, i);
                if (NearStand(world, sample.S)) continue;

                // Use the change in tangent over a short arc, not noisy per-segment curvature.
                float turn = (route.SampleTangent(sample.S + 10f) - route.SampleTangent(sample.S - 10f)).Dot(sample.Right);
                if (sample.S >= nextArrow && Mathf.Abs(turn) > 0.18f)
                {
                    int outside = turn > 0f ? -1 : 1;
                    AddChevron(steel, sample, route.HalfWidth, outside);
                    arrows++;
                    nextArrow = sample.S + (Mathf.Abs(turn) > 0.36f ? 9f : 15f);
                    lampSide = -outside;
                }
                if (sample.S < nextLamp) continue;
                AddLamp(steel, light, sample, route.HalfWidth, lampSide, lamps % 9 == 1);
                lamps++;
                lampSide = -lampSide;
                nextLamp = sample.S + random.Next(17, 23);
            }

            // VisibilityRangeEnd registers each local mesh with SceneStreamingDirector.
            SetRange(stone.Commit(world, $"GenevaWalk_{start}", paving, false));
            if (lamps > lampsBefore || arrows > arrowsBefore)
                SetRange(steel.Commit(world, $"GenevaFixtures_{start}", fittings));
            if (lamps > lampsBefore)
                SetRange(light.Commit(world, $"GenevaLenses_{start}", lenses, false));
        }
        GD.Print($"[{world.Def.Layout}Street] lamps={lamps} chevrons={arrows}");
    }

    private static void SetRange(MeshInstance3D mesh)
    {
        mesh.VisibilityRangeEnd = SceneLayerPolicy.ActorVisibility(620f);
        mesh.VisibilityRangeEndMargin = SceneLayerPolicy.ActorFade(mesh.VisibilityRangeEnd);
    }

    private static bool NearStand(RaceWorld world, float s)
    {
        foreach (var gate in world.Gates)
        {
            float gap = Mathf.Abs(gate.Info.S - s);
            if (Mathf.Min(gap, world.Route.Length - gap) < 20f) return true;
        }
        return false;
    }

    private static void AddPavement(MeshBatch batch, RouteSample a, RouteSample b, float width, int side, int index)
    {
        Vector3 outward = a.Right * side;
        Vector3 nextOutward = b.Right * side;
        Vector3 inner = a.Pos + outward * (width + RailOffset) + Vector3.Up * PavementHeight;
        Vector3 nextInner = b.Pos + nextOutward * (width + RailOffset) + Vector3.Up * PavementHeight;
        Vector3 outer = inner + outward * 0.92f;
        Vector3 nextOuter = nextInner + nextOutward * 0.92f;
        Vector3 drop = Vector3.Down * 0.44f;
        batch.Quad(inner, nextInner, nextInner + drop, inner + drop, Granite, -outward);
        batch.Quad(outer, nextOuter, nextOuter + drop, outer + drop, Granite, outward);
        // Separate expansion joints follow the curve, including the two sides of hairpins.
        Vector3 lip = inner.Lerp(nextInner, 0.015f);
        Vector3 edge = outer.Lerp(nextOuter, 0.015f);
        batch.Quad(inner, lip, edge, outer, Granite.Darkened(0.46f), Vector3.Up);
        batch.Quad(lip, nextInner, nextOuter, edge, Granite.Lightened((index % 3) * 0.035f), Vector3.Up);
    }

    private static void AddLamp(MeshBatch steel, MeshBatch light, RouteSample sample, float width, int side, bool banner)
    {
        Vector3 inward = -side * sample.Right;
        Vector3 foot = sample.Pos - inward * (width + FurnitureOffset) + Vector3.Up * PavementHeight;
        float yaw = Mathf.Atan2(sample.Tan.X, sample.Tan.Z);
        steel.Cylinder(foot, 0.22f, 0.19f, 0.14f, 12, Iron);
        steel.Cylinder(foot + Vector3.Up * 0.14f, 0.15f, 0.11f, 0.82f, 12, Iron);
        steel.Cylinder(foot + Vector3.Up * 0.96f, 0.125f, 0.115f, 0.075f, 12, Zinc);
        steel.Cylinder(foot + Vector3.Up * 1.035f, 0.096f, 0.065f, 5.9f, 12, Iron);
        Vector3 head = foot + Vector3.Up * 6.86f;
        steel.Cylinder(head - Vector3.Up * 0.12f, 0.102f, 0.10f, 0.22f, 12, Zinc);
        steel.Box(head + inward * 0.76f, new Vector3(1.56f, 0.105f, 0.095f), Iron, yaw);
        Vector3 hood = head + inward * 1.72f;
        steel.Box(hood, new Vector3(0.94f, 0.11f, 0.36f), Iron, yaw);
        steel.Box(hood + Vector3.Up * 0.083f, new Vector3(0.78f, 0.074f, 0.29f), Zinc, yaw);
        light.Box(hood + Vector3.Down * 0.07f, new Vector3(0.80f, 0.052f, 0.29f), Colors.White, yaw);
        if (!banner) return;

        Vector3 flag = foot + Vector3.Up * 4.6f + inward * 0.55f;
        steel.Box(flag + Vector3.Up * 0.50f, new Vector3(1.14f, 0.045f, 0.05f), Zinc, yaw);
        steel.Box(flag, new Vector3(0.95f, 0.97f, 0.035f), Enamel, yaw);
        steel.Box(flag, new Vector3(0.62f, 0.18f, 0.047f), Colors.White, yaw);
        steel.Box(flag, new Vector3(0.18f, 0.62f, 0.050f), Colors.White, yaw);
    }

    private static void AddChevron(MeshBatch batch, RouteSample sample, float width, int side)
    {
        Vector3 inward = -side * sample.Right;
        Vector3 foot = sample.Pos - inward * (width + FurnitureOffset) + Vector3.Up * PavementHeight;
        batch.Cylinder(foot, 0.066f, 0.055f, 2.35f, 8, Zinc);
        Vector3 face = (-sample.Tan + inward * 0.28f).Normalized();
        float yaw = Mathf.Atan2(face.X, face.Z);
        Vector3 center = foot + face * 0.10f + Vector3.Up * 2.02f;
        batch.Box(center, new Vector3(0.73f, 1.02f, 0.075f), Zinc, yaw);
        batch.Box(center + face * 0.045f, new Vector3(0.69f, 0.98f, 0.025f), Enamel, yaw);
        Vector3 across = inward.Slide(face).Normalized();
        Vector3 tip = center + face * 0.064f + across * 0.29f;
        Vector3 thickness = across * 0.24f;
        for (int half = -1; half <= 1; half += 2)
        {
            Vector3 end = tip - across * 0.35f + Vector3.Up * (half * 0.44f);
            batch.Quad(tip, end, end - thickness, tip - thickness, Colors.White, face);
        }
    }
}
