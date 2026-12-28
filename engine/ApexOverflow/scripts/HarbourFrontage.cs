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
        foreach(var tint in new[]{new Color("#cbb89d"),new Color("#b88e7e"),new Color("#c0bdab"),new Color("#aaa99d")})
        {
            int count=reader.ReadInt32();
            Vector3 ReadPoint()=>new(reader.ReadSingle(),4.972f,reader.ReadSingle());
            for(int i=0;i<count;i++)b.Tri(ReadPoint(),ReadPoint(),ReadPoint(),tint,Vector3.Up);
        }
        var stone=new ShaderMaterial{Shader=new Shader{Code="""
            shader_type spatial;
            render_mode cull_disabled;
            varying vec2 p;
            void vertex(){p=VERTEX.xz;}
            void fragment(){
                vec2 grid=p/vec2(.78,.39);
                grid.x+=mod(floor(grid.y),2.)*.5;
                vec2 edge=abs(fract(grid)-.5);
                vec2 joint=smoothstep(vec2(.47),vec2(.5),edge);
                float fade=1.-smoothstep(.08,.48,length(fwidth(p)));
                float grain=fract(sin(dot(floor(grid),vec2(7.31,19.532)))*348.12);
                ALBEDO=pow(COLOR.rgb,vec3(2.2))*(.91+fade*(.14*grain-.33*max(joint.x,joint.y)));
                ROUGHNESS=.81;
            }
            """}};
        b.Commit(world,"HarbourWalks",stone,false);
    }

    internal static void Build(RaceWorld world)
    {
        const string path=HongKongCircuit.Root+"routes/frontage.csv";
        if(!RuntimeAssets.Exists(path)) return;
        var frames=new ArrayMesh[6];var detailed=new ArrayMesh[6];
        for(int i=0;i<6;i++)
        {
            frames[i]=Window(i,false); detailed[i]=Window(i,true);
            GD.Print($"[HKWindow] family={i} base={frames[i].SurfaceGetArrayLen(0)/3} close={detailed[i].SurfaceGetArrayLen(0)/3}");
        }
        var panes=world.HarbourGlass=new ShaderMaterial {Shader=new Shader {Code="""
            shader_type spatial;
            render_mode cull_disabled;
            uniform float night=0.;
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
                EMISSION=glass?lamp*night*(.033+.45*smoothstep(.29,.91,suite))*(.78-.39*y):vec3(0.);
            }
            """}};
        var metal=MeshBatch.VertexColorMaterial(.52f,.19f);
        var groups=new Dictionary<(int,int),List<Transform3D>>();
        var decks=new Dictionary<int,MeshBatch>();
        var tubes=new Dictionary<int,MeshBatch>();
        var neon=world.HarbourNeon=new ShaderMaterial {Shader=new Shader {Code="""
            shader_type spatial;
            render_mode cull_disabled;
            uniform float night=0.;
            void fragment(){ ALBEDO=COLOR.rgb*.2; EMISSION=pow(COLOR.rgb,vec3(2.2))*mix(.72,7.8,night); }
            """}};
        Color[] glow={new("#ff254b"),new("#27e6c3"),new("#ffac33"),new("#ff486d"),new("#61c9ff")};
        var labels=new List<Vector3>();
        int windows=0,plazas=0,serial=0;
        BuildWalks(world);
        using var file=new StreamReader(new MemoryStream(RuntimeAssets.GetBytes(path)));
        while(file.ReadLine() is string row)
        {
            var fields=row.Split(',');float F(int n)=>float.Parse(fields[n],CultureInfo.InvariantCulture);
            int type=(int)F(0),station=(int)F(1),key=station/96;
            var p=new Vector3(F(2),F(4),F(3));var normal=new Vector3(F(5),0,F(6)).Normalized();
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
                int floor=(int)F(7),variant=(stamp+station/35)%6;
                if(floor>0)
                {
                    if(!groups.TryGetValue((key,variant),out var list)) groups[(key,variant)]=list=new();
                    list.Add(new Transform3D(basis,p));windows++;
                    continue;
                }
                Color accent=(stamp%6) switch {0=>new("#bc282b"),1=>new("#006b56"),2=>new("#163669"),3=>new("#a52f28"),4=>new("#d58325"),_=>new("#224d3b")};
                Box(0,0,.04f,2.06f,3.23f,.19f,Black);
                foreach(int side in new[]{-1,1})
                {
                    Box(.49f*side,-.12f,.154f,.93f,2.65f,.05f,new("#3e5862"));
                    Box(.94f*side,-.13f,.19f,.075f,2.95f,.11f,Aluminium);
                    Box(.1f*side,-.32f,.26f,.035f,.51f,.055f,Aluminium);
                }
                Box(0,1.32f,.23f,2.1f,.58f,.36f,accent);
                Box(0,1.01f,.41f,2.12f,.06f,.74f,Aluminium);
                if(stamp%3==0)
                {
                    Box(-.49f,-.04f,.198f,.72f,.56f,.05f,Aluminium);
                    Box(-.49f,-.04f,.23f,.66f,.5f,.036f,new("#fff5d6"));
                    Box(-.49f,.12f,.254f,.64f,.098f,.016f,Rust);
                    for(int j=0;j<4;j++)Box(-.49f,-.123f-j*.036f,.257f,.5f-j*.051f,.012f,.015f,Black);
                    Text(P(-.49f,-.018f,.27f),normal,Notices[stamp%Notices.Length],.101f,Black);
                }
                if(labels.Exists(q=>q.DistanceSquaredTo(p)<135))continue;
                labels.Add(p);
                if(!tubes.TryGetValue(key,out var strip))tubes[key]=strip=new MeshBatch();
                Color tube=glow[stamp%glow.Length];
                foreach(int sign in new[]{-1,1})
                {
                    strip.Box(P(0,3.78f,1.35f+sign*.407f),new(.342f,3.45f,.057f),tube,yaw);
                    strip.Box(P(0,3.78f+sign*1.71f,1.35f),new(.342f,.057f,.845f),tube,yaw);
                    strip.Box(P(0,1.32f+sign*.257f,.437f),new(2.04f,.027f,.028f),tube,yaw);
                }
                for(int k=0;k<6;k++) strip.Box(P(-.86f+k*.345f,1.005f,.73f),new(.12f,.06f,.074f),new("#ffcb7e"),yaw);
                if(stamp%2==0)world.HarbourLighting?.AddChild(new OmniLight3D{Position=P(0,2.4f,1.94f),LightColor=tube,
                    LightEnergy=3.6f,OmniRange=6.7f,DistanceFadeEnabled=true,DistanceFadeBegin=35f,DistanceFadeLength=20f});
                string name=Shops[stamp%Shops.Length];
                Text(P(0,1.32f,.44f),normal,name,.342f,Colors.White);
                foreach(float y in new[]{2.22f,5.31f}) Box(0,y,.8f,.065f,.085f,1.65f,Black);
                Box(0,3.78f,1.35f,.26f,3.69f,1.02f,Aluminium);
                Box(0,3.78f,1.35f,.294f,3.58f,.93f,accent);
                foreach(int sign in new[]{-1,1})Text(P(sign*.16f,3.78f,1.35f),right*sign,string.Join("\n",name.ToCharArray()),.48f,tube.Lightened(.36f)*1.8f);
            }
            else if(type is 2 or 3 or 4)
            {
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
