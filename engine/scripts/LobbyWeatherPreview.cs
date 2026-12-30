using Godot;

namespace ApexOverflowNative;

// The weather index matches WeatherSystem.CityPresets. The image is drawn over
// a normal button so pointer and keyboard actions share the same selection.
internal sealed partial class LobbyWeatherPreview : Control
{
    internal int Variant { get; init; }
    private bool _selected;
    private bool _harbour;
    private bool _night;
    private bool _hover;

    public void Refresh(bool selected, bool harbour, bool night = false)
    {
        _selected = selected;
        _harbour = harbour;
        _night = night;
        QueueRedraw();
    }

    public void Hover(bool hover)
    {
        _hover = hover;
        QueueRedraw();
    }

    private void Gradient(float top, float bottom, Color a, Color b)
    {
        DrawPolygon(new Vector2[] { new(0, top), new(Size.X, top), new(Size.X, bottom), new(0, bottom) },
            new[] { a, a, b, b });
    }

    private void Cloud(float x, float y, float radius, Color tone)
    {
        DrawCircle(new(x, y), radius, tone);
        DrawCircle(new(x - radius, y + radius * 0.15f), radius * 0.8f, tone);
        DrawCircle(new(x + radius, y + radius * 0.25f), radius * 0.7f, tone);
        DrawLine(new(x - radius, y + radius * 0.57f), new(x + radius, y + radius * 0.57f), tone, radius * 0.7f);
    }

    public override void _Draw()
    {
        bool rain = Variant == 2;
        bool clear = Variant == 0;
        Color zenith = new(clear ? "#1478BD" : rain ? "#5E525D" : "#536F8B");
        Color horizon = new(clear ? "#B7EAFB" : rain ? "#FFBE6B" : "#D6DAE1");
        Color ridge = new(clear ? "#304C76" : rain ? "#643E3F" : "#445669");
        Color light = new(rain ? "#FFF0B7" : "#FFFADA");
        if (_harbour && _night)
        {
            DrawVictoriaHarbourNight(rain);
            FinishCard(clear, rain);
            return;
        }
        if (_harbour)
        {
            DrawVictoriaHarbour(clear, rain, zenith, horizon, ridge, light);
            FinishCard(clear, rain);
            return;
        }
        Gradient(0, 76, zenith, horizon);
        Vector2 sun = new(clear ? 173 : rain ? 159 : 133, rain ? 53 : 32);
        for (int radius = 32; radius > 12; radius -= 4)
            DrawCircle(sun, radius, LobbyPalette.A(light, 0.065f));
        DrawCircle(sun, clear ? 12 : 9, light);
        if (!clear)
        {
            Cloud(106, 24, 18, zenith.Lightened(0.28f));
            Cloud(149, 32, 14, zenith.Lightened(rain ? 0.18f : 0.5f));
            Cloud(193, 21, 13, zenith.Lightened(0.16f));
        }
        DrawColoredPolygon(new Vector2[] { new(0, 43), new(36, 56), new(84, 28), new(98, 39), new(108, 36),
            new(144, 62), new(185, 47), new(209, 60), new(232, 43), new(232, 76), new(0, 76) }, ridge.Lightened(0.16f));
        if (!_harbour)
        {
            DrawColoredPolygon(new Vector2[] { new(55, 45), new(84, 28), new(98, 39), new(108, 36), new(121, 46),
                new(107, 41), new(100, 45), new(88, 37), new(77, 44), new(79, 38) }, horizon.Lightened(0.44f));
        }
        else
        {
            for (int i = 0; i < 24; i++)
            {
                int height = 8 + i * 13 % 24;
                DrawRect(new(4 + i * 9, 76 - height, 8, height), ridge);
            }
        }
        DrawColoredPolygon(new Vector2[] { new(0, 53), new(34, 42), new(89, 65), new(122, 59),
            new(164, 74), new(212, 54), new(232, 59), new(232, 76), new(0, 76) }, ridge.Darkened(0.22f));
        Gradient(76, Size.Y, horizon.Darkened(0.18f), zenith);
        for (int i = 0; i < 10; i++)
        {
            float width = (i * 7 % 13) + 3;
            DrawLine(new(sun.X - width, 77 + 2 * i), new(sun.X + width, 77 + 2 * i), LobbyPalette.A(light, 0.74f));
        }
        if (rain)
            for (int i = 0; i < 63; i++)
            {
                Vector2 start = new(6 + i * 53 % 225, i * 47 % 78);
                DrawLine(start, start + new Vector2(-4, 11), new Color(1, 0.94f, 0.77f, 0.42f), 1.1f, true);
            }
        FinishCard(clear, rain);
    }

