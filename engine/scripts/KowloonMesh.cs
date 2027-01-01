using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ApexOverflowNative;

internal static class KowloonMesh
{
    private static Shader? _wallShader;
    private static Texture2DArray? _baseColorArray, _normalArray, _roughnessArray;
    private static bool _facadesLoaded;

    private static Shader WallShader => _wallShader ??= new Shader { Code = WallShaderCode };

    private static void BindFacades(ShaderMaterial walls)
    {
        if (_facadesLoaded)
        {
            if (_baseColorArray != null) walls.SetShaderParameter("hk_BaseColor", _baseColorArray);
            if (_normalArray != null) walls.SetShaderParameter("hk_Normal", _normalArray);
            if (_roughnessArray != null) walls.SetShaderParameter("hk_Roughness", _roughnessArray);
            if (_baseColorArray != null) walls.SetShaderParameter("hk_baked", true);
            return;
        }
        _facadesLoaded = true;
        string[] keys = ["charcoal_strip_tile", "cream_mosaic", "granite_panel", "ivory_stone_panel",
            "ochre_masonry", "red_brick", "taupe_mosaic", "terracotta_mosaic", "warm_render"];
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--hk-no-facades") >= 0) return;
        foreach (string map in new[] { "BaseColor", "Normal", "Roughness" })
        {
            var layers = new Godot.Collections.Array<Image>();
            foreach (string key in keys)
            {
                string path = HongKongCircuit.Root + $"routes/facades/hk_{key}_{map}.png";
                var image = new Image();
                if (!RuntimeAssets.Exists(path) || image.LoadPngFromBuffer(RuntimeAssets.GetBytes(path)) != Error.Ok)
                {
                    GD.PushWarning($"Missing facade {path}");
                    return;
                }
                image.Convert(map == "Roughness" ? Image.Format.R8 : Image.Format.Rgba8);
                image.Resize(512, 512, Image.Interpolation.Lanczos);
                image.GenerateMipmaps(true);
                layers.Add(image);
            }
            var texture = new Texture2DArray();
            if (texture.CreateFromImages(layers) != Error.Ok)
            {
                GD.PushWarning($"Failed to load Hong Kong {map} layers");
                return;
            }
            if (map == "BaseColor") _baseColorArray = texture;
            else if (map == "Normal") _normalArray = texture;
            else _roughnessArray = texture;
            walls.SetShaderParameter("hk_" + map, texture);
        }
        walls.SetShaderParameter("hk_baked", true);
        GD.Print("[Harbour] facades=9 layers=27 size=512");
    }

