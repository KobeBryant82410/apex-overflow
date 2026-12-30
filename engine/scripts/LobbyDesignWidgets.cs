using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class TrackArtwork
{
    internal static Color Accent(string? id) => id switch
    {
        "redwood-rally" => new("#61f1b4"), "dune-canyon" => new("#ffad60"),
        "neon-metropolis" => new("#e59aff"), "endless-horizon" => new("#71caff"),
        "workshop" => new("#889eff"), _ => LobbyPalette.Cyan
    };

    // Small cached relief prints. The track polyline and elevation remain real route data.
    private static readonly Dictionary<string,ImageTexture> Prints = new();
    internal static ImageTexture Print(string id)
    {
        if (Prints.TryGetValue(id,out var cached)) return cached;
        const int width=384, height=192;
        using var noise=new FastNoiseLite { Seed=177, Frequency=.012f, FractalOctaves=4,
            FractalType=FastNoiseLite.FractalTypeEnum.Fbm };
        Color ink=Accent(id);
        var pixels=new byte[width*height*4];
        var grain=new System.Random(287);
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            float z=noise.GetNoise2D(x,y);
            float t=id switch
            {
                "neon-metropolis" => Mathf.Min((x+y/2)%31,(y+width-x/2)%21),
                "workshop" => Mathf.Min(x%20,y%20),
                "dune-canyon" => y*.058f+z*2.9f+x*.011f,
                "endless-horizon" => y*.043f+z*1.8f-x*.017f,
                _ => z*6.6f
            };
            float line=id is "workshop" or "neon-metropolis" ? (t==0?1:0) :
                1-Mathf.SmoothStep(.02f,.135f,Mathf.Abs(t-Mathf.Round(t)));
            float strength=.18f + .12f*z + .21f*line + grain.NextSingle()*.055f;
            int offset=(y*width+x)*4;
            pixels[offset]= (byte)ink.R8; pixels[offset+1]= (byte)ink.G8; pixels[offset+2]= (byte)ink.B8;
            pixels[offset+3]=(byte)(255*strength);
        }
        using var image=Image.CreateFromData(width,height,false,Image.Format.Rgba8,pixels);
        return Prints[id]=ImageTexture.CreateFromImage(image);
    }
}

/// <summary>
/// 赛事转播级大厅的唯一色彩体系：深空墨蓝底、极光青主强调、熔岩橙仅用于难度与警示。
/// 其余均为中性文字/分隔线，不允许再混入旧版霓虹粉紫或赛道主题色。
/// </summary>
public static class LobbyPalette
{
    public static readonly Color Bg = new("#0A0F1A");
    public static readonly Color BgDeep = new("#060A12");
    public static readonly Color Cyan = new("#2EE6D6");
    public static readonly Color CyanBright = new("#7CF4EA");
    public static readonly Color CyanDim = new("#1AA9A0");
    public static readonly Color Orange = new("#FF6A2B");
    public static readonly Color Text = new("#EAF2FF");
    public static readonly Color Muted = new("#B0C3DD");
    public static readonly Color MutedDim = new("#91A9C7");

    public static Color A(Color color, float alpha) => new(color.R, color.G, color.B, alpha);
}

/// <summary>随包字体的大厅专用字重与字距变体（全部来自现有 OFL 字体）。</summary>
public static class LobbyFonts
{
    private static Font? _cjkHeavy;
    private static Font? _cjkMedium;
    private static Font? _barlowBold;
    private static Font? _barlowSemi;
    private static Font? _caps;
    private static Font? _capsWide;
    private static Font? _numericCaps;
    private static Font? _titleMixed;

    private static Font LoadFile(string file, Font fallback)
    {
        string path = RuntimeAssets.Resolve("res://assets/fonts/" + file);
        if (!FileAccess.FileExists(path)) return fallback;
        var font = new FontFile();
        if (font.LoadDynamicFont(path) != Error.Ok) return fallback;
        var variation = new FontVariation { BaseFont = font };
        variation.Fallbacks = new Godot.Collections.Array<Font> { AppFonts.Sans };
        return variation;
    }

    public static Font CjkRegular => AppFonts.Sans;

    public static Font CjkMedium => _cjkMedium ??= new FontVariation
    {
        BaseFont = AppFonts.Sans,
        VariationEmbolden = 0.30f,
    };

    public static Font CjkHeavy => _cjkHeavy ??= new FontVariation
    {
        BaseFont = AppFonts.Sans,
        VariationEmbolden = 0.92f,
    };

    public static Font BarlowBold => _barlowBold ??= LoadFile("BarlowCondensed-Bold.ttf", AppFonts.Display);

    public static Font BarlowSemi => _barlowSemi ??= LoadFile("BarlowCondensed-SemiBold.ttf", AppFonts.Display);

    public static Font Numeric => AppFonts.Numeric;

    /// <summary>小字号 + 大写英文副标 + 字距加宽。</summary>
    public static Font Caps => _caps ??= new FontVariation
    {
        BaseFont = BarlowSemi,
        SpacingGlyph = 2,
        Fallbacks = new Godot.Collections.Array<Font> { AppFonts.Sans },
    };

    public static Font CapsWide => _capsWide ??= new FontVariation
    {
        BaseFont = BarlowSemi,
        SpacingGlyph = 3,
        Fallbacks = new Godot.Collections.Array<Font> { AppFonts.Sans },
    };

    public static Font NumericCaps => _numericCaps ??= new FontVariation
    {
        BaseFont = AppFonts.Numeric,
        SpacingGlyph = 1,
        Fallbacks = new Godot.Collections.Array<Font> { AppFonts.Sans },
    };

