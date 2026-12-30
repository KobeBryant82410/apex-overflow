using Godot;
using System.Linq;

namespace ApexOverflowNative;

internal static class HongKongRoadMaterial
{
    internal static void Apply(ShaderMaterial material)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--hk-preview")) return;
        var tst = ReadMask("tst");
        var central = ReadMask("central");
        if (tst == null || central == null) return;
        material.SetShaderParameter("hk_tst", tst);
        material.SetShaderParameter("hk_central", central);
        material.SetShaderParameter("hk_road_paint", true);
    }

    private static ImageTexture? ReadMask(string name)
    {
        string path = HongKongCircuit.Root + "road/" + name + ".png";
        if (!RuntimeAssets.Exists(path)) return null;
        using var mask = new Image();
        if (mask.LoadPngFromBuffer(RuntimeAssets.GetBytes(path)) != Error.Ok || mask.GenerateMipmaps() != Error.Ok)
            return null;
        return ImageTexture.CreateFromImage(mask);
    }
}
