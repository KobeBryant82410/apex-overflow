using Godot;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace ApexOverflowNative;

internal static class SwissDistrict
{
    internal static bool GenevaOldTown(Vector2 point) => point.X is >= -60 and <= 780 && point.Y is >= -220 and <= 820;
    internal static bool Nations(Vector2 point) => point.X is > -1300 and < 900 && point.Y < -1250;
    internal static bool Altstadt(Vector2 point) => point.X is >= -20 and <= 720 && point.Y is >= -40 and <= 660;
    internal static bool ZurichWest(Vector2 point) => point.X is >= -1950 and <= -680 && point.Y is >= -1900 and <= -550;
    internal static bool Ouchy(Vector2 point) => point.X is > -800 and < 650 && point.Y > 800;
    internal static bool Cite(Vector2 point) => point.X is >= 40 and <= 1050 && point.Y is >= -1220 and <= -420;
    internal static bool Flon(Vector2 point) => point.X is >= -560 and <= -60 && point.Y is >= -900 and <= -220;
}

/// <summary>Street-facing detail in the same 3.2 m bays as FacadeBatch.StreetWall.</summary>
internal sealed class GenevaFrontage
{
    internal const float BaseY = 4.7f;
    internal const float Bay = 3.2f;

    internal static (int Count, float Margin) Layout(float length)
    {
        int count = Mathf.FloorToInt(length / Bay);
        return (count, (length - count * Bay) * 0.5f);
    }

    private const float SearchCell = 60f;
    private const float BlockSize = 160f;
    private enum Part { Shop, Window, Balcony, Awning, Cornice, ShopSign, HangingSign, Notice, FlowerBox, Chimney }
    private readonly record struct Instance(Transform3D Transform, Color Tint);
    private readonly Dictionary<Vector2I, List<Vector2>> _road = new();
    private readonly Dictionary<(Vector2I Cell, Part Part), List<Instance>> _blocks = new();
    private readonly RaceWorld _world;
    private readonly bool _showcase = RenderQuality.IsShowcase;
    private readonly bool _lite = RenderQuality.IsMultiplayerLite;
    private readonly float _reach = RenderQuality.IsShowcase ? 42f
        : RenderQuality.IsMultiplayerLite ? 26f : 32f;

    internal readonly record struct FacadeStyle(int Type, float Glazing, float Texture, float ShopChance, float Seed = 0f)
    {
        // Same dimensions drive the real window surrounds and the openings in the shader.
        public Vector3 Opening
        {
            get
            {
                var opening = Type switch
                {
                    1 => new Vector3(0.43f, 0.27f, 0.80f),
                    2 => new Vector3(0.92f, 0.11f, 0.94f),
                    3 => new Vector3(0.66f, 0.25f, 0.77f),
                    4 => new Vector3(0.84f, 0.30f, 0.76f),
                    5 => new Vector3(0.34f, 0.18f, 0.83f),
                    _ => new Vector3(0.50f, 0.25f, 0.79f),
                };
                float observedWidth = Glazing / (opening.Z - opening.Y);
                float maxWidth = Type is 0 or 1 or 5 ? 0.58f : 0.96f;
                opening.X = Mathf.Clamp(Mathf.Lerp(opening.X, observedWidth, 0.42f), 0.31f, maxWidth);
                return opening;
            }
        }
    }

    private readonly record struct Finish(Color Tint, FacadeStyle Style, float Storey);
    private readonly record struct DistrictTile(Vector2 Center, Finish[] Palette);
    private sealed record Survey(DistrictTile[] Districts, Dictionary<int, Finish> Buildings);
    private static readonly System.Lazy<Survey> Data = new(LoadDistricts);

