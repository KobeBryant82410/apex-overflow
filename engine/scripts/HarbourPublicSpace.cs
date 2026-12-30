using Godot;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

internal static class HarbourPublicSpace
{
    private static readonly Color Stone=new("#b7b4a9"), Steel=new("#536670"), Cap=new("#d1d3c9"), Teal=new("#25615e");
    private static IEnumerable<float[]> Rows(string name) => HongKongWorkshop.Rows("routes/"+name+".csv").Select(row=>row.Select(v=>v.ToFloat()).ToArray());

    internal static void Build(RaceWorld world,List<CityTreeKit.TreeSpec> trees)
    {
        var cells=new Dictionary<(int,int,bool),MeshBatch>();
        MeshBatch At(Vector3 p,bool far=false)
        {
            var key=(Mathf.FloorToInt(p.X/160),Mathf.FloorToInt(p.Z/160),far);
            if(!cells.TryGetValue(key,out var batch))cells[key]=batch=new MeshBatch();
            return batch;
        }
        var lights=new MeshBatch();
        var links=Rows("bridge-links").ToArray();
        foreach(var f in links)
        {
            Vector3 a=new(f[0],f[4],f[1]),end=new(f[2],f[4],f[3]);
            var dir=(end-a).Normalized();var side=Vector3.Up.Cross(dir);
            // Sampled extrema across the full facade opening, including oblique corners.
            end=a+dir*(f[6]+.32f);
            var p=(a+end)*.5f;
            var b=At(p,true);float yaw=Mathf.Atan2(dir.X,dir.Z),len=a.DistanceTo(end);
            var sill=a+dir*(f[5]-.46f);
            float depth=f[6]-f[5]+.96f;
            var collar=sill+dir*(depth*.5f);
            b.Box(collar-Vector3.Up*.33f,new(3.84f,.72f,depth),Steel,yaw);
            b.Box(collar+Vector3.Up*3.02f,new(3.92f,.45f,depth),Steel,yaw);
            foreach(int sign in new[]{-1,1})
            {
                b.Box(collar+side*(sign*1.72f)+Vector3.Up*1.45f,new(.19f,2.9f,depth),new("#324959"),yaw);
                b.Box(sill+side*(sign*1.74f)+Vector3.Up*1.48f,new(.26f,3.1f,.31f),Cap,yaw);
                for(float z=0;z<depth;z+=1.14f)b.Box(sill+dir*z+side*(sign*1.83f)+Vector3.Up*1.38f,new(.07f,2.86f,.076f),Steel,yaw);
            }
            b.Box(sill+Vector3.Up*2.91f,new(3.9f,.42f,.63f),Teal,yaw);
            lights.Box(sill+Vector3.Up*2.66f,new(3.48f,.07f,.26f),Colors.White,yaw);
            b.Box(p-Vector3.Up*.22f,new(3.18f,.44f,len+.15f),Stone,yaw);
            b.Box(p+Vector3.Up*2.97f,new(3.48f,.19f,len+.18f),Teal,yaw);
            lights.Box(p+Vector3.Up*2.85f,new(.19f,.06f,len),Colors.White,yaw);
            foreach(int sign in new[]{-1,1})
            {
                var edge=p+side*sign*1.49f;
                b.Box(edge+Vector3.Up*.52f,new(.1f,1.03f,len),Steel,yaw);
                b.Box(edge+Vector3.Up*1.09f,new(.14f,.072f,len),Cap,yaw);
                int posts=Mathf.CeilToInt(len/2);
                for(int j=0;j<=posts;j++)b.Box(edge+dir*len*((float)j/posts-.5f)+Vector3.Up*1.44f,new(.088f,2.88f,.088f),Cap,yaw);
                b.Box(sill-dir*.22f+side*(sign*.65f)+Vector3.Up*1.23f,new(1.25f,2.46f,.12f),new("#344f60"),yaw);
                b.Box(sill-dir*.32f+side*(sign*.11f)+Vector3.Up*1.22f,new(.046f,.62f,.052f),Cap,yaw);
            }
            b.Box(sill-dir*.22f+Vector3.Up*2.68f,new(3.14f,.45f,.4f),Steel,yaw);
        }
        var stairs=Rows("footbridge-stairs").ToArray();
        foreach(var f in Rows("covered-walks"))
        {
            Vector3 a=new(f[0],4.96f,f[1]),z=new(f[2],4.96f,f[3]);
            var p=(a+z)*.5f;var dir=(z-a).Normalized();var side=Vector3.Up.Cross(dir);
            float yaw=Mathf.Atan2(dir.X,dir.Z),len=a.DistanceTo(z);
            var b=At(p,true);
            b.Box(p+Vector3.Up*3.22f,new(2.78f,.14f,len),Cap,yaw);
            b.Box(p-Vector3.Up*.074f,new(2.86f,.18f,len),Stone,yaw);
            foreach(int sign in new[]{-1,1})
            {
                var edge=p+side*(sign*1.29f);
                b.Box(edge+Vector3.Up*3.14f,new(.17f,.26f,len),Teal,yaw);
                lights.Box(edge+Vector3.Up*2.99f,new(.065f,.04f,len),Colors.White,yaw);
            }
            int bays=Mathf.CeilToInt(len/5.2f);
            for(int j=0;j<=bays;j++)
            {
                var q=a.Lerp(z,(float)j/bays);
                b.Box(q+Vector3.Up*3.08f,new(2.68f,.14f,.12f),Steel,yaw);
                b.Cylinder(q+side*1.16f-Vector3.Up*.24f,.105f,.082f,3.4f,12,Teal);
                b.Cylinder(q+side*1.16f,.19f,.16f,.43f,12,Stone);
                if(j%3==0)b.Cylinder(q+side*1.33f,.048f,.048f,3.2f,10,Steel);
            }
        }
        int spans=0;
        foreach(var f in Rows("footbridges"))
        {
            Vector3 a=new(f[0],f[4],f[1]),z=new(f[2],f[4],f[3]);
            Vector3 p=(a+z)*.5f,dir=(z-a).Normalized(),side=Vector3.Up.Cross(dir);
            float yaw=Mathf.Atan2(dir.X,dir.Z),length=a.DistanceTo(z),width=f[5];
            var b=At(p,true);
            spans++;
            foreach(var (end,sign) in new[]{(a,-1),(z,1)})
            {
                if(links.Any(t=>new Vector2(t[0]-end.X,t[1]-end.Z).Length()<.1f))continue;
                if(stairs.Any(t=>new Vector2(t[2]-end.X,t[3]-end.Z).Length()<.1f))continue;
                // Compact glazed lift core at a supported landing, within the span footprint.
                var landing=end-dir*sign*1.12f;
                float h=end.Y-4.76f+3.22f;
                var centre=new Vector3(landing.X,4.76f+h*.5f,landing.Z);
                b.Box(centre,new(2.37f,h,2.08f),new("#41606a"),yaw);
                foreach(int x in new[]{-1,1})foreach(int y in new[]{-1,1})
                    b.Box(centre+side*(1.19f*x)+dir*(1.04f*y),new(.115f,h,.115f),Steel,yaw);
                for(float level=1.15f;level<h;level+=1.35f)b.Box(centre+Vector3.Up*(level-h*.5f),new(2.43f,.075f,2.13f),Cap,yaw);
                b.Box(centre+Vector3.Up*h*.5f,new(2.63f,.21f,2.37f),Teal,yaw);
                foreach(int x in new[]{-1,1})b.Box(centre+Vector3.Up*(1.34f-h*.5f)+dir*(sign*1.1f)+side*x*.39f,new(.755f,2.3f,.08f),Cap,yaw);
            }
            int ribs=Mathf.CeilToInt(length/3.2f);
            for(int j=0;j<ribs;j++)
            {
                var q=a.Lerp(z,(j+.5f)/ribs);
                b.Box(q-Vector3.Up*.59f,new(width-.24f,.1f,.18f),Steel,yaw);
                if(f[6]>0)b.Box(q+Vector3.Up*3.01f,new(width,.14f,.12f),Steel,yaw);
            }
            b.Box(p-Vector3.Up*.275f,new(width,.55f,length),Stone,yaw);
            bool roof=f[6]>0;
            if(roof)b.Box(p+Vector3.Up*3.14f,new(width+.32f,.16f,length),Cap,yaw);
            foreach(int sign in new[]{-1,1})
            {
                var edge=p+side*(sign*(width*.5f-.11f));
                b.Box(edge-Vector3.Up*.16f,new(.25f,.34f,length),Teal,yaw);
                foreach(float h in new[]{.18f,.52f,.86f,1.21f})b.Box(edge+Vector3.Up*h,new(.08f,.068f,length),Steel,yaw);
                int count=Mathf.CeilToInt(length/2.1f);
                for(int j=0;j<=count;j++)
                {
                    float h=roof && j%2==0?3.1f:1.23f;
                    b.Box(edge+dir*(length*((float)j/count-.5f))+Vector3.Up*h*.5f,new(.095f,h,.095f),Steel,yaw);
                }
                if(roof)
                {
                    b.Box(edge+Vector3.Up*3,new(.2f,.24f,length),Teal,yaw);
                    lights.Box(edge+Vector3.Up*2.86f,new(.09f,.04f,length),Colors.White,yaw);
                }
            }
        }
        foreach(var f in Rows("footbridge-piers"))
        {
            Vector3 p=new(f[0],4.76f,f[1]);var b=At(p,true);
            b.Cylinder(p,.54f,.48f,f[2]-p.Y,16,Stone);
            b.Cylinder(p,.75f,.65f,.68f,16,Steel);
            b.Cylinder(new(p.X,f[2]-.52f,p.Z),.51f,1.32f,.52f,16,Stone);
        }
        foreach(var f in stairs)
        {
            Vector3 a=new(f[0],f[4],f[1]),z=new(f[2],f[5],f[3]);
            Vector3 run=new(z.X-a.X,0,z.Z-a.Z),right=Vector3.Up.Cross(run.Normalized());
            float yaw=Mathf.Atan2(run.X,run.Z);
            int n=Mathf.CeilToInt((z.Y-a.Y)/.175f);
            var b=At((a+z)*.5f,true);
            for(int j=0;j<n;j++)
            {
                var p=a.Lerp(z,(j+.5f)/n);
                b.Box(p-Vector3.Up*.13f,new(f[6],.43f,run.Length()/n+.002f),Stone,yaw);
                if(j%5==0)foreach(int sign in new[]{-1,1})b.Box(p+right*(sign*f[6]*.48f)+Vector3.Up*.51f,new(.06f,1.08f,.06f),Steel,yaw);
            }
            foreach(int sign in new[]{-1,1})foreach(float y in new[]{-.24f,.63f,1.03f})
            {
                var q=right*(sign*f[6]*.48f)+Vector3.Up*y;
                var v=Vector3.Up*(y<0?.42f:.075f);
                b.Quad(a+q,z+q,z+q+v,a+q+v,Steel);
            }
        }
        foreach(var f in Rows("local-seats"))
        {
            Vector3 p=new(f[0],4.97f,f[1]);float yaw=f[2];var b=At(p);
            var axis=new Basis(Vector3.Up,yaw);
            void Box(float x,float y,float z,float w,float h,float d,Color tint)=>b.Box(p+axis*new Vector3(x,y,z),new(w,h,d),tint,yaw);
            Box(0,.18f,0,.64f,.36f,3.36f,Steel);
            for(int j=-2;j<=2;j++)Box(j*.15f,.41f,0,.14f,.11f,3.52f,f[3]==0?Stone:new("#905f40"));
            foreach(int sign in new[]{-1,1})
            {
                Box(0,.27f,sign*1.72f,.82f,.55f,.16f,Stone);
                Box(0,.59f,sign*1.72f,.58f,.07f,.08f,Teal);
            }
            if(f[3]==1)
            {
                foreach(int sign in new[]{-1,1})Box(-.69f,1.4f,sign*1.5f,.12f,2.8f,.12f,Teal);
                for(int j=-6;j<=6;j++)Box(0,2.83f,j*.3f,1.96f,.12f,.22f,Cap);
            }
        }
        foreach(var f in Rows("local-pits"))
        {
            Vector3 p=new(f[0],4.98f,f[1]);
            if(!trees.Exists(t=>t.BasePosition.DistanceSquaredTo(p)<.1f))continue;
            var b=At(p);
            b.Box(p,new(1.6f,.035f,1.6f),new("#503628"),f[2]);
            for(int j=0;j<4;j++)
            {
                float yaw=f[2]+j*Mathf.Pi*.5f;
                b.Box(p+new Basis(Vector3.Up,yaw).X*.8f,new(.14f,.14f,1.74f),Stone,yaw);
            }
        }
        foreach(var f in Rows("tactile"))
        {
            Vector3 p=new(f[0],4.99f,f[1]);var b=At(p);
            b.Box(p,new(.65f,.04f,3.2f),new("#e2bf45"),f[2]);
            var axis=new Basis(Vector3.Up,f[2]);
            for(int j=-2;j<=2;j++)for(int k=-13;k<=13;k++)
                b.Cylinder(p+axis*new Vector3(j*.115f,.02f,k*.115f),.026f,.022f,.009f,6,new("#ffda61"));
        }
        int beds=0;
        foreach(var f in Rows("medians"))
        {
            var p=new Vector3(f[0],4.96f,f[1]);var b=At(p);var axis=new Basis(Vector3.Up,f[2]);
            bool planted=f[4]>4.3f && f[3] is >7800 and <9000 or >13900 and <15600 or >3600 and <4250;
            float width=planted?1.34f:.82f;
            b.Box(p-Vector3.Up*.025f,new(width,.46f,5.91f),Stone,f[2]);
            b.Box(p+Vector3.Up*.213f,new(width-.17f,.044f,5.72f),planted?new("#534337"):Steel,f[2]);
            for(int i=-2;i<=2;i++)
            {
                var q=p+axis.Z*(1.13f*i);
                if(!planted){b.Box(q+Vector3.Up*.245f,new(width-.2f,.06f,1.105f),Cap,f[2]);continue;}
                var id=(i+beds)%2==0?"shrub_02":"shrub_04";
                var plant=RuntimeAssets.InstantiateFittedFull($"res://assets/nature/plants/{id}/{id}_2k.gltf",new(1.21f,.91f,1.15f),false,95,false);
                if(plant!=null){plant.Position+=q+Vector3.Up*.21f;plant.RotateY(i*1.52f);world.AddChild(plant);}
            }
            if(planted)beds++;
        }
        GD.Print($"[HKLinks] connections={links.Length} plantedBeds={beds}");
        // West Kowloon parallel slip roads. Delineate the reservation, keep junctions clear.
        foreach(int sign in new[]{-1,1})
        for(int station=14950;station<16150;station+=6)
        {
            var q=world.Route.SamplePosition(station);
            var direction=world.Route.SampleTangent(station).Normalized();
            var right=Vector3.Up.Cross(direction).Normalized();
            float yaw=Mathf.Atan2(direction.X,direction.Z);
            var basePoint=q+right*sign*(world.Route.HalfWidthAt(station)+1.44f);
            var b=At(basePoint);
            b.Box(basePoint+Vector3.Up*.32f,new(.49f,.96f,6.05f),Stone,yaw);
            b.Box(basePoint+Vector3.Up*.92f,new(.32f,.38f,6.05f),Steel,yaw);
            for(int k=-1;k<=1;k++)
            {
                var post=basePoint+direction*k*2;
                b.Box(post+Vector3.Up*1.26f,new(.14f,.43f,.12f),Steel,yaw);
                b.Box(post+Vector3.Up*1.49f,new(.15f,.105f,2.01f),Cap,yaw);
            }
            if(station%30==10)
            {
                b.Cylinder(basePoint,.138f,.073f,10.25f,16,Steel);
                b.Box(basePoint+Vector3.Up*10.22f,new(4.8f,.13f,.13f),Steel,yaw);
                foreach(int arm in new[]{-1,1})lights.Box(basePoint+right*arm*2.13f+Vector3.Up*10.12f,new(.95f,.12f,.36f),Colors.White,yaw);
            }
        }
        if(RuntimeAssets.Exists(HongKongCircuit.Root+"routes/pavement-infill.csv"))
        {
            int pits=0, seats=0, bins=0;
            foreach(var f in Rows("pavement-infill"))
            {
                Vector3 p=new(f[0],4.965f,f[1]);
                float yaw=Mathf.Atan2(f[2],f[3]);
                var basis=new Basis(Vector3.Up,yaw);
                var b=At(p);
                void Part(float x,float y,float z,float w,float h,float d,Color color)=>
                    b.Box(p+basis*new Vector3(x,y,z),new(w,h,d),color,yaw);
                if(f[4]>.5f)
                {
                    if(!trees.Exists(t=>t.BasePosition.DistanceSquaredTo(p)<.12f))continue;
                    Part(0,.04f,0,1.66f,.12f,1.52f,new Color("#554c3f"));
                    foreach(int side in new[]{-1,1})
                    {
                        Part(.88f*side,.13f,0,.13f,.32f,1.77f,Stone);
                        Part(0,.13f,.82f*side,1.68f,.32f,.13f,Cap);
                        for(int k=0;k<4;k++)Part(.44f*side,.107f,k*.32f-.48f,.69f,.05f,.14f,Steel);
                    }
                    pits++;
                }
                else if((int)(f[5]/13)%3!=0)
                {
                    var wood=new Color("#976644");
                    for(int j=0;j<5;j++)Part(0,.46f,.11f*j-.22f,1.86f,.064f,.09f,wood);
                    for(int j=0;j<3;j++)Part(0,.62f+.122f*j,-.27f,1.86f,.098f,.064f,wood);
                    foreach(int side in new[]{-1,1})
                    {
                        Part(.7f*side,.195f,0,.09f,.5f,.45f,Steel);
                        Part(.7f*side,.66f,-.315f,.065f,.57f,.056f,Steel);
                    }
                    seats++;
                }
                else
                {
                    Color orange=new("#d87732");
                    b.Cylinder(p-Vector3.Up*.08f,.29f,.33f,.87f,12,orange);
                    b.Cylinder(p+Vector3.Up*.79f,.32f,.32f,.19f,12,new Color("#303736"));
                    b.Cylinder(p+Vector3.Up*.98f,.35f,.25f,.12f,12,orange);
                    Part(0,.89f,0,.11f,.2f,.65f,orange);
                    bins++;
                }
            }
            GD.Print($"[HKInfill] pits={pits} seats={seats} bins={bins}");
        }
        StreetNames(world,At);
        var mat=new ShaderMaterial{Shader=new Shader{Code="""
            shader_type spatial;
            render_mode cull_disabled;
            varying vec3 p;
            void vertex(){p=VERTEX;}
            void fragment(){
                float grain=fract(sin(dot(floor(p*55.),vec3(3.17,9.71,4.1)))*6271.);
                float fade=1.-smoothstep(8.,55.,length(VERTEX));
                float runoff=.5+.5*sin(dot(p.xz,vec2(3.1,5.))*2.);
                ALBEDO=pow(COLOR.rgb,vec3(2.2))*(.92+.12*grain*fade+.06*runoff)*mix(.58,1.,smoothstep(4.8,5.55,p.y));
                METALLIC=COLOR.b>COLOR.r?.3:.03;
                ROUGHNESS=COLOR.b>COLOR.r?.4:.79;
            }
            """}};
        foreach(var (key,b) in cells)b.Commit(world,$"HKPublic_{key.Item1}_{key.Item2}_{key.Item3}",mat,false).VisibilityRangeEnd=key.Item3?520:155;
        if(world.CurrentStyle.Night)
        {
            lights.Commit(world,"FootwayLights",MeshBatch.EmissiveMaterial(new("#fff0cb"),1.3f),false);
            Illuminate(world);
        }
        GD.Print($"[HKPublic] spans={spans} cells={cells.Count}");
    }