    private void FinishCard(bool clear, bool rain)
    {
        Gradient(49, Size.Y, new Color(0, 0, 0, 0), new Color("#050E1C"));
        if (!_selected && !_hover) DrawRect(new(Vector2.Zero, Size), new Color(0.02f, 0.04f, 0.1f, 0.24f));
        string title = clear ? (_harbour ? "维港晴空" : "湖畔晴空") : rain ? "午后金雨" : "薄云漫射";
        LobbyDraw.Text(this, LobbyFonts.CjkHeavy, title, 15, 82, 19, Colors.White);
        LobbyDraw.Text(this, LobbyFonts.Caps, clear ? "CLEAR" : rain ? "RAIN" : "CLOUDY", 94, 90, 12,
            _selected ? LobbyPalette.CyanBright : LobbyPalette.Text, 122, HorizontalAlignment.Right);
        if (_selected)
        {
            DrawCircle(new(23, 22), 12, LobbyPalette.Cyan);
            DrawPolyline(new Vector2[] { new(17, 22), new(21, 26), new(29, 18) }, LobbyPalette.BgDeep, 2.6f, true);
        }
        DrawRect(new(Vector2.Zero, Size), _selected ? LobbyPalette.Cyan : LobbyPalette.A(Colors.White, _hover ? 0.9f : 0.22f), false, _selected ? 3 : 1);
    }

