using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ApexOverflowNative;

internal static class HarbourFrontage
{
    private static readonly Color Aluminium=new("#c7c6ba"), Black=new("#26363c"), Teal=new("#176158"), Rust=new("#9c4933");
    private static readonly string[] Notices={"小心台階","嚴禁泊車","保持通道暢通","請勿阻塞","卸貨區","請勿吸煙","管理處","上落客區"};
    private static readonly string[] Shops={"海港茶餐廳","大華藥房","金輝燒味","廣東餅家","龍記冰室","永興五金","生記粥麵","海景酒樓","新華眼鏡","好彩茶樓","德昌押","九龍士多"};
    private static ArrayMesh Window(int type, bool close)
    {
        var b=new MeshBatch();
        Color trim=type%3==0?Teal:type%3==1?Aluminium:Black;
        void Box(float x,float y,float z,float w,float h,float d,Color c)=>b.Box(new(x,y,z),new(w,h,d),c);
        Box(0,0,.025f,1.86f,1.76f,.13f,Black);
        for(int i=-1;i<=1;i++)
        {
            float x=i*.574f;
            Box(x,0,.101f,.546f,1.57f,.045f,type%2==0?new("#526c77"):new("#345461"));
            if(type==1 || type==4)for(int j=0;j<12;j++) Box(x,.68f-j*.067f,.132f,.535f,.024f,.025f,Aluminium);
            foreach(int side in new[]{-1,1}) Box(x+side*.28f,0,.147f,.035f,1.65f,.065f,trim);
            Box(x,.39f,.15f,.552f,.046f,.07f,trim);
            Box(x+.23f,-.13f,.196f,.033f,.17f,.06f,Aluminium);
            if(!close)continue;
            if(type is 1 or 4)
            {
                // Round tilt rods, pivot ferrules and the lower rail of the blinds.
                foreach(int edge in new[]{-1,1})
                {
                    float rx=x+edge*.185f;
                    b.Cylinder(new(rx,-.075f,.152f),.006f,.006f,.81f,6,Black);
                    for(int slat=0;slat<12;slat++)b.Cylinder(new(rx,.673f-slat*.067f,.152f),.012f,.012f,.014f,6,Aluminium);
                }
                Box(x,-.084f,.149f,.522f,.029f,.04f,trim);
            }
            // Rubber gaskets, stepped extrusion, split fanlight, hinges and a round lever.
            foreach(int side in new[]{-1,1})
            {
                for(int k=0;k<3;k++)
                {
                    Color edge=k==0?Black:k==1?trim:Aluminium;
                    Box(x+side*(.239f+k*.012f),0,.139f+k*.014f,.012f,1.57f,.015f,edge);
                    Box(x,side*(.741f+k*.014f),.139f+k*.014f,.48f,.014f,.015f,edge);
                }
                float hinge=x-.255f, y=side*.39f-.18f;
                Box(hinge,y,.176f,.049f,.154f,.02f,trim);
                for(int k=-1;k<=1;k++) b.Cylinder(new(hinge,y+k*.049f-.023f,.198f),.018f,.018f,.046f,10,k==0?Black:Aluminium);
                foreach(int h in new[]{-1,1})b.Cylinder(new(hinge,y+h*.077f-.006f,.198f),.017f,.014f,.012f,8,Aluminium);
                for(int j=0;j<3;j++)b.Cylinder(new(x+side*.155f,.415f+j*.031f,.186f),.013f,.013f,.028f,8,Aluminium);
            }
            b.Cylinder(new(x+.227f,-.23f,.235f),.015f,.014f,.19f,10,Aluminium);
            foreach(int side in new[]{-1,1}) Box(x+.227f,-.14f+side*.078f,.21f,.026f,.025f,.053f,trim);
            for(int k=-1;k<=1;k++)Box(x+k*.159f,.57f,.162f,.014f,.32f,.02f,trim);
        }
        foreach(int side in new[]{-1,1}) Box(0,side*.82f,.14f,1.83f,.072f,.11f,trim);
        Box(0,-.925f,.16f,2.0f,.126f,.46f,Aluminium);
        if(type>=3)
        {
            float x=type==3?.42f:-.42f;
            Box(x,-1.28f,.29f,.92f,.54f,.51f,new("#ccc6ae"));
            foreach(int side in new[]{-1,1})
            {
                Box(x+.32f*side,-1.58f,.29f,.042f,.052f,.59f,Black);
                Box(x+.32f*side,-1.29f,.052f,.04f,.64f,.08f,Black);
            }
            if(close)
            {
                for(int j=0;j<52;j++)Box(x-.382f+j*.011f,-1.28f,.593f,.004f,.429f,.008f,Aluminium);
                foreach(int side in new[]{-1,1})
                {
                    b.Cylinder(new(x+side*.32f,-1.64f,.43f),.027f,.027f,.085f,8,Aluminium);
                    for(int j=0;j<10;j++)Box(x+side*.464f,-1.44f+j*.037f,.28f,.015f,.016f,.32f,Black);
                }
            }
            Box(x-.1f,-1.28f,.56f,.58f,.45f,.04f,Black);
            for(int j=-6;j<=6;j++)Box(x-.1f,-1.28f+j*.033f,.587f,.59f,.013f,.026f,Aluminium);
            for(int j=0;j<7;j++)Box(x+.32f,-1.39f+j*.032f,.55f,.128f,.015f,.02f,Black);
        }
        if(type==2 || type==5)
        {
            Box(0,-.95f,.31f,2.12f,.09f,.7f,Black);
            for(int i=-6;i<=6;i++)Box(i*.16f,-.49f,.645f,.026f,.94f,.026f,trim);
            if(close)for(int j=-6;j<=6;j++)
            {
                b.Cylinder(new(j*.16f,-.94f,.645f),.019f,.019f,.91f,8,Aluminium);
                foreach(float y in new[]{-.90f,-.11f}) b.Cylinder(new(j*.16f,y,.645f),.028f,.023f,.044f,6,trim);
            }
            Box(0,-.032f,.645f,2.05f,.045f,.055f,Aluminium);
        }
        return b.BuildMesh("HongKongCasement");
    }

