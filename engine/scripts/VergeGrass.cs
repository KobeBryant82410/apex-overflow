using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

// A shared strip of curved blades. Only occupied roadside cells submit geometry.
internal static class VergeGrass
{
    private static ArrayMesh Patch(TrackTheme theme)
    {
        var random = new Random(141 + (int)theme);
        var mesh = new MeshBatch();
        Color root = theme switch { TrackTheme.Redwood => new("#2b391a"), TrackTheme.Alpine => new("#777760"), _ => new("#88512b") };
        Color tip = theme switch { TrackTheme.Redwood => new("#a2af5d"), TrackTheme.Alpine => new("#ccc7a5"), _ => new("#cc964e") };
        root = root.SrgbToLinear();
        tip = tip.SrgbToLinear();
        for (int i = 0; i < 54; i++)
        {
            float x = random.NextSingle()*6-3, z = random.NextSingle()*1.5f-.75f;
            float height = .26f + .44f*random.NextSingle();
            for (int j = 0; j < 9; j++)
            {
                float a = random.NextSingle()*Mathf.Tau;
                Vector3 dir = new(Mathf.Cos(a),0,Mathf.Sin(a));
                Vector3 w = dir.Cross(Vector3.Up) * (.021f + random.NextSingle()*.025f);
                Vector3 foot = new Vector3(x,0,z) + dir * random.NextSingle()*.24f;
                float h = height * (.48f + .67f*random.NextSingle());
                Vector3 knee = foot + Vector3.Up*h*.45f + dir*h*.06f;
                Vector3 neck = knee + Vector3.Up*h*.32f + dir*h*.24f;
                Vector3 end = neck + Vector3.Up*h*.19f + dir*h*random.NextSingle()*.58f;
                Color blade = tip.Darkened(random.NextSingle()*.32f);
                mesh.Quad(foot-w, foot+w, knee+w*.8f, knee-w*.8f, root, Vector3.Up);
                mesh.Quad(knee-w*.8f, knee+w*.8f, neck+w*.46f, neck-w*.46f, root.Lerp(blade,.56f), Vector3.Up);
                mesh.Tri(neck-w*.46f,neck+w*.46f,end,blade,Vector3.Up);
            }
        }
        return mesh.BuildMesh("VergeBlades_"+theme);
    }

    public static void Build(RaceWorld world, Func<int,Vector3,float,bool,ThemeStyle,float> rise)
    {
        var route = world.Route;
        var rng = new Random(world.Def.Seed ^ 17329);
        var meshes = new Dictionary<TrackTheme,ArrayMesh>();
        var material = MeshBatch.VertexColorMaterial(.91f);
        var clearance = new RoutePolylineClearance(route);
        int cells = 0;
        for (int start = 0; start < route.Samples.Length; start += 48)
        {
            var style = GameData.Style(route.ThemeAt(start*route.Ds));
            if (style.Theme == TrackTheme.City) continue;
            if (!meshes.TryGetValue(style.Theme, out var patch)) meshes[style.Theme] = patch = Patch(style.Theme);
            var transforms = new List<Transform3D>();
            var center = route.Samples[start].Pos;
            for (int i=start; i<Math.Min(start+48,route.Samples.Length); i+=3)
            for (int side=-1; side<=1; side+=2)
            {
                var p = route.Samples[i];
                if (world.IsInsideTunnel(i*route.Ds) || route.ThemeAt(i*route.Ds)!=style.Theme) continue;
                bool forest = style.Theme == TrackTheme.Redwood;
                Vector3 along = (route.Samples[Math.Min(i+1,route.Samples.Length-1)].Pos - route.Samples[Math.Max(i-1,0)].Pos).Normalized();
                Vector3 across = along.Cross(Vector3.Up).Normalized();
                float growth = .5f + .31f*Mathf.Sin(i*.043f+side*2.3f) + .19f*Mathf.Sin(i*.19f);
                int bands = forest ? 7 : style.Theme == TrackTheme.Dune ? 3 : 1;
                for (int layer=0; layer<bands; layer++)
                {
                    float density = forest ? (layer<2 ? .97f : .21f + growth*.76f) : .07f + growth*.39f;
                    if (rng.NextSingle()>density) continue;
                    float lat = layer==0 ? 4.55f + rng.NextSingle()*.8f : 4.8f + layer*3.6f + (rng.NextSingle()-.5f)*3f;
                    Vector3 outward = p.Right*side;
                    Vector3 pos = p.Pos + outward*(route.HalfWidth+lat);
                    if (clearance.Distance(pos)<route.HalfWidth+(layer==0 ? 4.3f : 5.8f)) continue;
                    float h = rise(i,pos,lat,false,style);
                    float slope = (rise(i,pos+outward,lat+1,false,style)-rise(i,pos-outward,lat-1,false,style))*.5f;
                    if (Mathf.Abs(slope)>.48f) continue;
                    pos.Y += h-.10f;
                    Vector3 cross = across + Vector3.Up*(slope*outward.Dot(across));
                    float height = (forest ? 1.40f : .76f)*(.64f+.65f*rng.NextSingle())*(.78f+growth*.52f);
                    float width = layer==0 ? 1.95f : 3.2f;
                    var frame = new Basis(along,Vector3.Up,cross)*Basis.FromScale(new(1.15f,height,width));
                    transforms.Add(new Transform3D(frame,pos-center));
                }
            }
            if (transforms.Count==0) continue;
            var mm = new MultiMesh { TransformFormat=MultiMesh.TransformFormatEnum.Transform3D, Mesh=patch, InstanceCount=transforms.Count };
            for(int i=0;i<transforms.Count;i++) mm.SetInstanceTransform(i,transforms[i]);
            if (DisplayServer.GetName()=="headless") mm.SetMeta("audit_transforms",new Godot.Collections.Array<Transform3D>(transforms));
            var node = new MultiMeshInstance3D { Name="Verge_"+start, Position=center, Multimesh=mm, MaterialOverride=material,
                VisibilityRangeEnd=108, VisibilityRangeEndMargin=16, CastShadow=GeometryInstance3D.ShadowCastingSetting.Off };
            node.SetMeta("apex_stream_implicit",true);
            world.AddChild(node);
            cells++;
        }
        GD.Print($"[VergeGrass] {world.Def.Id} cells={cells} variants={meshes.Count}");
    }
}