    private static void StreetNames(RaceWorld world,System.Func<Vector3,bool,MeshBatch> at)
    {
        (float,string)[] signs=[(47,"民耀街|Man Yiu Street"),(650,"干諾道中|Connaught Road Central"),(980,"德輔道中|Des Voeux Road Central"),
            (1660,"遮打道|Chater Road"),(1830,"遮打道|Chater Road"),(2230,"金鐘道|Queensway"),(2670,"金鐘道|Queensway"),
            (2950,"軒尼詩道|Hennessy Road"),(3250,"軒尼詩道|Hennessy Road"),(4070,"會議道|Convention Avenue"),
            (4360,"杜老誌道|Tonnochy Road"),(7700,"康莊道|Hong Chong Road"),(8200,"漆咸道南|Chatham Road South"),
            (9140,"麼地道|Mody Road"),(9810,"梳士巴利道|Salisbury Road"),(10850,"梳士巴利道|Salisbury Road"),
            (11720,"廣東道|Canton Road"),(12170,"廣東道|Canton Road"),(12400,"渡船街|Ferry Street"),(13990,"櫻桃街|Cherry Street")];
        foreach(var (s,name) in signs)
        {
            var normal=-world.Route.SampleTangent(s);normal.Y=0;normal=normal.Normalized();
            float yaw=Mathf.Atan2(normal.X,normal.Z);
            var p=world.Route.SamplePosition(s)+Vector3.Up*2.64f+normal.Cross(Vector3.Up)*(world.Route.HalfWidthAt(s)+2.05f);
            var b=at(p,false);
            b.Cylinder(p-Vector3.Up*2.93f,.063f,.046f,2.93f,12,Steel);
            b.Box(p,new(2.22f,.68f,.08f),new("#202931"),yaw);
            b.Box(p+normal*.045f,new(2.16f,.62f,.02f),new("#faf9ed"),yaw);
            world.AddChild(new Label3D{Font=AppFonts.SansBold,Text=name.Replace('|','\n'),FontSize=64,PixelSize=.00265f,
                OutlineSize=0,Modulate=new("#131719"),Position=p+normal*.065f,Rotation=new(0,yaw,0),DoubleSided=false,
                VisibilityRangeEnd=95,CastShadow=GeometryInstance3D.ShadowCastingSetting.Off});
        }
    }

