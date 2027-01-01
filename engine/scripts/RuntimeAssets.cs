using Godot;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ApexOverflowNative;

/// <summary>
/// 运行期 glTF/GLB 载入缓存：不依赖 Godot 编辑器导入，适合本工程的无编辑器启动流程。
/// 首次解析后保留模板，后续实例直接 Duplicate，避免重复解码 1M 面车辆与扫描岩石。
/// </summary>
public static class RuntimeAssets
{
    private static readonly Dictionary<string, Node3D> Templates = new();
    private static readonly HashSet<string> Failed = new();
    private static readonly Dictionary<string, int[]> HighPolyVariants = new();
    public static int LoadedCount => Templates.Count;

    /// <summary>
    /// 导出包把大型原始资产放在 exe 同级 assets/；优先读取该目录，
    /// 找不到时再回退到 res://（编辑器运行或内嵌 PCK）。
    /// </summary>
    public static string Resolve(string resPath)
    {
        if (!resPath.StartsWith("res://", StringComparison.OrdinalIgnoreCase)) return resPath;
        string exeDir = System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? string.Empty;
        if (exeDir.Length == 0) return resPath;
        string external = System.IO.Path.Combine(exeDir, resPath[6..].Replace('/', System.IO.Path.DirectorySeparatorChar));
        return System.IO.File.Exists(external) ? external : resPath;
    }

    public static bool Exists(string resPath) => FileAccess.FileExists(Resolve(resPath));

    public static byte[] GetBytes(string resPath) => FileAccess.GetFileAsBytes(Resolve(resPath));

    public static int RepairedGltfImageCount { get; private set; }

    public static Node3D? Instantiate(string resPath, bool castShadows = true)
    {
        if (Failed.Contains(resPath)) return null;
        try
        {
            if (!Templates.TryGetValue(resPath, out var template))
            {
                string loadPath = Resolve(resPath);
                if (!FileAccess.FileExists(loadPath))
                {
                    Failed.Add(resPath);
                    GD.PrintErr($"[RuntimeAssets] 文件不存在: {resPath}");
                    return null;
                }
                ulong t0 = Time.GetTicksMsec();
                using var doc = new GltfDocument();
                using var state = new GltfState();
                // 直接传 res:// 路径：编辑器与导出 PCK 内都能经 FileAccess 解析。
                Error err = AppendGltf(doc, state, loadPath);
                if (err != Error.Ok)
                {
                    Failed.Add(resPath);
                    GD.PrintErr($"[RuntimeAssets] glTF 解析失败 {err}: {resPath}");
                    return null;
                }
                template = doc.GenerateScene(state) as Node3D;
                if (template == null)
                {
                    Failed.Add(resPath);
                    GD.PrintErr($"[RuntimeAssets] glTF 场景为空: {resPath}");
                    return null;
                }
                template.Name = System.IO.Path.GetFileNameWithoutExtension(resPath);
                if (resPath.Contains("/scans/boulder_") || resPath.Contains("/scans/rock_boulder_") || resPath.Contains("/rocks/", StringComparison.OrdinalIgnoreCase))
                    ConfigureRockBackfacePolicy(template);
                Templates[resPath] = template;
                GD.Print($"[RuntimeAssets] 载入 {resPath} {CountTriangles(template):N0} 面 / {(Time.GetTicksMsec() - t0)}ms");
            }
            var inst = template.Duplicate() as Node3D;
            if (inst != null)
            {
                ConfigureShadows(inst, castShadows);
            }
            return inst;
        }
        catch (Exception ex)
        {
            Failed.Add(resPath);
            GD.PrintErr($"[RuntimeAssets] 载入异常 {resPath}: {ex.Message}");
            return null;
        }
    }