    /// <summary>英文/数字采用 Barlow Condensed，中文自动回退到重字重思源黑体。</summary>
    public static Font TitleMixed => _titleMixed ??= new FontVariation
    {
        BaseFont = BarlowBold,
        Fallbacks = new Godot.Collections.Array<Font> { CjkHeavy },
    };
}

/// <summary>CanvasItem 文本与图形的统一排版工具，保证基线与对齐一致。</summary>
public static class LobbyDraw
{
    public static float Measure(Font font, string text, int size)
        => font.GetStringSize(text, HorizontalAlignment.Left, -1f, size).X;

    public static float LineHeight(Font font, int size) => font.GetAscent(size) + font.GetDescent(size);

    public static void Text(CanvasItem item, Font font, string text, float x, float top, int size, Color color,
        float width = -1f, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        float baseline = top + font.GetAscent(size);
        item.DrawString(font, new Vector2(x, baseline), text, align, width, size, color);
    }

    public static void TextCenteredV(CanvasItem item, Font font, string text, float x, float centerY, int size,
        Color color, float width = -1f, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        float height = LineHeight(font, size);
        Text(item, font, text, x, centerY - height * 0.5f, size, color, width, align);
    }

    public static string Fit(Font font, string text, int size, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || Measure(font, text, size) <= maxWidth) return text;
        string ell = "…";
        float ellW = Measure(font, ell, size);
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Measure(font, text[..mid], size) + ellW <= maxWidth) lo = mid;
            else hi = mid - 1;
        }
        return lo <= 0 ? ell : text[..lo].TrimEnd() + ell;
    }

    public static void Tracked(CanvasItem item, Font font, string text, float x, float top, int size, Color color,
        float width = -1f, HorizontalAlignment align = HorizontalAlignment.Left)
        => Text(item, font, text, x, top, size, color, width, align);

    public static StyleBoxFlat Rounded(Color fill, Color border, float borderWidth, int radius, float padH = 0f, float padV = 0f)
    {
        return new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            BorderWidthLeft = (int)MathF.Round(borderWidth),
            BorderWidthRight = (int)MathF.Round(borderWidth),
            BorderWidthTop = (int)MathF.Round(borderWidth),
            BorderWidthBottom = (int)MathF.Round(borderWidth),
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV,
        };
    }
}

/// <summary>
/// 真实背景模糊的毛玻璃：对屏幕缓冲做双环高斯采样，输出 1px 细描边与统一圆角。
/// 透明底布不发光，只负责降噪与提高文字可读性。
/// </summary>
public sealed partial class LobbyGlass : ColorRect
{
    private const string GlassShaderCode = """
shader_type canvas_item;
render_mode unshaded;

uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_linear;
uniform vec2 rect_size = vec2(360.0, 540.0);
uniform float radius = 16.0;
uniform vec4 tint : source_color = vec4(0.039, 0.059, 0.102, 0.15);
uniform vec4 border_color : source_color = vec4(0.918, 0.949, 1.0, 0.15);
uniform float blur_px = 3.4;
uniform float dim = 0.72;
uniform float sheen = 0.025;

float rounded_box(vec2 p, vec2 half_size, float r) {
    vec2 q = abs(p) - (half_size - vec2(r));
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
}

vec3 ring_sample(vec2 uv, vec2 pixel_size, float spread) {
    vec2 px = pixel_size * spread;
    vec2 xy = px;
    vec2 diag = vec2(px.x, px.y) * 0.7071;
    vec3 c = texture(screen_tex, uv).rgb * 0.1875;
    c += (texture(screen_tex, uv + vec2(xy.x, 0.0)).rgb + texture(screen_tex, uv - vec2(xy.x, 0.0)).rgb
        + texture(screen_tex, uv + vec2(0.0, xy.y)).rgb + texture(screen_tex, uv - vec2(0.0, xy.y)).rgb) * 0.109375;
    c += (texture(screen_tex, uv + diag).rgb + texture(screen_tex, uv - diag).rgb
        + texture(screen_tex, uv + vec2(diag.x, -diag.y)).rgb + texture(screen_tex, uv + vec2(-diag.x, diag.y)).rgb) * 0.08203125;
    return c;
}

void fragment() {
    vec2 p = (UV - vec2(0.5)) * rect_size;
    float d = rounded_box(p, rect_size * 0.5, radius);
    float mask = smoothstep(0.65, -0.65, d);
    vec3 wide = ring_sample(SCREEN_UV, SCREEN_PIXEL_SIZE, blur_px * 2.15);
    vec3 bg = mix(ring_sample(SCREEN_UV, SCREEN_PIXEL_SIZE, blur_px), wide, 0.52);
    bg *= dim;
    vec3 col = mix(bg, tint.rgb, tint.a);

    // 极轻微的自上而下玻璃高光，仅用于材质感，不形成第二层边框。
    float top_light = pow(clamp(1.0 - UV.y, 0.0, 1.0), 2.6) * sheen;
    col += vec3(0.80, 0.90, 1.0) * top_light;

    // 1px 内描边。
    float line = 1.0 - smoothstep(0.35, 1.15, abs(d + 0.45));
    col = mix(col, border_color.rgb, clamp(line * border_color.a, 0.0, 1.0));
    COLOR = vec4(col, mask);
}
""";

    private ShaderMaterial? _material;
    private Vector2 _configuredSize = Vector2.Zero;

    public void Configure(Vector2 size, float radius = 16f, Color? tint = null, Color? border = null,
        float blur = 3.4f, float dim = 0.72f, float sheen = 0.025f, int zIndex = 0)
    {
        Size = size;
        MouseFilter = Control.MouseFilterEnum.Ignore;
        ZIndex = zIndex;
        _material = new ShaderMaterial { Shader = new Shader { Code = GlassShaderCode }, ResourceName = "LobbyGlass" };
        Material = _material;
        _material.SetShaderParameter("rect_size", size);
        _material.SetShaderParameter("radius", radius);
        _material.SetShaderParameter("tint", tint ?? new Color(0.039f, 0.059f, 0.102f, 0.15f));
        _material.SetShaderParameter("border_color", border ?? LobbyPalette.A(LobbyPalette.Text, 0.15f));
        _material.SetShaderParameter("blur_px", blur);
        _material.SetShaderParameter("dim", dim);
        _material.SetShaderParameter("sheen", sheen);
        _configuredSize = size;
    }

