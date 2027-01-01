using Godot;

namespace ApexOverflowNative;

/// <summary>CC0 真实陶土/板岩屋面 PBR 数组；贴图缺失时回退到程序化瓦片纹理。</summary>
internal static class GenevaRoofMaterial
{
    private const string Root = "res://assets/materials/roof/";
    private static readonly string[] Keys = { "terracotta_clay_roof", "dark_clay_roof_tiles", "alpine_slate_roof" };
    private static bool _loaded;
    private static bool _ready;
    private static Texture2DArray? _albedo;
    private static Texture2DArray? _normal;
    private static Texture2DArray? _orm;

    private static readonly Color[] Terracotta = { new("#9c4b36"), new("#a8553d"), new("#934634"), new("#8a4938") };
    private static readonly Color[] VaudTile = { new("#9e4d36"), new("#a9573e"), new("#92452f") };
    private static readonly Color[] Umber = { new("#5d4639"), new("#6a5042"), new("#614c42") };
    private static readonly Color[] Slate = { new("#535c66"), new("#5e6772"), new("#4e5762"), new("#5a6470") };
    private static readonly Color[] Flat = { new("#858482"), new("#8e8c88"), new("#777978") };

    internal static Color EncodeTile(Color tintSrgb, int roofLayer) =>
        new(tintSrgb.R, tintSrgb.G, tintSrgb.B, (Mathf.Clamp(roofLayer, 0, 2) + 0.5f) * 0.25f);

    internal static void SelectRoof(string cityId, Vector2 anchor, float height, int index,
        out Color color, out int layer, bool flatCap = false)
    {
        int variation = (int)(ExteriorWallMaterial.Hash01(index, anchor, 0xA20FDA75u) * 65536f);
        int choice = variation % 100;
        int shade = variation / 100;
        if (flatCap)
        {
            layer = 2;
            color = Flat[shade % Flat.Length];
            return;
        }

        bool zurich = cityId == "zurich", lausanne = cityId == "lausanne";
        if ((zurich && SwissDistrict.ZurichWest(anchor)) || (lausanne && SwissDistrict.Flon(anchor)))
        {
            layer = 2;
            color = height > 30f ? new("#63696e") : new("#50565c");
            return;
        }

        if (lausanne && SwissDistrict.Ouchy(anchor)) layer = choice < 70 ? 2 : 0;
        else if (lausanne) layer = choice < 25 ? 1 : 0;
        else if (zurich) layer = choice < 20 ? 2 : choice < 38 ? 1 : 0;
        else layer = choice < 12 ? 2 : choice < 34 ? 1 : 0;
        color = layer switch
        {
            2 => Slate[shade % Slate.Length],
            1 => Umber[shade % Umber.Length],
            _ when zurich => ZurichCircuit.Tile(shade % 4),
            _ when lausanne => VaudTile[shade % VaudTile.Length],
            _ => Terracotta[shade % Terracotta.Length],
        };
    }

    private static readonly string ShaderCode = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

        uniform sampler2DArray roof_albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2DArray roof_normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2DArray roof_orm_tex : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform float roof_tex_ready = 0.0;

        varying vec3 roof_color;
        varying vec2 roof_xz;
        varying vec3 roof_world;
        varying vec3 roof_world_n;