    internal static Error AppendGltf(GltfDocument doc, GltfState state, string loadPath)
    {
        byte[] raw = FileAccess.GetFileAsBytes(loadPath);
        if (raw.Length > 0 && loadPath.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) &&
            TryFixImageMimeTypes(raw, out byte[] patched, out int fixedCount))
        {
            string baseDir = (System.IO.Path.GetDirectoryName(loadPath) ?? string.Empty).Replace('\\', '/');
            Error patchedErr = doc.AppendFromBuffer(patched, baseDir, state, 0);
            if (patchedErr == Error.Ok)
            {
                RepairedGltfImageCount += fixedCount;
                GD.Print($"[RuntimeAssets] 修正 glTF 贴图 MIME {System.IO.Path.GetFileName(loadPath)} images={fixedCount}");
                return patchedErr;
            }
            GD.PushWarning($"[RuntimeAssets] 修正 MIME 后解析失败，回退原文件 {loadPath}: {patchedErr}");
        }
        return doc.AppendFromFile(loadPath, state);
    }

    private static bool TryFixImageMimeTypes(byte[] jsonBytes, out byte[] patched, out int fixedCount)
    {
        patched = jsonBytes;
        fixedCount = 0;
        try
        {
            if (JsonNode.Parse(jsonBytes) is not JsonObject root || root["images"] is not JsonArray images)
                return false;
            foreach (JsonNode? item in images)
            {
                if (item is not JsonObject image) continue;
                string? uri = ReadJsonString(image["uri"]);
                if (string.IsNullOrWhiteSpace(uri) || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                string clean = uri.Split('?', '#')[0];
                string ext;
                try { ext = System.IO.Path.GetExtension(Uri.UnescapeDataString(clean)).ToLowerInvariant(); }
                catch { continue; }
                string? expected = ext switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    _ => null,
                };
                if (expected == null) continue;
                string? current = ReadJsonString(image["mimeType"]);
                if (string.Equals(current, expected, StringComparison.OrdinalIgnoreCase)) continue;
                image["mimeType"] = expected;
                fixedCount++;
            }
            if (fixedCount == 0) return false;
            patched = Encoding.UTF8.GetBytes(root.ToJsonString());
            return true;
        }
        catch (Exception)
        {
            fixedCount = 0;
            return false;
        }
    }

    private static string? ReadJsonString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? s) ? s : null;

    private static void ConfigureShadows(Node root, bool castShadows = true)
    {
        if (root is MeshInstance3D mi)
        {
            mi.CastShadow = castShadows
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (Node child in root.GetChildren()) ConfigureShadows(child, castShadows);
    }

    private static void ConfigureRockBackfacePolicy(Node root)
    {
        if (root is MeshInstance3D { Mesh: not null } mi)
        {
            mi.SetMeta("apex_rock_shell", true);
            Mesh safeMesh = mi.Mesh.Duplicate() as Mesh ?? mi.Mesh;
            for (int surface = 0; surface < safeMesh.GetSurfaceCount(); surface++)
            {
                Material? source = mi.GetActiveMaterial(surface) ?? safeMesh.SurfaceGetMaterial(surface);
                if (source is not BaseMaterial3D baseSource) continue;
                BaseMaterial3D safe = baseSource;
                if (baseSource.CullMode != BaseMaterial3D.CullModeEnum.Back)
                {
                    if (baseSource.Duplicate() is not BaseMaterial3D duplicate) continue;
                    safe = duplicate;
                    safe.CullMode = BaseMaterial3D.CullModeEnum.Back;
                }
                safeMesh.SurfaceSetMaterial(surface, safe);
                mi.SetSurfaceOverrideMaterial(surface, safe);
            }
            mi.Mesh = safeMesh;
            RockMeshClosure closure = RockMeshAudit.Analyze(safeMesh);
            if (!closure.Closed)
            {
                GD.PushError($"[RuntimeAssets] unclosed rock mesh {mi.Name}: {closure.Summary}");
            }
            else
            {
                GD.Print($"[RuntimeAssets] solid rock {mi.Name}: {closure.Summary}");
            }
        }
        foreach (Node child in root.GetChildren()) ConfigureRockBackfacePolicy(child);
    }

    public static Aabb ComputeAabb(Node3D root)
    {
        Aabb? acc = null;
        void Walk(Node node, Transform3D parent)
        {
            Transform3D t = parent;
            if (node is Node3D n3)
            {
                if (n3 != root) t = parent * n3.Transform;
                else t = Transform3D.Identity;
            }
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                Aabb box = t * mi.GetAabb();
                acc = acc.HasValue ? acc.Value.Merge(box) : box;
            }
            foreach (Node child in node.GetChildren()) Walk(child, t);
        }
        Walk(root, Transform3D.Identity);
        return acc ?? new Aabb(Vector3.Zero, Vector3.Zero);
    }

    private static bool HasMesh(Node node)
    {
        if (node is MeshInstance3D) return true;
        foreach (Node child in node.GetChildren())
            if (HasMesh(child)) return true;
        return false;
    }

    /// <summary>
    /// Poly Haven 的植被 glTF 往往把多个变体（a/b/c…）并排放在同一场景里。
    /// 这里只取出一个变体并归零其散布位移，避免把整排植物压成一颗矮小灌木。
    /// </summary>
    private static Node3D? CloneOneVariant(Node3D template, int variantHint, string resPath)
    {
        var variants = new List<Node3D>();
        foreach (Node child in template.GetChildren())
        {
            if (child is Node3D n3 && HasMesh(n3)) variants.Add(n3);
        }
        Node3D source;
        int[]? eligible;
        if (variants.Count > 0)
        {
            if (!HighPolyVariants.TryGetValue(resPath, out eligible))
            {
                var indices = new List<int>();
                for (int i = 0; i < variants.Count; i++)
                {
                    if (CountTriangles(variants[i]) >= 10_000) indices.Add(i);
                }
                eligible = indices.ToArray();
                HighPolyVariants[resPath] = eligible;
                if (eligible.Length == 0)
                    GD.Print($"[RuntimeAssets] high-poly guard rejected variants: {resPath}");
            }
            if (eligible.Length == 0) return null;
            int pick = eligible[variantHint < 0 ? 0 : variantHint % eligible.Length];
            source = variants[pick];
        }
        else
        {
            if (!HighPolyVariants.TryGetValue(resPath, out eligible))
            {
                eligible = CountTriangles(template) >= 10_000 ? new[] { -1 } : Array.Empty<int>();
                HighPolyVariants[resPath] = eligible;
                if (eligible.Length == 0)
                    GD.Print($"[RuntimeAssets] high-poly guard rejected asset: {resPath}");
            }
            if (eligible.Length == 0) return null;
            source = template;
        }
        var clone = source.Duplicate() as Node3D;
        if (clone != null)
        {
            // 只清除变体在集合中的平移偏移，保留自身旋转/缩放。
            clone.Position = Vector3.Zero;
            ConfigureShadows(clone, true);
        }
        return clone;
    }

    /// <summary>把单个资产变体归一化为目标尺寸并把底部放到 Y=0；返回外层定位节点。</summary>
    public static Node3D? InstantiateFitted(string resPath, Vector3 targetSize, bool useFixedHeight = false, int variantHint = -1)
    {
        Node3D? inst;
        if (Failed.Contains(resPath)) return null;
        if (!Templates.TryGetValue(resPath, out var template))
        {
            // 首次使用时走 Instantiate 完成解析、统计与缓存，再克隆单个变体。
            var warm = Instantiate(resPath);
            if (warm == null) return null;
            warm.Free();
            template = Templates[resPath];
        }
        inst = CloneOneVariant(template, variantHint, resPath);
        if (inst == null) return null;
        Aabb box = ComputeAabb(inst);
        if (box.Size.LengthSquared() < 1e-8f)
        {
            inst.Free();
            return null;
        }
        float sx = targetSize.X / Mathf.Max(0.001f, box.Size.X);
        float sy = targetSize.Y / Mathf.Max(0.001f, box.Size.Y);
        float sz = targetSize.Z / Mathf.Max(0.001f, box.Size.Z);
        float uniform = useFixedHeight ? sy : Mathf.Min(sx, Mathf.Min(sy, sz));
        Vector3 center = box.Position + box.Size * 0.5f;
        var root = new Node3D { Name = "FittedAsset" };
        var holder = new Node3D
        {
            Scale = Vector3.One * uniform,
            Position = new Vector3(-center.X * uniform, -box.Position.Y * uniform, -center.Z * uniform),
        };
        holder.AddChild(inst);
        root.AddChild(holder);
        return root;
    }

    /// <summary>
    /// 完整保留 glTF 内所有组合零件（例如路灯、消防栓、长椅的多节点结构），
    /// 统一归一化到底面中心并按目标尺寸缩放；不丢弃除首个节点外的任何零件。
    /// </summary>
    public static Node3D? InstantiateFittedFull(string resPath, Vector3 targetSize, bool useFixedHeight = false,
        float visibilityEnd = 0f, bool castShadow = true, Func<string, bool>? nameFilter = null)
    {
        Node3D? inst = Instantiate(resPath);
        if (inst == null) return null;
        if (nameFilter != null) PruneByName(inst, nameFilter);
        Aabb box = ComputeAabb(inst);
        if (box.Size.LengthSquared() < 1e-8f)
        {
            inst.Free();
            return null;
        }
        float sx = targetSize.X / Mathf.Max(0.001f, box.Size.X);
        float sy = targetSize.Y / Mathf.Max(0.001f, box.Size.Y);
        float sz = targetSize.Z / Mathf.Max(0.001f, box.Size.Z);
        float uniform = useFixedHeight ? sy : Mathf.Min(sx, Mathf.Min(sy, sz));
        Vector3 center = box.Position + box.Size * 0.5f;
        var root = new Node3D { Name = "FullFittedAsset" };
        var holder = new Node3D
        {
            Scale = Vector3.One * uniform,
            Position = new Vector3(-center.X * uniform, -box.Position.Y * uniform, -center.Z * uniform),
        };
        holder.AddChild(inst);
        root.AddChild(holder);
        ConfigureFittedVisuals(inst, visibilityEnd, castShadow);
        return root;
    }

    private static void PruneByName(Node node, Func<string, bool> nameFilter)
    {
        var children = node.GetChildren();
        for (int i = children.Count - 1; i >= 0; i--)
        {
            Node child = children[i];
            if (child.GetChildCount() > 0)
            {
                PruneByName(child, nameFilter);
                if (child.GetChildCount() == 0 && !nameFilter(child.Name.ToString()))
                {
                    node.RemoveChild(child);
                    child.Free();
                }
            }
            else if (!nameFilter(child.Name.ToString()))
            {
                node.RemoveChild(child);
                child.Free();
            }
        }
    }

    private static void ConfigureFittedVisuals(Node node, float visibilityEnd, bool castShadow)
    {
        if (node is MeshInstance3D mi)
        {
            mi.CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            if (visibilityEnd > 0f)
            {
                mi.VisibilityRangeEnd = visibilityEnd;
                mi.VisibilityRangeEndMargin = 0f;
                mi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            }
        }
        foreach (Node child in node.GetChildren()) ConfigureFittedVisuals(child, visibilityEnd, castShadow);
    }

    public static int MeshTriangles(Mesh mesh)
    {
        int total = 0;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            if (mesh is ArrayMesh array)
            {
                int count = array.SurfaceGetArrayIndexLen(surface);
                total += (count > 0 ? count : array.SurfaceGetArrayLen(surface)) / 3;
                continue;
            }
            using var arrays = mesh.SurfaceGetArrays(surface);
            var indices = arrays[(int)Mesh.ArrayType.Index];
            total += (indices.VariantType == Variant.Type.Nil
                ? arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length : indices.AsInt32Array().Length) / 3;
        }
        return total;
    }

    public static int CountTriangles(Node root)
    {
        int total = 0;
        void Walk(Node node)
        {
            if (!GodotObject.IsInstanceValid(node)) return;
            if (node is MeshInstance3D mi)
            {
                Mesh? mesh = mi.Mesh;
                if (mesh != null && GodotObject.IsInstanceValid(mesh)) total += MeshTriangles(mesh);
            }
            foreach (Node child in node.GetChildren()) Walk(child);
        }
        Walk(root);
        return total;
    }

    public static void Clear()
    {
        foreach (var template in Templates.Values)
        {
            if (GodotObject.IsInstanceValid(template)) template.Free();
        }
        HarbourTextures.Clear();
        Templates.Clear();
        Failed.Clear();
        HighPolyVariants.Clear();
        RepairedGltfImageCount = 0;
    }
}