    public void SetSizeAndSync(Vector2 size)
    {
        Size = size;
        if (_material != null && _configuredSize != size)
        {
            _configuredSize = size;
            _material.SetShaderParameter("rect_size", size);
        }
    }
}

/// <summary>全屏氛围层：暗角、轻微胶片颗粒与面板后的柔和压暗，不含任何额外彩色。</summary>
public sealed partial class LobbyGradeOverlay : ColorRect
{
    private const string GradeShaderCode = """
shader_type canvas_item;
render_mode unshaded;

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

void fragment() {
    vec2 uv = UV;
    // 边缘暗角：中心留给车辆，越向四角越沉入深空墨蓝。
    vec2 q = (uv - vec2(0.5)) * vec2(1.12, 1.0);
    float r = length(q);
    float vig = smoothstep(0.34, 0.82, r);
    vig = pow(vig, 1.45);

    // 左右与底部轻微压暗，帮助文字从摄影棚里浮出来，不形成硬边色块。
    float left = smoothstep(0.30, 0.0, uv.x);
    float right = smoothstep(0.73, 1.0, uv.x);
    float bottom = smoothstep(0.68, 0.88, uv.y);
    float top = smoothstep(0.075, 0.0, uv.y);
    float scrim = max(max(left * 0.54, right * 0.50), max(bottom * 0.90, top * 0.55));
    float alpha = 1.0 - (1.0 - vig * 0.74) * (1.0 - scrim * 0.70);

    // 极轻胶片颗粒：以亮度噪声调制透明度，静态帧也保持干净。
    float n = hash12(floor(FRAGCOORD.xy) + vec2(floor(TIME * 24.0) * 17.0, floor(TIME * 24.0) * 9.0));
    float grain = (n - 0.5) * 0.035;
    vec3 navy = vec3(0.016, 0.026, 0.046);
    COLOR = vec4(navy + vec3(grain), clamp(alpha + abs(grain) * 0.35, 0.0, 1.0));
}
""";

    public override void _Ready()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore;
        Color = Colors.White;
        Material = new ShaderMaterial { Shader = new Shader { Code = GradeShaderCode }, ResourceName = "LobbyGrade" };
    }
}

/// <summary>标签胶囊行：单层 1px 细描边，自动换行，最多显示两行。</summary>
public sealed partial class LobbyTagsStrip : Control
{
    private string[] _tags = Array.Empty<string>();

    public void SetTags(string[]? tags)
    {
        _tags = tags ?? Array.Empty<string>();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_tags.Length == 0) return;
        Font font = LobbyFonts.CjkRegular;
        const int fontSize = 11;
        const float h = 22f;
        const float gap = 7f;
        const float rowGap = 6f;
        float x = 0f, y = 0f;
        float baseline = font.GetAscent(fontSize);
        for (int i = 0; i < _tags.Length; i++)
        {
            string label = LobbyDraw.Fit(font, "#" + _tags[i], fontSize, Size.X - 26f);
            float w = MathF.Ceiling(LobbyDraw.Measure(font, label, fontSize) + 22f);
            if (x > 0f && x + w > Size.X)
            {
                if (y + h + rowGap + h > Size.Y + 0.5f) break;
                x = 0f;
                y += h + rowGap;
            }
            var sb = LobbyDraw.Rounded(new Color(0.918f, 0.949f, 1f, 0.045f), new Color(0.918f, 0.949f, 1f, 0.11f), 1f, 6);
            DrawStyleBox(sb, new Rect2(x, y, w, h));
            LobbyDraw.TextCenteredV(this, font, label, x + 11f, y + h * 0.5f, fontSize, new Color("#C5D4E8"));
            x += w + gap;
        }
    }
}

/// <summary>
/// 路线轮廓：真实 TrackRoute 采样 → 高程着色粗线（低海拔蓝灰 → 中性白 → 极光青）、
/// 半透明填充、起终点标记与行驶方向箭头。workshop 每次重掷会通过 seed 重新生成。
/// </summary>
public sealed partial class LobbyRouteProfile : Control
{
    private sealed class Shape
    {
        public Vector2[] XZ = Array.Empty<Vector2>();
        public float[] Elev = Array.Empty<float>();
        public bool Closed;
        public float MinY;
        public float MaxY;
        public string Key = "";
        public long Stamp;
    }

    private const int MaxCache = 14;
    private static readonly Dictionary<string, Shape> Cache = new();
    private static long _stamp;
    private Shape? _shape;
    private TrackDef? _def;