    private void DrawVictoriaHarbour(bool clear, bool rain, Color zenith, Color horizon, Color ridge, Color light)
    {
        const float shore = 80f;
        Gradient(0, shore, zenith, horizon);

        Vector2 sun = new(clear ? 178 : rain ? 164 : 138, rain ? 56 : 31);
        for (int radius = 34; radius > 12; radius -= 4)
            DrawCircle(sun, radius, LobbyPalette.A(light, 0.055f));
        DrawCircle(sun, clear ? 11 : rain ? 9 : 7, light);

        if (!clear)
        {
            Color cloudLight = zenith.Lightened(rain ? 0.22f : 0.46f);
            Color cloudDark = zenith.Lightened(rain ? 0.08f : 0.26f);
            HarbourCloud(56, 23, 24, cloudDark);
            HarbourCloud(94, 18, 19, cloudLight);
            HarbourCloud(132, 27, 23, cloudDark);
            HarbourCloud(171, 20, 18, cloudLight);
            if (rain) HarbourCloud(204, 31, 20, cloudDark);
        }

        // 太平山山脊：远层留出空气感，让高楼剪影从山脚向前景压出。
        Color farPeak = ridge.Lightened(clear ? 0.22f : 0.13f);
        DrawColoredPolygon(new[]
        {
            new Vector2(0, 67), new Vector2(18, 63), new Vector2(35, 57), new Vector2(52, 55),
            new Vector2(68, 49), new Vector2(84, 45), new Vector2(101, 46), new Vector2(118, 37),
            new Vector2(134, 40), new Vector2(149, 48), new Vector2(164, 44), new Vector2(183, 51),
            new Vector2(202, 49), new Vector2(218, 58), new Vector2(232, 62), new Vector2(232, shore),
            new Vector2(0, shore),
        }, farPeak);
        DrawPolyline(new[]
        {
            new Vector2(86, 44), new Vector2(98, 54), new Vector2(106, 62), new Vector2(116, 68),
        }, LobbyPalette.A(ridge.Lightened(0.54f), 0.26f), 1.1f, true);
        DrawPolyline(new[]
        {
            new Vector2(132, 40), new Vector2(142, 54), new Vector2(154, 63), new Vector2(166, 69),
        }, LobbyPalette.A(ridge.Lightened(0.50f), 0.20f), 1.1f, true);
        DrawColoredPolygon(new[]
        {
            new Vector2(0, 64), new Vector2(30, 60), new Vector2(58, 65), new Vector2(88, 62),
            new Vector2(122, 68), new Vector2(156, 64), new Vector2(190, 68), new Vector2(232, 65),
            new Vector2(232, shore), new Vector2(0, shore),
        }, ridge.Darkened(0.12f));

        Color tower = ridge.Darkened(clear ? 0.40f : 0.34f);
        Color towerEdge = ridge.Lerp(zenith, 0.24f).Lightened(clear ? 0.06f : 0.10f);
        Color towerLit = rain ? new Color("#FFD889") : clear ? new Color("#DFF8FF") : new Color("#D8E7E9");
        float windowAlpha = rain ? 0.72f : clear ? 0.30f : 0.36f;

        // 湾仔会展中心的新翼屋顶：贴着水线展开的弧形浅色屋面。
        DrawColoredPolygon(new[]
        {
            new Vector2(2, 72), new Vector2(10, 69), new Vector2(22, 67), new Vector2(34, 68),
            new Vector2(43, 71), new Vector2(48, 75), new Vector2(48, shore), new Vector2(2, shore),
        }, ridge.Darkened(0.26f));
        DrawPolyline(new[]
        {
            new Vector2(4, 72), new Vector2(12, 69.5f), new Vector2(22, 68), new Vector2(34, 69),
            new Vector2(42, 71.5f), new Vector2(46, 74),
        }, LobbyPalette.A(light, rain ? 0.42f : 0.52f), 1.25f, true);
        for (int i = 0; i < 6; i++)
            DrawLine(new Vector2(9 + i * 6, 73 + (i % 2) * 1.6f), new Vector2(11 + i * 6, 78),
                LobbyPalette.A(towerLit, windowAlpha * 0.72f), 0.8f);

        // 中环广场：暖色三角尖顶。
        HarbourTower(55, 10, 49, tower, towerEdge, towerLit, windowAlpha, 2, 6);
        DrawColoredPolygon(new[]
        {
            new Vector2(55, 49), new Vector2(65, 49), new Vector2(60, 39),
        }, ridge.Lerp(horizon, 0.22f).Darkened(0.12f));
        DrawLine(new Vector2(60, 39), new Vector2(60, 34), LobbyPalette.A(towerLit, 0.62f), 0.9f, true);

        // 国际金融中心二期：退台、冠顶与细长天线。
        DrawRect(new Rect2(93, 50, 20, shore - 50), towerEdge.Darkened(0.20f));
        DrawRect(new Rect2(96, 38, 14, shore - 38), towerEdge.Darkened(0.10f));
        DrawColoredPolygon(new[]
        {
            new Vector2(98, 38), new Vector2(108, 38), new Vector2(106, 30), new Vector2(100, 30),
        }, towerEdge.Lightened(0.06f));
        DrawLine(new Vector2(103, 30), new Vector2(103, 18), LobbyPalette.A(light, 0.72f), 1f, true);
        for (int i = 0; i < 7; i++)
            DrawLine(new Vector2(96 + i * 2.1f, 40), new Vector2(96 + i * 2.1f, 78),
                LobbyPalette.A(towerLit, windowAlpha * 0.62f), 0.75f);
        for (int i = 0; i < 6; i++)
            DrawLine(new Vector2(94, 54 + i * 4.2f), new Vector2(112, 54 + i * 4.2f),
                LobbyPalette.A(towerLit, windowAlpha * 0.46f), 0.65f);

        // 合和中心与周边写字楼。
        HarbourTower(121, 9, 53, tower, towerEdge, towerLit, windowAlpha, 2, 5);
        DrawCircle(new Vector2(125.5f, 51), 4.8f, ridge.Darkened(0.26f));
        DrawLine(new Vector2(121, 62), new Vector2(130, 62), LobbyPalette.A(light, 0.24f), 0.8f);

        // 中银大厦：节节收分的三角柱、双桅杆与标志性 X 斜撑。
        DrawRect(new Rect2(140, 34, 8, shore - 34), towerEdge);
        DrawColoredPolygon(new[]
        {
            new Vector2(134, 50), new Vector2(140, 41), new Vector2(140, shore), new Vector2(134, shore),
        }, towerEdge.Darkened(0.10f));
        DrawColoredPolygon(new[]
        {
            new Vector2(154, 50), new Vector2(148, 41), new Vector2(148, shore), new Vector2(154, shore),
        }, towerEdge.Darkened(0.10f));
        DrawLine(new Vector2(138, 25), new Vector2(140, 36), LobbyPalette.A(light, 0.76f), 1f, true);
        DrawLine(new Vector2(150, 25), new Vector2(148, 36), LobbyPalette.A(light, 0.76f), 1f, true);
        Color brace = LobbyPalette.A(clear ? new Color("#D8F5FF") : light, rain ? 0.60f : 0.46f);
        for (int i = 0; i < 3; i++)
        {
            float top = 50 + i * 10;
            DrawLine(new Vector2(134, top), new Vector2(140, top + 10), brace, 0.85f, true);
            DrawLine(new Vector2(140, top), new Vector2(134, top + 10), brace, 0.85f, true);
            DrawLine(new Vector2(148, top), new Vector2(154, top + 10), brace, 0.85f, true);
            DrawLine(new Vector2(154, top), new Vector2(148, top + 10), brace, 0.85f, true);
        }
        DrawLine(new Vector2(140, 34), new Vector2(148, 44), brace, 0.85f, true);
        DrawLine(new Vector2(148, 34), new Vector2(140, 44), brace, 0.85f, true);
        for (int i = 0; i < 8; i++)
            DrawLine(new Vector2(140.5f + i, 47 + (i % 2) * 2), new Vector2(140.5f + i, 78),
                LobbyPalette.A(towerLit, windowAlpha * 0.50f), 0.65f);

        // 中环中心与右侧金钟楼群。
        HarbourTower(164, 8, 60, tower, towerEdge, towerLit, windowAlpha, 2, 5);
        DrawRect(new Rect2(162, 49, 12, shore - 49), towerEdge.Darkened(0.06f));
        DrawColoredPolygon(new[]
        {
            new Vector2(163, 49), new Vector2(173, 49), new Vector2(171, 41), new Vector2(165, 41),
        }, ridge.Lerp(horizon, 0.28f).Darkened(0.12f));
        DrawLine(new Vector2(168, 41), new Vector2(168, 35), LobbyPalette.A(towerLit, 0.74f), 1f, true);
        for (int i = 0; i < 5; i++)
            DrawLine(new Vector2(164 + i * 2.2f, 52), new Vector2(164 + i * 2.2f, 78),
                LobbyPalette.A(towerLit, windowAlpha * 0.62f), 0.7f);

        // 中银右侧：力宝中心、远东金融中心与远端住宅剪影。
        HarbourTower(179, 9, 65, tower, towerEdge, towerLit, windowAlpha, 2, 5);
        HarbourTower(190, 12, 56, tower, towerEdge, towerLit, windowAlpha, 3, 6);
        HarbourTower(204, 10, 63, ridge.Darkened(0.36f), towerEdge, towerLit, windowAlpha * 0.76f, 2, 5);
        HarbourTower(215, 8, 68, ridge.Darkened(0.38f), towerEdge, towerLit, windowAlpha * 0.66f, 1, 4);
        HarbourTower(224, 8, 64, ridge.Darkened(0.36f), towerEdge, towerLit, windowAlpha * 0.72f, 2, 4);

        // 近岸低层楼与高架海滨轮廓，把天际线落在水线上。
        DrawRect(new Rect2(0, 77, 232, 3), ridge.Darkened(0.44f));
        DrawLine(new Vector2(0, 79), new Vector2(232, 79), LobbyPalette.A(light, 0.18f), 0.8f);

        // 维港水面。
        Color waterNear = rain ? new Color("#182A3A") : clear ? new Color("#075365") : new Color("#173F54");
        Color waterFar = horizon.Lerp(waterNear, rain ? 0.58f : 0.42f);
        Gradient(shore, Size.Y, waterFar, waterNear);

        // 楼群倒影：距离岸线越远越碎，不复制完整建筑轮廓。
        Color reflectColor = rain ? new Color("#FFD28A") : clear ? new Color("#8DE6ED") : new Color("#B5D5D9");
        HarbourReflection(23, 22, 26, reflectColor, 0.18f);
        HarbourReflection(60, 8, 22, reflectColor, 0.20f);
        HarbourReflection(103, 14, 42, reflectColor, 0.28f);
        HarbourReflection(144, 12, 34, reflectColor, 0.25f);
        HarbourReflection(168, 11, 31, reflectColor, 0.23f);
        HarbourReflection(194, 10, 25, reflectColor, 0.19f);

        // 日光或夕照在水面的碎金路径。
        for (int i = 0; i < 10; i++)
        {
            float width = 2.5f + i * 1.35f + (i % 3);
            float y = shore + 2 + i * 4.7f;
            DrawLine(new Vector2(sun.X - width, y), new Vector2(sun.X + width, y),
                LobbyPalette.A(light, (rain ? 0.42f : 0.34f) * (1f - i * 0.065f)), 1.15f, true);
        }

        DrawHarbourBoats(clear, rain, ridge, light);

        if (rain)
            for (int i = 0; i < 63; i++)
            {
                Vector2 start = new(6 + i * 53 % 225, i * 47 % 78);
                DrawLine(start, start + new Vector2(-4, 11), new Color(1, 0.94f, 0.77f, 0.38f), 1.05f, true);
            }
        else if (clear)
            for (int i = 0; i < 7; i++)
            {
                float y = shore + 5 + i * 6.5f;
                DrawLine(new Vector2(12 + i * 3, y), new Vector2(76 + i * 5, y),
                    LobbyPalette.A(new Color("#B4F0F5"), 0.16f), 0.8f, true);
            }
    }

