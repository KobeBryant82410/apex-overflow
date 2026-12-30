using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// 载具视觉：优先以 GLTFDocument 运行时加载开源高模 GLB（Audi 90 / Supra / Corvette / Camaro），
/// 加载失败或 Draco 压缩资产（Ferrari 458）则使用 C# 高精度放样车身，保证原生版永不空缺。
/// 同时负责四轮转向/滚动、车身侧倾与刹车灯增亮。
/// </summary>
public sealed partial class VehicleVisual : Node3D
{
    public VehicleDef Def { get; private set; } = GameData.Vehicles[0];
    public Node3D BodyRoot { get; private set; } = null!;
    public bool UsingGlb { get; private set; }
    public string LoadInfo { get; private set; } = "";
    public int RenderedTriangles { get; private set; }

    private readonly List<Node3D> _frontSteer = new();
    private readonly List<Node3D> _spinPivots = new();
    private StandardMaterial3D? _brakeMat;
    private float _roll;
    private float _pitch;
    private bool _showroom;

    private static readonly Dictionary<string, Node3D> GlbCache = new();
    private static readonly List<string> GlbCacheOrder = new();
    private static readonly Dictionary<string, string> GlbFailure = new();
    private const int GlbCacheLimit = 3;

    private readonly record struct ModelFit(
        float RawLength,
        float GroundMinY,
        float CenterX,
        float CenterZ,
        Vector3 Scale,
        float LiftY);

    public static void ClearGlbCache()
    {
        foreach (var node in GlbCache.Values)
        {
            if (GodotObject.IsInstanceValid(node)) node.Free();
        }
        GlbCache.Clear();
        GlbCacheOrder.Clear();
        _auroraPaint = null;
    }

