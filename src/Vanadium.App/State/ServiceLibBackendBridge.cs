using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using CuiSharp;
using ReactiveUI.Primitives.Extensions;
using ServiceLib;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Events;
using ServiceLib.Handler;
using ServiceLib.Handler.Builder;
using ServiceLib.Handler.Data;
using ServiceLib.Handler.Fmt;
using ServiceLib.Handler.SysProxy;
using ServiceLib.Helper;
using ServiceLib.Manager;
using System.Text.Json;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using ServiceLib.Services;
using Vanadium.App.Shell;

namespace Vanadium.App.State;

public sealed class ServiceLibBackendBridge : IBackendBridge
{
    private const int SparkCapacity = 24;
    private const int HistoryCapacity = 60;

    private readonly Config _config;
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly SemaphoreSlim _clashGate = new(1, 1);
    private readonly SemaphoreSlim _uiSignal = new(0, 1);
    private readonly object _telemetryLock = new();
    private readonly ConcurrentQueue<LogEntrySnapshot> _pendingLogs = new();
    private readonly ConcurrentQueue<PendingToast> _pendingToasts = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly float[] _sparkRing = new float[SparkCapacity];
    private readonly float[] _downHistoryRing = new float[HistoryCapacity];
    private readonly float[] _upHistoryRing = new float[HistoryCapacity];
    private int _sparkCount;
    private int _historyCount;
    private SpeedtestService? _speedtest;
    private ClashItem? _lastClashItem;
    private long _lastProxyDownBps;
    private long _lastProxyUpBps;
    private long _lastDirectDownBps;
    private long _lastDirectUpBps;
    private long _speedSampleSeq;
    private long _prevXrayProxyUpBytes;
    private long _prevXrayProxyDownBytes;
    private long _prevXrayDirectUpBytes;
    private long _prevXrayDirectDownBytes;
    private bool _hasXrayBaseline;
    private ECoreType _mainCoreType = ECoreType.Xray;
    private bool _hasTunPreService;
    private int _clashConsecutiveFailures;
    private volatile bool _reloadPending;
    private CancellationTokenSource? _debouncedReloadCts;
    private CancellationTokenSource? _telemetryCts;
    private CancellationTokenSource? _autoPingCts;
    private string? _lastSnackMsg;
    private DateTimeOffset _lastSnackUtc = DateTimeOffset.MinValue;
    private volatile bool _hasPendingUiWork;
    private volatile bool _disposed;

    public ServiceLibBackendBridge()
    {
        _config = ConfigTextHandler.Config;
    }

    public IReadOnlyList<ServerRowSnapshot> Servers { get; private set; } = [];
    public IReadOnlyList<SubGroupSnapshot> Subscriptions { get; private set; } = [];
    public IReadOnlyList<RoutingProfileSnapshot> Routings { get; private set; } = [];
    public LiveSpeedSnapshot Speed { get; private set; } = new(0, 0, 0, 0, [], "Mixed :10808", "No active server", 0, false, ESysProxyType.ForcedClear, string.Empty);
    public IReadOnlyList<ConnectionRowSnapshot> Connections { get; private set; } = [];
    public IReadOnlyList<ProxyGroupSnapshot> ProxyGroups { get; private set; } = [];
    public bool IsReloading { get; private set; }
    public bool HasPendingUiWork => _hasPendingUiWork || !_pendingLogs.IsEmpty || !_pendingToasts.IsEmpty;
    public Config? Config => _config;

    public event Action<ProfileItem>? EditServerRequested;
    public event Action<string, string>? ShareQrRequested;
    public event Action<SubItem>? EditSubscriptionRequested;
    public event Action<RoutingItem, RulesItem?>? EditRoutingRuleRequested;
    public event Action<RoutingItem, bool>? EditRoutingProfileRequested;
    public event Action? OpenUpdateSheetRequested;

    public IReadOnlyList<LogEntrySnapshot> DrainPendingLogs()
    {
        var list = new List<LogEntrySnapshot>();
        while (_pendingLogs.TryDequeue(out var item))
        {
            list.Add(item);
        }

        _hasPendingUiWork = !_pendingToasts.IsEmpty;
        return list;
    }

    public IReadOnlyList<PendingToast> DrainPendingToasts()
    {
        var list = new List<PendingToast>();
        while (_pendingToasts.TryDequeue(out var item))
        {
            list.Add(item);
        }

        _hasPendingUiWork = !_pendingLogs.IsEmpty;
        return list;
    }

    public void RequestEditServer(ProfileItem item) => EditServerRequested?.Invoke(item);
    public void RequestShareQr(string remarks, string uri) => ShareQrRequested?.Invoke(remarks, uri);
    public void RequestEditSub(SubItem item) => EditSubscriptionRequested?.Invoke(item);
    public void RequestEditRoutingRule(RoutingItem routing, RulesItem? rule) => EditRoutingRuleRequested?.Invoke(routing, rule);
    public void RequestEditRoutingProfile(RoutingItem routing, bool isNew) => EditRoutingProfileRequested?.Invoke(routing, isNew);
    public void RequestOpenUpdateSheet() => OpenUpdateSheetRequested?.Invoke();