    private void DrawVictoriaHarbourNight(bool rain)
    {
        const float shore = 80f;
        Color skyTop = rain ? new Color("#0B1220") : new Color("#050D1E");
        Color skyLow = rain ? new Color("#3A2E33") : new Color("#34476B");
        Gradient(0, shore, skyTop, skyLow);
        Vector2 moon = rain ? new(168, 27) : new(176, 24);
        Color moonLight = new("#CFE2FF");
        for (int radius = 22; radius > 7; radius -= 3)
            DrawCircle(moon, radius, LobbyPalette.A(moonLight, rain ? 0.018f : 0.035f));
        DrawCircle(moon, 6f, LobbyPalette.A(new Color("#FFF3D0"), rain ? 0.35f : 0.88f));
        for (int i = 0; i < 16 && !rain; i++)
        {
            float sx = 8 + i * 41 % 224;
            float sy = 7 + i * 13 % 34;
            DrawCircle(new Vector2(sx, sy), 0.7f + (i % 3) * 0.25f,
                LobbyPalette.A(Colors.White, 0.35f + (i % 3) * 0.15f));
        }
        if (rain)
        {
            HarbourCloud(50, 22, 22, new Color("#2A3349"));
            HarbourCloud(98, 17, 19, new Color("#323C55"));
            HarbourCloud(148, 24, 21, new Color("#2B344A"));
            HarbourCloud(196, 20, 18, new Color("#303950"));
        }
        DrawColoredPolygon(new[]
        {
            new Vector2(0, 67), new Vector2(35, 57), new Vector2(68, 49), new Vector2(101, 46),
            new Vector2(118, 37), new Vector2(149, 48), new Vector2(183, 51), new Vector2(218, 58),
            new Vector2(232, 62), new Vector2(232, shore), new Vector2(0, shore),
        }, rain ? new Color("#121A2B") : new Color("#101B33"));
        Color tower = rain ? new Color("#141D30") : new Color("#0D1930");
        Color edge = new Color("#31476A");
        Color lamp = new Color("#FFD58A");
        Color coolLamp = new Color("#9AD8FF");
        DrawColoredPolygon(new[]
        {
            new Vector2(2, 72), new Vector2(10, 69), new Vector2(22, 67), new Vector2(34, 68),
            new Vector2(43, 71), new Vector2(48, 75), new Vector2(48, shore), new Vector2(2, shore),
        }, new Color("#121E34"));
        DrawPolyline(new[]
        {
            new Vector2(4, 72), new Vector2(12, 69.5f), new Vector2(22, 68), new Vector2(34, 69),
            new Vector2(42, 71.5f), new Vector2(46, 74),
        }, LobbyPalette.A(coolLamp, 0.60f), 1.1f, true);
        HarbourTower(55, 10, 49, tower, edge, lamp, 0.80f, 2, 6);
        DrawColoredPolygon(new[] { new Vector2(55, 49), new Vector2(65, 49), new Vector2(60, 39) }, new Color("#1A2A46"));
        DrawLine(new Vector2(60, 39), new Vector2(60, 34), LobbyPalette.A(lamp, 0.85f), 0.9f, true);
        DrawRect(new Rect2(93, 50, 20, shore - 50), new Color("#12203A"));
        DrawRect(new Rect2(96, 38, 14, shore - 38), new Color("#162844"));
        DrawColoredPolygon(new[]
        {
            new Vector2(98, 38), new Vector2(108, 38), new Vector2(106, 30), new Vector2(100, 30),
        }, new Color("#1D3354"));
        DrawLine(new Vector2(103, 30), new Vector2(103, 18), LobbyPalette.A(coolLamp, 0.82f), 1f, true);
        for (int i = 0; i < 7; i++)
            DrawLine(new Vector2(96 + i * 2.1f, 40), new Vector2(96 + i * 2.1f, 78),
                LobbyPalette.A(coolLamp, 0.48f), 0.75f);
        for (int i = 0; i < 6; i++)
            DrawLine(new Vector2(94, 54 + i * 4.2f), new Vector2(112, 54 + i * 4.2f),
                LobbyPalette.A(lamp, 0.38f), 0.65f);
        HarbourTower(121, 9, 53, tower, edge, lamp, 0.78f, 2, 5);
        HarbourTower(140, 8, 34, new Color("#10203A"), new Color("#3A5A82"), coolLamp, 0.72f, 2, 8);
        for (int i = 0; i < 3; i++)
        {
            float top = 44 + i * 10;
            Color brace = LobbyPalette.A(coolLamp, 0.66f);
            DrawLine(new Vector2(140, top), new Vector2(148, top + 10), brace, 0.85f, true);
            DrawLine(new Vector2(148, top), new Vector2(140, top + 10), brace, 0.85f, true);
        }
        HarbourTower(164, 8, 60, tower, edge, lamp, 0.76f, 2, 5);
        DrawRect(new Rect2(162, 49, 12, shore - 49), new Color("#162844"));
        HarbourTower(179, 9, 65, tower, edge, lamp, 0.74f, 2, 5);
        HarbourTower(190, 12, 56, tower, edge, coolLamp, 0.70f, 3, 6);
        HarbourTower(204, 10, 63, new Color("#101A2E"), edge, lamp, 0.72f, 2, 5);
        HarbourTower(215, 8, 68, new Color("#0E172A"), edge, coolLamp, 0.68f, 1, 4);
        HarbourTower(224, 8, 64, new Color("#101A2E"), edge, lamp, 0.70f, 2, 4);
        DrawRect(new Rect2(0, 77, 232, 3), new Color("#080F1C"));
        DrawLine(new Vector2(0, 79), new Vector2(232, 79), LobbyPalette.A(new Color("#FFD28A"), 0.36f), 0.8f);
        Gradient(shore, Size.Y, new Color("#0D1B33"), new Color("#050B16"));
        HarbourReflection(23, 22, 24, new Color("#FFB86B"), 0.42f);
        HarbourReflection(60, 8, 22, new Color("#FFD889"), 0.48f);
        HarbourReflection(103, 14, 38, new Color("#7FD5FF"), 0.50f);
        HarbourReflection(144, 12, 32, new Color("#8FE3FF"), 0.44f);
        HarbourReflection(168, 11, 30, new Color("#FFB86B"), 0.46f);
        HarbourReflection(194, 10, 24, new Color("#FFD889"), 0.38f);
        for (int i = 0; i < 9; i++)
        {
            float width = 3f + i * 1.6f + (i % 3);
            float y = shore + 3 + i * 4.6f;
            DrawLine(new Vector2(moon.X - width, y), new Vector2(moon.X + width, y),
                LobbyPalette.A(new Color("#DCEBFF"), (rain ? 0.26f : 0.22f) * (1f - i * 0.07f)), 1.05f, true);
        }
        Vector2 ferry = new(48, 96);
        DrawColoredPolygon(new[]
        {
            ferry + new Vector2(-20, 0), ferry + new Vector2(18, 0), ferry + new Vector2(13, 4), ferry + new Vector2(-16, 4),
        }, new Color("#0E2A28"));
        DrawRect(new Rect2(ferry + new Vector2(-15, -6), new Vector2(28, 6)), new Color("#263A4C"));
        DrawRect(new Rect2(ferry + new Vector2(-11, -10), new Vector2(21, 4)), new Color("#2D455A"));
        for (int i = 0; i < 6; i++)
            DrawRect(new Rect2(ferry + new Vector2(-12 + i * 4.1f, -4.6f), new Vector2(1.8f, 1.5f)), new Color("#FFE39A"));
        DrawLine(ferry + new Vector2(-18, 5), ferry + new Vector2(16, 5), LobbyPalette.A(new Color("#FFD889"), 0.44f), 0.9f);
        if (rain)
            for (int i = 0; i < 63; i++)
            {
                Vector2 start = new(6 + i * 53 % 225, i * 47 % 78);
                DrawLine(start, start + new Vector2(-4, 11), new Color(1, 0.94f, 0.77f, 0.26f), 1.05f, true);
            }
    }

