using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ApexOverflowNative;

/// <summary>
/// 汽车 Gallery：从完整车辆目录挑选六款车编入首页车库。编组始终保存为六个唯一车型；
/// 选中右侧槽位后点击左侧车型即可替换，已编入的车型会自动与当前槽位对调。
/// </summary>
public sealed partial class GameRoot
{
    private const int GallerySlotCount = 6;

    private bool _galleryOpen;
    private int _gallerySlot;
    private string _galleryHint = "";
    private Control? _galleryScrim;
    private Control? _galleryDynamicHost;
    private Control? _galleryListHost;
    private ScrollContainer? _galleryScroll;
    private Button? _galleryEntryButton;
    private Label? _galleryCountLabel;
    private Label? _galleryHintLabel;
    private readonly List<Button> _gallerySlotButtons = new();
    private readonly List<Button> _galleryVehicleButtons = new();
    private static readonly Dictionary<string, Texture2D?> GalleryThumbCache = new();

    public bool GalleryOpen => _galleryOpen;
    public int SelectedGallerySlot => _gallerySlot;
    public int SelectedGarageCount => HomeGarageDeck().Length;

    private VehicleDef[] HomeGarageDeck()
    {
        VehicleDef[] deck = GameData.GarageVehicles(PlayerProfile.SelectedGarageVehicleIds,
            PlayerProfile.HiddenVehicleUnlocked);
        if (deck.Length > 0) return deck;
        var fallback = new VehicleDef[GallerySlotCount];
        string[] ids = GameData.DefaultGarageIds;
        for (int i = 0; i < fallback.Length; i++)
            fallback[i] = GameData.Vehicle(ids[Mathf.Clamp(i, 0, ids.Length - 1)]);
        return fallback;
    }

    private static Texture2D? LoadGalleryThumb(VehicleDef def)
    {
        if (GalleryThumbCache.TryGetValue(def.Id, out Texture2D? cached)) return cached;
        Texture2D? texture = null;
        string path = RuntimeAssets.Resolve($"res://assets/ui/gallery_thumbs/{def.Id}.png");
        var image = new Image();
        if (image.Load(path) == Error.Ok)
            texture = ImageTexture.CreateFromImage(image);
        GalleryThumbCache[def.Id] = texture;
        return texture;
    }

