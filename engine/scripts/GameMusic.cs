using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ApexOverflowNative;

public readonly record struct MusicTrackInfo(
    string Title, string Artist, string Mood, string FileName, string SourceUrl, string License,
    string StoragePath = "", bool IsUserImport = false)
{
    public bool IsBuiltIn => License == GameMusic.CcByLicense;
    public bool IsEditable => !IsBuiltIn;
}

/// <summary>
/// 车库 / 比赛通用背景音乐播放器。内置三首 Scott Buckley CC-BY 4.0 曲目，
/// 保留用户本地提供的两首曲目，并自动发现 user://bgm 中由用户导入的 MP3。
/// 主页固定循环第一首纯音乐，比赛开始后加载并循环设置页选定的曲目。
/// </summary>
public sealed partial class GameMusic : Node
{
    public const int LobbyTrackIndex = 0;
    public const string MusicRoot = "res://assets/audio/music";
    public const string UserMusicRoot = "user://bgm";
    public const string CcByLicense = "CC-BY 4.0";

    private static readonly MusicTrackInfo[] BundledCatalog =
    {
        new("Simulacra", "Scott Buckley", "高能混合管弦 · 追逐节奏",
            "simulacra_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/simulacra/",
            CcByLicense),
        new("Race The Sun", "Scott Buckley", "明亮推进 · 追日竞速",
            "race_the_sun_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/race-the-sun/",
            CcByLicense),
        new("Terminus", "Scott Buckley", "英雄动作主题 · 鼓组与合唱",
            "terminus_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/terminus/",
            CcByLicense),
        new("皇后大道东", "罗大佑", "用户导入 · 经典粤语",
            "huanghou_dadao_dong.mp3",
            "",
            "用户本地提供"),
        new("侏儒之歌", "罗大佑", "用户导入 · 粤语经典",
            "zhuru_zhi_ge.mp3",
            "",
            "用户本地提供"),
    };

    private const float MusicMix = 1.0f;
    private const float MusicHeadroomBoost = 2.0f;

    private static readonly object LibraryLock = new();
    private static MusicTrackInfo[]? _library;

    public static MusicTrackInfo[] Tracks
    {
        get
        {
            lock (LibraryLock) return _library ??= BuildLibrary();
        }
    }

    public static string UserMusicDirectory
    {
        get
        {
            string overrideDirectory = System.Environment.GetEnvironmentVariable("APEX_BGM_DIR") ?? "";
            return overrideDirectory.Length > 0
                ? Path.GetFullPath(overrideDirectory)
                : ProjectSettings.GlobalizePath(UserMusicRoot);
        }
    }

    private static string MetadataPath => Path.Combine(UserMusicDirectory, "library.json");

    private AudioStreamPlayer _player = null!;
    private int _index;
    private int _selectedTrackIndex;
    private bool _raceMode;
    private bool _enabled = true;
    private bool _muted;
    private float _masterVolume = 0.68f;
    private float _musicVolume = 0.90f;