    private void HarbourCloud(float x, float y, float radius, Color tone)
    {
        DrawCircle(new Vector2(x, y), radius, LobbyPalette.A(tone, 0.72f));
        DrawCircle(new Vector2(x - radius * 0.86f, y + radius * 0.18f), radius * 0.72f, LobbyPalette.A(tone, 0.66f));
        DrawCircle(new Vector2(x + radius * 0.82f, y + radius * 0.22f), radius * 0.64f, LobbyPalette.A(tone, 0.62f));
        DrawColoredPolygon(new[]
        {
            new Vector2(x - radius * 1.42f, y + radius * 0.36f), new Vector2(x + radius * 1.38f, y + radius * 0.42f),
            new Vector2(x + radius * 1.28f, y + radius * 0.72f), new Vector2(x - radius * 1.32f, y + radius * 0.68f),
        }, LobbyPalette.A(tone.Lightened(0.08f), 0.70f));
    }

    private void HarbourTower(float x, float width, float top, Color body, Color edge, Color lamp,
        float windowAlpha, int columns, int rows)
    {
        const float shore = 80f;
        DrawRect(new Rect2(x, top, width, shore - top), body);
        DrawRect(new Rect2(x, top, width, 1.4f), LobbyPalette.A(edge, 0.56f));
        DrawLine(new Vector2(x + 0.4f, top + 2), new Vector2(x + 0.4f, shore - 1), LobbyPalette.A(edge, 0.26f), 0.75f);
        float usable = Mathf.Max(1f, width - 4f);
        for (int col = 0; col < columns; col++)
        {
            float wx = x + 2f + usable * (col + 0.32f) / Mathf.Max(1, columns);
            for (int row = 0; row < rows; row++)
            {
                float wy = top + 4f + (shore - top - 8f) * row / Mathf.Max(1, rows);
                bool lit = ((col * 7 + row * 11 + (int)x) % 5) < 2;
                DrawLine(new Vector2(wx, wy), new Vector2(wx, wy + 1.8f),
                    LobbyPalette.A(lit ? lamp : edge, windowAlpha * (lit ? 0.92f : 0.42f)), 0.85f);
            }
        }
        DrawLine(new Vector2(x + width, top + 1.5f), new Vector2(x + width, shore - 1),
            LobbyPalette.A(edge, 0.24f), 0.75f);
    }