    private static Finish ParseFinish(string record)
    {
        // RegBL period, floor height, archetype, balanced sRGB, glazing, shop probability, texture.
        string[] fields = record.Split(',');
        float glazing = float.Parse(fields[4], CultureInfo.InvariantCulture);
        float shopChance = float.Parse(fields[5], CultureInfo.InvariantCulture);
        int style = fields[0] switch
        {
            "0" => 5, // old town, tall narrow openings
            "1" => glazing < 0.20f ? 1 : 0,
            "2" => glazing < 0.26f ? 0 : 3,
            "3" => glazing < 0.32f ? 3 : 4,
            "4" => glazing < 0.25f ? 4 : 2,
            _ => glazing < 0.15f ? 1 : glazing < 0.31f ? 0 : 3,
        };
        float texture = float.Parse(fields[6], CultureInfo.InvariantCulture);
        float storey = Mathf.Clamp(float.Parse(fields[1], CultureInfo.InvariantCulture) / 10f, 2.5f, 4.8f);
        return new(new Color("#" + fields[3]), new FacadeStyle(style, glazing, texture, shopChance), storey);
    }

    private static Survey LoadDistricts()
    {
        const string root = "res://assets/models/geneva/";
        if (!RuntimeAssets.Exists(root + "facades.json") || !RuntimeAssets.Exists(root + "swiss-index.json"))
            return new([], new());
        using var facades = JsonDocument.Parse(RuntimeAssets.GetBytes(root + "facades.json"));
        using var index = JsonDocument.Parse(RuntimeAssets.GetBytes(root + "swiss-index.json"));
        var palette = new Dictionary<string, Finish[]>();
        foreach (var tile in facades.RootElement.GetProperty("tiles").EnumerateObject())
        {
            string[] rows = tile.Value.GetString()!.Split(';', System.StringSplitOptions.RemoveEmptyEntries);
            if (rows.Length > 0) palette[tile.Name] = System.Array.ConvertAll(rows, ParseFinish);
        }
        var tiles = new List<DistrictTile>();
        foreach (var tile in index.RootElement.GetProperty("tiles").EnumerateArray())
        {
            if (!palette.TryGetValue(tile.GetProperty("u").GetString()!, out var finishes)) continue;
            tiles.Add(new(new(tile.GetProperty("x").GetSingle(), tile.GetProperty("z").GetSingle()), finishes));
        }
        var buildings = new Dictionary<int, Finish>();
        if (RuntimeAssets.Exists(root + "matches.json"))
        {
            using var matches = JsonDocument.Parse(RuntimeAssets.GetBytes(root + "matches.json"));
            foreach (var match in matches.RootElement.EnumerateObject())
            {
                string tile = match.Value[0].GetString()!;
                int batch = match.Value[1].GetInt32();
                if (palette.TryGetValue(tile, out var rows) && (uint)batch < rows.Length)
                    buildings.Add(int.Parse(match.Name, CultureInfo.InvariantCulture), rows[batch]);
            }
        }
        GD.Print($"[Geneva] facade palettes={tiles.Count} matched={buildings.Count} source=RegBL/SITG");
        return new(tiles.ToArray(), buildings);
    }

    private static Finish LocalFinish(Vector2[] ring, int index, Color fallback, float height)
    {
        if (Data.Value.Buildings.TryGetValue(index, out var building)) return building;
        // Only unmatched footprints sample the nearest Swiss tile's palette.
        Vector2 center = Vector2.Zero;
        foreach (var vertex in ring) center += vertex;
        center /= ring.Length;
        float best = float.MaxValue;
        Finish[]? palette = null;
        foreach (var tile in Data.Value.Districts)
        {
            float distance = center.DistanceSquaredTo(tile.Center);
            if (distance >= best) continue;
            best = distance;
            palette = tile.Palette;
        }
        if (palette == null) return new(fallback, new FacadeStyle(index % 6, 0.25f, 0.16f, 0.75f), Bay);
        uint key = unchecked((uint)Mathf.RoundToInt(center.X * 10) * 73856093u ^
                             (uint)Mathf.RoundToInt(center.Y * 10) * 19349663u);
        int first = (int)(key % palette.Length);
        if (height <= 0f) return palette[first];
        for (int offset = 0; offset < palette.Length; offset++)
        {
            var candidate = palette[(first + offset) % palette.Length];
            float floors = height / candidate.Storey;
            if (Mathf.Abs(floors - Mathf.Round(floors)) < .2f) return candidate;
        }
        return palette[first];
    }

