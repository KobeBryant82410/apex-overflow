using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using FileAccess = Godot.FileAccess;

namespace ApexOverflowNative;

/// <summary>
/// 高细节街屋原型运行时（APSF v1，由历史 Web 资产工作流导出并固化为原生二进制原型）。
/// 每套原型保留完整实体几何：橱窗货架、门框、招牌灯箱、雨棚、阳台、晾衣杆、
/// 盆栽、空调外机、女儿墙、屋顶水箱与机电管线；三个材质槽分别为实体 / 自发光 / 玻璃。
/// 通过 MultiMesh 批量铺设，并用逐实例颜色做日光下的墙面色调变化。
/// </summary>
public static class CityStreetfrontKit
{
    public static readonly string[] Variants =
    {
        "flagship_slate", "flagship_sand", "flagship_teal", "flagship_plaza",
        "flagship_crown", "flagship_indigo", "flagship_copper",
        "awning_brown", "awning_cream", "awning_brick",
        "izakaya_wood", "izakaya_brick", "izakaya_cream",
        "residential_grey", "residential_cream", "residential_sage", "residential_rose", "residential_blue",
        "residential_sand_tower", "residential_brick_tower", "residential_sage_tower",
        "market_slate", "market_brick", "market_ochre",
    };
    public const string AssetRoot = "res://assets/models/city_streets";

    private const uint Magic = 0x46535041; // "APSF" little-endian
    private const uint FormatVersion = 1;
    private const int HeaderBytes = 48;
    private const int SurfaceDescBytes = 24;
    private const int VertexBytes = 28;
    private const string ManifestFileName = "manifest.json";

    private static readonly object Gate = new();
    private static readonly Dictionary<int, Mesh> MeshCache = new();
    private static PrototypeSpec[] _prototypes = Array.Empty<PrototypeSpec>();
    private static Shader? _shader;
    private static ShaderMaterial? _solidMat;
    private static ShaderMaterial? _emissiveMat;
    private static ShaderMaterial? _glassMat;
    private static bool _loaded;
    private static long _totalTriangles;
    private static long _totalCompressedBytes;
    private static int _spawnSerial;

    public static bool IsReady
    {
        get
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static long TotalTriangles => _totalTriangles;

    private sealed class SurfaceSpec
    {
        public int Material { get; set; }
        public int VertexStart { get; set; }
        public int VertexCount { get; set; }
        public int IndexStart { get; set; }
        public int IndexCount { get; set; }
    }

    private sealed class PrototypeSpec
    {
        public string Variant { get; set; } = "";
        public string File { get; set; } = "";
        public int Triangles { get; set; }
        public int Vertices { get; set; }
        public int Indices { get; set; }
        public long BytesRaw { get; set; }
        public SurfaceSpec[] Surfaces { get; set; } = Array.Empty<SurfaceSpec>();
        public int Index { get; set; }
    }

    private sealed class ManifestDto
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public List<PrototypeSpec>? Prototypes { get; set; }
    }