    public async Task InitializeAsync()
    {
        AppManager.Instance.ShowInTaskbar = true;

        SubscribeAppEvents();

        await ConfigDbHandler.InitBuiltinRouting();
        await ConfigDbHandler.InitBuiltinDNS();
        await ConfigDbHandler.InitBuiltinFullConfigTemplate();
        await ProfileExManager.Instance.Init();
        await CoreManager.Instance.Init(_config, OnCoreMessageAsync);
        await CertPemManager.Instance.Init(_config);
        TaskManager.Instance.RegUpdateTask(_config, OnTaskUpdateAsync);

        if (!_config.GuiItem.EnableStatistics || !_config.GuiItem.DisplayRealTimeSpeed)
        {
            _config.GuiItem.EnableStatistics = true;
            _config.GuiItem.DisplayRealTimeSpeed = true;
            await ConfigTextHandler.SaveConfig();
        }

        // Keep StatisticsManager initialized for SQLite ServerStatItem persistence;
        // live UI telemetry is driven by our byte-accurate 1Hz loop below.
        await StatisticsManager.Instance.Init(_config, static _ => Task.CompletedTask);
        StartLiveTelemetryLoop();

        await RefreshServersAsync();
        await SysProxyHandler.UpdateSysProxy(_config, false);
        _ = ReloadCoreAsync();
    }

    public async Task RefreshServersAsync()
    {
        var subs = await ConfigDbQuery.SubItems() ?? [];
        var allModels = await ConfigDbQuery.ProfileModels(string.Empty, string.Empty) ?? [];
        await ConfigTextHandler.SetDefaultServer(allModels);

        var stats = (_config.GuiItem.EnableStatistics ? StatisticsManager.Instance.ServerStat : null) ?? [];
        var extras = await ProfileExManager.Instance.GetProfileExs() ?? [];

        var statMap = stats.ToDictionary(s => s.IndexId, s => s);
        var extraMap = extras.ToDictionary(e => e.IndexId, e => e);
        var subMap = subs.ToDictionary(s => s.Id, s => s.Remarks ?? string.Empty);

        var rows = new List<ServerRowSnapshot>(allModels.Count);
        foreach (var model in allModels)
        {
            statMap.TryGetValue(model.IndexId, out var st);
            extraMap.TryGetValue(model.IndexId, out var ex);
            var subName = !string.IsNullOrEmpty(model.Subid) && subMap.TryGetValue(model.Subid, out var sn)
                ? sn
                : "Local";

            rows.Add(new ServerRowSnapshot(
                IndexId: model.IndexId,
                Remarks: model.Remarks ?? string.Empty,
                Address: model.Address ?? string.Empty,
                Port: model.Port,
                ConfigType: model.ConfigType,
                Network: model.Network ?? "raw",
                StreamSecurity: model.StreamSecurity ?? "none",
                SubId: model.Subid ?? string.Empty,
                SubRemarks: subName,
                IsActive: model.IndexId == _config.IndexId,
                DelayMs: ex?.Delay ?? model.Delay,
                SpeedMbps: ex?.Speed ?? model.Speed,
                TotalUp: st is null ? string.Empty : Utils.HumanFy(st.TotalUp),
                TotalDown: st is null ? string.Empty : Utils.HumanFy(st.TotalDown),
                ShareUri: string.Empty));
        }

        Servers = rows;
        Subscriptions = subs.Select(s => new SubGroupSnapshot(
            s.Id,
            s.Remarks ?? string.Empty,
            s.Url ?? string.Empty,
            s.Enabled,
            rows.Count(r => r.SubId == s.Id),
            rows.Any(r => r.SubId == s.Id && r.IsActive),
            s.AutoUpdateInterval,
            s.Filter ?? string.Empty,
            s.UserAgent ?? string.Empty,
            s.Sort)).ToList();

        var routingItems = await ConfigDbQuery.RoutingItems() ?? [];
        Routings = routingItems.Select(r => new RoutingProfileSnapshot(
            r.Id,
            r.Remarks ?? "Routing",
            r.IsActive,
            r.RuleNum,
            r.DomainStrategy ?? "IPIfNonMatch",
            JsonUtils.Deserialize<List<RulesItem>>(r.RuleSet) ?? [],
            DomainStrategy4Singbox: r.DomainStrategy4Singbox ?? string.Empty,
            FinalOutboundTag: r.FinalOutboundTag ?? string.Empty,
            CustomRulesetPath4Singbox: r.CustomRulesetPath4Singbox ?? string.Empty,
            Url: r.Url ?? string.Empty,
            Sort: r.Sort,
            Locked: r.Locked,
            Enabled: r.Enabled,
            CustomIcon: r.CustomIcon ?? string.Empty)).ToList();

        UpdateSpeedHeaderSnapshot();
        EnsureFallbackProxyGroups();
        SignalUiUpdate();
    }

    public async Task ActivateServerAsync(string indexId)
    {
        if (string.IsNullOrEmpty(indexId) || indexId == _config.IndexId)
        {
            return;
        }

        var item = await ConfigDbQuery.GetProfileItem(indexId);
        if (item is null)
        {
            EnqueueToast(ResUI.PleaseSelectServer, Tone.Warning);
            return;
        }

        if (await ConfigTextHandler.SetDefaultServerIndex(indexId) == 0)
        {
            await RefreshServersAsync();
            await ReloadCoreAsync();
        }
    }