    private static readonly Color[] VieilleVille =
    {
        new("#efe7d6"), new("#ebe0ca"), new("#e2d2b5"), new("#e5d9c4"), new("#e3c48f"), new("#e9d2c2"), new("#d3d8c8"),
    };
    private static readonly Color[] Plainpalais =
    {
        new("#e9e1d1"), new("#ede3cc"), new("#e2c796"), new("#e6cdb6"), new("#dedbd2"), new("#e8cfc0"),
    };
    private static readonly Color[] EauxVives = { new("#f2ece0"), new("#efe7d5"), new("#ece0c4"), new("#f4efe6") };
    private static readonly Color[] Nations = { new("#e2dfd6"), new("#d6d7d3"), new("#ece8de"), new("#ddd7c9") };

    public static (Color Tint, FacadeStyle Style, float Storey) Appearance(Vector2[] ring, int index, Color fallback, float height = 0f)
    {
        var finish = LocalFinish(ring, index, fallback, height);
        Vector2 anchor = ring[0];
        uint key = Hash(index, finish.Style.Type, 29);
        Color tint;
        if (SwissDistrict.GenevaOldTown(anchor))
        {
            int tone = (key % 100) switch { < 15 => 4, < 27 => 5, < 33 => 6, _ => (int)(key >> 8) % 4 };
            tint = VieilleVille[tone];
        }
        else if (SwissDistrict.Nations(anchor)) tint = Nations[key % Nations.Length];
        else if (anchor.X > 1050 && anchor.Y is >= -800 and <= 700) tint = EauxVives[key % EauxVives.Length];
        else if (finish.Style.Type is 2 or 4) tint = Nations[key % Nations.Length];
        else tint = Plainpalais[key % Plainpalais.Length];
        float seed = ExteriorWallMaterial.Hash01(index, anchor, 0x8355A9F1u);
        return (tint.Lerp(finish.Tint, .08f), finish.Style with { Seed = seed }, finish.Storey);
    }

    private static readonly Color[] Canvas =
    {
        new("#962c23"), new("#104b41"), new("#174062"), new("#c18130"), new("#782333")
    };
    private static readonly Color[] SignPanels =
    {
        new("#e7ddc5"), new("#1d5548"), new("#8a3038"), new("#244a70"),
        new("#c79645"), new("#f0e8d7"), new("#313a3e"),
    };

    private static uint Hash(int building, int bay, int salt)
    {
        unchecked
        {
            uint value = (uint)(building + 1) * 73856093u;
            value ^= (uint)(bay + 1) * 19349663u;
            value ^= (uint)(salt + 1) * 83492791u;
            value ^= value >> 15;
            return value * 2246822519u;
        }
    }

    public GenevaFrontage(RaceWorld world)
    {
        _world = world;
        var route = world.Route;
        int stride = Mathf.Max(1, Mathf.FloorToInt(8f / route.Ds));
        for (int i = 0; i < route.Samples.Length; i += stride)
        {
            var p = route.Samples[i].Pos;
            Vector2 point = new(p.X, p.Z);
            var cell = (Vector2I)(point / SearchCell).Floor();
            if (!_road.TryGetValue(cell, out var samples)) _road[cell] = samples = new();
            samples.Add(point);
        }
    }

    private bool FacesRoad(Vector2 point, Vector2 outward)
    {
        var center = (Vector2I)(point / SearchCell).Floor();
        Vector2 nearest = Vector2.Zero;
        float best = _reach * _reach;
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
        {
            if (!_road.TryGetValue(center + new Vector2I(x, z), out var samples)) continue;
            foreach (Vector2 sample in samples)
            {
                float distance = sample.DistanceSquaredTo(point);
                if (distance >= best) continue;
                nearest = sample - point;
                best = distance;
            }
        }
        return nearest.Dot(outward) > 0.4f * Mathf.Sqrt(best);
    }

    private void Place(Part part, Vector3 origin, Basis basis, Color tint)
    {
        var cell = new Vector2I(Mathf.FloorToInt(origin.X / BlockSize), Mathf.FloorToInt(origin.Z / BlockSize));
        if (!_blocks.TryGetValue((cell, part), out var instances)) _blocks[(cell, part)] = instances = new();
        instances.Add(new(new Transform3D(basis, origin), tint));
    }

