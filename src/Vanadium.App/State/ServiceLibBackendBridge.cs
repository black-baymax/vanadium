using System.Collections.Concurrent;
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
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using ServiceLib.Services;
using Vanadium.App.Shell;

namespace Vanadium.App.State;

public sealed class ServiceLibBackendBridge : IBackendBridge
{
    private readonly Config _config;
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly SemaphoreSlim _uiSignal = new(0, 1);
    private readonly ConcurrentQueue<LogEntrySnapshot> _pendingLogs = new();
    private readonly ConcurrentQueue<PendingToast> _pendingToasts = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly float[] _sparkRing = new float[24];
    private int _sparkCount;
    private SpeedtestService? _speedtest;
    private ClashItem? _lastClashItem;
    private ServerSpeedItem? _lastSpeedStats;
    private long _speedSampleSeq;
    private CancellationTokenSource? _autoPingCts;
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

        await StatisticsManager.Instance.Init(_config, OnStatisticsUpdatedAsync);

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
            JsonUtils.Deserialize<List<RulesItem>>(r.RuleSet) ?? [])).ToList();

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
            return;
        }

        try
        {
            IsReloading = true;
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

            await CoreManager.Instance.LoadCore(buildResult.MainResult.Context, buildResult.PreSocksResult?.Context);
            await SysProxyHandler.UpdateSysProxy(_config, false);
            await RefreshServersAsync();
            TriggerAutoPingActiveServer(profileItem.IndexId);
            _ = RefreshClashAsync();
            EnqueueToast($"Core active: {profileItem.Remarks}", Tone.Success);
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

        await ConfigDbHandler.RemoveServers(items);
        await RefreshServersAsync();
        EnqueueToast($"Removed {items.Count} server(s)", Tone.Info);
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
        if (!AppManager.Instance.IsRunningCore(ECoreType.sing_box))
        {
            Connections = [];
            _lastClashItem = null;
            BuildFallbackProxyGroups();
            SignalUiUpdate();
            return;
        }

        try
        {
            var baseUrl = $"{Global.HttpProtocol}{Global.Loopback}:{AppManager.Instance.StatePort2}";
            using var httpClient = HttpClientHelper.Instance.GetHttpClient(false);
            httpClient.Timeout = TimeSpan.FromSeconds(2);

            try
            {
                var connsJson = await httpClient.GetStringAsync($"{baseUrl}/connections");
                var conns = JsonUtils.Deserialize<ClashConnections>(connsJson);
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
                Connections = [];
            }

            ClashProxies? clashProxies = null;
            try
            {
                var proxiesJson = await httpClient.GetStringAsync($"{baseUrl}/proxies");
                clashProxies = JsonUtils.Deserialize<ClashProxies>(proxiesJson);
            }
            catch
            {
            }

            ClashProviders? clashProviders = null;
            try
            {
                var providersJson = await httpClient.GetStringAsync($"{baseUrl}/providers/proxies");
                clashProviders = JsonUtils.Deserialize<ClashProviders>(providersJson);
            }
            catch
            {
            }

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
                        return new ProxyNodeSnapshot(n, detail?.type ?? string.Empty, delay, string.Equals(kv.Value.now, n, StringComparison.Ordinal));
                    }).ToList();

                    groups.Add(new ProxyGroupSnapshot(kv.Key, kv.Value.type ?? "Selector", kv.Value.now, nodes, IsClashGroup: true));
                }

                if (groups.Count == 0)
                {
                    var activeServer = Servers.FirstOrDefault(s => s.IsActive);
                    var leafNodes = proxies
                        .Where(kv => !string.Equals(kv.Key, "GLOBAL", StringComparison.OrdinalIgnoreCase))
                        .Select(kv => new ProxyNodeSnapshot(
                            kv.Key,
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
            else
            {
                BuildFallbackProxyGroups();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ServiceLibBackendBridge.RefreshClashAsync", ex);
            BuildFallbackProxyGroups();
        }
        finally
        {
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
        var handler = new SubscriptionHandler(_config, viaProxy, async (blShowMsg, msg) =>
        {
            EnqueueLog(msg, LogLevel.Info);
            if (blShowMsg)
            {
                EnqueueToast(msg, Tone.Info);
            }

            await Task.CompletedTask;
        });

        await handler.UpdateProcess(subId ?? string.Empty);
        await RefreshServersAsync();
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
        if (await ConfigDbHandler.SaveRoutingItem(item) == 0)
        {
            await RefreshServersAsync();
            EnqueueToast($"Saved routing {item.Remarks}", Tone.Success);
        }
    }

    public async Task DeleteRoutingAsync(string id)
    {
        var item = await ConfigDbQuery.GetRoutingItem(id);
        if (item is not null)
        {
            await ConfigDbHandler.RemoveRoutingItem(item);
            await RefreshServersAsync();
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
        var cts = Interlocked.Exchange(ref _autoPingCts, null);
        try
        {
            cts?.Cancel();
            cts?.Dispose();
        }
        catch
        {
        }

        foreach (var sub in _subscriptions)
        {
            sub.Dispose();
        }

        _subscriptions.Clear();
        _reloadGate.Dispose();
        _uiSignal.Dispose();
    }

    private void SubscribeAppEvents()
    {
        _subscriptions.Add(AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(new ActionObserver<string>(msg =>
        {
            EnqueueToast(msg, Tone.Info);
        })));

        _subscriptions.Add(AppEvents.SendMsgViewRequested.AsObservable().Subscribe(new ActionObserver<string>(msg =>
        {
            EnqueueLog(msg, InferLogLevel(msg));
        })));

        _subscriptions.Add(AppEvents.DispatcherStatisticsRequested.AsObservable().Subscribe(new ActionObserver<ServerSpeedItem>(stat =>
        {
            _ = OnStatisticsUpdatedAsync(stat);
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
        EnqueueLog(msg, InferLogLevel(msg));
        if (notify)
        {
            EnqueueToast(msg, Tone.Info);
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

    private Task OnStatisticsUpdatedAsync(ServerSpeedItem item)
    {
        _lastSpeedStats = item;
        var totalProxyKb = Math.Max(0f, item.ProxyDown + item.ProxyUp);
        if (_sparkCount < _sparkRing.Length)
        {
            _sparkRing[_sparkCount++] = totalProxyKb;
        }
        else
        {
            Array.Copy(_sparkRing, 1, _sparkRing, 0, _sparkRing.Length - 1);
            _sparkRing[^1] = totalProxyKb;
        }

        Interlocked.Increment(ref _speedSampleSeq);
        UpdateSpeedHeaderSnapshot(item);
        SignalUiUpdate();
        return Task.CompletedTask;
    }

    private void UpdateSpeedHeaderSnapshot(ServerSpeedItem? stats = null)
    {
        var effective = stats ?? _lastSpeedStats;
        var active = Servers.FirstOrDefault(s => s.IsActive);
        var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var routingId = Routings.FirstOrDefault(r => r.IsActive)?.Id ?? string.Empty;
        var samples = new float[_sparkCount];
        Array.Copy(_sparkRing, samples, _sparkCount);
        var runningCoreName = AppManager.Instance.IsRunningCore(ECoreType.sing_box) ? "sing-box" : "Xray";

        Speed = new LiveSpeedSnapshot(
            ProxyDownBps: Math.Max(0L, effective?.ProxyDown ?? 0) * 1024L,
            ProxyUpBps: Math.Max(0L, effective?.ProxyUp ?? 0) * 1024L,
            DirectDownBps: Math.Max(0L, effective?.DirectDown ?? 0) * 1024L,
            DirectUpBps: Math.Max(0L, effective?.DirectUp ?? 0) * 1024L,
            SparkSamples: samples,
            InboundSummary: $"Mixed :{socksPort}",
            ActiveServerSummary: active is null ? "No active server" : $"[{active.ConfigType}] {active.Remarks}",
            ActiveLatencyMs: active?.DelayMs ?? 0,
            TunEnabled: _config.TunModeItem.EnableTun,
            SysProxyType: _config.SystemProxyItem.SysProxyType,
            ActiveRoutingId: routingId,
            SampleSequence: Interlocked.Read(ref _speedSampleSeq),
            RunningCoreName: runningCoreName);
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
        var coreName = AppManager.Instance.IsRunningCore(ECoreType.sing_box) ? "sing-box" : "Xray";
        if (Servers.Count == 0)
        {
            ProxyGroups = [];
            return;
        }

        var nodes = Servers.Select(s => new ProxyNodeSnapshot(
            s.Remarks,
            s.ConfigType.ToString(),
            s.DelayMs,
            s.IsActive,
            s.IndexId)).ToList();

        ProxyGroups =
        [
            new ProxyGroupSnapshot(
                $"Active Core Nodes ({coreName})",
                $"{coreName} Core",
                active?.Remarks,
                nodes,
                IsClashGroup: false)
        ];
    }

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