    public void SetRoute(TrackDef def)
    {
        _def = def;
        string key = $"{def.Id}|{def.Seed}|{def.LengthMeters:0}|{(int)def.Theme}|{def.HalfWidth:0.0}|{def.ElevationAmp:0.0}";
        if (!Cache.TryGetValue(key, out Shape? shape))
        {
            var route = new TrackRoute(def);
            int target = 280;
            int stride = Math.Max(1, route.Samples.Length / target);
            var xz = new List<Vector2>(target + 2);
            var elev = new List<float>(target + 2);
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < route.Samples.Length; i += stride)
            {
                Vector3 p = route.Samples[i].Pos;
                xz.Add(new Vector2(p.X, p.Z));
                elev.Add(p.Y);
                minY = MathF.Min(minY, p.Y);
                maxY = MathF.Max(maxY, p.Y);
            }
            if (route.Closed && xz.Count > 0)
            {
                xz.Add(xz[0]);
                elev.Add(elev[0]);
            }
            else if (!route.Closed && route.Samples.Length > 0)
            {
                Vector3 tail = route.Samples[^1].Pos;
                if (xz.Count == 0 || xz[^1].DistanceTo(new Vector2(tail.X, tail.Z)) > 1f)
                {
                    xz.Add(new Vector2(tail.X, tail.Z));
                    elev.Add(tail.Y);
                    minY = MathF.Min(minY, tail.Y);
                    maxY = MathF.Max(maxY, tail.Y);
                }
            }
            shape = new Shape
            {
                XZ = xz.ToArray(),
                Elev = elev.ToArray(),
                Closed = route.Closed,
                MinY = minY,
                MaxY = maxY,
                Key = key,
                Stamp = ++_stamp,
            };
            if (Cache.Count >= MaxCache)
            {
                string? oldest = null;
                long oldestStamp = long.MaxValue;
                foreach (KeyValuePair<string, Shape> kv in Cache)
                {
                    if (kv.Value.Stamp < oldestStamp) { oldestStamp = kv.Value.Stamp; oldest = kv.Key; }
                }
                if (oldest != null) Cache.Remove(oldest);
            }
            Cache[key] = shape;
        }
        else
        {
            shape.Stamp = ++_stamp;
        }
        _shape = shape;
        QueueRedraw();
    }

    public void ClearRoute()
    {
        _def = null;
        _shape = null;
        QueueRedraw();
    }

    private Color ElevationColor(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        Color low = new("#6F86A6");
        Color mid = LobbyPalette.Text;
        Color high = TrackArtwork.Accent(_def?.Id);
        return t <= 0.5f ? low.Lerp(mid, t * 2f) : mid.Lerp(high, (t - 0.5f) * 2f);
    }

    public override void _Draw()
    {
        if (_shape == null || _shape.XZ.Length < 2 || Size.X < 40f || Size.Y < 40f) return;
        Shape shape = _shape;

        if (_def != null && !_def.IsWorld)
            DrawTextureRect(TrackArtwork.Print(_def.Id),new Rect2(0,0,Size.X,Size.Y-20),false,new Color(1,1,1,.52f));
        // 极淡的测绘网格（不是嵌套面板，不形成第二层描边）。
        const int gx = 5, gy = 3;
        Color grid = LobbyPalette.A(LobbyPalette.Text, 0.045f);
        for (int i = 1; i < gx; i++)
        {
            float x = Size.X * i / gx;
            DrawLine(new Vector2(x, 4f), new Vector2(x, Size.Y - 18f), grid, 1f);
        }
        for (int j = 1; j < gy; j++)
        {
            float y = 4f + (Size.Y - 22f) * j / gy;
            DrawLine(new Vector2(0f, y), new Vector2(Size.X, y), grid, 1f);
        }

        float padL = 16f, padR = 16f, padT = 10f, padB = 24f;
        var box = new Rect2(padL, padT, Size.X - padL - padR, Size.Y - padT - padB);
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < shape.XZ.Length; i++)
        {
            Vector2 p = shape.XZ[i];
            minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
            minZ = MathF.Min(minZ, p.Y); maxZ = MathF.Max(maxZ, p.Y);
        }
        float rangeX = MathF.Max(1f, maxX - minX);
        float rangeZ = MathF.Max(1f, maxZ - minZ);
        float scale = MathF.Min(box.Size.X / rangeX, box.Size.Y / rangeZ) * 0.90f;
        Vector2 center = new(minX + rangeX * 0.5f, minZ + rangeZ * 0.5f);
        Vector2 origin = box.Position + box.Size * 0.5f;
        Vector2 Map(int i)
        {
            Vector2 p = shape.XZ[i];
            return origin + new Vector2((p.X - center.X) * scale, (p.Y - center.Y) * scale);
        }

        var mapped = new Vector2[shape.XZ.Length];
        for (int i = 0; i < mapped.Length; i++) mapped[i] = Map(i);

        // 半透明填充：闭合环线填充内部，点对点赛段用更淡的线带暗示走廊。
        if (shape.Closed && mapped.Length >= 4)
        {
            DrawColoredPolygon(mapped, LobbyPalette.A(LobbyPalette.Cyan, 0.06f));
        }
        else
        {
            DrawPolyline(mapped, LobbyPalette.A(LobbyPalette.Cyan, 0.055f), 14f, true);
        }

        DrawSetTransform(new(0,3),0,Vector2.One);
        DrawPolyline(mapped,new Color("#010711bb"),11f,true);
        DrawSetTransform(Vector2.Zero,0,Vector2.One);
        // 深色衬底让高程彩线在亮背景上依然干净，再叠加 4.6px 高程着色线。
        DrawPolyline(mapped, new Color(0.016f, 0.030f, 0.055f, 0.90f), 9.4f, true);
        var colors = new Color[mapped.Length];
        float elevRange = MathF.Max(0.001f, shape.MaxY - shape.MinY);
        for (int i = 0; i < mapped.Length; i++)
            colors[i] = ElevationColor((shape.Elev[i] - shape.MinY) / elevRange);
        DrawPolylineColors(mapped, colors, 4.6f, true);

        // 方向箭头（两处，沿真实切线）。
        int arrowA = Mathf.Clamp(Mathf.RoundToInt((mapped.Length - 1) * 0.26f), 1, mapped.Length - 2);
        int arrowB = Mathf.Clamp(Mathf.RoundToInt((mapped.Length - 1) * 0.70f), 1, mapped.Length - 2);
        DrawDirectionArrow(mapped, arrowA);
        DrawDirectionArrow(mapped, arrowB);

        // 起终点标记。
        Vector2 start = mapped[0];
        DrawCircle(start, 11f, LobbyPalette.A(LobbyPalette.Cyan, 0.14f));
        DrawCircle(start, 8.2f, LobbyPalette.BgDeep);
        DrawArc(start, 7.4f, 0f, MathF.Tau, 32, LobbyPalette.Text, 1.8f, true);
        if (shape.Closed)
        {
            // 起终点合并标记：2×2 黑白格 + 青色外圈强调。
            DrawArc(start, 9.6f, 0f, MathF.Tau, 32, LobbyPalette.A(LobbyPalette.Cyan, 0.85f), 1.4f, true);
            const float cell = 2.9f;
            for (int r = 0; r < 2; r++)
            for (int c = 0; c < 2; c++)
            {
                Color q = ((r + c) & 1) == 0 ? LobbyPalette.Text : new Color("#293B55");
                DrawRect(new Rect2(start.X - cell + c * cell, start.Y - cell + r * cell, cell - 0.35f, cell - 0.35f), q);
            }
        }
        else
        {
            DrawCircle(start, 3.4f, LobbyPalette.Cyan);
            Vector2 end = mapped[^1];
            DrawCircle(end, 11f, LobbyPalette.A(LobbyPalette.Text, 0.10f));
            DrawCircle(end, 8.0f, LobbyPalette.BgDeep);
            DrawArc(end, 7.0f, 0f, MathF.Tau, 30, LobbyPalette.Text, 1.8f, true);
            DrawRect(new Rect2(end.X - 3.2f, end.Y - 3.2f, 6.4f, 6.4f), LobbyPalette.Text);
        }

        // 底部图例：赛制 + 高程色带区间。
        float legendY = Size.Y - 12f;
        string modeText = shape.Closed ? "LOOP · 1 LAP" : "POINT TO POINT";
        LobbyDraw.Text(this, LobbyFonts.Caps, modeText, 0f, legendY - 8.5f, 13, LobbyPalette.Muted);
        float barStart = Size.X - 194f;
        Vector2[] bar = { new(barStart, legendY), new(barStart + 26f, legendY), new(barStart + 52f, legendY), new(barStart + 78f, legendY) };
        Color[] barCols = { ElevationColor(0f), ElevationColor(0.5f), ElevationColor(0.8f), ElevationColor(1f) };
        DrawPolylineColors(bar, barCols, 3.2f, true);
        string elevText = $"ELEV {shape.MaxY - shape.MinY:0}M";
        LobbyDraw.Text(this, LobbyFonts.NumericCaps, elevText, barStart + 86f, legendY - 10.5f, 14, LobbyPalette.Text,
            Size.X - barStart - 86f, HorizontalAlignment.Right);
    }

    private void DrawDirectionArrow(Vector2[] mapped, int idx)
    {
        Vector2 p = mapped[idx];
        Vector2 dir = mapped[idx + 1] - mapped[idx - 1];
        if (dir.LengthSquared() < 1e-5f) return;
        dir = dir.Normalized();
        Vector2 side = new(-dir.Y, dir.X);
        DrawCircle(p, 9f, LobbyPalette.A(LobbyPalette.BgDeep, 0.92f));
        DrawArc(p, 8.6f, 0f, MathF.Tau, 22, LobbyPalette.A(LobbyPalette.Text, 0.22f), 1f, true);
        Vector2 tip = p + dir * 5.0f;
        Vector2 b1 = p - dir * 3.4f + side * 4.0f;
        Vector2 b2 = p - dir * 3.4f - side * 4.0f;
        DrawColoredPolygon(new[] { tip, b1, b2 }, LobbyPalette.Text);
    }
}