    private static readonly Color[] Ouchy = { new("#f2ecdf"), new("#efe5d0"), new("#f4efe4"), new("#eadfce") };
    private static readonly Color[] Cite =
    {
        new("#e8c992"), new("#e4c084"), new("#efe2c6"), new("#dfc392"), new("#ead4ad"), new("#e5c3aa"),
    };
    private static readonly Color[] Flon = { new("#c9b5a8"), new("#d3cfc6"), new("#b9b5ac"), new("#d4bcae") };
    private static readonly Color[] Residential = { new("#eadfc8"), new("#e6d2ad"), new("#d5d9cb"), new("#e8d3c5") };
    private static readonly Color[] LausanneCanvas = { new("#153d56"), new("#6e2637"), new("#275950") };

    internal static (Color Tint, FacadeStyle Style, float Storey) LausanneAppearance(Vector2 p, float height, int index)
    {
        uint key = Hash(index, 31, 13);
        float seed = ExteriorWallMaterial.Hash01(index, p, 0x8355A9F1u);
        if (SwissDistrict.Ouchy(p))
            return (Ouchy[key % Ouchy.Length], new(index % 2, .30f, .13f, .55f, seed), 3.45f);
        if (SwissDistrict.Cite(p))
        {
            int tone = key % 100 < 12 ? 5 : (int)(key >> 8) % 5;
            return (Cite[tone], new(index % 3 == 0 ? 1 : 5, .24f, .24f, .72f, seed), 3.08f);
        }
        if (SwissDistrict.Flon(p))
            return (Flon[key % Flon.Length], new(index % 5 == 0 ? 0 : 3 + index % 2, .42f, .23f, .38f, seed), 3.55f);
        if (height > 31 || (p.X < -850 && index % 4 == 0))
            return (new("#d1d3d2"), new(2, .64f, .16f, .15f, seed), 3.62f);
        return (Residential[key % Residential.Length], new(index % 2 == 0 ? 0 : 3, .33f, .15f, .19f, seed), 3.2f);
    }

