using Godot;
using System;
using System.IO;

namespace ApexOverflowNative;

public readonly record struct MusicTrackInfo(
    string Title, string Artist, string Mood, string FileName, string SourceUrl, string License);

/// <summary>
/// 车库 / 比赛通用背景音乐播放器。内置三首 Scott Buckley CC-BY 4.0 曲目，
/// 并支持用户本地提供的《皇后大道东》《侏儒之歌》音轨。
/// 主页固定循环第一首纯音乐，比赛开始后加载并循环设置页选定的曲目。
/// </summary>
public sealed partial class GameMusic : Node
{
    public const int LobbyTrackIndex = 0;

    private static readonly MusicTrackInfo[] Catalog =
    {
        new("Simulacra", "Scott Buckley", "高能混合管弦 · 追逐节奏",
            "simulacra_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/simulacra/",
            "CC-BY 4.0"),
        new("Race The Sun", "Scott Buckley", "明亮推进 · 追日竞速",
            "race_the_sun_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/race-the-sun/",
            "CC-BY 4.0"),
        new("Terminus", "Scott Buckley", "英雄动作主题 · 鼓组与合唱",
            "terminus_scott_buckley.mp3",
            "https://www.scottbuckley.com.au/library/terminus/",
            "CC-BY 4.0"),
        new("皇后大道东", "罗大佑", "用户导入 · 经典粤语",
            "huanghou_dadao_dong.mp3",
            "",
            "用户本地提供"),
        new("侏儒之歌", "本地导入", "用户导入 · 本地曲目",
            "zhuru_zhi_ge.mp3",
            "",
            "用户本地提供"),
    };

    private const string MusicRoot = "res://assets/audio/music";
    public static readonly MusicTrackInfo[] Tracks = Array.FindAll(Catalog, track =>
        track.License == "CC-BY 4.0" || File.Exists(ProjectSettings.GlobalizePath($"{MusicRoot}/{track.FileName}")));
    private const float MusicMix = 0.80f;

    private AudioStreamPlayer _player = null!;
    private int _index;
    private int _selectedTrackIndex;
    private bool _raceMode;
    private bool _enabled = true;
    private bool _muted;
    private float _masterVolume = 0.68f;
    private float _musicVolume = 0.90f;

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
        _enabled && !_muted ? Mathf.Clamp(_masterVolume * _musicVolume * MusicMix, 0.0001f, 1f) : 0.0001f;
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
        GD.Print($"[GameMusic] ready {StatusSummary}");
    }

    public static int NormalizeTrackIndex(int index) =>
        ((index % Tracks.Length) + Tracks.Length) % Tracks.Length;

    public static string TrackPath(int index) =>
        $"{MusicRoot}/{Tracks[NormalizeTrackIndex(index)].FileName}";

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
            GD.PushWarning($"[GameMusic] failed to load {ProjectSettings.GlobalizePath(TrackPath(_index))}");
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
        string absolute = ProjectSettings.GlobalizePath(TrackPath(index));
        AudioStreamMP3? stream = AudioStreamMP3.LoadFromFile(absolute);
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
        for (int i = 0; i < Tracks.Length; i++)
        {
            string absolute = ProjectSettings.GlobalizePath(TrackPath(i));
            if (!File.Exists(absolute))
            {
                failures.Add($"{Tracks[i].Title}:missing");
                continue;
            }
            AudioStreamMP3? stream = LoadTrackStream(i);
            if (stream == null)
            {
                failures.Add($"{Tracks[i].Title}:decode");
                continue;
            }
            if (!stream.Loop) failures.Add($"{Tracks[i].Title}:not-looping");
            double length = stream.GetLength();
            if (length < 30.0)
            {
                failures.Add($"{Tracks[i].Title}:length={length:0.0}");
                continue;
            }
            loaded++;
            bytes += new FileInfo(absolute).Length;
            if (Tracks[i].License == "CC-BY 4.0") ccByTracks++;
            else userTracks++;
        }
        if (LobbyTrackIndex != 0 || Tracks.Length == 0 || Tracks[LobbyTrackIndex].Title != "Simulacra"
            || Tracks[LobbyTrackIndex].License != "CC-BY 4.0")
            failures.Add("lobby-track-not-first-instrumental");
        if (ccByTracks != 3) failures.Add("missing-bundled-music");
        return $"MUSIC_PROBE tracks={loaded}/{Tracks.Length} bytes={bytes} " +
               $"licenses=CC-BY-4.0x{ccByTracks},user-localx{userTracks} lobby={Tracks[LobbyTrackIndex].Title} " +
               $"{(failures.Count == 0 ? "PASS" : "FAIL " + string.Join(",", failures))}";
    }
}