/// <summary>底部赛道卡自绘内容：序号 / 赛道名 / 里程 / 用时 / 难度点 / 个人最佳，不含车辆小图。</summary>
public sealed partial class LobbyTrackCardPaint : Control
{
    private int _index;
    private TrackDef? _def;
    private bool _selected;
    private string _best = "--:--.-";
    private string _bestCaption = "PB";

    public void SetTrack(int index, TrackDef def, bool selected, string best, string bestCaption = "PB")
    {
        _index = index;
        _def = def;
        _selected = selected;
        _best = best;
        _bestCaption = bestCaption;
        QueueRedraw();
    }

    private static string CategoryTag(TrackDef def)
    {
        if (def.Id == "workshop") return "RANDOM";
        return def.Theme switch
        {
            TrackTheme.Alpine => "ALPINE",
            TrackTheme.Redwood => "REDWOOD",
            TrackTheme.Dune => "DUNE",
            TrackTheme.City => "METROPOLIS",
            _ => def.Mode == "endless" ? "ENDLESS" : "CIRCUIT",
        };
    }

    // Draw in poster coordinates. CanvasItem retains the commands until the card changes.
    private void DrawLandscape(string id)
    {
        DrawSetTransform(new Vector2(2, 5), 0, new Vector2((Size.X-4)/220f,1));
        (string top, string horizon) = id switch
        {
            "redwood-rally" => ("#13525f", "#ffdc8c"),
            "dune-canyon" => ("#873448", "#ffac51"),
            "neon-metropolis" => ("#232765", "#ee8acb"),
            "endless-horizon" => ("#125598", "#ffe48f"),
            _ => ("#243569", "#4776bf")
        };
        void Quad(float y, float h, Color a, Color b) => DrawPolygon(
            [new(0,y),new(220,y),new(220,y+h),new(0,y+h)], [a,a,b,b]);
        void Shape(string color, params Vector2[] vertices) => DrawColoredPolygon(vertices,new Color(color));
        Quad(3,69,new Color(top),new Color(horizon));
        var random = new System.Random(902);
        if (id != "workshop") DrawCircle(new(163,34),id=="dune-canyon"?18:12,new Color("#fff2bf"),true,-1,true);
        if (id == "redwood-rally")
        {
            Shape("#54877c", new(0,42),new(118,29),new(164,53),new(220,24),new(220,72),new(0,72));
            for (int row=0;row<3;row++)
            for (int x=6;x<214;x+=4+row*4)
            {
                float y=53+row*9, h=6+random.NextSingle()*(15+row*13);
                Color pine = new(row==0?"#376764":row==1?"#174d48":"#062830");
                for (int j=0;j<4;j++)
                {
                    float b=y-h*(.48f-j*.16f), r=h*(.064f+j*.032f);
                    DrawColoredPolygon([new(x,b-h*.50f),new(x-r,b),new(x+r,b)],pine);
                }
            }
        }
        else if (id == "dune-canyon")
        {
            Shape("#b35435",new(0,46),new(110,34),new(133,36),new(148,53),new(220,45),new(220,72),new(0,72));
            Shape("#783239",new(82,72),new(120,53),new(131,50),new(135,27),new(146,26),new(149,48),new(176,61),new(220,65),new(220,72));
            Shape("#421e31",new(142,72),new(181,50),new(186,29),new(193,28),new(195,19),new(207,18),new(212,38),new(220,41),new(220,72));
            Shape("#e48148",new(181,50),new(186,29),new(193,28),new(190,45));
        }
        else if (id == "neon-metropolis")
        {
            Quad(56,16,new Color("#ec91cc"),new Color("#24507e"));
            for(int x=2;x<214;x+=8)
            {
                int h=x==186?42:random.Next(7,32);
                DrawRect(new Rect2(x,56-h,8,h),new Color("#101e43"));
                for(int y=59-h;y<55;y+=4)
                    if(random.Next(3)!=0) DrawRect(new Rect2(x+2,y,4,1),new Color("#81deff"));
                DrawLine(new(x,58),new(x,58+h*.28f),new Color("#ffd5ee88"),2);
            }
            DrawLine(new(190,9),new(190,54),new Color("#74e4fc"),1);
        }
        else if(id=="endless-horizon")
        {
            Shape("#487796",new(0,58),new(98,20),new(129,43),new(146,35),new(166,48),new(207,22),new(220,31),new(220,72),new(0,72));
            Shape("#154958",new(0,35),new(166,51),new(220,30),new(220,72),new(0,72));
            Shape("#f9c27e",new(101,72),new(165,49),new(168,49),new(197,72));
            Shape("#1a273d",new(111,72),new(166,49),new(167,49),new(189,72));
            DrawLine(new(166,50),new(150,72),new Color("#ffdf93"),2,true);
        }
        else
        {
            for(int x=0;x<220;x+=12) DrawLine(new(x,3),new(x,72),new Color("#81e4ff55"));
            for(int y=9;y<72;y+=12) DrawLine(new(0,y),new(220,y),new Color("#81e4ff55"));
            Vector2[] path=[new(88,70),new(131,30),new(159,30),new(151,48),new(173,54),new(198,26),new(210,26)];
            DrawPolyline(path,new Color("#0b1940"),8,true);
            DrawPolyline(path,new Color("#72ffdf"),3,true);
            foreach(int i in new[]{1,4,6}) DrawCircle(path[i],4,Colors.White);
        }
        DrawPolygon([new(0,3),new(220,3),new(220,72),new(0,72)],
            [new("#04101bfa"),new("#04101b05"),new("#04101b05"),new("#04101bfa")]);
        Quad(3,23,new Color("#04101bc8"),new Color("#04101b00"));
        Quad(46,27,new Color("#08132300"),new Color("#081323ee"));
        DrawSetTransform(Vector2.Zero,0,Vector2.One);
    }