    private void HarbourReflection(float x, float width, float height, Color color, float alpha)
    {
        const float shore = 80f;
        for (int band = 0; band < 6; band++)
        {
            float y = shore + band * height / 6f;
            float inset = band * 1.4f + (band % 2) * 1.8f;
            float bandAlpha = alpha * (1f - band / 6.5f);
            DrawRect(new Rect2(x + inset, y, Mathf.Max(2f, width - inset * 2f), Mathf.Max(1.2f, height / 6f - 1.1f)),
                LobbyPalette.A(color, bandAlpha));
        }
    }

    private void DrawHarbourBoats(bool clear, bool rain, Color ridge, Color light)
    {
        // 天星小轮：绿白船身、双层客舱与暖色窗灯。
        Vector2 ferry = new(46, 96);
        Color hull = clear ? new Color("#1D6B5C") : rain ? new Color("#25483C") : new Color("#2A5D58");
        DrawColoredPolygon(new[]
        {
            ferry + new Vector2(-20, 0), ferry + new Vector2(18, 0), ferry + new Vector2(13, 4),
            ferry + new Vector2(-16, 4),
        }, hull);
        DrawRect(new Rect2(ferry + new Vector2(-15, -6), new Vector2(28, 6)), new Color("#E8E1CD"));
        DrawRect(new Rect2(ferry + new Vector2(-11, -10), new Vector2(21, 4)), new Color("#D8D4C4"));
        DrawLine(ferry + new Vector2(-17, -6), ferry + new Vector2(15, -6), LobbyPalette.A(hull, 0.85f), 1f);
        for (int i = 0; i < 6; i++)
            DrawRect(new Rect2(ferry + new Vector2(-12 + i * 4.1f, -4.6f), new Vector2(1.8f, 1.5f)),
                LobbyPalette.A(new Color("#FFE39A"), rain ? 0.94f : 0.72f));
        DrawLine(ferry + new Vector2(-18, 5), ferry + new Vector2(16, 5), LobbyPalette.A(light, 0.36f), 0.9f);

        // 远处帆船/中式帆船：两道赭红帆是维港最醒目的尺度锚点。
        Vector2 junk = new(174, 91);
        Color sail = rain ? new Color("#9B4A3D") : new Color("#B8583E");
        DrawColoredPolygon(new[]
        {
            junk + new Vector2(-10, 3), junk + new Vector2(10, 3), junk + new Vector2(7, 6), junk + new Vector2(-7, 6),
        }, ridge.Darkened(0.22f));
        DrawColoredPolygon(new[]
        {
            junk + new Vector2(-5, -19), junk + new Vector2(0, -17), junk + new Vector2(1, 1), junk + new Vector2(-6, 1),
        }, LobbyPalette.A(sail, 0.92f));
        DrawColoredPolygon(new[]
        {
            junk + new Vector2(2, -15), junk + new Vector2(7, -13), junk + new Vector2(8, 1), junk + new Vector2(2, 1),
        }, LobbyPalette.A(sail.Darkened(0.12f), 0.94f));
        for (int i = 0; i < 4; i++)
            DrawLine(junk + new Vector2(-6, -14 + i * 3.6f), junk + new Vector2(1, -14.6f + i * 3.6f),
                LobbyPalette.A(new Color("#E8B176"), 0.56f), 0.65f);
        DrawLine(junk + new Vector2(1.5f, -15), junk + new Vector2(8, -12.5f), LobbyPalette.A(new Color("#E8B176"), 0.42f), 0.65f);
        DrawLine(junk + new Vector2(-1, -20), junk + new Vector2(-1, 4), new Color("#2B2421"), 1f);
        DrawLine(junk + new Vector2(4, -15), junk + new Vector2(4, 4), new Color("#2B2421"), 0.9f);

        // 海面被船和风切开的细碎反光。
        Color wake = LobbyPalette.A(light, clear ? 0.34f : 0.24f);
        DrawLine(new Vector2(66, 99), new Vector2(103, 98), wake, 0.8f, true);
        DrawLine(new Vector2(72, 101.5f), new Vector2(94, 100.8f), LobbyPalette.A(wake, 0.55f), 0.7f, true);
        DrawLine(new Vector2(154, 95), new Vector2(170, 94.4f), LobbyPalette.A(wake, 0.72f), 0.75f, true);
    }
}