    public async Task ReloadCoreAsync()
    {
        if (!await _reloadGate.WaitAsync(0))
        {
            _reloadPending = true;
            return;
        }

        try
        {
            do
            {
                _reloadPending = false;
                IsReloading = true;
                ResetTelemetryBaseline();
                SignalUiUpdate();

                var profileItem = await ConfigTextHandler.GetDefaultServer();
                if (profileItem is null)
                {
                    EnqueueToast(ResUI.CheckServerSettings, Tone.Warning);
                    return;
                }

                var buildResult = await CoreConfigContextBuilder.BuildAll(_config, profileItem);
                if (!buildResult.Success)
                {
                    var err = buildResult.CombinedValidatorResult?.Errors.FirstOrDefault() ?? "Failed to build core config.";
                    EnqueueLog(err, LogLevel.Error);
                    EnqueueToast(err, Tone.Danger);
                    return;
                }

                _mainCoreType = buildResult.MainResult.Context.RunCoreType;
                _hasTunPreService = buildResult.PreSocksResult is not null;
                _clashConsecutiveFailures = 0;

                await CoreManager.Instance.LoadCore(buildResult.MainResult.Context, buildResult.PreSocksResult?.Context);
                await SysProxyHandler.UpdateSysProxy(_config, false);
                ResetTelemetryBaseline();
                await RefreshServersAsync();
                TriggerAutoPingActiveServer(profileItem.IndexId);
                _ = RefreshClashAsync();
                EnqueueToast($"Core active: {profileItem.Remarks}", Tone.Success);
            }
            while (_reloadPending && !_disposed);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ServiceLibBackendBridge", ex);
            EnqueueToast(ex.Message, Tone.Danger);
        }
        finally
        {
            IsReloading = false;
            _reloadGate.Release();
            SignalUiUpdate();
        }
    }

