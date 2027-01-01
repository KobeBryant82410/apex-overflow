using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

// Street paint follows the actual deck, including both underwater ramps.
internal static class HarbourRoadPaint
{
    internal static void Build(RaceWorld world)
    {
        var road=world.Route;
        Color white=new("#f7f4df"), yellow=new("#ffca25");
        var chunks=new Dictionary<int,MeshBatch>();
        int arrows=0, legends=0, boxes=0, crossings=0;
        MeshBatch Batch(float s)
        {
            int cell=(int)(s/160);
            if(!chunks.TryGetValue(cell,out var b)) chunks[cell]=b=new MeshBatch();
            return b;
        }
        Vector3 Point(float s,float x)
        {
            var v=(road.SamplePosition(s+1)-road.SamplePosition(s-1)).Normalized();
            return road.SamplePosition(s)+Vector3.Up.Cross(v).Normalized()*x+Vector3.Up*.081f;
        }
        void Stroke(float s,float x,float end,float y,float width,Color color)
        {
            int steps=Math.Max(1,(int)Mathf.Ceil(Mathf.Abs(end-s)/1.6f));
            var a=Point(s,x);
            for(int i=1;i<=steps;i++)
            {
                float t=(float)i/steps;
                var b=Point(Mathf.Lerp(s,end,t),Mathf.Lerp(x,y,t));
                var side=Vector3.Up.Cross(b-a).Normalized()*width*.5f;
                Batch(s).Quad(a-side,a+side,b+side,b-side,color,Vector3.Up);
                a=b;
            }
        }
        void Arrow(float s,float x)
        {
            Stroke(s-5.6f,x,s-1.42f,x,.21f,white);
            Batch(s).Tri(Point(s,x),Point(s-1.65f,x-.66f),Point(s-1.65f,x+.66f),white,Vector3.Up);
            arrows++;
        }
        void Words(float s,float x,string text,float size)
        {
            Vector3 z=(Point(s+1,x)-Point(s-1,x)).Normalized();
            var right=z.Cross(Vector3.Up).Normalized();
            world.AddChild(new Label3D {Text=text,Font=AppFonts.SansBold,FontSize=88,PixelSize=size/88,
                OutlineSize=0,DoubleSided=false,Modulate=white,VisibilityRangeEnd=105,Position=Point(s,x),
                Basis=new Basis(right,z*1.95f,right.Cross(z)),CastShadow=GeometryInstance3D.ShadowCastingSetting.Off});
        }
        void Junction(float s,float w)
        {
            boxes++;
            for(int sign=-1;sign<=1;sign+=2)
            {
                Stroke(s,sign*w,s+10,sign*w,.17f,yellow);
                float end=sign<0?s:s+10;
                Stroke(end,-w,end,w,.17f,yellow);
                for(float k=-2*w;k<10;k+=2.65f)
                {
                    float lo=Mathf.Max(0,-k),hi=Mathf.Min(2*w,10-k);
                    if(hi-lo>.1f) Stroke(s+k+lo,sign*(lo-w),s+k+hi,sign*(hi-w),.14f,yellow);
                }
            }
        }
        void Crossing(float s,float w)
        {
            crossings++;
            Stroke(s-1.8f,-w,s-1.8f,w,.32f,white);
            for(float x=-w+.4f;x<w-.2f;x+=.97f) Stroke(s,x,s+3.6f,x,.47f,white);
            for(int sign=-1;sign<=1;sign+=2)
                for(int j=0;j<5;j++)
                {
                    float t=s-3-j*3.6f;
                    Stroke(t,sign*w,t-1.8f,sign*(w-.55f),.13f,white);
                    Stroke(t-1.8f,sign*(w-.55f),t-3.6f,sign*w,.13f,white);
                }
        }
        // Reserve real road junctions for box grids and zebra approaches.
        var reserved=new List<float>();
        using var file=FileAccess.Open(RuntimeAssets.Resolve(HongKongCircuit.Root+"routes/junctions.csv"),FileAccess.ModeFlags.Read);
        while(file.GetPosition()<file.GetLength())
        {
            if(!int.TryParse(file.GetLine(),out int s)) continue;
            float w=Mathf.Min(road.HalfWidthAt(s),road.HalfWidthAt(s+10))-.56f;
            bool busy=s is >575 and <3239 or >7508 and <12170 or >12968 and <13861;
            if(busy)
            {
                Junction(s,w);
                // Signal-controlled crossings have yellow bars, a stop line and a clear box.
                Stroke(s-6.6f,-w,s-6.6f,w,.29f,white);
                for(float x=-w+.32f;x<w-.15f;x+=.59f)Stroke(s-5.4f,x,s-1.1f,x,.21f,yellow);
                crossings++;
                foreach(int side in new[]{-1,1})
                {
                    var p=Point(s-5,side*(road.HalfWidthAt(s-5)+1.45f));
                    var normal=-road.SampleTangent(s); float yaw=Mathf.Atan2(normal.X,normal.Z);
                    var b=Batch(s); var metal=new Color("#515954");
                    b.Cylinder(p-Vector3.Up*.35f,.088f,.058f,3.65f,14,metal);
                    b.Box(p+Vector3.Up*2.86f,new(.46f,1.12f,.21f),new("#1e2b2c"),yaw);
                    for(int j=-1;j<=1;j++)
                    {
                        var q=p+Vector3.Up*(2.86f+j*.34f)+normal*.12f;
                        b.Box(q+Vector3.Up*.146f+normal*.06f,new(.3f,.038f,.22f),metal,yaw);
                        b.Box(q,new(.20f,.20f,.045f),j<0?new("#4cf6a0"):new("#313435"),yaw);
                    }
                    b.Box(p+Vector3.Up*1.07f+normal*.09f,new(.19f,.29f,.14f),yellow,yaw);
                }
            }
            else if(reserved.Count%3==1) Crossing(s,w); else Junction(s,w);
            reserved.Add(s);
        }
        for(int s=76;s<road.Length-20;s+=56)
        {
            if(reserved.Exists(j=>s>j-22 && s<j+21) || s is 20924 or 1193 or 2418 or 4747 or 7600 or 11145 or 15763)continue;
            bool tunnel=world.IsInsideTunnel(s);
            int lanes=HongKongCircuit.Lanes(s);
            float w=road.HalfWidthAt(s);
            bool slow=!tunnel && s/56%3==1 && road.SampleTangent(s-5).Dot(road.SampleTangent(s+6))>.994f;
            for(int i=0;i<lanes;i++)
            {
                float x=w*((2f*i+1)/lanes-1);
                if(!slow) Arrow(s,x);
                else
                {
                    float size=Mathf.Min(1.12f,w/lanes*.71f);
                    Words(s-3,x,"慢駛",size);Words(s+.45f,x,"SLOW",size*.8f);legends++;
                }
            }
        }
        // Flush tram rails on the two island tram corridors. No collision geometry.
        foreach(var (start,end) in new[]{(613,1207),(1862,3164)})
            for(int s=start;s<end;s+=5)foreach(float axis in new[]{-1.5f,1.5f})foreach(float offset in new[]{-.5335f,.5335f})
            {
                var b=Batch(s);float x=axis+offset;
                Vector3 Rail(int st,float dx)=>Point(st,x+dx)-Vector3.Up*.035f;
                b.Quad(Rail(s,-.073f),Rail(s,.073f),Rail(s+5,.073f),Rail(s+5,-.073f),new("#333738"),Vector3.Up);
                b.Quad(Rail(s,-.035f)+Vector3.Up*.005f,Rail(s,.024f)+Vector3.Up*.005f,Rail(s+5,.024f)+Vector3.Up*.005f,Rail(s+5,-.035f)+Vector3.Up*.005f,new("#aeb2af"),Vector3.Up);
            }
        foreach(var (s,zh,en) in new[]{(20905,"中環","CENTRAL"),(1197,"金鐘","ADMIRALTY"),(2440,"灣仔","WAN CHAI"),(4771,"紅隧","CHT"),(7588,"尖沙咀","TSIM SHA TSUI"),(11179,"西九龍","W KOWLOON"),(15754,"西隧","WHC")})
        {
            float x=road.HalfWidthAt(s)*.46f;
            Words(s-2.4f,x,zh,.92f); Words(s+.5f,x,en,.43f);
        }
        var material=MeshBatch.VertexColorMaterial(.74f);
        material.EmissionEnabled=true;material.Emission=new Color(.055f,.043f,.019f);
        foreach(var (i,batch) in chunks) batch.Commit(world,$"HarbourPaint_{i}",material,false).VisibilityRangeEnd=200;
        GD.Print($"[HarbourPaint] arrows={arrows} slowPairs={legends} yellowBoxes={boxes} crossings={crossings}");
    }
}
