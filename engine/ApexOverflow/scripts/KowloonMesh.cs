using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ApexOverflowNative;

internal static class KowloonMesh
{
    internal static IEnumerable<string> Build(RaceWorld world)
    {
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(HongKongCircuit.Root + "routes/kowloon.bin")));
        if (new string(reader.ReadChars(4)) != "KHK2") throw new InvalidDataException("Kowloon geometry version");
        int count = reader.ReadInt32(), buildings = reader.ReadInt32();
        var walls = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled;
            uniform float night = 0.;
            varying vec3 metres;
            varying flat vec2 building;
            varying flat float facade_style;
            void vertex(){ metres = VERTEX; building = UV; facade_style = UV2.x; }
            void fragment(){
                vec3 n = normalize(cross(dFdx(metres),dFdy(metres)));
                NORMAL = normalize(mat3(VIEW_MATRIX)*n);
                if(dot(NORMAL,VIEW)<0.0) NORMAL=-NORMAL;
                float seed=max(building.x,0.0);
                float height=building.y;
                // Surveyed triangles are facades only when upright. Roofs, ramps,
                // tapered shells and podium bowls stay clean cladding instead of
                // receiving the torn checkered residential-window illusion.
                float upright=1.0-smoothstep(0.085,0.19,abs(n.y));
                float windows_on=step(facade_style,0.5)*upright;
                float family=fract(seed*41.39);
                bool high=height>65.;
                bool office=(height>34. && family>.63) || height>200.;
                bool ribbon=!office && family<.24;
                vec2 tangent=normalize(vec2(-n.z,n.x)+vec2(1e-5));
                float t=dot(metres.xz,tangent)+seed*43.0;
                float floorH=office?3.92:3.03+seed*.24;
                vec2 uv=vec2(t/(office?1.52:(ribbon?2.05:2.92)),(metres.y-4.78)/floorH);
                vec2 aa=clamp(fwidth(uv)*.52,vec2(.002),vec2(.46));
                float fade=1.-smoothstep(.12,.62,max(aa.x,aa.y));
                vec2 w=abs(fract(uv)-.5);
                vec2 bounds=office?vec2(.475,.373):(ribbon?vec2(.474,.263):vec2(.326,.254));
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
                bool plain=facade_style>1.5;
                vec3 concrete=mix(vec3(.54,.53,.49),tile,.28)*(.93+.07*fract(seed*29.1));
                if(plain) wall=concrete*(.86+.14*upright);
                else wall=mix(concrete*.84,wall,upright);
                ALBEDO=roof?tile*.52:wall;
                ROUGHNESS=roof||plain?.88:mix(.86,.24,pane);
                // Offices light up in suites. Each flat shares one dimmer across its windows.
                float floorId=floor(uv.y);
                float zone=floor((uv.x+seed*9.)/(office?8.:2.));
                float suite=fract(sin(zone*13.31+floorId*23.7+seed*91.)*712.3);
                float level=fract(sin(floorId*12.7+seed*36.)*815.1);
                float glow=office?mix(.04,.47,smoothstep(.36,.88,level))*(.48+.52*suite):.018+.34*smoothstep(.53,.97,suite);
                float blind=1.-.54*smoothstep(.52,.82,fract(uv.y));
                vec3 lamp=office?mix(vec3(.51,.75,1.),vec3(1.,.84,.62),seed):mix(vec3(1.,.53,.23),vec3(.68,.84,1.),smoothstep(.72,.93,level));
                float groupFade=smoothstep(.32,.92,aa.y*2.);
                float power=mix(glow,office?.18:.092,groupFade)*mix(.77,blind*(1.-.79*mullion),fade);
                vec3 spill=lamp*power*windows_on*mix(office?.67:.32,pane,fade);
                if(high && family>.83)spill+=vec3(.07,.24,.35)*pier*.45;
                EMISSION=roof||plain?vec3(0.):night*spill;
            }
            """ } };
        world.HarbourWalls=walls;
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
            world.AddChild(new MeshInstance3D { Name=$"KowloonSurvey_{i:000}", Mesh=mesh, MaterialOverride=walls,
                CastShadow=GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd=mesh.GetAabb().Size.Y>85 ? 1900 : 420 });
            faces+=ni/3;
            if(i%35==34) yield return "载入九龙实景建筑";
        }
        GD.Print($"[Kowloon] models={buildings} faces={faces} cells={count}");
    }
}
