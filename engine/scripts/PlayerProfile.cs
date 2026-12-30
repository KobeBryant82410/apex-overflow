using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ApexOverflowNative;

public sealed class TrackRecord
{
    public float BestTimeSeconds;
    public int BestScore;
    public float BestDistanceKm;
    public float TopSpeedKph;
    public int CompletedRuns;
    public string VehicleId = "";
    public string VehicleName = "";

    public bool HasTime => BestTimeSeconds > 0.01f;
    public bool HasScore => BestScore > 0;
}

public readonly record struct RunRecordResult(bool IsNewBest, TrackRecord Record);

/// <summary>
/// 玩家本地设置与个人最佳成绩。统一写入 user://apex_profile.cfg，
/// 在车库首页、暂停菜单和结算页之间共享，不依赖任何外部服务。
/// </summary>
public static class PlayerProfile
{
    private const string DefaultConfigPath = "user://apex_profile.cfg";
    private const string SettingsSection = "settings";
    private const string RecordIdsKey = "record_ids";
    private static string? _pathOverride;

    private static string ConfigPath
    {
        get
        {
            if (!string.IsNullOrEmpty(_pathOverride)) return _pathOverride!;
            string env = System.Environment.GetEnvironmentVariable("APEX_PROFILE_PATH") ?? "";
            return env.Length > 0 ? env : DefaultConfigPath;
        }
    }
    public static string ActiveConfigPath => ConfigPath;

    public static float MasterVolume { get; private set; } = 0.68f;
    public static float MusicVolume { get; private set; } = 0.90f;
    public static int WeatherVariant { get; private set; }
    public static float SteerSensitivity { get; private set; } = 1.0f;
    public static bool MusicEnabled { get; private set; } = true;
    public static int SelectedMusicTrack { get; private set; }
    public static bool ItemModeEnabled { get; private set; }
    public static bool HiddenVehicleUnlocked { get; private set; }
    public static bool MultiplayerLiteRendering { get; private set; } = true;
    private static string[] _selectedGarageVehicleIds = (string[])GameData.DefaultGarageIds.Clone();
    public static string[] SelectedGarageVehicleIds => (string[])_selectedGarageVehicleIds.Clone();
    public const float AiSpeedBoostMin = 0.00f;
    public const float AiSpeedBoostMax = 0.10f;
    public static float AiSpeedBoost { get; private set; } = AiSpeedBoostMax;
    public static int AiCompanionCount { get; private set; } = 1;
    private static readonly Dictionary<string, string> AiStrategies = new(StringComparer.OrdinalIgnoreCase);
    public const int AiSlotCount = 3;
    private static readonly (string? Vehicle, string? Strategy)[] AiSlots = new (string?, string?)[AiSlotCount];