    private static void BuildWalks(RaceWorld world)
    {
        using var reader=new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(HongKongCircuit.Root+"routes/pavement.bin")));
        var b=new MeshBatch();
        Color[] layers=[new("#c5bdb0"),new("#b9b6ae"),new("#b4aa98"),new("#52733f"),new("#b3b1aa")];
        for(int layer=0;layer<layers.Length;layer++)
        {
            var tint=layers[layer]; int count=reader.ReadInt32();
            Vector3 ReadPoint()=>new(reader.ReadSingle(),layer==3?4.935f:4.972f,reader.ReadSingle());
            for(int i=0;i<count;i++)b.Tri(ReadPoint(),ReadPoint(),ReadPoint(),tint,Vector3.Up);
        }
        using(var apron=new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(HongKongCircuit.Root+"routes/street-apron.bin"))))
        {
            Vector3 Read()=>new(apron.ReadSingle(),4.963f,apron.ReadSingle());
            int count=apron.ReadInt32();
            for(int i=0;i<count;i++)b.Tri(Read(),Read(),Read(),new("#a79f91"),Vector3.Up);
        }
        var stone=new ShaderMaterial{Shader=new Shader{Code="""
            shader_type spatial;
            render_mode cull_disabled;
            varying vec2 p;
            void vertex(){p=VERTEX.xz;}
            void fragment(){
                vec2 grid=p/vec2(.6,.3);
                vec2 band=abs(fract(p/4.8)-.5);
                float border=smoothstep(.45,.47,max(band.x,band.y));
                grid.x+=mod(floor(grid.y),2.)*.5;
                vec2 edge=abs(fract(grid)-.5);
                vec2 joint=smoothstep(vec2(.47),vec2(.5),edge);
                float fade=1.-smoothstep(.08,.48,length(fwidth(p)));
                float grain=fract(sin(dot(floor(grid),vec2(7.31,19.532)))*348.12);
                ALBEDO=pow(COLOR.rgb,vec3(2.2))*(.91+fade*(.14*grain-.33*max(joint.x,joint.y)));
                ALBEDO*=1.-.26*border*(1.-smoothstep(35.,105.,length(VERTEX)));
                if(COLOR.g>COLOR.r+.08) ALBEDO=pow(COLOR.rgb,vec3(2.2))*(.95+.05*sin(p.x*2.)+.04*cos(p.y*3.)+.14*grain*fade);
                ROUGHNESS=.81;
            }
            """}};
        b.Commit(world,"HarbourWalks",stone,false);
    }

    internal static void Build(RaceWorld world,List<(Vector3 Position,Vector3 Normal,float Station)> storefronts)
    {
        const string path=HongKongCircuit.Root+"routes/frontage.csv";
        if(!RuntimeAssets.Exists(path)) return;
        var frames=new ArrayMesh[6];var detailed=new ArrayMesh[6];
        for(int i=0;i<6;i++)
        {
            frames[i]=Window(i,false); detailed[i]=Window(i,true);
            GD.Print($"[HKWindow] family={i} base={RuntimeAssets.MeshTriangles(frames[i])} close={RuntimeAssets.MeshTriangles(detailed[i])}");
        }
        var panes=new ShaderMaterial {Shader=new Shader {Code="""
            shader_type spatial;
            uniform float illumination = 1.0;
            render_mode cull_disabled;
            varying flat float suite;
            varying float y;
            void vertex(){
                suite=fract(sin(dot(floor(MODEL_MATRIX[3].xyz/vec3(5.,2.,5.)),vec3(1.47,2.81,7.08)))*249.73);
                y=VERTEX.y;
            }
            void fragment(){
                bool glass=distance(COLOR.rgb,vec3(.322,.424,.467))<.023 || distance(COLOR.rgb,vec3(.204,.329,.38))<.023;
                ALBEDO=pow(COLOR.rgb,vec3(1.92));
                ROUGHNESS=glass?.18:.52;
                METALLIC=glass?.07:.26;
                vec3 lamp=mix(vec3(1.,.56,.25),vec3(.6,.86,1.),smoothstep(.79,.92,suite));
                EMISSION=glass && illumination>.5?lamp*(.033+.45*smoothstep(.29,.91,suite))*(.78-.39*y):vec3(0.);
            }
            """}};
        // The storefronts share the nine photographic HK arrays already bound to survey walls.
        // In the trim batch UV.x selects the material. Horizontal caps use a separate projection.
        var fronts = new ShaderMaterial { Shader=new Shader { Code="""
            shader_type spatial;
            uniform float illumination = 1.0;
            render_mode cull_disabled;
            uniform sampler2DArray hk_BaseColor : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
            uniform sampler2DArray hk_Normal : filter_linear_mipmap, repeat_enable;
            uniform sampler2DArray hk_Roughness : filter_linear_mipmap, repeat_enable;
            uniform bool hk_baked = false;
            varying vec3 pos;
            varying vec3 face;
            varying flat float tile;
            void vertex(){pos=VERTEX;face=NORMAL;tile=UV.x;}
            void fragment(){
                vec3 n=normalize(face);
                vec3 t=abs(n.y)>.8?vec3(1.,0.,0.):normalize(cross(vec3(0.,1.,0.),n));
                vec3 b=cross(n,t);
                vec2 metres=vec2(dot(pos,t),dot(pos,b));
                vec3 uv=vec3(metres/(tile==2.?1.7:1.05),tile);
                vec3 stone=vec3(.38,.35,.29);
                ROUGHNESS=.75;
                if(hk_baked){
                    stone=texture(hk_BaseColor,uv).rgb;
                    vec2 relief=texture(hk_Normal,uv).rg*2.-1.;
                    n=normalize(n+(t*relief.x+b*relief.y)*.88);
                    ROUGHNESS=texture(hk_Roughness,uv).r;
                }
                vec2 joint=abs(fract(metres/vec2(.48,.28))-.5);
                float grout=smoothstep(.48,.5,max(joint.x,joint.y))*(1.-smoothstep(9.,27.,length(VERTEX)));
                ALBEDO=stone*(.65+.35*smoothstep(4.9,5.7,pos.y))*(1.-.35*grout);
                NORMAL=normalize(mat3(VIEW_MATRIX)*n);
                if(dot(NORMAL,VIEW)<0.) NORMAL=-NORMAL;
            }
            """ }};
        if(world.HarbourWalls is {} walls)
            foreach(var param in new[]{"hk_BaseColor","hk_Normal","hk_Roughness","hk_baked"})
                fronts.SetShaderParameter(param,walls.GetShaderParameter(param));
        var masonry=new Dictionary<int,MeshBatch>();
        var displays=new Dictionary<int,MeshBatch>();
        var showcase=new ShaderMaterial { Shader=new Shader { Code="""
            shader_type spatial;
            uniform float illumination = 1.0;
            render_mode cull_disabled;
            varying vec3 p;
            void vertex(){p=VERTEX;}
            void fragment(){
                vec3 tint=pow(COLOR.rgb,vec3(2.2));
                float edge=pow(1.-clamp(abs(dot(NORMAL,VIEW)),0.,1.),3.);
                float light=.18+.36*smoothstep(5.1,7.6,p.y);
                ALBEDO=tint*.24;
                EMISSION=tint*light*illumination+vec3(.045,.10,.15)*edge;
                ROUGHNESS=.19; SPECULAR=.66;
            }
            """ }};
        var metal=MeshBatch.VertexColorMaterial(.52f,.19f);
        var groups=new Dictionary<(int,int),List<Transform3D>>();
        var decks=new Dictionary<int,MeshBatch>();
        var tubes=new Dictionary<int,MeshBatch>();
        var neon=new ShaderMaterial {Shader=new Shader {Code="""
            shader_type spatial;
            uniform float illumination = 1.0;
            render_mode cull_disabled;
            void fragment(){ ALBEDO=COLOR.rgb*.2; EMISSION=pow(COLOR.rgb,vec3(2.2))*3.2*illumination; }
            """}};
        foreach(var material in new[]{panes, showcase, neon})
            material.SetShaderParameter("illumination",world.CurrentStyle.Night ? 1f : .08f);
        Color[] glow={new("#ff254b"),new("#27e6c3"),new("#ffac33"),new("#ff486d"),new("#61c9ff")};
        var labels=new List<Vector3>();
        var signBays=new List<HarbourShopSigns.Bay>();
        int windows=0,plazas=0,serial=0;
        BuildWalks(world);
        using var file=new StreamReader(new MemoryStream(RuntimeAssets.GetBytes(path)));
        IEnumerable<string> Rows()
        {
            while(file.ReadLine() is string row) yield return row;
            foreach(var (pos,n,s) in storefronts)
                yield return FormattableString.Invariant($"0,{s},{pos.X},{pos.Z},{pos.Y},{n.X},{n.Z},0");
        }
        foreach(string row in Rows())
        {
            var fields=row.Split(',');float F(int n)=>float.Parse(fields[n],CultureInfo.InvariantCulture);
            int type=(int)F(0),station=(int)F(1),key=station/96;
            var p=new Vector3(F(2),F(4),F(3));var normal=new Vector3(F(5),0,F(6)).Normalized();
            // Keep fixtures off both liners and away from the approach walls.
            if(HongKongCircuit.NearStructure(station))continue;
            if(type is 2 or 3 or 4 && (station<2600 || ((int)Mathf.Abs(p.X*3+p.Z))%4!=0))continue;
            var right=Vector3.Up.Cross(normal);float yaw=Mathf.Atan2(normal.X,normal.Z);
            var basis=new Basis(right,Vector3.Up,normal);
            var stamp=++serial;
            if(!decks.TryGetValue(key,out var b)) decks[key]=b=new MeshBatch();
            Vector3 P(float x,float y,float z)=>p+basis*new Vector3(x,y,z);
            void Box(float x,float y,float z,float w,float h,float d,Color c){ decks[key]=b; b.Box(P(x,y,z),new(w,h,d),c,yaw); }
            void Text(Vector3 center,Vector3 facing,string message,float height,Color color)
            {
                world.AddChild(new Label3D {Font=AppFonts.SansBold,FontSize=64,PixelSize=height/64,OutlineSize=0,
                    Position=center,Rotation=new(0,Mathf.Atan2(facing.X,facing.Z),0),Text=message,Modulate=color,
                    DoubleSided=false,VisibilityRangeEnd=110,CastShadow=GeometryInstance3D.ShadowCastingSetting.Off});
            }
            if(type==0)
            {
                // Upper windows come from the shared wall shader; ground-floor retail is replaced by the
                // unified wall-verified HongKongGroundFloor modules (no partial 3D casement/window patches).
                continue;
            }
            else if(type is 2 or 3 or 4)
            {
                if(!HarbourPublicSpace.ClearOfCarriageway(world,p,4.5f))continue;
                plazas++;
                // Bench, stone end blocks, low bollard lamps and a bronze back rail.
                for(int j=-3;j<=3;j++)Box(0,.47f,j*.083f,3.1f,.054f,.072f,new("#865639"));
                foreach(int side in new[]{-1,1})
                {
                    Box(side*1.21f,.20f,0,.24f,.49f,.61f,Aluminium);
                    Box(side*1.21f,.65f,-.26f,.05f,.54f,.06f,Teal);
                    if(type==2)
                    {
                        b.Cylinder(P(side*2,-.1f,0),.091f,.076f,.89f,16,Black);
                        if(!tubes.TryGetValue(key,out var bollards))tubes[key]=bollards=new MeshBatch();
                        bollards.Cylinder(P(side*2,.79f,0),.075f,.075f,.061f,16,new("#ffca84"));
                    }
                }
                for(int j=0;j<4;j++)Box(0,.63f+j*.076f,-.24f,3.1f,.063f,.05f,new("#996b49"));
            }
        }
        HongKongGroundFloor.Build(world,signBays);
        HongKongCurbsideProps.Build(world);
        HarbourShopSigns.Build(world,signBays);
        foreach(var (key,batch) in masonry) batch.Commit(world,$"HKShopTile_{key}",fronts,false).VisibilityRangeEnd=135;
        foreach(var (key,batch) in displays) batch.Commit(world,$"HKShopGlass_{key}",showcase,false).VisibilityRangeEnd=170;
        GD.Print($"[HKShop] tiles={masonry.Count} displays={displays.Count}");
        foreach(var (key,strip) in tubes)strip.Commit(world,$"NeonTrim_{key}",neon,false).VisibilityRangeEnd=160;
        foreach(var (key,batch) in decks) batch.Commit(world,$"KowloonArcades_{key}",metal).VisibilityRangeEnd=260;
        foreach(var pair in groups)
        {
            var list=pair.Value;
            int family=pair.Key.Item2;
            foreach(bool close in new[]{false,true})
            {
                var mm=new MultiMesh {TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh=(close?detailed:frames)[family],InstanceCount=list.Count};
                for(int j=0;j<list.Count;j++)mm.SetInstanceTransform(j,list[j]);
                world.AddChild(new MultiMeshInstance3D {Name=(close?"CasementHardware":"MetalCasements")+$"_{pair.Key.Item1}_{family}",Multimesh=mm,
                    MaterialOverride=panes,VisibilityRangeBegin=close?0:32,VisibilityRangeEnd=close?32:112,
                    CastShadow=GeometryInstance3D.ShadowCastingSetting.Off});
            }
        }
        GD.Print($"[HarbourFrontage] windows={windows} projectingSigns={labels.Count} plaza={plazas}");
    }
}