    public void Add(Vector2[] ring, float height, int index, Color tint, FacadeStyle facade, float storey, float baseY = BaseY, string? cityId = null)
    {
        if (height < 3.1f || height < 0.95f * storey) return;
        string city = cityId ?? _world.Def.Id;
        int style = facade.Type;
        bool lausanne = city == "lausanne";
        bool ouchy = lausanne && SwissDistrict.Ouchy(ring[0]);
        bool cite = lausanne && SwissDistrict.Cite(ring[0]);
        bool genevaStone = city == "geneva" && style is 1 or 5;
        bool industrial = (city == "zurich" && SwissDistrict.ZurichWest(ring[0])) || (lausanne && SwissDistrict.Flon(ring[0]));
        bool storefront = style != 2 && index * 37 % 100 < facade.ShopChance * 100;
        Vector3 opening = facade.Opening;
        float width = opening.X, bottom = opening.Y, top = opening.Z;
        Color trim = cite ? tint.Lerp(new Color("#4b4d4f"), .55f)
            : industrial ? tint.Lerp(new Color("#d4d3cd"), .66f)
            : tint.Lightened(genevaStone ? .28f : .18f).Lerp(new Color("#f5efdf"), .38f);
        for (int i = 0; i < ring.Length; i++)
        {
            Vector2 edge = ring[(i + 1) % ring.Length] - ring[i];
            float length = edge.Length();
            if (length < Bay) continue;
            Vector2 dir = edge / length;
            Vector2 normal = new(dir.Y, -dir.X);
            if (!FacesRoad(ring[i] + edge * 0.5f, normal)) continue;

            // Local +Z points into the street. Limit relief to 0.78 m in the
            // 1 m strip between the 7.7 m building setback and the 6.7 m rail.
            Vector3 start = new(ring[i].X, baseY, ring[i].Y);
            Vector3 along = new(dir.X, 0f, dir.Y);
            Vector3 front = new(normal.X, 0f, normal.Y);
            var axes = new Basis(-along, Vector3.Up * (storey / Bay), front);
            var span = new Basis(-along * length, Vector3.Up, front);
            Vector3 middle = start + along * (length / 2f);
            Place(Part.Cornice, middle + Vector3.Up * height, span, trim);
            if (height > 4f) Place(Part.Cornice, middle + Vector3.Up * storey, span, trim);
            if (genevaStone && height > 11f)
                Place(Part.Cornice, middle + Vector3.Up * (height - .64f), span, trim);
            var frame = new Basis(-along * (width * Bay), Vector3.Up * ((top - bottom) * storey), front);
            var unit = new Basis(-along, Vector3.Up, front);
            var (bays, margin) = Layout(length);
            for (int j = 0; j < bays; j++)
            {
                Vector3 center = start + along * (margin + (j + 0.5f) * Bay);
                Place(Part.Shop, center, axes, tint);
                uint key = Hash(index, j, i);
                if (storefront && (key & (_showcase ? 1u : _lite ? 7u : 3u)) == 0u)
                    Place(Part.ShopSign, center, axes, SignPanels[(int)((key >> 3) % (uint)SignPanels.Length)]);
                if (storefront && (key & 31u) is 2u or 7u or 14u or 22u)
                    Place(Part.HangingSign, center + Vector3.Up * (storey * 0.91f), unit,
                        SignPanels[(int)((key >> 6) % (uint)SignPanels.Length)]);
                if (_showcase ? (key & 63u) is 5u or 13u or 29u or 45u : !_lite && (key & 63u) is 5u or 29u)
                    Place(Part.Notice, center + Vector3.Up * 1.48f, unit, Colors.White);
                if (storefront && (j + index) % 5 != 0)
                    Place(Part.Awning, center, axes, city == "zurich" ? ZurichCircuit.Canvas(index) : ouchy ? LausanneCanvas[index % LausanneCanvas.Length] : Canvas[index % Canvas.Length]);
                if (style == 2) continue;
                for (int floor = 1; floor <= 10 && (floor + top) * storey + 0.3f < height; floor++)
                {
                    Vector3 sill = center + Vector3.Up * ((floor + bottom) * storey);
                    Place(Part.Window, sill, frame, trim);
                    uint windowKey = Hash(index, j * 13 + floor, i + 97);
                    int flowerFloor = _showcase ? 4 : _lite ? 2 : 3;
                    uint flowerMask = _showcase ? 3u : _lite ? 15u : 7u;
                    if (floor <= flowerFloor && (windowKey & flowerMask) == 0u)
                        Place(Part.FlowerBox, sill, frame, Colors.White);
                    int balconyFloor = _showcase ? 4 : _lite ? 2 : 3;
                    if (!industrial && style is 0 or 1 or 5 && floor <= balconyFloor && (ouchy ? floor <= 2 : (j + index + floor) % 3 == 0))
                        Place(Part.Balcony, sill, axes, tint);
                }
            }
            uint chimneyMask = _showcase ? 1u : _lite ? 7u : 3u;
            if (height > 6f && length > 8.5f && (Hash(index, i, 173) & chimneyMask) == 0u)
                Place(Part.Chimney, middle - front * 1.15f + Vector3.Up * (height + 0.20f), unit, Colors.White);
        }
    }

    private static Shader? _facadeShader;

    public static ShaderMaterial CreateMaterial(string cityId)
    {
        _facadeShader ??= new Shader { Code = GenevaFacade.Code };
        var material = new ShaderMaterial
        {
            ResourceName = "GenevaFacades",
            Shader = _facadeShader,
        };
        ExteriorWallMaterial.Bind(material);
        material.SetShaderParameter("city_kind", cityId switch { "zurich" => 1, "lausanne" => 2, _ => 0 });
        return material;
    }