    public override void _Draw()
    {
        if (_def == null || Size.X < 60f || Size.Y < 80f) return;
        TrackDef def = _def;
        float w = Size.X;
        float h = Size.Y;
        Color cyan = LobbyPalette.Cyan;
        Color text = LobbyPalette.Text;
        Color muted = LobbyPalette.Muted;

        cyan = TrackArtwork.Accent(def.Id);
        DrawLandscape(def.Id);
        var print=TrackArtwork.Print(def.Id);
        DrawTextureRect(print,new Rect2(3,8,w-6,68),false,new Color(1,1,1,.28f));
        DrawTextureRect(print,new Rect2(2,76,w-4,h-85),false,new Color(1,1,1,_selected?.68f:.45f));
        DrawLine(new(15,76),new(w-15,76),LobbyPalette.A(cyan,.62f),1.5f);

        if (_selected)
        {
            // 选中态唯一的发光元素：顶部 3px 极光青高亮条。
            var bar = LobbyDraw.Rounded(cyan, LobbyPalette.A(cyan, 0.0f), 0f, 2);
            DrawStyleBox(bar, new Rect2(14f, 0f, w - 28f, 3f));
            DrawCircle(new Vector2(14f, 1.5f), 1.5f, cyan);
            DrawCircle(new Vector2(w - 14f, 1.5f), 1.5f, cyan);
        }

        // 序号与类别。
        LobbyDraw.Text(this, LobbyFonts.Numeric, $"{_index + 1:00}", 16f, 13f, 15,
            _selected ? cyan : LobbyPalette.Muted);
        LobbyDraw.Text(this, LobbyFonts.Caps, CategoryTag(def), 16f, 15f, 10,
            LobbyPalette.A(text, .94f), w - 32f, HorizontalAlignment.Right);

        // 中文赛道名 + 英文副名（过长自动缩一号，保持单行）。
        string name = def.ShortName;
        int nameSize = 20;
        while (nameSize > 14 && LobbyDraw.Measure(LobbyFonts.CjkHeavy, name, nameSize) > w - 28f) nameSize--;
        LobbyDraw.Text(this, LobbyFonts.CjkHeavy, name, 16f, 33f, nameSize, text);
        string en = LobbyDraw.Fit(LobbyFonts.BarlowSemi, def.En.ToUpperInvariant(), 10, w - 28f);
        LobbyDraw.Text(this, LobbyFonts.Caps, en, 16f, 57f, 10, cyan);

        DrawLine(new Vector2(16f, 76f), new Vector2(w - 16f, 76f), LobbyPalette.A(text, 0.085f), 1f);

        // 里程。
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, "里程", 16f, 87f, 11, text);
        LobbyDraw.Text(this, LobbyFonts.Caps, "DIST", 46f, 88f, 10, LobbyPalette.MutedDim);
        LobbyDraw.Text(this, LobbyFonts.Numeric, def.LengthText.ToUpperInvariant(), 16f, 84f, 16, text,
            w - 32f, HorizontalAlignment.Right);

