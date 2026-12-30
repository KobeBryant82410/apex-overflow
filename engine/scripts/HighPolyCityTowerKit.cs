using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ApexOverflowNative;

/// <summary>
/// Native high-poly city tower runtime for the APCT v1 binary kit exported by the
/// legacy Web asset pipeline and frozen into native prototypes. Every prototype keeps its complete mesh:
/// far >= 100,000 triangles and near >= 300,000 triangles, with no decimation.
/// </summary>
public static class HighPolyCityTowerKit
{
    public const int ProfileCount = 8;
    public const int FarTargetTriangles = 100_000;
    public const int NearTargetTriangles = 300_000;
    public const string AssetRoot = "res://assets/models/city_towers";

    public static readonly string[] Profiles =
    {
        "tall", "mid", "low", "terraces", "cantilever", "slab", "twin", "spire",
    };
    public static readonly string[] Archetypes = Profiles;

    private const uint Magic = 0x54435041; // "APCT" little-endian
    private const uint FormatVersion = 1;
    private const int HeaderBytes = 48;
    private const int SurfaceDescBytes = 24;
    private const int VertexDataBytes = 38;
    private const string ManifestFileName = "manifest.json";

    private static readonly object Gate = new();
    private static readonly Dictionary<int, Mesh> MeshCache = new();
    private static PrototypeSpec[] _prototypes = Array.Empty<PrototypeSpec>();
    private static PrototypeSpec?[,] _lookup = new PrototypeSpec?[ProfileCount, 2];
    private static Shader? _shader;
    private static ShaderMaterial? _facadeMaterial;
    private static ShaderMaterial? _roofMaterial;
    private static bool _loaded;
    private static bool _loadFailed;
    private static string _loadError = "";
    private static long _manifestLoadMs;
    private static long _totalParseMs;
    private static int _spawnSerial;
    private static int _farMinTriangles;
    private static int _farMaxTriangles;
    private static int _nearMinTriangles;
    private static int _nearMaxTriangles;
    private static long _totalCompressedBytes;
    private static long _totalRawBytes;

    public static bool IsLoaded => _loaded;