        float hash21(vec2 p) {
            vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
            q += dot(q, q.yzx + 33.33);
            return fract((q.x + q.y) * q.z);
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), u.x),
                mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x), u.y);
        }

        vec3 roof_srgb_to_linear(vec3 c) {
            return mix(c / 12.92, pow((c + vec3(0.055)) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
        }

        vec3 roof_mean_color(int layer) {
            if (layer == 0) return vec3(0.20583, 0.06866, 0.02971);
            if (layer == 1) return vec3(0.03150, 0.03032, 0.03640);
            return vec3(0.03754, 0.04055, 0.03754);
        }

        void vertex() {
            roof_color = roof_srgb_to_linear(COLOR.rgb);
            roof_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            roof_xz = roof_world.xz;
            roof_world_n = normalize(mat3(MODEL_MATRIX) * NORMAL);
        }

        void fragment() {
            float px = max(fwidth(roof_xz.x), fwidth(roof_xz.y));
            float detail = 1.0 - smoothstep(0.06, 0.34, px);
            int layer = COLOR.a < 0.875 ? clamp(int(floor(COLOR.a * 4.0)), 0, 2)
                : (roof_color.r > roof_color.b * 1.3 ? 0 : 2);
            vec3 perturbed = normalize(roof_world_n);

            if (roof_tex_ready > 0.5) {
                vec2 tile_xy = layer < 2 ? vec2(2.9) : vec2(2.2);
                vec3 wn = perturbed;
                vec3 across = cross(vec3(0.0, 1.0, 0.0), wn);
                vec3 tangent = dot(across, across) > 0.0001 ? normalize(across) : vec3(1.0, 0.0, 0.0);
                vec3 uphill = cross(wn, tangent);
                vec2 uv = vec2(dot(roof_world, tangent), -dot(roof_world, uphill)) / tile_xy;
                float layer_f = float(layer);
                vec3 tex = roof_srgb_to_linear(texture(roof_albedo_tex, vec3(uv, layer_f)).rgb);
                vec3 orm = texture(roof_orm_tex, vec3(uv, layer_f)).rgb;
                vec3 nt = texture(roof_normal_tex, vec3(uv, layer_f)).xyz * 2.0 - 1.0;
                vec3 luma = vec3(0.2126, 0.7152, 0.0722);
                float relief = dot(tex, luma) / dot(roof_mean_color(layer), luma);
                vec3 base = roof_color * pow(clamp(relief, 0.25, 3.0), 0.78);
                float macro = noise2(roof_world.xz * 0.075);
                base *= mix(0.94, 1.06, macro);

                float uv_px = length(fwidth(uv));
                float normal_fade = 1.0 - smoothstep(0.08, 0.32, uv_px);
                perturbed = normalize(wn + (tangent * nt.x + uphill * nt.y) * 0.92 * normal_fade);
                ALBEDO = base;
                ROUGHNESS = clamp(orm.g + (macro - 0.5) * 0.06, layer == 0 ? 0.30 : 0.42, 0.94);
                AO = mix(1.0, orm.r, 0.78);
            } else {
                vec2 tile = vec2(roof_xz.x * 0.74 + roof_xz.y * 0.18, roof_xz.y * 1.42);
                vec2 cell = fract(tile);
                float course = smoothstep(0.06, 0.0, abs(cell.y - 0.03));
                float joint = smoothstep(0.035, 0.0, abs(fract(tile.x + floor(tile.y) * 0.5) - 0.5));
                float variation = hash21(floor(tile) * 1.71 + 13.0);
                vec3 base = roof_color * (0.86 + 0.19 * variation);
                base *= 1.0 - detail * (course * 0.24 + joint * 0.12);
                float weather = noise2(roof_xz * 0.055) * (1.0 - detail * 0.5);
                base = mix(base, base * vec3(0.70, 0.78, 0.67), smoothstep(0.59, 0.84, weather) * 0.34);
                ALBEDO = base * (0.94 + 0.10 * noise2(roof_xz * 0.43));
                ROUGHNESS = mix(0.78, 0.91, smoothstep(0.55, 0.86, weather));
                AO = 1.0;
            }

            NORMAL = normalize(mat3(VIEW_MATRIX) * perturbed);
            METALLIC = 0.0;
            SPECULAR = 0.34;
        }
        """;

    private static Shader? _shader;

    public static ShaderMaterial Create()
    {
        EnsureLoaded();
        _shader ??= new Shader { Code = ShaderCode };
        var material = new ShaderMaterial
        {
            ResourceName = "GenevaRoofTiles",
            Shader = _shader,
        };
        if (_albedo != null) material.SetShaderParameter("roof_albedo_tex", _albedo);
        if (_normal != null) material.SetShaderParameter("roof_normal_tex", _normal);
        if (_orm != null) material.SetShaderParameter("roof_orm_tex", _orm);
        material.SetShaderParameter("roof_tex_ready", _ready ? 1.0f : 0.0f);
        return material;
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        var albedo = new Image[Keys.Length];
        var normal = new Image[Keys.Length];
        var orm = new Image[Keys.Length];
        bool ok = true;
        for (int i = 0; i < Keys.Length; i++)
        {
            Image? a = Load($"{Root}{Keys[i]}_albedo.jpg", false);
            Image? n = Load($"{Root}{Keys[i]}_normal.png", true);
            Image? o = Load($"{Root}{Keys[i]}_orm.jpg", false);
            if (a == null || n == null || o == null) ok = false;
            else
            {
                albedo[i] = a;
                normal[i] = n;
                orm[i] = o;
            }
        }
        if (!ok)
        {
            GD.PushWarning("[RoofPBR] texture set incomplete; using procedural fallback.");
            return;
        }
        _albedo = new Texture2DArray();
        _normal = new Texture2DArray();
        _orm = new Texture2DArray();
        Error ea = _albedo.CreateFromImages(new Godot.Collections.Array<Image>(albedo));
        Error en = _normal.CreateFromImages(new Godot.Collections.Array<Image>(normal));
        Error eo = _orm.CreateFromImages(new Godot.Collections.Array<Image>(orm));
        _ready = ea == Error.Ok && en == Error.Ok && eo == Error.Ok;
        GD.Print($"[RoofPBR] loaded {Keys.Length} roof PBR layers ready={_ready}");
    }

    private static Image? Load(string path, bool png)
    {
        if (!RuntimeAssets.Exists(path)) return null;
        var image = new Image();
        byte[] bytes = RuntimeAssets.GetBytes(path);
        Error err = png ? image.LoadPngFromBuffer(bytes) : image.LoadJpgFromBuffer(bytes);
        if (err != Error.Ok) return null;
        image.Convert(Image.Format.Rgba8);
        image.GenerateMipmaps();
        return image;
    }
}
