using Godot;
using System;

namespace ApexOverflowNative;

internal static class HongKongTunnels
{
    private const float Roof = 6.35f;
    private const float MinimumHeight = 5.6f;
    private const float ChunkLength = 180f;
    private static readonly Color Concrete = new("#9c9d96");
    private static readonly Color Steel = new("#656f75");
    private static readonly Color DarkSteel = new("#323c41");
    private static readonly Color Teal = new("#064f4a");
    private static readonly Color FireRed = new("#c33320");

    private const string LiningShader = """
        shader_type spatial;
        render_mode cull_disabled, ambient_light_disabled;
        uniform bool western;
        uniform bool ceiling;

        float joint(vec2 coord, vec2 width) {
            vec2 footprint = max(fwidth(coord), vec2(0.00001));
            vec2 distance_to_edge = abs(fract(coord + 0.5) - 0.5);
            vec2 mask = 1.0 - smoothstep(width, width + footprint, distance_to_edge);
            mask *= min(vec2(1.0), 2.0 * width / footprint);
            return max(mask.x, mask.y);
        }

        void fragment() {
            if (!FRONT_FACING) NORMAL = -NORMAL;
            float along = UV.x;
            float across = UV.y;
            float variation = fract(sin(dot(floor(UV * vec2(0.5, 2.0)), vec2(19.31, 2.64))) * 1584.23);
            float cycle = 0.5 + 0.5 * cos(along * 1.04719755);
            vec3 light_colour = western ? vec3(0.79,0.94,1.0) : vec3(1.0,0.72,0.40);
            float bounce;
            vec3 base;
            if (ceiling) {
                float rib = joint(UV / vec2(2.0,0.4), vec2(0.005,0.015));
                float beam = joint(UV / vec2(12.0,4.0), vec2(0.01,0.017));
                float row = abs(abs(across) - (western ? 3.35 : 3.1));
                bounce = (0.12 + 1.56 * exp(-2.2 * row)) * (0.40 + 0.60 * cycle);
                base = vec3(0.19,0.21,0.23) * (1.0 - 0.37 * rib - 0.30 * beam);
                float vent = (1.0 - smoothstep(0.82,0.86,abs(across)))
                    * (1.0 - smoothstep(1.35,1.39,abs(mod(along,12.0) - 6.0)));
                float grille = joint(UV / vec2(0.12,0.4), vec2(0.08,0.03));
                base *= mix(1.0, 0.12 + 0.46 * grille, vent);
                ROUGHNESS = 0.77;
            } else {
                vec2 grid = western ? vec2(1.2,0.6) : vec2(0.32,0.16);
                float grout = joint(UV / grid, vec2(0.0025) / grid);
                float expansion = joint(UV / vec2(12.0,6.0), vec2(0.0017,0.001));
                float band = smoothstep(1.18,1.20,across) - smoothstep(1.57,1.59,across);
                vec3 stripe = western ? vec3(0.018,0.22,0.20) : vec3(0.42,0.068,0.028);
                base = mix(vec3(0.68,0.67,0.59), stripe, band);
                base *= 1.0 - 0.28 * grout - 0.42 * expansion;
                base *= 0.46 + 0.54 * smoothstep(0.2,1.6,across);
                base *= 1.0 - 0.68 * smoothstep(4.3,5.67,across);
                bounce = (0.14 + 0.078 * across) * (0.78 + 0.22 * cycle);
                ROUGHNESS = 0.38 + 0.36 * grout;
            }
            base *= 0.95 + 0.05 * variation;
            ALBEDO = base * 0.50;
            EMISSION = base * light_colour * bounce;
        }

        void light() {
            if (!LIGHT_IS_DIRECTIONAL) {
                float diffuse = max(0.0, dot(NORMAL, LIGHT));
                DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * diffuse / PI;
                float specular = max(0.0, dot(NORMAL, normalize(LIGHT + VIEW)));
                SPECULAR_LIGHT += LIGHT_COLOR * ATTENUATION * pow(specular, 30.0) * (1.0 - ROUGHNESS) * 0.21;
            }
        }
        """;

    private readonly record struct Frame(Vector3 Point, Vector3 Right, float Distance)
    {
        public Vector3 Forward => Right.Cross(Vector3.Up);
        public float Yaw => Mathf.Atan2(Forward.X, Forward.Z);
        public Vector3 At(float lateral, float height) => Point + Right * lateral + Vector3.Up * height;

        public static Frame Sample(TrackRoute route, float station)
        {
            float index = station / route.Ds;
            int previous = Mathf.FloorToInt(index);
            Vector3 right = route.Samples[previous].Right.Lerp(route.Samples[previous + 1].Right, index - previous);
            return new Frame(route.SamplePosition(station), right.Normalized(), station);
        }
    }