    private static void AddGalleryVehicleVisual(Button button, VehicleDef def, Vector2 pos, Vector2 size,
        bool locked, bool selected)
    {
        Texture2D? thumb = LoadGalleryThumb(def);
        if (thumb != null)
        {
            button.AddChild(new TextureRect
            {
                Name = $"GalleryHighPolyThumb_{def.Id}",
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Texture = thumb,
                Position = pos,
                Size = size,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Modulate = locked ? new Color(1f, 1f, 1f, 0.46f) : Colors.White,
            });
            return;
        }
        var glyph = new LobbyCarGlyph
        {
            Position = pos + new Vector2(0f, 5f),
            Size = new Vector2(size.X - 2f, size.Y - 16f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = locked ? new Color(1f, 1f, 1f, 0.48f) : Colors.White,
        };
        glyph.SetVehicle(def, selected ? LobbyPalette.Cyan : def.Accent, selected);
        button.AddChild(glyph);
    }

    private void BuildGalleryUi()
    {
        var scrim = new ColorRect
        {
            Name = "GalleryScrim",
            Color = new Color(0.004f, 0.009f, 0.018f, 0.84f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false,
        };
        scrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _uiRoot.AddChild(scrim);
        _galleryScrim = scrim;

        var panel = new Panel
        {
            Name = "GalleryPanel",
            Position = new Vector2(160f, 36f),
            Size = new Vector2(1280f, 828f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.024f, 0.044f, 0.083f, 0.992f),
            BorderColor = new Color(0.46f, 0.78f, 0.98f, 0.48f),
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 20,
            CornerRadiusTopRight = 20,
            CornerRadiusBottomLeft = 20,
            CornerRadiusBottomRight = 20,
            ShadowColor = new Color(0f, 0f, 0f, 0.62f),
            ShadowSize = 26,
            ShadowOffset = new Vector2(0f, 10f),
        });
        scrim.AddChild(panel);

        panel.AddChild(new GalleryAmbientPaint
        {
            Name = "GalleryAmbient",
            Position = Vector2.Zero,
            Size = panel.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        LobbyText(panel, "AUTO GALLERY  /  HOME GARAGE", new Vector2(28f, 16f), new Vector2(420f, 14f),
            LobbyFonts.Caps, 9, LobbyPalette.Cyan);
        LobbyText(panel, "汽车 Gallery", new Vector2(28f, 31f), new Vector2(190f, 36f),
            LobbyFonts.CjkHeavy, 27, LobbyPalette.Text);
        LobbyText(panel, "滚轮浏览左侧完整图鉴，选择右侧槽位后点击车型编入首页；最多六款，已选车型自动对调，始终保持 6 辆不重复。",
            new Vector2(206f, 45f), new Vector2(690f, 20f), LobbyFonts.CjkRegular, 11,
            LobbyPalette.Muted);

        _galleryCountLabel = LobbyText(panel, "首页编组 6 / 6", new Vector2(938f, 31f), new Vector2(170f, 30f),
            LobbyFonts.CjkMedium, 12, LobbyPalette.CyanBright, HorizontalAlignment.Right);

        var closeButton = new Button
        {
            Name = "GalleryCloseButton",
            Position = new Vector2(1126f, 22f),
            Size = new Vector2(128f, 38f),
            Text = "关闭  ·  ESC",
        };
        StyleQuietLobbyButton(closeButton, 11);
        closeButton.Pressed += CloseGallery;
        panel.AddChild(closeButton);
        LobbyRule(panel, new Vector2(24f, 86f), new Vector2(1232f, 1f), 0.11f);

        var scroll = new ScrollContainer
        {
            Name = "GalleryCatalogScroll",
            Position = new Vector2(22f, 124f),
            Size = new Vector2(824f, 608f),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false,
        };
        panel.AddChild(scroll);
        _galleryScroll = scroll;
        var listHost = new Control
        {
            Name = "GalleryCatalogHost",
            Position = Vector2.Zero,
            CustomMinimumSize = new Vector2(800f, 1198f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        scroll.AddChild(listHost);
        _galleryListHost = listHost;

        var host = new Control
        {
            Name = "GalleryDynamicHost",
            Position = Vector2.Zero,
            Size = panel.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddChild(host);
        _galleryDynamicHost = host;

        LobbyRule(panel, new Vector2(24f, 738f), new Vector2(1232f, 1f), 0.10f);
        _galleryHintLabel = LobbyText(panel, "", new Vector2(26f, 748f), new Vector2(844f, 38f),
            LobbyFonts.CjkRegular, 10, LobbyPalette.Muted, HorizontalAlignment.Left,
            TextServer.AutowrapMode.Arbitrary, 2);

        var resetButton = new Button
        {
            Name = "GalleryResetButton",
            Position = new Vector2(888f, 752f),
            Size = new Vector2(166f, 42f),
            Text = "恢复默认六车",
        };
        StyleQuietLobbyButton(resetButton, 11);
        resetButton.Pressed += ResetGalleryGarage;
        panel.AddChild(resetButton);

        var doneButton = new Button
        {
            Name = "GalleryDoneButton",
            Position = new Vector2(1066f, 752f),
            Size = new Vector2(190f, 42f),
            Text = "完成并返回大厅  ·  ESC",
        };
        ApplyGalleryPrimaryButtonStyle(doneButton);
        doneButton.Pressed += CloseGallery;
        panel.AddChild(doneButton);
    }

    private static void ApplyGalleryPrimaryButtonStyle(Button button)
    {
        StyleBoxFlat Make(Color fill, Color border)
        {
            var style = LobbyDraw.Rounded(fill, border, 1f, 9);
            style.ContentMarginLeft = 10f;
            style.ContentMarginRight = 10f;
            return style;
        }
        button.AddThemeStyleboxOverride("normal",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.16f), LobbyPalette.A(LobbyPalette.Cyan, 0.90f)));
        button.AddThemeStyleboxOverride("hover",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.26f), LobbyPalette.CyanBright));
        button.AddThemeStyleboxOverride("pressed",
            Make(LobbyPalette.A(LobbyPalette.Cyan, 0.11f), LobbyPalette.Cyan));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeFontOverride("font", LobbyFonts.CjkMedium);
        button.AddThemeFontSizeOverride("font_size", 11);
        button.AddThemeColorOverride("font_color", Colors.White);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", LobbyPalette.Text);
        button.FocusMode = Control.FocusModeEnum.None;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    private static void ApplyGalleryCardButtonStyle(Button button, bool selected, bool locked)
    {
        StyleBoxFlat Make(Color fill, Color border, float borderWidth)
        {
            var style = LobbyDraw.Rounded(fill, border, borderWidth, 11);
            style.ContentMarginLeft = 0f;
            style.ContentMarginRight = 0f;
            style.ContentMarginTop = 0f;
            style.ContentMarginBottom = 0f;
            return style;
        }

        Color idleFill = locked
            ? new Color(0.020f, 0.033f, 0.060f, 0.76f)
            : new Color(0.030f, 0.052f, 0.095f, 0.94f);
        Color idleBorder = locked
            ? LobbyPalette.A(LobbyPalette.Text, 0.08f)
            : LobbyPalette.A(LobbyPalette.Text, 0.15f);
        if (selected)
        {
            button.AddThemeStyleboxOverride("normal",
                Make(new Color(0.038f, 0.092f, 0.130f, 0.98f), LobbyPalette.A(LobbyPalette.Cyan, 0.95f), 1.5f));
            button.AddThemeStyleboxOverride("hover",
                Make(new Color(0.050f, 0.118f, 0.158f, 0.99f), LobbyPalette.CyanBright, 1.5f));
            button.AddThemeStyleboxOverride("pressed",
                Make(new Color(0.030f, 0.076f, 0.112f, 0.99f), LobbyPalette.Cyan, 1.5f));
        }
        else
        {
            button.AddThemeStyleboxOverride("normal", Make(idleFill, idleBorder, 1f));
            button.AddThemeStyleboxOverride("hover",
                Make(idleFill.Lightened(locked ? 0.025f : 0.055f),
                    LobbyPalette.A(locked ? LobbyPalette.Muted : LobbyPalette.Text, locked ? 0.16f : 0.40f), 1f));
            button.AddThemeStyleboxOverride("pressed",
                Make(idleFill.Darkened(0.025f), LobbyPalette.A(LobbyPalette.Text, 0.30f), 1f));
        }
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeColorOverride("font_color", Colors.Transparent);
        button.FocusMode = Control.FocusModeEnum.None;
        button.MouseDefaultCursorShape = locked
            ? Control.CursorShape.Arrow
            : Control.CursorShape.PointingHand;
    }

    private static void ApplyGallerySlotButtonStyle(Button button, bool active, bool current)
    {
        StyleBoxFlat Make(Color fill, Color border, float borderWidth)
        {
            var style = LobbyDraw.Rounded(fill, border, borderWidth, 10);
            style.ContentMarginLeft = 0f;
            style.ContentMarginRight = 0f;
            style.ContentMarginTop = 0f;
            style.ContentMarginBottom = 0f;
            return style;
        }

        if (active)
        {
            button.AddThemeStyleboxOverride("normal",
                Make(new Color(0.042f, 0.090f, 0.132f, 0.98f), LobbyPalette.A(LobbyPalette.Cyan, 0.92f), 1.4f));
            button.AddThemeStyleboxOverride("hover",
                Make(new Color(0.054f, 0.112f, 0.156f, 0.99f), LobbyPalette.CyanBright, 1.4f));
            button.AddThemeStyleboxOverride("pressed",
                Make(new Color(0.032f, 0.072f, 0.110f, 0.99f), LobbyPalette.Cyan, 1.4f));
        }
        else
        {
            Color fill = new(0.030f, 0.052f, 0.094f, 0.90f);
            button.AddThemeStyleboxOverride("normal",
                Make(fill, LobbyPalette.A(current ? LobbyPalette.Cyan : LobbyPalette.Text, current ? 0.34f : 0.12f), 1f));
            button.AddThemeStyleboxOverride("hover",
                Make(fill.Lightened(0.045f), LobbyPalette.A(LobbyPalette.Text, 0.34f), 1f));
            button.AddThemeStyleboxOverride("pressed",
                Make(fill.Darkened(0.025f), LobbyPalette.A(LobbyPalette.Cyan, 0.55f), 1f));
        }
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeColorOverride("font_color", Colors.Transparent);
        button.FocusMode = Control.FocusModeEnum.None;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    public void OpenGallery()
    {
        if (_galleryOpen || _screen != RootScreen.Lobby || _fadePhase != 0 || _settingsOpen) return;
        if (_networkScrim != null && _networkScrim.Visible) return;
        _galleryOpen = true;
        VehicleDef[] deck = HomeGarageDeck();
        int currentSlot = -1;
        for (int i = 0; i < deck.Length && i < GallerySlotCount; i++)
        {
            if (deck[i].Id == _selectedVehicle.Id) { currentSlot = i; break; }
        }
        _gallerySlot = currentSlot >= 0 ? currentSlot : 0;
        _galleryHint = "滚轮上下浏览完整图鉴；第 1–6 键快速选择右侧槽位，点击已编入车型时会与当前槽位自动对调。";
        if (_galleryScroll != null) _galleryScroll.ScrollVertical = 0;
        if (_galleryScrim != null) _galleryScrim.Visible = true;
        RefreshGalleryUi();
        _audio?.PlayUiClick();
    }

    public void CloseGallery()
    {
        if (!_galleryOpen) return;
        _galleryOpen = false;
        if (_galleryScrim != null) _galleryScrim.Visible = false;
        _audio?.PlayUiClick();
    }

    public void SelectGallerySlot(int slot)
    {
        _gallerySlot = ((slot % GallerySlotCount) + GallerySlotCount) % GallerySlotCount;
        _galleryHint = $"正在编辑首页槽位 {_gallerySlot + 1:00}，点击左侧任意可选车型进行替换。";
        RefreshGalleryUi();
        _audio?.PlayUiClick();
    }

    public bool AssignGalleryVehicleToSlot(string vehicleId, int slot)
    {
        slot = ((slot % GallerySlotCount) + GallerySlotCount) % GallerySlotCount;
        VehicleDef target = GameData.Vehicle(vehicleId);
        if (GameData.IsHiddenVehicle(target.Id) && !PlayerProfile.HiddenVehicleUnlocked)
        {
            _galleryHint = $"{target.ShortName} 尚未解锁：请先在设置中心开启“隐藏车辆解锁”，再编入首页车库。";
            RefreshGalleryUi();
            _audio?.PlayUiClick();
            return false;
        }

        VehicleDef[] deck = HomeGarageDeck();
        var ids = new string[GallerySlotCount];
        for (int i = 0; i < GallerySlotCount; i++)
            ids[i] = deck[Mathf.Min(i, deck.Length - 1)].Id;

        int existing = Array.IndexOf(ids, target.Id);
        if (existing == slot)
        {
            _gallerySlot = (slot + 1) % GallerySlotCount;
            _galleryHint = $"{target.ShortName} 已在首页槽位 {slot + 1:00}；当前编辑槽位切换为 {_gallerySlot + 1:00}。";
            RefreshGalleryUi();
            _audio?.PlayUiClick();
            return true;
        }

        string displaced = deck[Mathf.Min(slot, deck.Length - 1)].ShortName;
        if (existing >= 0)
        {
            (ids[existing], ids[slot]) = (ids[slot], ids[existing]);
            _galleryHint = $"已将 {target.ShortName} 调到槽位 {slot + 1:00}，{displaced} 对调到槽位 {existing + 1:00}。";
        }
        else
        {
            ids[slot] = target.Id;
            _galleryHint = $"已将 {target.ShortName} 编入槽位 {slot + 1:00}，替换 {displaced}。";
        }

        PlayerProfile.SetGarageVehicles(ids);
        SyncSelectionAfterGalleryEdit(target);
        _gallerySlot = (slot + 1) % GallerySlotCount;
        _galleryHint += $" 当前编辑槽位：{_gallerySlot + 1:00}。";
        RefreshGalleryUi();
        UpdateLobbyUi();
        RebuildLobbyVehicle();
        _audio?.PlayUiClick();
        return true;
    }

    public void ResetGalleryGarage()
    {
        PlayerProfile.SetGarageVehicles(GameData.DefaultGarageIds);
        VehicleDef[] deck = HomeGarageDeck();
        VehicleDef preferred = deck.Length > 0 ? deck[0] : _selectedVehicle;
        SyncSelectionAfterGalleryEdit(preferred);
        _gallerySlot = 0;
        _galleryHint = "已恢复默认六车编组；可继续选择右侧槽位并点击左侧车型自定义首页车库。";
        RefreshGalleryUi();
        UpdateLobbyUi();
        RebuildLobbyVehicle();
        _audio?.PlayUiClick();
    }

    private void SyncSelectionAfterGalleryEdit(VehicleDef preferred)
    {
        VehicleDef[] deck = HomeGarageDeck();
        if (deck.Length == 0) return;
        bool preferredInDeck = false;
        bool currentInDeck = false;
        for (int i = 0; i < deck.Length; i++)
        {
            if (deck[i].Id == preferred.Id) preferredInDeck = true;
            if (deck[i].Id == _selectedVehicle.Id) currentInDeck = true;
        }
        if (!currentInDeck || preferredInDeck)
            _selectedVehicle = preferredInDeck ? preferred : deck[0];
        if (_network.Active && !_network.IsHost)
            _network.UpdateVehicle(_selectedVehicle.Id);
        _audio?.SetVehicle(_selectedVehicle.Id);
    }

    private void ClearDynamicChildren(Control host)
    {
        foreach (Node child in host.GetChildren())
        {
            host.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void RefreshGalleryUi()
    {
        if (_galleryDynamicHost == null || _galleryListHost == null) return;
        ClearDynamicChildren(_galleryDynamicHost);
        ClearDynamicChildren(_galleryListHost);
        _gallerySlotButtons.Clear();
        _galleryVehicleButtons.Clear();

        VehicleDef[] all = GameData.AllVehicles;
        VehicleDef[] deck = HomeGarageDeck();
        var ids = new string[GallerySlotCount];
        var slots = new int[all.Length];
        for (int i = 0; i < all.Length; i++) slots[i] = -1;
        for (int i = 0; i < GallerySlotCount; i++)
        {
            ids[i] = deck[Mathf.Min(i, deck.Length - 1)].Id;
            for (int j = 0; j < all.Length; j++)
            {
                if (all[j].Id == ids[i]) { slots[j] = i; break; }
            }
        }

        if (_galleryCountLabel != null)
        {
            int selectable = 0;
            for (int i = 0; i < deck.Length; i++)
            {
                if (GameData.IsHiddenVehicle(deck[i].Id) && !PlayerProfile.HiddenVehicleUnlocked) continue;
                selectable++;
            }
            _galleryCountLabel.Text = $"首页编组 {selectable} / {GallerySlotCount}  ·  图鉴 {all.Length:00}";
        }
        if (_galleryHintLabel != null) _galleryHintLabel.Text = _galleryHint;

        LobbyText(_galleryDynamicHost, "全部车型", new Vector2(24f, 96f), new Vector2(110f, 19f),
            LobbyFonts.CjkMedium, 11, LobbyPalette.Text);
        LobbyText(_galleryDynamicHost, $"ALL VEHICLES  /  {all.Length:00}  ·  滚轮浏览", new Vector2(520f, 98f),
            new Vector2(220f, 16f), LobbyFonts.Caps, 9, LobbyPalette.MutedDim, HorizontalAlignment.Right);

        const float leftX = 0f;
        const float leftW = 800f;
        const float colGap = 12f;
        const float rowGap = 10f;
        float cardW = (leftW - colGap * 2f) / 3f;
        const float cardH = 140f;
        int rowCount = (all.Length + 2) / 3;
        _galleryListHost.CustomMinimumSize = new Vector2(leftW,
            Mathf.Max(cardH, rowCount * cardH + Mathf.Max(0, rowCount - 1) * rowGap + 8f));
        for (int i = 0; i < all.Length; i++)
        {
            int column = i % 3;
            int row = i / 3;
            VehicleDef def = all[i];
            bool locked = GameData.IsHiddenVehicle(def.Id) && !PlayerProfile.HiddenVehicleUnlocked;
            bool current = def.Id == _selectedVehicle.Id;
            int selectedSlot = slots[i];
            float x = leftX + column * (cardW + colGap);
            float y = row * (cardH + rowGap);
            var button = new Button
            {
                Name = $"GalleryVehicleCard{i + 1}_{def.Id}",
                Position = new Vector2(x, y),
                Size = new Vector2(cardW, cardH),
                Text = "",
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = locked ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand,
            };
            ApplyGalleryCardButtonStyle(button, selectedSlot >= 0, locked);
            int slotForClick = _gallerySlot;
            string vehicleId = def.Id;
            button.Pressed += () => AssignGalleryVehicleToSlot(vehicleId, slotForClick);
            _galleryListHost.AddChild(button);

            var paint = new GalleryVehicleCardPaint
            {
                Position = Vector2.Zero,
                Size = new Vector2(cardW, cardH),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            paint.Configure(i, def, selectedSlot, locked, current);
            button.AddChild(paint);

            AddGalleryVehicleVisual(button, def, new Vector2(9f, 47f), new Vector2(110f, 62f),
                locked, selectedSlot >= 0);
            _galleryVehicleButtons.Add(button);
        }

        LobbyText(_galleryDynamicHost, "首页六车编组", new Vector2(852f, 96f), new Vector2(150f, 19f),
            LobbyFonts.CjkMedium, 11, LobbyPalette.Text);
        LobbyText(_galleryDynamicHost, "HOME GARAGE LINEUP", new Vector2(1104f, 98f), new Vector2(152f, 16f),
            LobbyFonts.Caps, 9, LobbyPalette.MutedDim, HorizontalAlignment.Right);

        const float slotX = 852f;
        const float slotTop = 124f;
        const float slotW = 404f;
        const float slotH = 66f;
        const float slotStep = 74f;
        for (int i = 0; i < GallerySlotCount; i++)
        {
            int slotIndex = i;
            VehicleDef def = deck[Mathf.Min(i, deck.Length - 1)];
            bool active = i == _gallerySlot;
            bool current = def.Id == _selectedVehicle.Id;
            var button = new Button
            {
                Name = $"GallerySlotRow{i + 1}",
                Position = new Vector2(slotX, slotTop + i * slotStep),
                Size = new Vector2(slotW, slotH),
                Text = "",
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            };
            ApplyGallerySlotButtonStyle(button, active, current);
            button.Pressed += () => SelectGallerySlot(slotIndex);
            _galleryDynamicHost.AddChild(button);

            var paint = new GallerySlotPaint
            {
                Position = Vector2.Zero,
                Size = new Vector2(slotW, slotH),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            paint.Configure(i, def, active, current);
            button.AddChild(paint);

            AddGalleryVehicleVisual(button, def, new Vector2(slotW - 106f, 6f), new Vector2(96f, 54f),
                false, active || current);
            _gallerySlotButtons.Add(button);
        }

        VehicleDef activeVehicle = deck[Mathf.Min(_gallerySlot, deck.Length - 1)];
        var detail = new GalleryDetailPaint
        {
            Name = "GalleryActiveSlotDetail",
            Position = new Vector2(852f, 576f),
            Size = new Vector2(404f, 146f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        detail.Configure(_gallerySlot, activeVehicle);
        _galleryDynamicHost.AddChild(detail);
    }

    private async void RunGalleryThumbnailCaptureFromCli()
    {
        string[] args = OS.GetCmdlineUserArgs();
        string filter = "";
        foreach (string arg in args)
            if (arg.StartsWith("--thumb-filter=", StringComparison.Ordinal))
                filter = arg["--thumb-filter=".Length..].Trim();
        HashSet<string>? only = filter.Length == 0
            ? null
            : new HashSet<string>(filter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);

        const int width = 640;
        const int height = 360;
        var viewport = new SubViewport
        {
            Name = "GalleryThumbViewport",
            Size = new Vector2I(width, height),
            TransparentBg = true,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa3D = Viewport.Msaa.Msaa4X,
        };
        AddChild(viewport);

        var stage = new Node3D { Name = "GalleryShowcaseThumbStage" };
        viewport.AddChild(stage);
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0f, 0f, 0f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.72f, 0.80f, 0.94f),
            AmbientLightEnergy = 0.60f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = 1.06f,
            GlowEnabled = true,
            GlowIntensity = 0.38f,
            GlowBloom = 0.12f,
            GlowHdrThreshold = 1.15f,
        };
        stage.AddChild(new WorldEnvironment { Environment = environment });
        stage.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-46f, -38f, 0f),
            LightColor = new Color(1.0f, 0.96f, 0.90f),
            LightEnergy = 1.86f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 24f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
        });
        stage.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-18f, 132f, 0f),
            LightColor = new Color(0.58f, 0.78f, 1.0f),
            LightEnergy = 0.66f,
            ShadowEnabled = false,
        });
        stage.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-24f, -148f, 0f),
            LightColor = new Color(0.45f, 0.95f, 0.92f),
            LightEnergy = 1.02f,
            ShadowEnabled = false,
        });