        // 难度点（熔岩橙只用于难度等级与警示）。
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, "难度", 16f, 117f, 11, text);
        LobbyDraw.Text(this, LobbyFonts.Caps, "LEVEL", 46f, 118f, 10, LobbyPalette.MutedDim);
        const float dot = 6f;
        const float gap = 4f;
        float dotsW = 5f * dot + 4f * gap;
        float dx = w - 16f - dotsW;
        float dy = 120f;
        for (int i = 0; i < 5; i++)
        {
            Vector2 c = new(dx + i * (dot + gap) + dot * 0.5f, dy + dot * 0.5f);
            if (i < def.Difficulty) DrawCircle(c, dot * 0.5f, LobbyPalette.Orange);
            else DrawArc(c, dot * 0.5f - 0.55f, 0f, MathF.Tau, 18, LobbyPalette.A(text, 0.24f), 1.15f, true);
        }

        // 个人最佳记录（用户明确要求首页记录）。
        DrawLine(new Vector2(16f, 145f), new Vector2(w - 16f, 145f), LobbyPalette.A(text, 0.055f), 1f);
        bool hasRecord = _best != "--:--.-" && _best != "尚无记录" && !string.IsNullOrEmpty(_best);
        LobbyDraw.Text(this, LobbyFonts.Caps, _bestCaption, 16f, 151f, 10, LobbyPalette.MutedDim);
        LobbyDraw.Text(this, LobbyFonts.NumericCaps, _best, 48f, 148f, 13,
            hasRecord ? text : LobbyPalette.A(muted, 0.72f), w - 64f, HorizontalAlignment.Right);
    }
}

/// <summary>车库车辆列表的一行：纯文字 + 极淡分隔线，仅选中项有青色描边/底色。</summary>
public sealed partial class LobbyVehicleRowPaint : Control
{
    private int _index;
    private VehicleDef? _def;
    private bool _selected;

    private Texture2D? _thumbnail;

    public void SetVehicle(int index, VehicleDef def, bool selected, Texture2D? thumbnail)
    {
        _index = index;
        _def = def;
        _selected = selected;
        _thumbnail = thumbnail;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_def == null || Size.X < 80f) return;
        VehicleDef def = _def;
        Color text = LobbyPalette.Text;
        Color muted = LobbyPalette.Muted;
        Color cyan = LobbyPalette.Cyan;

        bool hiddenFlagship = def.Id == GameData.HiddenVehicle.Id;
        Color accent = hiddenFlagship ? LobbyPalette.Orange : cyan;
        float center = Size.Y * 0.5f;
        LobbyDraw.TextCenteredV(this, LobbyFonts.Numeric, $"{_index + 1:00}", 10f, center, 11,
            _selected ? cyan : muted);
        if (_thumbnail != null)
        {
            Vector2 pixels = _thumbnail.GetSize();
            Vector2 extent = pixels * Mathf.Min(60f / pixels.X, (Size.Y - 6f) / pixels.Y);
            DrawTextureRect(_thumbnail, new Rect2((new Vector2(60f, center) - extent * 0.5f).Round(), extent.Round()), false);
        }
        float nameWidth = Size.X - 174f;
        string rowName = LobbyDraw.Fit(LobbyFonts.CjkHeavy, def.ShortName, 14, nameWidth);
        LobbyDraw.TextCenteredV(this, LobbyFonts.CjkHeavy, rowName, 98f, center, 14, _selected ? Colors.White : text, nameWidth);
        LobbyDraw.TextCenteredV(this, LobbyFonts.NumericCaps, $"{def.PowerHp:0} HP", Size.X - 76f, center, 12,
            _selected ? accent : muted, 64f, HorizontalAlignment.Right);

        if (_selected)
        {
            // 选中标记：下方细青线，与弹窗描边共同强调当前车辆。
            DrawLine(new Vector2(14f, Size.Y - 0.5f), new Vector2(Size.X - 14f, Size.Y - 0.5f), LobbyPalette.A(accent, 0.65f), 1f);
        }
        else
        {
            DrawLine(new Vector2(14f, Size.Y - 0.5f), new Vector2(Size.X - 14f, Size.Y - 0.5f), LobbyPalette.A(text, 0.065f), 1f);
        }
    }
}

/// <summary>规格参数：左标签（小字号 + 大写英文）+ 右数值，等宽对齐。</summary>
public sealed partial class LobbySpecList : Control
{
    private VehicleDef? _def;

