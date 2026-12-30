using Godot;
using System;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private Button _btnBgmManage = null!;
    private Control _bgmManagerOverlay = null!;
    private Label _bgmCurrentLabel = null!, _bgmSourceInfo = null!, _bgmHint = null!, _bgmStatus = null!;
    private LineEdit _bgmTitleInput = null!, _bgmArtistInput = null!;
    private Button _bgmSaveButton = null!, _bgmDeleteButton = null!;
    private FileDialog _bgmFileDialog = null!;
    private bool _bgmDeleteArmed;

    private void BuildBgmManagerUi()
    {
        var layer = new Control
        {
            Name = "BgmManagerOverlay",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        layer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _settingsPanel.AddChild(layer);
        _bgmManagerOverlay = layer;

        var dim = new ColorRect
        {
            Name = "BgmManagerDim",
            Color = new Color(0.003f, 0.008f, 0.016f, 0.82f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(dim);

        Panel box = MakePanel(layer, new Vector2(116f, 130f), new Vector2(888f, 560f),
            new Color(0.035f, 0.073f, 0.132f, 0.995f), new Color(0.46f, 0.71f, 0.98f, 0.56f), 18);
        UseFont(MakeSettingsLabel(box, "BGM LIBRARY", 9, SettingsPalette.Cyan,
            new Vector2(32f, 22f), new Vector2(260f, 14f)), LobbyFonts.Caps, 9);
        UseFont(MakeSettingsLabel(box, "BGM 曲库管理", 28, Colors.White,
            new Vector2(32f, 38f), new Vector2(420f, 40f), true), _fontDisplay, 28);
        MakeSettingsLabel(box,
            "从本地导入 MP3；导入后可改标题、改歌手或删除。内置 3 首 CC-BY 曲目只读。",
            11, new Color("#AFC9E5"), new Vector2(32f, 82f), new Vector2(824f, 20f));
        box.AddChild(SettingsRule(new Vector2(32f, 110f), new Vector2(824f, 1f)));

        _bgmCurrentLabel = MakeSettingsLabel(box, "", 13, SettingsPalette.CyanBright,
            new Vector2(32f, 124f), new Vector2(824f, 24f), true);
        _bgmSourceInfo = MakeSettingsLabel(box, "", 11, new Color("#AFC9E5"),
            new Vector2(32f, 152f), new Vector2(824f, 52f), false, HorizontalAlignment.Left, true);

        MakeSettingsLabel(box, "标题", 12, new Color("#C8D9ED"),
            new Vector2(32f, 214f), new Vector2(60f, 36f), true);
        _bgmTitleInput = MakeBgmInput(box, "BgmTitleInput", new Vector2(104f, 208f), new Vector2(752f, 44f), "曲目名称");
        MakeSettingsLabel(box, "歌手", 12, new Color("#C8D9ED"),
            new Vector2(32f, 274f), new Vector2(60f, 36f), true);
        _bgmArtistInput = MakeBgmInput(box, "BgmArtistInput", new Vector2(104f, 268f), new Vector2(752f, 44f), "歌手 / 演出者");

        _bgmHint = MakeSettingsLabel(box, "", 10, SettingsPalette.Dim,
            new Vector2(32f, 324f), new Vector2(824f, 36f), false, HorizontalAlignment.Left, true);

        Button import = MakeSettingsFooterButton(box, "导入本地 MP3", new Vector2(32f, 372f),
            new Vector2(190f, 44f), OpenBgmFileDialog, false);
        import.Name = "BgmImportButton";
        Button openFolder = MakeSettingsFooterButton(box, "打开曲库目录", new Vector2(234f, 372f),
            new Vector2(206f, 44f), OpenBgmFolder, false);
        openFolder.Name = "BgmOpenFolderButton";
        _bgmSaveButton = MakeSettingsFooterButton(box, "保存修改", new Vector2(452f, 372f),
            new Vector2(184f, 44f), SaveBgmMetadata, true);
        _bgmSaveButton.Name = "BgmSaveButton";
        _bgmDeleteButton = MakeSettingsFooterButton(box, "删除当前曲目", new Vector2(648f, 372f),
            new Vector2(208f, 44f), DeleteBgmTrack, false, true);
        _bgmDeleteButton.Name = "BgmDeleteButton";
        Button close = MakeSettingsFooterButton(box, "关闭", new Vector2(752f, 22f),
            new Vector2(104f, 34f), CloseBgmManager, false);
        close.Name = "BgmCloseButton";

        _bgmStatus = MakeSettingsLabel(box, "", 12, new Color("#AFC9E5"),
            new Vector2(32f, 440f), new Vector2(824f, 76f), false, HorizontalAlignment.Left, true);

        _bgmFileDialog = new FileDialog
        {
            Name = "BgmImportFileDialog",
            Title = "导入本地 MP3",
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = new[] { "*.mp3 ; MP3 音频" },
            UseNativeDialog = true,
        };
        _bgmFileDialog.FileSelected += OnBgmFileSelected;
        _uiRoot.AddChild(_bgmFileDialog);
    }

    private LineEdit MakeBgmInput(Control parent, string name, Vector2 position, Vector2 size, string placeholder)
    {
        var input = new LineEdit
        {
            Name = name,
            Position = position,
            Size = size,
            MaxLength = 64,
            PlaceholderText = placeholder,
            ClearButtonEnabled = true,
        };
        input.AddThemeFontOverride("font", _font);
        input.AddThemeFontSizeOverride("font_size", 15);
        input.AddThemeColorOverride("font_color", SettingsPalette.Text);
        input.AddThemeColorOverride("font_uneditable_color", new Color("#8299B6"));
        input.AddThemeColorOverride("font_placeholder_color", SettingsPalette.Dim);
        input.AddThemeColorOverride("caret_color", SettingsPalette.CyanBright);
        input.AddThemeColorOverride("selection_color", new Color(0.18f, 0.55f, 0.68f, 0.55f));
        input.AddThemeStyleboxOverride("normal", BgmInputStyle(new Color(0.62f, 0.78f, 1f, 0.18f)));
        input.AddThemeStyleboxOverride("focus", BgmInputStyle(SettingsPalette.Cyan));
        input.AddThemeStyleboxOverride("read_only", BgmInputStyle(new Color(0.55f, 0.68f, 0.84f, 0.10f)));
        parent.AddChild(input);
        return input;
    }

    private static StyleBoxFlat BgmInputStyle(Color border) => new()
    {
        BgColor = new Color(0.030f, 0.066f, 0.118f, 0.94f),
        BorderColor = border,
        BorderWidthLeft = 1,
        BorderWidthRight = 1,
        BorderWidthTop = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 10,
        CornerRadiusTopRight = 10,
        CornerRadiusBottomLeft = 10,
        CornerRadiusBottomRight = 10,
        ContentMarginLeft = 12,
        ContentMarginRight = 12,
        ContentMarginTop = 8,
        ContentMarginBottom = 8,
    };

    private void OpenBgmManager()
    {
        if (_bgmManagerOverlay == null) return;
        _bgmDeleteArmed = false;
        _bgmManagerOverlay.Visible = true;
        RefreshBgmManagerUi();
        _audio?.PlayUiClick();
    }

    private void CloseBgmManager()
    {
        if (_bgmManagerOverlay == null) return;
        _bgmDeleteArmed = false;
        _bgmManagerOverlay.Visible = false;
        _audio?.PlayUiClick();
    }

    private void RefreshBgmManagerUi(bool preserveStatus = false)
    {
        if (_bgmManagerOverlay == null || _gameMusic == null) return;
        int index = _gameMusic.SelectedTrackIndex;
        MusicTrackInfo track = _gameMusic.SelectedTrack;
        _bgmCurrentLabel.Text = $"当前曲目   {index + 1:00}/{GameMusic.Tracks.Length:00}   ·   {track.FileName}";
        string source = string.IsNullOrWhiteSpace(track.SourceUrl) ? "" : $"\n来源：{track.SourceUrl}";
        _bgmSourceInfo.Text = $"当前信息：{track.Title} · {track.Artist}\n授权 / 来源：{track.License}{source}";
        _bgmTitleInput.Text = track.Title;
        _bgmArtistInput.Text = track.Artist;
        _bgmTitleInput.Editable = track.IsEditable;
        _bgmArtistInput.Editable = track.IsEditable;
        _bgmSaveButton.Disabled = !track.IsEditable;
        _bgmDeleteButton.Disabled = !track.IsEditable;
        _bgmDeleteButton.Text = !track.IsEditable
            ? "内置曲目只读"
            : _bgmDeleteArmed ? "再次点击确认删除" : "删除当前曲目";
        _bgmHint.Text = track.IsEditable
            ? "改完标题或歌手后点“保存修改”。删除会把对应 MP3 从曲库移除，不能撤销。"
            : "内置 CC-BY 曲目只读。可导入本地 MP3，或用曲轮选择可编辑曲目。";
        if (!preserveStatus)
            _bgmStatus.Text = $"曲库共 {GameMusic.Tracks.Length} 首。已导入曲目保存在：{GameMusic.UserMusicDirectory}";
    }

    private void OpenBgmFileDialog()
    {
        _audio?.PlayUiClick();
        _bgmFileDialog.PopupCentered(new Vector2I(980, 620));
    }

    private void OnBgmFileSelected(string path)
    {
        int imported = _gameMusic.ImportTrack(path, out string message);
        if (imported >= 0)
        {
            PlayerProfile.SetSelectedMusicTrack(_gameMusic.SelectedTrackIndex);
            _bgmDeleteArmed = false;
            RefreshSettingsUi();
            RefreshBgmManagerUi(preserveStatus: true);
        }
        _bgmStatus.Text = message;
    }

    private void SaveBgmMetadata()
    {
        if (_gameMusic.UpdateSelectedTrackMetadata(_bgmTitleInput.Text, _bgmArtistInput.Text, out string message))
        {
            PlayerProfile.SetSelectedMusicTrack(_gameMusic.SelectedTrackIndex);
            _bgmDeleteArmed = false;
            RefreshSettingsUi();
            RefreshBgmManagerUi(preserveStatus: true);
        }
        _bgmStatus.Text = message;
        _audio?.PlayUiClick();
    }

    private void DeleteBgmTrack()
    {
        if (!_gameMusic.SelectedTrack.IsEditable) return;
        if (!_bgmDeleteArmed)
        {
            _bgmDeleteArmed = true;
            RefreshBgmManagerUi(preserveStatus: true);
            _bgmStatus.Text = $"再次点击“删除当前曲目”确认移除《{_gameMusic.SelectedTrack.Title}》。";
            return;
        }
        bool deleted = _gameMusic.DeleteSelectedTrack(out string message);
        _bgmDeleteArmed = false;
        if (deleted)
        {
            PlayerProfile.SetSelectedMusicTrack(_gameMusic.SelectedTrackIndex);
            RefreshSettingsUi();
            RefreshBgmManagerUi(preserveStatus: true);
        }
        _bgmStatus.Text = message;
        _audio?.PlayUiClick();
    }

    private void OpenBgmFolder()
    {
        _bgmStatus.Text = GameMusic.OpenUserMusicDirectory();
        _audio?.PlayUiClick();
    }
}