    private void ScheduleDebouncedReload(int delayMs = 300)
    {
        var nextCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _debouncedReloadCts, nextCts);
        try
        {
            prevCts?.Cancel();
            prevCts?.Dispose();
        }
        catch
        {
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, nextCts.Token).ConfigureAwait(false);
                if (!nextCts.Token.IsCancellationRequested && !_disposed)
                {
                    await ReloadCoreAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public async Task<int> ImportFromTextAsync(string text, string? subId = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var count = await ConfigDbHandler.AddBatchServers(text, subId ?? string.Empty, isSub: false);
        if (count > 0)
        {
            await RefreshServersAsync();
            EnqueueToast($"Imported {count} server(s)", Tone.Success);
        }
        else
        {
            EnqueueToast("No valid proxy links found in clipboard", Tone.Warning);
        }

        return count;
    }

    public async Task DuplicateServersAsync(IReadOnlyList<string> ids)
    {
        var items = await ConfigDbQuery.GetProfileItemsByIndexIds(ids);
        if (items.Count == 0)
        {
            return;
        }

        await ConfigDbHandler.CopyServer(items);
        await RefreshServersAsync();
        EnqueueToast($"Duplicated {items.Count} server(s)", Tone.Info);
    }

    public async Task DeleteServersAsync(IReadOnlyList<string> ids)
    {
        var items = await ConfigDbQuery.GetProfileItemsByIndexIds(ids);
        if (items.Count == 0)
        {
            return;
        }

        var deletedActive = items.Any(i => string.Equals(i.IndexId, _config.IndexId, StringComparison.Ordinal));
        await ConfigDbHandler.RemoveServers(items);
        await RefreshServersAsync();
        EnqueueToast($"Removed {items.Count} server(s)", Tone.Info);

        if (deletedActive)
        {
            if (Servers.Count > 0)
            {
                await ReloadCoreAsync();
            }
            else
            {
                await CoreManager.Instance.CoreStop();
            }
        }
    }

    public async Task RunPingAsync(IReadOnlyList<string> ids, bool realDelay)
    {
        var items = await ConfigDbQuery.GetProfileItemsByIndexIds(ids);
        if (items.Count == 0)
        {
            return;
        }

        _speedtest ??= new SpeedtestService(_config, OnSpeedTestResultAsync);
        var action = realDelay ? ESpeedActionType.Realping : ESpeedActionType.Tcping;
        await _speedtest.RunLoop(action, items);
    }

    public async Task RunSpeedtestAsync(IReadOnlyList<string> ids)
    {
        var items = await ConfigDbQuery.GetProfileItemsByIndexIds(ids);
        if (items.Count == 0)
        {
            return;
        }

        _speedtest ??= new SpeedtestService(_config, OnSpeedTestResultAsync);
        await _speedtest.RunLoop(ESpeedActionType.Speedtest, items);
    }

    public Task<ProfileItem?> GetProfileItemAsync(string indexId)
        => ConfigDbQuery.GetProfileItem(indexId);

    public async Task SaveServerAsync(ProfileItem item)
    {
        var result = await ConfigDbHandler.AddServer(item);
        if (result == 0)
        {
            await RefreshServersAsync();
            if (item.IndexId == _config.IndexId)
            {
                await ReloadCoreAsync();
            }

            EnqueueToast($"Saved {item.Remarks}", Tone.Success);
        }
        else
        {
            EnqueueToast("Failed to save server profile", Tone.Danger);
        }
    }

    public async Task<string?> GetShareUriAsync(string indexId)
    {
        var item = await ConfigDbQuery.GetProfileItem(indexId);
        return item is null ? null : FmtHandler.GetShareUri(item);
    }

    public async Task SetTunEnabledAsync(bool enabled)
    {
        if (_config.TunModeItem.EnableTun == enabled)
        {
            return;
        }

        if (enabled && Utils.IsWindows() && !Utils.IsAdministrator())
        {
            EnqueueToast("TUN mode requires administrator privileges on Windows", Tone.Warning);
        }

        _config.TunModeItem.EnableTun = enabled;
        await ConfigTextHandler.SaveConfig();
        UpdateSpeedHeaderSnapshot();
        await ReloadCoreAsync();
    }

    public async Task SetSysProxyTypeAsync(ESysProxyType type)
    {
        if (_config.SystemProxyItem.SysProxyType == type)
        {
            return;
        }

        _config.SystemProxyItem.SysProxyType = type;
        await SysProxyHandler.UpdateSysProxy(_config, false);
        await ConfigTextHandler.SaveConfig();
        UpdateSpeedHeaderSnapshot();
        EnqueueToast($"System proxy: {type}", Tone.Info);
    }

    public async Task SelectRoutingAsync(string routingId)
    {
        var item = await ConfigDbQuery.GetRoutingItem(routingId);
        if (item is null)
        {
            return;
        }

        if (await ConfigDbHandler.SetDefaultRouting(item) == 0)
        {
            await RefreshServersAsync();
            await ReloadCoreAsync();
        }
    }

    public async Task RefreshClashAsync()
    {
        if (!AppManager.Instance.IsRunningCore(ECoreType.sing_box) && !_hasTunPreService)
        {
            Connections = [];
            _lastClashItem = null;
            _clashConsecutiveFailures = 0;
            BuildFallbackProxyGroups();
            SignalUiUpdate();
            return;
        }

        if (!await _clashGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var baseUrl = $"{Global.HttpProtocol}{Global.Loopback}:{AppManager.Instance.StatePort2}";
            using var httpClient = HttpClientHelper.Instance.GetHttpClient(false);
            httpClient.Timeout = TimeSpan.FromSeconds(2);

            var anySuccess = false;
            try
            {
                var connsJson = await httpClient.GetStringAsync($"{baseUrl}/connections");
                var conns = JsonUtils.Deserialize<ClashConnections>(connsJson);
                anySuccess = true;
                if (conns?.connections is { } rawConns)
                {
                    var dtNow = DateTime.Now;
                    Connections = rawConns.Select(c =>
                    {
                        var dest = string.IsNullOrEmpty(c.metadata?.host) ? c.metadata?.destinationIP : c.metadata?.host;
                        var host = $"{dest}:{c.metadata?.destinationPort}";
                        var chain = c.chains is { Count: > 0 } ? string.Join(" -> ", c.chains) : string.Empty;
                        var span = dtNow - c.start.ToLocalTime();
                        var elapsed = span.TotalSeconds >= 0 ? span.ToString(@"hh\:mm\:ss") : "00:00:00";
                        return new ConnectionRowSnapshot(
                            c.id ?? string.Empty,
                            host,
                            c.metadata?.network ?? string.Empty,
                            c.metadata?.type ?? string.Empty,
                            chain,
                            c.metadata?.processPath ?? string.Empty,
                            c.download,
                            c.upload,
                            elapsed);
                    }).ToList();
                }
                else
                {
                    Connections = [];
                }
            }
            catch
            {
                // Preserve last-known Connections across transient poll hiccups.
            }

            ClashProxies? clashProxies = null;
            try
            {
                var proxiesJson = await httpClient.GetStringAsync($"{baseUrl}/proxies");
                clashProxies = JsonUtils.Deserialize<ClashProxies>(proxiesJson);
                anySuccess = true;
            }
            catch
            {
            }

            ClashProviders? clashProviders = null;
            try
            {
                var providersJson = await httpClient.GetStringAsync($"{baseUrl}/providers/proxies");
                clashProviders = JsonUtils.Deserialize<ClashProviders>(providersJson);
                anySuccess = true;
            }
            catch
            {
            }

            if (!anySuccess)
            {
                _clashConsecutiveFailures++;
                if (_clashConsecutiveFailures >= 3)
                {
                    Connections = [];
                    _lastClashItem = null;
                    BuildFallbackProxyGroups();
                }

                return;
            }

            _clashConsecutiveFailures = 0;

            var clashItem = new ClashItem();
            if (clashProxies?.proxies is { Count: > 0 } rawProxies)
            {
                clashItem = clashItem with { Proxies = rawProxies };
            }

            if (clashProviders?.providers is { Count: > 0 } rawProviders)
            {
                foreach (var provider in rawProviders)
                {
                    foreach (var proxy in provider.Value.proxies ?? [])
                    {
                        if (string.IsNullOrEmpty(proxy.name) || !clashItem.Proxies.TryAdd(proxy.name, proxy))
                        {
                            continue;
                        }

                        clashItem.ProviderIndexMap[proxy.name] = provider.Key;
                    }
                }
            }

            if (!clashItem.IsEmpty())
            {
                _lastClashItem = clashItem;
                var proxies = clashItem.Proxies;
                var groups = new List<ProxyGroupSnapshot>();
                foreach (var kv in proxies)
                {
                    if (kv.Value.all is not { Count: > 0 } all)
                    {
                        continue;
                    }

                    var nodes = all.Select(n =>
                    {
                        proxies.TryGetValue(n, out var detail);
                        var delay = detail?.history?.LastOrDefault()?.delay ?? 0;
                        return new ProxyNodeSnapshot(string.IsNullOrWhiteSpace(n) ? detail?.type ?? "Outbound" : n, detail?.type ?? string.Empty, delay, string.Equals(kv.Value.now, n, StringComparison.Ordinal));
                    }).ToList();

                    groups.Add(new ProxyGroupSnapshot(kv.Key, kv.Value.type ?? "Selector", kv.Value.now, nodes, IsClashGroup: true));
                }

                if (groups.Count == 0 && !IsXrayMainCore(_mainCoreType))
                {
                    var activeServer = Servers.FirstOrDefault(s => s.IsActive);
                    var leafNodes = proxies
                        .Where(kv => !string.Equals(kv.Key, "GLOBAL", StringComparison.OrdinalIgnoreCase))
                        .Select(kv => new ProxyNodeSnapshot(
                            string.IsNullOrWhiteSpace(kv.Key) ? kv.Value.type ?? "Outbound" : kv.Key,
                            kv.Value.type ?? "Outbound",
                            kv.Value.history?.LastOrDefault()?.delay ?? kv.Value.delay,
                            string.Equals(kv.Key, Global.ProxyTag, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    if (leafNodes.Count > 0)
                    {
                        groups.Add(new ProxyGroupSnapshot(
                            "Core Outbounds (sing-box)",
                            "sing-box",
                            activeServer?.Remarks ?? Global.ProxyTag,
                            leafNodes,
                            IsClashGroup: true));
                    }
                }

                if (groups.Count > 0)
                {
                    ProxyGroups = groups;
                }
                else
                {
                    BuildFallbackProxyGroups();
                }
            }
            else if (ProxyGroups.Count == 0)
            {
                BuildFallbackProxyGroups();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ServiceLibBackendBridge.RefreshClashAsync", ex);
            _clashConsecutiveFailures++;
            if (_clashConsecutiveFailures >= 3)
            {
                Connections = [];
                BuildFallbackProxyGroups();
            }
        }
        finally
        {
            _clashGate.Release();
            SignalUiUpdate();
        }
    }

    public async Task CloseConnectionAsync(string? id)
    {
        await ClashApiManager.Instance.CloseConnection(id ?? string.Empty);
        await RefreshClashAsync();
    }

    public async Task SelectClashProxyAsync(string groupName, string nodeName)
    {
        await ClashApiManager.Instance.SetActiveProxy(groupName, nodeName);
        await RefreshClashAsync();
    }

    public async Task TestClashGroupDelayAsync(string groupName)
    {
        var group = ProxyGroups.FirstOrDefault(g => g.Name == groupName);
        if (group is null)
        {
            return;
        }

        foreach (var node in group.Nodes)
        {
            _ = await ClashApiManager.Instance.TestDelay(node.Name, _lastClashItem);
        }

        await RefreshClashAsync();
    }

    public async Task UpdateSubscriptionsAsync(string? subId, bool viaProxy)
    {
        string? lastMsg = null;
        var handler = new SubscriptionHandler(_config, viaProxy, async (blShowMsg, msg) =>
        {
            EnqueueLog(msg, InferLogLevel(msg));
            if (blShowMsg && !string.IsNullOrWhiteSpace(msg))
            {
                lastMsg = msg;
                var level = InferLogLevel(msg);
                if (level is LogLevel.Error or LogLevel.Warn)
                {
                    EnqueueToast(msg, level == LogLevel.Error ? Tone.Danger : Tone.Warning);
                }
            }

            await Task.CompletedTask;
        });

        await handler.UpdateProcess(subId ?? string.Empty);
        await RefreshServersAsync();
        EnqueueToast(string.IsNullOrWhiteSpace(lastMsg) ? "Subscriptions updated" : lastMsg, Tone.Success);
    }

    public async Task SaveSubscriptionAsync(SubItem item)
    {
        if (await ConfigDbHandler.AddSubItem(item) == 0)
        {
            await RefreshServersAsync();
            EnqueueToast($"Saved subscription {item.Remarks}", Tone.Success);
        }
    }

    public async Task DeleteSubscriptionAsync(string id)
    {
        await ConfigDbHandler.DeleteSubItem(id);
        await RefreshServersAsync();
    }

    public async Task SaveRoutingAsync(RoutingItem item)
    {
        var activeId = Routings.FirstOrDefault(r => r.IsActive)?.Id;
        var isActive = item.IsActive || (!string.IsNullOrEmpty(activeId) && string.Equals(item.Id, activeId, StringComparison.Ordinal));
        if (await ConfigDbHandler.SaveRoutingItem(item) == 0)
        {
            await RefreshServersAsync();
            if (isActive)
            {
                ScheduleDebouncedReload();
                EnqueueToast($"Saved & applying routing: {item.Remarks}", Tone.Success);
            }
            else
            {
                EnqueueToast($"Saved routing: {item.Remarks}", Tone.Success);
            }
        }
    }

    public async Task DeleteRoutingAsync(string id)
    {
        var item = await ConfigDbQuery.GetRoutingItem(id);
        if (item is not null)
        {
            var wasActive = item.IsActive;
            await ConfigDbHandler.RemoveRoutingItem(item);
            await RefreshServersAsync();
            if (wasActive)
            {
                var fallback = Routings.FirstOrDefault();
                if (fallback is not null)
                {
                    await SelectRoutingAsync(fallback.Id);
                }
            }
        }
    }

    public async Task ApplyRegionalPresetAsync(EPresetType preset)
    {
        if (await ConfigDbHandler.ApplyRegionalPreset(preset))
        {
            await RefreshServersAsync();
            await ReloadCoreAsync();
            EnqueueToast($"Applied preset {preset}", Tone.Success);
        }
    }

    public Task SaveConfigAsync() => ConfigTextHandler.SaveConfig();

    public async Task WaitForUpdateAsync(CancellationToken ct)
    {
        if (_disposed)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            await _uiSignal.WaitAsync(1000, ct).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CancelAndDispose(ref _autoPingCts);
        CancelAndDispose(ref _telemetryCts);
        CancelAndDispose(ref _debouncedReloadCts);

        foreach (var sub in _subscriptions)
        {
            sub.Dispose();
        }

        _subscriptions.Clear();
        _reloadGate.Dispose();
        _clashGate.Dispose();
        _uiSignal.Dispose();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? field)
    {
        var cts = Interlocked.Exchange(ref field, null);
        try
        {
            cts?.Cancel();
            cts?.Dispose();
        }
        catch
        {
        }
    }

    private void SubscribeAppEvents()
    {
        _subscriptions.Add(AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(new ActionObserver<string>(msg =>
        {
            if (string.IsNullOrWhiteSpace(msg))
            {
                return;
            }

            var trimmed = msg.Trim();
            var now = DateTimeOffset.UtcNow;
            if (string.Equals(_lastSnackMsg, trimmed, StringComparison.OrdinalIgnoreCase) &&
                (now - _lastSnackUtc) < TimeSpan.FromSeconds(2))
            {
                return;
            }

            _lastSnackMsg = trimmed;
            _lastSnackUtc = now;
            var level = InferLogLevel(trimmed);
            EnqueueLog(trimmed, level);
            var tone = level switch
            {
                LogLevel.Error => Tone.Danger,
                LogLevel.Warn => Tone.Warning,
                _ => Tone.Info,
            };
            EnqueueToast(trimmed, tone);
        })));

        _subscriptions.Add(AppEvents.SendMsgViewRequested.AsObservable().Subscribe(new ActionObserver<string>(msg =>
        {
            EnqueueLog(msg, InferLogLevel(msg));
        })));
    }

    private sealed class ActionObserver<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void OnNext(T value) => onNext(value);
    }

    private Task OnCoreMessageAsync(bool notify, string msg)
    {
        var level = InferLogLevel(msg);
        EnqueueLog(msg, level);
        // Suppress routine core-start summary toasts while ReloadCoreAsync is running
        // (ReloadCoreAsync emits a single "Core active: ..." toast on completion).
        if (notify && (!IsReloading || level is LogLevel.Error or LogLevel.Warn))
        {
            var tone = level switch
            {
                LogLevel.Error => Tone.Danger,
                LogLevel.Warn => Tone.Warning,
                _ => Tone.Info,
            };
            EnqueueToast(msg, tone);
        }

        return Task.CompletedTask;
    }

    private Task OnTaskUpdateAsync(bool success, string msg)
    {
        EnqueueLog(msg, success ? LogLevel.Info : LogLevel.Warn);
        return Task.CompletedTask;
    }

    private async Task OnSpeedTestResultAsync(SpeedTestResult result)
    {
        if (result is null || string.IsNullOrEmpty(result.IndexId))
        {
            return;
        }

        if (int.TryParse(result.Delay, out var delay))
        {
            ProfileExManager.Instance.SetTestDelay(result.IndexId, delay);
        }

        if (decimal.TryParse(result.Speed, out var speed))
        {
            ProfileExManager.Instance.SetTestSpeed(result.IndexId, speed);
        }

        await RefreshServersAsync();
    }

    private void StartLiveTelemetryLoop()
    {
        CancelAndDispose(ref _telemetryCts);
        var cts = new CancellationTokenSource();
        _telemetryCts = cts;
        _ = RunLiveTelemetryLoopAsync(cts.Token);
    }

    private void ResetTelemetryBaseline()
    {
        lock (_telemetryLock)
        {
            _hasXrayBaseline = false;
            _prevXrayProxyUpBytes = 0;
            _prevXrayProxyDownBytes = 0;
            _prevXrayDirectUpBytes = 0;
            _prevXrayDirectDownBytes = 0;
            _lastProxyDownBps = 0;
            _lastProxyUpBps = 0;
            _lastDirectDownBps = 0;
            _lastDirectUpBps = 0;
        }
    }

    private async Task RunLiveTelemetryLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        ClientWebSocket? ws = null;
        var wsBuffer = new byte[2048];
        var lastWsPort = -1;

        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    break;
                }

                long proxyDownBps = 0, proxyUpBps = 0, directDownBps = 0, directUpBps = 0;

                if (IsReloading)
                {
                    RecordTelemetryTick(0, 0, 0, 0);
                    continue;
                }

                if (IsXrayMainCore(_mainCoreType))
                {
                    DisposeWebSocket(ref ws);
                    (proxyDownBps, proxyUpBps, directDownBps, directUpBps) = await PollXrayMetricsBpsAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    var port = AppManager.Instance.StatePort2;
                    if (ws is null || ws.State != WebSocketState.Open || lastWsPort != port)
                    {
                        DisposeWebSocket(ref ws);
                        try
                        {
                            ws = new ClientWebSocket();
                            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            connectCts.CancelAfter(800);
                            await ws.ConnectAsync(new Uri($"ws://{Global.Loopback}:{port}/traffic"), connectCts.Token).ConfigureAwait(false);
                            lastWsPort = port;
                        }
                        catch
                        {
                            DisposeWebSocket(ref ws);
                        }
                    }

                    if (ws is { State: WebSocketState.Open })
                    {
                        try
                        {
                            using var recvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            recvCts.CancelAfter(900);
                            var res = await ws.ReceiveAsync(new ArraySegment<byte>(wsBuffer), recvCts.Token).ConfigureAwait(false);
                            if (res.MessageType == WebSocketMessageType.Close)
                            {
                                DisposeWebSocket(ref ws);
                            }
                            else
                            {
                                using var ms = new MemoryStream();
                                ms.Write(wsBuffer, 0, res.Count);
                                while (!res.EndOfMessage)
                                {
                                    res = await ws.ReceiveAsync(new ArraySegment<byte>(wsBuffer), recvCts.Token).ConfigureAwait(false);
                                    ms.Write(wsBuffer, 0, res.Count);
                                }

                                var json = Encoding.UTF8.GetString(ms.ToArray());
                                var traffic = JsonUtils.Deserialize<TrafficItem>(json);
                                if (traffic is not null)
                                {
                                    proxyUpBps = (long)Math.Min(traffic.Up, (ulong)long.MaxValue);
                                    proxyDownBps = (long)Math.Min(traffic.Down, (ulong)long.MaxValue);
                                }
                            }
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            // Keep websocket open; emit 0 B/s for this idle tick.
                        }
                        catch
                        {
                            DisposeWebSocket(ref ws);
                        }
                    }
                }

                RecordTelemetryTick(proxyDownBps, proxyUpBps, directDownBps, directUpBps);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            DisposeWebSocket(ref ws);
        }
    }

    private static void DisposeWebSocket(ref ClientWebSocket? ws)
    {
        if (ws is null)
        {
            return;
        }

        try
        {
            ws.Dispose();
        }
        catch
        {
        }

        ws = null;
    }

    private async Task<(long ProxyDown, long ProxyUp, long DirectDown, long DirectUp)> PollXrayMetricsBpsAsync(CancellationToken ct)
    {
        try
        {
            var url = $"{Global.HttpProtocol}{Global.Loopback}:{AppManager.Instance.StatePort}/debug/vars";
            using var httpClient = HttpClientHelper.Instance.GetHttpClient(false);
            httpClient.Timeout = TimeSpan.FromMilliseconds(900);
            var raw = await httpClient.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("stats", out var statsEl) ||
                !statsEl.TryGetProperty("outbound", out var outboundEl) ||
                outboundEl.ValueKind != JsonValueKind.Object)
            {
                return (0, 0, 0, 0);
            }

            long proxyUp = 0, proxyDown = 0, directUp = 0, directDown = 0;
            foreach (var prop in outboundEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                long up = 0, down = 0;
                if (prop.Value.TryGetProperty("uplink", out var upEl) && upEl.TryGetInt64(out var u))
                {
                    up = u;
                }

                if (prop.Value.TryGetProperty("downlink", out var downEl) && downEl.TryGetInt64(out var d))
                {
                    down = d;
                }

                var key = prop.Name;
                if (key.StartsWith(Global.ProxyTag, StringComparison.Ordinal))
                {
                    proxyUp += up;
                    proxyDown += down;
                }
                else if (string.Equals(key, Global.DirectTag, StringComparison.Ordinal))
                {
                    directUp += up;
                    directDown += down;
                }
            }

            lock (_telemetryLock)
            {
                if (!_hasXrayBaseline || proxyDown < _prevXrayProxyDownBytes || proxyUp < _prevXrayProxyUpBytes ||
                    directDown < _prevXrayDirectDownBytes || directUp < _prevXrayDirectUpBytes)
                {
                    _hasXrayBaseline = true;
                    _prevXrayProxyUpBytes = proxyUp;
                    _prevXrayProxyDownBytes = proxyDown;
                    _prevXrayDirectUpBytes = directUp;
                    _prevXrayDirectDownBytes = directDown;
                    return (0, 0, 0, 0);
                }

                var dProxyDown = Math.Max(0L, proxyDown - _prevXrayProxyDownBytes);
                var dProxyUp = Math.Max(0L, proxyUp - _prevXrayProxyUpBytes);
                var dDirectDown = Math.Max(0L, directDown - _prevXrayDirectDownBytes);
                var dDirectUp = Math.Max(0L, directUp - _prevXrayDirectUpBytes);

                _prevXrayProxyUpBytes = proxyUp;
                _prevXrayProxyDownBytes = proxyDown;
                _prevXrayDirectUpBytes = directUp;
                _prevXrayDirectDownBytes = directDown;

                return (dProxyDown, dProxyUp, dDirectDown, dDirectUp);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (0, 0, 0, 0);
        }
    }

    private void RecordTelemetryTick(long proxyDownBps, long proxyUpBps, long directDownBps, long directUpBps)
    {
        lock (_telemetryLock)
        {
            _lastProxyDownBps = Math.Max(0L, proxyDownBps);
            _lastProxyUpBps = Math.Max(0L, proxyUpBps);
            _lastDirectDownBps = Math.Max(0L, directDownBps);
            _lastDirectUpBps = Math.Max(0L, directUpBps);

            var downKb = _lastProxyDownBps / 1024f;
            var upKb = _lastProxyUpBps / 1024f;
            var totalKb = downKb + upKb;

            if (_sparkCount < SparkCapacity)
            {
                _sparkRing[_sparkCount++] = totalKb;
            }
            else
            {
                Array.Copy(_sparkRing, 1, _sparkRing, 0, SparkCapacity - 1);
                _sparkRing[^1] = totalKb;
            }

            if (_historyCount < HistoryCapacity)
            {
                _downHistoryRing[_historyCount] = downKb;
                _upHistoryRing[_historyCount] = upKb;
                _historyCount++;
            }
            else
            {
                Array.Copy(_downHistoryRing, 1, _downHistoryRing, 0, HistoryCapacity - 1);
                Array.Copy(_upHistoryRing, 1, _upHistoryRing, 0, HistoryCapacity - 1);
                _downHistoryRing[^1] = downKb;
                _upHistoryRing[^1] = upKb;
            }
        }

        Interlocked.Increment(ref _speedSampleSeq);
        UpdateSpeedHeaderSnapshot();
        SignalUiUpdate();
    }

    private static bool IsXrayMainCore(ECoreType coreType)
        => coreType is ECoreType.Xray or ECoreType.v2fly or ECoreType.v2fly_v5;

    private string FormatRunningCoreName()
    {
        if (IsXrayMainCore(_mainCoreType))
        {
            return _hasTunPreService ? "Xray + sing-box (TUN)" : "Xray";
        }

        return _mainCoreType switch
        {
            ECoreType.sing_box => "sing-box",
            ECoreType.mihomo => "Mihomo",
            _ => AppManager.Instance.IsRunningCore(ECoreType.sing_box) ? "sing-box" : "Xray",
        };
    }

    private void UpdateSpeedHeaderSnapshot()
    {
        var active = Servers.FirstOrDefault(s => s.IsActive);
        var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var routingId = Routings.FirstOrDefault(r => r.IsActive)?.Id ?? string.Empty;

        long proxyDown, proxyUp, directDown, directUp;
        float[] spark, downHist, upHist;
        lock (_telemetryLock)
        {
            proxyDown = _lastProxyDownBps;
            proxyUp = _lastProxyUpBps;
            directDown = _lastDirectDownBps;
            directUp = _lastDirectUpBps;

            spark = new float[_sparkCount];
            Array.Copy(_sparkRing, spark, _sparkCount);

            downHist = new float[_historyCount];
            upHist = new float[_historyCount];
            Array.Copy(_downHistoryRing, downHist, _historyCount);
            Array.Copy(_upHistoryRing, upHist, _historyCount);
        }

        Speed = new LiveSpeedSnapshot(
            ProxyDownBps: proxyDown,
            ProxyUpBps: proxyUp,
            DirectDownBps: directDown,
            DirectUpBps: directUp,
            SparkSamples: spark,
            InboundSummary: $"Mixed :{socksPort}",
            ActiveServerSummary: active is null ? "No active server" : $"[{active.ConfigType}] {DisplayServerLabel(active)}",
            ActiveLatencyMs: active?.DelayMs ?? 0,
            TunEnabled: _config.TunModeItem.EnableTun,
            SysProxyType: _config.SystemProxyItem.SysProxyType,
            ActiveRoutingId: routingId,
            SampleSequence: Interlocked.Read(ref _speedSampleSeq),
            RunningCoreName: FormatRunningCoreName(),
            DownHistoryKbps: downHist,
            UpHistoryKbps: upHist);
    }

    private void EnsureFallbackProxyGroups()
    {
        if (ProxyGroups.Count == 0 || ProxyGroups.All(g => !g.IsClashGroup))
        {
            BuildFallbackProxyGroups();
        }
    }

    private void BuildFallbackProxyGroups()
    {
        var active = Servers.FirstOrDefault(s => s.IsActive);
        var coreName = FormatRunningCoreName();
        if (Servers.Count == 0)
        {
            ProxyGroups = [];
            return;
        }

        var nodes = Servers.Select(s => new ProxyNodeSnapshot(
            DisplayServerLabel(s),
            s.ConfigType.ToString(),
            s.DelayMs,
            s.IsActive,
            s.IndexId)).ToList();

        ProxyGroups =
        [
            new ProxyGroupSnapshot(
                $"Active Core Nodes ({coreName})",
                coreName,
                active is null ? null : DisplayServerLabel(active),
                nodes,
                IsClashGroup: false)
        ];
    }

    private static string DisplayServerLabel(ServerRowSnapshot s)
        => string.IsNullOrWhiteSpace(s.Remarks) ? $"{s.Address}:{s.Port}" : s.Remarks;

    private void TriggerAutoPingActiveServer(string indexId)
    {
        var nextCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _autoPingCts, nextCts);
        try
        {
            prevCts?.Cancel();
            prevCts?.Dispose();
        }
        catch
        {
        }

        _ = AutoPingActiveServerAsync(indexId, nextCts.Token);
    }