    public void SetVehicle(VehicleDef? def)
    {
        _def = def;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_def == null) return;
        VehicleDef d = _def;
        (string label, string value)[] rows =
        {
            ("引擎 ENGINE", d.EngineLabel),
            ("马力 POWER", $"{d.PowerHp:0} HP"),
            ("驱动 DRIVE", $"{d.Drive}  ·  {d.Mass:0} KG"),
            ("油箱 FUEL", $"{d.TankLiters:0} L  ·  {d.TriCount:N0} TRIS"),
        };
        float rowH = Size.Y / rows.Length;
        for (int i = 0; i < rows.Length; i++)
        {
            float cy = i * rowH + rowH * 0.5f;
            LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, rows[i].label, 0f, cy, 10, LobbyPalette.Muted);
            string value = rows[i].value;
            value = LobbyDraw.Fit(LobbyFonts.CjkMedium, value, 11, Size.X - 112f);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, value, Size.X - 220f, cy, 11, LobbyPalette.Text, 220f, HorizontalAlignment.Right);
        }
    }
}

/// <summary>左侧难度指示：5 枚小圆点，仅难度使用熔岩橙。</summary>
public sealed partial class LobbyDifficultyDots : Control
{
    private int _value = 3;
    private float _dot = 8f;
    private float _gap = 5f;

    public void SetValue(int value, float dot = 8f, float gap = 5f)
    {
        _value = Mathf.Clamp(value, 0, 5);
        _dot = dot;
        _gap = gap;
        QueueRedraw();
    }

    public override void _Draw()
    {
        for (int i = 0; i < 5; i++)
        {
            Vector2 c = new(i * (_dot + _gap) + _dot * 0.5f, _dot * 0.5f);
            if (i < _value) DrawCircle(c, _dot * 0.5f, LobbyPalette.Orange);
            else DrawArc(c, _dot * 0.5f - 0.7f, 0f, MathF.Tau, 20, LobbyPalette.A(LobbyPalette.Text, 0.25f), 1.4f, true);
        }
    }
}

/// <summary>
/// 全屏唯一的高饱和大按钮填充：极光青渐变、8px 圆角、深色文字。
/// 用独立 Control 绘制以支持真正的横向渐变与悬停高亮，Button 本体负责交互。
/// </summary>
public sealed partial class LobbyCtaFill : Control
{
    private const string CtaShaderCode = """
shader_type canvas_item;
render_mode unshaded;
uniform vec2 rect_size = vec2(296.0, 54.0);
uniform float radius = 8.0;
uniform vec3 col_left : source_color = vec3(0.18, 0.90, 0.84);
uniform vec3 col_right : source_color = vec3(0.44, 0.94, 0.90);
uniform float hover = 0.0;
uniform float press = 0.0;
float rounded_box(vec2 p, vec2 half_size, float r) {
    vec2 q = abs(p) - (half_size - vec2(r));
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
}
void fragment() {
    vec2 p = (UV - 0.5) * rect_size;
    float d = rounded_box(p, rect_size * 0.5, radius);
    float mask = smoothstep(0.7, -0.7, d);
    vec3 col = mix(col_left, col_right, clamp(UV.x, 0.0, 1.0));
    col = mix(col, min(col * 1.10 + vec3(0.02), vec3(1.0)), hover * 0.8);
    col *= 1.0 - press * 0.10;
    float y_from_top = p.y + rect_size.y * 0.5;
    float top = smoothstep(2.4, 0.0, y_from_top);
    col += vec3(0.85, 1.0, 0.98) * top * 0.16;
    float bottom = smoothstep(rect_size.y - 4.0, rect_size.y, y_from_top);
    col *= 1.0 - bottom * 0.12;
    COLOR = vec4(col, mask);
}
""";

    private ColorRect _bg = null!;
    private ShaderMaterial _mat = null!;
    private bool _hover;
    private bool _pressed;

    public static LobbyCtaFill Create(Vector2 size)
    {
        var fill = new LobbyCtaFill
        {
            Position = Vector2.Zero,
            Size = size,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        fill.Build(size);
        return fill;
    }

    private void Build(Vector2 size)
    {
        _mat = new ShaderMaterial { Shader = new Shader { Code = CtaShaderCode }, ResourceName = "LobbyCtaFill" };
        _mat.SetShaderParameter("rect_size", size);
        _bg = new ColorRect
        {
            Position = Vector2.Zero,
            Size = size,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _mat,
            Color = Colors.White,
        };
        AddChild(_bg);
        AddChild(new LobbyCtaText { Position = Vector2.Zero, Size = size, MouseFilter = MouseFilterEnum.Ignore });
    }

    public void SetHover(bool hover)
    {
        _hover = hover;
        _mat?.SetShaderParameter("hover", hover ? 1f : 0f);
    }

    public void SetPressed(bool pressed)
    {
        _pressed = pressed;
        _mat?.SetShaderParameter("press", pressed ? 1f : 0f);
    }
}

/// <summary>开始比赛按钮的深色排版层。</summary>
public sealed partial class LobbyCtaText : Control
{
    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 20f || h < 10f) return;
        Color ink = new("#031C20");
        LobbyDraw.TextCenteredV(this, LobbyFonts.CjkHeavy, "开始比赛", 24f, h * 0.5f - 0.5f, 19, ink);
        LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, "START RACE", 114f, h * 0.5f + 1f, 12, LobbyPalette.A(ink, 0.72f));
        LobbyDraw.TextCenteredV(this, LobbyFonts.BarlowBold, "→", w - 40f, h * 0.5f - 1f, 22, ink, 26f, HorizontalAlignment.Right);
        var chip = LobbyDraw.Rounded(LobbyPalette.A(ink, 0.14f), LobbyPalette.A(ink, 0.0f), 0f, 6);
        DrawStyleBox(chip, new Rect2(w - 110f, h * 0.5f - 12f, 58f, 24f));
        LobbyDraw.TextCenteredV(this, LobbyFonts.NumericCaps, "ENTER", w - 110f, h * 0.5f + 0.5f, 11, ink, 58f, HorizontalAlignment.Center);
    }
}
