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

    private const string WallShaderCode = """
            shader_type spatial;
            render_mode cull_disabled;
            uniform bool hk_baked = false;
            uniform sampler2DArray hk_BaseColor : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
            uniform sampler2DArray hk_Normal : filter_linear_mipmap, repeat_enable;
            uniform sampler2DArray hk_Roughness : filter_linear_mipmap, repeat_enable;
            uniform bool district = false;
            uniform bool hk_night = false;
            varying flat vec3 face_normal;
            varying vec3 metres;
            varying flat vec2 building;
            varying flat float facade_style;
            varying vec3 street_tint;
            // Mean chromaticity per km and area. Confidence falls with lateral offset and small samples.
            vec3 street_color(vec2 pos){
                vec3 bias=vec3(0.);
                bias += vec3(0.027,0.013,-0.039) * (1.-smoothstep(60.,570.,distance(pos,vec2(-568.0,3148.8)))); // Central
                bias += vec3(0.067,-0.002,-0.067) * (1.-smoothstep(60.,570.,distance(pos,vec2(56.0,3325.0)))); // Admiralty
                bias += vec3(0.100,-0.015,-0.085) * (1.-smoothstep(60.,570.,distance(pos,vec2(-1401.0,2661.2)))); // SheungWan
                bias += vec3(-0.005,-0.029,0.034) * (1.-smoothstep(60.,570.,distance(pos,vec2(694.8,3376.5)))); // WanChai
                bias += vec3(0.027,0.045,-0.072) * (1.-smoothstep(60.,570.,distance(pos,vec2(787.5,1546.6)))); // TST
                bias += vec3(0.033,-0.011,-0.022) * (1.-smoothstep(60.,570.,distance(pos,vec2(978.0,1015.7)))); // TST
                bias += vec3(0.028,-0.004,-0.024) * (1.-smoothstep(60.,570.,distance(pos,vec2(527.9,-337.8)))); // YauMaTei
                bias += vec3(0.014,-0.014,-0.000) * (1.-smoothstep(60.,570.,distance(pos,vec2(656.4,440.3)))); // YauMaTei
                bias += vec3(0.114,-0.051,-0.063) * (1.-smoothstep(60.,570.,distance(pos,vec2(451.0,-892.8)))); // MongKok
                bias += vec3(0.094,0.023,-0.116) * (1.-smoothstep(60.,570.,distance(pos,vec2(502.9,1601.8)))); // CantonRoad
                bias += vec3(0.017,-0.026,0.009) * (1.-smoothstep(60.,570.,distance(pos,vec2(-243.0,652.0)))); // West
                return vec3(1.)+clamp(bias,vec3(-.25),vec3(.25));
            }
            void vertex(){ street_tint=street_color(VERTEX.xz); face_normal=NORMAL; metres = VERTEX; building = UV; facade_style = UV2.x; }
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
                bool central=metres.z>2480. && metres.z<3630. && metres.x<160. && metres.x> -1250.;
                bool office=(height>34. && family>(central?.27:.63)) || height>200.;
                bool waterfront=(metres.z>2550. && metres.z<3200.) || (metres.z>1300. && metres.z<1900.) || (metres.x<0. && metres.z>400. && metres.z<1200.);
                bool curtain=high && (central || waterfront) && family>.23;
                office=office||curtain;
                bool ribbon=!office && family<.24;
                vec2 tangent=normalize(vec2(-n.z,n.x)+vec2(1e-5));
                // Screen derivatives of a world-space normal are too noisy for UVs at HK80 scale.
                float plane=district?dot(metres.xz,tangent):(abs(n.x)>abs(n.z)?metres.z:metres.x);
                float t=plane+seed*43.0;
                float floorH=office?mix(3.68,4.13,seed):3.03+seed*.24;
                vec2 uv=vec2(t/(office?mix(1.25,1.83,seed):(ribbon?2.05:mix(2.51,3.38,fract(seed*29.7)))),(metres.y-4.78)/floorH);
                vec2 aa=clamp(fwidth(uv)*.52,vec2(.002),vec2(.46));
                float fade=1.-smoothstep(.12,.62,max(aa.x,aa.y));
                vec2 w=abs(fract(uv)-.5);
                vec2 bounds=curtain?vec2(.484,.445):office?vec2(.423,.314):(ribbon?vec2(.421,.261):vec2(.326,.254));
                // Stack kitchens and stair windows by column. Residents vary blinds independently.
                float column=fract(sin(floor(uv.x)*13.17+seed*56.)*3721.9);
                float suiteKey=fract(sin(dot(floor(uv),vec2(12.71,37.37))+seed*52.)*4375.3);
                if(!office){
                    bounds.x*=column<.18?.62:column<.56?1.:1.12;
                    bounds.y*=column<.18?.71:mix(.89,1.1,column);
                    w.y=abs(fract(uv.y)-.5-(column<.18?.085:0.));
                }
                vec2 aperture=1.-smoothstep(bounds-aa,bounds+aa,w);
                float pane=aperture.x*aperture.y*windows_on;
                // Recessed paired casements and narrow ventilation transoms on infill only.
                if(!office){
                    float stile=1.-smoothstep(.012,.026+aa.x,abs(w.x-bounds.x*.51));
                    float transom=1.-smoothstep(.012,.026+aa.y,abs(fract(uv.y)-.63));
                    pane*=1.-.84*max(stile*step(.18,column),transom*step(.37,suiteKey))*fade;
                }
                float bay=fract((uv.x+seed)*.25);
                float pier=1.-smoothstep(.062,.084,abs(bay-.5));
                if(!office&&!ribbon)pane*=1.-pier;
                // HK80 neighbourhoods. Blend across district boundaries, keep variation per building.
                // Linear reflectances art-directed from route/facade_samples.csv, with shadow lift.
                float palette=fract(seed*17.39);
                float finish=fract(seed*73.71+.21);
                float island=smoothstep(1950.,2500.,metres.z);
                float east=smoothstep(180.,820.,metres.x);
                float west=1.-smoothstep(-940.,-550.,metres.x);
                float north=1.-smoothstep(-720.,-90.,metres.z);
                float jade=smoothstep(250.,880.,metres.x)*(1.-north);
                vec3 pearl=vec3(.64,.60,.53), sandstone=vec3(.53,.385,.275);
                vec3 celadon=vec3(.295,.46,.40), rose=vec3(.58,.32,.285);
                vec3 silver=vec3(.46,.50,.535), plum=vec3(.32,.185,.19);
                vec3 hk=palette<.23?pearl:palette<.43?sandstone:palette<.65?silver:palette<.84?vec3(.37,.34,.30):celadon;
                hk=mix(hk,palette<.28?rose:palette<.63?pearl:sandstone,west*.76);
                hk=mix(hk,palette<.38?silver:palette<.65?pearl:vec3(.34,.375,.49),east*.68);
                vec3 tst=palette<.24?pearl:palette<.49?vec3(.355,.30,.30):palette<.72?silver:mix(sandstone,celadon,jade);
                vec3 yau=palette<.18?celadon:palette<.37?plum:palette<.55?vec3(.46,.435,.56):palette<.78?pearl:vec3(.51,.45,.38);
                vec3 kowloon=mix(tst,yau,1.-smoothstep(280.,820.,metres.z));
                kowloon=mix(kowloon,palette<.36?rose:palette<.57?plum:palette<.8?pearl:celadon,north*.85);
                kowloon=mix(kowloon,palette<.42?vec3(.285,.21,.25):silver,(1.-smoothstep(-370.,120.,metres.x))*.7);
                vec3 tile=mix(kowloon,hk,island)*street_tint*mix(.79,1.09,finish);
                vec3 trim=finish<.27?vec3(.075,.195,.17):finish<.53?vec3(.33,.155,.105):finish<.76?vec3(.16,.185,.23):pearl;
                vec3 frame=palette<.25?vec3(.34,.27,.20):palette<.51?vec3(.13,.21,.235):palette<.76?vec3(.38,.39,.42):vec3(.16,.135,.155);
                vec3 cladding=office?mix(frame,tile,.24):tile;
                float belt=smoothstep(.74,.78,fract(uv.y))*(1.-smoothstep(.93,.98,fract(uv.y)));
                float accent=office?.28*belt:(ribbon?.64*belt:.62*pier+.21*belt);
                cladding=mix(cladding,trim,accent*fade);
                float podium=1.-smoothstep(9.8,10.15,metres.y);
                if(height>16.)cladding=mix(cladding,mix(trim,frame,.54),podium*.65);
                vec3 glass=finish<.2?vec3(.037,.102,.09):finish<.4?vec3(.10,.079,.067):finish<.62?vec3(.057,.078,.115):finish<.81?vec3(.045,.057,.062):vec3(.10,.155,.165);
                if(office)glass=mix(glass,frame*.43,.40);
                float blinds=suiteKey;
                glass=mix(glass,vec3(.41,.37,.305),step(.63,blinds)*smoothstep(.19,.23,fract(uv.y)-(1.-blinds)*1.35)*fade*(office?.24:.61));
                glass+=vec3(.043,.069,.081)*pow(1.-abs(dot(NORMAL,VIEW)),2.);
                float mullion=(1.-smoothstep(.009,.019+aa.x,w.x))*fade;
                float shelf=smoothstep(.41,.47,w.y)*fade;
                // Projected sill shadow and pale window surrounds on older masonry.
                vec2 outer=1.-smoothstep(bounds+.036-aa,bounds+.036+aa,w);
                float casing=max(0.,outer.x*outer.y-aperture.x*aperture.y)*windows_on*fade;
                cladding=mix(cladding,finish>.52?pearl:frame,casing*(office?.22:.57));
                vec3 wall=mix(cladding,glass*street_tint,pane)*(1.-.27*shelf);
                wall=mix(wall,vec3(.42,.43,.38),mullion*pane*.76);
                if(curtain){
                    float rail=1.-smoothstep(.007,.021+aa.y,abs(fract(uv.y)-.12));
                    float fin=1.-smoothstep(.012,.026+aa.x,abs(fract(uv.x)-.5));
                    float sky=smoothstep(10.,180.,metres.y);
                    wall=mix(wall,glass*(.76+.48*sky),.73);
                    wall=mix(wall,frame,max(rail,fin)*.78*fade);
                }
                bool roof=abs(n.y)>.62;
                bool plain=!district && facade_style>1.5;
                vec3 concrete=mix(vec3(.54,.53,.49),tile,.28)*(.93+.07*fract(seed*29.1));
                if(plain || (!district && windows_on<0.5)) wall=concrete*(.86+.14*upright);
                else wall=mix(concrete*.84,wall,upright);
                vec2 slab=abs(fract(metres.xz/4.2)-.5);
                float seam=smoothstep(.478,.497,max(slab.x,slab.y))*(1.-smoothstep(38.,140.,length(VERTEX)));
                ALBEDO=roof?mix(vec3(.245,.235,.215),tile,.21)*(.84+.23*finish-.16*seam):wall;
                if(roof){
                    float stain=sin(metres.x*.51+sin(metres.z*.81))*cos(metres.z*.34+seed*8.);
                    ALBEDO*=1.-(.08+.12*stain)*(1.-smoothstep(50.,235.,length(VERTEX)));
                }
                ROUGHNESS=roof||plain?.88:mix(.86,.24,pane);
                // HK80 metres, continuous across adjacent triangles. Blender normals are +Y.
                float near_wall = 1.0-smoothstep(44.,125.,length(VERTEX));
                if(hk_baked && windows_on>0. && near_wall>0.){
                    float style_id=office ? (palette<.5?0.:2.):floor(fract(seed*79.23)*9.);
                    float scale=style_id==5.?1.55:style_id==2.?2.2:1.22;
                    vec2 wallUV=vec2(t,metres.y-4.78)/scale;
                    vec3 coord=vec3(wallUV,style_id);
                    float solidSkin=plain || (!district && windows_on<0.5) ? .85 : 0.;
                    float coverage=near_wall*max(windows_on,solidSkin)*(1.-pane)*(curtain?.18:1.);
                    vec3 stone=texture(hk_BaseColor,coord).rgb;
                    vec2 patchUV=wallUV*.23+seed;
                    float patchMix=.5+.24*sin(patchUV.x)+.24*cos(patchUV.y);
                    stone=mix(stone,texture(hk_BaseColor,coord+vec3(.48,.31,0.)).rgb,patchMix*.63);
                    float soot=.91+.055*sin(t*.74+seed*33.)+.035*sin(t*3.45+metres.y*.06);
                    float footing=1.-smoothstep(4.78,6.35,metres.y);
                    stone*=soot*(1.-footing*.48);
                    // Keep the tint and stone relief together across the distance fade.
                    vec3 grain=stone/max(.075,dot(stone,vec3(.25,.62,.13)));
                    vec3 textured=ALBEDO*mix(vec3(1.),grain,.38)*clamp(.62+dot(stone,vec3(.35,.58,.27)),.58,1.38);
                    ALBEDO=mix(ALBEDO,textured,coverage);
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
                if(hk_night && !roof && !plain && (windows_on>0. || (high && family>.83))){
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
                    vec3 bounce=cladding*vec3(.14,.091,.058)*(1.-pane)*(1.-smoothstep(6.,25.,metres.y));
                    EMISSION=bounce+spill*(central?.86:1.04)*(1.-.55*reveal)+reflection*dark*pane;
                    EMISSION+=lamp*.035*exp(-abs(metres.y-8.)*.39)*windows_on;
                }
            }
            """;

    internal static ShaderMaterial CreateDistrictWallMaterial(bool night)
    {
        var material = new ShaderMaterial { Shader = new Shader { Code = WallShaderCode } };
        material.SetShaderParameter("district", true);
        material.SetShaderParameter("hk_night", night);
        BindFacades(material);
        return material;
    }

    internal static IEnumerable<string> Build(RaceWorld world)
    {
        var walls = new ShaderMaterial { Shader = new Shader { Code = WallShaderCode } };
        BindFacades(walls);
        walls.SetShaderParameter("hk_night",world.CurrentStyle.Night);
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
