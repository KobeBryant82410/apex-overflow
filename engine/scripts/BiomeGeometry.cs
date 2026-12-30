using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class BiomeGeometry
{
    // Shared, closed, weathered outcrops. Every face samples one continuous 3D field.
    private static ArrayMesh Outcrop(int seed)
    {
        var rng = new Random(seed);
        using var noise = new FastNoiseLite {Seed=seed,Frequency=2.4f,FractalOctaves=5,FractalGain=.52f};
        var verts = new List<Vector3>();
        var indices = new List<int>();
        var colors = new List<Color>();
        void Block(Vector3 center,Vector3 scale,int n,float yaw)
        {
            var ids = new Dictionary<Vector3I,int>();
            int Vertex(Vector3I key)
            {
                if(ids.TryGetValue(key,out int id)) return id;
                Vector3 q=(Vector3)key/n;
                float Soft(float a)=>Mathf.Pow(Mathf.Abs(a),4.6f);
                q/=Mathf.Pow(Soft(q.X)+Soft(q.Y)+Soft(q.Z),1/4.6f);
                float rough=noise.GetNoise3Dv(q+center*2);
                float bed=q.Y+.09f*q.X+.06f*rough;
                float fissure=Mathf.Exp(-Mathf.Abs(bed-.12f)*30)+.54f*Mathf.Exp(-Mathf.Abs(bed+.33f)*37);
                float cut=Mathf.Max(0,q.X*.61f+q.Z*.56f+q.Y*.55f-.79f);
                float r=1+.082f*rough-.14f*fissure-.51f*cut-.07f*bed;
                q.X+=q.Y*.14f;
                Vector3 p=center+(q*scale*r).Rotated(Vector3.Up,yaw);
                id=verts.Count; ids.Add(key,id); verts.Add(p);
                float light=Mathf.Clamp(.43f+.36f*bed+.21f*rough-.29f*fissure,.06f,.93f);
                colors.Add(new Color(light,light,light));return id;
            }
            foreach(var axis in new[]{Vector3I.Right,Vector3I.Left,Vector3I.Up,Vector3I.Down,Vector3I.Forward,Vector3I.Back})
            {
                Vector3I u=axis.Y==0?Vector3I.Up:Vector3I.Right;
                Vector3I v=(Vector3I)((Vector3)axis).Cross(u);
                for(int x=-n;x<n;x+=2) for(int y=-n;y<n;y+=2)
                {
                    var k=axis*n+u*x+v*y;
                    int a=Vertex(k),b=Vertex(k+u*2),c=Vertex(k+v*2),d=Vertex(k+u*2+v*2);
                    indices.AddRange([a,c,b,b,c,d]);
                }
            }
        }
        Block(new(-.27f,.25f,0),new(.71f,.61f,.56f),40,.16f);
        Block(new(.62f,.13f,.16f),new(.48f,.4f,.51f),28,-.23f);
        for(int i=0;i<12;i++)
        {
            float a=i*2.4f, k=.06f+.23f*rng.NextSingle();
            Block(new(Mathf.Cos(a)*(.83f+k),-.035f,Mathf.Sin(a)*(.58f+k)),new(k,k*.82f,k*.76f),10,a);
        }
        var normals=new Vector3[verts.Count];
        for(int i=0;i<indices.Count;i+=3)
        {
            int a=indices[i],b=indices[i+1],c=indices[i+2];
            var normal=(verts[c]-verts[a]).Cross(verts[b]-verts[a]);
            normals[a]+=normal;normals[b]+=normal;normals[c]+=normal;
        }
        for(int i=0;i<normals.Length;i++) normals[i]=normals[i].Normalized();
        var arrays=new Godot.Collections.Array();arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex]=verts.ToArray();arrays[(int)Mesh.ArrayType.Normal]=normals;
        arrays[(int)Mesh.ArrayType.Index]=indices.ToArray();arrays[(int)Mesh.ArrayType.Color]=colors.ToArray();
        var mesh=new ArrayMesh();mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);return mesh;
    }

    private static ArrayMesh Spruce(int seed,bool frost)
    {
        var rng=new Random(seed);
        var batch=new MeshBatch();
        batch.Cylinder(Vector3.Down*.75f,.41f,.025f,24.8f,24,new Color("#533c2a"));
        Color dark=new(frost?"#233a33":"#1b3222"), green=new(frost?"#385547":"#355736");
        for(int i=0;i<195;i++)
        {
            float t=(i+rng.NextSingle())/195f, angle=i*2.39996f+.58f*rng.NextSingle();
            float tier=.83f+.17f*Mathf.Cos(t*92f+seed);
            float len=tier*(.9f+.31f*rng.NextSingle())*(.22f+4.75f*Mathf.Pow(1-t,.72f));
            Vector3 forward=new(Mathf.Cos(angle),0,Mathf.Sin(angle)), across=forward.Cross(Vector3.Up);
            Vector3 origin=Vector3.Up*(3.5f+20.5f*t);
            Vector3 Stem(float f)=>origin+forward*(len*f)+Vector3.Up*(len*f*(.4f*f-.62f+t*.42f));
            batch.Tri(origin-across*.08f,origin+across*.08f,Stem(1),new Color("#493221"));
            for(int j=0;j<11;j++)
            {
                float u=(j+rng.NextSingle())/11f;
                float span=(.72f+.44f*rng.NextSingle())*(1.23f-u*.63f)*Mathf.Min(1,len*.74f);
                Vector3 p=Stem(u);
                Vector3 ray=(forward*.65f+across*(j%2==0?1:-1)+Vector3.Up*(rng.NextSingle()-.64f))*span;
                Vector3 w=ray.Cross(Vector3.Up)*.45f;
                Color col=dark.Lerp(green,.16f+.37f*t+.30f*u+.15f*rng.NextSingle());
                if(frost) col=col.Lerp(new Color("#a5b7b9"),Mathf.SmoothStep(.25f,.9f,t)*.32f);
                col=col.Darkened(.18f*(1-u));
                Vector3 mid=p+ray*.56f+Vector3.Up*span*.2f;
                Vector3 normal=(Vector3.Up+forward*.56f+across*(j%2==0?.38f:-.38f)).Normalized();
                batch.Tri(p,mid+w,mid,col.Darkened(.18f),normal);
                batch.Tri(p,mid,mid-w,col,normal);
                batch.Tri(mid-w,mid,p+ray,col,normal);
                batch.Tri(mid,mid+w,p+ray,col,normal);
            }
        }
        return batch.BuildMesh("MountainSpruce");
    }

    // Uneven whorls with hanging secondary shoots and lighter new growth at the tips.
    private static ArrayMesh ForestFir(int seed)
    {
        var rng = new Random(seed);
        var batch = new MeshBatch();
        float crownBase = 1.75f + 3.4f * rng.NextSingle();
        float reach = 3.85f + 1.1f * rng.NextSingle();
        Color shade = new("#102820"), tip = new("#50714b");
        Color bark = new("#503829");
        batch.Cylinder(Vector3.Down * .75f, .36f, .025f, 24.75f, 24, bark);
        const int tiers = 29;
        for (int tier = 0; tier < tiers; tier++)
        {
            float phase = rng.NextSingle() * Mathf.Tau;
            float fullness = .75f + .32f * rng.NextSingle();
            int branches = rng.Next(5, 9);
            for (int branch = 0; branch < branches; branch++)
            {
                float t = (tier + .64f * rng.NextSingle()) / tiers;
                float angle = phase + Mathf.Tau * (branch + .38f * rng.NextSingle()) / branches;
                Vector3 outward = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 side = outward.Cross(Vector3.Up);
                Vector3 root = Vector3.Up * Mathf.Lerp(crownBase, 24f, t);
                float length = (.16f + reach * Mathf.Pow(1f - t, .84f)) * fullness * (.78f + .37f * rng.NextSingle());
                float droop = .68f - .63f * t + .18f * rng.NextSingle();
                Vector3 Stem(float u) => root + length * u * (outward + Vector3.Up * (.45f * u - droop));
                batch.Tri(root - side * .065f, root + side * .065f, Stem(.95f), bark);
                float sun = .18f * rng.NextSingle() + .37f * t;
                for (int j = 0; j < 10; j++)
                {
                    float u = (j + rng.NextSingle()) * .1f;
                    float sign = j % 2 == 0 ? 1f : -1f;
                    float span = Mathf.Min(1f, length * .62f) * (1.15f - .54f * u) * (.76f + .4f * rng.NextSingle());
                    Vector3 start = Stem(u);
                    Vector3 dir = outward * (.56f + .56f * u) + side * sign * (.9f - .56f * u);
                    Vector3 width = dir.Cross(Vector3.Up) * (.39f * span);
                    Vector3 mid = start + span * (dir * .49f + Vector3.Up * (.21f * t - .08f));
                    Vector3 end = start + span * (dir + Vector3.Up * (.87f * t - .76f + .28f * rng.NextSingle()));
                    Color leaf = shade.Lerp(tip, sun + .41f * u);
                    Vector3 normal = (Vector3.Up + dir * .65f).Normalized();
                    batch.Tri(start, mid + width, mid, leaf.Darkened(.22f), normal);
                    batch.Tri(start, mid, mid - width, leaf.Darkened(.14f), normal);
                    batch.Tri(mid + width, end + width * .42f, mid, leaf, normal);
                    batch.Tri(mid, end - width * .54f, mid - width, leaf.Darkened(.07f), normal);
                }
            }
        }
        return batch.BuildMesh("RedwoodForestFir");
    }

    internal static void Build(RaceWorld world, Func<int,Vector3,float,bool,ThemeStyle,float> elevation)
    {
        var route=world.Route;
        var test=new RoutePolylineClearance(route);
        var rng=new Random(world.Def.Seed+971);
        var meshes=new Dictionary<(TrackTheme,bool,int),ArrayMesh>();
        var stone=new Dictionary<TrackTheme,ShaderMaterial>();
        var needles=MeshBatch.VertexColorMaterial(.96f);
        needles.AlbedoColor=new Color(.74f,.79f,.73f);
        // Broad, similarly oriented branch faces otherwise reflect the low sun as a solid pale canopy.
        var redwoodNeedles=MeshBatch.VertexColorMaterial(.96f);
        redwoodNeedles.AlbedoColor=new Color(.72f,.79f,.76f);
        redwoodNeedles.SpecularMode=BaseMaterial3D.SpecularModeEnum.Disabled;
        redwoodNeedles.MetallicSpecular=0f;
        var cells=new Dictionary<(TrackTheme theme,bool tree,int variant,int x,int z),List<Transform3D>>();
        int trees=0,rocks=0;
        void Place(int i,int side,float lat,float size,bool tree,ThemeStyle style)
        {
            RouteSample s=route.Samples[i];
            Vector3 pos=s.Pos+s.Right*side*(route.HalfWidth+lat);
            float roadDistance = test.Distance(pos);
            if(roadDistance<route.HalfWidth+(tree?size*.43f:size*1.85f)+2) return;
            if(lat>90 && roadDistance<route.HalfWidth+55) return;
            float ground=elevation(i,pos,lat,false,style);
            if(tree && lat>36)
            {
                float upper=elevation(i,pos+s.Right*side*3f,lat+3f,false,style);
                float lower=elevation(i,pos-s.Right*side*3f,lat-3f,false,style);
                if(Mathf.Abs(upper-lower)>3.7f) return;
            }
            pos.Y+=ground-.06f+(tree?-.09f:lat>78?-size*.085f:-size*.015f);
            float yaw=tree?rng.NextSingle()*Mathf.Tau:Mathf.Atan2(-s.Tan.Z,s.Tan.X)+rng.NextSingle()*.58f-.29f;
            float width=.93f+rng.NextSingle()*.29f;
            bool forest = tree && style.Theme == TrackTheme.Redwood;
            if (forest) width = .98f + (width - .93f) * 1.82f;
            Vector3 scale=tree?new(width*size/24,size/24,width*size/24):new(size,size*(.53f+.48f*rng.NextSingle()),size*.88f);
            int x=Mathf.FloorToInt(pos.X/96),z=Mathf.FloorToInt(pos.Z/96);
            int variant = forest ? Math.Abs(x * 7 + z * 11) % 9 : Math.Abs(x+z*3)%3;
            var key=(style.Theme,tree,variant,x,z);
            if(!cells.TryGetValue(key,out var list)) cells[key]=list=new();
            list.Add(new Transform3D(new Basis(Vector3.Up,yaw)*Basis.FromScale(scale),pos-new Vector3(x*96+48,0,z*96+48)));
            if(tree)trees++;else rocks++;
        }
        for(int i=36;i<route.Samples.Length-8;i+=4)
        {
            float station=i*route.Ds;
            TrackTheme theme=route.ThemeAt(station);
            if(theme==TrackTheme.City || world.IsInsideTunnel(station))continue;
            var style=GameData.Style(theme);
            for(int side=-1;side<=1;side+=2)
            {
                float grove=.5f+.3f*Mathf.Sin(station*.018f+side*2)+.2f*Mathf.Sin(station*.037f+side);
                if(theme==TrackTheme.Dune)
                {
                    if(rng.NextSingle()<.19f) Place(i,side,13+24*rng.NextSingle(),2.2f+3*rng.NextSingle(),false,style);
                    if(grove>.52f && rng.NextSingle()<.52f)Place(i,side,54+25*rng.NextSingle(),8+10*rng.NextSingle(),false,style);
                    continue;
                }
                bool alpine=theme==TrackTheme.Alpine;
                for(int band=0;band<6;band++)
                {
                    float lat=band switch {0=>13+10*rng.NextSingle(),1=>27+18*rng.NextSingle(),2=>48+25*rng.NextSingle(),3=>81+36*rng.NextSingle(),4=>128+62*rng.NextSingle(),_=>202+68*rng.NextSingle()};
                    if(world.Def.IsEndless && lat>90)continue;
                    float stand = .5f+.5f*Mathf.Sin(.022f*station+side*2.3f+.017f*lat);
                    float density = band<2 ? (alpine?.14f:.28f) : (alpine?.39f:.53f);
                    if(alpine && band>=4) density=.62f;
                    if(!alpine && band>=2) density*=.93f+.55f*grove;
                    if(rng.NextSingle()<density*(.21f+1.56f*stand))
                        Place(i,side,lat,(band==0?10:band>2?18:14)+rng.NextSingle()*(alpine?12:19),true,style);
                }
                // Stagger understory trees between the taller groups, including grove gaps.
                if (!alpine)
                {
                    float depth = 32 + 21 * rng.NextSingle();
                    if (rng.NextSingle() < .72f) Place(i,side,depth,10+12*rng.NextSingle(),true,style);
                    Place(i,side,59+26*rng.NextSingle(),18+15*rng.NextSingle(),true,style);
                }
                // Cluster exposed shelves on the upper banks, clear of the driving corridor.
                if(alpine && i%12==0 && grove>.30f)
                {
                    float shelf=world.Def.IsEndless ? 54f+16f*grove : 124+43*Mathf.Sin(.012f*station+side)+9*rng.NextSingle();
                    Place(i,side,shelf,(world.Def.IsEndless ? 8f : 13f)+8*rng.NextSingle(),false,style);
                }
                if(rng.NextSingle()<(alpine?.13f:.06f))Place(i,side,22+63*rng.NextSingle(),3+7*rng.NextSingle(),false,style);
            }
        }
        // Stagger young trees between the original stations. Keep the mature stand and rocks stable.
        if (world.Def.Id == "redwood-rally")
        {
            var forest = GameData.Style(TrackTheme.Redwood);
            for (int i = 38; i < route.Samples.Length - 12; i += 4)
            {
                if (world.IsInsideTunnel(i * route.Ds)) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    float cluster = .5f + .5f * Mathf.Sin(i * .097f + side * 1.7f);
                    float setback = Mathf.Abs(route.Samples[i].Curvature) > .003f ? 5f : 0f;
                    if (rng.NextSingle() < .56f + .35f * cluster)
                        Place(i, side, 9f + setback + 8f * rng.NextSingle(), 6f + 9f * rng.NextSingle(), true, forest);
                    Place(i, side, 19f + 13f * rng.NextSingle(), 19f + 15f * rng.NextSingle(), true, forest);
                    if (rng.NextSingle() < .55f + .36f * cluster)
                        Place(i, side, 36f + 20f * rng.NextSingle(), 22f + 16f * rng.NextSingle(), true, forest);
                }
            }
        }
        foreach(var (key,list) in cells)
        {
            var (theme,tree,variant,x,z)=key;
            var id=(theme,tree,variant);
            bool forest = tree && theme == TrackTheme.Redwood;
            if(!meshes.TryGetValue(id,out var mesh)) meshes[id]=mesh=forest ? ForestFir(474+variant) : tree?Spruce(474+variant,theme==TrackTheme.Alpine):Outcrop(715+variant);
            if(!stone.ContainsKey(theme))
            {
                var style=GameData.Style(theme);
                var mat=SurfaceMaterials.CreateMountainMaterial(style);
                mat.SetShaderParameter("detail_scale",.19f);
                mat.SetShaderParameter("snow_amount",theme==TrackTheme.Alpine?.63f:0f);
                stone[theme]=mat;
            }
            var mm=new MultiMesh{TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,UseColors=forest,Mesh=mesh,InstanceCount=list.Count};
            for(int j=0;j<list.Count;j++)
            {
                mm.SetInstanceTransform(j,list[j]);
                if (!forest) continue;
                Vector3 p = list[j].Origin;
                float tone = .5f + .5f * Mathf.Sin(p.X * .47f + p.Z * .31f);
                mm.SetInstanceColor(j, new Color(.66f,.81f,.94f).Lerp(new Color(1f,.98f,.74f),tone));
            }
            if(DisplayServer.GetName()=="headless")mm.SetMeta("audit_transforms",new Godot.Collections.Array<Transform3D>(list));
            var node=new MultiMeshInstance3D{Name=$"{(tree?"Spruce":"Outcrop")}_{x}_{z}",Multimesh=mm,Position=new(x*96+48,0,z*96+48),
                MaterialOverride=tree ? (theme==TrackTheme.Redwood ? redwoodNeedles : needles) : stone[theme],
                VisibilityRangeEnd=tree?390:365,VisibilityRangeEndMargin=32,
                CastShadow=GeometryInstance3D.ShadowCastingSetting.Off};
            node.SetMeta("apex_stream_implicit",true);
            node.SetMeta(tree?"apex_street_tree":"apex_rock_shell",true);
            world.AddChild(node);
        }
        GD.Print($"[Biome] {world.Def.Id} trees={trees} outcrops={rocks} cells={cells.Count}");
    }
}