        var shadowMaterial = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = "shader_type spatial;\n" +
                       "render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;\n" +
                       "void fragment() {\n" +
                       "  vec2 p = UV * 2.0 - 1.0;\n" +
                       "  float d = length(p);\n" +
                       "  float a = smoothstep(1.0, 0.10, d);\n" +
                       "  ALBEDO = vec3(0.0, 0.0, 0.0);\n" +
                       "  ALPHA = a * a * 0.62;\n" +
                       "}\n",
            },
        };
        var camera = new Camera3D { Name = "GalleryThumbCamera", Fov = 29f, Near = 0.1f, Far = 100f, Current = true };
        stage.AddChild(camera);

        string outDir = ProjectSettings.GlobalizePath("res://assets/ui/gallery_thumbs");
        System.IO.Directory.CreateDirectory(outDir);
        int saved = 0;
        int failed = 0;
        GD.Print($"[GalleryThumb] start dir={outDir} filter={(only == null ? "all" : string.Join(",", only))}");
        foreach (VehicleDef def in GameData.AllVehicles)
        {
            if (only != null && !only.Contains(def.Id)) continue;
            Node3D? visual = null;
            MeshInstance3D? shadow = null;
            try
            {
                shadow = new MeshInstance3D
                {
                    Name = "GalleryThumbContactShadow",
                    Mesh = new QuadMesh { Size = new Vector2(def.CarWidth * 2.05f, def.CarLength * 1.24f) },
                    MaterialOverride = shadowMaterial,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = new Vector3(0f, 0.014f, 0f),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                };
                stage.AddChild(shadow);

                var car = new VehicleVisual { Name = "GalleryHighPolyThumbVehicle" };
                visual = car;
                stage.AddChild(car);
                car.Build(def, true);
                if (!car.UsingGlb)
                {
                    GD.PrintErr($"[GalleryThumb] {def.Id}: GLB 未加载，跳过");
                    failed++;
                }
                else
                {
                    Vector3 target = new(0f, def.CarHeight * 0.46f, 0f);
                    Vector3 cameraPos = new(
                        (def.CarWidth * 1.34f + 1.65f) * 0.88f,
                        (def.CarHeight * 1.15f + 0.90f) * 0.90f,
                        (def.CarLength * 1.02f + 0.90f) * 0.88f);
                    camera.LookAtFromPosition(cameraPos, target, Vector3.Up);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Image image = viewport.GetTexture().GetImage();
                    if (image.IsEmpty())
                    {
                        GD.PrintErr($"[GalleryThumb] {def.Id}: capture empty");
                        failed++;
                    }
                    else
                    {
                        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
                        string path = System.IO.Path.Combine(outDir, $"{def.Id}.png");
                        Error err = image.SavePng(path);
                        if (err == Error.Ok)
                        {
                            saved++;
                            GD.Print($"[GalleryThumb] {def.Id}: saved {width}x{height} tris={car.RenderedTriangles:N0} opaque={HasOpaqueThumbPixel(image)}");
                        }
                        else
                        {
                            failed++;
                            GD.PrintErr($"[GalleryThumb] {def.Id}: save {err}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                GD.PrintErr($"[GalleryThumb] {def.Id}: exception {ex.Message}");
            }
            finally
            {
                if (visual != null)
                {
                    if (visual.GetParent() == stage) stage.RemoveChild(visual);
                    visual.Free();
                }
                if (shadow != null)
                {
                    if (shadow.GetParent() == stage) stage.RemoveChild(shadow);
                    shadow.Free();
                }
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        GD.Print($"[GalleryThumb] done saved={saved} failed={failed}");
        viewport.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private static bool HasOpaqueThumbPixel(Image image)
    {
        int stepX = Math.Max(1, image.GetWidth() / 24);
        int stepY = Math.Max(1, image.GetHeight() / 16);
        for (int y = 0; y < image.GetHeight(); y += stepY)
            for (int x = 0; x < image.GetWidth(); x += stepX)
                if (image.GetPixel(x, y).A > 0.25f) return true;
        return false;
    }
}

/// <summary>Gallery 面板的静态氛围层：极淡测绘网格与顶部纤细高光，不形成额外重影。</summary>
public sealed partial class GalleryAmbientPaint : Control
{
    public override void _Draw()
    {
        if (Size.X < 10f || Size.Y < 10f) return;
        Color grid = LobbyPalette.A(LobbyPalette.Text, 0.018f);
        for (float x = 64f; x < Size.X; x += 64f)
            DrawLine(new Vector2(x, 86f), new Vector2(x, Size.Y - 88f), grid, 1f);
        for (float y = 86f; y < Size.Y - 88f; y += 64f)
            DrawLine(new Vector2(24f, y), new Vector2(Size.X - 24f, y), grid, 1f);

        DrawLine(new Vector2(24f, 0.5f), new Vector2(300f, 0.5f), LobbyPalette.A(LobbyPalette.Cyan, 0.72f), 1.2f);
        DrawLine(new Vector2(300f, 0.5f), new Vector2(Size.X - 24f, 0.5f), LobbyPalette.A(LobbyPalette.Text, 0.10f), 1f);

        DrawCircle(new Vector2(18f, 22f), 42f, LobbyPalette.A(LobbyPalette.Cyan, 0.022f));
        DrawCircle(new Vector2(18f, 22f), 24f, LobbyPalette.A(LobbyPalette.Cyan, 0.030f));
    }
}

/// <summary>全部车型卡片：信息分栏固定，不依赖自动换行，避免文字互相压叠。</summary>
public sealed partial class GalleryVehicleCardPaint : Control
{
    private int _index;
    private VehicleDef? _def;
    private int _selectedSlot = -1;
    private bool _locked;
    private bool _current;

    public void Configure(int index, VehicleDef def, int selectedSlot, bool locked, bool current)
    {
        _index = index;
        _def = def;
        _selectedSlot = selectedSlot;
        _locked = locked;
        _current = current;
        QueueRedraw();
    }

    private static string CompactTris(int count)
    {
        if (count >= 1_000_000) return $"{count / 1_000_000f:0.00}M";
        if (count >= 1_000) return $"{count / 1_000f:0}K";
        return count.ToString();
    }

    public override void _Draw()
    {
        if (_def == null || Size.X < 200f || Size.Y < 100f) return;
        VehicleDef def = _def;
        float w = Size.X;
        float h = Size.Y;
        bool selected = _selectedSlot >= 0;
        Color accent = _locked
            ? LobbyPalette.MutedDim
            : (selected ? LobbyPalette.Cyan : def.Primary.Lightened(0.10f));
        Color text = _locked ? LobbyPalette.Muted : LobbyPalette.Text;
        Color muted = _locked ? LobbyPalette.A(LobbyPalette.MutedDim, 0.78f) : LobbyPalette.Muted;

        // 左缘色条 + 底部细线：用车辆主色做识别，不遮挡任何文字。
        DrawRect(new Rect2(0f, 12f, 3f, h - 24f), LobbyPalette.A(accent, _locked ? 0.24f : 0.88f));
        DrawLine(new Vector2(14f, h - 1f), new Vector2(w - 14f, h - 1f),
            selected ? LobbyPalette.A(LobbyPalette.Cyan, 0.62f) : LobbyPalette.A(LobbyPalette.Text, 0.07f), 1f);

        LobbyDraw.Text(this, LobbyFonts.Numeric, $"{_index + 1:00}", 13f, 8f, 10,
            selected ? LobbyPalette.Cyan : LobbyPalette.MutedDim);

        bool hasBadge = selected || _locked;
        float nameWidth = w - 36f - (hasBadge ? 72f : 6f);
        string name = LobbyDraw.Fit(LobbyFonts.CjkHeavy, def.ShortName, 14, nameWidth);
        LobbyDraw.Text(this, LobbyFonts.CjkHeavy, name, 37f, 6f, 14, text);

        if (selected || _locked)
        {
            var badgeFill = _locked
                ? LobbyPalette.A(LobbyPalette.Orange, 0.10f)
                : LobbyPalette.A(LobbyPalette.Cyan, 0.14f);
            var badgeBorder = _locked
                ? LobbyPalette.A(LobbyPalette.Orange, 0.42f)
                : LobbyPalette.A(LobbyPalette.Cyan, 0.58f);
            DrawStyleBox(LobbyDraw.Rounded(badgeFill, badgeBorder, 1f, 5),
                new Rect2(w - 66f, 7f, 56f, 18f));
            string badge = _locked ? "LOCKED" : $"SLOT {_selectedSlot + 1:00}";
            LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, badge, w - 66f, 16f, 8,
                _locked ? LobbyPalette.Orange : LobbyPalette.CyanBright, 56f, HorizontalAlignment.Center);
        }

        string className = LobbyDraw.Fit(LobbyFonts.CjkRegular, def.ClassName, 10, w - 26f);
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, className, 13f, 27f, 10, muted);
        DrawLine(new Vector2(13f, 47f), new Vector2(w - 14f, 47f), LobbyPalette.A(LobbyPalette.Text, 0.065f), 1f);

        LobbyDraw.Text(this, LobbyFonts.CjkRegular, _locked ? "隐藏车辆 · 未解锁" : (_current ? "当前展车" : (selected ? $"首页槽位 {_selectedSlot + 1:00}" : "可选车辆")),
            13f, 111f, 9, selected || _current ? LobbyPalette.Cyan : LobbyPalette.MutedDim);
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, _locked ? "设置中心解锁后可选" : "点击编入首页",
            13f, 124f, 8, LobbyPalette.A(muted, 0.72f));

        float statX = 128f;
        float statW = w - statX - 12f;
        LobbyDraw.Text(this, LobbyFonts.Caps, "POWER", statX, 55f, 8, LobbyPalette.MutedDim);
        LobbyDraw.Text(this, LobbyFonts.NumericCaps, $"{def.PowerHp:0} HP", statX, 65f, 18,
            _locked ? LobbyPalette.Muted : (selected ? LobbyPalette.CyanBright : LobbyPalette.Text), statW);
        LobbyDraw.Text(this, LobbyFonts.Caps, "DETAIL", statX, 91f, 8, LobbyPalette.MutedDim);
        string detail = _locked
            ? "隐藏旗舰"
            : $"{CompactTris(def.TriCount)} 面  ·  {def.Drive}";
        detail = LobbyDraw.Fit(LobbyFonts.CjkMedium, detail, 10, statW);
        LobbyDraw.Text(this, LobbyFonts.CjkMedium, detail, statX, 102f, 10, _locked ? LobbyPalette.Orange : LobbyPalette.A(LobbyPalette.Text, 0.82f));
        string engine = LobbyDraw.Fit(LobbyFonts.CjkRegular, def.EngineLabel, 9, statW);
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, engine, statX, 119f, 9, muted);
    }
}

/// <summary>首页编组槽位行：与大厅 3D 展车联动，当前槽位用青色描边与左缘亮条强调。</summary>
public sealed partial class GallerySlotPaint : Control
{
    private int _slot;
    private VehicleDef? _def;
    private bool _active;
    private bool _current;

    public void Configure(int slot, VehicleDef def, bool active, bool current)
    {
        _slot = slot;
        _def = def;
        _active = active;
        _current = current;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_def == null || Size.X < 260f || Size.Y < 40f) return;
        VehicleDef def = _def;
        if (_active)
            DrawRect(new Rect2(0f, 10f, 3f, Size.Y - 20f), LobbyPalette.Cyan);

        LobbyDraw.TextCenteredV(this, LobbyFonts.NumericCaps, $"{_slot + 1:00}", 14f, Size.Y * 0.5f, 15,
            _active ? LobbyPalette.CyanBright : LobbyPalette.Muted);
        DrawLine(new Vector2(48f, 12f), new Vector2(48f, Size.Y - 12f), LobbyPalette.A(LobbyPalette.Text, 0.09f), 1f);

        float textW = 224f;
        string name = LobbyDraw.Fit(LobbyFonts.CjkHeavy, def.ShortName, 13, textW);
        LobbyDraw.Text(this, LobbyFonts.CjkHeavy, name, 60f, 8f, 13,
            _active ? Colors.White : LobbyPalette.Text);

        string meta = $"{def.ClassName}  ·  {def.PowerHp:0} HP";
        meta = LobbyDraw.Fit(LobbyFonts.CjkRegular, meta, 9, textW);
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, meta, 60f, 29f, 9,
            _active ? LobbyPalette.A(LobbyPalette.Text, 0.74f) : LobbyPalette.Muted);

        string state = _current ? "当前展车" : (_active ? "编辑槽位" : $"{def.Drive}  ·  {def.EngineLabel}");
        state = LobbyDraw.Fit(LobbyFonts.CjkMedium, state, 9, textW);
        LobbyDraw.Text(this, LobbyFonts.CjkMedium, state, 60f, 46f, 9,
            (_current || _active) ? LobbyPalette.Cyan : LobbyPalette.MutedDim);

    }
}

