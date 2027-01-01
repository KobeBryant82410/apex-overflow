using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ApexOverflowNative;

/// <summary>Victoria Harbour workshop routes. HK80 metres, X = E − 835000, Z = 819000 − N.</summary>
internal static class HongKongWorkshop
{
    private const string Root = "res://assets/models/hongkong/";
    private const float Ground = 4.78f;
    private const float SeaLevel = 2.25f;
    private const float TunnelWidth = 9.2f; // Half width, including the service walks.
    private const float TunnelHeight = 11.5f;
    private static readonly Color[] Palette =
    {
        new("#d0c5ac"), new("#b7c2c8"), new("#99afae"), new("#e3d4bc"),
        new("#b6b5ac"), new("#bda8a1"), new("#c5c8cc"), new("#9cabb4"),
    };

    public static IEnumerable<string> BuildDistrict(RaceWorld world, float startM)
    {
        using var stream = new MemoryStream(RuntimeAssets.GetBytes(Root + (world.Def.Id == "hongkong" ? "routes/night-district.bin" : "workshop/district.bin")));
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "HKD1") throw new InvalidDataException("Hong Kong district version");
        bool sprint = world.Def.Id == "hongkong";
        var clearance = sprint ? new RoutePolylineClearance(world.Route) : null;
        yield return "载入维港两岸建筑";
        bool survey = sprint && RuntimeAssets.Exists(Root + "routes/kowloon.bin") && RuntimeAssets.Exists(Root + "routes/harbour.csv");
        if (survey) foreach (string stage in KowloonMesh.Build(world)) yield return stage;
        var storefronts=new List<(Vector3 Position,Vector3 Normal,float Station)>();
        foreach (string stage in BuildTowers(world, reader, clearance, survey, storefronts)) yield return stage;
        yield return "铺设海岸与街道";
        BuildHarbour(world, reader);
        HarbourTextures? textures = null;
        int cached = 0;
        int models = 0;
        foreach (var fields in Rows(survey ? "routes/harbour.csv" : "workshop/landmarks.csv"))
        {
            string id = fields[0];
            // The workshop also has two Central pier models across the harbour.
            if (!survey && sprint && !id.StartsWith("B35", StringComparison.Ordinal)) continue;
            var model = survey ? LoadNightResource<PackedScene>(id + ".scn")?.Instantiate<Node3D>() : null;
            bool baked = model != null;
            if (baked) cached++;
            else model = RuntimeAssets.Instantiate($"{Root}workshop/{id}/{id}.gltf");
            if (model == null) continue;
            model.Name = $"HongKongModel_{id}";
            float dy = float.Parse(fields[1], CultureInfo.InvariantCulture);
            float dx = fields.Length > 2 ? float.Parse(fields[2], CultureInfo.InvariantCulture) : 0f;
            float dz = fields.Length > 3 ? float.Parse(fields[3], CultureInfo.InvariantCulture) : 0f;
            model.Position += new Vector3(dx, dy, dz);
            if (survey) BalanceLandmark(model,world.CurrentStyle.Night);
            world.AddChild(model);
            if (survey && !baked)
            {
                if (textures == null)
                {
                    textures = new HarbourTextures();
                    textures.Prepare(world.Route, startM);
                }
                textures.Register(model, model.Transform);
            }
            models++;
            if (models % (baked ? 12 : 3) == 0) yield return sprint ? "载入尖沙咀钟楼与海旁建筑" : "载入中环码头与尖沙咀实景";
        }
        if (textures != null) world.AddChild(textures);
        if (survey) GD.Print($"[Harbour] baked landmarks={cached}/{models}");
        if (!sprint || !CityTreeKit.LoadHarbourTree())
            foreach (string stage in CityTreeKit.LoadStages()) yield return stage;
        int count = reader.ReadInt32();
        var trees = new List<CityTreeKit.TreeSpec>(count);
        for (int i = 0; i < count; i++)
        {
            var foot = Point(reader, Ground);
            if (sprint) continue; // Only use sites validated against the new pedestrian layers.
            if (clearance != null && (foot.X < -1200 || foot.X > 2650 || foot.Z < -250 || foot.Z > 2000 || clearance.Distance(foot) < 9f)) continue;
            trees.Add(new(foot, 6.7f + i * 17 % 5, 0.85f, i * 2.4f, CityTreeKit.TreeSpecies.Banyan, 0));
        }
        if (sprint)
        {
            int planted = 0;
            foreach (string[] fields in Rows("routes/local-trees.csv"))
            {
                if (fields.Length < 7) continue;
                float X(int n) => float.Parse(fields[n], CultureInfo.InvariantCulture);
                var foot = new Vector3(X(0), Ground + .1f, X(1));
                if (clearance!.Distance(foot) < 9.5f || trees.Exists(tree => tree.BasePosition.DistanceSquaredTo(foot) < 9f)) continue;
                trees.Add(new(foot, X(2), X(3), X(4) * .71f, CityTreeKit.TreeSpecies.Banyan, planted & 1));
                planted++;
            }
            if (survey && RuntimeAssets.Exists(Root+"routes/pavement-infill.csv"))
            {
                foreach(var f in Rows("routes/pavement-infill.csv"))
                {
                    if (f[4].ToFloat()<.5f) continue;
                    float key=f[5].ToFloat();
                    var foot=new Vector3(f[0].ToFloat(),4.92f,f[1].ToFloat());
                    var tree=new CityTreeKit.TreeSpec(foot,4.6f+key%2.1f,.65f,key*.53f,CityTreeKit.TreeSpecies.Banyan,0);
                    if(clearance!.Distance(foot)<world.Route.HalfWidthAt(key)+CityTreeKit.HarbourCrown(tree)+.8f)continue;
                    trees.Add(tree);
                    planted++;
                }
            }
            GD.Print($"[HarbourTrees] plantedAdditions={planted} total={trees.Count}");
        }
        if (sprint)
        {
            foreach (var section in HongKongCircuit.Structures.Value)
                if (section.Rise < 0) HongKongTunnels.Build(world, section.Start, section.End,
                    section.Name.StartsWith("西"), section.Name);
            var bores = new List<(Vector2 A,Vector2 B)>();
            Vector2 XZ(float s) { var p=world.Route.SamplePosition(s); return new(p.X,p.Z); }
            foreach(var t in world.Tunnels)
                for(float s=t.S0-12;s<t.S1+12;s+=4)
                    bores.Add((XZ(s),XZ(Mathf.Min(s+4,t.S1+12))));
            int removed=trees.RemoveAll(tree=> {
                var foot=new Vector2(tree.BasePosition.X,tree.BasePosition.Z);
                float reach=TunnelWidth+CityTreeKit.HarbourCrown(tree)+1.6f;
                foreach(var (a,b) in bores)
                {
                    if(foot.DistanceSquaredTo(a)>(reach+4.2f)*(reach+4.2f)) continue;
                    if(Geometry2D.GetClosestPointToSegment(foot,a,b).DistanceSquaredTo(foot)<reach*reach) return true;
                }
                return false;
            });
            GD.Print($"[HarbourTrees] tunnel exclusions={removed} retained={trees.Count}");
            CityTreeKit.BuildHarbourTrees(trees,world);
            HarbourPublicSpace.Build(world,trees);
            HarbourRoadPaint.Build(world);
            HongKongOfficeLobbies.Build(world);
            HongKongEmptyLotKit.Build(world);
        }
        else CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, trees, world);
        if (!sprint) foreach (var fields in Rows("routes/tunnels.csv"))
        {
            if (int.Parse(fields[0], CultureInfo.InvariantCulture) != world.Def.CityRouteNumber) continue;
            float start = float.Parse(fields[1], CultureInfo.InvariantCulture);
            float end = float.Parse(fields[2], CultureInfo.InvariantCulture);
            string name = world.Route.SamplePosition(start).X > 0 ? "海底隧道" : "西区海底隧道";
            yield return $"铺设{name}";
            BuildTunnel(world, start, end, name);
        }
        if (!sprint) foreach (var fields in Rows("workshop/bridges.csv"))
        {
            if (int.Parse(fields[0], CultureInfo.InvariantCulture) != world.Def.CityRouteNumber) continue;
            BuildBridge(world, float.Parse(fields[1], CultureInfo.InvariantCulture), float.Parse(fields[2], CultureInfo.InvariantCulture));
        }
        yield return "布置弯道指示与照明";
        if (sprint)
        {
            world.HarbourLighting=new Node3D { Name="HarbourLighting" };
            world.AddChild(world.HarbourLighting);
        }
        BuildFixtures(world);
        if (sprint)
        {
            yield return "安装街区窗框、店铺与海旁设施";
            HarbourFrontage.Build(world,storefronts);
            foreach (var section in HongKongCircuit.Structures.Value)
                if (section.Rise > 0) BuildBridge(world, section.Start, section.End);
        }
        GD.Print($"[HongKongWorkshop] route={world.Def.CityRouteNumber} landmarks={models} trees={trees.Count} tunnels={world.Tunnels.Count}");
    }

    // Open3Dhk photography already contains shadows. Keep the original UVs and
    // texture, giving each instance its own fill so switching time never compounds it.
    private static void BalanceLandmark(Node node, bool night)
    {
        if (node is MeshInstance3D { Mesh: Mesh mesh } instance)
        {
            for (int i=0;i<mesh.GetSurfaceCount();i++)
            {
                if (instance.GetActiveMaterial(i) is not StandardMaterial3D source) continue;
                var mat=(StandardMaterial3D)source.Duplicate();
                // Open photogrammetry shells with CULL_BACK show see-through holes on
                // reversed/missing triangles; render both sides on scanned facades.
                mat.CullMode=BaseMaterial3D.CullModeEnum.Disabled;
                mat.Metallic=Mathf.Min(.075f,mat.Metallic);
                mat.Roughness=Mathf.Clamp(mat.Roughness,.46f,.86f);
                if (source.AlbedoTexture is {} photo && !mat.EmissionEnabled)
                {
                    mat.EmissionEnabled=true;
                    mat.EmissionOperator=BaseMaterial3D.EmissionOperatorEnum.Multiply;
                    mat.Emission=Colors.White;
                    mat.EmissionTexture=photo;
                    mat.EmissionEnergyMultiplier=night?.28f:.42f;
                }
                instance.SetSurfaceOverrideMaterial(i,mat);
            }
        }
        foreach(var child in node.GetChildren()) BalanceLandmark(child,night);
    }

    internal const string NightPath = Root + "routes/night-v1/";

    internal static T? LoadNightResource<T>(string file) where T : Resource
    {
        string path = RuntimeAssets.Resolve(NightPath + file);
        if (!Godot.FileAccess.FileExists(path)) return null;
        return ResourceLoader.Load<T>(path.Replace('\\', '/'));
    }

    internal static IEnumerable<string[]> Rows(string path)
    {
        using var file = Godot.FileAccess.Open(RuntimeAssets.Resolve(Root + path), Godot.FileAccess.ModeFlags.Read);
        while (file.GetPosition() < file.GetLength())
        {
            string[] fields = file.GetCsvLine();
            if (fields.Length > 1) yield return fields;
        }
    }

    private static Vector3 Point(BinaryReader reader, float y) => new(reader.ReadSingle(), y, reader.ReadSingle());

    // Adapted from Lands Department Open3Dhk 11-SW-9A, B346161634501063A0.
    // Keep the recessed deck, inner faces and coping. Scale the shell to a service room.
    private static readonly Vector3[] RoofShell = [
        new(-7.3633f, 0.0000f, 3.9316f),
        new(-7.3633f, 4.4190f, 3.9316f),
        new(-7.0889f, 3.9680f, 3.8213f),
        new(-7.0889f, 4.4190f, 3.8213f),
        new(-2.1865f, 0.0000f, -8.0547f),
        new(-2.1865f, 4.4190f, -8.0547f),
        new(-2.0771f, 3.9680f, -7.7803f),
        new(-2.0771f, 4.4190f, -7.7803f),
        new(2.0771f, 3.9680f, 7.7812f),
        new(2.0771f, 4.4190f, 7.7812f),
        new(2.1865f, 0.0000f, 8.0557f),
        new(2.1865f, 4.4190f, 8.0557f),
        new(7.0889f, 3.9680f, -3.8203f),
        new(7.0889f, 4.4190f, -3.8203f),
        new(7.3633f, 0.0000f, -3.9307f),
        new(7.3633f, 4.4190f, -3.9307f),
    ];
    private static readonly int[] RoofFaces = [
        0, 1, 5, 5, 4, 0, 10, 11, 1, 1, 0, 10, 14, 15, 11, 11, 10, 14,
        4, 5, 15, 15, 14, 4, 5, 7, 13, 13, 15, 5, 1, 3, 7, 7, 5, 1,
        11, 9, 3, 3, 1, 11, 15, 13, 9, 9, 11, 15, 6, 2, 8, 8, 12, 6,
        7, 6, 12, 12, 13, 7, 3, 2, 6, 6, 7, 3, 9, 8, 2, 2, 3, 9,
        13, 12, 8, 8, 9, 13,
    ];

    private static bool AddRoof(MeshBatch mesh, MeshBatch equipment, Vector2[] ring, int[] faces, float height, Color tint, float seed)
    {
        // Fit inside one triangulated face, including on concave or very narrow buildings.
        float radius=0f;
        Vector2 centre=default;
        for(int j=0;j<faces.Length;j+=3)
        {
            var a=ring[faces[j]]; var b=ring[faces[j+1]]; var c=ring[faces[j+2]];
            float x=b.DistanceTo(c), y=c.DistanceTo(a), z=a.DistanceTo(b), perimeter=x+y+z;
            if(perimeter<.01f) continue;
            float r=Mathf.Abs((b-a).Cross(c-a))/perimeter;
            if(r<=radius) continue;
            radius=r;
            centre=(a*x+b*y+c*z)/perimeter;
        }
        if(radius<1.15f) return false;
        float level=Ground+height;
        Color coping=tint.Lerp(new Color("#b7b3a6"),.55f);
        float rise=.451f+.38f*seed;
        bool clockwise=Geometry2D.IsPolygonClockwise(ring);
        for(int j=0;j<ring.Length;j++)
        {
            var a=ring[j]; var b=ring[(j+1)%ring.Length];
            if(a.DistanceSquaredTo(b)<.09f)continue;
            var edge=(b-a).Normalized();
            var inset=new Vector3(-edge.Y,0,edge.X)*(clockwise?-.21f:.21f);
            var u=new Vector3(a.X,level,a.Y); var v=new Vector3(b.X,level,b.Y);
            var top=Vector3.Up*rise;
            mesh.Quad(u,v,v+top,u+top,coping.Darkened(.21f),-inset);
            mesh.Quad(u+top,v+top,v+top+inset,u+top+inset,coping,Vector3.Up);
            mesh.Quad(u+inset,v+inset,v+top+inset,u+top+inset,coping.Darkened(.39f),inset);
        }
        if(radius<2.55f || seed<.15f)return false;
        float scale=Mathf.Min((radius-.34f)/8.36f,.52f);
        var origin=new Vector3(centre.X,level,centre.Y);
        var rotation=new Basis(Vector3.Up,seed*3.14f);
        Span<Vector3> points=stackalloc Vector3[RoofShell.Length];
        for(int i=0;i<points.Length;i++)
            points[i]=origin+rotation*(RoofShell[i]*new Vector3(scale,.54f+.25f*seed,scale));
        for(int j=0;j<RoofFaces.Length;j+=3)
        {
            var a=points[RoofFaces[j]]; var b=points[RoofFaces[j+1]]; var c=points[RoofFaces[j+2]];
            bool flat=Mathf.Abs(a.Y-b.Y)+Mathf.Abs(a.Y-c.Y)<.001f;
            mesh.Tri(a,b,c,flat?coping.Darkened(.32f):coping,flat?Vector3.Up:null);
        }
        // Close the 4-edge bottom loop (0,4,14,10) of the service-room shell.
        mesh.Quad(points[0],points[4],points[14],points[10],coping.Darkened(.39f),Vector3.Down);
        var basePoint=origin+Vector3.Up*(3.968f*(.54f+.25f*seed));
        var axis=rotation*new Basis(Vector3.Up,.408f);
        Vector3 Plant(float x,float y,float z)=>basePoint+axis*new Vector3(x,y,z);
        float yaw=seed*3.14f+.408f;
        var duct=new Color("#969d9b");
        var grille=new Color("#424a4e");
        // Supply and return lines run along the service deck, inside the coping.
        foreach(float x in new[]{-1.04f,-1.25f})
        {
            equipment.Box(Plant(x,.12f,0),new(.12f,.13f,2.62f),duct,yaw);
            equipment.Cylinder(Plant(x,0,1.3f),.08f,.08f,.45f,8,duct);
        }
        if(seed>.62f)
        {
            mesh.Cylinder(basePoint,.91f,.91f,1.32f,12,new Color("#718580"));
            mesh.Cylinder(basePoint+Vector3.Up*1.32f,.95f,.84f,.12f,12,coping);
        }
        else
        {
            for(int fan=0;fan<(seed>.35f?2:1);fan++)
            {
                float z=fan==0?-.65f:.65f;
                equipment.Box(Plant(.22f,.35f,z),new(1.35f,.7f,1.13f),duct,yaw);
                equipment.Cylinder(Plant(.22f,.70f,z),.46f,.46f,.065f,12,grille);
                for(int k=-2;k<=2;k++)equipment.Box(Plant(.22f,.78f,z+k*.14f),new(.71f,.028f,.032f),coping,yaw);
            }
        }
        return true;
    }

    private static IEnumerable<string> BuildTowers(RaceWorld world, BinaryReader reader,
        RoutePolylineClearance? clearance, bool survey, List<(Vector3 Position,Vector3 Normal,float Station)> storefronts)
    {
        // The same file serves all eight routes. Keep the distant towers for
        // the skyline, and build shorter blocks only near this circuit.
        const float cellSize = 310f;
        var local = new HashSet<Vector2I>();
        int reach = clearance == null || survey ? 2 : 1;
        foreach (var sample in world.Route.Samples)
        {
            var cell = (Vector2I)(new Vector2(sample.Pos.X, sample.Pos.Z) / cellSize).Floor();
            for (int x = -reach; x <= reach; x++)
                for (int z = -reach; z <= reach; z++) local.Add(cell + new Vector2I(x, z));
        }
        var blocks = new Dictionary<(Vector2I Cell, bool Skyline), (MeshBatch Walls, MeshBatch Roofs, MeshBatch Equipment)>();
        int count = reader.ReadInt32();
        // Exact footprint clearance is computed offline, including variable street widths.
        var visible = survey ? RuntimeAssets.GetBytes(Root+"routes/street-visible.bin") : null;
        if (visible != null && visible.Length != count) throw new InvalidDataException("District footprint mask mismatch");
        int built = 0, rooms = 0;
        var equipped=new HashSet<MeshBatch>();
        for (int i = 0; i < count; i++)
        {
            float height = reader.ReadSingle();
            float storey = reader.ReadSingle();
            int style = reader.ReadByte();
            Color tint = Palette[reader.ReadByte()];
            var ring = new Vector2[reader.ReadUInt16()];
            for (int j = 0; j < ring.Length; j++) ring[j] = new(reader.ReadSingle(), reader.ReadSingle());
            var cell = (Vector2I)(ring[0] / cellSize).Floor();
            if (visible != null && visible[i]==0) continue;
            int[] indices = Geometry2D.TriangulatePolygon(ring);
            if (indices.Length<3) continue;
            bool skyline = height >= (survey ? 42f : 66f);
            if (!skyline && !local.Contains(cell)) continue;
            if (clearance != null)
            {
                if (!local.Contains(cell) && (height < 55f || ring[0].DistanceSquaredTo(new Vector2(720, 1650)) > 3800f * 3800f)) continue;
                var bounds = new Rect2(ring[0], Vector2.Zero);
                foreach (var point in ring) bounds = bounds.Expand(point);
                var center = bounds.GetCenter();
                if (!survey && clearance.MayIntersectObbXZ(center.X, center.Y, Vector2.Right, Vector2.Down,
                    bounds.Size.X * 0.5f, bounds.Size.Y * 0.5f, 8f)) continue;
            }
            if (!blocks.TryGetValue((cell, skyline), out var batch))
                blocks[(cell, skyline)] = batch = (new MeshBatch(), new MeshBatch(), new MeshBatch());
            Vector3 Corner(int j, float y) => new(ring[j].X, Ground + y, ring[j].Y);
            var buildingKey = new Vector2(Mathf.PosMod(ring[0].X*.01371f+ring[0].Y*.04313f,1f),height);
            for (int j = 0; j < ring.Length; j++)
            {
                int next=(j+1)%ring.Length;
                if(survey && height>4.5f && local.Contains(cell))
                {
                    var edge=Corner(next,0)-Corner(j,0);
                    int bays=(int)(edge.Length()/2.5f);
                    if(bays>0 && clearance!.Distance(Corner(j,0)+edge*.5f)<52)
                    {
                        var normal=edge.Cross(Vector3.Up).Normalized();
                        for(int bay=0;bay<bays;bay++)
                        {
                            var p=Corner(j,1.64f)+edge*((bay+.5f)/bays);
                            var at=world.Route.Project(p);
                            var toRoad=at.Point-p; toRoad.Y=0;
                            if(toRoad.Length()<10 || toRoad.Length()>49 || Math.Abs(normal.Dot(toRoad.Normalized()))<.55f)continue;
                            if(HongKongCircuit.NearStructure(at.S))continue;
                            var front=normal*Mathf.Sign(normal.Dot(toRoad));
                            if(Geometry2D.IsPointInPolygon(new Vector2(p.X+front.X*.2f,p.Z+front.Z*.2f),ring))continue;
                            storefronts.Add((p,front,at.S));
                        }
                    }
                }
                batch.Walls.QuadUV(Corner(j,0),Corner(next,0),Corner(next,height),Corner(j,height),
                    buildingKey,buildingKey,buildingKey,buildingKey,tint);
            }
            if (survey)
                for (int j=0;j<indices.Length;j+=3)
                    batch.Roofs.Tri(Corner(indices[j],0),Corner(indices[j+1],0),Corner(indices[j+2],0),tint.Darkened(.6f),Vector3.Down);
            for (int j = 0; j < indices.Length; j += 3)
                batch.Roofs.Tri(Corner(indices[j], height), Corner(indices[j + 1], height), Corner(indices[j + 2], height),
                    tint.Lerp(new Color("#89877f"),.65f).Darkened(.24f), Vector3.Up);
            if (height>=8f && local.Contains(cell) && AddRoof(batch.Roofs,batch.Equipment,ring,indices,height,tint,buildingKey.X)) { rooms++; equipped.Add(batch.Equipment); }
            if (++built % 1800 == 0) yield return "构建香港街区";
        }
        Material walls = MeshBatch.VertexColorMaterial();
        if(world.HarbourWalls is {} hk)
        {
            var district=(ShaderMaterial)hk.Duplicate();
            district.SetShaderParameter("district",true);
            walls=district;
        }
        GD.Print($"[HKShop] districtBays={storefronts.Count}");
        var roofs = MeshBatch.VertexColorMaterial(0.85f);
        int committed = 0;
        foreach (var (key, batch) in blocks)
        {
            float range = key.Skyline ? (survey ? 4200f : 2800f) : survey ? 850f : 440f;
            string suffix = $"{key.Cell.X}_{key.Cell.Y}_{(key.Skyline ? 1 : 0)}";
            var wallNode=batch.Walls.Commit(world, "HarbourSkyline_" + suffix, walls,false);
            wallNode.VisibilityRangeEnd = range;
            var roofNode=batch.Roofs.Commit(world, "HongKongRoofs_" + suffix, roofs,false);
            roofNode.VisibilityRangeEnd = range;
            if(equipped.Contains(batch.Equipment))batch.Equipment.Commit(world,"HKPlant_"+suffix,roofs,false).VisibilityRangeEnd=320;
            if (++committed % 100 == 0) yield return "载入港岛与九龙天际线";
        }
        GD.Print($"[HongKongWorkshop] buildings={built}/{count} blocks={blocks.Count} roofRooms={rooms}");
    }

    private static void BuildHarbour(RaceWorld world, BinaryReader reader)
    {
        void Fill(string name, float y, Material material)
        {
            var batch = new MeshBatch();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
                batch.Tri(Point(reader, y), Point(reader, y), Point(reader, y), Colors.White, Vector3.Up);
            batch.Commit(world, name, material, false);
        }
        if (world.Def.Id == "hongkong" && RuntimeAssets.Exists(HongKongCircuit.Root+"routes/harbour.bin"))
        {
            int triangles=reader.ReadInt32();
            reader.BaseStream.Seek(triangles*24L,SeekOrigin.Current);
            HongKongHarbour.Build(world);
        }
        else
        {
            world.LakeMaterial = GenevaLake.CreateMaterial();
            Fill("VictoriaHarbour", SeaLevel, world.LakeMaterial);
        }
        Fill("HongKongPavement", Ground, MeshBatch.SolidMaterial(new Color("#8f8e88"), 0.88f));
        Fill("HongKongParks", 4.88f, MeshBatch.SolidMaterial(new Color("#62734c"), 0.92f));
        var quay = new MeshBatch();
        int banks = reader.ReadInt32();
        for (int i = 0; i < banks; i++)
        {
            int count = reader.ReadUInt16();
            Vector3 a = Point(reader, Ground);
            for (int j = 1; j < count; j++)
            {
                Vector3 b = Point(reader, Ground);
                quay.Quad(a, b, b + Vector3.Down * 3, a + Vector3.Down * 3, Colors.White);
                a = b;
            }
        }
        quay.Commit(world, "VictoriaQuay", MeshBatch.SolidMaterial(new Color("#747672")));
        // Keep world-space coordinates. The renderer can reject entire off-screen
        // street blocks using their real bounds, even when a road crosses a cell.
        var streets = new Dictionary<Vector2I, MeshBatch>();
        var stripes = new Dictionary<Vector2I,MeshBatch>();
        const float streetCell = 768f;
        int roads = reader.ReadInt32();
        for (int i = 0; i < roads; i++)
        {
            float half = reader.ReadSingle() * 0.5f;
            int count = reader.ReadUInt16();
            Vector3 a = Point(reader, 4.994f);
            for (int j = 1; j < count; j++)
            {
                Vector3 b = Point(reader, 4.994f);
                Vector3 edge = (b - a).Cross(Vector3.Up).Normalized() * half;
                var cell = new Vector2I(Mathf.FloorToInt(a.X / streetCell), Mathf.FloorToInt(a.Z / streetCell));
                if (!streets.TryGetValue(cell, out var batch)) streets[cell] = batch = new MeshBatch();
                batch.Quad(a - edge, a + edge, b + edge, b - edge, Colors.White, Vector3.Up);
                if(world.Def.Id=="hongkong" && a.DistanceTo(b)>1)
                {
                    if(!stripes.TryGetValue(cell,out var paint))stripes[cell]=paint=new MeshBatch();
                    var lift=Vector3.Up*.024f;var v=(b-a).Normalized();
                    foreach(int sign in new[]{-1,1})
                    {
                        var x=edge*sign;
                        paint.Quad(a+x*.95f+lift,b+x*.95f+lift,b+x*.98f+lift,a+x*.98f+lift,new("#e1b33f"),Vector3.Up);
                    }
                    for(float at=0;at<a.DistanceTo(b)-2;at+=6)
                    {
                        var q=a+v*at+lift;var h=edge.Normalized()*.065f;
                        paint.Quad(q-h,q+h,q+h+v*2,q-h+v*2,new("#e0dfd4"),Vector3.Up);
                    }
                }
                a = b;
            }
        }
        foreach(var (key,batch) in stripes)batch.Commit(world,$"HKSideRoads_{key}",MeshBatch.VertexColorMaterial(),false).VisibilityRangeEnd=230;
        var streetMaterial = MeshBatch.SolidMaterial(new Color("#52565a"), 0.84f);
        foreach (var (cell, batch) in streets)
            batch.Commit(world, $"HongKongStreets_{cell.X}_{cell.Y}", streetMaterial, false);
    }

    private static void BuildBridge(RaceWorld world, float start, float end)
    {
        var bridge = new MeshBatch();
        var route = world.Route;
        var concrete = new Color("#95979a");
        for (float s = start; s < end; s += 4f)
        {
            float next = Mathf.Min(end, s + 4f);
            float mid = (s + next) * 0.5f;
            Vector3 center = route.SamplePosition(mid);
            Vector3 direction = route.SampleTangent(mid);
            float yaw = Mathf.Atan2(direction.X, direction.Z);
            float length = next - s + 0.25f;
            // The carriageway owns the visible crown. Keep the deck soffit below
            // it so chord panels cannot poke through curved or climbing sections.
            float edge = world.Def.Id == "hongkong" ? route.HalfWidthAt(mid)+.95f : 7.03f;
            bridge.Box(center + Vector3.Down * 0.68f, new(2*edge+1.54f, 1.12f, length), concrete, yaw);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 basePoint = center + direction.Cross(Vector3.Up) * (edge * side);
                bridge.Box(basePoint, new(0.8f, 0.38f, length), concrete, yaw);
                if (Mathf.RoundToInt((s - start) / 4f) % 7 == 0)
                    bridge.Cylinder(new Vector3(basePoint.X, 0, basePoint.Z), 0.76f, 0.9f, basePoint.Y - 0.8f, 16, concrete);
            }
        }
        bridge.Commit(world, $"HarbourViaduct_{start:0}", MeshBatch.VertexColorMaterial());
    }

    private static void BuildTunnel(RaceWorld world, float start, float end, string name)
    {
        var tunnel = new TunnelInfo
        {
            S0 = start, S1 = end, Theme = TrackTheme.City, Name = name,
            Clearance = TunnelHeight, HalfWidth = TunnelWidth,
        };
        world.Tunnels.Add(tunnel);
        var root = new Node3D { Name = $"HarbourTunnel_{world.Tunnels.Count}" };
        world.AddChild(root);
        var liner = MeshBatch.VertexColorMaterial(0.74f, 0.09f);
        var lamps = MeshBatch.EmissiveMaterial(new Color("#eef7ff"), 3.6f);
        Color tile = new("#a6b2b7"), ceiling = new("#38424a"), stripe = new("#f59a28"), curb = new("#59656a");
        TrackRoute route = world.Route;
        Vector3 At(float s, float offset, float y) => route.SamplePosition(s)
            + route.SampleTangent(s).Cross(Vector3.Up).Normalized() * offset + Vector3.Up * y;
        // Keep all portal frames and light fixtures outside checkpoint clearances.
        // Divide the two kilometre crossing into separately culled tube sections.
        for (float section = start; section < end; section += 192f)
        {
            var tube = new MeshBatch();
            var light = new MeshBatch();
            float stop = Mathf.Min(end, section + 192f);
            for (float s = section; s < stop; s += 4f)
            {
                float next = Mathf.Min(stop, s + 4f);
                void Panel(float x0, float y0, float x1, float y1, Color color)
                    => tube.Quad(At(s, x0, y0), At(next, x0, y0), At(next, x1, y1), At(s, x1, y1), color);
                Panel(-TunnelWidth, -0.15f, TunnelWidth, -0.15f, curb);
                Panel(-TunnelWidth, 12f, TunnelWidth, 12f, ceiling);
                for (int side = -1; side <= 1; side += 2)
                {
                    float wall = TunnelWidth * side;
                    Panel(wall, -0.15f, wall, 1.2f, curb);
                    Panel(wall, 1.2f, wall, 1.51f, stripe);
                    Panel(wall, 1.51f, wall, 9.7f, tile);
                    Panel(wall, 9.7f, wall, 12f, ceiling);
                    Panel(7f * side, 0.15f, wall, 0.15f, curb);
                    Panel(7f * side, -0.15f, 7f * side, 0.15f, curb);
                    float axis = side * 4.4f;
                    float lampEnd = Mathf.Lerp(s, next, 0.84f);
                    light.Quad(At(s, axis, 11.7f), At(lampEnd, axis, 11.7f),
                        At(lampEnd, axis + 0.32f, 11.7f), At(s, axis + 0.32f, 11.7f), Colors.White);
                }
                float yaw = Mathf.Atan2(route.SampleTangent(s).X, route.SampleTangent(s).Z);
                if (s == start || next == end)
                {
                    float portal = s == start ? s : next;
                    tube.Box(At(portal, 0, 12.25f), new(20.4f, 1.5f, 2f), curb, yaw);
                    foreach (int side in new[] { -1, 1 })
                        tube.Box(At(portal, side * 9.7f, 5.65f), new(1f, 12f, 2f), tile, yaw);
                }
                int step = Mathf.RoundToInt((s - start) / 4f);
                if (step % 6 != 0) continue;
                tube.Box(At(s, 0, 11.9f), new(18.4f, 0.18f, 0.4f), curb, yaw);
                root.AddChild(new OmniLight3D
                {
                    Position = At(s, 0, 9f), LightColor = new Color("#e1eefc"), LightEnergy = 2.8f,
                    OmniRange = 18.5f, ShadowEnabled = false, DistanceFadeEnabled = true,
                    DistanceFadeBegin = 135f, DistanceFadeLength = 38f,
                });
            }
            tube.Commit(root, "ImmersedTube", liner).VisibilityRangeEnd = 650f;
            light.Commit(root, "TunnelLights", lamps, false).VisibilityRangeEnd = 650f;
        }
        tunnel.Triangles = RuntimeAssets.CountTriangles(root);
    }

    private static void BuildFixtures(RaceWorld world)
    {
        var route = world.Route;
        var steel = MeshBatch.VertexColorMaterial(0.42f, 0.3f);
        var lights = MeshBatch.EmissiveMaterial(new Color("#ffefc9"), 1.8f);
        Color zinc = new("#818d94"), board = new("#192027"), yellow = new("#ffcd39");
        float nextSign = 0, nextPost = 0;
        int post = 0;
        int span = Mathf.RoundToInt(240 / route.Ds);
        for (int first = 0; first < route.Samples.Length; first += span)
        {
            var fittings = new MeshBatch();
            var lenses = new MeshBatch();
            int before = post, signs = 0;
            for (int i = first; i < Mathf.Min(first + span, route.Samples.Length); i++)
            {
                var point = route.Samples[i];
                float s = point.S;
                if (world.IsInsideTunnel(s) || (world.Def.Id=="hongkong" && HongKongCircuit.OnTunnelApproachOrInside(s))) continue;
                float yaw = Mathf.Atan2(point.Tan.X, point.Tan.Z);
                if (s >= nextPost)
                {
                    int side = ++post % 2 == 0 ? 1 : -1;
                    var foot = point.Pos + point.Right * (side * (world.Def.Id == "hongkong" ? route.HalfWidthAt(s)+1.35f : 7.45f)) + Vector3.Down * 0.27f;
                    fittings.Cylinder(foot, 0.14f, 0.075f, 8.7f, 8, zinc);
                    Vector3 arm = foot + Vector3.Up * 8.6f - point.Right * side * 0.85f;
                    fittings.Box(arm, new(1.9f, 0.11f, 0.12f), zinc, yaw);
                    lenses.Box(arm - point.Right * side * 0.8f, new(0.94f, 0.15f, 0.36f), Colors.White, yaw);
                    if (world.HarbourLighting != null && world.CurrentStyle.Night)
                        world.AddHarbourLamp(new OmniLight3D {
                            Position=arm-point.Right*side*1.6f, LightColor=new Color("#ffe2ad"), LightEnergy=3.1f,
                            OmniRange=21f, DistanceFadeEnabled=true, DistanceFadeBegin=62f, DistanceFadeLength=32f });
                    nextPost = s + 36;
                }
                if (s < nextSign) continue;
                float turn = (route.SampleTangent(s + 11) - route.SampleTangent(s - 11)).Dot(point.Right);
                if (Mathf.Abs(turn) < 0.20f) continue;
                Vector3 inward = point.Right * Mathf.Sign(turn);
                Vector3 center = point.Pos - inward * (world.Def.Id == "hongkong" ? route.HalfWidthAt(s)+1.45f : 7.35f) + Vector3.Up * 2.2f;
                fittings.Box(center + Vector3.Down * 1.28f, new(0.09f, 2.48f, 0.09f), zinc, yaw);
                fittings.Box(center, new(1.05f, 1.02f, 0.1f), yellow, yaw);
                fittings.Box(center - point.Tan * 0.065f, new(0.97f, 0.94f, 0.05f), board, yaw);
                Vector3 tip = center - point.Tan * 0.1f + inward * 0.38f;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 tail = tip - inward * 0.45f + Vector3.Up * (0.41f * side);
                    fittings.Quad(tip, tail, tail - inward * 0.29f, tip - inward * 0.29f, Colors.White, -point.Tan);
                }
                nextSign = s + (Mathf.Abs(turn) > 0.38f ? 9f : 15f);
                signs++;
            }
            if (signs > 0 || post > before) fittings.Commit(world, "HarbourSigns", steel).VisibilityRangeEnd = 590f;
            if (post > before) lenses.Commit(world, "HarbourLamps", lights, false).VisibilityRangeEnd = 590f;
        }
    }
}
