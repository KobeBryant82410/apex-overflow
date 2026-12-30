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
            if(reserved.Count%3==1) Crossing(s,w); else Junction(s,w);
            reserved.Add(s);
        }
        for(int s=76;s<road.Length-20;s+=56)
        {
            if(reserved.Exists(j=>s>j-22 && s<j+21))continue;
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
        var material=MeshBatch.VertexColorMaterial(.74f);
        material.EmissionEnabled=true;material.Emission=new Color(.055f,.043f,.019f);
        foreach(var (i,batch) in chunks) batch.Commit(world,$"HarbourPaint_{i}",material,false).VisibilityRangeEnd=200;
        GD.Print($"[HarbourPaint] arrows={arrows} slowPairs={legends} yellowBoxes={boxes} crossings={crossings}");
    }
}