    private sealed class Section
    {
        public readonly MeshBatch Walls = new();
        public readonly MeshBatch Ceiling = new();
        public readonly MeshBatch Hardware = new();
        public readonly MeshBatch Lamps = new();
        public readonly MeshBatch Arrows = new();
        public bool Signals;
    }

    internal static void Build(RaceWorld world, float startM, float endM, bool western, string tunnelName = "")
    {
        TrackRoute route = world.Route;
        if (!(startM >= 0 && endM > startM + 5 && endM < route.Length - route.Ds))
            throw new ArgumentOutOfRangeException(nameof(startM), $"Invalid tunnel {startM}..{endM} m");
        bool harbour = endM - startM > 500f;
        string name = harbour ? western ? "西區海底隧道" : "海底隧道" : tunnelName switch
        {
            "LUNG WO ROAD" => "龍和道下通道",
            "SALISBURY ROAD" => "梳士巴利道下通道",
            "" => "行車下通道",
            _ => tunnelName,
        };
        var root = new Node3D { Name = $"Tunnel_HK_{Mathf.RoundToInt(startM)}" };
        world.AddChild(root);
        float width = route.HalfWidth + HongKongCircuit.Shoulder + 0.85f;
        var shader = new Shader { Code = LiningShader };
        var walls = new ShaderMaterial { Shader = shader };
        var ceiling = new ShaderMaterial { Shader = shader };
        walls.SetShaderParameter("western", western);
        ceiling.SetShaderParameter("western", western);
        ceiling.SetShaderParameter("ceiling", true);
        var trim = MeshBatch.VertexColorMaterial(0.54f, 0.21f);
        Color lampColor = western ? new("#dbefff") : new("#ffdda5");
        var lamps = MeshBatch.EmissiveMaterial(lampColor, 3.3f);
        var arrows = MeshBatch.EmissiveMaterial(new("#29f794"), 3.6f);
        float nextLamp = startM + 3f;
        float nextCabinet = startM + 30f;
        float nextSignal = startM + 12f;
        int fixture = 0;
        var previous = Frame.Sample(route, startM);
        Vector2 wallLengths = Vector2.Zero;
        int firstSample = Mathf.FloorToInt(startM / route.Ds) + 1;
        int lastSample = Mathf.CeilToInt(endM / route.Ds);
        int chunkSize = Mathf.RoundToInt(ChunkLength / route.Ds);
        for (int first = firstSample; first <= lastSample; first += chunkSize)
        {
            int last = Math.Min(first + chunkSize - 1, lastSample);
            var chunk = new Node3D { Name = $"Lining_{first}" };
            root.AddChild(chunk);
            var section = new Section();
            float firstStation = previous.Distance;
            if (first == firstSample) Portal(chunk, section, previous, width, true, harbour, name, western);
            for (int index = first; index <= last; index++)
            {
                RouteSample sample = route.Samples[index];
                Frame next = index == lastSample ? Frame.Sample(route, endM) : new(sample.Pos, sample.Right, sample.S);
                Extrude(section, previous, next, width, western, startM, ref wallLengths);
                previous = next;
            }
            float lastStation = previous.Distance;
            chunk.SetMeta("apex_stream_chunk", true);
            chunk.SetMeta("apex_stream_center", route.SamplePosition((firstStation + lastStation) * 0.5f));
            for (; nextLamp <= lastStation && nextLamp < endM - 2f; nextLamp += 6f)
            {
                Frame frame = Frame.Sample(route, nextLamp);
                Fittings(section, route, frame, width, western);
                if (fixture++ % 5 == 2)
                    chunk.AddChild(new OmniLight3D
                    {
                        Position = frame.At(0f, 5.3f), LightColor = lampColor, LightEnergy = 1.85f,
                        OmniRange = 19f, OmniAttenuation = 0.58f, ShadowEnabled = false,
                        DistanceFadeEnabled = true, DistanceFadeBegin = 35f, DistanceFadeLength = 20f,
                    });
            }
            for (; nextCabinet < lastStation && nextCabinet < endM - 6f; nextCabinet += 60f)
                Cabinet(section, Frame.Sample(route, nextCabinet), width);
            for (; nextSignal < lastStation && nextSignal < endM - 8f; nextSignal += 150f)
                Signals(section, Frame.Sample(route, nextSignal), route.HalfWidth, western ? 3 : 2);
            if (last == lastSample) Portal(chunk, section, previous, width, false, harbour, name, western);
            section.Walls.Commit(chunk, "CeramicLining", walls).CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided;
            section.Ceiling.Commit(chunk, "SuspendedCeiling", ceiling).CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided;
            section.Hardware.Commit(chunk, "WalksAndServices", trim, false);
            section.Lamps.Commit(chunk, "TubeLights", lamps, false);
            if (section.Signals) section.Arrows.Commit(chunk, "OpenLanes", arrows, false);
        }
        var info = new TunnelInfo
        {
            S0 = startM, S1 = endM, Theme = world.Def.Theme, Name = name,
            Clearance = MinimumHeight, HalfWidth = width, Triangles = RuntimeAssets.CountTriangles(root),
        };
        world.Tunnels.Add(info);
        GD.Print($"[HongKongTunnels] {name} stations={startM:F1}-{endM:F1} triangles={info.Triangles} sections={root.GetChildCount()}");
    }

