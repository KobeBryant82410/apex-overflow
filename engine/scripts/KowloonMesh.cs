using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ApexOverflowNative;

internal static class KowloonMesh
{
    private static void BindFacades(ShaderMaterial walls)
    {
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
                image.GenerateMipmaps(map == "Normal");
                layers.Add(image);
            }
            var texture = new Texture2DArray();
            if (texture.CreateFromImages(layers) != Error.Ok)
            {
                GD.PushWarning($"Failed to load Hong Kong {map} layers");
                return;
            }
            walls.SetShaderParameter("hk_" + map, texture);
        }
        walls.SetShaderParameter("hk_baked", true);
        GD.Print("[Harbour] facades=9 layers=27 size=512");
    }

    internal static IEnumerable<string> Build(RaceWorld world)
    {
        var walls = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled;
            uniform bool hk_baked = false;
            uniform sampler2DArray hk_BaseColor : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
            uniform sampler2DArray hk_Normal : filter_linear_mipmap, repeat_enable;
            uniform sampler2DArray hk_Roughness : filter_linear_mipmap, repeat_enable;
            uniform bool district = false;
            varying flat vec3 face_normal;
            varying vec3 metres;
            varying flat vec2 building;
            varying flat float facade_style;
            void vertex(){ face_normal=NORMAL; metres = VERTEX; building = UV; facade_style = UV2.x; }
            void fragment(){
                vec3 n = district ? normalize(face_normal) : normalize(cross(dFdx(metres),dFdy(metres)));
                NORMAL = normalize(mat3(VIEW_MATRIX)*n);
                if(dot(NORMAL,VIEW)<0.0) NORMAL=-NORMAL;
                float seed=max(building.x,0.0);
                float height=building.y;
                // Surveyed triangles are facades only when upright. Roofs, ramps,
                // tapered shells and podium bowls stay clean cladding instead of
                // receiving the torn checkered residential-window illusion.
                float upright=1.0-smoothstep(0.085,0.19,abs(n.y));
                float windows_on=(district ? 1. : step(facade_style,0.5))*upright;
                float family=fract(seed*41.39);
                bool high=height>65.;
                bool office=(height>34. && family>.63) || height>200.;
                bool ribbon=!office && family<.24;
                vec2 tangent=normalize(vec2(-n.z,n.x)+vec2(1e-5));
                // Screen derivatives of a world-space normal are too noisy for UVs at HK80 scale.
                float plane=district?dot(metres.xz,tangent):(abs(n.x)>abs(n.z)?metres.z:metres.x);
                float t=plane+seed*43.0;
                float floorH=district?3.15:(office?3.92:3.03+seed*.24);
                vec2 uv=vec2(t/(office?1.52:(ribbon?2.05:2.92)),(metres.y-4.78)/floorH);
                vec2 aa=clamp(fwidth(uv)*.52,vec2(.002),vec2(.46));
                float fade=1.-smoothstep(.12,.62,max(aa.x,aa.y));
                vec2 w=abs(fract(uv)-.5);
                vec2 bounds=office?vec2(.423,.314):(ribbon?vec2(.421,.261):vec2(.326,.254));
                vec2 aperture=1.-smoothstep(bounds-aa,bounds+aa,w);
                float pane=aperture.x*aperture.y*windows_on;
                float bay=fract((uv.x+seed)*.25);
                float pier=1.-smoothstep(.062,.084,abs(bay-.5));
                if(!office&&!ribbon)pane*=1.-pier;
                float palette=fract(seed*17.39);
                vec3 tile=palette<.22?vec3(.58,.49,.38):palette<.5?vec3(.46,.54,.49):palette<.78?vec3(.60,.59,.53):vec3(.49,.32,.27);
                vec3 trim=mix(vec3(.15,.30,.27),vec3(.43,.22,.16),step(.46,seed));
                if(high)tile=mix(tile,vec3(.59,.56,.48),.38);
                vec3 cladding=office?mix(vec3(.082,.15,.16),vec3(.23,.31,.34),seed):tile;
                if(!office)cladding=mix(cladding,trim,ribbon?step(.78,fract(uv.y))*.68:pier*.58);
                vec3 glass=mix(vec3(.028,.062,.067),vec3(.075,.183,.155),seed);
                if(office)glass=mix(glass,vec3(.052,.111,.178),palette);
                glass+=vec3(.043,.069,.081)*pow(1.-abs(dot(NORMAL,VIEW)),2.);
                float mullion=(1.-smoothstep(.009,.019+aa.x,w.x))*fade;
                float shelf=smoothstep(.41,.47,w.y)*fade;
                vec3 wall=mix(cladding,glass,pane)*(1.-.27*shelf);
                wall=mix(wall,vec3(.42,.43,.38),mullion*pane*.76);
                bool roof=abs(n.y)>.62;
                bool plain=!district && facade_style>1.5;
                vec3 concrete=mix(vec3(.54,.53,.49),tile,.28)*(.93+.07*fract(seed*29.1));
                if(plain) wall=concrete*(.86+.14*upright);
                else wall=mix(concrete*.84,wall,upright);
                ALBEDO=roof?tile*.52:wall;
                ROUGHNESS=roof||plain?.88:mix(.86,.24,pane);
                // HK80 metres, continuous across adjacent triangles. Blender normals are +Y.
                float near_wall = 1.0-smoothstep(44.,125.,length(VERTEX));
                if(hk_baked && windows_on>0. && near_wall>0.){
                    float style_id=office ? (palette<.5?0.:2.):floor(fract(seed*79.23)*9.);
                    float scale=style_id==5.?1.55:style_id==2.?2.2:1.22;
                    vec2 wallUV=vec2(t,metres.y-4.78)/scale;
                    vec3 coord=vec3(wallUV,style_id);
                    float coverage=near_wall*windows_on*(1.-pane);
                    vec3 stone=texture(hk_BaseColor,coord).rgb;
                    vec2 patchUV=wallUV*.23+seed;
                    float patchMix=.5+.24*sin(patchUV.x)+.24*cos(patchUV.y);
                    stone=mix(stone,texture(hk_BaseColor,coord+vec3(.48,.31,0.)).rgb,patchMix*.63);
                    float soot=.91+.055*sin(t*.74+seed*33.)+.035*sin(t*3.45+metres.y*.06);
                    float footing=1.-smoothstep(4.78,6.35,metres.y);
                    stone*=soot*(1.-footing*.48);
                    ALBEDO=mix(ALBEDO,stone,coverage*(office?.55:.90));
                    ROUGHNESS=mix(ROUGHNESS,texture(hk_Roughness,coord).r,coverage);
                    vec2 detail=texture(hk_Normal,coord).rg*2.-1.;
                    vec3 offset=vec3(tangent.x*detail.x,detail.y,tangent.y*detail.x);
                    NORMAL=normalize(NORMAL+mat3(VIEW_MATRIX)*offset*coverage*.75);
                }
                float recess=smoothstep(.0,.055,min(bounds.x-w.x,bounds.y-w.y));
                float reveal=(1.-recess)*pane*fade;
                float lintel=1.-smoothstep(.0,.047,abs(fract(uv.y)-.125));
                ALBEDO*=1.-.46*reveal-.16*lintel*windows_on*fade;
                float grazing=pow(1.-clamp(abs(dot(NORMAL,VIEW)),0.,1.),3.);
                EMISSION=vec3(0.);
                if(!roof && !plain && (windows_on>0. || (high && family>.83))){
                    // Offices light up in suites. Each flat shares one dimmer across its windows.
                    float floorId=floor(uv.y);
                    float zone=floor((uv.x+seed*9.)/(office?3.:2.));
                    float suite=fract(sin(zone*13.31+floorId*23.7+seed*91.)*712.3);
                    float level=fract(sin(floorId*12.7+seed*36.)*815.1);
                    float unit=fract(sin(floor(uv.x)*37.19+floorId*17.93+seed*53.2)*213.1);
                    float glow=office?.012+.46*smoothstep(.37,.91,.31*level+.44*suite+.25*unit):.01+.34*smoothstep(.49,.95,.65*suite+.35*unit);
                    float blind=1.-.54*smoothstep(.52,.82,fract(uv.y));
                    vec3 lamp=office?mix(vec3(.51,.75,1.),vec3(1.,.84,.62),seed):mix(vec3(1.,.53,.23),vec3(.68,.84,1.),smoothstep(.72,.93,level));
                    float groupFade=smoothstep(.32,.92,aa.y*2.);
                    float power=mix(glow,office?.18:.092,groupFade)*mix(.77,blind*(1.-.79*mullion),fade);
                    vec3 spill=lamp*power*windows_on*mix(office?.49:.26,pane,fade);
                    if(high && family>.83)spill+=vec3(.07,.24,.35)*pier*.45;
                    float dark=1.-smoothstep(.03,.21,glow);
                    vec3 reflection=mix(vec3(.014,.029,.055),vec3(.07,.13,.19),grazing);
                    EMISSION=spill*(1.-.55*reveal)+reflection*dark*pane;
                    EMISSION+=lamp*.035*exp(-abs(metres.y-8.)*.39)*windows_on;
                }
            }
            """ } };
        BindFacades(walls);
        world.HarbourWalls = walls;
        foreach(string stage in ReadBlocks(world,walls,"kowloon")) yield return stage;
        foreach(string stage in ReadBlocks(world,walls,"interiors")) yield return stage;
    }

    private static IEnumerable<string> ReadBlocks(RaceWorld world, ShaderMaterial walls, string layer)
    {
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(HongKongCircuit.Root + $"routes/{layer}.bin")));
        if (new string(reader.ReadChars(4)) != "KHK2") throw new InvalidDataException("Kowloon geometry version");
        int count = reader.ReadInt32(), buildings = reader.ReadInt32();
        long faces=0;
        for(int i=0; i<count; i++)
        {
            int parts=reader.ReadInt32(), offset=0;
            var ranges=new (int Length,Vector2 Key,float Style)[parts];
            for(int part=0;part<parts;part++)
            {
                int length=reader.ReadInt32(); int encoded=reader.ReadInt32();
                float style=0f, seed;
                if(encoded<0) { int code=-encoded-1; style=code/65521; seed=(code%65521)/65521f; }
                else seed=encoded/65521f;
                float bottom=reader.ReadSingle(), top=reader.ReadSingle();
                ranges[part]=(length,new Vector2(seed,top-bottom),style);
                offset+=length;
            }
            int nv=reader.ReadInt32(), ni=reader.ReadInt32();
            var keys=new Vector2[nv];
            var styles=new Vector2[nv];
            int start=0;
            foreach(var range in ranges)
            {
                Array.Fill(keys,range.Key,start,range.Length);
                Array.Fill(styles,new Vector2(range.Style,0f),start,range.Length);
                start+=range.Length;
            }
            if(offset!=nv) throw new InvalidDataException("Invalid building ranges");
            Vector3[] vertices=new Vector3[nv]; int[] indices=new int[ni];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(vertices.AsSpan()));
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));
            var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.TexUV]=keys;
            arrays[(int)Mesh.ArrayType.TexUV2]=styles;
            arrays[(int)Mesh.ArrayType.Vertex]=vertices;
            arrays[(int)Mesh.ArrayType.Index]=indices;
            var mesh=new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
            world.AddChild(new MeshInstance3D { Name=$"Kowloon_{layer}_{i:000}", Mesh=mesh, MaterialOverride=walls,
                CastShadow=GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd=mesh.GetAabb().Size.Y>58 ? 4200 : 720 });
            faces+=ni/3;
            if(i%35==34) yield return "载入九龙实景建筑";
        }
        GD.Print($"[Kowloon] layer={layer} models={buildings} faces={faces} cells={count}");
    }
}