/// <summary>当前编辑槽位的车辆详情：标题、参数与四条评分条均固定网格。</summary>
public sealed partial class GalleryDetailPaint : Control
{
    private int _slot;
    private VehicleDef? _def;

    public void Configure(int slot, VehicleDef def)
    {
        _slot = slot;
        _def = def;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_def == null || Size.X < 300f || Size.Y < 120f) return;
        VehicleDef def = _def;
        DrawStyleBox(LobbyDraw.Rounded(new Color(0.028f, 0.049f, 0.090f, 0.88f),
            LobbyPalette.A(LobbyPalette.Text, 0.13f), 1f, 11), new Rect2(Vector2.Zero, Size));
        DrawRect(new Rect2(0f, 14f, 3f, Size.Y - 28f),
            GameData.IsHiddenVehicle(def.Id) ? LobbyPalette.Orange : LobbyPalette.Cyan);

        LobbyDraw.Text(this, LobbyFonts.Caps, $"ACTIVE SLOT {_slot + 1:00}  /  当前编辑槽位", 16f, 10f, 9,
            LobbyPalette.Cyan);
        LobbyDraw.Text(this, LobbyFonts.NumericCaps, $"{_slot + 1:00}", Size.X - 82f, 10f, 30,
            LobbyPalette.A(LobbyPalette.Text, 0.16f), 66f, HorizontalAlignment.Right);

