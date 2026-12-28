using System;

namespace ApexOverflowNative;

/// <summary>
/// 香港地图完成后的设置页接入点。香港模块实现此接口并调用
/// <see cref="HongKongSettingsBridge.Register"/> 即可接管设置页预留位。
/// </summary>
internal interface IHongKongSettingsProvider
{
    string Title { get; }
    string Detail { get; }
    string ActionText { get; }
    bool CanActivate { get; }
    void Activate();
}

/// <summary>
/// 设置中心与香港地图之间的单向桥接：主程序只负责展示预留位和转发点击，
/// 不依赖尚未完成的路网、场景或画质实现。
/// </summary>
internal static class HongKongSettingsBridge
{
    private const string PlaceholderTitle = "香港地图 · 扩展设置";
    private const string PlaceholderDetail = "维多利亚港环线使用通用画质设置，可在世界地图选择日间或夜晚。";
    private const string PlaceholderAction = "通用设置";

    private static IHongKongSettingsProvider? _provider;

    internal static event Action? Changed;

    internal static string Title => string.IsNullOrWhiteSpace(_provider?.Title) ? PlaceholderTitle : _provider!.Title;
    internal static string Detail => string.IsNullOrWhiteSpace(_provider?.Detail) ? PlaceholderDetail : _provider!.Detail;
    internal static string ActionText => string.IsNullOrWhiteSpace(_provider?.ActionText) ? PlaceholderAction : _provider!.ActionText;
    internal static bool CanActivate => _provider?.CanActivate == true;
    internal static bool IsConnected => _provider != null;

    internal static void Register(IHongKongSettingsProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
        NotifyChanged();
    }

    internal static bool Unregister(IHongKongSettingsProvider provider)
    {
        if (!ReferenceEquals(_provider, provider)) return false;
        _provider = null;
        NotifyChanged();
        return true;
    }

    internal static void NotifyChanged() => Changed?.Invoke();

    internal static bool Activate()
    {
        if (_provider?.CanActivate != true) return false;
        _provider.Activate();
        return true;
    }
}
