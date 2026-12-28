using Godot;
using System;

namespace ApexOverflowNative;

internal static class HarbourVerge
{
    private static void ConfigureVergeGeometry(Node root,bool castShadow)
    {
        if(root is GeometryInstance3D geo)
        {
            geo.VisibilityRangeEnd=155;
            geo.CastShadow=castShadow?GeometryInstance3D.ShadowCastingSetting.On:GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach(Node child in root.GetChildren())ConfigureVergeGeometry(child,castShadow);
    }

    internal static void Build(RaceWorld world)
    {
        var route=world.Route;
        var paint=new MeshBatch(); Color yellow=new("#ffc731"),white=new("#edece3");
        Vector3 Point(float s,float x)=>route.SamplePosition(s)+Vector3.Up*.076f+Vector3.Up.Cross(route.SampleTangent(s))*x;
        void Stroke(float s,float x,float end,float y,float width,Color color)
        {
            var a=Point(s,x); var b=Point(end,y); var h=Vector3.Up.Cross(b-a).Normalized()*width*.5f;
            paint.Quad(a-h,a+h,b+h,b-h,color,Vector3.Up);
        }
        foreach(float s in new[]{1680f,2060f,7160f,7650f,8170f,8940f})
        {
            foreach(int sign in new[]{-1,1})
            {
                Stroke(s,sign*4.64f,s+12,sign*4.64f,.18f,yellow);
                Stroke(s+(sign+1)*6,-4.7f,s+(sign+1)*6,4.7f,.18f,yellow);
                for(float k=-8;k<12;k+=2.4f)
                {
                    float a=Mathf.Max(0,-k),b=Mathf.Min(9.2f,12-k);
                    Stroke(s+k+a,sign*(a-4.6f),s+k+b,sign*(b-4.6f),.135f,yellow);
                }
                float x=sign*2.46f;
                Stroke(s-33,x,s-27,x,.19f,white);
                Stroke(s-28.6f,x-.74f,s-27,x,.20f,white);
                Stroke(s-28.6f,x+.74f,s-27,x,.20f,white);
            }
        }
        // Paired bilingual approach legends, lit studs and offset hatching at merges.
        foreach(float station in new[]{380f,1280f,1910f,2490f,3490f,4110f,5130f,5970f,6690f,7220f,8160f,8570f,9420f})
        {

            foreach(float lane in new[]{-2.42f,2.42f})
            {
                void Legend(float s,string words,float scale)
                {
                    var label=new Label3D{Text=words,Font=AppFonts.SansBold,FontSize=80,PixelSize=scale/80,
                        OutlineSize=0,DoubleSided=false,Modulate=white,VisibilityRangeEnd=135,
                        Position=Point(s,lane),CastShadow=GeometryInstance3D.ShadowCastingSetting.Off};
                    Vector3 axis=(Point(s+1,lane)-Point(s-1,lane)).Normalized();
                    var x=axis.Cross(Vector3.Up).Normalized();
                    label.Basis=new Basis(x,axis*1.85f,x.Cross(axis));
                    world.AddChild(label);
                }
                Legend(station,"慢駛",1.23f); Legend(station+3.35f,"SLOW",.98f);
            }
        }
        foreach(float s in new[]{1540f,2250f,7020f,7430f,7930f,8410f})
        {
            Stroke(s-2,-4.76f,s-2,4.76f,.32f,white);
            for(float x=-4.5f;x<4.6f;x+=.91f) Stroke(s,x,s+3.5f,x,.46f,white);
            foreach(int sign in new[]{-1,1})for(int j=0;j<6;j++)
            {
                float t=s-4-j*3.6f;
                Stroke(t,sign*4.52f,t-1.8f,sign*3.87f,.11f,white);
                Stroke(t-1.8f,sign*3.87f,t-3.6f,sign*4.52f,.11f,white);
            }
        }
        foreach(float s in new[]{120f,1030f,2860f,4820f,5660f,9690f})
        {
            for(int i=0;i<16;i++)
            {
                float t=s+i*2.4f, w=.3f+Mathf.Sin(i*Mathf.Pi/16)*1.32f;
                Stroke(t,4.66f,t+1.36f,4.66f-w,.22f,white);
                Stroke(t+1.36f,4.66f-w,t+3.76f,4.36f-Mathf.Sin((i+1)*Mathf.Pi/16)*1.32f,.12f,white);
            }
        }
        for(int i=0;i<route.Samples.Length;i+=6)
        {
            var a=route.Samples[i];float yaw=Mathf.Atan2(a.Tan.X,a.Tan.Z);
            foreach(int side in new[]{-1,1})
            {
                var stud=Point(a.S,side*4.6f);
                paint.Box(stud,new(.108f,.035f,.135f),new("#333840"),yaw);
                paint.Box(stud+Vector3.Up*.016f-a.Tan*.045f,new(.092f,.023f,.035f),yellow,yaw);
            }
        }
        paint.Commit(world,"YellowBoxJunctions",MeshBatch.VertexColorMaterial(.85f),false);
        const string plants="res://assets/nature/plants/";
        const string planter="res://assets/models/city_furniture/planter_box_02/planter_box_02_1k.gltf";
        int groups=0, minimum=int.MaxValue;
        foreach(int start in new[]{1230,1470,1610,1750,1950,2160,2310,2470,7080,7280,7460,7670,7870,8060,8290,8550,9120,9370})
        for(int j=0;j<5;j++)
        {
            float s=start+j*16; bool box=j%2==0;
            var node=new Node3D {Name=(box?"KowloonPlanter":"KowloonShrubs")+$"_{Mathf.RoundToInt(s)}",Position=Point(s,(start%30==0?1:-1)*8.9f)};
            node.Position=new(node.Position.X,4.88f,node.Position.Z);
            var tangent=route.SampleTangent(s);node.Rotation=new(0,Mathf.Atan2(tangent.X,tangent.Z),0);
            if(box && RuntimeAssets.InstantiateFittedFull(planter,new(1.4f,.75f,2.4f),true,63,false) is Node3D tub)
            {
                ConfigureVergeGeometry(tub,true);
                node.AddChild(tub);
            }
            for(int i=0;i<8;i++)
            {
                string id=(i+j)%2==0?"shrub_02":"shrub_04";
                var plant=RuntimeAssets.InstantiateFittedFull(plants+id+"/"+id+"_2k.gltf",new(1.1f,.7f,1.1f),false,63,false);
                if(plant==null)continue;
                plant.Position=new((i%2-.5f)*.39f,box?.52f:0,(i/2-1.5f)*(box?.32f:.66f));
                plant.Rotation=new(0,i*2.4f,0);node.AddChild(plant);
                ConfigureVergeGeometry(plant,false);
            }
            int faces=RuntimeAssets.CountTriangles(node);minimum=Math.Min(minimum,faces);
            if(faces<200000)GD.PushWarning($"Underdetailed planting {faces}");
            world.AddChild(node);groups++;
        }
        GD.Print($"[HarbourVerge] groups={groups} minimum={minimum}");
    }
}