    private sealed class TrackOverride
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
    }

    public bool Enabled => _enabled;
    public bool IsMuted => _muted;
    public bool IsRaceMode => _raceMode;
    public bool IsLobbyMode => !_raceMode;
    public int TrackIndex => _index;
    public int SelectedTrackIndex => _selectedTrackIndex;
    public MusicTrackInfo CurrentTrack => Tracks[_index];
    public MusicTrackInfo SelectedTrack => Tracks[_selectedTrackIndex];
    public float MasterVolume => _masterVolume;
    public float MusicVolume => _musicVolume;
    public float EffectiveGain =>
        _enabled && !_muted
            ? Mathf.Max(0.0001f, _masterVolume * _musicVolume * MusicMix * MusicHeadroomBoost)
            : 0.0001f;
    public bool IsLoaded => _player != null && _player.Stream != null;
    public bool IsPlaying => _player != null && _player.Playing && !_player.StreamPaused;
    public bool IsLooping => _player?.Stream is AudioStreamMP3 stream && stream.Loop;
    public string StatusSummary =>
        $"[GameMusic] context={(_raceMode ? "race" : "lobby")} enabled={_enabled} muted={_muted} playing={IsPlaying} loaded={IsLoaded} " +
        $"loop={IsLooping} " +
        $"selected={_selectedTrackIndex + 1}/{Tracks.Length} \"{SelectedTrack.Title}\" " +
        $"track={_index + 1}/{Tracks.Length} \"{CurrentTrack.Title}\" " +
        $"master={_masterVolume:0.00} music={_musicVolume:0.00} gain={EffectiveGain:0.000}";

    public override void _Ready()
    {
        _player = new AudioStreamPlayer
        {
            Name = "BgmPlayer",
            Bus = "Master",
            VolumeDb = -80f,
        };
        _player.Finished += OnTrackFinished;
        AddChild(_player);
        _selectedTrackIndex = NormalizeTrackIndex(_selectedTrackIndex);
        LoadTrack(LobbyTrackIndex, false);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] ready {StatusSummary} library={UserMusicDirectory} count={Tracks.Length}");
    }

    public static int NormalizeTrackIndex(int index) =>
        ((index % Tracks.Length) + Tracks.Length) % Tracks.Length;

    public static string TrackPath(int index) =>
        AbsolutePath(Tracks[NormalizeTrackIndex(index)]);

    public static string AbsolutePath(MusicTrackInfo track) =>
        string.IsNullOrWhiteSpace(track.StoragePath)
            ? ProjectSettings.GlobalizePath($"{MusicRoot}/{track.FileName}")
            : track.StoragePath;

    public void ConfigureSelection(int index)
    {
        _selectedTrackIndex = NormalizeTrackIndex(index);
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        ApplyAudibility(playIfNeeded: true);
    }

    public void SetMasterVolume(float value)
    {
        _masterVolume = Mathf.Clamp(value, 0f, 1f);
        ApplyAudibility(playIfNeeded: false);
    }

    public void SetMusicVolume(float value)
    {
        _musicVolume = Mathf.Clamp(value, 0f, 1f);
        ApplyAudibility(playIfNeeded: false);
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        ApplyAudibility(playIfNeeded: false);
    }

    public void NextTrack()
    {
        _selectedTrackIndex = NormalizeTrackIndex(_selectedTrackIndex + 1);
        if (_raceMode && _player != null) LoadTrack(_selectedTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] select next {StatusSummary}");
    }

    public void PreviousTrack()
    {
        _selectedTrackIndex = NormalizeTrackIndex(_selectedTrackIndex - 1);
        if (_raceMode && _player != null) LoadTrack(_selectedTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] select previous {StatusSummary}");
    }

    public void SelectTrack(int index)
    {
        _selectedTrackIndex = NormalizeTrackIndex(index);
        if (_raceMode && _player != null) LoadTrack(_selectedTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] select track {StatusSummary}");
    }

    public void EnterLobbyMode()
    {
        bool restart = _raceMode || _index != LobbyTrackIndex || _player == null || _player.Stream == null;
        _raceMode = false;
        if (restart && _player != null) LoadTrack(LobbyTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] enter lobby {StatusSummary}");
    }

    public void EnterRaceMode()
    {
        _raceMode = true;
        _selectedTrackIndex = NormalizeTrackIndex(_selectedTrackIndex);
        if (_player != null) LoadTrack(_selectedTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] enter race {StatusSummary}");
    }

    public int ImportTrack(string sourcePath, out string message)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            message = "导入失败：找不到所选文件。";
            return -1;
        }
        if (!string.Equals(Path.GetExtension(sourcePath), ".mp3", StringComparison.OrdinalIgnoreCase))
        {
            message = "导入失败：当前曲库支持 MP3 文件。";
            return -1;
        }
        try
        {
            Directory.CreateDirectory(UserMusicDirectory);
            string stem = Path.GetFileNameWithoutExtension(sourcePath);
            string extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            string destinationName = stem + extension;
            int suffix = 2;
            while (File.Exists(Path.Combine(UserMusicDirectory, destinationName)))
                destinationName = $"{stem} ({suffix++}){extension}";
            string destination = Path.Combine(UserMusicDirectory, destinationName);
            File.Copy(sourcePath, destination, overwrite: false);
            RebuildLibrary();
            int importedIndex = FindTrackIndexByKey(destination);
            if (importedIndex < 0)
            {
                message = "导入失败：文件已复制但曲库未识别。";
                return -1;
            }
            _selectedTrackIndex = importedIndex;
            if (_raceMode && _player != null) LoadTrack(_selectedTrackIndex, true);
            ApplyAudibility(playIfNeeded: true);
            message = $"已导入并选中：{Tracks[importedIndex].Title}";
            GD.Print($"[GameMusic] import {destinationName} {StatusSummary}");
            return importedIndex;
        }
        catch (Exception ex)
        {
            message = $"导入失败：{ex.Message}";
            return -1;
        }
    }

    public bool UpdateSelectedTrackMetadata(string title, string artist, out string message)
    {
        MusicTrackInfo selected = SelectedTrack;
        if (!selected.IsEditable)
        {
            message = "内置 CC-BY 曲目只读，不能修改元数据。";
            return false;
        }
        string cleanTitle = (title ?? "").Trim();
        string cleanArtist = (artist ?? "").Trim();
        if (cleanTitle.Length == 0)
        {
            message = "标题不能为空。";
            return false;
        }
        if (cleanTitle.Length > 64) cleanTitle = cleanTitle[..64];
        if (cleanArtist.Length > 64) cleanArtist = cleanArtist[..64];
        if (cleanArtist.Length == 0) cleanArtist = "本地导入";
        try
        {
            string key = selected.FileName;
            Dictionary<string, TrackOverride> overrides = ReadOverrides();
            overrides[key] = new TrackOverride { Title = cleanTitle, Artist = cleanArtist };
            WriteOverrides(overrides);
            RebuildLibrary();
            int sameIndex = FindTrackIndexByKey(TrackKey(selected));
            _selectedTrackIndex = sameIndex >= 0 ? sameIndex : NormalizeTrackIndex(_selectedTrackIndex);
            message = $"已保存：{cleanTitle} · {cleanArtist}";
            GD.Print($"[GameMusic] metadata {selected.FileName} -> {cleanTitle} / {cleanArtist}");
            return true;
        }
        catch (Exception ex)
        {
            message = $"保存失败：{ex.Message}";
            return false;
        }
    }

    public bool DeleteSelectedTrack(out string message)
    {
        MusicTrackInfo selected = SelectedTrack;
        if (!selected.IsEditable)
        {
            message = "内置 CC-BY 曲目不能删除。";
            return false;
        }
        try
        {
            string absolute = AbsolutePath(selected);
            if (File.Exists(absolute)) File.Delete(absolute);
            string importSidecar = absolute + ".import";
            if (File.Exists(importSidecar)) File.Delete(importSidecar);
            Dictionary<string, TrackOverride> overrides = ReadOverrides();
            if (overrides.Remove(selected.FileName)) WriteOverrides(overrides);
            RebuildLibrary();
            _selectedTrackIndex = Mathf.Clamp(_selectedTrackIndex, 0, Mathf.Max(0, Tracks.Length - 1));
            if (_raceMode && _player != null) LoadTrack(_selectedTrackIndex, _enabled && !_muted);
            ApplyAudibility(playIfNeeded: true);
            message = $"已删除：{selected.Title}";
            GD.Print($"[GameMusic] deleted {selected.FileName} {StatusSummary}");
            return true;
        }
        catch (Exception ex)
        {
            message = $"删除失败：{ex.Message}";
            return false;
        }
    }

    public static string OpenUserMusicDirectory()
    {
        try
        {
            Directory.CreateDirectory(UserMusicDirectory);
            Error error = OS.ShellOpen(UserMusicDirectory);
            return error == Error.Ok ? $"已打开曲库目录：{UserMusicDirectory}" : $"打开目录失败：{error}";
        }
        catch (Exception ex)
        {
            return $"打开目录失败：{ex.Message}";
        }
    }

    private static Dictionary<string, TrackOverride> ReadOverrides()
    {
        try
        {
            if (!File.Exists(MetadataPath)) return new Dictionary<string, TrackOverride>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, TrackOverride>? loaded =
                JsonSerializer.Deserialize<Dictionary<string, TrackOverride>>(File.ReadAllText(MetadataPath));
            return loaded == null
                ? new Dictionary<string, TrackOverride>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, TrackOverride>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[GameMusic] metadata read failed: {ex.Message}");
            return new Dictionary<string, TrackOverride>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void WriteOverrides(Dictionary<string, TrackOverride> overrides)
    {
        Directory.CreateDirectory(UserMusicDirectory);
        string temporary = MetadataPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(overrides,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, MetadataPath, overwrite: true);
    }

    private static MusicTrackInfo ApplyOverride(MusicTrackInfo track, Dictionary<string, TrackOverride> overrides)
    {
        if (!track.IsEditable || !overrides.TryGetValue(track.FileName, out TrackOverride? custom)) return track;
        string title = string.IsNullOrWhiteSpace(custom.Title) ? track.Title : custom.Title.Trim();
        string artist = string.IsNullOrWhiteSpace(custom.Artist) ? track.Artist : custom.Artist.Trim();
        return track with { Title = title, Artist = artist };
    }

    private static (string Title, string Artist) ParseImportedName(string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName).Trim();
        int separator = stem.IndexOf(" - ", StringComparison.Ordinal);
        if (separator > 0 && separator + 3 < stem.Length)
        {
            string artist = stem[..separator].Trim();
            string title = stem[(separator + 3)..].Trim();
            if (artist.Length > 0 && title.Length > 0) return (title, artist);
        }
        return (string.IsNullOrWhiteSpace(stem) ? "未命名曲目" : stem, "本地导入");
    }

    private static MusicTrackInfo[] BuildLibrary()
    {
        Dictionary<string, TrackOverride> overrides = ReadOverrides();
        var library = new List<MusicTrackInfo>();
        foreach (MusicTrackInfo track in BundledCatalog)
        {
            string absolute = ProjectSettings.GlobalizePath($"{MusicRoot}/{track.FileName}");
            if (track.IsBuiltIn || File.Exists(absolute))
                library.Add(ApplyOverride(track, overrides));
        }
        try
        {
            Directory.CreateDirectory(UserMusicDirectory);
            IEnumerable<string> files = Directory.EnumerateFiles(UserMusicDirectory, "*.mp3", SearchOption.TopDirectoryOnly)
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
            foreach (string path in files)
            {
                string fileName = Path.GetFileName(path);
                if (fileName.StartsWith('.')) continue;
                (string title, string artist) = ParseImportedName(fileName);
                var imported = new MusicTrackInfo(
                    title, artist, "本地导入 · 自管曲库", fileName, "", "本地导入", path, true);
                library.Add(ApplyOverride(imported, overrides));
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[GameMusic] library scan failed: {ex.Message}");
        }
        return library.ToArray();
    }

    private static void RebuildLibrary()
    {
        lock (LibraryLock) _library = BuildLibrary();
    }

    private static string TrackKey(MusicTrackInfo track) =>
        string.IsNullOrWhiteSpace(track.StoragePath) ? $"{MusicRoot}/{track.FileName}" : track.StoragePath;

    private static int FindTrackIndexByKey(string key)
    {
        MusicTrackInfo[] tracks = Tracks;
        for (int i = 0; i < tracks.Length; i++)
            if (string.Equals(TrackKey(tracks[i]), key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void OnTrackFinished()
    {
        if (!_enabled) return;
        LoadTrack(_raceMode ? _selectedTrackIndex : LobbyTrackIndex, true);
        ApplyAudibility(playIfNeeded: true);
    }

    private void LoadTrack(int index, bool autoPlay)
    {
        _index = ((index % Tracks.Length) + Tracks.Length) % Tracks.Length;
        AudioStreamMP3? stream = LoadTrackStream(_index);
        if (stream == null)
        {
            GD.PushWarning($"[GameMusic] failed to load {TrackPath(_index)}");
            _player.Stream = null;
            return;
        }
        _player.Stream = stream;
        _player.Seek(0f);
        if (autoPlay && _enabled && !_muted)
            _player.Play();
        GD.Print($"[GameMusic] load track={_index + 1}/{Tracks.Length} \"{CurrentTrack.Title}\" — {CurrentTrack.Artist} " +
                 $"enabled={_enabled} muted={_muted} playing={IsPlaying}");
    }

    public static AudioStreamMP3? LoadTrackStream(int index)
    {
        AudioStreamMP3? stream = AudioStreamMP3.LoadFromFile(TrackPath(index));
        if (stream != null) stream.Loop = true;
        return stream;
    }

    private void ApplyAudibility(bool playIfNeeded)
    {
        if (_player == null) return;
        float gain = EffectiveGain;
        _player.VolumeDb = Mathf.LinearToDb(gain);
        if (_player.Stream == null) return;
        if (_enabled && !_muted)
        {
            _player.StreamPaused = false;
            // 关掉音乐或静音期间曲目自然播完后，重新开启时必须显式 Play()，
            // 否则只解除暂停不会重新出声（Playing=false 的死角）。
            if (!_player.Playing) _player.Play();
        }
        else
        {
            if (_player.Playing) _player.StreamPaused = true;
        }
    }

    public static string RunProbe()
    {
        int loaded = 0;
        long bytes = 0;
        int ccByTracks = 0;
        int userTracks = 0;
        var failures = new System.Collections.Generic.List<string>();
        MusicTrackInfo[] tracks = Tracks;
        for (int i = 0; i < tracks.Length; i++)
        {
            string absolute = TrackPath(i);
            if (!File.Exists(absolute))
            {
                failures.Add($"{tracks[i].Title}:missing");
                continue;
            }
            AudioStreamMP3? stream = LoadTrackStream(i);
            if (stream == null)
            {
                failures.Add($"{tracks[i].Title}:decode");
                continue;
            }
            if (!stream.Loop) failures.Add($"{tracks[i].Title}:not-looping");
            double length = stream.GetLength();
            if (length < 30.0)
            {
                failures.Add($"{tracks[i].Title}:length={length:0.0}");
                continue;
            }
            loaded++;
            bytes += new FileInfo(absolute).Length;
            if (tracks[i].IsBuiltIn) ccByTracks++;
            else userTracks++;
        }
        if (LobbyTrackIndex != 0 || tracks.Length == 0 || tracks[LobbyTrackIndex].Title != "Simulacra"
            || !tracks[LobbyTrackIndex].IsBuiltIn)
            failures.Add("lobby-track-not-first-instrumental");
        if (ccByTracks != 3) failures.Add("missing-bundled-music");
        return $"MUSIC_PROBE tracks={loaded}/{tracks.Length} bytes={bytes} " +
               $"licenses=CC-BY-4.0x{ccByTracks},user-localx{userTracks} lobby={tracks[LobbyTrackIndex].Title} " +
               $"{(failures.Count == 0 ? "PASS" : "FAIL " + string.Join(",", failures))}";
    }

    public static string RunLibraryLifecycleProbe()
    {
        string source = System.Environment.GetEnvironmentVariable("APEX_BGM_TEST_SOURCE") ?? "";
        if (!File.Exists(source)) return "BGM_LIBRARY_PROBE FAIL source-missing";
        try
        {
            var probe = new GameMusic();
            int baseline = Tracks.Length;
            int imported = probe.ImportTrack(source, out string importMessage);
            if (imported < baseline) return $"BGM_LIBRARY_PROBE FAIL import:{importMessage}";
            string importedPath = AbsolutePath(probe.SelectedTrack);
            if (!File.Exists(importedPath)) return "BGM_LIBRARY_PROBE FAIL imported-file-missing";
            if (!probe.UpdateSelectedTrackMetadata("探针标题", "探针歌手", out string editMessage))
                return $"BGM_LIBRARY_PROBE FAIL edit:{editMessage}";
            if (probe.SelectedTrack.Title != "探针标题" || probe.SelectedTrack.Artist != "探针歌手")
                return "BGM_LIBRARY_PROBE FAIL edit-not-applied";
            if (!probe.DeleteSelectedTrack(out string deleteMessage))
                return $"BGM_LIBRARY_PROBE FAIL delete:{deleteMessage}";
            if (File.Exists(importedPath)) return "BGM_LIBRARY_PROBE FAIL file-still-exists";
            if (Tracks.Length != baseline) return "BGM_LIBRARY_PROBE FAIL track-count";
            return $"BGM_LIBRARY_PROBE PASS baseline={baseline} imported={importMessage} edit=ok delete=ok tracks={Tracks.Length}";
        }
        catch (Exception ex)
        {
            return $"BGM_LIBRARY_PROBE FAIL exception:{ex.Message}";
        }
    }
}
