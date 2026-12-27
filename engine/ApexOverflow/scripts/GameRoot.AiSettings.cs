using Godot;
using System;
using System.Linq;

namespace ApexOverflowNative;

public sealed partial class GameRoot
{
    private static readonly string[] AiStrategyNames = AiStrategies.Ids
        .Select(id => AiStrategies.Get(id).Name).Prepend("自动匹配").ToArray();
    private static readonly string[] AiGridSizes = { "关闭陪跑", "1 名陪跑", "2 名陪跑", "3 名陪跑" };

    private void BuildAiWheels(Panel card)
    {
        MakeSettingsLabel(card, "陪跑数量", 12, SettingsPalette.Text,
            new Vector2(18f, 52f), new Vector2(98f, 20f), true);
        _aiCountWheel = MakeSettingsWheel(card, new Vector2(118f, 38f), new Vector2(392f, 44f), "");
        _aiCountWheel.SelectionChanged += count =>
        {
            PlayerProfile.SetAiCompanionCount(count);
            RefreshAiSettingsUi();
            _audio?.PlayUiClick();
        };
        MakeSettingsLabel(card, "车手", 10, SettingsPalette.Muted, new Vector2(18f, 88f), new Vector2(48f, 16f));
        MakeSettingsLabel(card, "车型  /  VEHICLE", 10, SettingsPalette.Muted, new Vector2(68f, 88f),
            new Vector2(244f, 16f), false, HorizontalAlignment.Center);
        MakeSettingsLabel(card, "驾驶策略  /  STYLE", 10, SettingsPalette.Muted, new Vector2(320f, 88f),
            new Vector2(190f, 16f), false, HorizontalAlignment.Center);
        for (int index = 0; index < PlayerProfile.AiSlotCount; index++)
        {
            int slot = index;
            float top = 106f + slot * 46f;
            _aiDriverLabels[slot] = MakeSettingsLabel(card, $"AI {slot + 1:00}", 11, SettingsPalette.CyanBright,
                new Vector2(18f, top + 12f), new Vector2(48f, 20f), true);
            var car = MakeSettingsWheel(card, new Vector2(68f, top), new Vector2(244f, 41f), "");
            var strategy = MakeSettingsWheel(card, new Vector2(320f, top), new Vector2(190f, 41f), "");
            _aiVehicleWheels[slot] = car;
            _aiStrategyWheels[slot] = strategy;
            car.SelectionChanged += choice =>
            {
                PlayerProfile.SetAiSlot(slot, vehicle: choice == 0 ? "" : AiVehicleDeck[choice - 1].Id);
                _audio?.PlayUiClick();
            };
            strategy.SelectionChanged += choice =>
            {
                PlayerProfile.SetAiSlot(slot, strategy: choice == 0 ? "" : AiStrategies.Ids[choice - 1]);
                _audio?.PlayUiClick();
            };
        }
        MakeSettingsLabel(card, "滚轮切换 · 按编号顺序出场，灰色行可预设。阵容下次开赛生效。", 10,
            SettingsPalette.Muted, new Vector2(18f, 245f), new Vector2(492f, 18f));
    }

    private static VehicleDef[] AiVehicleDeck => PlayerProfile.HiddenVehicleUnlocked ? GameData.AllVehicles : GameData.Vehicles;

    private void RefreshAiSettingsUi()
    {
        int count = PlayerProfile.AiCompanionCount;
        _lblAiCountValue.Text = count == 0 ? "关闭 · 纯单人计时" : $"{count} 名 AI 同场";
        _aiCountWheel.SetItems(AiGridSizes, count);
        VehicleDef[] deck = AiVehicleDeck;
        string[] names = deck.Select(vehicle => vehicle.ShortName).Prepend("随机车型").ToArray();
        for (int slot = 0; slot < PlayerProfile.AiSlotCount; slot++)
        {
            var choice = PlayerProfile.AiSlot(slot);
            _aiVehicleWheels[slot].SetItems(names, 1 + Array.FindIndex(deck, vehicle => vehicle.Id == choice.Vehicle));
            _aiStrategyWheels[slot].SetItems(AiStrategyNames, 1 + Array.IndexOf(AiStrategies.Ids, choice.Strategy));
            Color tint = slot < count ? Colors.White : new Color(0.68f, 0.68f, 0.68f);
            _aiDriverLabels[slot].Modulate = _aiVehicleWheels[slot].Modulate = _aiStrategyWheels[slot].Modulate = tint;
        }
    }
}
