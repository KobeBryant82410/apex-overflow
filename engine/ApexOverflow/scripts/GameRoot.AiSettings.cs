using Godot;
using System;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private static readonly string[] AiStrategyIds = { "pace", "attack", "defend", "drift", "rain" };
    private static readonly string[] AiStrategyNames = { "巡航节奏", "进攻超车", "防守卡位", "漂移表演", "稳健雨战" };
    private static readonly string[] AiStrategyDescriptions =
    {
        "稳定节拍与燃油效率，弯前早收油，适合长距离基准圈",
        "更晚刹车、主动寻找超车窗口，直道末尾积极使用氮气",
        "占据内侧并压缩对手走线，碰撞后快速回到战斗位置",
        "提高横向摆幅与手刹机会，用高风险换更高观赏性",
        "提前制动与保守出弯，湿滑或高速发卡弯更少失误",
    };

    private static string DefaultAiStrategy(string vehicleId)
    {
        int index = Math.Max(0, Array.IndexOf(GameData.Vehicles, GameData.Vehicle(vehicleId)));
        return AiStrategyIds[index % AiStrategyIds.Length];
    }

    private static string ConfiguredAiStrategy(VehicleDef vehicle)
    {
        string configured = PlayerProfile.AiStrategyFor(vehicle.Id);
        int index = Array.IndexOf(AiStrategyIds, configured);
        return index >= 0 ? AiStrategyIds[index] : DefaultAiStrategy(vehicle.Id);
    }

    private void CycleAiCountSetting()
    {
        PlayerProfile.SetAiCompanionCount((PlayerProfile.AiCompanionCount + 1) % 4);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void CycleAiMappingVehicle()
    {
        VehicleDef[] deck = GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked);
        _settingsAiVehicleIndex = (_settingsAiVehicleIndex + 1 + deck.Length) % Math.Max(1, deck.Length);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void CycleAiStrategySetting()
    {
        VehicleDef[] deck = GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked);
        VehicleDef vehicle = deck[Mathf.Clamp(_settingsAiVehicleIndex, 0, Math.Max(0, deck.Length - 1))];
        string current = ConfiguredAiStrategy(vehicle);
        int index = Math.Max(0, Array.IndexOf(AiStrategyIds, current));
        PlayerProfile.SetAiStrategy(vehicle.Id, AiStrategyIds[(index + 1) % AiStrategyIds.Length]);
        RefreshSettingsUi();
        _audio?.PlayUiClick();
    }

    private void RefreshAiSettingsUi()
    {
        int count = Mathf.Clamp(PlayerProfile.AiCompanionCount, 0, 3);
        VehicleDef[] deck = GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked);
        if (deck.Length == 0) return;
        _settingsAiVehicleIndex = Mathf.Clamp(_settingsAiVehicleIndex, 0, deck.Length - 1);
        VehicleDef vehicle = deck[_settingsAiVehicleIndex];
        string strategyId = ConfiguredAiStrategy(vehicle);
        int strategyIndex = Math.Max(0, Array.IndexOf(AiStrategyIds, strategyId));

        if (_aiCountWheel != null && _aiVehicleWheel != null && _aiStrategyWheel != null)
        {
            _aiCountWheel.SetItems(new[]
            {
                "关闭  ·  纯单人计时",
                "1 名 AI 陪跑",
                "2 名 AI 陪跑",
                "3 名 AI 陪跑",
            }, count);
            var vehicleItems = new string[deck.Length];
            for (int i = 0; i < deck.Length; i++)
                vehicleItems[i] = deck[i].ShortName;
            _aiVehicleWheel.SetItems(vehicleItems, _settingsAiVehicleIndex);
            _aiStrategyWheel.SetItems(AiStrategyNames, strategyIndex);
        }

        _lblAiCountValue.Text = count == 0 ? "关闭 · 纯单人计时" : $"{count} 名 AI 同场";
        if (_btnAiCount != null) _btnAiCount.Text = count == 0 ? "AI 陪跑  ·  关闭 OFF" : $"AI 陪跑  ·  {count} 名  ·  点击切换";
        if (_btnAiMappingVehicle != null) _btnAiMappingVehicle.Text = $"分配车辆  ·  {vehicle.ShortName}";
        if (_btnAiStrategy != null) _btnAiStrategy.Text = $"策略  ·  {AiStrategyNames[strategyIndex]}";
        _lblAiStrategyValue.Text = $"{AiStrategyIds[strategyIndex]}  ·  {AiStrategyDescriptions[strategyIndex]}";
    }
}