    private async Task AutoPingActiveServerAsync(string indexId, CancellationToken ct)
    {
        try
        {
            await Task.Delay(600, ct).ConfigureAwait(false);
            var delay = await MeasureLocalProxyDelayAsync(ct).ConfigureAwait(false);
            if (delay <= 0 && !ct.IsCancellationRequested)
            {
                await Task.Delay(800, ct).ConfigureAwait(false);
                delay = await MeasureLocalProxyDelayAsync(ct).ConfigureAwait(false);
            }

            if (ct.IsCancellationRequested || !string.Equals(indexId, _config.IndexId, StringComparison.Ordinal))
            {
                return;
            }

            ProfileExManager.Instance.SetTestDelay(indexId, delay);
            await ProfileExManager.Instance.SaveTo().ConfigureAwait(false);
            await RefreshServersAsync().ConfigureAwait(false);
            EnqueueLog(
                delay > 0 ? $"[AutoPing] Active server real delay: {delay} ms" : "[AutoPing] Active server ping timed out",
                delay > 0 ? LogLevel.Info : LogLevel.Warn);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ServiceLibBackendBridge.AutoPing", ex);
        }
    }

    private static async Task<int> MeasureLocalProxyDelayAsync(CancellationToken ct)
    {
        try
        {
            var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            using var handler = HttpClientHelper.CreateProxySocketsHttpHandler(socksPort, new());
            handler.ConnectTimeout = Global.LocalFetch;
            using var client = new HttpClient(handler, false);
            return await ConnectionHandler.GetRealPingTime(client, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return -1;
        }
    }

    private void SignalUiUpdate()
    {
        _hasPendingUiWork = true;
        if (_disposed)
        {
            return;
        }

        try
        {
            if (_uiSignal.CurrentCount == 0)
            {
                _uiSignal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void EnqueueLog(string? msg, LogLevel level)
    {
        if (string.IsNullOrWhiteSpace(msg))
        {
            return;
        }

        _pendingLogs.Enqueue(new LogEntrySnapshot(msg.TrimEnd(), level, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        SignalUiUpdate();
    }

    private void EnqueueToast(string? msg, Tone tone)
    {
        if (string.IsNullOrWhiteSpace(msg))
        {
            return;
        }

        _pendingToasts.Enqueue(new PendingToast(msg, null, tone));
        SignalUiUpdate();
    }

    private static LogLevel InferLogLevel(string line)
    {
        if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("[Error]", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("failed to", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Error;
        }

        if (line.Contains("WARN", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Warn;
        }

        if (line.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Debug;
        }

        return LogLevel.Info;
    }
}