    private static readonly Dictionary<string, TrackRecord> Records = new(StringComparer.Ordinal);
    private static readonly List<string> RecordIds = new();
    private static bool _loaded;

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        Error err = cfg.Load(ConfigPath);
        if (err != Error.Ok) return;
        MasterVolume = Mathf.Clamp(ReadFloat(cfg, SettingsSection, "master_volume", 0.68f), 0f, 1f);
        MusicVolume = Mathf.Clamp(ReadFloat(cfg, SettingsSection, "music_volume", 0.90f), 0f, 1f);
        WeatherVariant = Mathf.Clamp(ReadInt(cfg, SettingsSection, "weather_variant", 0), 0, 2);
        SteerSensitivity = Mathf.Clamp(ReadFloat(cfg, SettingsSection, "steer_sensitivity", 1.0f), 0.5f, 1.5f);
        MusicEnabled = ReadBool(cfg, SettingsSection, "music_enabled", true);
        SelectedMusicTrack = Mathf.Clamp(ReadInt(cfg, SettingsSection, "music_track_index", 0),
            0, Math.Max(0, GameMusic.Tracks.Length - 1));
        ItemModeEnabled = ReadBool(cfg, SettingsSection, "item_mode_enabled", false);
        HiddenVehicleUnlocked = ReadBool(cfg, SettingsSection, "hidden_vehicle_unlocked", false);
        MultiplayerLiteRendering = ReadBool(cfg, SettingsSection, "multiplayer_lite_rendering", true);
        string garageIds = ReadString(cfg, SettingsSection, "garage_vehicle_ids", "");
        _selectedGarageVehicleIds = SanitizeGarageIds(
            garageIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            HiddenVehicleUnlocked);
        AiSpeedBoost = Mathf.Clamp(ReadFloat(cfg, SettingsSection, "ai_speed_boost", AiSpeedBoostMax),
            AiSpeedBoostMin, AiSpeedBoostMax);
        AiCompanionCount = Mathf.Clamp(ReadInt(cfg, SettingsSection, "ai_companion_count", 1), 0, AiSlotCount);
        for (int slot = 0; slot < AiSlotCount; slot++)
            AiSlots[slot] = (ReadString(cfg, SettingsSection, $"ai_slot_{slot}_vehicle", ""),
                ApexOverflowNative.AiStrategies.NormalizeSaved(ReadString(cfg, SettingsSection, $"ai_slot_{slot}_strategy", "")));
        AiStrategies.Clear();
        foreach (string key in cfg.GetSectionKeys(SettingsSection))
        {
            if (!key.StartsWith("ai_strategy_", StringComparison.OrdinalIgnoreCase)) continue;
            string vehicleId = key["ai_strategy_".Length..];
            string strategy = ApexOverflowNative.AiStrategies.NormalizeSaved(ReadString(cfg, SettingsSection, key, "").Trim());
            if (vehicleId.Length > 0 && strategy.Length > 0)
                AiStrategies[vehicleId] = strategy;
        }
        string ids = ReadString(cfg, SettingsSection, RecordIdsKey, "");
        foreach (string rawId in ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Records.ContainsKey(rawId)) continue;
            string section = RecordSection(rawId);
            var rec = new TrackRecord
            {
                BestTimeSeconds = ReadFloat(cfg, section, "best_time", 0f),
                BestScore = ReadInt(cfg, section, "best_score", 0),
                BestDistanceKm = ReadFloat(cfg, section, "best_distance_km", 0f),
                TopSpeedKph = ReadFloat(cfg, section, "top_speed_kph", 0f),
                CompletedRuns = ReadInt(cfg, section, "completed_runs", 0),
                VehicleId = ReadString(cfg, section, "vehicle_id", ""),
                VehicleName = ReadString(cfg, section, "vehicle_name", ""),
            };
            if (!rec.HasTime && !rec.HasScore && rec.CompletedRuns <= 0) continue;
            Records[rawId] = rec;
            RecordIds.Add(rawId);
        }
    }

    public static void SetMasterVolume(float value)
    {
        EnsureLoaded();
        MasterVolume = Mathf.Clamp(value, 0f, 1f);
        Save();
    }

    public static void SetMusicVolume(float value)
    {
        EnsureLoaded();
        MusicVolume = Mathf.Clamp(value, 0f, 1f);
        Save();
    }

    public static void SetWeatherVariant(int value)
    {
        EnsureLoaded();
        WeatherVariant = ((value % 3) + 3) % 3;
        Save();
    }

    public static void SetSteerSensitivity(float value)
    {
        EnsureLoaded();
        SteerSensitivity = Mathf.Clamp(value, 0.5f, 1.5f);
        Save();
    }

    public static void SetMusicEnabled(bool enabled)
    {
        EnsureLoaded();
        MusicEnabled = enabled;
        Save();
    }

    public static void SetSelectedMusicTrack(int index)
    {
        EnsureLoaded();
        SelectedMusicTrack = Mathf.Clamp(index, 0, Math.Max(0, GameMusic.Tracks.Length - 1));
        Save();
    }

    public static void SetItemModeEnabled(bool enabled)
    {
        EnsureLoaded();
        ItemModeEnabled = enabled;
        Save();
    }

    public static void SetHiddenVehicleUnlocked(bool unlocked)
    {
        EnsureLoaded();
        HiddenVehicleUnlocked = unlocked;
        _selectedGarageVehicleIds = SanitizeGarageIds(_selectedGarageVehicleIds, HiddenVehicleUnlocked);
        Save();
    }

    public static void SetMultiplayerLiteRendering(bool enabled)
    {
        EnsureLoaded();
        MultiplayerLiteRendering = enabled;
        Save();
    }

    public static void SetGarageVehicles(IEnumerable<string> ids)
    {
        EnsureLoaded();
        _selectedGarageVehicleIds = SanitizeGarageIds(ids ?? Array.Empty<string>(), HiddenVehicleUnlocked);
        Save();
    }

    /// <summary>
    /// 将指定车辆放入首页六车编组的某个槽位；若该车已在另一个槽位，则两个槽位互换。
    /// 未解锁的隐藏车辆会被拒绝，六车编组始终保持满员。
    /// </summary>
    public static bool SetGarageSlot(int slot, string vehicleId)
    {
        EnsureLoaded();
        if (slot < 0 || slot >= GameData.GarageSlotCount || string.IsNullOrWhiteSpace(vehicleId)) return false;
        VehicleDef? def = GameData.AllVehicles.FirstOrDefault(v =>
            string.Equals(v.Id, vehicleId, StringComparison.OrdinalIgnoreCase));
        if (def == null || (GameData.IsHiddenVehicle(def.Id) && !HiddenVehicleUnlocked)) return false;
        var list = new List<string>(_selectedGarageVehicleIds);
        int existing = list.FindIndex(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase));
        if (existing == slot) return true;
        if (existing >= 0)
        {
            (list[existing], list[slot]) = (list[slot], list[existing]);
        }
        else
        {
            list[slot] = def.Id;
        }
        _selectedGarageVehicleIds = SanitizeGarageIds(list, HiddenVehicleUnlocked);
        Save();
        return true;
    }

    public static void SetAiSpeedBoost(float bonus)
    {
        EnsureLoaded();
        AiSpeedBoost = Mathf.Clamp(bonus, AiSpeedBoostMin, AiSpeedBoostMax);
        Save();
    }

    public static void SetAiCompanionCount(int count)
    {
        EnsureLoaded();
        AiCompanionCount = Mathf.Clamp(count, 0, 3);
        Save();
    }

    public static (string Vehicle, string Strategy) AiSlot(int slot)
    {
        EnsureLoaded();
        var choice = AiSlots[slot];
        string vehicle = GameData.AllVehicles.FirstOrDefault(def => def.Id == choice.Vehicle &&
            (HiddenVehicleUnlocked || !GameData.IsHiddenVehicle(def.Id)))?.Id ?? "";
        return (vehicle, ApexOverflowNative.AiStrategies.NormalizeSaved(choice.Strategy));
    }

    public static void SetAiSlot(int slot, string? vehicle = null, string? strategy = null)
    {
        EnsureLoaded();
        var previous = AiSlots[slot];
        AiSlots[slot] = (vehicle ?? previous.Vehicle, strategy ?? previous.Strategy);
        Save();
    }

    public static string AiStrategyFor(string vehicleId)
    {
        EnsureLoaded();
        return vehicleId != null && AiStrategies.TryGetValue(vehicleId, out string? strategy)
            ? ApexOverflowNative.AiStrategies.NormalizeSaved(strategy)
            : "";
    }

    public static void SetAiStrategy(string vehicleId, string strategy)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(vehicleId) || string.IsNullOrWhiteSpace(strategy)) return;
        AiStrategies[vehicleId] = strategy.Trim();
        Save();
    }

    public static TrackRecord? GetRecord(string trackId)
    {
        EnsureLoaded();
        return Records.TryGetValue(trackId, out TrackRecord? rec) ? rec : null;
    }

    public static string RecordKey(TrackDef def)
    {
        if (def.Id != "workshop") return def.Id;
        int theme = Mathf.Clamp((int)def.Theme, 0, 3);
        int length = Mathf.Max(1, Mathf.RoundToInt(def.LengthMeters));
        return string.Create(CultureInfo.InvariantCulture, $"workshop-s{def.Seed}-t{theme}-l{length}");
    }

    public static TrackRecord? GetRecord(TrackDef def) => GetRecord(RecordKey(def));

    public static int CompletedTrackCount
    {
        get
        {
            EnsureLoaded();
            int count = 0;
            bool hasWorkshop = false;
            foreach (KeyValuePair<string, TrackRecord> kv in Records)
            {
                if (kv.Value.CompletedRuns <= 0) continue;
                if (kv.Key == "workshop" || kv.Key.StartsWith("workshop-", StringComparison.Ordinal))
                {
                    hasWorkshop = true;
                    continue;
                }
                count++;
            }
            if (hasWorkshop) count++;
            return count;
        }
    }

    public static RunRecordResult RecordRun(TrackDef def, float raceTime, bool fuelOut, int score,
        float distanceKm, float topSpeedKph, string vehicleId, string vehicleName)
    {
        EnsureLoaded();
        bool validFinish = def.IsEndless || !fuelOut;
        string recordKey = RecordKey(def);
        Records.TryGetValue(recordKey, out TrackRecord? rec);
        if (rec is null)
        {
            rec = new TrackRecord();
            // 未完赛只返回一份临时记录供结算页展示，绝不写入个人记录表或磁盘。
            if (!validFinish) return new RunRecordResult(false, rec);
            Records[recordKey] = rec;
            RecordIds.Add(recordKey);
        }

        bool newBest = false;
        if (validFinish)
        {
            rec.CompletedRuns++;
            if (def.IsEndless)
            {
                if (score > rec.BestScore)
                {
                    rec.BestScore = score;
                    rec.VehicleId = vehicleId;
                    rec.VehicleName = vehicleName;
                    newBest = true;
                }
                if (distanceKm > rec.BestDistanceKm)
                {
                    rec.BestDistanceKm = distanceKm;
                    newBest = true;
                }
            }
            else
            {
                if (!rec.HasTime || raceTime > 0f && raceTime < rec.BestTimeSeconds)
                {
                    rec.BestTimeSeconds = raceTime;
                    rec.VehicleId = vehicleId;
                    rec.VehicleName = vehicleName;
                    newBest = true;
                }
                if (score > rec.BestScore) rec.BestScore = score;
            }
            if (topSpeedKph > rec.TopSpeedKph) rec.TopSpeedKph = topSpeedKph;
            Save();
        }
        // 结算结果必须是当次快照；若直接返回内部可变对象，后续跑圈会反向改写旧结果。
        return new RunRecordResult(newBest, CloneRecord(rec));
    }

    /// <summary>
    /// 无界面自检专用的存档探针：在独立临时文件上验证默认值、设置持久化、
    /// 最佳成绩刷新规则、未完赛不落盘、无尽模式按分数/里程结算与冷启动回读。
    /// 不会读写玩家真实存档；结束后恢复进程内初始状态并删除临时文件。
    /// </summary>
    public static string RunSelfTestProbe()
    {
        string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            $"apex_profile_selftest_{System.Environment.ProcessId}_{DateTime.UtcNow.Ticks % 1000000}.cfg");
        bool ok = true;
        var failures = new List<string>();
        string? previousOverride = _pathOverride;
        bool previousLoaded = _loaded;
        float previousVolume = MasterVolume;
        float previousMusicVolume = MusicVolume;
        int previousWeather = WeatherVariant;
        float previousSensitivity = SteerSensitivity;
        bool previousMusic = MusicEnabled;
        int previousMusicTrack = SelectedMusicTrack;
        bool previousItemMode = ItemModeEnabled;
        bool previousHiddenUnlocked = HiddenVehicleUnlocked;
        bool previousMultiplayerLite = MultiplayerLiteRendering;
        string[] previousGarageIds = SelectedGarageVehicleIds;
        float previousAiSpeedBoost = AiSpeedBoost;
        int previousAiCount = AiCompanionCount;
        var previousSlots = AiSlots.ToArray();
        var previousAiStrategies = new Dictionary<string, string>(AiStrategies, StringComparer.OrdinalIgnoreCase);
        var previousRecords = new Dictionary<string, TrackRecord>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, TrackRecord> kv in Records)
            previousRecords[kv.Key] = CloneRecord(kv.Value);
        var previousRecordIds = new List<string>(RecordIds);
        void Check(bool cond, string name)
        {
            if (!cond) { ok = false; failures.Add(name); }
        }
        try
        {
            _pathOverride = tempPath;
            ResetInMemoryForProbe();
            EnsureLoaded();
            Check(Mathf.Abs(MasterVolume - 0.68f) < 1e-4f, "default-volume");
            Check(Mathf.Abs(MusicVolume - 0.90f) < 1e-4f, "default-music-volume");
            Check(WeatherVariant == 0, "default-weather");
            Check(Mathf.Abs(SteerSensitivity - 1.0f) < 1e-4f, "default-sensitivity");
            Check(MusicEnabled, "default-music");
            Check(SelectedMusicTrack == GameMusic.LobbyTrackIndex, "default-music-track");
            Check(Mathf.Abs(AiSpeedBoost - 0.10f) < 1e-4f, "default-ai-speed-boost");
            SetAiSpeedBoost(0.25f);
            Check(Mathf.Abs(AiSpeedBoost - 0.10f) < 1e-4f, "clamp-ai-speed-boost-max");
            SetAiSpeedBoost(-0.05f);
            Check(Mathf.Abs(AiSpeedBoost - 0.00f) < 1e-4f, "clamp-ai-speed-boost-min");
            Check(!HiddenVehicleUnlocked, "default-hidden-vehicle-locked");
            Check(MultiplayerLiteRendering, "default-multiplayer-lite-on");
            Check(SelectedGarageVehicleIds.SequenceEqual(GameData.DefaultGarageIds), "default-garage-six");
            Check(CompletedTrackCount == 0, "default-records-empty");

            SetMasterVolume(0.42f);
            SetMusicVolume(0.66f);
            SetWeatherVariant(2);
            SetSteerSensitivity(1.25f);
            SetMusicEnabled(false);
            SetSelectedMusicTrack(GameMusic.Tracks.Length - 1);
            SetAiSpeedBoost(0.07f);
            SetHiddenVehicleUnlocked(true);
            SetMultiplayerLiteRendering(false);
            var customGarage = new[]
            {
                "porsche-911-gt3", "lamborghini-aventador-svj", "bmw-m4-cs",
                "aston-martin-valkyrie", "amg-gt-black", "nissan-gtr-r35",
            };
            SetGarageVehicles(customGarage);
            Check(SelectedGarageVehicleIds.SequenceEqual(customGarage), "garage-six-custom");
            Check(SetGarageSlot(0, "mclaren-p1"), "garage-hidden-slot");
            Check(SelectedGarageVehicleIds[0] == "mclaren-p1" && SelectedGarageVehicleIds.Length == 6,
                "garage-hidden-replaces-slot");

            var lap = new TrackDef { Id = "probe-lap", Mode = "lap", Layout = "harmonics" };
            RunRecordResult r1 = RecordRun(lap, 100.5f, false, 5000, 5.0f, 200f, "apex-gt", "Apex GT");
            RunRecordResult r2 = RecordRun(lap, 98.25f, false, 4800, 5.0f, 210f, "neon-rs", "Neon RS");
            RunRecordResult r3 = RecordRun(lap, 101.0f, false, 5200, 5.0f, 220f, "dune-t4", "Dune T4");
            RunRecordResult r4 = RecordRun(lap, 50.0f, true, 9999, 2.0f, 260f, "dune-t4", "Dune T4");
            Check(r1.IsNewBest && r1.Record.CompletedRuns == 1 && Mathf.Abs(r1.Record.BestTimeSeconds - 100.5f) < 1e-3f, "lap-first-best");
            Check(r2.IsNewBest && r2.Record.CompletedRuns == 2 && Mathf.Abs(r2.Record.BestTimeSeconds - 98.25f) < 1e-3f
                  && r2.Record.VehicleId == "neon-rs", "lap-better-best");
            Check(!r3.IsNewBest && r3.Record.CompletedRuns == 3 && Mathf.Abs(r3.Record.BestTimeSeconds - 98.25f) < 1e-3f
                  && r3.Record.BestScore == 5200 && Mathf.Abs(r3.Record.TopSpeedKph - 220f) < 1e-3f, "lap-slower-keeps-best");
            Check(!r4.IsNewBest && r4.Record.CompletedRuns == 3 && Mathf.Abs(r4.Record.BestTimeSeconds - 98.25f) < 1e-3f
                  && Mathf.Abs(r4.Record.TopSpeedKph - 220f) < 1e-3f, "lap-dnf-keeps-record");

            var dnfOnly = new TrackDef { Id = "probe-dnf", Mode = "lap", Layout = "harmonics" };
            RunRecordResult r5 = RecordRun(dnfOnly, 12f, true, 800, 0.4f, 80f, "apex-gt", "Apex GT");
            Check(!r5.IsNewBest && r5.Record.CompletedRuns == 0 && !r5.Record.HasTime, "dnf-transient");
            Check(GetRecord("probe-dnf") == null, "dnf-not-stored");
            Check(CompletedTrackCount == 1, "completed-count");
            Check(FormatTrackRecord(dnfOnly).Contains("--:--.-"), "dnf-format-empty");
            Check(FormatSelectedRecord(lap).Contains("最佳用时 01:38."), "lap-format");

            var endless = new TrackDef { Id = "probe-endless", Mode = "endless", Layout = "endless" };
            RunRecordResult e1 = RecordRun(endless, 300f, true, 12000, 20.5f, 180f, "dune-t4", "Dune T4");
            RunRecordResult e2 = RecordRun(endless, 280f, true, 15000, 18.0f, 195f, "dune-t4", "Dune T4");
            Check(e1.IsNewBest && e1.Record.CompletedRuns == 1 && e1.Record.BestScore == 12000
                  && Mathf.Abs(e1.Record.BestDistanceKm - 20.5f) < 1e-3f, "endless-first");
            Check(e2.IsNewBest && e2.Record.CompletedRuns == 2 && e2.Record.BestScore == 15000
                  && Mathf.Abs(e2.Record.BestDistanceKm - 20.5f) < 1e-3f, "endless-score-only");
            Check(FormatTrackRecord(endless).Contains("20.50 km"), "endless-format");

            var workshopA = new TrackDef
            {
                Id = "workshop", Mode = "lap", Layout = "workshop",
                Seed = 7701, Theme = TrackTheme.Alpine, LengthMeters = 18000f,
            };
            var workshopB = new TrackDef
            {
                Id = "workshop", Mode = "lap", Layout = "workshop",
                Seed = 7702, Theme = TrackTheme.City, LengthMeters = 21000f,
            };
            Check(RecordKey(workshopA) != RecordKey(workshopB), "workshop-separate-keys");
            RecordRun(workshopA, 200f, false, 5000, 18f, 200f, "apex-gt", "Apex GT");
            RecordRun(workshopB, 150f, false, 5200, 21f, 210f, "neon-rs", "Neon RS");
            RecordRun(workshopA, 190f, false, 5100, 18f, 205f, "apex-gt", "Apex GT");
            TrackRecord? wsARec = GetRecord(workshopA);
            TrackRecord? wsBRec = GetRecord(workshopB);
            Check(wsARec != null && wsARec.CompletedRuns == 2 && Mathf.Abs(wsARec.BestTimeSeconds - 190f) < 1e-3f,
                "workshop-a-record");
            Check(wsBRec != null && wsBRec.CompletedRuns == 1 && Mathf.Abs(wsBRec.BestTimeSeconds - 150f) < 1e-3f,
                "workshop-b-record");
            Check(CompletedTrackCount == 3, "workshop-counts-once");

            // 冷启动回读：清空静态缓存后从磁盘重新加载，模拟重启游戏。
            ResetInMemoryForProbe();
            EnsureLoaded();
            Check(Mathf.Abs(MasterVolume - 0.42f) < 1e-3f, "reload-volume");
            Check(Mathf.Abs(MusicVolume - 0.66f) < 1e-3f, "reload-music-volume");
            Check(WeatherVariant == 2, "reload-weather");
            Check(Mathf.Abs(SteerSensitivity - 1.25f) < 1e-3f, "reload-sensitivity");
            Check(!MusicEnabled, "reload-music");
            Check(SelectedMusicTrack == GameMusic.Tracks.Length - 1, "reload-music-track");
            Check(Mathf.Abs(AiSpeedBoost - 0.07f) < 1e-3f, "reload-ai-speed-boost");
            Check(HiddenVehicleUnlocked, "reload-hidden-vehicle-unlocked");
            Check(!MultiplayerLiteRendering, "reload-multiplayer-lite-off");
            Check(SelectedGarageVehicleIds.Length == 6 && SelectedGarageVehicleIds[0] == "mclaren-p1",
                "reload-garage-six");
            TrackRecord? lapRec = GetRecord("probe-lap");
            Check(lapRec != null && lapRec.CompletedRuns == 3 && Mathf.Abs(lapRec.BestTimeSeconds - 98.25f) < 1e-3f
                  && lapRec.BestScore == 5200 && Mathf.Abs(lapRec.TopSpeedKph - 220f) < 1e-3f
                  && lapRec.VehicleId == "neon-rs", "reload-lap-record");
            Check(GetRecord("probe-dnf") == null, "reload-dnf-absent");
            TrackRecord? endRec = GetRecord("probe-endless");
            Check(endRec != null && endRec.CompletedRuns == 2 && endRec.BestScore == 15000
                  && Mathf.Abs(endRec.BestDistanceKm - 20.5f) < 1e-3f, "reload-endless-record");
            TrackRecord? wsAReload = GetRecord(workshopA);
            TrackRecord? wsBReload = GetRecord(workshopB);
            Check(wsAReload != null && wsAReload.CompletedRuns == 2 && Mathf.Abs(wsAReload.BestTimeSeconds - 190f) < 1e-3f
                  && wsBReload != null && wsBReload.CompletedRuns == 1 && Mathf.Abs(wsBReload.BestTimeSeconds - 150f) < 1e-3f,
                "reload-workshop-records");
            Check(CompletedTrackCount == 3, "reload-completed-count");
            Check(System.IO.File.Exists(tempPath), "file-exists");
        }
        catch (Exception ex)
        {
            ok = false;
            failures.Add($"exception:{ex.GetType().Name}:{ex.Message}");
        }
        finally
        {
            try { if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath); } catch { }
            _pathOverride = previousOverride;
            _loaded = previousLoaded;
            MasterVolume = previousVolume;
            MusicVolume = previousMusicVolume;
            WeatherVariant = previousWeather;
            SteerSensitivity = previousSensitivity;
            MusicEnabled = previousMusic;
            SelectedMusicTrack = previousMusicTrack;
            ItemModeEnabled = previousItemMode;
            HiddenVehicleUnlocked = previousHiddenUnlocked;
            MultiplayerLiteRendering = previousMultiplayerLite;
            _selectedGarageVehicleIds = SanitizeGarageIds(previousGarageIds, HiddenVehicleUnlocked);
            AiSpeedBoost = previousAiSpeedBoost;
            AiCompanionCount = previousAiCount;
            previousSlots.CopyTo(AiSlots, 0);
            AiStrategies.Clear();
            foreach (KeyValuePair<string, string> kv in previousAiStrategies) AiStrategies[kv.Key] = kv.Value;
            Records.Clear();
            foreach (KeyValuePair<string, TrackRecord> kv in previousRecords)
                Records[kv.Key] = kv.Value;
            RecordIds.Clear();
            RecordIds.AddRange(previousRecordIds);
        }
        return $"PROFILE_PROBE {(ok ? "PASS" : "FAIL")} failures={failures.Count}" +
               (failures.Count == 0 ? " settings+records+dnf+endless+reload=ok" : " reasons=" + string.Join(",", failures));
    }

    private static void ResetInMemoryForProbe()
    {
        _loaded = false;
        Records.Clear();
        RecordIds.Clear();
        MasterVolume = 0.68f;
        MusicVolume = 0.90f;
        WeatherVariant = 0;
        SteerSensitivity = 1.0f;
        MusicEnabled = true;
        SelectedMusicTrack = 0;
        ItemModeEnabled = false;
        HiddenVehicleUnlocked = false;
        MultiplayerLiteRendering = true;
        _selectedGarageVehicleIds = (string[])GameData.DefaultGarageIds.Clone();
        AiSpeedBoost = AiSpeedBoostMax;
        AiCompanionCount = 1;
        Array.Clear(AiSlots);
        AiStrategies.Clear();
    }

    private static TrackRecord CloneRecord(TrackRecord rec) => new()
    {
        BestTimeSeconds = rec.BestTimeSeconds,
        BestScore = rec.BestScore,
        BestDistanceKm = rec.BestDistanceKm,
        TopSpeedKph = rec.TopSpeedKph,
        CompletedRuns = rec.CompletedRuns,
        VehicleId = rec.VehicleId,
        VehicleName = rec.VehicleName,
    };

    public static string FormatTime(float seconds)
    {
        if (seconds <= 0.01f) return "--:--.-";
        int min = (int)(seconds / 60f);
        float sec = seconds - min * 60f;
        return string.Create(CultureInfo.InvariantCulture, $"{min:00}:{sec:00.0}");
    }

    public static string FormatTrackRecord(TrackDef def)
    {
        TrackRecord? rec = GetRecord(def);
        if (rec == null || rec.CompletedRuns <= 0) return "个人记录  --:--.-";
        if (def.IsEndless)
            return $"个人记录  {rec.BestDistanceKm:0.00} km · {rec.BestScore:N0} 分";
        return $"个人记录  {FormatTime(rec.BestTimeSeconds)}  ·  {rec.CompletedRuns} 次完赛";
    }

    public static string FormatSelectedRecord(TrackDef def)
    {
        TrackRecord? rec = GetRecord(def);
        if (rec == null || rec.CompletedRuns <= 0)
            return $"{def.ShortName} · 尚无完赛记录，完成首跑后将自动写入个人最佳";
        string vehicle = string.IsNullOrWhiteSpace(rec.VehicleName) ? "" : $"  ·  {rec.VehicleName}";
        if (def.IsEndless)
            return $"{def.ShortName} · 最远 {rec.BestDistanceKm:0.00} km  ·  最高 {rec.BestScore:N0} 分  ·  极速 {rec.TopSpeedKph:0} km/h{vehicle}";
        return $"{def.ShortName} · 最佳用时 {FormatTime(rec.BestTimeSeconds)}  ·  极速 {rec.TopSpeedKph:0} km/h  ·  {rec.CompletedRuns} 次完赛{vehicle}";
    }

    public static void Save()
    {
        EnsureLoaded();
        var cfg = new ConfigFile();
        cfg.SetValue(SettingsSection, "master_volume", MasterVolume);
        cfg.SetValue(SettingsSection, "music_volume", MusicVolume);
        cfg.SetValue(SettingsSection, "weather_variant", WeatherVariant);
        cfg.SetValue(SettingsSection, "steer_sensitivity", SteerSensitivity);
        cfg.SetValue(SettingsSection, "music_enabled", MusicEnabled);
        cfg.SetValue(SettingsSection, "music_track_index", SelectedMusicTrack);
        cfg.SetValue(SettingsSection, "item_mode_enabled", ItemModeEnabled);
        cfg.SetValue(SettingsSection, "hidden_vehicle_unlocked", HiddenVehicleUnlocked);
        cfg.SetValue(SettingsSection, "multiplayer_lite_rendering", MultiplayerLiteRendering);
        cfg.SetValue(SettingsSection, "garage_vehicle_ids", string.Join(",", _selectedGarageVehicleIds));
        cfg.SetValue(SettingsSection, "ai_speed_boost", AiSpeedBoost);
        cfg.SetValue(SettingsSection, "ai_companion_count", AiCompanionCount);
        for (int slot = 0; slot < AiSlotCount; slot++)
        {
            cfg.SetValue(SettingsSection, $"ai_slot_{slot}_vehicle", AiSlots[slot].Vehicle ?? "");
            cfg.SetValue(SettingsSection, $"ai_slot_{slot}_strategy", AiSlots[slot].Strategy ?? "");
        }
        foreach (KeyValuePair<string, string> kv in AiStrategies)
            cfg.SetValue(SettingsSection, "ai_strategy_" + kv.Key, kv.Value);
        cfg.SetValue(SettingsSection, RecordIdsKey, string.Join(",", RecordIds));
        foreach (KeyValuePair<string, TrackRecord> kv in Records)
        {
            string section = RecordSection(kv.Key);
            TrackRecord rec = kv.Value;
            cfg.SetValue(section, "best_time", rec.BestTimeSeconds);
            cfg.SetValue(section, "best_score", rec.BestScore);
            cfg.SetValue(section, "best_distance_km", rec.BestDistanceKm);
            cfg.SetValue(section, "top_speed_kph", rec.TopSpeedKph);
            cfg.SetValue(section, "completed_runs", rec.CompletedRuns);
            cfg.SetValue(section, "vehicle_id", rec.VehicleId);
            cfg.SetValue(section, "vehicle_name", rec.VehicleName);
        }
        Error err = cfg.Save(ConfigPath);
        if (err != Error.Ok) GD.PushWarning($"[PlayerProfile] save failed err={err} path={ConfigPath}");
    }

    private static string RecordSection(string trackId) => "record_" + trackId;

    private static string[] SanitizeGarageIds(IEnumerable<string>? ids, bool hiddenUnlocked)
    {
        VehicleDef[] resolved = GameData.GarageVehicles(ids, hiddenUnlocked);
        var result = new string[resolved.Length];
        for (int i = 0; i < resolved.Length; i++) result[i] = resolved[i].Id;
        return result;
    }

    private static float ReadFloat(ConfigFile cfg, string section, string key, float fallback)
    {
        if (!cfg.HasSectionKey(section, key)) return fallback;
        Variant v = cfg.GetValue(section, key);
        return v.VariantType switch
        {
            Variant.Type.Float => v.AsSingle(),
            Variant.Type.Int => v.AsInt32(),
            _ => float.TryParse(v.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : fallback,
        };
    }

    private static int ReadInt(ConfigFile cfg, string section, string key, int fallback)
    {
        if (!cfg.HasSectionKey(section, key)) return fallback;
        Variant v = cfg.GetValue(section, key);
        return v.VariantType switch
        {
            Variant.Type.Int => v.AsInt32(),
            Variant.Type.Float => Mathf.RoundToInt(v.AsSingle()),
            _ => int.TryParse(v.AsString(), out int parsed) ? parsed : fallback,
        };
    }

    private static string ReadString(ConfigFile cfg, string section, string key, string fallback)
    {
        return cfg.HasSectionKey(section, key) ? cfg.GetValue(section, key).AsString() : fallback;
    }

    private static bool ReadBool(ConfigFile cfg, string section, string key, bool fallback)
    {
        if (!cfg.HasSectionKey(section, key)) return fallback;
        Variant v = cfg.GetValue(section, key);
        return v.VariantType switch
        {
            Variant.Type.Bool => v.AsBool(),
            Variant.Type.Int => v.AsInt32() != 0,
            _ => bool.TryParse(v.AsString(), out bool parsed) ? parsed : fallback,
        };
    }
}