    public static bool IsReady
    {
        get
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static string StatsSummary
    {
        get
        {
            EnsureLoaded();
            return
                $"[HighPolyCityTowerKit] prototypes={_prototypes.Length} profiles={ProfileCount} " +
                $"far={_farMinTriangles}..{_farMaxTriangles} tris near={_nearMinTriangles}..{_nearMaxTriangles} tris " +
                $"cachedMeshes={MeshCache.Count}/16 compressed={_totalCompressedBytes / 1048576.0:0.0}MiB " +
                $"manifest={_manifestLoadMs}ms parse={_totalParseMs}ms";
        }
    }

    private sealed class SurfaceSpec
    {
        public int Material { get; set; }
        public int VertexStart { get; set; }
        public int VertexCount { get; set; }
        public int IndexStart { get; set; }
        public int IndexCount { get; set; }
        public int Triangles { get; set; }
    }

    private sealed class PrototypeSpec
    {
        public string Profile { get; set; } = "";
        public string Detail { get; set; } = "";
        public string File { get; set; } = "";
        public int Triangles { get; set; }
        public int Vertices { get; set; }
        public int Indices { get; set; }
        public long BytesRaw { get; set; }
        public long BytesCompressed { get; set; }
        public float[] BoundsMin { get; set; } = Array.Empty<float>();
        public float[] BoundsMax { get; set; } = Array.Empty<float>();
        public SurfaceSpec[] Surfaces { get; set; } = Array.Empty<SurfaceSpec>();
        public int ProfileIndex { get; set; }
        public bool Near => Detail == "near";
        public int CacheKey => ProfileIndex * 2 + (Near ? 1 : 0);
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
        public uint Flags;
    }

    public static void EnsureLoaded()
    {
        if (!TryEnsureLoaded())
            throw new InvalidOperationException($"HighPolyCityTowerKit failed to load: {_loadError}");
    }

    public static bool TryEnsureLoaded()
    {
        if (_loaded) return true;
        lock (Gate)
        {
            if (_loaded) return true;
            if (_loadFailed) return false;
            try
            {
                if (!BitConverter.IsLittleEndian)
                    throw new PlatformNotSupportedException("HighPolyCityTowerKit APCT v1 currently requires a little-endian runtime.");

                var sw = Stopwatch.StartNew();
                string manifestPath = $"{AssetRoot}/{ManifestFileName}";
                if (!RuntimeAssets.Exists(manifestPath))
                    throw new FileNotFoundException($"HighPolyCityTowerKit manifest missing: {manifestPath}");
                byte[] manifestBytes = RuntimeAssets.GetBytes(manifestPath);
                if (manifestBytes == null || manifestBytes.Length == 0)
                    throw new InvalidDataException($"HighPolyCityTowerKit manifest is empty: {manifestPath}");

                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                ManifestDto manifest = JsonSerializer.Deserialize<ManifestDto>(manifestBytes, options)
                    ?? throw new InvalidDataException("HighPolyCityTowerKit manifest parse returned null");
                if (!string.Equals(manifest.Format, "APCT", StringComparison.Ordinal) || manifest.Version != FormatVersion)
                    throw new InvalidDataException($"HighPolyCityTowerKit unsupported manifest format={manifest.Format} version={manifest.Version}");
                if (manifest.Prototypes == null || manifest.Prototypes.Count != ProfileCount * 2)
                    throw new InvalidDataException($"HighPolyCityTowerKit expected 16 prototypes, got {manifest.Prototypes?.Count ?? 0}");

                var list = new List<PrototypeSpec>(manifest.Prototypes.Count);
                _lookup = new PrototypeSpec?[ProfileCount, 2];
                _farMinTriangles = int.MaxValue;
                _nearMinTriangles = int.MaxValue;
                _farMaxTriangles = 0;
                _nearMaxTriangles = 0;
                _totalCompressedBytes = 0;
                _totalRawBytes = 0;

                foreach (PrototypeSpec p in manifest.Prototypes)
                {
                    int profileIndex = Array.IndexOf(Profiles, p.Profile);
                    if (profileIndex < 0)
                        throw new InvalidDataException($"HighPolyCityTowerKit unknown profile in manifest: {p.Profile}");
                    int detailIndex = p.Detail switch { "far" => 0, "near" => 1, _ => -1 };
                    if (detailIndex < 0 || _lookup[profileIndex, detailIndex] != null)
                        throw new InvalidDataException($"HighPolyCityTowerKit invalid/duplicate detail: {p.Profile}/{p.Detail}");
                    if (p.Surfaces.Length != 2)
                        throw new InvalidDataException($"HighPolyCityTowerKit {p.Profile}/{p.Detail} expected 2 surfaces, got {p.Surfaces.Length}");
                    int target = detailIndex == 0 ? FarTargetTriangles : NearTargetTriangles;
                    if (p.Triangles < target)
                        throw new InvalidDataException($"HighPolyCityTowerKit {p.Profile}/{p.Detail} has {p.Triangles} tris, below {target}");
                    if (string.IsNullOrWhiteSpace(p.File) || !p.File.EndsWith(".ctw.gz", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"HighPolyCityTowerKit invalid asset filename for {p.Profile}/{p.Detail}");

                    p.ProfileIndex = profileIndex;
                    _lookup[profileIndex, detailIndex] = p;
                    list.Add(p);
                    _totalCompressedBytes += p.BytesCompressed;
                    _totalRawBytes += p.BytesRaw;
                    if (detailIndex == 0)
                    {
                        _farMinTriangles = Math.Min(_farMinTriangles, p.Triangles);
                        _farMaxTriangles = Math.Max(_farMaxTriangles, p.Triangles);
                    }
                    else
                    {
                        _nearMinTriangles = Math.Min(_nearMinTriangles, p.Triangles);
                        _nearMaxTriangles = Math.Max(_nearMaxTriangles, p.Triangles);
                    }
                }
                _prototypes = list.ToArray();
                _manifestLoadMs = sw.ElapsedMilliseconds;
                _loaded = true;
                EnsureMaterials();
                GD.Print($"[HighPolyCityTowerKit] loaded manifest prototypes={_prototypes.Length} far={_farMinTriangles}..{_farMaxTriangles} near={_nearMinTriangles}..{_nearMaxTriangles} tris compressed={_totalCompressedBytes / 1048576.0:0.0}MiB raw={_totalRawBytes / 1048576.0:0.0}MiB manifest={_manifestLoadMs}ms");
                return true;
            }
            catch (Exception ex)
            {
                _loadFailed = true;
                _loadError = ex.Message;
                GD.PushError($"[HighPolyCityTowerKit] load failed: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Preloads every far prototype. Near meshes stay lazy unless includeNear is true.
    /// </summary>
    public static void Warmup(bool includeNear = false)
    {
        EnsureLoaded();
        var sw = Stopwatch.StartNew();
        int before = MeshCache.Count;
        for (int pi = 0; pi < ProfileCount; pi++)
        {
            GetMesh(pi, false);
            if (includeNear) GetMesh(pi, true);
        }
        GD.Print($"[HighPolyCityTowerKit] warmup includeNear={includeNear} meshes+={MeshCache.Count - before} elapsed={sw.ElapsedMilliseconds}ms {StatsSummary}");
    }

    public static void WarmupAll() => Warmup(true);

    public static int PrototypeTriangles(string profile, bool near)
    {
        PrototypeSpec spec = Resolve(profile, near);
        return spec.Triangles;
    }

    public static int PrototypeVertices(string profile, bool near)
    {
        PrototypeSpec spec = Resolve(profile, near);
        return spec.Vertices;
    }

    public static Mesh GetMesh(string profile, bool near)
    {
        PrototypeSpec spec = Resolve(profile, near);
        return GetMesh(spec.ProfileIndex, near);
    }

    private static Mesh GetMesh(int profileIndex, bool near)
    {
        EnsureLoaded();
        int key = profileIndex * 2 + (near ? 1 : 0);
        lock (Gate)
        {
            if (MeshCache.TryGetValue(key, out Mesh? existing)) return existing;
            PrototypeSpec spec = _lookup[profileIndex, near ? 1 : 0]
                ?? throw new KeyNotFoundException($"HighPolyCityTowerKit missing prototype {Profiles[profileIndex]}/{(near ? "near" : "far")}");
            Mesh mesh = ParsePrototype(spec);
            MeshCache[key] = mesh;
            return mesh;
        }
    }

    /// <summary>
    /// Creates one tower instance sharing the cached high-poly ArrayMesh and materials.
    /// The source mesh is normalized to x/z [-0.5, 0.5], y [0, 1]; w/h/d scale it
    /// without reducing any triangles.
    /// </summary>
    public static MeshInstance3D? CreateTower(string profile, bool near, Vector3 basePos, float w, float h, float d,
        float yaw, Node parent, bool castShadow = true)
    {
        ArgumentNullException.ThrowIfNull(parent);
        Mesh mesh = GetMesh(profile, near);
        var mi = new MeshInstance3D
        {
            Name = $"HighPolyTower_{NormalizeProfile(profile)}_{(near ? "near" : "far")}_{++_spawnSerial}",
            Mesh = mesh,
            Position = basePos,
            Rotation = new Vector3(0f, yaw, 0f),
            Scale = new Vector3(Mathf.Max(0.01f, w), Mathf.Max(0.01f, h), Mathf.Max(0.01f, d)),
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        return mi;
    }

    public static void SetFacadeLighting(float litRatio, float windowIntensity, float neonIntensity)
    {
        EnsureLoaded();
        if (_facadeMaterial == null) return;
        _facadeMaterial.SetShaderParameter("day_mode", 0.0f);
        _facadeMaterial.SetShaderParameter("lit_ratio", Mathf.Clamp(litRatio, 0.04f, 0.92f));
        _facadeMaterial.SetShaderParameter("window_intensity", Mathf.Max(0f, windowIntensity));
        _facadeMaterial.SetShaderParameter("neon_intensity", Mathf.Max(0f, neonIntensity));
    }

    /// <summary>
    /// 城市方案预览使用的日光立面模式：保留高模窗格、金属肋条和屋面细节，
    /// 但改用天空反射与克制的室内暖光，不启用赛博霓虹描边。
    /// </summary>
    public static void SetDaylightMode(bool enabled, Color? wallTint = null, Color? glassTint = null, float emission = 0.22f)
    {
        if (!TryEnsureLoaded()) return;
        if (_facadeMaterial == null) return;
        Color wall = wallTint ?? new Color("#d8d0c2");
        Color glass = glassTint ?? new Color("#9ebcd4");
        _facadeMaterial.SetShaderParameter("day_mode", enabled ? 1f : 0f);
        _facadeMaterial.SetShaderParameter("day_wall_tint", new Vector3(wall.R, wall.G, wall.B));
        _facadeMaterial.SetShaderParameter("day_glass_tint", new Vector3(glass.R, glass.G, glass.B));
        _facadeMaterial.SetShaderParameter("day_emission", Mathf.Max(0f, emission));
        if (enabled)
        {
            _facadeMaterial.SetShaderParameter("lit_ratio", 0.20f);
            _facadeMaterial.SetShaderParameter("window_intensity", 0.0f);
            _facadeMaterial.SetShaderParameter("neon_intensity", 0.0f);
        }
    }

    /// <summary>
    /// Loads and validates all 16 meshes (far and near unless includeNear=false).
    /// Returns a compact PASS/FAIL report suitable for NativeSelfTest.
    /// </summary>
    public static string RunProbe(bool includeNear = true)
    {
        EnsureLoaded();
        var failures = new List<string>();
        int loaded = 0;
        long totalSurfaceTriangles = 0;
        ulong formatFailures = 0;
        for (int pi = 0; pi < ProfileCount; pi++)
        {
            for (int di = 0; di < 2; di++)
            {
                if (di == 1 && !includeNear) continue;
                PrototypeSpec spec = _lookup[pi, di]
                    ?? throw new InvalidOperationException($"missing probe prototype {Profiles[pi]}/{di}");
                Mesh mesh = GetMesh(pi, di == 1);
                loaded++;
                if (mesh is not ArrayMesh am)
                {
                    failures.Add($"{spec.Profile}/{spec.Detail}:not-ArrayMesh");
                    continue;
                }
                if (am.GetSurfaceCount() != 2)
                    failures.Add($"{spec.Profile}/{spec.Detail}:surfaces={am.GetSurfaceCount()}");
                int meshTris = 0;
                for (int s = 0; s < am.GetSurfaceCount(); s++)
                {
                    int indexLen = am.SurfaceGetArrayIndexLen(s);
                    meshTris += indexLen / 3;
                    ulong fmt = (ulong)am.SurfaceGetFormat(s);
                    ulong channel = (fmt >> (int)Mesh.ArrayFormat.FormatCustom0Shift) & (ulong)Mesh.ArrayFormat.FormatCustomMask;
                    if (channel != (ulong)Mesh.ArrayCustomFormat.RgbaFloat)
                    {
                        formatFailures++;
                        failures.Add($"{spec.Profile}/{spec.Detail}:s{s}-custom0={channel}");
                    }
                    if (am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles)
                        failures.Add($"{spec.Profile}/{spec.Detail}:s{s}-not-triangles");
                }
                if (meshTris != spec.Triangles)
                    failures.Add($"{spec.Profile}/{spec.Detail}:tris={meshTris}!={spec.Triangles}");
                totalSurfaceTriangles += meshTris;
                Aabb aabb = am.GetAabb();
                Vector3 expectMin = new(-0.5f, 0f, -0.5f);
                Vector3 expectMax = new(0.5f, 1f, 0.5f);
                if (aabb.Position.DistanceTo(expectMin) > 0.02f || aabb.End.DistanceTo(expectMax) > 0.02f)
                    failures.Add($"{spec.Profile}/{spec.Detail}:aabb={aabb}");
                int target = di == 0 ? FarTargetTriangles : NearTargetTriangles;
                if (meshTris < target)
                    failures.Add($"{spec.Profile}/{spec.Detail}:below-target-{meshTris}");
            }
        }
        string report = failures.Count == 0
            ? $"[HighPolyCityTowerKitProbe] PASS meshes={loaded} triangles={totalSurfaceTriangles} custom0=RgbaFloat {StatsSummary}"
            : $"[HighPolyCityTowerKitProbe] FAIL meshes={loaded} failures={failures.Count} custom0Failures={formatFailures} {string.Join(" | ", failures)}";
        GD.Print(report);
        return report;
    }

    private static PrototypeSpec Resolve(string profile, bool near)
    {
        EnsureLoaded();
        string normalized = NormalizeProfile(profile);
        int pi = Array.IndexOf(Profiles, normalized);
        return _lookup[pi, near ? 1 : 0]
            ?? throw new KeyNotFoundException($"HighPolyCityTowerKit missing prototype {normalized}/{(near ? "near" : "far")}");
    }

    private static string NormalizeProfile(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile)) return "tall";
        string lower = profile.Trim().ToLowerInvariant();
        return Array.IndexOf(Profiles, lower) >= 0 ? lower : "tall";
    }

    private static Mesh ParsePrototype(PrototypeSpec spec)
    {
        var totalSw = Stopwatch.StartNew();
        var ioSw = Stopwatch.StartNew();
        string resPath = $"{AssetRoot}/{spec.File}";
        if (!RuntimeAssets.Exists(resPath))
            throw new FileNotFoundException($"HighPolyCityTowerKit asset missing: {resPath}");
        byte[] compressed = RuntimeAssets.GetBytes(resPath)
            ?? throw new InvalidDataException($"HighPolyCityTowerKit unreadable asset: {resPath}");
        byte[] raw;
        using (var input = new MemoryStream(compressed, writable: false))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
        using (var output = new MemoryStream(Math.Max(spec.BytesRaw > 0 ? (int)spec.BytesRaw : 1024, 1024)))
        {
            gzip.CopyTo(output);
            raw = output.ToArray();
        }
        long ioMs = ioSw.ElapsedMilliseconds;

        if (raw.Length < HeaderBytes)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: truncated header ({raw.Length} bytes)");
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4, 4));
        uint surfaceCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(8, 4));
        int vertexCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12, 4)));
        int indexCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(16, 4)));
        if (magic != Magic || version != FormatVersion)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: bad magic/version 0x{magic:X8}/v{version}");
        if (surfaceCount != spec.Surfaces.Length || surfaceCount != 2)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: surface count mismatch {surfaceCount}");
        if (vertexCount != spec.Vertices || indexCount != spec.Indices)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: count mismatch v{vertexCount}/{spec.Vertices} i{indexCount}/{spec.Indices}");

        int expectedRaw = checked(HeaderBytes + SurfaceDescBytes * (int)surfaceCount + VertexDataBytes * vertexCount + indexCount * 4);
        if (raw.Length != expectedRaw || raw.Length != spec.BytesRaw)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: byte size mismatch raw={raw.Length} expected={expectedRaw} manifest={spec.BytesRaw}");

        float minX = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(20, 4));
        float minY = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(24, 4));
        float minZ = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(28, 4));
        float maxX = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(32, 4));
        float maxY = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(36, 4));
        float maxZ = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(40, 4));
        if (minX < -0.51f || minY < -0.01f || minZ < -0.51f || maxX > 0.51f || maxY > 1.01f || maxZ > 0.51f)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: bounds out of normalized range ({minX},{minY},{minZ})..({maxX},{maxY},{maxZ})");

        var descs = new SurfaceDesc[surfaceCount];
        int descCursor = HeaderBytes;
        for (int s = 0; s < descs.Length; s++)
        {
            descs[s] = new SurfaceDesc
            {
                Material = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor, 4)),
                VertexStart = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 4, 4)),
                VertexCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 8, 4)),
                IndexStart = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 12, 4)),
                IndexCount = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 16, 4)),
                Flags = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(descCursor + 20, 4)),
            };
            descCursor += SurfaceDescBytes;
        }

        int cursor = HeaderBytes + SurfaceDescBytes * (int)surfaceCount;
        int posOffset = cursor; cursor += checked(vertexCount * 12);
        int normalOffset = cursor; cursor += checked(vertexCount * 4);
        int colorOffset = cursor; cursor += checked(vertexCount * 4);
        int uvOffset = cursor; cursor += checked(vertexCount * 8);
        int typeOffset = cursor; cursor += vertexCount;
        int styleOffset = cursor; cursor += vertexCount;
        int bayOffset = cursor; cursor += checked(vertexCount * 4);
        int floorOffset = cursor; cursor += checked(vertexCount * 4);
        int indexOffset = cursor; cursor += checked(indexCount * 4);
        if (cursor != raw.Length)
            throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: array layout mismatch {cursor}!={raw.Length}");

        ReadOnlySpan<float> positions = MemoryMarshal.Cast<byte, float>(raw.AsSpan(posOffset, vertexCount * 12));
        ReadOnlySpan<float> uvs = MemoryMarshal.Cast<byte, float>(raw.AsSpan(uvOffset, vertexCount * 8));
        ReadOnlySpan<float> bays = MemoryMarshal.Cast<byte, float>(raw.AsSpan(bayOffset, vertexCount * 4));
        ReadOnlySpan<float> floors = MemoryMarshal.Cast<byte, float>(raw.AsSpan(floorOffset, vertexCount * 4));
        ReadOnlySpan<uint> indices = MemoryMarshal.Cast<byte, uint>(raw.AsSpan(indexOffset, indexCount * 4));

        var mesh = new ArrayMesh { ResourceName = $"HighPolyTower_{spec.Profile}_{spec.Detail}_{spec.Triangles}" };
        for (int s = 0; s < descs.Length; s++)
        {
            SurfaceDesc desc = descs[s];
            if (desc.VertexCount == 0 || desc.IndexCount == 0 || desc.IndexCount % 3 != 0)
                throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: empty/unaligned surface {s}");
            int vCount = checked((int)desc.VertexCount);
            int iCount = checked((int)desc.IndexCount);
            int vStart = checked((int)desc.VertexStart);
            int iStart = checked((int)desc.IndexStart);
            if (vStart < 0 || vStart + vCount > vertexCount || iStart < 0 || iStart + iCount > indexCount)
                throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: surface {s} range out of bounds");

            var vertices = new Vector3[vCount];
            var normals = new Vector3[vCount];
            var colors = new Color[vCount];
            var texUvs = new Vector2[vCount];
            var custom0 = new float[vCount * 4];
            var localIndices = new int[iCount];

            for (int i = 0; i < vCount; i++)
            {
                int gv = vStart + i;
                vertices[i] = new Vector3(positions[gv * 3], positions[gv * 3 + 1], positions[gv * 3 + 2]);

                int nb = gv * 4;
                float nx = (sbyte)raw[normalOffset + nb] / 127f;
                float ny = (sbyte)raw[normalOffset + nb + 1] / 127f;
                float nz = (sbyte)raw[normalOffset + nb + 2] / 127f;
                float nLen = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                float inv = nLen > 1e-6f ? 1f / nLen : 0f;
                normals[i] = new Vector3(nx * inv, ny * inv, nz * inv);

                colors[i] = new Color(
                    raw[colorOffset + nb] / 255f,
                    raw[colorOffset + nb + 1] / 255f,
                    raw[colorOffset + nb + 2] / 255f,
                    1f);
                texUvs[i] = new Vector2(uvs[gv * 2], uvs[gv * 2 + 1]);
                custom0[i * 4] = raw[typeOffset + gv];
                custom0[i * 4 + 1] = bays[gv];
                custom0[i * 4 + 2] = floors[gv];
                custom0[i * 4 + 3] = raw[styleOffset + gv];
            }

            for (int i = 0; i < iCount; i++)
            {
                uint rawIndex = indices[iStart + i];
                if (rawIndex < (uint)vStart || rawIndex >= (uint)(vStart + vCount))
                    throw new InvalidDataException($"HighPolyCityTowerKit {spec.Profile}/{spec.Detail}: index {rawIndex} outside surface {s} range {vStart}..{vStart + vCount}");
                localIndices[i] = (int)rawIndex - vStart;
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Color] = colors;
            arrays[(int)Mesh.ArrayType.TexUV] = texUvs;
            arrays[(int)Mesh.ArrayType.Custom0] = custom0;
            arrays[(int)Mesh.ArrayType.Index] = localIndices;
            ulong customFlags = (ulong)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)customFlags);
            int materialIndex = desc.Material == 1 ? 1 : 0;
            Material material = materialIndex == 1
                ? _roofMaterial ?? throw new InvalidOperationException("HighPolyCityTowerKit roof material missing")
                : _facadeMaterial ?? throw new InvalidOperationException("HighPolyCityTowerKit facade material missing");
            mesh.SurfaceSetMaterial(s, material);
            mesh.SurfaceSetName(s, materialIndex == 1 ? "RoofMetal" : "FacadeGlassFrame");
        }

        _totalParseMs += totalSw.ElapsedMilliseconds;
        GD.Print($"[HighPolyCityTowerKit] mesh {spec.Profile}/{spec.Detail} tris={spec.Triangles} verts={spec.Vertices} " +
                 $"raw={raw.Length / 1048576.0:0.00}MiB gz={compressed.Length / 1048576.0:0.00}MiB io={ioMs}ms total={totalSw.ElapsedMilliseconds}ms");
        return mesh;
    }

    private static void EnsureMaterials()
    {
        if (_shader != null) return;
        _shader = new Shader { Code = CityTowerShaderCode };
        _facadeMaterial = new ShaderMaterial
        {
            Shader = _shader,
            ResourceName = "HighPolyCityTowerFacade",
        };
        _facadeMaterial.SetShaderParameter("roof_mode", 0.0f);
        _facadeMaterial.SetShaderParameter("lit_ratio", 0.56f);
        _facadeMaterial.SetShaderParameter("window_intensity", 1.25f);
        _facadeMaterial.SetShaderParameter("neon_intensity", 1.85f);
        _facadeMaterial.SetShaderParameter("day_mode", 0.0f);
        _facadeMaterial.SetShaderParameter("day_wall_tint", new Vector3(0.85f, 0.82f, 0.76f));
        _facadeMaterial.SetShaderParameter("day_glass_tint", new Vector3(0.62f, 0.74f, 0.83f));
        _facadeMaterial.SetShaderParameter("day_emission", 0.22f);

        _roofMaterial = new ShaderMaterial
        {
            Shader = _shader,
            ResourceName = "HighPolyCityTowerRoof",
        };
        _roofMaterial.SetShaderParameter("roof_mode", 1.0f);
    }

    private const string CityTowerShaderCode = """
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform float lit_ratio : hint_range(0.04, 0.92) = 0.56;
uniform float window_intensity : hint_range(0.0, 4.0) = 1.25;
uniform float neon_intensity : hint_range(0.0, 5.0) = 1.85;
uniform float roof_mode : hint_range(0.0, 1.0) = 0.0;
uniform float day_mode : hint_range(0.0, 1.0) = 0.0;
uniform vec3 day_wall_tint = vec3(0.85, 0.82, 0.76);
uniform vec3 day_glass_tint = vec3(0.62, 0.74, 0.83);
uniform float day_emission : hint_range(0.0, 1.0) = 0.22;

varying vec4 v_surf;
varying vec3 v_obj;
varying vec3 v_obj_nrm;
varying vec2 v_city_uv;
varying vec3 v_base;
varying float v_seed;

float city_hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float city_value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(
		mix(city_hash(i), city_hash(i + vec2(1.0, 0.0)), u.x),
		mix(city_hash(i + vec2(0.0, 1.0)), city_hash(i + vec2(1.0, 1.0)), u.x),
		u.y
	);
}

float city_strip(float v) {
	float f = fract(v);
	return min(f, 1.0 - f);
}

void vertex() {
	v_surf = CUSTOM0;
	v_obj = VERTEX;
	v_obj_nrm = NORMAL;
	v_city_uv = UV;
	v_base = COLOR.rgb;
	v_seed = fract(dot(MODEL_MATRIX[3].xyz, vec3(0.0137, 0.0071, 0.0173)) + 0.173);
}

void fragment() {
	vec3 base_col = v_base;
	if (roof_mode > 0.5) {
		float roof_up = clamp(v_obj.y, 0.0, 1.0);
		float roof_fold = city_value_noise(vec2(v_obj.x * 19.0 + v_seed * 9.0, v_obj.z * 23.0));
		float roof_ridge = smoothstep(0.08, 0.0, min(fract((v_obj.x + v_obj.z) * 27.0), 1.0 - fract((v_obj.x + v_obj.z) * 27.0)));
		if (day_mode > 0.5) {
			vec3 day_roof_base = mix(vec3(0.35, 0.38, 0.40), base_col, 0.16);
			vec3 roof_albedo = day_roof_base * day_wall_tint * (0.55 + 0.15 * roof_up + 0.10 * roof_fold) * (1.0 - roof_ridge * 0.08);
			ALBEDO = roof_albedo;
			ROUGHNESS = 0.62 + 0.12 * roof_fold;
			METALLIC = 0.20;
			SPECULAR = 0.48;
			EMISSION = roof_albedo * vec3(1.0, 0.80, 0.64) * 0.025 * day_emission;
		} else {
			ALBEDO = base_col * (0.82 + 0.20 * roof_up + 0.10 * roof_fold) * (1.0 - roof_ridge * 0.11);
			ROUGHNESS = 0.34 + 0.12 * roof_fold;
			METALLIC = 0.74;
			SPECULAR = 0.56;
			EMISSION = base_col * vec3(0.34, 0.46, 0.68) * 0.07;
		}
	} else {
		float city_type = floor(v_surf.x + 0.5);
		float city_style = floor(v_surf.w + 0.5);
		float style_curtain = 1.0 - step(0.5, city_style);
		float style_residential = step(1.5, city_style) * (1.0 - step(2.5, city_style));
		float style_hotel = step(2.5, city_style) * (1.0 - step(3.5, city_style));
		float style_dark = step(3.5, city_style) * (1.0 - step(4.5, city_style));
		float style_shop = step(4.5, city_style);
		float face_u = mix(v_obj.x, v_obj.z, step(0.5, abs(v_obj_nrm.x)));
		float macro = city_value_noise(vec2(face_u * 17.0 + v_seed * 13.0, v_obj.y * 9.0));
		float city_noise = city_value_noise(v_city_uv * vec2(7.0, 3.0) + vec2(v_seed * 23.0, v_seed * 11.0));
		float is_glazing = max(
			step(0.5, city_type) * (1.0 - step(1.5, city_type)),
			step(3.5, city_type) * (1.0 - step(4.5, city_type))
		);

		if (day_mode > 0.5) {
			vec3 day_base = mix(vec3(0.86, 0.85, 0.82), base_col, 0.18);
			vec3 albedo = day_base * day_wall_tint;
			float rough = 0.82;
			float metal = 0.04;
			float spec = 0.42;
			vec3 city_em = vec3(0.0);
			float lower_wash = 1.0 - smoothstep(0.025, 0.105, v_obj.y);
			if (is_glazing > 0.5) {
				float py = clamp(v_city_uv.y, 0.0, 1.0);
				float px = clamp(v_city_uv.x, 0.0, 1.0);
				vec2 grid = v_city_uv * vec2(2.0, 2.0);
				float pane_dx = min(fract(grid.x), 1.0 - fract(grid.x));
				float pane_dy = min(fract(grid.y), 1.0 - fract(grid.y));
				float px_fade = 1.0 - smoothstep(0.22, 0.72, fwidth(grid.x));
				float py_fade = 1.0 - smoothstep(0.22, 0.72, fwidth(grid.y));
				float mullion = 1.0 - smoothstep(0.035, 0.085, pane_dx) * px_fade
					- smoothstep(0.04, 0.095, pane_dy) * py_fade;
				mullion = clamp(mullion, 0.0, 1.0);
				float grade = 0.74 + 0.26 * smoothstep(0.05, 0.95, py);
				vec3 sky_glass = mix(vec3(0.045, 0.078, 0.120), vec3(0.24, 0.37, 0.52), smoothstep(0.0, 0.95, py));
				sky_glass = mix(sky_glass, vec3(0.50, 0.42, 0.34), style_residential * 0.24);
				sky_glass *= day_glass_tint * grade * (0.86 + 0.20 * city_noise + 0.10 * macro);
				vec3 frame_col = day_base * day_wall_tint * 0.62;
				albedo = mix(sky_glass, frame_col, mullion * 0.86);
				rough = mix(0.075 + 0.09 * city_noise, 0.58, mullion * 0.78);
				metal = mix(0.54, 0.16, mullion * 0.82);
				spec = mix(0.78, 0.46, mullion * 0.75);
				float bounce = (0.075 + 0.075 * smoothstep(0.15, 0.95, py)) * (1.0 - mullion * 0.8);
				city_em += sky_glass * bounce * day_emission;
				vec3 lobby = vec3(1.0, 0.67, 0.38) * (0.34 + 0.16 * macro) * lower_wash;
				city_em += lobby * day_emission * mix(0.42, 0.95, style_shop);
				albedo = mix(albedo, vec3(0.17, 0.13, 0.09), lower_wash * 0.26);
				rough = mix(rough, 0.16, lower_wash * 0.55);
			} else if (city_type < 0.5) {
				float pu = mix(v_obj.x, v_obj.z, step(0.5, abs(v_obj_nrm.x))) * 26.0 + v_seed * 5.0;
				float pv = v_obj.y * 86.0;
				float aa_u = smoothstep(0.22, 0.72, fwidth(pu));
				float aa_v = smoothstep(0.22, 0.72, fwidth(pv));
				float seam_u = (1.0 - smoothstep(0.008, 0.055, city_strip(pu))) * (1.0 - aa_u);
				float seam_v = (1.0 - smoothstep(0.01, 0.07, city_strip(pv))) * (1.0 - aa_v);
				float grime = city_value_noise(vec2(pu * 1.4 + v_seed * 9.0, pv * 0.36 + 3.0));
				float rain_streak = smoothstep(0.58, 0.9, city_value_noise(vec2(pu * 2.5 + v_seed * 3.0, v_obj.y * 7.5))) * (1.0 - aa_u);
				albedo *= (0.86 + 0.20 * macro + 0.09 * grime + 0.08 * city_noise);
				albedo *= 1.0 - seam_u * 0.15 - seam_v * 0.10 - rain_streak * 0.09;
				rough = 0.78 + 0.12 * grime;
				metal = 0.03;
				spec = 0.38;
				city_em += albedo * vec3(1.0, 0.82, 0.66) * (0.035 + 0.035 * smoothstep(0.0, 0.75, v_obj.y)) * day_emission;
			} else if (city_type > 2.5 && city_type < 3.5) {
				albedo *= 0.92 + 0.10 * macro;
				rough = 0.42;
				metal = 0.34;
				spec = 0.54;
			} else if (city_type > 1.5 && city_type < 2.5) {
				albedo *= 0.86 + 0.12 * macro;
				rough = 0.34 + 0.12 * macro;
				metal = 0.60;
				spec = 0.62;
			} else {
				albedo *= 0.88 + 0.14 * macro;
				rough = 0.62;
				metal = 0.24;
				spec = 0.46;
			}
			ALBEDO = albedo;
			ROUGHNESS = clamp(rough, 0.04, 1.0);
			METALLIC = clamp(metal, 0.0, 1.0);
			SPECULAR = clamp(spec, 0.0, 1.0);
			EMISSION = city_em;
		} else {
		vec3 albedo = base_col;
		float rough = 0.70 + 0.18 * city_noise;
		float metal = 0.05;
		float spec = 0.42;
		vec3 city_em = vec3(0.0);

		if (city_type < 0.5) {
			float pu = face_u * 26.0 + v_seed * 5.0;
			float pv = v_obj.y * 86.0;
			float aa_u = smoothstep(0.22, 0.72, fwidth(pu));
			float aa_v = smoothstep(0.22, 0.72, fwidth(pv));
			float seam_u = (1.0 - smoothstep(0.008, 0.055, city_strip(pu))) * (1.0 - aa_u);
			float seam_v = (1.0 - smoothstep(0.01, 0.07, city_strip(pv))) * (1.0 - aa_v);
			float grime = city_value_noise(vec2(face_u * 38.0 + v_seed * 9.0, v_obj.y * 31.0));
			float rain_streak = smoothstep(0.58, 0.9, city_value_noise(vec2(face_u * 72.0 + v_seed * 3.0, v_obj.y * 7.5))) * (1.0 - aa_u);
			albedo *= (0.84 + 0.24 * macro + 0.11 * grime);
			albedo *= 1.0 - seam_u * 0.20 - seam_v * 0.15 - rain_streak * 0.12;
			rough = 0.72 + 0.18 * city_noise;
			metal = 0.05;
			spec = 0.42;

			float lower_wash = 1.0 - smoothstep(0.02, 0.36, v_obj.y);
			vec3 wash = mix(vec3(0.56, 0.72, 1.0), vec3(0.96, 0.78, 0.62), macro * 0.48);
			float up_tint = 0.52 + 0.48 * smoothstep(0.0, 0.62, v_obj.y);
			city_em += base_col * wash * (0.11 + 0.07 * macro) * up_tint;
			city_em += base_col * vec3(0.98, 0.72, 0.52) * lower_wash * 0.055;
		} else if (is_glazing > 0.5) {
			vec3 glass_tint = mix(vec3(0.78, 0.92, 1.0), vec3(1.0, 0.94, 0.88), style_residential);
			glass_tint = mix(glass_tint, vec3(0.96, 0.96, 0.92), style_hotel);
			glass_tint = mix(glass_tint, vec3(0.86, 0.76, 1.0), style_dark);
			vec3 sky_glass = mix(vec3(0.010, 0.017, 0.032), vec3(0.055, 0.092, 0.145), clamp(v_city_uv.y, 0.0, 1.0)) * glass_tint;
			float room_warm = step(0.62, city_hash(vec2(v_surf.y + v_seed * 19.0, v_surf.z * 3.0))) * (1.0 - style_dark);
			vec3 room_glass = vec3(0.080, 0.052, 0.030) * room_warm;
			albedo = sky_glass * (0.80 + 0.36 * city_noise) + room_glass;
			if (style_shop > 0.5) albedo *= 1.15;
			rough = mix(0.055, 0.17, city_noise);
			metal = 0.22;
			spec = 0.68;

			float bay = v_surf.y;
			float fl = v_surf.z;
			float style = city_style;
			float seed = v_seed;
			float zone_w = mix(3.0, 1.0, style_residential);
			zone_w = mix(zone_w, 2.0, style_curtain);
			zone_w = mix(zone_w, 4.0, style_hotel);
			float zone_h = mix(2.0, 3.0, style_dark);
			zone_w = mix(zone_w, 1.0, style_shop);
			zone_h = mix(zone_h, 1.0, style_shop);
			float shifted_bay = bay + floor(seed * 23.0) + style * 1.7;
			float shifted_floor = fl + floor(seed * 17.0) + style * 2.3;
			vec2 zone = vec2(floor(shifted_bay / zone_w), floor(shifted_floor / zone_h));
			float zone_hash = city_hash(zone + 17.3 + seed * 5.9);
			float zone_tone = city_hash(zone + 61.7 + seed * 9.1);
			float zone_bright = mix(0.76, 1.08, city_hash(zone + 97.1 + style * 3.7));
			vec2 id = vec2(bay + seed * 47.3 + style * 3.1, fl + seed * 19.7 + style * 7.7);
			float r2 = city_hash(id + 17.11);
			float r3 = city_hash(id + 41.73);
			float r4 = city_hash(id + 73.31);
			float r5 = city_hash(id + 113.9);
			float room_hash = city_hash(id + 1.37);
			float floor_hash = city_hash(vec2(fl + seed * 17.3 + style * 7.7, 9.13 + seed * 3.7));
			float lit_target = clamp(lit_ratio, 0.04, 0.92);
			if (style_residential > 0.5) lit_target *= 1.12;
			if (style_dark > 0.5) lit_target *= 0.62;
			float zone_coverage = clamp(lit_target * 0.96, 0.05, 0.86);
			float zone_on = step(1.0 - zone_coverage, zone_hash);
			float cell_lit_p = mix(0.055, 0.86, zone_on);
			if (style_residential > 0.5) cell_lit_p = mix(0.07, 0.74, zone_on);
			if (style_dark > 0.5) cell_lit_p = mix(0.035, 0.64, zone_on);
			if (style_shop > 0.5) {
				zone_on = 1.0;
				cell_lit_p = 1.0;
			}
			float lit = step(1.0 - clamp(cell_lit_p + (floor_hash - 0.5) * 0.10, 0.02, 0.96), room_hash);

			vec3 warm = vec3(1.0, 0.59, 0.31);
			vec3 amber = vec3(1.0, 0.44, 0.17);
			vec3 neutral = vec3(1.0, 0.80, 0.58);
			vec3 cool = vec3(0.52, 0.73, 0.98);
			vec3 cyan = vec3(0.17, 0.78, 1.0);
			vec3 magenta = vec3(1.0, 0.25, 0.61);
			vec3 violet = vec3(0.56, 0.43, 1.0);
			vec3 wcol = mix(warm, neutral, smoothstep(0.18, 0.72, zone_tone));
			wcol = mix(wcol, cool, smoothstep(0.62, 0.95, zone_tone) * 0.84);
			if (zone_tone < 0.18) wcol = mix(wcol, amber, 0.44);
			float room_tone = max(0.0, (r2 - 0.5) * 0.18 + (r3 - 0.5) * 0.12);
			wcol = mix(wcol, mix(warm, cool, smoothstep(0.25, 0.8, r3)), room_tone);
			wcol *= 0.94 + 0.12 * r2;
			float neon_chance = 0.028;
			if (style_dark > 0.5) neon_chance = 0.13;
			if (style_shop > 0.5) neon_chance = 0.58;
			float neon_roll = city_hash(zone + 37.1 + style * 13.7);
			if (neon_roll > 1.0 - neon_chance) {
				vec3 neon_pick = mix(cyan, magenta, step(0.5, zone_tone));
				neon_pick = mix(neon_pick, violet, step(0.76, r3));
				wcol = mix(wcol, neon_pick, style_shop > 0.5 ? 0.9 : (style_dark > 0.5 ? 0.76 : 0.42));
			}
			if (style_shop > 0.5) {
				vec3 shop_a = mix(cyan, vec3(0.22, 0.9, 0.72), step(0.5, r2));
				vec3 shop_b = mix(amber, magenta, step(0.48, r3));
				float pick = fract(seed * 13.7 + bay * 0.37 + fl * 0.29);
				wcol = mix(mix(shop_a, shop_b, step(0.5, pick)), neutral, 0.16);
			}

			float px = clamp(v_city_uv.x, 0.0, 1.0);
			float py = clamp(v_city_uv.y, 0.0, 1.0);
			float far_lod = smoothstep(0.075, 0.22, max(fwidth(v_city_uv.x), fwidth(v_city_uv.y)));
			far_lod *= 1.0 - 0.35 * style_shop;
			float gx = px * 2.0;
			float gy_p = py * 2.0;
			float pane_dx = min(fract(gx), 1.0 - fract(gx));
			float pane_dy = min(fract(gy_p), 1.0 - fract(gy_p));
			float pix = fwidth(gx) + fwidth(gy_p);
			float pane = smoothstep(0.035, 0.095, pane_dx) * smoothstep(0.04, 0.10, pane_dy);
			pane = mix(pane, 0.84, smoothstep(0.34, 0.92, pix));
			float outer = smoothstep(0.0, 0.035, px) * smoothstep(0.0, 0.035, 1.0 - px)
				* smoothstep(0.0, 0.03, py) * smoothstep(0.0, 0.03, 1.0 - py);
			float glass_mask = outer * pane;

			float blind_h = mix(0.22, 0.74, r3);
			float lowered = smoothstep(1.0 - blind_h - 0.025, 1.0 - blind_h + 0.035, py);
			float slat_fade = 1.0 - smoothstep(0.30, 0.82, fwidth(py * 24.0));
			float slat = mix(0.9, 0.78 + 0.22 * step(0.5, fract(py * 24.0 + r2 * 3.0)), slat_fade);
			float blind_factor = mix(1.0, (1.0 - lowered * 0.62) * slat, step(0.56, r4));

			float drape_w = mix(0.09, 0.25, r3);
			float drape_mask = max(
				smoothstep(drape_w + 0.03, drape_w - 0.015, px),
				smoothstep(1.0 - drape_w - 0.03, 1.0 - drape_w + 0.015, px)
			);
			float drape_on = step(0.45, r5) * (1.0 - step(0.78, r5));
			float folds = 0.72 + 0.28 * sin(px * 92.0 + r2 * 21.0 + py * 4.0);
			float curtain_factor = mix(1.0, mix(0.42, 0.72 * folds, 0.72), drape_on * drape_mask);

			float ceiling = 0.72 + 0.36 * smoothstep(0.14, 0.94, py);
			float side_falloff = 0.78 + 0.22 * smoothstep(0.0, 0.24, px) * smoothstep(0.0, 0.24, 1.0 - px);
			float room_noise = city_value_noise(vec2(px * 4.0 + r2 * 11.0, py * 2.5 + r3 * 7.0));
			float room_shape = ceiling * side_falloff * (0.86 + 0.14 * room_noise);
			float furn_h = mix(0.16, 0.32, r2);
			float furn_x = 0.25 + r3 * 0.48;
			float furniture = (1.0 - smoothstep(0.08, 0.15, abs(px - furn_x))) * (1.0 - smoothstep(furn_h, furn_h + 0.035, py));
			float shelf_line = 1.0 - smoothstep(0.0, 0.032, abs(py - (0.5 + 0.12 * r2)));
			room_shape *= 1.0 - 0.22 * max(furniture, shelf_line * step(0.55, r4) * 0.75);

			float inten = mix(0.48, 1.18, r2 * r2) * zone_bright;
			if (style_hotel > 0.5) inten *= 1.06;
			if (style_dark > 0.5) inten *= 0.82;
			if (style_shop > 0.5) {
				inten = 1.30 + 0.28 * r2;
				float display = 0.82 + 0.18 * step(0.26, fract(px * 5.0 + r2 * 0.4));
				room_shape *= display * mix(0.74, 1.0, smoothstep(0.0, 0.2, py));
			}
			float zone_avg_inten = mix(0.72, 1.02, zone_hash);
			inten = mix(inten, zone_avg_inten, far_lod * 0.72);
			float breath = 0.95 + 0.05 * sin(TIME * (0.35 + r3 * 0.6) + r4 * 31.0);
			if (style_dark > 0.5 && r5 > 0.72) {
				breath *= 0.84 + 0.16 * sin(TIME * (1.2 + r2 * 1.8) + r3 * 22.0) * sin(TIME * 0.7 + r4 * 11.0);
			}
			float intensity = inten * breath * blind_factor * curtain_factor * room_shape;

			float sky_grad = smoothstep(0.06, 0.95, py + 0.12 * sin(px * 3.14159 + r2 * 6.28));
			vec3 sky_ref = mix(vec3(0.018, 0.040, 0.074), vec3(0.10, 0.19, 0.31), sky_grad);
			float refl_band = exp(-pow((py - (0.46 + 0.17 * sin(px * 3.14159 + r2 * 3.0))) * 5.2, 2.0));
			sky_ref += vec3(0.045, 0.085, 0.13) * refl_band;
			float street_glow = (1.0 - smoothstep(0.025, 0.26, v_obj.y)) * (1.0 - smoothstep(0.05, 0.72, py));
			vec3 spill = mix(cyan, magenta, step(0.52, fract(seed * 7.31 + bay * 0.137)));
			sky_ref += spill * street_glow * 0.11;

			float zone_avg_lit = mix(0.065, 0.80, zone_on);
			if (style_residential > 0.5) zone_avg_lit = mix(0.08, 0.66, zone_on);
			if (style_dark > 0.5) zone_avg_lit = mix(0.04, 0.56, zone_on);
			if (style_shop > 0.5) zone_avg_lit = 0.92;
			float lit_mix = mix(lit, zone_avg_lit, far_lod);
			vec3 zone_far_tone = mix(warm, neutral, 0.56);
			zone_far_tone = mix(zone_far_tone, cool, smoothstep(0.55, 0.95, zone_tone) * 0.72);
			if (style_dark > 0.5) zone_far_tone = mix(zone_far_tone, mix(cyan, magenta, step(0.5, zone_tone)), 0.25);
			if (style_shop > 0.5) zone_far_tone = mix(zone_far_tone, mix(cyan, magenta, step(0.5, zone_tone)), 0.36);
			wcol = mix(wcol, zone_far_tone, far_lod * 0.86);

			vec3 lit_em = wcol * lit_mix * intensity * 1.34 * window_intensity;
			city_em += (lit_em + sky_ref * (1.0 - 0.82 * lit) * 0.72) * glass_mask;
		} else if (city_type > 2.5 && city_type < 3.5) {
			float pulse = 0.88 + 0.12 * sin(TIME * 1.9 + v_surf.y * 1.7 + v_surf.z * 0.8);
			albedo *= 0.24;
			rough = 0.20;
			metal = 0.0;
			spec = 0.55;
			city_em += base_col * (2.15 * pulse * neon_intensity);
		} else if (city_type > 1.5 && city_type < 2.5) {
			albedo *= 0.94 + 0.14 * macro;
			rough = 0.26 + 0.14 * macro;
			metal = 0.64;
			spec = 0.58;
			city_em += base_col * vec3(0.58, 0.72, 0.92) * 0.03 * (0.45 + 0.55 * macro);
		} else {
			albedo *= 0.90 + 0.16 * macro;
			rough = 0.55;
			metal = 0.35;
			spec = 0.48;
		}

		ALBEDO = albedo;
		ROUGHNESS = clamp(rough, 0.04, 1.0);
		METALLIC = clamp(metal, 0.0, 1.0);
		SPECULAR = clamp(spec, 0.0, 1.0);
		EMISSION = city_em;
		}
	}
}
""";
}