    private const string WallShaderCode = """
            shader_type spatial;
            render_mode cull_disabled;
            uniform bool hk_baked = false;
            uniform sampler2DArray hk_BaseColor : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
            uniform sampler2DArray hk_Normal : filter_linear_mipmap, repeat_enable;
            uniform sampler2DArray hk_Roughness : filter_linear_mipmap, repeat_enable;
            uniform bool district = false;
            uniform bool hk_night = false;
            uniform float pbr_fade_start = 44.0;
            uniform float pbr_fade_end = 125.0;
            varying flat vec3 face_normal;
            varying vec3 metres;
            varying flat vec2 building;
            varying flat float facade_style;
            varying flat float part_bottom;
            varying vec3 u_fit;
            varying vec3 street_tint;

            vec3 street_color(vec2 pos){
                vec3 bias=vec3(0.);
                bias += vec3(0.027,0.013,-0.039) * (1.-smoothstep(60.,570.,distance(pos,vec2(-568.0,3148.8))));
                bias += vec3(0.067,-0.002,-0.067) * (1.-smoothstep(60.,570.,distance(pos,vec2(56.0,3325.0))));
                bias += vec3(0.100,-0.015,-0.085) * (1.-smoothstep(60.,570.,distance(pos,vec2(-1401.0,2661.2))));
                bias += vec3(-0.005,-0.029,0.034) * (1.-smoothstep(60.,570.,distance(pos,vec2(694.8,3376.5))));
                bias += vec3(0.027,0.045,-0.072) * (1.-smoothstep(60.,570.,distance(pos,vec2(787.5,1546.6))));
                bias += vec3(0.033,-0.011,-0.022) * (1.-smoothstep(60.,570.,distance(pos,vec2(978.0,1015.7))));
                bias += vec3(0.028,-0.004,-0.024) * (1.-smoothstep(60.,570.,distance(pos,vec2(527.9,-337.8))));
                bias += vec3(0.014,-0.014,0.000) * (1.-smoothstep(60.,570.,distance(pos,vec2(656.4,440.3))));
                bias += vec3(0.094,0.023,-0.116) * (1.-smoothstep(60.,570.,distance(pos,vec2(451.0,-892.8))));
                bias += vec3(0.094,0.023,-0.116) * (1.-smoothstep(60.,570.,distance(pos,vec2(502.9,1601.8))));
                bias += vec3(0.017,-0.026,0.009) * (1.-smoothstep(60.,570.,distance(pos,vec2(-243.0,652.0))));
                return vec3(1.)+clamp(bias,vec3(-.25),vec3(.25));
            }

            void vertex(){
                metres = VERTEX;
                street_tint = street_color(VERTEX.xz);
                if(district){
                    face_normal = NORMAL;
                    building = UV;
                    part_bottom = 4.78;
                    facade_style = 0.0;
                    u_fit = vec3(0.0);
                } else {
                    face_normal = vec3(0.0,1.0,0.0);
                    uint pk = floatBitsToUint(UV2.y);
                    float bot = float((pk >> uint(21)) & uint(2047)) * 0.25;
                    float top = float((pk >> uint(10)) & uint(2047)) * 0.25;
                    float useW = float(pk & uint(1023)) * 0.5;
                    building = vec2(UV2.x, max(top - bot, 0.5));
                    part_bottom = bot;
                    facade_style = UV.y < 0.0 ? 2.0 : 0.0;
                    u_fit = vec3(UV.x, abs(UV.y), useW);
                }
            }

            void fragment(){
                vec3 n = district ? normalize(face_normal) : normalize(cross(dFdx(metres),dFdy(metres)));
                vec3 toEye = normalize(CAMERA_POSITION_WORLD - metres);
                if(dot(n, toEye) < 0.0) n = -n;
                NORMAL = normalize(mat3(VIEW_MATRIX)*n);

                float seed = max(building.x, 0.0);
                float height = max(building.y, 0.0);
                float ground_part = 1.0-smoothstep(5.8,7.0,part_bottom);
                float local_h = metres.y - part_bottom;
                float roof_gap = height - local_h;

                // Smooth tangent for district walls via adjacent-sector blend; non-district uses exact fitted face-local UV from CPU.
                float ang = atan(n.z, n.x);
                float stepA = 0.39269908;
                float sIdx = floor(ang/stepA);
                float fracA = fract(ang/stepA);
                float wBlend = smoothstep(0.25,0.75,fracA);
                float a0 = sIdx*stepA, a1 = (sIdx+1.0)*stepA;
                vec2 qt0 = vec2(cos(a0), sin(a0));
                vec2 qt1 = vec2(cos(a1), sin(a1));
                float tDist = mix(dot(metres.xz, qt0), dot(metres.xz, qt1), wBlend);

                float upright = 1.0-smoothstep(0.03,0.085,abs(n.y));
                float plinth_clear = mix(smoothstep(0.3,1.2,local_h), smoothstep(3.6,5.4,local_h), ground_part);
                float band = plinth_clear * smoothstep(1.6,3.8,roof_gap) * smoothstep(5.0,8.5,height);
                bool plain = !district && facade_style > 1.5;
                float facade_mask = (district ? 1.0 : (plain ? 0.0 : step(facade_style,0.5))) * upright;

                float palette = fract(seed*17.39);
                float finish = fract(seed*73.71+.21);
                float family = fract(seed*41.39);
                vec3 pearl=vec3(.64,.60,.53), sandstone=vec3(.53,.385,.275);
                vec3 celadon=vec3(.295,.46,.40), rose=vec3(.58,.32,.285);
                vec3 silver=vec3(.46,.50,.535), plum=vec3(.32,.185,.19);
                float island=smoothstep(1950.,2500.,metres.z);
                float east=smoothstep(180.,820.,metres.x);
                float west=1.-smoothstep(-940.,-550.,metres.x);
                float north=1.-smoothstep(-720.,-90.,metres.z);
                float jade=smoothstep(250.,880.,metres.x)*(1.-north);
                vec3 hk=palette<.23?pearl:palette<.43?sandstone:palette<.65?silver:palette<.84?vec3(.37,.34,.30):celadon;
                hk=mix(hk,palette<.28?rose:palette<.63?pearl:sandstone,west*.76);
                hk=mix(hk,palette<.38?silver:palette<.65?pearl:vec3(.34,.375,.49),east*.68);
                vec3 tst=palette<.24?pearl:palette<.49?vec3(.355,.30,.30):palette<.72?silver:mix(sandstone,celadon,jade);
                vec3 yau=palette<.18?celadon:palette<.37?plum:palette<.55?vec3(.46,.435,.56):palette<.78?pearl:vec3(.51,.45,.38);
                vec3 kowloon=mix(tst,yau,1.-smoothstep(280.,820.,metres.z));
                kowloon=mix(kowloon,palette<.36?rose:palette<.57?plum:palette<.8?pearl:celadon,north*.85);
                kowloon=mix(kowloon,palette<.42?vec3(.285,.21,.25):silver,(1.-smoothstep(-370.,120.,metres.x))*.7);
                vec3 tile = mix(kowloon,hk,island)*street_tint*mix(.80,1.08,finish);

                bool central = metres.z>2480. && metres.z<3630. && metres.x<160. && metres.x>-1250.;
                bool waterfront = (metres.z>2550. && metres.z<3200.) || (metres.z>1300. && metres.z<1900.) || (metres.x<0. && metres.z>400. && metres.z<1200.);
                bool curtain = (family > (central ? 0.80 : 0.90)) && (central || waterfront) && height > 45.0;
                bool office = curtain || family > (central ? 0.56 : 0.73) || seed > 0.92;

                float floorH = office ? mix(3.6,4.05,fract(seed*29.3)) : mix(3.05,3.28,fract(seed*7.7));
                float field_on = 1.0;
                float u_coord;
                float bayW;
                if(district){
                    bayW = curtain ? mix(1.4,1.75,fract(seed*19.1)) : (office ? mix(1.6,2.2,fract(seed*11.3)) : mix(3.1,3.85,fract(seed*13.7)));
                    u_coord = tDist;
                } else {
                    bayW = max(u_fit.y, 0.5);
                    u_coord = u_fit.x;
                    field_on = (u_fit.z > 0.2) ? (step(0.0,u_fit.x) * step(u_fit.x,u_fit.z)) : 0.0;
                }
                vec2 uv = vec2(u_coord / bayW, (metres.y - 4.78)/floorH);
                float ax = clamp(fwidth(uv.x)*0.65, 0.004, 0.22);
                float ay = clamp(fwidth(uv.y)*0.65, 0.004, 0.22);
                float detailFade = 1.0 - smoothstep(0.045, 0.16, max(fwidth(uv.x), fwidth(uv.y)));
                float fx = fract(uv.x) - 0.5;
                float fyc = fract(uv.y);
                float fy = fyc - 0.5;

                float rmod = mod(floor(uv.y + seed*11.0), 26.0);
                float refuge = (height > 85.0 && rmod < 1.0) ? 1.0 : 0.0;
                float win_enable = band * facade_mask * field_on * (1.0 - refuge);

                vec3 frame = finish<.33?vec3(.20,.22,.21):finish<.66?vec3(.36,.34,.31):vec3(.50,.49,.46);
                vec3 glassBase = finish<.2?vec3(.045,.085,.085):finish<.4?vec3(.07,.065,.06):finish<.62?vec3(.04,.06,.09):vec3(.08,.115,.125);
                glassBase = mix(glassBase, glassBase*1.4 + vec3(.03,.05,.06), office ? 0.55 : 0.15);

                float glassOnly = 0.0;
                float frameMask = 0.0;
                float revealShade = 0.0;
                float louvreMask = 0.0;

                if(curtain){
                    float ribbon = smoothstep(0.14-ay,0.14+ay,fyc) * (1.0-smoothstep(0.86-ay,0.86+ay,fyc));
                    float dEdge = min(fract(uv.x), 1.0-fract(uv.x));
                    float mull = 1.0 - smoothstep(0.012,0.026,dEdge);
                    glassOnly = ribbon * (1.0-mull) * win_enable;
                    frameMask = ribbon * mull * win_enable;
                    float blind = step(0.64, fract(sin(floor(uv.y)*17.31 + floor(uv.x)*3.7 + seed*91.0)*437.13));
                    glassBase = mix(glassBase, vec3(.28,.29,.26), blind*0.22);
                    louvreMask = refuge * band * facade_mask * field_on;
                } else if(office){
                    float uh = 0.31;
                    float vh = 0.26;
                    float rect = (1.0-smoothstep(uh-ax,uh+ax,abs(fx))) * (1.0-smoothstep(vh-ay,vh+ay,abs(fy)));
                    float mull = 1.0-smoothstep(0.018,0.034,abs(fx));
                    glassOnly = rect * (1.0-mull) * win_enable;
                    frameMask = rect * mull * win_enable;
                    float outerX = abs(abs(fx)-uh), outerY = abs(abs(fy)-vh);
                    revealShade = max(1.0-smoothstep(0.010,0.022,outerX), 1.0-smoothstep(0.008,0.018,outerY)) * win_enable * (1.0-glassOnly) * (1.0-frameMask);
                    louvreMask = refuge * band * facade_mask * field_on;
                } else {
                    float colId = floor(uv.x);
                    float ch = fract(sin(colId*12.9898 + seed*78.233)*43758.5453);
                    float isShear = 1.0 - step(0.20, ch);
                    float isBalcony = step(0.20,ch) * (1.0-step(0.38,ch));
                    float uhStd = mix(0.21,0.27,fract(ch*31.7));
                    float uh = mix(uhStd, 0.35, isBalcony);
                    float vc = mix(0.02, -0.05, isBalcony);
                    float vh = mix(0.25, 0.31, isBalcony);
                    float rect = (1.0-smoothstep(uh-ax,uh+ax,abs(fx))) * (1.0-smoothstep(vh-ay,vh+ay,abs(fy-vc)));
                    float vbar = 1.0 - smoothstep(0.012,0.024,abs(fx));
                    float hbar = 1.0 - smoothstep(0.010,0.020,abs(fy-(vc+0.08)));
                    float mull = max(vbar*0.9, hbar*0.8);
                    float railBand = (1.0-step(vc-vh+0.22, fy)) * step(vc-vh-0.02, fy) * (1.0-step(uh-ax,abs(fx)));
                    float active = win_enable * (1.0-isShear);
                    glassOnly = rect * (1.0-mull*0.85) * (1.0-railBand*0.88) * active;
                    frameMask = rect * active * max(mull*(1.0-railBand*0.5), railBand*0.85);
                    float outerX = abs(abs(fx)-uh), outerY = abs(abs(fy-vc)-vh);
                    revealShade = max(1.0-smoothstep(0.010,0.024,outerX), 1.0-smoothstep(0.008,0.018,outerY)) * active * (1.0-glassOnly) * (1.0-frameMask);
                    louvreMask = refuge * band * facade_mask * field_on;
                }

                float meanGlass = (curtain ? 0.70 : office ? 0.26 : 0.24) * win_enable;
                glassOnly = mix(meanGlass, glassOnly, detailFade);
                frameMask *= detailFade;
                revealShade *= detailFade;
                louvreMask *= 1.0 - smoothstep(0.04, 0.14, max(fwidth(uv.x), fwidth(uv.y)));

                vec3 wallCol = (office ? mix(frame, tile, curtain ? 0.12 : 0.22) : tile) * 0.92;
                float slabLine = (1.0-smoothstep(0.008,0.020,fyc)) * detailFade;
                wallCol *= 1.0 - 0.06*slabLine;
                float plinthTone = (1.0-smoothstep(part_bottom+4.0,part_bottom+4.8,metres.y))*ground_part;
                wallCol *= 1.0 - 0.10*plinthTone;

                vec3 roofCol = mix(vec3(.30,.295,.28), tile, .16);
                vec2 slab = abs(fract(metres.xz/4.2)-0.5);
                float camD = length(metres-CAMERA_POSITION_WORLD);
                float seam = (1.0-smoothstep(0.48,0.495,max(slab.x,slab.y))) * (1.0-smoothstep(30.0,110.0,camD));
                roofCol *= 1.0 - 0.07*seam;

                bool isRoof = abs(n.y) > 0.62;
                vec3 baseSurf = plain ? mix(vec3(.50,.49,.46), tile, .22) : wallCol;
                baseSurf = mix(baseSurf, baseSurf*0.78, revealShade*0.5);
                vec3 glassSurf = glassBase * (1.0 - 0.18*slabLine);
                vec3 col = mix(baseSurf, glassSurf, glassOnly);
                col = mix(col, frame*0.82, frameMask);
                float slats = mix(0.5+0.5*sin(fyc*78.0), 0.5, smoothstep(0.015,0.06,fwidth(fyc)));
                col = mix(col, mix(frame*0.62, frame*0.95, slats), louvreMask*0.85);
                col = mix(col, roofCol, isRoof ? 1.0 : 0.0);
                ALBEDO = col;
                ROUGHNESS = mix(plain ? 0.90 : mix(0.86,0.30,office?0.5:0.0), 0.22, max(glassOnly, curtain ? frameMask*0.5 : 0.0));
                ROUGHNESS = mix(ROUGHNESS, 0.88, isRoof ? 1.0 : louvreMask);

                float nearWall = 1.0-smoothstep(pbr_fade_start, pbr_fade_end, camD);
                float wallOnly = clamp(1.0 - glassOnly - frameMask - louvreMask, 0.0, 1.0);
                if(hk_baked && nearWall > 0.01 && !isRoof && !plain){
                    float style_id = office ? (palette<0.5 ? 0.0 : 2.0) : floor(fract(seed*79.23)*9.0);
                    float scaleT = style_id==5.0 ? 1.55 : (style_id==2.0 ? 2.2 : 1.22);
                    vec2 wallUV = vec2(u_coord, metres.y-4.78)/scaleT;
                    vec3 coord = vec3(wallUV, style_id);
                    vec3 stone = texture(hk_BaseColor, coord).rgb;
                    float grain = dot(stone, vec3(0.30,0.59,0.11));
                    vec3 tintStone = mix(tile, tile*(0.88+0.22*grain), 0.55);
                    float cov = nearWall * wallOnly * 0.28 * band * upright;
                    ALBEDO = mix(ALBEDO, tintStone, cov);
                }

                // Anti-aliased night window lights: suite-based lit state and coverage-blended emission so far towers do not sparkle.
                EMISSION = vec3(0.0);
                if(hk_night && !isRoof && !plain && win_enable > 0.01){
                    float aaAmt = smoothstep(0.05, 0.26, max(ax, ay));
                    float suiteRand = fract(sin(dot(vec2(floor(uv.x), floor(uv.y)), vec2(12.71,37.37)) + seed*52.0)*4375.3);
                    float litFrac = office ? (curtain ? 0.26 : 0.34) : 0.25;
                    float litNow = step(1.0-litFrac, suiteRand);
                    float litSmooth = mix(litNow, litFrac, aaAmt*0.85);
                    float paneCov = mix(glassOnly, 0.48, aaAmt) * win_enable;
                    vec3 warmLamp = mix(vec3(1.0,0.62,0.28), vec3(1.0,0.80,0.48), fract(suiteRand*13.7));
                    vec3 officeLamp = mix(vec3(1.0,0.78,0.45), vec3(0.78,0.88,1.0), step(0.72,suiteRand)*0.65);
                    vec3 lampCol = office ? officeLamp : warmLamp;
                    float energy = office ? (curtain ? 0.22 : 0.42) : 0.34;
                    EMISSION = lampCol * paneCov * litSmooth * energy;
                }
            }
            """;


