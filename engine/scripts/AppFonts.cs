using Godot;

namespace ApexOverflowNative;

/// <summary>
/// 随包字体：Barlow Condensed（OFL）负责速度感数字与英文，站酷庆科黄油体（OFL）
/// 负责标题与赛道字牌，Noto Sans SC（OFL）负责中文正文与系统信息。
/// </summary>
public static class AppFonts
{
    private const string Dir = "res://assets/fonts/";
    private static Font? _sans;
    private static Font? _sansBold;
    private static Font? _numeric;
    private static Font? _display;

    private static FontFile? Load(string file)
    {
        string path = RuntimeAssets.Resolve(Dir + file);
        if (!FileAccess.FileExists(path)) return null;
        var font = new FontFile();
        return font.LoadDynamicFont(path) == Error.Ok ? font : null;
    }

    private static Font WithFallback(Font primary, Font fallback)
    {
        var variation = new FontVariation { BaseFont = primary };
        variation.Fallbacks = new Godot.Collections.Array<Font> { fallback };
        return variation;
    }

    public static Font Sans => _sans ??= (Font?)Load("NotoSansSC-Variable.ttf")
        ?? new SystemFont { FontNames = new[] { "Microsoft YaHei UI", "Noto Sans SC", "Arial" } };

    public static Font SansBold => _sansBold ??= new FontVariation
    {
        BaseFont = Sans,
        VariationEmbolden = 0.56f,
    };

    public static Font Numeric => _numeric ??= (Font?)Load("BarlowCondensed-Black.ttf")
        ?? new SystemFont { FontNames = new[] { "Bahnschrift", "Arial Black", "Arial" } };

    public static Font Display
    {
        get
        {
            if (_display != null) return _display;
            Font? latin = Load("BarlowCondensed-Bold.ttf");
            Font? cjk = Load("ZCOOLQingKeHuangYou-Regular.ttf");
            if (latin != null && cjk != null) _display = WithFallback(latin, WithFallback(cjk, Sans));
            else _display = cjk ?? latin ?? SansBold;
            return _display;
        }
    }
}
