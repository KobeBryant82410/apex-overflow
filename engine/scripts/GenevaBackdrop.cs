using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

internal static class GenevaBackdrop
{
    private const string DataPath = "res://assets/models/geneva/surroundings.bin";

    // Compress distance along the viewing ray, preserving the bearing and elevation
    // of each surveyed ridge. Even Mont Blanc fits inside the 16 km race camera.
    private const string TerrainShader = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert, specular_disabled;
        varying float altitude;
        varying float steepness;
        varying vec2 location;

        void vertex() {
            altitude = VERTEX.y + 367.0;
            steepness = 1.0 - NORMAL.y;
            location = VERTEX.xz;
            vec3 ray = VERTEX - CAMERA_POSITION_WORLD;
            float radius = max(1.0, length(ray));
            float extra = max(0.0, radius - 3500.0);
            float compressed = min(radius, 3500.0) + extra / (1.0 + extra / 10500.0);
            VERTEX = CAMERA_POSITION_WORLD + ray * (compressed / radius);
        }

        void fragment() {
            float variation = sin(location.x * 0.006 + sin(location.y * 0.003))
                            * cos(location.y * 0.008 - sin(location.x * 0.005));
            float alpine = smoothstep(1350.0, 2250.0, altitude + variation * 135.0);
            float cliff = smoothstep(0.07, 0.33, steepness);
            float snow = smoothstep(2310.0, 2950.0, altitude + variation * 180.0 - cliff * 550.0);
            vec3 forest = mix(vec3(0.055, 0.125, 0.098), vec3(0.115, 0.185, 0.143), 0.5 + variation * 0.5);
            vec3 rock = vec3(0.235, 0.265, 0.288) * (1.0 + variation * 0.14);
            ALBEDO = mix(mix(forest, rock, max(cliff, alpine)), vec3(0.82, 0.89, 0.95), snow);
            ROUGHNESS = 1.0;
        }
        """;

    public static void Build(RaceWorld world, string path = DataPath)
    {
        if (!RuntimeAssets.Exists(path))
        {
            GD.PushWarning("Missing Geneva swissALTIRegio backdrop: " + path);
            return;
        }
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(path)));
        var material = new ShaderMaterial { Shader = new Shader { Code = TerrainShader } };
        int triangles = AddGrid(world, reader, material, false);
        triangles += AddGrid(world, reader, material, true);
        GD.Print($"[{world.Def.Layout}] swissALTIRegio triangles={triangles} extent=90.75km");
    }

    private static int AddGrid(RaceWorld world, BinaryReader reader, Material material, bool far)
    {
        if (new string(reader.ReadChars(4)) != "ZTR1") throw new InvalidDataException("Geneva DEM format");
        int columns = reader.ReadUInt16(), rows = reader.ReadUInt16();
        float step = reader.ReadSingle(), x0 = reader.ReadSingle(), z0 = reader.ReadSingle();
        float scale = reader.ReadSingle();
        var center = world.Def.Id == "zurich" ? Vector2.Zero : new Vector2(300,-900);
        float halfZ = world.Def.Id == "zurich" ? 2000 : 2400;
        var positions = new Vector3[columns * rows];
        var normals = new Vector3[positions.Length];
        var indices = new List<int>(6 * (columns - 1) * (rows - 1));
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < columns; i++)
        {
            float x = x0 + i * step, z = z0 + j * step;
            float height = reader.ReadInt16() * scale;
            float dx = MathF.Abs(x - center.X), dz = MathF.Abs(z - center.Y);
            float radius = MathF.Sqrt(dx * dx + dz * dz);
            // Curvature and atmospheric refraction lower distant ridgelines.
            height -= 0.87f * radius * radius / (2f * 6371000f);
            if (far)
            {
                // Drop the first row below the 50 m grid to conceal the resolution seam.
                if (MathF.Max(dx, dz) < 12100f) height -= 650f;
            }
            else
            {
                // Blend into the level city apron outside the 4 x 4.8 km racing district.
                float edge = MathF.Max(dx - 2000f, dz - halfZ);
                height = Mathf.Lerp(-4f, height, Mathf.SmoothStep(0f, 600f, edge));
            }
            positions[j * columns + i] = new Vector3(x, 5f + height, z);
        }

        for (int j = 0; j < rows; j++)
        for (int i = 0; i < columns; i++)
        {
            int a = j * columns + i;
            float riseX = positions[i == 0 ? a : a - 1].Y - positions[i == columns - 1 ? a : a + 1].Y;
            float riseZ = positions[j == 0 ? a : a - columns].Y - positions[j == rows - 1 ? a : a + columns].Y;
            normals[a] = new Vector3(riseX, 2f * step, riseZ).Normalized();
            if (i == columns - 1 || j == rows - 1) continue;
            float dx = MathF.Abs(positions[a].X + step * 0.5f - center.X);
            float dz = MathF.Abs(positions[a].Z + step * 0.5f - center.Y);
            if (far ? MathF.Max(dx, dz) < 12100f - step : dx < 2000f && dz < halfZ) continue;
            int b = a + columns;
            indices.Add(a); indices.Add(a + 1); indices.Add(b);
            indices.Add(b); indices.Add(a + 1); indices.Add(b + 1);
        }
        // Tile real foothill geometry so frustum culling and the 1.8 km scene audit
        // see local ridges, not a single landscape-sized bounding box.
        if (!far)
        {
            int stride = Math.Max(1,(int)(700f/step));
            var tiles = new Dictionary<(int x,int z),List<int>>();
            for (int k=0;k<indices.Count;k+=6)
            {
                int a=indices[k];
                var key=((a%columns)/stride,(a/columns)/stride);
                if (!tiles.TryGetValue(key,out var list)) tiles[key]=list=new();
                for(int t=0;t<6;t++) list.Add(indices[k+t]);
            }
            // Hold the optional native arguments alive across the full upload loop.
            var blendShapes = new Godot.Collections.Array<Godot.Collections.Array>();
            using var lods = new Godot.Collections.Dictionary();
            using var tile = new Godot.Collections.Array();
            tile.Resize((int)Mesh.ArrayType.Max);
            foreach(var (cell,faces) in tiles)
            {
                var vertices=new List<Vector3>(); var directions=new List<Vector3>();
                var remap=new Dictionary<int,int>();
                for(int k=0;k<faces.Count;k++)
                {
                    int source=faces[k];
                    if(!remap.TryGetValue(source,out int target))
                    {
                        remap[source]=target=vertices.Count;
                        vertices.Add(positions[source]); directions.Add(normals[source]);
                    }
                    faces[k]=target;
                }
                tile[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
                tile[(int)Mesh.ArrayType.Normal] = directions.ToArray();
                tile[(int)Mesh.ArrayType.Index] = faces.ToArray();
                var patch = new ArrayMesh();
                patch.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, tile, blendShapes, lods);
                world.AddChild(new MeshInstance3D {Name=$"GenevaFoothills_{cell.x}_{cell.z}", Mesh=patch,
                    MaterialOverride=material,CastShadow=GeometryInstance3D.ShadowCastingSetting.Off,IgnoreOcclusionCulling=true});
            }
            GC.KeepAlive(blendShapes);
            return indices.Count/3;
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        world.AddChild(new MeshInstance3D
        {
            Name = far ? "GenevaAlps" : "GenevaFoothills",
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            IgnoreOcclusionCulling = true,
        });
        return indices.Count / 3;
    }
}