    public void Build(VehicleDef def, bool allowGlb = true)
    {
        Def = def;
        foreach (Node child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        _frontSteer.Clear();
        _spinPivots.Clear();
        _brakeMat = null;
        RenderedTriangles = 0;
        _showroom = DetectShowroomContext();
        BodyRoot = new Node3D { Name = "BodyRoot" };
        AddChild(BodyRoot);
        UsingGlb = false;
        LoadInfo = "";
        if (allowGlb && !string.IsNullOrEmpty(def.ModelPath) && !GlbFailure.ContainsKey(def.Id))
        {
            UsingGlb = TryLoadGlb(def);
        }
        if (!UsingGlb)
        {
            BuildProcedural(def);
        }
        else
        {
            LoadInfo = $"{def.ModelPath} ({RenderedTriangles:N0} 面)";
        }
    }

    public void Sync(VehiclePhysics physics, float dt)
    {
        GlobalPosition = physics.Position;
        if (physics.Route.Def.Id == "hongkong")
        {
            float station = physics.Proj.S;
            float slope = (physics.Route.SamplePosition(station + 1.5f).Y - physics.Route.SamplePosition(station - 1.5f).Y) / 3f;
            var normal = (Vector3.Up - physics.Proj.Tangent * slope).Normalized();
            var heading = new Vector3(Mathf.Sin(physics.Yaw), 0f, Mathf.Cos(physics.Yaw));
            var right = normal.Cross(heading).Normalized();
            Basis = new Basis(right, normal, right.Cross(normal));
            GlobalPosition += Vector3.Up * 0.02f;
        }
        else Rotation = new Vector3(0f, physics.Yaw, 0f);
        if (BodyRoot == null) return;
        float speedFrac = Mathf.Clamp(physics.SpeedKph / (physics.Def.TopSpeed * 3.6f), 0f, 1f);
        float targetRoll = Mathf.Clamp(physics.LateralG * 0.0042f, -0.085f, 0.085f);
        float targetPitch = Mathf.Clamp((physics.BrakeSmoothed - physics.ThrottleSmoothed * 0.55f) * (0.016f + speedFrac * 0.014f), -0.035f, 0.035f);
        if (physics.ImpactThisFrame) targetRoll += (physics.ImpactStrength > 0 ? 0.03f : 0f);
        _roll = Mathf.Lerp(_roll, targetRoll, 1f - Mathf.Exp(-dt * 7f));
        _pitch = Mathf.Lerp(_pitch, targetPitch, 1f - Mathf.Exp(-dt * 6f));
        BodyRoot.Rotation = new Vector3(_pitch, 0f, _roll);
        foreach (var pivot in _frontSteer) pivot.Rotation = new Vector3(0f, physics.Steer * 0.92f, 0f);
        foreach (var pivot in _spinPivots) pivot.Rotation = new Vector3(physics.WheelAngle, 0f, 0f);
        if (_brakeMat != null)
        {
            _brakeMat.EmissionEnergyMultiplier = 2.2f + physics.BrakeSmoothed * 6.5f;
        }
    }

    /* ------------------------------------------------------------------ */
    /* GLB 高模加载 + 归一化                                                */
    /* ------------------------------------------------------------------ */

    private bool TryLoadGlb(VehicleDef def)
    {
        try
        {
            ulong t0 = Time.GetTicksMsec();
            if (!GlbCache.TryGetValue(def.Id, out var template))
            {
                string loadPath = RuntimeAssets.Resolve(def.ModelPath);
                if (!FileAccess.FileExists(loadPath))
                {
                    GlbFailure[def.Id] = "文件不存在";
                    GD.Print($"[VehicleVisual] {def.Id}: GLB 文件不存在 {def.ModelPath}，使用程序化车身");
                    return false;
                }
                using var doc = new GltfDocument();
                using var state = new GltfState();
                Error err = doc.AppendFromFile(loadPath, state);
                if (err != Error.Ok)
                {
                    GlbFailure[def.Id] = $"AppendFromFile {err}";
                    GD.Print($"[VehicleVisual] {def.Id}: GLB 解析失败 {err}，使用程序化车身");
                    return false;
                }
                template = doc.GenerateScene(state) as Node3D;
                if (template == null)
                {
                    GlbFailure[def.Id] = "GenerateScene null";
                    GD.Print($"[VehicleVisual] {def.Id}: GLB 场景为空，使用程序化车身");
                    return false;
                }
                GlbCache[def.Id] = template;
                TouchGlbCache(def.Id);
                TrimGlbCache(def.Id);
                GD.Print($"[VehicleVisual] {def.Id}: GLB 高模加载完成 {(Time.GetTicksMsec() - t0)}ms");
            }
            else
            {
                TouchGlbCache(def.Id);
            }
            var inst = template.Duplicate() as Node3D;
            if (inst == null) return false;
            PrunePresentationGeometry(inst);

            ModelFit fitData = GetModelFit(def, inst, out bool calibrated);
            if (fitData.RawLength < 1e-4f) return false;
            float yaw = def.ModelYawRad;
            float uniform = def.CarLength / Mathf.Max(0.05f, fitData.RawLength);

            var fit = new Node3D { Name = "GlbFit", Scale = fitData.Scale * uniform };
            var rot = new Node3D { Name = "GlbRot", Rotation = new Vector3(0f, yaw, 0f) };
            var rotX = new Node3D { Name = "GlbPitch", Rotation = new Vector3(def.ModelPitchRad, 0f, 0f) };
            inst.Position = new Vector3(-fitData.CenterX, -fitData.GroundMinY, -fitData.CenterZ);
            rotX.AddChild(inst);
            rot.AddChild(rotX);
            fit.AddChild(rot);
            fit.Position = new Vector3(0f, fitData.LiftY, 0f);
            BodyRoot.AddChild(fit);
            RenderedTriangles = CountMeshTriangles(inst);
            ConfigureGlbMaterials(inst, def, _showroom);
            ulong loadMs = Time.GetTicksMsec() - t0;
            GD.Print($"[VehicleVisual] {def.Id}: 使用开源高模 GLB，{RenderedTriangles:N0} 面，showroom={_showroom}，归一化 {loadMs}ms{(calibrated ? "（精确比例/落地校准）" : "")}");
            return true;
        }
        catch (Exception ex)
        {
            GlbFailure[def.Id] = ex.Message;
            GD.Print($"[VehicleVisual] {def.Id}: GLB 加载异常 {ex.Message}，使用程序化车身");
            return false;
        }
    }

    private static void TouchGlbCache(string id)
    {
        GlbCacheOrder.Remove(id);
        GlbCacheOrder.Add(id);
    }

    internal static void TrimGlbCache(string keepId, int limit = GlbCacheLimit)
    {
        while (GlbCacheOrder.Count > limit)
        {
            string evict = GlbCacheOrder.FirstOrDefault(id => id != keepId) ?? GlbCacheOrder[0];
            GlbCacheOrder.Remove(evict);
            if (GlbCache.Remove(evict, out Node3D? node) && GodotObject.IsInstanceValid(node))
                node.Free();
        }
    }

    private static void PrunePresentationGeometry(Node node)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            int surfaces = mi.Mesh.GetSurfaceCount();
            string meshName = mi.Name.ToString().ToLowerInvariant();
            bool namedDisplay = meshName.StartsWith("stand", StringComparison.Ordinal) ||
                                meshName.StartsWith("floor_0", StringComparison.Ordinal) ||
                                meshName.StartsWith("turntable", StringComparison.Ordinal) ||
                                meshName.StartsWith("display_base", StringComparison.Ordinal);
            bool allDisplayMaterials = surfaces > 0;
            string firstMaterial = "";
            for (int s = 0; s < surfaces; s++)
            {
                var mat = mi.GetActiveMaterial(s) ?? mi.GetSurfaceOverrideMaterial(s);
                string name = (mat?.ResourceName ?? "").Trim().ToLowerInvariant();
                if (s == 0) firstMaterial = name;
                if (!IsPresentationMaterial(name))
                {
                    allDisplayMaterials = false;
                    break;
                }
            }
            if (namedDisplay || allDisplayMaterials ||
                meshName == "mesh_1" && firstMaterial == "stand")
            {
                mi.Visible = false;
            }
        }
        foreach (Node child in node.GetChildren())
            PrunePresentationGeometry(child);
    }

    private static bool IsPresentationMaterial(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name == "floor" ||
               name.StartsWith("stand", StringComparison.Ordinal) ||
               name.Contains("turntable", StringComparison.Ordinal) ||
               name.Contains("studio_floor", StringComparison.Ordinal) ||
               name.Contains("display_base", StringComparison.Ordinal) ||
               name.Contains("ground_plane", StringComparison.Ordinal);
    }

    private static ModelFit GetModelFit(VehicleDef def, Node3D inst, out bool calibrated)
    {
        calibrated = true;
        return def.Id switch
        {
            "apex-gt" => new ModelFit(4.534f, 0.000f, 0.000f, 0.000f, new Vector3(0.916f, 1.000f, 1.000f), 0.004f),
            "redwood-r5" => new ModelFit(4.776f, 0.023f, 0.000f, -0.0235f, new Vector3(1.026f, 1.050f, 1.000f), 0.004f),
            "neon-rs" => new ModelFit(5.236f, -0.002f, 0.000f, 0.1720f, new Vector3(0.944f, 1.000f, 1.000f), 0.004f),
            "c7-grand-sport" => new ModelFit(893.5063f, -1.772483f, 0.000f, 2.6142f, new Vector3(0.940f, 0.970f, 1.000f), 0.004f),
            "camaro-ls" => new ModelFit(5.39139f, -0.651463f, 0.000f, 0.0099f, new Vector3(0.880f, 1.080f, 1.000f), 0.004f),
            "mclaren-p1" => new ModelFit(5.183599f, 0.000229f, 0.000f, 0.0000f, new Vector3(0.908f, 1.008f, 1.000f), 0.004f),
            _ => UncalibratedFit(def, inst, out calibrated),
        };
    }

    private static ModelFit UncalibratedFit(VehicleDef def, Node3D inst, out bool calibrated)
    {
        calibrated = false;
        Aabb raw = ComputeLocalAabb(inst);
        if (raw.Size.Length() < 1e-4f) return new ModelFit(0f, 0f, 0f, 0f, Vector3.One, def.ModelLiftY + 0.015f);
        bool pitched = Mathf.Abs(Mathf.Cos(def.ModelPitchRad)) < 0.7f;
        bool xFront = Mathf.Abs(Mathf.Sin(def.ModelYawRad)) > 0.7f;
        float rawLen = pitched ? raw.Size.Y : (xFront ? raw.Size.X : raw.Size.Z);
        Vector3 center = raw.Position + raw.Size * 0.5f;
        return new ModelFit(rawLen, raw.Position.Y, center.X, center.Z, def.ModelScale, def.ModelLiftY + 0.015f);
    }

    private static Aabb ComputeLocalAabb(Node3D root)
    {
        Aabb? acc = null;
        void Walk(Node node, Transform3D parent)
        {
            Transform3D t = parent;
            if (node is Node3D n3) t = parent * n3.Transform;
            if (node is MeshInstance3D mi && mi.Mesh != null && mi.Visible)
            {
                Aabb box = t * mi.GetAabb();
                acc = acc.HasValue ? acc.Value.Merge(box) : box;
            }
            foreach (Node c in node.GetChildren()) Walk(c, t);
        }
        Walk(root, Transform3D.Identity);
        return acc ?? new Aabb();
    }

    private static int CountMeshTriangles(Node node)
    {
        int total = 0;
        if (node is MeshInstance3D mi && mi.Mesh != null && mi.Visible)
            total += RuntimeAssets.MeshTriangles(mi.Mesh);
        foreach (Node c in node.GetChildren()) total += CountMeshTriangles(c);
        return total;
    }

    private bool DetectShowroomContext()
    {
        string own = Name.ToString();
        if (own.Contains("Showcase", StringComparison.OrdinalIgnoreCase) ||
            own.Contains("Lobby", StringComparison.OrdinalIgnoreCase))
            return true;
        Node? parent = GetParent();
        while (parent != null)
        {
            string parentName = parent.Name.ToString();
            if (parentName.Contains("Showcase", StringComparison.OrdinalIgnoreCase) ||
                parentName.Contains("Turntable", StringComparison.OrdinalIgnoreCase) ||
                parentName.Contains("Lobby", StringComparison.OrdinalIgnoreCase))
                return true;
            parent = parent.GetParent();
        }
        return false;
    }

    private static ShaderMaterial? _auroraPaint;

    private static ShaderMaterial AuroraPaint(VehicleDef def)
    {
        if (_auroraPaint != null) return _auroraPaint;
        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                uniform vec4 face_color : source_color;
                uniform vec4 edge_color : source_color;
                void fragment() {
                    float grazing = 1.0 - clamp(dot(normalize(NORMAL), VIEW), 0.0, 1.0);
                    ALBEDO = mix(face_color.rgb, edge_color.rgb, smoothstep(0.12, 0.86, grazing));
                    METALLIC = 0.42;
                    ROUGHNESS = 0.29;
                    CLEARCOAT = 0.68;
                    CLEARCOAT_ROUGHNESS = 0.17;
                }
                """,
        };
        _auroraPaint = new ShaderMaterial { Shader = shader };
        _auroraPaint.SetShaderParameter("face_color", def.Primary);
        _auroraPaint.SetShaderParameter("edge_color", def.Accent);
        return _auroraPaint;
    }

    private static void ConfigureGlbMaterials(Node node, VehicleDef def, bool showroom)
    {
        if (node is MeshInstance3D hidden && !hidden.Visible) return;
        if (node is MeshInstance3D mi)
        {
            mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
            int surfaces = mi.Mesh?.GetSurfaceCount() ?? 0;
            string nodeName = mi.Name.ToString().ToLowerInvariant();
            bool anyOpaque = false;
            for (int s = 0; s < surfaces; s++)
            {
                var mat = mi.GetActiveMaterial(s) ?? mi.GetSurfaceOverrideMaterial(s);
                if (mat is BaseMaterial3D source)
                {
                    string materialName = source.ResourceName ?? "";
                    if (def.Id == "porsche-911-gt3" && materialName.Equals("EXT_Carpaint.004", StringComparison.OrdinalIgnoreCase))
                    {
                        mi.SetSurfaceOverrideMaterial(s, AuroraPaint(def));
                        anyOpaque = true;
                        continue;
                    }
                    var tuned = source.Duplicate(false) as BaseMaterial3D ?? source;
                    ApplyMaterialProfile(tuned, materialName.ToLowerInvariant(), nodeName, def, showroom);
                    mi.SetSurfaceOverrideMaterial(s, tuned);
                    if (tuned.Transparency == BaseMaterial3D.TransparencyEnum.Disabled) anyOpaque = true;
                }
                else
                {
                    anyOpaque = true;
                }
            }
            if (surfaces > 0 && !anyOpaque) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (Node c in node.GetChildren()) ConfigureGlbMaterials(c, def, showroom);
    }

    private static void ApplyMaterialProfile(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        if (bm.AlbedoTexture != null || bm.MetallicTexture != null || bm.RoughnessTexture != null ||
            bm.NormalTexture != null || bm.EmissionTexture != null)
        {
            bm.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        }

        switch (def.Id)
        {
            case "apex-gt":
                ApplyFerrariMaterial(bm, mat, node, def, showroom);
                break;
            case "redwood-r5":
                ApplyAudiMaterial(bm, mat, node, def);
                break;
            case "neon-rs":
                ApplySupraMaterial(bm, mat, node, def);
                break;
            case "c7-grand-sport":
                ApplyCorvetteMaterial(bm, mat, node, def, showroom);
                break;
            case "camaro-ls":
                ApplyCamaroMaterial(bm, mat, node, def, showroom);
                break;
            case "mclaren-p1":
                ApplyMcLarenMaterial(bm, mat, node, def, showroom);
                break;
            case "porsche-911-gt3":
            case "lamborghini-aventador-svj":
            case "bmw-m4-cs":
            case "aston-martin-valkyrie":
            case "amg-gt-black":
            case "nissan-gtr-r35":
            case "mclaren-720s":
            case "lamborghini-veneno":
            case "koenigsegg-agera":
            case "pagani-zonda-c12":
            case "mercedes-slr-mclaren":
            case "corvette-c8":
            case "aston-martin-vulcan":
            case "mazda-rx7":
            case "audi-r8":
            case "bmw-m3-e46":
                ApplyGallerySportsMaterial(bm, mat, node, def, showroom);
                break;
        }
    }

    private static bool HasNameToken(string value, params string[] tokens)
    {
        foreach (string token in tokens)
            if (value.Contains(token, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// Gallery 第三方高模的通用材质整理：保留原作者贴图与 UV，只用语义命名识别车漆、玻璃、
    /// 轮胎、锻造轮毂、制动与灯组，并增强展台清漆层次，避免新车在首页发灰发暗。
    /// </summary>
    private static void ApplyGallerySportsMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        string id = $"{mat} {node}".ToLowerInvariant();
        bool textured = bm.AlbedoTexture != null;
        Color baseColor = bm.AlbedoColor;

        if (def.Id == "pagani-zonda-c12" && mat is "steel" or "plastic" or "grill" or "leather" or "rubber" or "wood")
            bm.EmissionEnabled = false;
        if (def.Id == "aston-martin-vulcan" && mat == "interior")
        {
            bm.AlbedoColor = new Color("#26282c");
            bm.Roughness = 0.72f;
            return;
        }
        if ((def.Id, mat) is ("audi-r8", "tyre_rin") or ("pagani-zonda-c12", "steel"))
        {
            SetMetal(bm, new Color("#65696f"), 0.76f, 0.32f);
            return;
        }
        if (HasNameToken(mat, "tire", "tyre", "rubber", "pneu"))
        {
            if ((def.Id, mat) is ("aston-martin-vulcan", "tire.001") or ("pagani-zonda-c12", "rubber"))
                bm.AlbedoColor = new Color("#222428");
            bm.Metallic = Mathf.Min(bm.Metallic, 0.08f);
            bm.Roughness = Mathf.Max(0.82f, bm.Roughness);
            bm.MetallicSpecular = 0.22f;
            bm.ClearcoatEnabled = false;
            return;
        }

        if (def.Id == "porsche-911-gt3" && mat.StartsWith("ext_carpaint_", StringComparison.Ordinal))
        {
            SetMetal(bm, def.Secondary, 0.38f, 0.32f);
            return;
        }
        if ((def.Id, mat) is ("nissan-gtr-r35", "auto") or ("audi-r8", "material")
            or ("aston-martin-vulcan", "paint") or ("pagani-zonda-c12", "car_paint")
            or ("bmw-m3-e46", "car_paint_-_all_colors"))
        {
            SetPaint(bm, showroom ? ShowroomPaintBoost(def.Primary) : def.Primary, 0.37f, showroom ? 0.18f : 0.25f, 0.88f, 0.085f, 0.045f);
            return;
        }
        if (def.Id == "amg-gt-black" && mat == "material_12")
        {
            Color amgPaint = showroom ? ShowroomPaintBoost(def.Primary) : def.Primary;
            SetPaint(bm, amgPaint, 0.42f, showroom ? 0.12f : 0.24f, 0.96f,
                showroom ? 0.025f : 0.052f, 0.15f);
            if (showroom) bm.RimTint = 0.72f;
            return;
        }
        if (def.Id == "aston-martin-valkyrie" && mat == "auto" && node.Contains("mesh6", StringComparison.Ordinal))
        {
            Color valkPaint = showroom ? ShowroomPaintBoost(def.Primary) : def.Primary;
            SetPaint(bm, valkPaint, 0.44f, showroom ? 0.115f : 0.23f, 0.98f,
                showroom ? 0.022f : 0.048f, 0.16f);
            if (showroom) bm.RimTint = 0.72f;
            return;
        }

        bool glassMaterial = HasNameToken(mat, "glass", "window", "windshield", "windscr", "glas");
        bool lampNode = HasNameToken(node, "light", "lamp", "headlight", "taillight", "drl");
        if (glassMaterial && HasNameToken(id, "headlight", "head_light", "taillight", "tail_light", "blinker", "indicator", "signal", "drl"))
        {
            bool redLamp = HasNameToken(id, "tail", "rear", "brake");
            if (redLamp)
            {
                SetEmission(bm, new Color("#7a0710"), new Color(1f, 0.03f, 0.05f), showroom ? 1.15f : 1.9f, 0.10f);
                bm.AlbedoColor = new Color(0.62f, 0.025f, 0.035f, 0.52f);
            }
            else
            {
                SetEmission(bm, new Color("#d7e9ff"), new Color(0.82f, 0.92f, 1f), showroom ? 0.38f : 1.15f, 0.09f);
                bm.AlbedoColor = new Color(0.78f, 0.88f, 0.98f, 0.42f);
            }
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            return;
        }

        if (glassMaterial && !HasNameToken(mat, "glass_fiber", "glassfibre", "glass_fibre"))
        {
            float alpha = Mathf.Clamp(bm.AlbedoColor.A < 0.95f ? bm.AlbedoColor.A : 0.27f, 0.16f, 0.42f);
            SetGlass(bm, new Color(0.03f, 0.052f, 0.075f), alpha, 0.36f, 0.035f);
            bm.AlbedoTexture = textured ? bm.AlbedoTexture : null;
            return;
        }

        if (HasNameToken(mat, "tail_light", "taillight", "rear_light", "rearlight", "brake_light"))
        {
            SetEmission(bm, new Color("#7a0710"), new Color(1f, 0.03f, 0.05f), showroom ? 1.15f : 1.9f, 0.10f);
            return;
        }
        if (HasNameToken(mat, "head_light", "headlight", "drl", "daylight", "front_light") ||
            (lampNode && HasNameToken(mat, "lamp", "light_emit", "emission")))
        {
            SetEmission(bm, new Color("#d7e9ff"), new Color(0.82f, 0.92f, 1f), showroom ? 0.45f : 1.1f, 0.09f);
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.AlbedoColor = new Color(0.78f, 0.88f, 0.98f, 0.44f);
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            return;
        }

        bool brakePart = HasNameToken(mat, "brake", "caliper", "disc", "rotor", "drilled");
        if (brakePart)
        {
            if (HasNameToken(mat, "caliper"))
                SetPaint(bm, def.Accent, 0.34f, 0.24f, 0.82f, 0.06f, 0.08f);
            else
                SetMetal(bm, new Color("#737b86"), 0.88f, 0.30f, 0.18f, 0.12f);
            return;
        }

        bool rimPart = HasNameToken(mat, "rim", "wheel", "alloy", "felge", "jante", "llanta") &&
                       !HasNameToken(mat, "steering_wheel", "steeringwheel");
        if (rimPart)
        {
            if (textured)
            {
                bm.Metallic = Mathf.Max(bm.Metallic, 0.82f);
                bm.Roughness = Mathf.Clamp(bm.Roughness, 0.13f, 0.30f);
            }
            else
            {
                SetMetal(bm, baseColor.S < 0.18f ? new Color("#2a3039") : new Color("#aeb7c3"),
                    0.94f, 0.17f, 0.46f, 0.075f);
            }
            return;
        }

        bool paintPart = HasNameToken(mat, "carpaint", "car_paint", "car body", "car_body", "frontcolor", "paint", "lacquer", "coachwork", "exterior_paint", "veneno", "orange_paint") ||
                         mat == "mclaren" || mat == "mb_test" ||
                         (HasNameToken(mat, "body", "bodywork") &&
                          !HasNameToken(mat, "body_light", "body_glass", "underbody", "body_plastic", "body_trim"));
        if (paintPart)
        {
            if (textured)
            {
                bm.Metallic = Mathf.Clamp(bm.Metallic, 0.26f, 0.62f);
                bm.Roughness = showroom ? 0.14f : 0.24f;
                bm.MetallicSpecular = 0.66f;
                bm.ClearcoatEnabled = true;
                bm.Clearcoat = 0.96f;
                bm.ClearcoatRoughness = showroom ? 0.028f : 0.050f;
                bm.RimEnabled = true;
                bm.Rim = 0.10f;
                bm.RimTint = 0.64f;
            }
            else
            {
                Color paint = showroom ? ShowroomPaintBoost(def.Primary) : def.Primary;
                SetPaint(bm, paint, 0.44f, showroom ? 0.115f : 0.23f, 0.98f,
                    showroom ? 0.022f : 0.048f, 0.15f);
                if (showroom)
                {
                    bm.MetallicSpecular = 0.68f;
                    bm.RimTint = 0.76f;
                }
            }
            return;
        }

        if (HasNameToken(mat, "carbon", "carbonfiber", "carbon_fibre", "carbonfiber"))
        {
            if (textured)
            {
                bm.Roughness = showroom ? 0.19f : 0.27f;
                bm.Metallic = Mathf.Clamp(bm.Metallic, 0.28f, 0.58f);
                bm.ClearcoatEnabled = true;
                bm.Clearcoat = 0.88f;
                bm.ClearcoatRoughness = 0.06f;
            }
            else
            {
                SetPaint(bm, new Color("#111419"), 0.40f, showroom ? 0.20f : 0.29f, 0.88f, 0.055f, 0.10f);
            }
            return;
        }

        if (HasNameToken(mat, "chrome", "chromium", "polished", "mirror", "exhaust"))
        {
            SetMetal(bm, new Color("#c1c9d3"), 0.96f, 0.13f, 0.42f, 0.07f);
            return;
        }

        if (HasNameToken(mat, "leather", "alcantara", "seat", "interior", "carpet", "plastic", "trim"))
        {
            if (!textured)
            {
                float rough = HasNameToken(mat, "leather", "alcantara") ? 0.66f : 0.48f;
                bm.Roughness = Mathf.Max(bm.Roughness, rough);
                bm.ClearcoatEnabled = false;
            }
            return;
        }

        if (HasNameToken(mat, "metal", "steel", "aluminium", "aluminum", "titanium", "alloy"))
        {
            if (!textured)
            {
                bm.Metallic = Mathf.Max(bm.Metallic, 0.86f);
                bm.Roughness = Mathf.Clamp(bm.Roughness, 0.14f, 0.34f);
            }
            return;
        }

        // 命名不明确的材质若没有贴图且明显是高反射清漆，则保留原色并只加强展台高光。
        if (!textured && showroom && bm.ClearcoatEnabled && bm.Clearcoat >= 0.4f && bm.AlbedoColor.A > 0.95f)
        {
            bm.Roughness = Mathf.Min(bm.Roughness, 0.22f);
            bm.Clearcoat = Mathf.Max(bm.Clearcoat, 0.9f);
            bm.ClearcoatRoughness = Mathf.Min(bm.ClearcoatRoughness, 0.045f);
        }
    }

    private static void ApplyMcLarenMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        if (mat == "material_13" || mat == "material" || mat == "a_0013a790__spec_010")
        {
            Color paint = showroom ? ShowroomPaintBoost(def.Primary) : def.Primary;
            SetPaint(bm, paint, 0.44f, showroom ? 0.11f : 0.24f, 0.98f, showroom ? 0.022f : 0.050f, 0.16f);
            if (showroom)
            {
                bm.MetallicSpecular = 0.68f;
                bm.RimTint = 0.78f;
            }
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat.StartsWith("carbon") || mat == "a_000f01")
        {
            SetPaint(bm, mat == "carbon" ? new Color("#111419") : new Color("#0b0d11"),
                0.42f, showroom ? 0.20f : 0.29f, 0.88f, 0.050f, 0.10f);
            bm.MetallicSpecular = 0.56f;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat is "Glass" or "lightglass")
        {
            SetGlass(bm, new Color(0.025f, 0.042f, 0.058f), mat == "Glass" ? 0.22f : 0.16f,
                0.34f, 0.028f);
            if (bm.AlbedoTexture != null) bm.AlbedoTexture = null;
        }
        else if (mat is "GRILL" or "doohole" or "LOLO" or "speaker")
        {
            SetMatte(bm, new Color("#111419"), 0.66f, 0.08f);
            if (mat == "GRILL")
            {
                bm.Transparency = BaseMaterial3D.TransparencyEnum.Disabled;
                bm.AlbedoColor = new Color("#0c0f12");
                bm.Metallic = 0.24f;
                bm.Roughness = 0.38f;
            }
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat == "BKLIGHTS" || mat == "vehiclelights__spec_RR_010")
        {
            SetEmission(bm, new Color("#9d0b13"), new Color(1.0f, 0.025f, 0.04f), 1.9f, 0.09f);
            bm.AlbedoColor = new Color(0.68f, 0.025f, 0.035f, 0.92f);
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        else if (mat is "LIGHTS" or "vehiclelights__spec_RR_011" or "Light_reflect" or "Material__1926" or "Material__1927" or "material_0")
        {
            SetEmission(bm, new Color(0.82f, 0.90f, 1.0f), new Color(0.78f, 0.90f, 1.0f), showroom ? 0.55f : 1.05f, 0.06f);
            bm.AlbedoColor = new Color(0.72f, 0.83f, 0.96f, 0.42f);
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        else if (mat is "wheel" or "rubber")
        {
            SetMatte(bm, new Color("#090b0e"), 0.90f, 0f);
            bm.MetallicSpecular = 0.22f;
        }
        else if (mat.StartsWith("wheel") || mat.StartsWith("a_003702b") || mat.StartsWith("a_0053000") ||
                 mat == "material_38")
        {
            if (mat == "material_38" || mat.StartsWith("wheel") || mat.StartsWith("a_003702b"))
                SetMetal(bm, new Color("#262b33"), 0.92f, 0.19f, 0.42f, 0.08f);
            else
                SetMetal(bm, new Color("#aeb7c3"), 0.94f, 0.16f, 0.45f, 0.08f);
        }
        else if (mat.StartsWith("a_001dd8e0"))
        {
            SetPaint(bm, def.Accent, 0.34f, 0.20f, 0.86f, 0.055f, 0.10f);
            if (mat == "a_001dd8e00") bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat is "DISK" or "susp_metal")
        {
            SetMetal(bm, new Color("#6f7782"), 0.88f, 0.28f, 0.12f, 0.12f);
        }
        else if (mat is "metal" or "MIRROR" or "inner_mirror" or "cengine" or "siny")
        {
            if (mat is "inner_mirror" or "siny" or "MIRROR")
                SetMetal(bm, new Color("#b9c2ce"), 0.72f, 0.28f, 0.08f, 0.12f);
            else
                SetMetal(bm, new Color("#8c96a4"), 0.82f, 0.26f, 0.2f, 0.10f);
        }
        else if (mat is "STEE" or "moket2_grey30" or "moket2_grey31" or "INTOR" or "roro")
        {
            SetMatte(bm, mat == "STEE" ? new Color("#171a1e") : new Color("#20242a"),
                mat == "moket2_grey31" ? 0.82f : 0.62f, mat == "STEE" ? 0.03f : 0.08f);
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat == "yellow")
        {
            SetPaint(bm, def.Accent, 0.36f, 0.19f, 0.88f, 0.055f, 0.10f);
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else
        {
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
    }

    private static void SetPaint(BaseMaterial3D bm, Color albedo, float metallic, float roughness, float clearcoat = 0.95f, float clearcoatRoughness = 0.045f, float rim = 0.14f)
    {
        bm.AlbedoColor = albedo;
        bm.Metallic = metallic;
        bm.Roughness = roughness;
        bm.MetallicSpecular = 0.62f;
        bm.ClearcoatEnabled = true;
        bm.Clearcoat = clearcoat;
        bm.ClearcoatRoughness = clearcoatRoughness;
        bm.RimEnabled = true;
        bm.Rim = rim;
        bm.RimTint = 0.58f;
    }

    private static Color ShowroomPaintBoost(Color color)
    {
        color.ToHsv(out float hue, out float saturation, out float value);
        saturation += 0.22f * saturation * (1f - saturation);
        value += 0.34f * value * (1f - value);
        return Color.FromHsv(hue, saturation, value, color.A);
    }

    private static void SetMetal(BaseMaterial3D bm, Color albedo, float metallic, float roughness, float clearcoat = 0f, float clearcoatRoughness = 0.1f)
    {
        bm.AlbedoColor = albedo;
        bm.Metallic = metallic;
        bm.Roughness = roughness;
        bm.MetallicSpecular = 0.55f;
        bm.ClearcoatEnabled = clearcoat > 0f;
        bm.Clearcoat = clearcoat;
        bm.ClearcoatRoughness = clearcoatRoughness;
    }

    private static void SetMatte(BaseMaterial3D bm, Color albedo, float roughness, float metallic = 0f)
    {
        bm.AlbedoColor = albedo;
        bm.Metallic = metallic;
        bm.Roughness = roughness;
        bm.MetallicSpecular = 0.38f;
        bm.ClearcoatEnabled = false;
        bm.RimEnabled = false;
    }

    private static void SetGlass(BaseMaterial3D bm, Color tint, float alpha, float metallic = 0.38f, float roughness = 0.045f)
    {
        Color c = tint;
        c.A = alpha;
        bm.AlbedoColor = c;
        bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
        bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        bm.Metallic = metallic;
        bm.Roughness = roughness;
        bm.MetallicSpecular = 0.70f;
        bm.ClearcoatEnabled = true;
        bm.Clearcoat = 0.9f;
        bm.ClearcoatRoughness = 0.025f;
        bm.RimEnabled = true;
        bm.Rim = 0.16f;
        bm.RimTint = 0.38f;
    }

    private static void SetEmission(BaseMaterial3D bm, Color albedo, Color emission, float energy, float roughness = 0.16f)
    {
        bm.AlbedoColor = albedo;
        bm.Metallic = 0.05f;
        bm.Roughness = roughness;
        bm.EmissionEnabled = true;
        bm.Emission = emission;
        bm.EmissionEnergyMultiplier = energy;
        bm.ClearcoatEnabled = true;
        bm.Clearcoat = 0.85f;
        bm.ClearcoatRoughness = 0.04f;
    }

    private static void ApplyFerrariMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        switch (mat)
        {
            case "body_color":
                if (showroom)
                {
                    SetPaint(bm, ShowroomPaintBoost(def.Primary), 0.32f, 0.13f, 0.96f, 0.025f, 0.16f);
                    bm.MetallicSpecular = 0.60f;
                    bm.RimTint = 0.72f;
                }
                else
                {
                    SetPaint(bm, def.Primary, 0.28f, 0.50f, 0.20f, 0.25f, 0.07f);
                    bm.MetallicSpecular = 0.34f;
                }
                bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
                break;
            case "glass_gray":
                SetGlass(bm, new Color(0.035f, 0.065f, 0.09f), 0.32f, 0.42f, 0.035f);
                bm.Metallic = 0.10f;
                bm.Roughness = 0.16f;
                bm.MetallicSpecular = 0.42f;
                bm.Clearcoat = 0.22f;
                bm.ClearcoatRoughness = 0.15f;
                bm.Rim = 0.05f;
                break;
            case "projector_glass":
                SetEmission(bm, new Color(0.78f, 0.88f, 1.0f), new Color(0.78f, 0.9f, 1.0f), 0.9f, 0.08f);
                bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                bm.AlbedoColor = new Color(0.72f, 0.83f, 0.96f, 0.42f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                break;
            case "taillight_glass":
                if (node.Contains("steering"))
                {
                    SetEmission(bm, new Color("#5a080d"), new Color(1.0f, 0.08f, 0.1f), 0.65f, 0.22f);
                }
                else
                {
                    SetEmission(bm, new Color("#5d0307"), new Color(1.0f, 0.025f, 0.04f), 1.05f, 0.18f);
                }
                bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
                break;
            case "turn_signal_led":
                SetEmission(bm, new Color("#e4781c"), new Color(1.0f, 0.38f, 0.04f), 0.55f, 0.16f);
                break;
            case "tires":
                if (node.Contains("tire"))
                {
                    SetMatte(bm, new Color("#0b0c0f"), 0.90f, 0f);
                    bm.MetallicSpecular = 0.24f;
                }
                else
                {
                    SetMatte(bm, new Color("#15171b"), 0.56f, 0.05f);
                }
                break;
            case "carbon_fiber":
                SetPaint(bm, new Color("#12151a"), 0.36f, 0.25f, 0.75f, 0.075f, 0.08f);
                bm.MetallicSpecular = 0.48f;
                break;
            case "metal_chrome":
                SetMetal(bm, new Color("#b8c0ca"), 0.90f, 0.24f);
                break;
            case "metal_gray":
                if (node.StartsWith("brake"))
                    SetMetal(bm, new Color("#565d67"), 0.85f, 0.34f);
                else if (node == "metal")
                    SetMetal(bm, new Color("#3f4650"), 0.55f, 0.42f);
                else
                    SetMetal(bm, new Color("#b8c1cd"), 0.94f, 0.18f, 0.30f, 0.12f);
                break;
            case "leather_red":
                SetMatte(bm, new Color("#5c171d"), 0.58f);
                break;
            case "leather":
                SetMatte(bm, new Color("#1d1e22"), 0.68f);
                break;
            case "interior_dark":
                SetMatte(bm, new Color("#14161a"), 0.76f);
                break;
            case "interior_light":
                SetMatte(bm, new Color("#242830"), 0.64f, 0.04f);
                break;
            case "carpet":
                SetMatte(bm, new Color("#101114"), 0.96f);
                break;
            case "plastic_gray":
                SetMatte(bm, new Color("#21252b"), 0.48f, 0.06f);
                break;
            case "ferrari_yellow":
                SetPaint(bm, new Color("#d7a500"), 0.45f, 0.21f, 0.9f, 0.055f, 0.10f);
                break;
            case "_0098_dodgerblue":
                SetPaint(bm, new Color("#2b6fa8"), 0.38f, 0.24f, 0.8f, 0.06f, 0.08f);
                break;
        }
    }

    private static void ApplyAudiMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def)
    {
        if (mat == "audi_90_paint")
        {
            bm.AlbedoColor = def.Primary;
            bm.Metallic = 0.36f;
            bm.Roughness = 0.42f;
            bm.MetallicSpecular = 0.62f;
            bm.ClearcoatEnabled = true;
            bm.Clearcoat = 0.70f;
            bm.ClearcoatRoughness = 0.18f;
            bm.RimEnabled = true;
            bm.Rim = 0.06f;
            bm.RimTint = 0.55f;
        }
        else if (mat == "audi_90_paint_black")
        {
            SetPaint(bm, new Color("#0e1013"), 0.35f, 0.13f, 0.95f, 0.045f, 0.12f);
        }
        else if (mat == "audi_90_paint_silver")
        {
            SetPaint(bm, new Color("#e4e8ef"), 0.78f, 0.25f, 0.90f, 0.075f, 0.10f);
        }
        else if (mat is "audi_90_lights" or "audi_90_taillights" or "audi_90_reverselights")
        {
            if (bm.EmissionEnabled) bm.EmissionEnergyMultiplier = Mathf.Max(bm.EmissionEnergyMultiplier, mat == "audi_90_taillights" ? 2.0f : 1.6f);
            bm.Roughness = 0.12f;
        }
        else if (mat == "generic_windows")
        {
            SetGlass(bm, new Color(0.075f, 0.12f, 0.16f), 0.24f, 0.24f, 0.055f);
            if (bm.AlbedoTexture != null) bm.AlbedoTexture = null;
        }
        else if (mat == "generic_gauge_glass.001")
        {
            SetGlass(bm, new Color(0.06f, 0.10f, 0.13f), 0.24f, 0.20f, 0.05f);
        }
        else if (mat is "generic_tire_goodyear" or "generic_tread_slick")
        {
            bm.Metallic = 0.12f;
            bm.Roughness = 0.88f;
            bm.MetallicSpecular = 0.25f;
        }
        else if (mat == "generic_mirror_skin")
        {
            SetMetal(bm, new Color("#cdd6e2"), 1.0f, 0.025f);
        }
        else if (mat == "carbon_fibre")
        {
            bm.Roughness = 0.32f;
            bm.Metallic = 0.55f;
            bm.ClearcoatEnabled = true;
            bm.Clearcoat = 0.8f;
            bm.ClearcoatRoughness = 0.07f;
        }
    }

    private static void ApplyCorvetteMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        switch (mat)
        {
            case "car_paint":
                SetPaint(bm, showroom ? ShowroomPaintBoost(def.Primary) : def.Primary,
                    0.44f, showroom ? 0.13f : 0.26f, 0.98f, showroom ? 0.025f : 0.045f, 0.14f);
                if (showroom)
                {
                    bm.MetallicSpecular = 0.64f;
                    bm.RimTint = 0.72f;
                }
                bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
                break;
            case "car_paint_2":
            case "side_mirrors":
                SetPaint(bm, def.Secondary, 0.42f, 0.24f, 0.88f, 0.055f, 0.08f);
                break;
            case "windows":
                SetGlass(bm, new Color(0.025f, 0.045f, 0.065f), 0.34f, 0.30f, 0.035f);
                break;
            case "headlight_cover":
            case "main_headlight_lens":
                SetGlass(bm, new Color(0.20f, 0.27f, 0.34f), 0.30f, 0.40f, 0.04f);
                break;
            case "tail_lights_red_cover":
            case "tail_lights_red_cover_2":
                SetEmission(bm, new Color("#7d0710"), new Color(1.0f, 0.035f, 0.055f), 1.5f, 0.10f);
                bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                bm.AlbedoColor = new Color(0.58f, 0.025f, 0.035f, 0.52f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                break;
            case "tail_lights_white_cover":
                SetGlass(bm, new Color(0.72f, 0.74f, 0.76f), 0.26f, 0.34f, 0.07f);
                break;
            case "daylight_cover":
                SetEmission(bm, new Color("#fff4df"), new Color(1.0f, 0.91f, 0.76f), showroom ? 0.35f : 1.15f, 0.09f);
                bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                bm.AlbedoColor = new Color(0.94f, 0.91f, 0.82f, 0.42f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                break;
            case "blinker_glass_cover":
                SetEmission(bm, new Color("#f6a326"), new Color(1.0f, 0.46f, 0.05f), 0.45f, 0.08f);
                bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                bm.AlbedoColor = new Color(0.95f, 0.50f, 0.08f, 0.42f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                break;
            case "tirematerial":
            case "rubber":
                SetMatte(bm, new Color("#090b0e"), 0.90f, 0f);
                bm.MetallicSpecular = 0.22f;
                break;
            case "brake_disc":
                SetMetal(bm, new Color("#6f7680"), 0.88f, 0.34f);
                break;
            case "brake_caliper":
                SetPaint(bm, def.Primary, 0.28f, 0.25f, 0.72f, 0.08f, 0.06f);
                break;
            case "chrome":
            case "exhaust":
                SetMetal(bm, new Color("#c6ced8"), 1.0f, 0.11f, 0.50f, 0.06f);
                break;
            case "lug_nuts":
            case "exhaust_housing":
                SetMetal(bm, new Color("#343a42"), 0.86f, 0.22f, 0.30f, 0.08f);
                break;
            case "glossy_plastic":
            case "windowborder":
                SetPaint(bm, new Color("#080a0d"), 0.26f, 0.15f, 0.86f, 0.045f, 0.10f);
                break;
            case "plastic":
            case "mesh":
            case "wipers":
            case "undercarriage":
            case "interior":
                SetMatte(bm, new Color("#12151a"), mat == "interior" ? 0.78f : 0.56f, 0.04f);
                break;
            case "shadow":
                SetMatte(bm, new Color("#050607"), 0.96f);
                break;
        }
    }

    private static void ApplyCamaroMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def, bool showroom)
    {
        if (mat.Contains("pneu.") || mat == "pzeo.001")
        {
            SetMatte(bm, new Color("#090b0e"), 0.92f, 0f);
            bm.MetallicSpecular = 0.20f;
        }
        else if (mat.StartsWith("crbn_jante"))
        {
            SetMetal(bm, new Color("#171b21"), 0.82f, 0.25f, 0.62f, 0.075f);
        }
        else if (mat.StartsWith("plaquette_de_frein"))
        {
            SetMetal(bm, new Color("#707781"), 0.86f, 0.30f);
        }
        else if (mat.StartsWith("jente.") || mat is "material.025" or "material.061" or "material.059" or "material.060")
        {
            SetMetal(bm, new Color("#232830"), 0.88f, 0.20f, 0.35f, 0.09f);
        }
        else if (mat == "material.014")
        {
            SetEmission(bm, new Color("#af0b12"), new Color(1.0f, 0.035f, 0.045f), 2.1f, 0.10f);
        }
        else if (mat == "material.018")
        {
            SetEmission(bm, new Color("#d7e8f5"), new Color(0.82f, 0.92f, 1.0f), 1.3f, 0.08f);
        }
        else if (mat is "material.008" or "material.010")
        {
            SetEmission(bm, mat == "material.008" ? new Color("#8c0a0b") : new Color("#d05714"),
                mat == "material.008" ? new Color(1f, 0.04f, 0.04f) : new Color(1f, 0.36f, 0.06f), 0.85f, 0.09f);
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        else if (mat == "material.015")
        {
            SetGlass(bm, new Color(0.025f, 0.04f, 0.055f), 0.34f, 0.34f, 0.035f);
        }
        else if (mat == "material" && bm.AlbedoTexture != null)
        {
            bm.Roughness = showroom ? 0.20f : 0.26f;
            bm.Metallic = Mathf.Max(bm.Metallic, 0.34f);
            bm.ClearcoatEnabled = true;
            bm.Clearcoat = 0.88f;
            bm.ClearcoatRoughness = 0.055f;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat == "material.001")
        {
            SetPaint(bm, def.Secondary, 0.38f, 0.28f, 0.78f, 0.08f, 0.06f);
        }
        else if (mat == "material.006")
        {
            SetMetal(bm, new Color("#2e333a"), 0.62f, 0.34f);
        }
        else if (mat.StartsWith("visse"))
        {
            SetMetal(bm, new Color("#8e96a1"), 0.92f, 0.18f);
        }
    }

    private static void ApplyLegacyOffroadMaterial(BaseMaterial3D bm, string mat, string node, bool showroom)
    {
        switch (mat)
        {
            case "material.003":
                if (showroom)
                {
                    SetPaint(bm, new Color("#b5410d"), 0.36f, 0.42f, 0.22f, 0.25f, 0.06f);
                    bm.MetallicSpecular = 0.34f;
                }
                else
                {
                    SetPaint(bm, new Color("#c34a10"), 0.36f, 0.42f, 0.22f, 0.24f, 0.07f);
                    bm.MetallicSpecular = 0.36f;
                }
                bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
                break;
            case "material.001":
                SetMatte(bm, new Color("#1a1d21"), 0.64f, 0.05f);
                break;
            case "material.002":
                SetMatte(bm, new Color("#292e35"), 0.46f, 0.16f);
                break;
            case "material.004":
                SetMatte(bm, new Color("#0d0f12"), 0.80f);
                break;
            case "material.005":
                SetMetal(bm, new Color("#3f454d"), 0.68f, 0.34f);
                break;
            case "material.006":
                SetMatte(bm, new Color("#090b0d"), 0.92f);
                bm.MetallicSpecular = 0.22f;
                break;
            case "material.007":
                SetMetal(bm, new Color("#7c8693"), 0.96f, 0.155f, 0.42f, 0.10f);
                break;
            case "material.008":
                if (showroom)
                {
                    SetMatte(bm, new Color("#1d2025"), 0.80f, 0.04f);
                    bm.MetallicSpecular = 0.22f;
                }
                else
                {
                    SetMatte(bm, new Color("#1d2025"), 0.50f, 0.14f);
                }
                break;
            case "material.009":
                SetMatte(bm, new Color("#111418"), 0.70f, 0.06f);
                break;
            case "material.010":
                SetMetal(bm, new Color("#5d646e"), 0.88f, 0.27f);
                break;
            case "material.011":
                SetPaint(bm, new Color("#a51d14"), 0.50f, 0.24f, 0.65f, 0.08f, 0.08f);
                break;
            case "material.012":
                if (showroom) SetMetal(bm, new Color("#7d8590"), 0.40f, 0.42f, 0.10f, 0.20f);
                else SetMetal(bm, new Color("#7d8590"), 0.78f, 0.23f);
                break;
            case "material.013":
                if (showroom) SetMetal(bm, new Color("#8e98a6"), 0.70f, 0.32f, 0.12f, 0.18f);
                else SetMetal(bm, new Color("#cfd6e0"), 1.0f, 0.07f, 0.4f, 0.05f);
                break;
            case "material.014":
                if (showroom)
                {
                    SetMatte(bm, new Color("#cfd8e0"), 0.30f, 0.12f);
                    bm.MetallicSpecular = 0.34f;
                    bm.EmissionEnabled = false;
                    bm.EmissionEnergyMultiplier = 0f;
                }
                else
                {
                    SetEmission(bm, new Color("#fff7ea"), new Color(1.0f, 0.91f, 0.78f), 1.9f, 0.12f);
                    bm.Metallic = 0f;
                }
                break;
            case "material.015":
                if (showroom) SetMatte(bm, new Color("#b86a24"), 0.42f, 0.10f);
                else SetEmission(bm, new Color("#ff8c22"), new Color(1.0f, 0.42f, 0.06f), 1.25f, 0.12f);
                if (showroom) bm.EmissionEnabled = false;
                break;
            case "ayna":
            case "fake_glass":
                if (showroom)
                {
                    SetMatte(bm, new Color(0.018f, 0.03f, 0.045f), 0.52f, 0.10f);
                    bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                }
                else
                {
                    bm.AlbedoColor = new Color(0.018f, 0.03f, 0.045f, 1f);
                    bm.Transparency = BaseMaterial3D.TransparencyEnum.Disabled;
                    bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                    bm.Metallic = 0.55f;
                    bm.Roughness = 0.07f;
                    bm.MetallicSpecular = 0.60f;
                    bm.ClearcoatEnabled = true;
                    bm.Clearcoat = 0.82f;
                    bm.ClearcoatRoughness = 0.055f;
                    bm.RimEnabled = true;
                    bm.Rim = 0.12f;
                    bm.RimTint = 0.42f;
                }
                break;
            case "glow_glass":
                if (showroom) SetMatte(bm, new Color("#16222c"), 0.46f, 0.12f);
                else SetPaint(bm, new Color("#16222c"), 0.56f, 0.11f, 0.82f, 0.045f, 0.14f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
                break;
            case "cyra":
                if (showroom) SetMatte(bm, new Color("#cfd8e0"), 0.42f, 0.10f);
                else SetEmission(bm, new Color("#fff1da"), new Color(1.0f, 0.92f, 0.78f), 2.1f, 0.10f);
                if (showroom) bm.EmissionEnabled = false;
                break;
        }
    }

    private static void ApplySupraMaterial(BaseMaterial3D bm, string mat, string node, VehicleDef def)
    {
        if (mat.Contains("carpaint"))
        {
            SetPaint(bm, new Color("#0f7d84"), 0.44f, 0.22f, 0.68f, 0.095f, 0.14f);
            bm.Rim = 0.22f;
            bm.RimTint = 0.38f;
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat.Contains("_tire."))
        {
            SetMatte(bm, new Color("#0a0c0f"), 0.90f, 0f);
            bm.MetallicSpecular = 0.22f;
        }
        else if (mat.Contains("_rimdark."))
        {
            SetMetal(bm, new Color("#2c313a"), 0.96f, 0.18f, 0.42f, 0.10f);
        }
        else if (mat.Contains("_rimb."))
        {
            SetMetal(bm, new Color("#c4cad3"), 1.0f, 0.15f, 0.45f, 0.09f);
        }
        else if (mat.Contains("_chrome."))
        {
            float alpha = Mathf.Clamp(bm.AlbedoColor.A, 0.16f, 0.28f);
            SetGlass(bm, new Color(0.45f, 0.53f, 0.62f), alpha, 0.88f, 0.075f);
        }
        else if (mat.EndsWith("_glass_clear.001") || mat.EndsWith("_glass_clear.002"))
        {
            if (mat.EndsWith(".002"))
            {
                SetEmission(bm, new Color("#ff8b1c"), new Color(1.0f, 0.38f, 0.03f), 0.85f, 0.07f);
                bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
                bm.AlbedoColor = new Color(0.9f, 0.36f, 0.06f, 0.44f);
                bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            }
            else
            {
                SetGlass(bm, new Color(0.075f, 0.11f, 0.14f), 0.23f, 0.36f, 0.035f);
            }
        }
        else if (mat.Contains("_glass_dark."))
        {
            SetGlass(bm, new Color(0.025f, 0.04f, 0.055f), 0.25f, 0.38f, 0.035f);
        }
        else if (mat.Contains("_glass_orange_bump"))
        {
            SetEmission(bm, new Color("#ff881d"), new Color(1.0f, 0.36f, 0.03f), 0.75f, 0.055f);
            bm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
            bm.AlbedoColor = new Color(0.92f, 0.38f, 0.07f, 0.48f);
            bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        else if (mat.Contains("_lightingred."))
        {
            SetEmission(bm, new Color("#52050a"), new Color(1.0f, 0.035f, 0.055f), 2.4f, 0.11f);
            bm.CullMode = BaseMaterial3D.CullModeEnum.Back;
        }
        else if (mat.Contains("_reflectled.") || mat.Contains("_display_"))
        {
            if (bm.EmissionEnabled) bm.EmissionEnergyMultiplier = Mathf.Min(bm.EmissionEnergyMultiplier, 1.6f);
        }
        else if (mat.Contains("_plasticglossy."))
        {
            SetPaint(bm, new Color("#111419"), 0.28f, 0.22f, 0.70f, 0.065f, 0.10f);
        }
        else if (mat.Contains("_plasticblack."))
        {
            SetPaint(bm, new Color("#101317"), 0.22f, 0.30f, 0.58f, 0.085f, 0.08f);
        }
        else if (mat.Contains("_plasticblack_in.") || mat.Contains("_plastic_int.") || mat.Contains("_plasticblack_matt.") || mat.Contains("_plasticblackd.") || mat.Contains("_plasticblack_perf"))
        {
            SetMatte(bm, new Color("#121418"), mat.Contains("_matt.") ? 0.86f : 0.62f, 0.04f);
        }
        else if (mat.Contains("_plastic_int_tex."))
        {
            bm.Metallic = 0.08f;
            bm.Roughness = 0.50f;
        }
        else if (mat == "color_a11.001")
        {
            SetPaint(bm, new Color("#b8111e"), 0.56f, 0.21f, 0.80f, 0.065f, 0.10f);
        }
        else if (mat == "gold.001")
        {
            SetMetal(bm, new Color("#c7a35d"), 0.92f, 0.22f);
        }
        else if (mat == "material.004")
        {
            SetMetal(bm, new Color("#b7bec8"), 0.86f, 0.18f, 0.65f, 0.065f);
        }
        else if (mat.Contains("_leatherred."))
        {
            SetMatte(bm, new Color("#4b0d12"), 0.63f);
        }
        else if (mat.Contains("_leather."))
        {
            SetMatte(bm, new Color("#18191c"), 0.67f);
        }
        else if (mat.Contains("_rim") && bm.AlbedoTexture == null)
        {
            bm.Metallic = Mathf.Max(bm.Metallic, 0.88f);
            bm.Roughness = Mathf.Min(bm.Roughness, 0.22f);
        }
    }

    /* ------------------------------------------------------------------ */
    /* C# 高精度程序化车身（放样曲面）                                      */
    /* ------------------------------------------------------------------ */

    private static StandardMaterial3D Matte(Color c, float rough = 0.55f, float metal = 0.2f) => new()
    {
        AlbedoColor = c,
        Roughness = rough,
        Metallic = metal,
    };

    private void BuildProcedural(VehicleDef def)
    {
        float L = def.CarLength;
        float halfLen = L * 0.5f;
        float W = def.CarWidth;
        float halfW = W * 0.5f;
        float H = def.CarHeight;
        bool suv = def.CarHeight > 1.6f;
        float c0 = suv ? 0.30f : 0.125f;
        float beltBase = suv ? 1.02f : Mathf.Min(0.80f, H * 0.60f);
        float roofPeak = H;
        float zF = def.WheelBase * 0.5f + 0.04f;
        float zR = -def.WheelBase * 0.5f + 0.04f;
        float wr = def.WheelRadius;

        float ZRearBase = suv ? -halfLen * 0.90f : -halfLen * 0.64f;
        float ZRoofRear = suv ? -halfLen * 0.72f : -halfLen * 0.30f;
        float ZRoofFront = suv ? halfLen * 0.06f : halfLen * 0.10f;
        float ZWindBase = suv ? halfLen * 0.38f : halfLen * 0.47f;

        float SideW(float z)
        {
            float u = z / halfLen;
            float profile;
            if (u < -0.75f) profile = Mathf.Lerp(0.72f, 0.965f, Mathf.SmoothStep(0f, 1f, (u + 1f) / 0.25f));
            else if (u < 0.62f) profile = 1.0f - 0.035f * Mathf.Pow(Mathf.Abs(u - 0.05f) / 0.6f, 1.6f);
            else profile = Mathf.Lerp(0.96f, suv ? 0.82f : 0.70f, Mathf.SmoothStep(0f, 1f, (u - 0.62f) / 0.38f));
            float fenderF = 0.032f * Mathf.Exp(-Mathf.Pow((z - zF) / 0.48f, 2f));
            float fenderR = suv ? 0.03f : 0.048f;
            float fender = fenderR * Mathf.Exp(-Mathf.Pow((z - zR) / 0.52f, 2f));
            return halfW * (0.90f * profile) + fenderF + fender;
        }
        float BottomY(float z)
        {
            float u = Mathf.Abs(z / halfLen);
            return c0 + 0.035f * u * u + (suv ? 0.06f : 0.02f) * Mathf.Exp(-Mathf.Pow((z - zF) / 0.4f, 2f));
        }
        float BeltY(float z)
        {
            float u = z / halfLen;
            float y;
            if (u < -0.55f) y = beltBase + (suv ? 0.02f : 0.075f) * Mathf.SmoothStep(0f, 1f, (-0.55f - u) / 0.35f);
            else if (u < 0.35f) y = beltBase + 0.015f * Mathf.Sin((u + 0.55f) * Mathf.Pi);
            else y = beltBase - (suv ? 0.05f : 0.14f) * Mathf.SmoothStep(0f, 1f, (u - 0.35f) / 0.65f);
            return y + 0.035f * Mathf.Exp(-Mathf.Pow((z - zR) / 0.5f, 2f)) + 0.02f * Mathf.Exp(-Mathf.Pow((z - zF) / 0.5f, 2f));
        }
        float RoofY(float z)
        {
            float b = BeltY(z);
            if (z >= ZWindBase) return b + 0.03f;
            if (z >= ZRoofFront)
            {
                float t = Mathf.Clamp((ZWindBase - z) / Mathf.Max(0.05f, ZWindBase - ZRoofFront), 0f, 1f);
                return Mathf.Lerp(b + 0.035f, roofPeak, Mathf.Pow(Mathf.SmoothStep(0f, 1f, t), 0.78f));
            }
            if (z >= ZRoofRear)
            {
                float t = (z - ZRoofRear) / Mathf.Max(0.05f, ZRoofFront - ZRoofRear);
                return roofPeak - 0.015f * Mathf.Sin(t * Mathf.Pi);
            }
            if (z > ZRearBase)
            {
                float t = Mathf.Clamp((z - ZRearBase) / Mathf.Max(0.05f, ZRoofRear - ZRearBase), 0f, 1f);
                return Mathf.Lerp(b + (suv ? 0.10f : 0.045f), roofPeak, Mathf.SmoothStep(0f, 1f, t));
            }
            return b + (suv ? 0.10f : 0.04f);
        }
        float RoofW(float z, float sideW, float beltY, float roofY)
        {
            float rise = roofY - beltY;
            if (rise < 0.07f) return sideW * Mathf.Lerp(0.58f, 0.42f, Mathf.Clamp((z - ZWindBase) / Mathf.Max(0.2f, halfLen - ZWindBase), 0f, 1f));
            return sideW * Mathf.Clamp(0.56f + 0.10f * Mathf.SmoothStep(0f, 1f, rise / 0.35f), 0.5f, 0.72f);
        }

        // 生成 21 点环形截面
        Vector3[] Ring(float z)
        {
            float sw = SideW(z);
            float bw = sw * 0.94f;
            float by = BottomY(z);
            float ty = BeltY(z);
            float ry = Mathf.Max(ty + 0.02f, RoofY(z));
            float rw = RoofW(z, sw, ty, ry);
            float crown = 0.02f;
            var pos = new Vector2[11]; // x, y
            pos[0] = new Vector2(0f, by);
            pos[1] = new Vector2(bw * 0.55f, by);
            pos[2] = new Vector2(bw * 0.93f, by + 0.035f);
            pos[3] = new Vector2(sw * 0.985f, by + (ty - by) * 0.42f);
            pos[4] = new Vector2(sw, ty - 0.12f);
            pos[5] = new Vector2(sw, ty);
            pos[6] = new Vector2(Mathf.Lerp(sw, rw, 0.55f), Mathf.Lerp(ty, ry, 0.44f));
            pos[7] = new Vector2(Mathf.Lerp(sw, rw, 0.92f), Mathf.Lerp(ty, ry, 0.82f));
            pos[8] = new Vector2(rw, ry - 0.038f);
            pos[9] = new Vector2(rw * 0.62f, ry - 0.012f - crown * 0.15f);
            pos[10] = new Vector2(0f, ry - crown);
            var ring = new Vector3[21];
            for (int k = 0; k <= 10; k++) ring[k] = new Vector3(pos[k].X, pos[k].Y, z);
            for (int k = 1; k <= 10; k++) ring[10 + k] = new Vector3(-pos[10 - k].X, pos[10 - k].Y, z);
            return ring;
        }

        int ringCount = 48;
        var rings = new Vector3[ringCount][];
        for (int i = 0; i < ringCount; i++)
        {
            // 两端更密，中段稍疏
            float a = i / (float)(ringCount - 1);
            float z = Mathf.Lerp(-halfLen, halfLen, a);
            rings[i] = Ring(z);
        }
        var stBody = new SurfaceTool();
        stBody.Begin(Mesh.PrimitiveType.Triangles);
        var stGlass = new SurfaceTool();
        stGlass.Begin(Mesh.PrimitiveType.Triangles);

        bool StripIsGlass(int j, int i)
        {
            // 侧窗条带：j=6,7（正 X）与镜像 j=11,12（负 X）；前后挡风：j=8,9,10
            bool side = j == 6 || j == 7 || j == 11 || j == 12;
            bool top = j == 8 || j == 9 || j == 10;
            if (!side && !top) return false;
            float zA = rings[i][0].Z, zB = rings[i + 1][0].Z;
            float zc = (zA + zB) * 0.5f;
            float rise = RoofY(zc) - BeltY(zc);
            if (rise < 0.08f) return false;
            if (side)
            {
                bool inCabin = zc > ZRoofRear + (ZRearBase - ZRoofRear) * 0.30f && zc < ZRoofFront + (ZWindBase - ZRoofFront) * 0.50f;
                return inCabin;
            }
            bool windshield = zc >= ZRoofFront - 0.02f && zc <= ZWindBase + 0.02f;
            bool rearGlass = zc >= ZRearBase - 0.02f && zc <= ZRoofRear + 0.02f;
            return windshield || rearGlass;
        }

        Color paintCol = def.Primary;
        for (int i = 0; i < ringCount - 1; i++)
        {
            for (int j = 0; j < 21; j++)
            {
                int jn = (j + 1) % 21;
                Vector3 a = rings[i][j], b = rings[i][jn], c = rings[i + 1][j], d = rings[i + 1][jn];
                bool glass = StripIsGlass(j, i);
                if (glass)
                {
                    void V(Vector3 p)
                    {
                        stGlass.SetUV(new Vector2((p.X + halfW) / W, (p.Z + halfLen) / L));
                        stGlass.SetColor(new Color(1f, 1f, 1f, 1f));
                        stGlass.AddVertex(p);
                    }
                    V(a); V(b); V(c);
                    V(b); V(d); V(c);
                }
                else
                {
                    float yAvg = (a.Y + b.Y + c.Y + d.Y) * 0.25f;
                    Color col = paintCol;
                    // 下部裙边略深，形成视觉重心。
                    float shade = Mathf.Clamp(0.72f + 0.34f * Mathf.Clamp((yAvg - c0) / Mathf.Max(0.2f, H - c0), 0f, 1f), 0.72f, 1.08f);
                    col = new Color(paintCol.R * shade, paintCol.G * shade, paintCol.B * shade, 1f);
                    void V(Vector3 p)
                    {
                        stBody.SetUV(new Vector2((p.X + halfW) / W, (p.Z + halfLen) / L));
                        stBody.SetColor(col);
                        stBody.AddVertex(p);
                    }
                    V(a); V(b); V(c);
                    V(b); V(d); V(c);
                }
            }
        }
        // 首尾封口
        void Cap(int ringIdx, bool flip)
        {
            var ring = rings[ringIdx];
            Vector3 center = Vector3.Zero;
            for (int k = 0; k < 21; k++) center += ring[k];
            center /= 21f;
            center.Y = (ring[0].Y + ring[10].Y + ring[5].Y) / 3f;
            for (int k = 0; k < 21; k++)
            {
                Vector3 a = ring[k], b = ring[(k + 1) % 21];
                stBody.SetColor(paintCol * 0.75f);
                stBody.SetUV(new Vector2(0.5f, 0.5f));
                if (flip) { stBody.AddVertex(center); stBody.AddVertex(b); stBody.AddVertex(a); }
                else { stBody.AddVertex(center); stBody.AddVertex(a); stBody.AddVertex(b); }
            }
        }
        Cap(0, true);
        Cap(ringCount - 1, false);
        stBody.GenerateNormals();
        stGlass.GenerateNormals();
        Mesh bodyMesh = stBody.Commit();
        Mesh glassMesh = stGlass.Commit();

        var paintMat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White,
            VertexColorUseAsAlbedo = true,
            Metallic = 0.58f,
            Roughness = suv ? 0.32f : 0.22f,
            ClearcoatEnabled = true,
            Clearcoat = 0.9f,
            ClearcoatRoughness = 0.07f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.22f,
        };
        var glassMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.025f, 0.045f, 0.075f),
            Metallic = 0.82f,
            Roughness = 0.055f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        Material carbon = Matte(new Color("#111419"), 0.36f, 0.55f);
        Material black = Matte(new Color("#08090c"), 0.62f, 0.15f);
        Material chrome = Matte(new Color("#cfd6e0"), 0.16f, 0.96f);
        Material paintSolid = new StandardMaterial3D
        {
            AlbedoColor = def.Primary,
            Metallic = 0.55f,
            Roughness = 0.24f,
            ClearcoatEnabled = true,
            Clearcoat = 0.9f,
            ClearcoatRoughness = 0.08f,
        };
        Material accentPaint = new StandardMaterial3D
        {
            AlbedoColor = def.Accent,
            Metallic = 0.45f,
            Roughness = 0.3f,
            ClearcoatEnabled = true,
            Clearcoat = 0.7f,
        };
        var headMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.8f, 0.95f, 1f),
            EmissionEnabled = true,
            Emission = new Color(0.72f, 0.92f, 1f),
            EmissionEnergyMultiplier = 6.5f,
            Roughness = 0.2f,
        };
        _brakeMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.5f, 0.03f, 0.03f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.08f, 0.08f),
            EmissionEnergyMultiplier = 2.4f,
            Roughness = 0.25f,
        };

        var body = new MeshInstance3D { Name = "LoftBody", Mesh = bodyMesh, MaterialOverride = paintMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        BodyRoot.AddChild(body);
        if (glassMesh.GetSurfaceCount() > 0)
        {
            var gl = new MeshInstance3D { Name = "LoftGlass", Mesh = glassMesh, MaterialOverride = glassMat };
            BodyRoot.AddChild(gl);
        }

        // 车顶/发动机盖中央拉花条纹
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            float stripeW = suv ? 0.20f : 0.13f;
            float stripeOff = suv ? 0.22f : 0.17f;
            int segs = 52;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int s = 0; s < segs; s++)
                {
                    float z0 = Mathf.Lerp(-halfLen * 0.94f, halfLen * 0.95f, s / (float)segs);
                    float z1 = Mathf.Lerp(-halfLen * 0.94f, halfLen * 0.95f, (s + 1) / (float)segs);
                    float y0 = RoofY(z0) + 0.016f;
                    float y1 = RoofY(z1) + 0.016f;
                    float xc = side * stripeOff;
                    float xa = xc - stripeW * 0.5f, xb = xc + stripeW * 0.5f;
                    // 让条纹贴合车顶中央平面略微内收，不伸到侧面玻璃
                    Vector3 p00 = new(xa, y0, z0), p01 = new(xb, y0, z0), p10 = new(xa, y1, z1), p11 = new(xb, y1, z1);
                    st.SetColor(Colors.White);
                    st.SetNormal(Vector3.Up);
                    st.AddVertex(p00); st.AddVertex(p10); st.AddVertex(p01);
                    st.AddVertex(p01); st.AddVertex(p10); st.AddVertex(p11);
                }
            }
            Mesh stripeMesh = st.Commit();
            var stripeMat = new StandardMaterial3D { AlbedoColor = def.Id == "apex-gt" ? def.Accent : def.Secondary, Metallic = 0.4f, Roughness = 0.3f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            if (def.Id == "c7-grand-sport") stripeMat.AlbedoColor = def.Accent;
            BodyRoot.AddChild(new MeshInstance3D { Name = "RacingStripes", Mesh = stripeMesh, MaterialOverride = stripeMat });
        }

        // 前唇 / 侧裙 / 后扩散器
        float frontZ = halfLen - 0.10f;
        float noseY = BottomY(frontZ);
        void AddBox(string name, Vector3 size, Vector3 pos, Material mat, Vector3? rotDeg = null)
        {
            var mi = new MeshInstance3D { Name = name, Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
            if (rotDeg.HasValue) mi.RotationDegrees = rotDeg.Value;
            BodyRoot.AddChild(mi);
        }
        AddBox("FrontSplitter", new Vector3(W * 0.90f, 0.045f, 0.42f), new Vector3(0f, noseY - 0.005f, halfLen - 0.10f), carbon);
        for (int side = -1; side <= 1; side += 2)
        {
            AddBox("SideSkirt", new Vector3(0.075f, 0.065f, L * 0.50f), new Vector3(side * (halfW * 0.915f + 0.02f), c0 + 0.035f, 0.02f), carbon);
        }
        AddBox("RearDiffuser", new Vector3(W * 0.78f, 0.12f, 0.34f), new Vector3(0f, c0 + 0.08f, -halfLen + 0.11f), carbon);
        for (int k = -2; k <= 2; k++)
        {
            AddBox("DiffuserFin", new Vector3(0.035f, 0.16f, 0.38f), new Vector3(k * 0.19f, c0 + 0.075f, -halfLen + 0.08f), black);
        }

        // 前脸格栅与头灯 / 尾灯
        float noseBelt = BeltY(halfLen * 0.96f);
        AddBox("FrontGrille", new Vector3(W * 0.46f, 0.13f, 0.08f), new Vector3(0f, noseBelt - 0.15f, halfLen - 0.02f), black);
        for (int side = -1; side <= 1; side += 2)
        {
            AddBox("HeadLamp", new Vector3(0.40f, 0.065f, 0.09f), new Vector3(side * halfW * 0.60f, BeltY(halfLen * 0.84f) - 0.035f, halfLen * 0.882f), headMat, new Vector3(0f, side * 18f, side * -8f));
            AddBox("DrlStrip", new Vector3(0.30f, 0.028f, 0.05f), new Vector3(side * halfW * 0.62f, noseBelt - 0.095f, halfLen - 0.012f), headMat, new Vector3(0f, side * 12f, 0f));
            // 侧后视镜
            AddBox("Mirror", new Vector3(0.19f, 0.085f, 0.12f), new Vector3(side * (halfW + 0.08f), BeltY(ZWindBase - 0.10f) + 0.09f, ZWindBase - 0.14f), paintSolid);
            AddBox("MirrorStalk", new Vector3(0.12f, 0.035f, 0.05f), new Vector3(side * (halfW - 0.01f), BeltY(ZWindBase - 0.10f) + 0.06f, ZWindBase - 0.14f), carbon);
        }
        float rearZ = -halfLen + 0.015f;
        float rearBelt = BeltY(-halfLen * 0.93f);
        AddBox("TailLightBar", new Vector3(W * 0.70f, 0.055f, 0.055f), new Vector3(0f, rearBelt - 0.055f, rearZ - 0.008f), _brakeMat);
        for (int side = -1; side <= 1; side += 2)
        {
            AddBox("TailLampCorner", new Vector3(0.24f, 0.085f, 0.07f), new Vector3(side * halfW * 0.66f, rearBelt - 0.05f, rearZ + 0.035f), _brakeMat);
        }
        AddBox("RearPlate", new Vector3(0.42f, 0.12f, 0.025f), new Vector3(0f, c0 + 0.10f, rearZ - 0.045f), Matte(new Color("#dfe6ee"), 0.5f, 0.1f));
        // 排气尾管
        for (int k = 0; k < 4; k++)
        {
            float x = (k < 2 ? -1f : 1f) * (0.34f + (k % 2) * 0.16f);
            var ex = new MeshInstance3D
            {
                Name = "Exhaust",
                Mesh = new CylinderMesh { TopRadius = 0.052f, BottomRadius = 0.058f, Height = 0.20f, RadialSegments = 20 },
                MaterialOverride = chrome,
                Position = new Vector3(x, c0 + 0.095f, -halfLen + 0.035f),
                RotationDegrees = new Vector3(90f, 0f, 0f),
            };
            BodyRoot.AddChild(ex);
        }

        if (suv)
        {
            // 皮卡：车顶行李架 + 货斗防滚架 + 前防撞杠
            AddBox("RoofRack", new Vector3(W * 0.62f, 0.045f, L * 0.30f), new Vector3(0f, H + 0.06f, -0.35f), carbon);
            for (int side = -1; side <= 1; side += 2)
            {
                AddBox("RackRail", new Vector3(0.045f, 0.07f, L * 0.34f), new Vector3(side * W * 0.29f, H + 0.075f, -0.35f), carbon);
                AddBox("BedRollBar", new Vector3(0.07f, 0.42f, 0.09f), new Vector3(side * W * 0.37f, beltBase + 0.22f, -halfLen * 0.66f), carbon, new Vector3(-14f, 0f, 0f));
            }
            AddBox("RollBarTop", new Vector3(W * 0.78f, 0.06f, 0.09f), new Vector3(0f, beltBase + 0.42f, -halfLen * 0.70f), carbon);
            AddBox("BullBar", new Vector3(W * 0.62f, 0.065f, 0.08f), new Vector3(0f, noseBelt - 0.09f, halfLen + 0.06f), carbon);
            AddBox("SkidPlate", new Vector3(W * 0.62f, 0.04f, 0.5f), new Vector3(0f, c0 - 0.005f, halfLen - 0.25f), chrome);
        }
        else
        {
            // 超跑/跑车：固定式碳纤尾翼
            float wingY = BeltY(-halfLen * 0.86f) + (def.Id == "neon-rs" ? 0.26f : 0.22f);
            float wingZ = -halfLen + 0.24f;
            AddBox("RearWing", new Vector3(W * 0.86f, 0.045f, 0.30f), new Vector3(0f, wingY, wingZ), carbon, new Vector3(8f, 0f, 0f));
            for (int side = -1; side <= 1; side += 2)
            {
                AddBox("WingEndplate", new Vector3(0.035f, 0.17f, 0.34f), new Vector3(side * W * 0.43f, wingY + 0.015f, wingZ), carbon);
                AddBox("WingPylon", new Vector3(0.055f, 0.24f, 0.14f), new Vector3(side * W * 0.27f, wingY - 0.125f, wingZ + 0.02f), carbon);
            }
            // 发动机盖进气口
            AddBox("EngineVent", new Vector3(W * 0.26f, 0.028f, 0.42f), new Vector3(0f, BeltY(-halfLen * 0.66f) + 0.055f, -halfLen * 0.67f), black, new Vector3(-7f, 0f, 0f));
        }

        // 四轮：转向枢轴 → 滚动枢轴 → 轮胎/轮辋/辐条/刹车
        float trackHalf = halfW * (suv ? 0.93f : 0.92f);
        for (int axle = 0; axle < 2; axle++)
        {
            bool front = axle == 0;
            float z = front ? zF : zR;
            for (int side = -1; side <= 1; side += 2)
            {
                var steerPivot = new Node3D { Name = front ? $"FrontSteer{side}" : $"RearPivot{side}", Position = new Vector3(side * trackHalf, wr, z) };
                AddChild(steerPivot);
                var spin = new Node3D { Name = "Spin" };
                steerPivot.AddChild(spin);
                if (front) _frontSteer.Add(steerPivot);
                _spinPivots.Add(spin);
                float width = suv ? 0.34f : 0.29f;
                var rubber = new StandardMaterial3D { AlbedoColor = new Color("#0b0c0f"), Roughness = 0.86f, Metallic = 0.05f };
                var rim = new StandardMaterial3D { AlbedoColor = def.Id == "apex-gt" ? new Color("#b9bfc9") : def.Id == "redwood-r5" ? new Color("#d8dde4") : new Color("#2a2e36"), Roughness = 0.2f, Metallic = 0.94f };
                var tire = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = wr, BottomRadius = wr, Height = width, RadialSegments = 32, Rings = 3 },
                    MaterialOverride = rubber,
                    RotationDegrees = new Vector3(0f, 0f, 90f),
                };
                spin.AddChild(tire);
                // 胎壁外圈凸缘（宽体视觉）
                var sidewall = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = wr * 0.86f, BottomRadius = wr * 0.86f, Height = width + 0.015f, RadialSegments = 28 },
                    MaterialOverride = Matte(new Color("#17191e"), 0.8f, 0.1f),
                    RotationDegrees = new Vector3(0f, 0f, 90f),
                };
                spin.AddChild(sidewall);
                var rimCyl = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = wr * 0.70f, BottomRadius = wr * 0.70f, Height = width + 0.022f, RadialSegments = 28 },
                    MaterialOverride = rim,
                    RotationDegrees = new Vector3(0f, 0f, 90f),
                };
                spin.AddChild(rimCyl);
                var disc = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = wr * 0.62f, BottomRadius = wr * 0.62f, Height = width + 0.03f, RadialSegments = 24 },
                    MaterialOverride = Matte(new Color("#30343c"), 0.42f, 0.85f),
                    RotationDegrees = new Vector3(0f, 0f, 90f),
                };
                spin.AddChild(disc);
                var caliper = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(width + 0.04f, 0.13f, 0.085f) },
                    MaterialOverride = accentPaint,
                    Position = new Vector3(side * (width * 0.5f + 0.012f), wr * 0.34f, -0.03f),
                };
                spin.AddChild(caliper);
                // 10 辐轮毂（双面可见）
                for (int sp = 0; sp < 10; sp++)
                {
                    float ang = sp / 10f * Mathf.Pi * 2f;
                    var spoke = new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(width * 0.55f, 0.032f, wr * 0.62f) },
                        MaterialOverride = rim,
                        Position = new Vector3(side * (width * 0.20f), Mathf.Cos(ang) * wr * 0.34f, Mathf.Sin(ang) * wr * 0.34f),
                        Rotation = new Vector3(ang, 0f, 0f),
                    };
                    spin.AddChild(spoke);
                }
                var hub = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = wr * 0.17f, Height = wr * 0.34f, RadialSegments = 20, Rings = 10 },
                    MaterialOverride = rim,
                    Position = new Vector3(side * (width * 0.5f + 0.012f), 0f, 0f),
                };
                spin.AddChild(hub);
            }
        }
        GD.Print($"[VehicleVisual] {def.Id}: 使用 C# 放样高精度车身（GLB 不可用：{LoadInfo}）");
        LoadInfo = "C# 放样车身（GLB 不可用，已回退）";
    }
}
