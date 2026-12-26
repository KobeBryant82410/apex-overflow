using Godot;
using System;
using System.IO;

namespace ApexOverflowNative;

public readonly record struct MusicTrackInfo(
    string Title, string Artist, string Mood, string FileName, string SourceUrl, string License);

/// <summary>
/// 车库 / 比赛通用背景音乐播放器。内置三首 Scott Buckley CC-BY 4.0 曲目，
/// 并支持加入用户本地提供的《皇后大道东》音轨。
/// 与 GameAudio 的引擎合成完全分离，主音量统一缩放，设置页可单独开关和切歌。
/// </summary>
public sealed partial class GameMusic : Node
{
    public static readonly MusicTrackInfo[] Tracks =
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
    };

    private const string MusicRoot = "res://assets/audio/music";
    private const float MusicMix = 0.42f;

    private AudioStreamPlayer _player = null!;
    private int _index;
    private bool _enabled = true;
    private bool _muted;
    private float _masterVolume = 0.68f;

    public bool Enabled => _enabled;
    public bool IsMuted => _muted;
    public int TrackIndex => _index;
    public MusicTrackInfo CurrentTrack => Tracks[_index];
    public bool IsLoaded => _player != null && _player.Stream != null;
    public bool IsPlaying => _player != null && _player.Playing && !_player.StreamPaused;
    public string StatusSummary =>
        $"[GameMusic] enabled={_enabled} muted={_muted} playing={IsPlaying} loaded={IsLoaded} " +
        $"track={_index + 1}/{Tracks.Length} \"{CurrentTrack.Title}\" gain={_masterVolume * MusicMix:0.00}";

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
        LoadTrack(0, false);
        ApplyAudibility(playIfNeeded: true);
        GD.Print($"[GameMusic] ready {StatusSummary}");
    }

    public static string TrackPath(int index) =>
        $"{MusicRoot}/{Tracks[((index % Tracks.Length) + Tracks.Length) % Tracks.Length].FileName}";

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

    public void SetMuted(bool muted)
    {
        _muted = muted;
        ApplyAudibility(playIfNeeded: false);
    }

    public void NextTrack()
    {
        LoadTrack((_index + 1) % Tracks.Length, true);
        ApplyAudibility(playIfNeeded: true);
    }

    public void PreviousTrack()
    {
        LoadTrack((_index - 1 + Tracks.Length) % Tracks.Length, true);
        ApplyAudibility(playIfNeeded: true);
    }

    public void SelectTrack(int index)
    {
        LoadTrack(((index % Tracks.Length) + Tracks.Length) % Tracks.Length, true);
        ApplyAudibility(playIfNeeded: true);
    }

    private void OnTrackFinished()
    {
        if (!_enabled) return;
        LoadTrack((_index + 1) % Tracks.Length, true);
        ApplyAudibility(playIfNeeded: true);
    }

    private void LoadTrack(int index, bool autoPlay)
    {
        _index = ((index % Tracks.Length) + Tracks.Length) % Tracks.Length;
        string absolute = ProjectSettings.GlobalizePath(TrackPath(_index));
        AudioStreamMP3? stream = AudioStreamMP3.LoadFromFile(absolute);
        if (stream == null)
        {
            GD.PushWarning($"[GameMusic] failed to load {absolute}");
            _player.Stream = null;
            return;
        }
        stream.Loop = false;
        _player.Stream = stream;
        _player.Seek(0f);
        if (autoPlay && _enabled && !_muted)
            _player.Play();
        GD.Print($"[GameMusic] load track={_index + 1}/{Tracks.Length} \"{CurrentTrack.Title}\" — {CurrentTrack.Artist} " +
                 $"enabled={_enabled} muted={_muted} playing={IsPlaying}");
    }

    private void ApplyAudibility(bool playIfNeeded)
    {
        if (_player == null) return;
        float gain = _enabled && !_muted ? Mathf.Clamp(_masterVolume * MusicMix, 0.0001f, 1f) : 0.0001f;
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
            AudioStreamMP3? stream = AudioStreamMP3.LoadFromFile(absolute);
            if (stream == null)
            {
                failures.Add($"{Tracks[i].Title}:decode");
                continue;
            }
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
        return $"MUSIC_PROBE tracks={loaded}/{Tracks.Length} bytes={bytes} " +
               $"licenses=CC-BY-4.0x{ccByTracks},user-localx{userTracks} " +
               $"{(failures.Count == 0 ? "PASS" : "FAIL " + string.Join(",", failures))}";
    }
}