    private static Mesh Prototype(Part part)
    {
        var mesh = new MeshBatch();
        bool showcase = RenderQuality.IsShowcase;
        Color limestone = new("#f1e9d9"), iron = new("#283339"), brass = new("#bb9762");
        Color ink = new("#354249"), cream = new("#e7dcc2"), paper = new("#f1e8d3");
        Color terracotta = new("#815145"), foliage = new("#41633a"), moss = new("#294529");
        Color blossom = new("#b94a52"), paleBlossom = new("#ead6a0");
        void Box(float x, float y, float z, float width, float height, float depth, Color color, float yaw = 0f)
            => mesh.Box(new(x, y, z), new(width, height, depth), color, yaw);

        switch (part)
        {
            case Part.Shop:
                // The facade shader supplies the glass behind this deep reveal and transom.
                Box(0, 0.19f, 0.09f, Bay, 0.29f, 0.19f, iron);
                Box(0, 2.84f, 0.11f, Bay, 0.37f, 0.24f, iron);
                Box(0, 2.68f, 0.24f, Bay, 0.045f, 0.045f, brass);
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(side * 1.34f, 1.48f, 0.07f, 0.16f, 2.44f, 0.16f, iron);
                    Box(side * 1.50f, 1.48f, 0.11f, 0.16f, 2.44f, 0.24f, limestone);
                }
                Box(0, 1.48f, 0.049f, 0.065f, 2.44f, 0.10f, iron);
                Box(0, 2.16f, 0.045f, 2.60f, 0.07f, 0.09f, iron);
                Box(0, 0.035f, 0.15f, Bay, 0.07f, 0.30f, limestone.Darkened(0.24f));
                Box(0.42f, 1.38f, 0.19f, 0.032f, 0.42f, 0.045f, brass);
                break;
            case Part.Window:
                Box(0, -0.035f, 0.13f, 1.15f, 0.085f, 0.27f, limestone);
                Box(0, 1.03f, 0.06f, 1.12f, 0.07f, 0.14f, limestone);
                Box(-0.51f, 0.50f, 0.04f, 0.07f, 1f, 0.10f, limestone);
                Box(0.51f, 0.50f, 0.04f, 0.07f, 1f, 0.10f, limestone);
                Box(0, 0.50f, 0.025f, 0.027f, 1f, 0.06f, iron);
                Box(0, 0.72f, 0.025f, 1f, 0.03f, 0.06f, iron);
                break;
            case Part.Balcony:
                Box(0, -0.44f, 0.36f, 2.38f, 0.17f, 0.76f, limestone);
                Box(0, -0.54f, 0.34f, 2.29f, 0.07f, 0.67f, limestone.Darkened(0.22f));
                foreach (float bracket in new[] { -0.88f, 0.88f })
                    Box(bracket, -0.76f, 0.24f, 0.16f, 0.58f, 0.38f, limestone.Darkened(0.14f));
                Box(0, 0.55f, 0.68f, 2.26f, 0.06f, 0.07f, iron);
                Box(0, -0.24f, 0.68f, 2.26f, 0.04f, 0.04f, iron);
                int posts = showcase ? 11 : 7;
                for (int post = 0; post < posts; post++)
                {
                    float x = -1.08f + post * (2.16f / (posts - 1));
                    Box(x, 0.10f, 0.68f, 0.036f, 0.92f, 0.036f, iron);
                }
                foreach (float side in new[] { -1.08f, 1.08f })
                {
                    Box(side, 0.55f, 0.34f, 0.06f, 0.06f, 0.68f, iron);
                    Box(side, 0.10f, 0.34f, 0.04f, 0.92f, 0.04f, iron);
                }
                break;
            case Part.Awning:
                int stripes = showcase ? 5 : 3;
                float stripeWidth = 2.9f / stripes;
                for (int stripe = 0; stripe < stripes; stripe++)
                {
                    float x0 = -1.45f + stripe * stripeWidth, x1 = x0 + stripeWidth;
                    Color cloth = stripe % 2 == 0 ? Colors.White : new Color(0.78f, 0.78f, 0.78f);
                    mesh.Quad(new(x0, 3f, 0.23f), new(x1, 3f, 0.23f),
                        new(x1, 2.51f, 0.78f), new(x0, 2.51f, 0.78f), cloth, Vector3.Up);
                    Box((x0 + x1) * 0.5f, 2.43f, 0.77f, stripeWidth - 0.025f, 0.16f, 0.035f, cloth);
                }
                Box(0, 2.33f, 0.75f, 2.90f, 0.025f, 0.048f, iron);
                foreach (float side in new[] { -1.16f, 1.16f })
                    Box(side, 2.56f, 0.50f, 0.045f, 0.045f, 0.58f, iron);
                break;
            case Part.Cornice:
                Box(0, -0.14f, 0.10f, 1f, 0.18f, 0.21f, limestone.Darkened(0.2f));
                Box(0, -0.06f, 0.18f, 1f, 0.12f, 0.38f, limestone);
                break;
            case Part.ShopSign:
                Box(0, 2.61f, 0.25f, Bay * 0.68f, 0.39f, 0.085f, Colors.White);
                Box(0, 2.825f, 0.28f, Bay * 0.72f, 0.052f, 0.15f, iron);
                if (showcase) Box(0, 2.395f, 0.28f, Bay * 0.72f, 0.052f, 0.15f, iron);
                foreach (float side in new[] { -1.09f, 1.09f })
                    Box(side, 2.61f, 0.28f, 0.055f, 0.42f, 0.15f, iron);
                Box(-0.18f, 2.60f, 0.303f, Bay * 0.30f, 0.035f, 0.018f, ink);
                if (showcase)
                {
                    Box(0.35f, 2.60f, 0.303f, Bay * 0.12f, 0.035f, 0.018f, ink);
                    Box(-0.44f, 2.50f, 0.303f, Bay * 0.19f, 0.030f, 0.018f, brass);
                }
                break;
            case Part.HangingSign:
                Box(0, 0.84f, 0.34f, 0.055f, 0.055f, 0.70f, iron);
                Box(0, 0.70f, 0.50f, 0.045f, 0.24f, 0.045f, iron);
                foreach (float chain in new[] { -0.22f, 0.22f })
                    Box(0, 0.66f, 0.49f + chain, 0.022f, 0.17f, 0.022f, brass);
                Box(0, 0.40f, 0.49f, 0.070f, 0.63f, 0.70f, Colors.White);
                Box(0, 0.735f, 0.49f, 0.092f, 0.07f, 0.76f, iron);
                Box(0, 0.065f, 0.49f, 0.092f, 0.07f, 0.76f, iron);
                Box(0.045f, 0.42f, 0.49f, 0.018f, 0.25f, 0.42f, ink);
                Box(0.045f, 0.23f, 0.49f, 0.018f, 0.05f, 0.28f, ink);
                break;
            case Part.Notice:
                Box(0, 0, 0.085f, 1.08f, 1.22f, 0.060f, iron);
                Box(-0.13f, 0.06f, 0.123f, 0.70f, 0.92f, 0.026f, cream);
                Box(0.34f, -0.12f, 0.126f, 0.30f, 0.60f, 0.026f, paper);
                Box(-0.13f, 0.42f, 0.143f, 0.46f, 0.09f, 0.015f, new Color("#96433b"));
                int noticeLines = showcase ? 5 : 3;
                for (int line = 0; line < noticeLines; line++)
                    Box(-0.13f, 0.25f - line * (noticeLines == 5 ? 0.115f : 0.145f), 0.143f,
                        0.48f - (line % 2) * 0.10f, showcase ? 0.035f : 0.043f, 0.015f, ink);
                int posterLines = showcase ? 3 : 1;
                for (int line = 0; line < posterLines; line++)
                    Box(0.34f, -0.04f - line * 0.13f, 0.146f, 0.20f, 0.036f, 0.012f, new Color("#6c746c"));
                foreach (float pin in showcase ? new[] { -0.41f, 0.16f, -0.13f, 0.34f } : new[] { -0.41f, 0.16f })
                    Box(pin, 0.58f, 0.145f, 0.045f, 0.045f, 0.018f, brass);
                break;
            case Part.FlowerBox:
                Box(0, -0.105f, 0.28f, 0.76f, 0.18f, 0.22f, terracotta);
                Box(0, -0.005f, 0.28f, 0.82f, 0.045f, 0.26f, limestone.Darkened(0.18f));
                float[] plantX = showcase ? new[] { -0.31f, -0.17f, -0.03f, 0.12f, 0.28f }
                    : new[] { -0.27f, 0.01f, 0.26f };
                foreach (float x in plantX)
                {
                    float height = 0.16f + Mathf.Abs(x) * 0.10f;
                    mesh.Cylinder(new Vector3(x, 0.01f, 0.27f + (x > 0 ? 0.03f : -0.02f)),
                        0.12f, 0.075f, height, 6, x < -0.1f ? moss : foliage);
                }
                mesh.Cylinder(new Vector3(-0.18f, 0.19f, 0.27f), 0.06f, 0.028f, 0.07f, 5, blossom);
                mesh.Cylinder(new Vector3(0.18f, 0.21f, 0.27f), 0.06f, 0.028f, 0.07f, 5, paleBlossom);
                if (showcase)
                    mesh.Cylinder(new Vector3(0.02f, 0.23f, 0.27f), 0.06f, 0.028f, 0.07f, 5, blossom);
                break;
            case Part.Chimney:
                Box(0, 0.36f, 0, 0.72f, 1.25f, 0.72f, new Color("#8b6657"));
                Box(0, 0.54f, 0, 0.56f, 0.05f, 0.56f, new Color("#6f5147"));
                Box(0, 1.02f, 0, 0.86f, 0.12f, 0.86f, new Color("#635e5a"));
                Box(0, 1.18f, 0, 0.60f, 0.22f, 0.60f, new Color("#8a5f4e"));
                Box(0, 1.32f, 0, 0.72f, 0.055f, 0.72f, new Color("#555b60"));
                break;
        }
        return mesh.BuildMesh(part.ToString());
    }

    public void Commit(Node? targetParent = null)
    {
        var masonry = PbrMaterialLibrary.StreetFinish("smooth_pale_concrete");
        var wood = PbrMaterialLibrary.StreetFinish("natural_oak_grain");
        var metal = PbrMaterialLibrary.StreetFinish("satin_brushed_metal", .36f);
        var brick = PbrMaterialLibrary.StreetFinish("grey_clinker_brick");
        var ceramic = PbrMaterialLibrary.StreetFinish("aged_square_ceramic");
        var prototypes = new Dictionary<Part, Mesh>();
        int total = 0;
        foreach (var (key, instances) in _blocks)
        {
            if (!prototypes.TryGetValue(key.Part, out var mesh)) prototypes[key.Part] = mesh = Prototype(key.Part);
            var batch = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh, UseColors = true, InstanceCount = instances.Count
            };
            for (int i = 0; i < instances.Count; i++)
            {
                batch.SetInstanceTransform(i, instances[i].Transform);
                batch.SetInstanceColor(i, instances[i].Tint);
            }
            total += instances.Count;
            float rangeScale = _showcase ? 1f : _lite ? 0.72f : 0.86f;
            float authoredRange = key.Part switch
            {
                Part.Balcony or Part.Window or Part.Shop or Part.Chimney => 820f,
                Part.Cornice or Part.Awning or Part.ShopSign or Part.HangingSign => 680f,
                Part.FlowerBox or Part.Notice => 420f,
                _ => 600f,
            };
            authoredRange *= rangeScale * (_world.Def.Id == "zurich" ? .43f : 1f);
            float visibilityEnd = SceneLayerPolicy.ActorVisibility(authoredRange);
            float visibilityMargin = SceneLayerPolicy.ActorFade(visibilityEnd);
            if (targetParent != null)
            {
                visibilityEnd = Mathf.Clamp(authoredRange * 0.65f, 220f, 560f);
                visibilityMargin = 24f;
            }
            (targetParent ?? _world).AddChild(new MultiMeshInstance3D
            {
                Name = $"Geneva{key.Part}_{key.Cell.X}_{key.Cell.Y}",
                Multimesh = batch,
                MaterialOverride = key.Part switch
                {
                    Part.Chimney => brick,
                    Part.ShopSign or Part.Notice => wood,
                    Part.FlowerBox => ceramic,
                    Part.Cornice or Part.Balcony or Part.Shop or Part.Window => masonry,
                    _ => metal,
                },
                VisibilityRangeEnd = visibilityEnd,
                VisibilityRangeEndMargin = visibilityMargin,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                CastShadow = key.Part is Part.Awning or Part.Balcony or Part.Cornice or Part.Chimney or Part.HangingSign
                    ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        GD.Print($"[{_world.Def.Layout}Frontage] instances={total} groups={_blocks.Count}");
    }
}