    private sealed class PlaneFitGroup
    {
        public float MinU = float.MaxValue, MaxU = float.MinValue;
        public float DirX, DirZ;
        public bool Office;
        public float U0, BayW, Usable;
    }

    internal static ShaderMaterial CreateDistrictWallMaterial(bool night, float pbrFadeStart = 44f, float pbrFadeEnd = 125f)
    {
        var material = new ShaderMaterial { Shader = WallShader };
        material.SetShaderParameter("district", true);
        material.SetShaderParameter("hk_night", night);
        material.SetShaderParameter("pbr_fade_start", pbrFadeStart);
        material.SetShaderParameter("pbr_fade_end", Mathf.Max(pbrFadeStart + 1f, pbrFadeEnd));
        BindFacades(material);
        return material;
    }

    internal static IEnumerable<string> Build(RaceWorld world)
    {
        var walls = new ShaderMaterial { Shader = WallShader };
        BindFacades(walls);
        walls.SetShaderParameter("hk_night",world.CurrentStyle.Night);
        world.HarbourWalls = walls;
        foreach(string stage in ReadBlocks(world,walls,"kowloon")) yield return stage;
        foreach(string stage in ReadBlocks(world,walls,"interiors")) yield return stage;
    }

    private static bool IsOfficeGroup(float seed, float x, float z)
    {
        float family = Mathf.PosMod(seed * 41.39f, 1f);
        bool central = z > 2480f && z < 3630f && x < 160f && x > -1250f;
        bool waterfront = (z > 2550f && z < 3200f) || (z > 1300f && z < 1900f) || (x < 0f && z > 400f && z < 1200f);
        bool curtain = family > (central ? 0.80f : 0.90f) && (central || waterfront);
        return curtain || family > (central ? 0.56f : 0.73f) || seed > 0.92f;
    }