    private static void Extrude(Section section, Frame from, Frame to, float width, bool western, float startM, ref Vector2 wallLengths)
    {
        float top = width - 0.68f;
        float ceilingStart = (from.Distance - startM + 3f) % 24f;
        float ceilingEnd = ceilingStart + (to.Distance - from.Distance);
        section.Ceiling.QuadUV(from.At(-top, Roof), to.At(-top, Roof), to.At(top, Roof), from.At(top, Roof),
            new(ceilingStart, -top), new(ceilingEnd, -top), new(ceilingEnd, top), new(ceilingStart, top), Colors.White, Vector3.Down);
        for (int side = -1; side <= 1; side += 2)
        {
            float wall = side * width;
            float edge = side * top;
            float curb = side * (width - 0.88f);
            Vector3 inward = -from.Right * side;
            int wallIndex = side < 0 ? 0 : 1;
            float wallStart = wallLengths[wallIndex];
            float wallEnd = wallStart + from.At(wall, 0).DistanceTo(to.At(wall, 0));
            wallLengths[wallIndex] = wallEnd % 24f;
            section.Walls.QuadUV(from.At(wall, 0.22f), to.At(wall, 0.22f), to.At(wall, 5.67f), from.At(wall, 5.67f),
                new(wallStart, 0.22f), new(wallEnd, 0.22f), new(wallEnd, 5.67f), new(wallStart, 5.67f), Colors.White, inward);
            float corner = edge + side * Mathf.Sqrt2 * 0.68f;
            section.Ceiling.QuadUV(from.At(wall, 5.67f), to.At(wall, 5.67f), to.At(edge, Roof), from.At(edge, Roof),
                new(ceilingStart, corner), new(ceilingEnd, corner), new(ceilingEnd, edge), new(ceilingStart, edge), Colors.White, inward + Vector3.Down);
            void Strip(float left, float bottom, float right, float upper, Color color, Vector3 normal)
            {
                section.Hardware.Quad(from.At(left, bottom), to.At(left, bottom), to.At(right, upper), from.At(right, upper), color, normal);
            }
            Strip(curb, -0.18f, curb, 0.22f, Steel, inward);
            Strip(curb, 0.22f, wall, 0.22f, Concrete, Vector3.Up);
            Strip(wall, 4.54f, wall - side * 0.17f, 4.54f, DarkSteel, Vector3.Down);
            Strip(wall - side * 0.17f, 4.54f, wall - side * 0.17f, 4.62f, Steel, inward);
            float row = side * (western ? 3.35f : 3.10f);
            Strip(row - 0.24f, 6.23f, row + 0.24f, 6.23f, DarkSteel, Vector3.Down);
            Strip(row - 0.24f, 6.23f, row - 0.24f, Roof, Steel, -from.Right);
            Strip(row + 0.24f, 6.23f, row + 0.24f, Roof, Steel, from.Right);
        }
    }

    private static void Fittings(Section section, TrackRoute route, Frame frame, float width, bool western)
    {
        Frame from = Frame.Sample(route, frame.Distance - 1.86f);
        Frame to = Frame.Sample(route, frame.Distance + 1.86f);
        for (int side = -1; side <= 1; side += 2)
        {
            float row = side * (western ? 3.35f : 3.10f);
            section.Lamps.Quad(from.At(row - 0.19f, 6.13f), to.At(row - 0.19f, 6.13f),
                to.At(row + 0.19f, 6.13f), from.At(row + 0.19f, 6.13f), Colors.White, Vector3.Down);
            for (int lip = -1; lip <= 1; lip += 2)
            {
                float edge = row + lip * 0.19f;
                section.Hardware.Quad(from.At(edge, 6.13f), to.At(edge, 6.13f), to.At(edge + lip * 0.05f, 6.25f),
                    from.At(edge + lip * 0.05f, 6.25f), Steel, frame.Right * lip + Vector3.Down);
                Frame end = lip < 0 ? from : to;
                section.Lamps.Quad(end.At(row - 0.19f, 6.13f), end.At(row + 0.19f, 6.13f),
                    end.At(row + 0.24f, 6.25f), end.At(row - 0.24f, 6.25f), Colors.White, frame.Forward * lip);
            }
            section.Hardware.Box(frame.At(side * (width - 0.11f), 4.58f), new(0.24f, 0.22f, 0.06f), Steel, frame.Yaw);
            section.Lamps.Box(frame.At(side * (width - 0.05f), 1.01f), new(0.08f, 0.09f, 0.20f), Colors.White, frame.Yaw);
        }
    }

