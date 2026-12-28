using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

// Each local panel spans z=0..2. Transform columns map it onto the exact sloped edge chord.
internal static class HongKongRailings
{
    private enum Kind { Street, Promenade, Viaduct }
    private static ArrayMesh Panel(Kind kind,Material steel)
    {
        bool street=kind==Kind.Street, bridge=kind==Kind.Viaduct;
        var b=new MeshBatch();
        Color metal=street?new("#aab3af"):bridge?new("#8b9ca5"):new("#20545a");
        Color cap=bridge?new("#ced4d5"):street?new("#c6cacc"):new("#c9b88c");
        Color dark=metal.Darkened(.43f);
        float bottom=bridge?.34f:.06f, top=street?1.05f:1.12f;
        void Tube(float y,float start,float end,float r,Color c,int sides=14)
        {
            Vector3 P(float z,int i)=>new(r*Mathf.Cos(i*Mathf.Tau/sides),y+r*Mathf.Sin(i*Mathf.Tau/sides),z);
            for(int i=0;i<sides;i++)
                b.Quad(P(start,i),P(end,i),P(end,i+1),P(start,i+1),c,(P(0,i)+P(0,i+1)-Vector3.Up*y*2).Normalized());
        }
        if(bridge)
        {
            b.Box(new(0,.132f,1),new(.285f,.32f,2.002f),new("#928f84"));
            b.Box(new(0,.308f,1),new(.246f,.044f,1.996f),new("#c7c1ab"));
        }
        else b.Box(new(0,.017f,1),new(.235f,.087f,1.995f),new("#857e70"));
        b.Box(new(0,bottom+.019f,0),new(.221f,.038f,.246f),dark);
        b.Cylinder(new(0,bottom+.032f,0),.091f,.071f,.084f,16,metal);
        b.Cylinder(new(0,bottom+.09f,0),.056f,.048f,top-bottom-.055f,16,metal);
        b.Cylinder(new(0,top+.026f,0),.061f,.038f,.042f,16,cap);
        foreach(int x in new[]{-1,1})foreach(int z in new[]{-1,1})
        {
            Vector3 p=new(.077f*x,bottom+.039f,.085f*z);
            b.Cylinder(p,.023f,.023f,.006f,8,cap);
            b.Cylinder(p+Vector3.Up*.006f,.017f,.017f,.022f,6,dark);
        }
        float lower=bridge?.55f:.214f;
        foreach(float h in new[]{lower,top})
        {
            float r=h==top?.041f:.029f;
            Tube(h,-.006f,2.006f,r,h==top?cap:metal,16);
            Tube(h,-.088f,.088f,r+.011f,metal,10);
            foreach(int sign in new[]{-1,1})Tube(h,.073f*sign-.009f,.073f*sign+.009f,r+.014f,dark,8);
            b.Cylinder(new(0,h-.059f,0),.066f,.066f,.118f,16,metal);
        }
        if(street)
        {
            Tube(.89f,0,2,.021f,metal);
            for(int j=1;j<15;j++)b.Cylinder(new(0,lower,j/7f),.012f,.012f,.89f-lower,8,metal);
        }
        else if(bridge)
        {
            Tube(.82f,0,2,.045f,metal);
            b.Box(new(0,.816f,0),new(.143f,.18f,.14f),dark);
            b.Box(new(0,.816f,-.075f),new(.085f,.092f,.016f),new("#ffbc45"));
        }
        else
        {
            for(int j=1;j<5;j++)Tube(lower+j*.17f,0,2,.012f,metal,8);
            b.Cylinder(new(0,.92f,1),.024f,.024f,.18f,10,cap);
            b.Cylinder(new(0,lower,1),.019f,.019f,.72f,10,metal);
        }
        var mesh=b.BuildMesh("Kowloon"+kind);mesh.SurfaceSetMaterial(0,steel);return mesh;
    }

    internal static void Build(RaceWorld world)
    {
        var route=world.Route;var samples=route.Samples;
        var mat=MeshBatch.VertexColorMaterial(.41f,.42f);
        var panels=new[]{Panel(Kind.Street,mat),Panel(Kind.Promenade,mat),Panel(Kind.Viaduct,mat)};
        var totals=new int[3];float maxGap=0;
        int chunk=0;
        for(int first=0;first<samples.Length;first+=48,chunk++)
        {
            var groups=new List<Transform3D>[] {new(),new(),new()};
            Vector3 origin=samples[first].Pos;
            for(int i=first;i<Mathf.Min(first+48,samples.Length);i++)
            {
                var a=samples[i];var c=samples[(i+1)%samples.Length];
                int kind=a.Pos.Y>5.1f || a.S is >8750 and <9030 ? 2 : a.S is <1540 or >2770 and <5750 or >8630 ? 1 : 0;
                foreach(int side in new[]{-1,1})
                {
                    Vector3 Edge(RouteSample p)=>p.Pos+Vector3.Up*.035f+p.Right*side*(route.HalfWidth+HongKongCircuit.Shoulder);
                    var start=Edge(a);var end=Edge(c);var z=(end-start)*.5f;
                    var basis=new Basis(Vector3.Up.Cross(z).Normalized(),Vector3.Up,z);
                    groups[kind].Add(new(basis,start-origin));totals[kind]++;
                    maxGap=Mathf.Max(maxGap,(start+basis.Z*2-end).Length());
                }
            }
            for(int k=0;k<3;k++)
            {
                if(groups[k].Count==0)continue;
                var mm=new MultiMesh { TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,Mesh=panels[k],InstanceCount=groups[k].Count };
                for(int j=0;j<groups[k].Count;j++)mm.SetInstanceTransform(j,groups[k][j]);
                world.AddChild(new MultiMeshInstance3D {Name=$"HarbourRail{(Kind)k}_{chunk}",Position=origin,Multimesh=mm,VisibilityRangeEnd=260,CastShadow=GeometryInstance3D.ShadowCastingSetting.Off});
            }
        }
        GD.Print($"[HarbourRails] street={totals[0]} promenade={totals[1]} viaduct={totals[2]} maxGap={maxGap:F6}m tris={RuntimeAssets.MeshTriangles(panels[0])}/{RuntimeAssets.MeshTriangles(panels[1])}/{RuntimeAssets.MeshTriangles(panels[2])}");
    }
}