    private static IEnumerable<string> ReadBlocks(RaceWorld world, ShaderMaterial walls, string layer)
    {
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(HongKongCircuit.Root + $"routes/{layer}.bin")));
        if (new string(reader.ReadChars(4)) != "KHK2") throw new InvalidDataException("Kowloon geometry version");
        int count = reader.ReadInt32(), buildings = reader.ReadInt32();
        long faces = 0;
        const float stepA = Mathf.Pi / 8f;
        for (int i = 0; i < count; i++)
        {
            int parts = reader.ReadInt32();
            var lengths = new int[parts];
            var keys = new Vector2[parts];
            var bottoms = new float[parts];
            var styles = new float[parts];
            int totalN = 0;
            for (int part = 0; part < parts; part++)
            {
                int length = reader.ReadInt32(); int encoded = reader.ReadInt32();
                float style = 0f, seed;
                if (encoded < 0) { int code = -encoded - 1; style = code / 65521f; seed = (code % 65521) / 65521f; }
                else seed = encoded / 65521f;
                float bottom = reader.ReadSingle(), top = reader.ReadSingle();
                lengths[part] = length;
                keys[part] = new Vector2(seed, top - bottom);
                bottoms[part] = bottom; styles[part] = style;
                totalN += length;
            }
            int nv = reader.ReadInt32(), ni = reader.ReadInt32();
            if (totalN != nv) throw new InvalidDataException("Invalid building ranges");
            var vertices = new Vector3[nv];
            var indices = new int[ni];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));

            int triCount = ni / 3;
            var partOfVertex = new int[nv];
            int cursor = 0;
            for (int p = 0; p < parts; p++)
            {
                Array.Fill(partOfVertex, p, cursor, lengths[p]);
                cursor += lengths[p];
            }

            var fits = new Dictionary<long, PlaneFitGroup>();
            var triGroup = new PlaneFitGroup[triCount];
            var triPart = new int[triCount];
            Array.Fill(triPart, -1);
            int validTris = 0;

            for (int t = 0; t < triCount; t++)
            {
                int i0 = indices[t * 3], i1 = indices[t * 3 + 1], i2 = indices[t * 3 + 2];
                Vector3 v0 = vertices[i0], v1 = vertices[i1], v2 = vertices[i2];
                Vector3 fn = (v1 - v0).Cross(v2 - v0);
                float lsq = fn.LengthSquared();
                if (lsq < 1e-8f) continue;
                fn /= Mathf.Sqrt(lsq);
                int part = partOfVertex[i0];
                triPart[t] = part;
                validTris++;

                float hnx = fn.X, hnz = fn.Z;
                float hlen = Mathf.Sqrt(hnx * hnx + hnz * hnz);
                if (hlen < 1e-4f || Mathf.Abs(fn.Y) > 0.72f) continue; // roofs and flat slabs get clean cladding only

                // Canonical undirected tangent modulo PI so opposite triangle windings share one wall-plane group.
                float tx = -hnz / hlen, tz = hnx / hlen;
                float tangAngle = Mathf.Atan2(tz, tx);
                float wrapped = Mathf.PosMod(tangAngle, Mathf.Pi);
                int sectorKey = Mathf.PosMod(Mathf.RoundToInt(wrapped / stepA), 8);
                float qa = sectorKey * stepA;
                float dx = Mathf.Cos(qa), dz = Mathf.Sin(qa);
                float nx = -dz, nz = dx;
                float cx = (v0.X + v1.X + v2.X) / 3f, cz = (v0.Z + v1.Z + v2.Z) / 3f;
                int planeBucket = Mathf.RoundToInt(nx * cx + nz * cz); // 1m canonical plane buckets
                long key = ((long)(sectorKey + 4096) << 32) | (uint)(planeBucket + 10000000);
                if (!fits.TryGetValue(key, out var g))
                {
                    g = new PlaneFitGroup { DirX = dx, DirZ = dz, Office = IsOfficeGroup(keys[part].X, cx, cz) };
                    fits[key] = g;
                }
                float u0 = v0.X * dx + v0.Z * dz;
                float u1 = v1.X * dx + v1.Z * dz;
                float u2 = v2.X * dx + v2.Z * dz;
                float mn = Mathf.Min(u0, Mathf.Min(u1, u2)), mx = Mathf.Max(u0, Mathf.Max(u1, u2));
                if (mn < g.MinU) g.MinU = mn;
                if (mx > g.MaxU) g.MaxU = mx;
                triGroup[t] = g;
            }

            foreach (var g in fits.Values)
            {
                float rawSpan = g.MaxU - g.MinU;
                if (rawSpan < 2.6f)
                {
                    // Narrow strips still use pure linear u_local attributes (no normal-dependent UV).
                    g.U0 = g.MinU; g.BayW = g.Office ? 1.8f : 3.2f; g.Usable = Mathf.Max(rawSpan, 0.5f);
                    continue;
                }
                float margin = Mathf.Clamp(rawSpan * 0.08f, 0.28f, 0.75f);
                float usable = rawSpan - 2f * margin;
                if (usable < 2.2f)
                {
                    g.U0 = g.MinU; g.BayW = g.Office ? 1.8f : 3.2f; g.Usable = Mathf.Max(rawSpan, 0.5f);
                    continue;
                }
                float targetBay = g.Office ? 1.8f : 3.3f;
                float minBay = g.Office ? 1.2f : 2.4f;
                float maxBay = g.Office ? 2.6f : 4.5f;
                int nBay = Mathf.Max(1, Mathf.RoundToInt(usable / targetBay));
                float bayW = usable / nBay;
                if (bayW < minBay) nBay = Mathf.Max(1, Mathf.FloorToInt(usable / minBay));
                else if (bayW > maxBay) nBay = Mathf.CeilToInt(usable / maxBay);
                bayW = usable / Mathf.Max(1, nBay);
                g.BayW = bayW; g.U0 = g.MinU + margin; g.Usable = usable;
            }

            int totalOut = validTris * 3;
            var outPos = new Vector3[totalOut];
            var outUV = new Vector2[totalOut];
            var outUV2 = new Vector2[totalOut];
            int cOut = 0;
            for (int t = 0; t < triCount; t++)
            {
                int part = triPart[t];
                if (part < 0) continue;
                var g = triGroup[t];
                for (int k = 0; k < 3; k++)
                {
                    Vector3 v = vertices[indices[t * 3 + k]];
                    outPos[cOut] = v;
                    bool hasField = g != null && g.BayW > 0.25f;
                    float uLocal = hasField ? (v.X * g.DirX + v.Z * g.DirZ - g.U0) : 0f;
                    float bayW = hasField ? g.BayW : 1f;
                    if (styles[part] > 1.5f) bayW = -bayW; // negative bayW encodes plain cladding
                    outUV[cOut] = new Vector2(uLocal, bayW);

                    float bot = bottoms[part], top = bottoms[part] + keys[part].Y;
                    float useW = hasField ? g.Usable : 0f;
                    int bq = Mathf.Clamp(Mathf.RoundToInt(bot * 4f), 0, 2047);   // 0.25m, 11 bits (0..511.75m)
                    int tq = Mathf.Clamp(Mathf.RoundToInt(top * 4f), 0, 2047);   // 0.25m, 11 bits
                    int uq = Mathf.Clamp(Mathf.RoundToInt(useW * 2f), 0, 1023);  // 0.5m, 10 bits (0..511m)
                    int packed = (bq << 21) | (tq << 10) | uq;
                    float packedF = BitConverter.Int32BitsToSingle(packed);
                    outUV2[cOut] = new Vector2(keys[part].X, packedF);
                    cOut++;
                }
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = outPos;
            arrays[(int)Mesh.ArrayType.TexUV] = outUV;
            arrays[(int)Mesh.ArrayType.TexUV2] = outUV2;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            world.AddChild(new MeshInstance3D
            {
                Name = $"Kowloon_{layer}_{i:000}", Mesh = mesh, MaterialOverride = walls,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = layer == "kowloon" ? 4200 : (mesh.GetAabb().Size.Y > 58 ? 4200 : 720)
            });
            faces += validTris;
            if (i % 8 == 7) yield return "载入九龙实景建筑";
        }
        GD.Print($"[Kowloon] layer={layer} fittedUVPlanes=true nonIndexed=true faces={faces} cells={count}");
    }
}