        string name = LobbyDraw.Fit(LobbyFonts.TitleMixed, def.Name, 19, Size.X - 96f);
        LobbyDraw.Text(this, LobbyFonts.TitleMixed, name, 16f, 25f, 19, LobbyPalette.Text);
        string meta = $"{def.ClassName}  ·  {def.Drive}";
        meta = LobbyDraw.Fit(LobbyFonts.CjkRegular, meta, 10, Size.X - 32f);
        LobbyDraw.Text(this, LobbyFonts.CjkRegular, meta, 16f, 51f, 10, LobbyPalette.Muted);
        DrawLine(new Vector2(16f, 71f), new Vector2(Size.X - 16f, 71f), LobbyPalette.A(LobbyPalette.Text, 0.075f), 1f);

        (string label, float value)[] ratings =
        {
            ("速度", def.SpeedRating),
            ("加速", def.AccelRating),
            ("操控", def.HandlingRating),
            ("漂移", def.DriftRating),
        };
        const float startX = 17f;
        const float cellW = 88f;
        for (int i = 0; i < ratings.Length; i++)
        {
            float x = startX + i * cellW;
            LobbyDraw.Text(this, LobbyFonts.CjkMedium, ratings[i].label, x, 79f, 9, LobbyPalette.Muted);
            LobbyDraw.Text(this, LobbyFonts.NumericCaps, $"{ratings[i].value:0.0}", x, 79f, 9,
                LobbyPalette.Text, 78f, HorizontalAlignment.Right);
            DrawStyleBox(LobbyDraw.Rounded(LobbyPalette.A(LobbyPalette.Text, 0.10f), LobbyPalette.A(LobbyPalette.Text, 0f), 0f, 2),
                new Rect2(x, 96f, 78f, 4f));
            float fill = Mathf.Clamp(ratings[i].value / 5f, 0f, 1f);
            if (fill > 0.01f)
                DrawStyleBox(LobbyDraw.Rounded(LobbyPalette.Cyan, LobbyPalette.A(LobbyPalette.Cyan, 0f), 0f, 2),
                    new Rect2(x, 96f, 78f * fill, 4f));
        }

        string bottom = $"{def.PowerHp:0} HP  ·  {def.EngineLabel}";
        bottom = LobbyDraw.Fit(LobbyFonts.CjkMedium, bottom, 10, Size.X - 32f);
        LobbyDraw.Text(this, LobbyFonts.CjkMedium, bottom, 16f, 117f, 10, LobbyPalette.Text);
    }
}