    private struct SurfaceDesc
    {
        public uint Material;
        public uint VertexStart;
        public uint VertexCount;
        public uint IndexStart;
        public uint IndexCount;
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Gate)
        {
            if (_loaded) return;
            var sw = Stopwatch.StartNew();
            string manifestPath = $"{AssetRoot}/{ManifestFileName}";
            if (!FileAccess.FileExists(manifestPath))
                throw new FileNotFoundException($"CityStreetfrontKit manifest missing: {manifestPath}");
            byte[] manifestBytes = FileAccess.GetFileAsBytes(manifestPath)
                ?? throw new InvalidDataException($"CityStreetfrontKit manifest unreadable: {manifestPath}");
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            ManifestDto manifest = JsonSerializer.Deserialize<ManifestDto>(manifestBytes, options)
                ?? throw new InvalidDataException("CityStreetfrontKit manifest parse returned null");
            if (!string.Equals(manifest.Format, "APSF", StringComparison.Ordinal) || manifest.Version != FormatVersion)
                throw new InvalidDataException($"CityStreetfrontKit unsupported format={manifest.Format} version={manifest.Version}");
            if (manifest.Prototypes == null || manifest.Prototypes.Count != Variants.Length)
                throw new InvalidDataException($"CityStreetfrontKit expected {Variants.Length} prototypes, got {manifest.Prototypes?.Count ?? 0}");
            var list = new PrototypeSpec[Variants.Length];
            _totalTriangles = 0;
            _totalCompressedBytes = 0;
            foreach (PrototypeSpec p in manifest.Prototypes)
            {
                int index = Array.IndexOf(Variants, p.Variant);
                if (index < 0) throw new InvalidDataException($"CityStreetfrontKit unknown variant: {p.Variant}");
                if (p.Surfaces.Length != 3) throw new InvalidDataException($"CityStreetfrontKit {p.Variant}: expected 3 surfaces");
                p.Index = index;
                list[index] = p;
                _totalTriangles += p.Triangles;
                _totalCompressedBytes += p.BytesRaw;
            }
            _prototypes = list;
            _loaded = true;
            EnsureMaterials();
            GD.Print($"[CityStreetfrontKit] loaded prototypes={_prototypes.Length} variants={string.Join("/", Variants)} " +
                     $"totalTris={_totalTriangles} raw={_totalCompressedBytes / 1024.0:0}KiB manifest={sw.ElapsedMilliseconds}ms");
        }
    }

    private static PrototypeSpec Resolve(string variant)
    {
        EnsureLoaded();
        int index = Array.IndexOf(Variants, variant);
        if (index < 0) index = 1;
        return _prototypes[index];
    }

    public static int PrototypeTriangles(string variant) => Resolve(variant).Triangles;

    public static Mesh GetMesh(string variant)
    {
        PrototypeSpec spec = Resolve(variant);
        lock (Gate)
        {
            if (MeshCache.TryGetValue(spec.Index, out Mesh? existing)) return existing;
            Mesh mesh = ParsePrototype(spec);
            MeshCache[spec.Index] = mesh;
            return mesh;
        }
    }

    public static void Warmup()
    {
        EnsureLoaded();
        for (int i = 0; i < Variants.Length; i++) GetMesh(Variants[i]);
    }

    /// <summary>日光模式下实体材质提亮系数、发光强度与窗玻璃反射强度。</summary>
    public static void SetDaylight(float wallGain, float emissiveGain, float glassGain, float saturation = 0.80f, float gamma = 0.52f)
    {
        EnsureLoaded();
        if (_solidMat == null || _emissiveMat == null || _glassMat == null) return;
        _solidMat.SetShaderParameter("wall_gain", Mathf.Max(0.2f, wallGain));
        _solidMat.SetShaderParameter("saturation", Mathf.Clamp(saturation, 0.2f, 1.2f));
        _solidMat.SetShaderParameter("day_gamma", Mathf.Clamp(gamma, 0.25f, 1.0f));
        _emissiveMat.SetShaderParameter("emissive_gain", Mathf.Max(0f, emissiveGain));
        _glassMat.SetShaderParameter("glass_gain", Mathf.Max(0.1f, glassGain));
    }

    public readonly record struct InstanceSpec(Transform3D Transform, Color Tint);

    /// <summary>
    /// 将一批同款街屋实例合批为一个 MultiMeshInstance3D；逐实例颜色用于墙面色调变化。
    /// </summary>
    public static MultiMeshInstance3D CreateBatch(string variant, IReadOnlyList<InstanceSpec> instances, Node parent,
        string name, float visibilityEnd = 0f, bool castShadow = true)
    {
        ArgumentNullException.ThrowIfNull(parent);
        Mesh mesh = GetMesh(variant);
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = instances.Count,
        };
        Aabb bounds = new();
        bool hasBounds = false;
        for (int i = 0; i < instances.Count; i++)
        {
            InstanceSpec inst = instances[i];
            mm.SetInstanceTransform(i, inst.Transform);
            mm.SetInstanceColor(i, inst.Tint);
            var mi = new MeshInstance3D { Mesh = mesh, Transform = inst.Transform };
            Aabb local = mesh.GetAabb();
            Aabb transformed = mi.Transform * local;
            mi.Free();
            bounds = hasBounds ? bounds.Merge(transformed) : transformed;
            hasBounds = true;
        }
        var node = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        if (hasBounds)
        {
            bounds = bounds.Grow(3f);
            node.CustomAabb = bounds;
        }
        if (visibilityEnd > 0f)
        {
            node.VisibilityRangeEnd = visibilityEnd;
            node.VisibilityRangeEndMargin = 48f;
        }
        parent.AddChild(node);
        return node;
    }

    public static MeshInstance3D CreateInstance(string variant, Vector3 basePos, float width, float height, float depth,
        float yaw, Color tint, Node parent, bool castShadow = true)
    {
        ArgumentNullException.ThrowIfNull(parent);
        Mesh mesh = GetMesh(variant);
        var mi = new MeshInstance3D
        {
            Name = $"Streetfront_{variant}_{++_spawnSerial}",
            Mesh = mesh,
            Position = basePos,
            Rotation = new Vector3(0f, yaw, 0f),
            Scale = new Vector3(Mathf.Max(0.01f, width), Mathf.Max(0.01f, height), Mathf.Max(0.01f, depth)),
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        return mi;
    }

    public static string RunProbe()
    {
        EnsureLoaded();
        var failures = new List<string>();
        long tris = 0;
        for (int i = 0; i < Variants.Length; i++)
        {
            string v = Variants[i];
            try
            {
                Mesh mesh = GetMesh(v);
                if (mesh.GetSurfaceCount() != 3) failures.Add($"{v}:surfaces={mesh.GetSurfaceCount()}");
                Aabb aabb = mesh.GetAabb();
                if (aabb.Size.Y < 0.7f || aabb.Size.X < 0.9f) failures.Add($"{v}:aabb");
                int meshTris = 0;
                for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    Godot.Collections.Array arrays = mesh.SurfaceGetArrays(s);
                    var idx = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                    meshTris += idx.Length / 3;
                }
                if (meshTris != PrototypeTriangles(v)) failures.Add($"{v}:tris={meshTris}/{PrototypeTriangles(v)}");
                tris += meshTris;
            }
            catch (Exception ex)
            {
                failures.Add($"{v}:{ex.Message}");
            }
        }
        return $"STREETFRONT_PROBE variants={Variants.Length} meshes={MeshCache.Count} tris={tris} " +
               $"{(failures.Count == 0 ? "PASS" : "FAIL " + string.Join(",", failures))}";
    }

    private static Mesh ParsePrototype(PrototypeSpec spec)
    {
        var sw = Stopwatch.StartNew();
        string resPath = $"{AssetRoot}/{spec.File}";
        if (!FileAccess.FileExists(resPath))
            throw new FileNotFoundException($"CityStreetfrontKit asset missing: {resPath}");
        byte[] compressed = FileAccess.GetFileAsBytes(resPath)
            ?? throw new InvalidDataException($"CityStreetfrontKit unreadable asset: {resPath}");
        byte[] raw;
        using (var input = new MemoryStream(compressed, writable: false))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
        using (var output = new MemoryStream(Math.Max(spec.BytesRaw > 0 ? (int)spec.BytesRaw : 1024, 1024)))
        {
            gzip.CopyTo(output);
            raw = output.ToArray();
        }
        if (raw.Length < HeaderBytes)
            throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: truncated header");
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4, 4));
        uint surfaceCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(8, 4));
        int vertexCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12, 4)));
        int indexCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(16, 4)));
        if (magic != Magic || version != FormatVersion || surfaceCount != 3)
            throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: bad header 0x{magic:X8}/v{version}/s{surfaceCount}");
        if (vertexCount != spec.Vertices || indexCount != spec.Indices)
            throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: count mismatch v{vertexCount}/{spec.Vertices} i{indexCount}/{spec.Indices}");
        int expectedRaw = checked(HeaderBytes + SurfaceDescBytes * 3 + VertexBytes * vertexCount + indexCount * 4);
        if (raw.Length != expectedRaw || raw.Length != spec.BytesRaw)
            throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: byte size mismatch raw={raw.Length} expected={expectedRaw}");

        var descs = new SurfaceDesc[3];
        int descCursor = HeaderBytes;
        for (int s = 0; s < 3; s++)
        {
            descs[s] = new SurfaceDesc
            {
                Material = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor, 4)),
                VertexStart = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 4, 4)),
                VertexCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 8, 4)),
                IndexStart = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 12, 4)),
                IndexCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 16, 4)),
            };
            descCursor += SurfaceDescBytes;
        }

        int cursor = HeaderBytes + SurfaceDescBytes * 3;
        int posOffset = cursor; cursor += checked(vertexCount * 12);
        int normalOffset = cursor; cursor += checked(vertexCount * 4);
        int colorOffset = cursor; cursor += checked(vertexCount * 4);
        int uvOffset = cursor; cursor += checked(vertexCount * 8);
        int indexOffset = cursor; cursor += checked(indexCount * 4);
        if (cursor != raw.Length)
            throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: layout mismatch {cursor}!={raw.Length}");
        ReadOnlySpan<float> positions = MemoryMarshal.Cast<byte, float>(raw.AsSpan(posOffset, vertexCount * 12));
        ReadOnlySpan<float> uvs = MemoryMarshal.Cast<byte, float>(raw.AsSpan(uvOffset, vertexCount * 8));
        ReadOnlySpan<uint> indices = MemoryMarshal.Cast<byte, uint>(raw.AsSpan(indexOffset, indexCount * 4));

        var mesh = new ArrayMesh { ResourceName = $"Streetfront_{spec.Variant}_{spec.Triangles}" };
        for (int s = 0; s < descs.Length; s++)
        {
            SurfaceDesc desc = descs[s];
            int vCount = checked((int)desc.VertexCount);
            int iCount = checked((int)desc.IndexCount);
            int vStart = checked((int)desc.VertexStart);
            int iStart = checked((int)desc.IndexStart);
            if (vCount <= 0 || iCount <= 0 || iCount % 3 != 0 || vStart < 0 || vStart + vCount > vertexCount ||
                iStart < 0 || iStart + iCount > indexCount)
                throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: bad surface range {s}");
            var vertices = new Vector3[vCount];
            var normals = new Vector3[vCount];
            var colors = new Color[vCount];
            var texUvs = new Vector2[vCount];
            var localIndices = new int[iCount];
            for (int i = 0; i < vCount; i++)
            {
                int gv = vStart + i;
                vertices[i] = new Vector3(positions[gv * 3], positions[gv * 3 + 1], positions[gv * 3 + 2]);
                int nb = gv * 4;
                float nx = (sbyte)raw[normalOffset + nb] / 127f;
                float ny = (sbyte)raw[normalOffset + nb + 1] / 127f;
                float nz = (sbyte)raw[normalOffset + nb + 2] / 127f;
                float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                float inv = len > 1e-6f ? 1f / len : 0f;
                normals[i] = new Vector3(nx * inv, ny * inv, nz * inv);
                colors[i] = new Color(
                    raw[colorOffset + nb] / 255f,
                    raw[colorOffset + nb + 1] / 255f,
                    raw[colorOffset + nb + 2] / 255f,
                    1f);
                texUvs[i] = new Vector2(uvs[gv * 2], uvs[gv * 2 + 1]);
            }
            for (int i = 0; i < iCount; i++)
            {
                uint rawIndex = indices[iStart + i];
                if (rawIndex < (uint)vStart || rawIndex >= (uint)(vStart + vCount))
                    throw new InvalidDataException($"CityStreetfrontKit {spec.Variant}: index out of range");
                localIndices[i] = (int)rawIndex - vStart;
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Color] = colors;
            arrays[(int)Mesh.ArrayType.TexUV] = texUvs;
            arrays[(int)Mesh.ArrayType.Index] = localIndices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            int materialIndex = desc.Material switch { 1 => 1, 2 => 2, _ => 0 };
            Material material = materialIndex switch
            {
                1 => _emissiveMat ?? throw new InvalidOperationException("CityStreetfrontKit emissive material missing"),
                2 => _glassMat ?? throw new InvalidOperationException("CityStreetfrontKit glass material missing"),
                _ => _solidMat ?? throw new InvalidOperationException("CityStreetfrontKit solid material missing"),
            };
            mesh.SurfaceSetMaterial(s, material);
            mesh.SurfaceSetName(s, materialIndex switch { 1 => "EmissiveShopSigns", 2 => "GlassWindows", _ => "SolidArchitecture" });
        }
        GD.Print($"[CityStreetfrontKit] mesh {spec.Variant} tris={spec.Triangles} verts={spec.Vertices} " +
                 $"raw={raw.Length / 1024.0:0.0}KiB gz={compressed.Length / 1024.0:0.0}KiB parse={sw.ElapsedMilliseconds}ms");
        return mesh;
    }

    private static void EnsureMaterials()
    {
        if (_shader != null) return;
        _shader = new Shader { Code = StreetShaderCode };
        _solidMat = new ShaderMaterial { Shader = _shader, ResourceName = "StreetfrontSolid" };
        _solidMat.SetShaderParameter("material_kind", 0);
        _solidMat.SetShaderParameter("wall_gain", 1.06f);
        _solidMat.SetShaderParameter("saturation", 0.80f);
        _solidMat.SetShaderParameter("day_gamma", 0.52f);
        _emissiveMat = new ShaderMaterial { Shader = _shader, ResourceName = "StreetfrontEmissive" };
        _emissiveMat.SetShaderParameter("material_kind", 1);
        _emissiveMat.SetShaderParameter("emissive_gain", 0.42f);
        _glassMat = new ShaderMaterial { Shader = _shader, ResourceName = "StreetfrontGlass" };
        _glassMat.SetShaderParameter("material_kind", 2);
        _glassMat.SetShaderParameter("glass_gain", 0.72f);
    }

    private const string StreetShaderCode = """
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform int material_kind = 0;
uniform float day_gamma = 0.52;
uniform float wall_gain = 1.06;
uniform float saturation = 0.80;
uniform float emissive_gain = 0.42;
uniform float glass_gain = 0.72;

varying vec3 v_col;
varying vec3 v_world;

float sf_hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void vertex() {
	v_col = COLOR.rgb;
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 col = max(v_col, vec3(0.0));
	if (material_kind == 0) {
		// 原始配色是夜景线性色；日光下用 gamma 提升中间调并保留线脚/金属/木作的层次。
		vec3 lifted = pow(col, vec3(day_gamma));
		float l = dot(lifted, vec3(0.2126, 0.7152, 0.0722));
		lifted = mix(vec3(l), lifted, saturation);
		float grain = sf_hash(floor(v_world.xz * 1.7) + floor(v_world.y * 0.9));
		float streak = sf_hash(vec2(floor(v_world.x * 0.9 + v_world.z * 0.7), floor(v_world.y * 0.16)));
		lifted *= 0.93 + 0.09 * grain + 0.05 * streak;
		ALBEDO = lifted * wall_gain;
		ROUGHNESS = 0.80 + 0.08 * grain;
		METALLIC = 0.03;
		SPECULAR = 0.42;
	} else if (material_kind == 1) {
		vec3 glow = pow(col, vec3(1.05));
		ALBEDO = glow * 0.22;
		EMISSION = glow * emissive_gain;
		ROUGHNESS = 0.52;
		METALLIC = 0.0;
		SPECULAR = 0.30;
	} else {
		vec3 glass = pow(col, vec3(0.78)) * glass_gain;
		ALBEDO = glass;
		EMISSION = glass * 0.10;
		ROUGHNESS = 0.08;
		METALLIC = 0.52;
		SPECULAR = 0.82;
	}
}
""";
}