    private static void Cabinet(Section section, Frame frame, float width)
    {
        section.Hardware.Box(frame.At(width - 0.12f, 1.45f), new(0.26f, 1.75f, 1.12f), DarkSteel, frame.Yaw);
        section.Hardware.Box(frame.At(width - 0.25f, 1.45f), new(0.06f, 1.64f, 1.00f), FireRed, frame.Yaw);
        section.Hardware.Box(frame.At(width - 0.29f, 1.70f), new(0.025f, 0.53f, 0.55f), Steel, frame.Yaw);
        section.Hardware.Box(frame.At(width - 0.31f, 1.35f) + frame.Forward * 0.4f, new(0.08f, 0.31f, 0.04f), Concrete, frame.Yaw);
        section.Lamps.Box(frame.At(width - 0.17f, 2.43f), new(0.35f, 0.10f, 1.03f), Colors.White, frame.Yaw);
    }

    private static void Signals(Section section, Frame frame, float halfWidth, int lanes)
    {
        section.Signals = true;
        section.Hardware.Box(frame.At(0, 6.19f), new(halfWidth * 2, 0.19f, 0.22f), DarkSteel, frame.Yaw);
        for (int lane = 0; lane < lanes; lane++)
        {
            float lateral = halfWidth * ((2f * lane + 1) / lanes - 1f);
            Vector3 center = frame.At(lateral, 5.95f);
            section.Hardware.Box(center, new(0.92f, 0.70f, 0.24f), new("#181e22"), frame.Yaw);
            center -= frame.Forward * 0.13f;
            Vector3 right = frame.Right;
            Vector3 up = Vector3.Up;
            Vector3 basePoint = center - up * 0.20f;
            section.Arrows.Box(center + up * 0.04f, new(0.065f, 0.34f, 0.025f), Colors.White, frame.Yaw);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 corner = basePoint + right * side * 0.22f + up * 0.22f;
                section.Arrows.Quad(basePoint, corner, corner + up * 0.085f, basePoint + up * 0.085f, Colors.White, -frame.Forward);
            }
        }
    }

    private static void Portal(Node3D chunk, Section section, Frame frame, float width, bool entering, bool harbour, string name, bool western)
    {
        Vector3 outward = frame.Forward * (entering ? -1f : 1f);
        section.Hardware.Box(frame.At(0, 6.33f), new(width * 2f, 0.65f, 0.28f), Concrete, frame.Yaw);
        for (int side = -1; side <= 1; side += 2)
        {
            section.Hardware.Box(frame.At(width * side, 3.06f), new(0.28f, 6.35f, 0.35f), Concrete, frame.Yaw);
            section.Hardware.Box(frame.At((width - 0.10f) * side, 1.38f) + outward * 0.19f, new(0.20f, 2.5f, 0.06f), Steel, frame.Yaw);
            for (int marker = 0; marker < 6; marker++)
                section.Lamps.Box(frame.At((width - 0.10f) * side, 0.48f + marker * 0.35f) + outward * 0.23f, new(0.14f, 0.12f, 0.03f), Colors.White, frame.Yaw);
        }
        if (!entering || !harbour) return;
        Vector3 sign = frame.At(0, 6.12f) + outward * 0.23f;
        section.Hardware.Box(sign, new(10f, 0.95f, 0.16f), Teal, frame.Yaw);
        chunk.AddChild(new Label3D
        {
            Name = "CrossingName",
            Position = sign + outward * 0.10f,
            Rotation = new(0, Mathf.Atan2(outward.X, outward.Z), 0),
            Font = AppFonts.SansBold,
            Text = name + (western ? "   Western Harbour Crossing" : "   Cross-Harbour Tunnel"),
            FontSize = 72,
            PixelSize = 0.006f,
            OutlineSize = 0,
            DoubleSided = false,
        });
    }
}
