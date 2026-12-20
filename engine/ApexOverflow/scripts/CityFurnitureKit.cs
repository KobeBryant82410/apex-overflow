using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>
/// 云湾都会高模街道家具：全部来自 Poly Haven CC0 1K 扫描资产，
/// 保留完整组合零件与 PBR 贴图，统一落地、朝向、可见距离与阴影。
/// </summary>
public static class CityFurnitureKit
{
    private const string Root = "res://assets/models/city_furniture";

    public static int FurnishedCount { get; private set; }
    public static int LampCount { get; private set; }

    private static bool IsSeatingPart(string name) =>
        !name.StartsWith("connector_", StringComparison.Ordinal) &&
        !name.StartsWith("seat_bench", StringComparison.Ordinal);

    private static bool IsCleanHydrant(string name) =>
        !name.Contains("aged", StringComparison.OrdinalIgnoreCase);

    private static bool IsCleanTrashCan(string name) =>
        !name.Contains("rust", StringComparison.OrdinalIgnoreCase);

    private static Node3D? Place(Node parent, string resDir, string resName, Vector3 size, bool fixedHeight,
        Vector3 position, float yaw, float visibilityEnd, bool castShadow = true, Func<string, bool>? filter = null)
    {
        string path = $"{Root}/{resDir}/{resName}";
        Node3D? node = RuntimeAssets.InstantiateFittedFull(path, size, fixedHeight, visibilityEnd, castShadow, filter);
        if (node == null) return null;
        node.Name = $"Furniture_{resDir}_{FurnishedCount++}";
        node.Position = position;
        node.Rotation = new Vector3(0f, yaw, 0f);
        parent.AddChild(node);
        return node;
    }

    public static Node3D? PlaceLamp(Node parent, Vector3 basePos, float yaw)
    {
        // street_lamp_02 是挂在墙上的壁灯（原始高度约 1.03m），不能当落地路灯。
        // street_lamp_01 是真正的铸铁人行道路灯，原模 3.87m，这里保持接近真实尺度。
        Node3D? node = Place(parent, "street_lamp_01", "street_lamp_01_1k.gltf",
            new Vector3(0.76f, 4.15f, 0.42f), true, basePos, yaw, 680f, true);
        if (node != null) LampCount++;
        return node;
    }

    public static Node3D? PlacePlanter(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "planter_box_02", "planter_box_02_1k.gltf",
            new Vector3(1.95f, 0.72f, 0.74f), false, basePos, yaw, 420f, true);
    }

    public static Node3D? PlacePottedPlant(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "potted_plant_02", "potted_plant_02_1k.gltf",
            new Vector3(1.04f, 1.08f, 1.04f), false, basePos, yaw, 380f, true);
    }

    public static Node3D? PlaceHydrant(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "fire_hydrant", "fire_hydrant_1k.gltf",
            new Vector3(1f, 0.96f, 1f), true, basePos, yaw, 300f, true, IsCleanHydrant);
    }

    public static Node3D? PlaceTrashCan(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "metal_trash_can", "metal_trash_can_1k.gltf",
            new Vector3(1f, 0.94f, 1f), true, basePos, yaw, 320f, true, IsCleanTrashCan);
    }

    public static Node3D? PlaceBench(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "modular_street_seating", "modular_street_seating_1k.gltf",
            new Vector3(2.3f, 0.86f, 1.05f), false, basePos, yaw, 360f, true, IsSeatingPart);
    }

    public static Node3D? PlacePayphone(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "korean_public_payphone_01", "korean_public_payphone_01_1k.gltf",
            new Vector3(1f, 2.28f, 1f), true, basePos, yaw, 430f, true);
    }

    public static Node3D? PlaceUtilityBox(Node parent, Vector3 basePos, float yaw)
    {
        return Place(parent, "utility_box_01", "utility_box_01_1k.gltf",
            new Vector3(1f, 1.52f, 1f), true, basePos, yaw, 360f, true);
    }

    public static string RunProbe()
    {
        string[] files =
        {
            "street_lamp_01/street_lamp_01_1k.gltf",
            "street_lamp_02/street_lamp_02_1k.gltf",
            "planter_box_02/planter_box_02_1k.gltf",
            "potted_plant_02/potted_plant_02_1k.gltf",
            "fire_hydrant/fire_hydrant_1k.gltf",
            "metal_trash_can/metal_trash_can_1k.gltf",
            "modular_street_seating/modular_street_seating_1k.gltf",
            "korean_public_payphone_01/korean_public_payphone_01_1k.gltf",
            "utility_box_01/utility_box_01_1k.gltf",
        };
        int loaded = 0;
        long triangles = 0;
        var missing = new System.Collections.Generic.List<string>();
        foreach (string file in files)
        {
            Node3D? node = RuntimeAssets.Instantiate($"{Root}/{file}");
            if (node == null)
            {
                missing.Add(file);
                continue;
            }
            loaded++;
            triangles += RuntimeAssets.CountTriangles(node);
            node.Free();
        }
        return $"CITY_FURNITURE_PROBE assets={loaded}/{files.Length} tris={triangles} " +
               $"{(missing.Count == 0 ? "PASS" : "FAIL " + string.Join(",", missing))}";
    }
}
