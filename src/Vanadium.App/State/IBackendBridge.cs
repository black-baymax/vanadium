using ServiceLib.Enums;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using Vanadium.App.Shell;

namespace Vanadium.App.State;

public interface IBackendBridge : IDisposable
{
    IReadOnlyList<ServerRowSnapshot> Servers { get; }
    IReadOnlyList<SubGroupSnapshot> Subscriptions { get; }
    IReadOnlyList<RoutingProfileSnapshot> Routings { get; }
    LiveSpeedSnapshot Speed { get; }
    IReadOnlyList<ConnectionRowSnapshot> Connections { get; }
    IReadOnlyList<ProxyGroupSnapshot> ProxyGroups { get; }
    bool IsReloading { get; }
    bool HasPendingUiWork { get; }
    Config? Config { get; }

    IReadOnlyList<LogEntrySnapshot> DrainPendingLogs();
    IReadOnlyList<PendingToast> DrainPendingToasts();

    event Action<ProfileItem>? EditServerRequested;
    event Action<string, string>? ShareQrRequested;
    event Action<SubItem>? EditSubscriptionRequested;
    event Action<RoutingItem, RulesItem?>? EditRoutingRuleRequested;
    event Action<RoutingItem, bool>? EditRoutingProfileRequested;
    event Action? OpenUpdateSheetRequested;

    Task InitializeAsync();
    Task RefreshServersAsync();
    Task ActivateServerAsync(string indexId);
    Task ReloadCoreAsync();
    Task<int> ImportFromTextAsync(string text, string? subId = null);
    Task DuplicateServersAsync(IReadOnlyList<string> ids);
    Task DeleteServersAsync(IReadOnlyList<string> ids);
    Task RunPingAsync(IReadOnlyList<string> ids, bool realDelay);
    Task RunSpeedtestAsync(IReadOnlyList<string> ids);
    Task<ProfileItem?> GetProfileItemAsync(string indexId);
    Task SaveServerAsync(ProfileItem item);
    Task<string?> GetShareUriAsync(string indexId);

    Task SetTunEnabledAsync(bool enabled);
    Task SetSysProxyTypeAsync(ESysProxyType type);
    Task SelectRoutingAsync(string routingId);

    Task RefreshClashAsync();
    Task CloseConnectionAsync(string? id);
    Task SelectClashProxyAsync(string groupName, string nodeName);
    Task TestClashGroupDelayAsync(string groupName);

    Task UpdateSubscriptionsAsync(string? subId, bool viaProxy);
    Task SaveSubscriptionAsync(SubItem item);
    Task DeleteSubscriptionAsync(string id);

    Task SaveRoutingAsync(RoutingItem item);
    Task DeleteRoutingAsync(string id);
    Task ApplyRegionalPresetAsync(EPresetType preset);
    Task SaveConfigAsync();
    Task WaitForUpdateAsync(CancellationToken ct);
}