    private static void Illuminate(RaceWorld world)
    {
        var shader=new ShaderMaterial{Shader=new Shader{Code="""
            shader_type spatial;
            render_mode unshaded,cull_disabled;
            void fragment(){ ALBEDO=pow(COLOR.rgb,vec3(2.2))*UV.x; }
            """}};
        int count=0;
        foreach(var group in HongKongWorkshop.Rows("routes/landmark-lights.csv").GroupBy(row=>row[0]))
        {
            var b=new MeshBatch();
            foreach(var f in group)
            {
                Vector3 V(int i)=>new(f[i].ToFloat(),f[i+1].ToFloat(),f[i+2].ToFloat());
                var n=V(7).Normalized(); var off=n*f[11].ToFloat();
                var a=V(1)+off;var z=V(4)+off;
                var w=n.Cross(z-a).Normalized()*f[10].ToFloat()*.5f;
                Vector2 uv=new(f[13].ToFloat()*.78f,0);
                b.QuadUV(a-w,a+w,z+w,z-w,uv,uv,uv,uv,new Color(f[12]));count++;
            }
            b.Commit(world,"FacadeLights_"+group.Key,shader,false).VisibilityRangeEnd=1800;
        }
        world.AddChild(new DirectionalLight3D{LightColor=new("#c4d6f5"),LightEnergy=.26f,RotationDegrees=new(-32,142,0),ShadowEnabled=false});
        world.AddChild(new DirectionalLight3D{LightColor=new("#ffdfbd"),LightEnergy=.13f,RotationDegrees=new(-12,-38,0),ShadowEnabled=false});
        GD.Print($"[HKLights] edges={count}");
    }
}
