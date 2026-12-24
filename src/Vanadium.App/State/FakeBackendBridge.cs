using System.Collections.Concurrent;
using CuiSharp;
using ServiceLib.Enums;
using ServiceLib.Handler.Fmt;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using Vanadium.App.Shell;

namespace Vanadium.App.State;

/// <summary>
/// Deterministic in-memory backend bridge for headless UI tests and design previews.
/// </summary>
public sealed class FakeBackendBridge : IBackendBridge
{
    private readonly List<ProfileItem> _profiles = [];
    private readonly Dictionary<string, int> _delays = new(StringComparer.Ordinal);
    private readonly Dictionary<string, decimal> _speeds = new(StringComparer.Ordinal);
    private readonly List<SubItem> _subs = [];
    private readonly List<RoutingItem> _routings = [];
    private readonly List<ConnectionRowSnapshot> _connections = [];
    private readonly List<ProxyGroupSnapshot> _proxyGroups = [];
    private readonly ConcurrentQueue<LogEntrySnapshot> _pendingLogs = new();
    private readonly ConcurrentQueue<PendingToast> _pendingToasts = new();

    private string _activeServerId = "srv-2";
    private string _activeRoutingId = "route-default";
    private bool _tunEnabled;
    private ESysProxyType _sysProxyType = ESysProxyType.ForcedChange;
    private long _sampleSeq = 1;
    private float[] _spark = [0.2f, 0.3f, 0.45f, 0.35f, 0.6f, 0.52f, 0.41f, 0.7f, 0.65f, 0.48f, 0.3f, 0.25f];

    public FakeBackendBridge()
    {
        _subs.Add(new SubItem { Id = "sub-it", Remarks = "Italy", Url = "https://example.com/it", Enabled = true, Sort = 1 });
        _subs.Add(new SubItem { Id = "sub-us", Remarks = "US", Url = "https://example.com/us", Enabled = true, Sort = 2 });

        _profiles.AddRange(
        [
            new ProfileItem { IndexId = "srv-1", Remarks = "🇮🇹 Europe Central", Address = "eu1.example.com", Port = 2053, ConfigType = EConfigType.VLESS, Network = "xhttp", StreamSecurity = "tls", Subid = "sub-it" },
            new ProfileItem { IndexId = "srv-2", Remarks = "🇮🇹 Europe West", Address = "eu2.example.com", Port = 443, ConfigType = EConfigType.VLESS, Network = "raw", StreamSecurity = "reality", Subid = "sub-it" },
            new ProfileItem { IndexId = "srv-3", Remarks = "🇺🇸 Ashburn Edge 02", Address = "us2.edge.example.net", Port = 8443, ConfigType = EConfigType.Hysteria2, Network = "udp", StreamSecurity = "tls", Subid = "sub-us" },
            new ProfileItem { IndexId = "srv-4", Remarks = "🇩🇪 Frankfurt Core", Address = "de1.core.example.net", Port = 443, ConfigType = EConfigType.Trojan, Network = "ws", StreamSecurity = "tls", Subid = "sub-us" },
            new ProfileItem { IndexId = "srv-5", Remarks = "🇯🇵 Tokyo Relay", Address = "jp1.relay.example.net", Port = 8080, ConfigType = EConfigType.VMess, Network = "ws", StreamSecurity = "none", Subid = "" },
        ]);

        _delays["srv-1"] = 964;
        _delays["srv-2"] = 115;
        _delays["srv-3"] = 68;
        _delays["srv-4"] = -1;
        _delays["srv-5"] = 0;

        _speeds["srv-2"] = 24.5m;
        _speeds["srv-3"] = 48.2m;

        _routings.Add(new RoutingItem
        {
            Id = "route-default",
            Remarks = "Bypass Mainland",
            IsActive = true,
            DomainStrategy = "IPIfNonMatch",
            RuleNum = 2,
            RuleSet = "[]",
        });
        _routings.Add(new RoutingItem
        {
            Id = "route-global",
            Remarks = "Global Proxy",
            IsActive = false,
            DomainStrategy = "AsIs",
            RuleNum = 1,
            RuleSet = "[]",
        });

        _connections.Add(new ConnectionRowSnapshot("c1", "github.com:443", "tcp", "socks", "proxy -> Europe West", "git", 1_450_000, 128_000, "00:02:14"));
        _connections.Add(new ConnectionRowSnapshot("c2", "api.nuget.org:443", "tcp", "socks", "proxy -> Europe West", "dotnet", 8_240_000, 64_000, "00:00:42"));

        _proxyGroups.Add(new ProxyGroupSnapshot("Proxy", "Selector", "Europe West",
        [
            new ProxyNodeSnapshot("Europe West", "VLESS", 115, true),
            new ProxyNodeSnapshot("Ashburn Edge 02", "Hysteria2", 68, false),
            new ProxyNodeSnapshot("Frankfurt Core", "Trojan", -1, false),
        ]));

        _pendingLogs.Enqueue(new LogEntrySnapshot("2026/12/08 11:30:00 from 127.0.0.1:62189 accepted //ssl.gstatic.com:443 [socks >> proxy]", LogLevel.Info, 0));
        _pendingLogs.Enqueue(new LogEntrySnapshot("2026/12/08 11:31:06 from 127.0.0.1:53598 accepted //main.vscode-cdn.net:443 [socks >> proxy]", LogLevel.Info, 1));
        _pendingLogs.Enqueue(new LogEntrySnapshot("2026/12/08 11:32:04 [Warning] app/router: process lookup fallback used", LogLevel.Warn, 2));

        RebuildSnapshots();
    }

    public IReadOnlyList<ServerRowSnapshot> Servers { get; private set; } = [];
    public IReadOnlyList<SubGroupSnapshot> Subscriptions { get; private set; } = [];
    public IReadOnlyList<RoutingProfileSnapshot> Routings { get; private set; } = [];
    public LiveSpeedSnapshot Speed { get; private set; } = new(0, 0, 0, 0, [], "", "", 0, false, ESysProxyType.ForcedClear, "");
    public IReadOnlyList<ConnectionRowSnapshot> Connections => _connections;
    public IReadOnlyList<ProxyGroupSnapshot> ProxyGroups => _proxyGroups;
    public bool IsReloading { get; private set; }
    public bool HasPendingUiWork => !_pendingLogs.IsEmpty || !_pendingToasts.IsEmpty;
    public Config? Config { get; } = new()
    {
        CoreBasicItem = new CoreBasicItem { Loglevel = "warning", EnableCacheFile4Sbox = true },
        TunModeItem = new TunModeItem { Stack = "gvisor", Mtu = 9000, AutoRoute = true, StrictRoute = true },
        SystemProxyItem = new SystemProxyItem { SysProxyType = ESysProxyType.ForcedChange, NotProxyLocalAddress = true },
        SpeedTestItem = new SpeedTestItem { SpeedTestTimeout = 10, SpeedTestUrl = "https://www.google.com/generate_204" },
        GuiItem = new GUIItem { EnableStatistics = true, DisplayRealTimeSpeed = true, EnableLog = true },
        UiItem = new UIItem { CurrentLanguage = "en" },
        WebDavItem = new WebDavItem(),
        Inbound = [new InItem { Protocol = "socks", LocalPort = 10808, SniffingEnabled = true }],
    };

    public event Action<ProfileItem>? EditServerRequested;
    public event Action<string, string>? ShareQrRequested;
    public event Action<SubItem>? EditSubscriptionRequested;
    public event Action<RoutingItem, RulesItem?>? EditRoutingRuleRequested;
    public event Action<RoutingItem, bool>? EditRoutingProfileRequested;
    public event Action? OpenUpdateSheetRequested;

    public IReadOnlyList<LogEntrySnapshot> DrainPendingLogs()
    {
        var list = new List<LogEntrySnapshot>();
        while (_pendingLogs.TryDequeue(out var entry))
        {
            list.Add(entry);
        }

        return list;
    }

    public IReadOnlyList<PendingToast> DrainPendingToasts()
    {
        var list = new List<PendingToast>();
        while (_pendingToasts.TryDequeue(out var toast))
        {
            list.Add(toast);
        }

        return list;
    }

    public void PushLog(string line, LogLevel level = LogLevel.Info)
    {
        _pendingLogs.Enqueue(new LogEntrySnapshot(line, level, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    }

    public void RequestEditServer(ProfileItem item) => EditServerRequested?.Invoke(item);
    public void RequestShareQr(string remarks, string uri) => ShareQrRequested?.Invoke(remarks, uri);
    public void RequestEditSub(SubItem item) => EditSubscriptionRequested?.Invoke(item);
    public void RequestEditRoutingRule(RoutingItem routing, RulesItem? rule) => EditRoutingRuleRequested?.Invoke(routing, rule);
    public void RequestEditRoutingProfile(RoutingItem routing, bool isNew) => EditRoutingProfileRequested?.Invoke(routing, isNew);
    public void RequestOpenUpdateSheet() => OpenUpdateSheetRequested?.Invoke();

    public Task InitializeAsync()
    {
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task RefreshServersAsync()
    {
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task ActivateServerAsync(string indexId)
    {
        if (_profiles.Any(p => p.IndexId == indexId))
        {
            _activeServerId = indexId;
            if (_delays.GetValueOrDefault(indexId, 0) <= 0)
            {
                _delays[indexId] = 74;
            }

            _sampleSeq++;
            RebuildSnapshots();
            _pendingToasts.Enqueue(new PendingToast("Active server switched", Speed.ActiveServerSummary, Tone.Success));
            _pendingLogs.Enqueue(new LogEntrySnapshot($"Switched active server to {Speed.ActiveServerSummary}", LogLevel.Info, 0));
        }

        return Task.CompletedTask;
    }

    public Task ReloadCoreAsync()
    {
        IsReloading = false;
        _sampleSeq++;
        RebuildSnapshots();
        _pendingToasts.Enqueue(new PendingToast("Core reloaded", Speed.ActiveServerSummary, Tone.Info));
        return Task.CompletedTask;
    }

    public Task<int> ImportFromTextAsync(string text, string? subId = null)
    {
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var added = 0;
        foreach (var line in lines)
        {
            var parsed = FmtHandler.ResolveConfig(line, out _);
            if (parsed is not null)
            {
                parsed.IndexId = $"srv-{Guid.NewGuid():N}"[..12];
                parsed.Subid = subId ?? string.Empty;
                _profiles.Add(parsed);
                added++;
            }
        }

        if (added > 0)
        {
            RebuildSnapshots();
            _pendingToasts.Enqueue(new PendingToast($"Imported {added} server(s)", null, Tone.Success));
        }

        return Task.FromResult(added);
    }

    public Task DuplicateServersAsync(IReadOnlyList<string> ids)
    {
        var toAdd = _profiles.Where(p => ids.Contains(p.IndexId)).Select(p => new ProfileItem
        {
            IndexId = $"srv-{Guid.NewGuid():N}"[..12],
            Remarks = $"{p.Remarks} (Copy)",
            Address = p.Address,
            Port = p.Port,
            Password = p.Password,
            ConfigType = p.ConfigType,
            Network = p.Network,
            StreamSecurity = p.StreamSecurity,
            Subid = p.Subid,
        }).ToList();

        _profiles.AddRange(toAdd);
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task DeleteServersAsync(IReadOnlyList<string> ids)
    {
        var deletedActive = ids.Contains(_activeServerId);
        _profiles.RemoveAll(p => ids.Contains(p.IndexId));
        if (deletedActive)
        {
            _activeServerId = _profiles.FirstOrDefault()?.IndexId ?? string.Empty;
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task RunPingAsync(IReadOnlyList<string> ids, bool realDelay)
    {
        foreach (var id in ids)
        {
            _delays[id] = realDelay ? 89 : 54;
        }

        RebuildSnapshots();
        _pendingToasts.Enqueue(new PendingToast($"Pinged {ids.Count} server(s)", null, Tone.Info));
        return Task.CompletedTask;
    }

    public Task RunSpeedtestAsync(IReadOnlyList<string> ids)
    {
        foreach (var id in ids)
        {
            _speeds[id] = 35.4m;
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task<ProfileItem?> GetProfileItemAsync(string indexId)
        => Task.FromResult(_profiles.FirstOrDefault(p => p.IndexId == indexId));

    public Task SaveServerAsync(ProfileItem item)
    {
        if (string.IsNullOrEmpty(item.IndexId))
        {
            item.IndexId = $"srv-{Guid.NewGuid():N}"[..12];
            _profiles.Add(item);
        }
        else
        {
            var idx = _profiles.FindIndex(p => p.IndexId == item.IndexId);
            if (idx >= 0)
            {
                _profiles[idx] = item;
            }
            else
            {
                _profiles.Add(item);
            }
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task<string?> GetShareUriAsync(string indexId)
    {
        var item = _profiles.FirstOrDefault(p => p.IndexId == indexId);
        return Task.FromResult(item is null ? null : FmtHandler.GetShareUri(item));
    }

    public Task SetTunEnabledAsync(bool enabled)
    {
        _tunEnabled = enabled;
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task SetSysProxyTypeAsync(ESysProxyType type)
    {
        _sysProxyType = type;
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task SelectRoutingAsync(string routingId)
    {
        _activeRoutingId = routingId;
        foreach (var r in _routings)
        {
            r.IsActive = r.Id == routingId;
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task RefreshClashAsync() => Task.CompletedTask;

    public Task CloseConnectionAsync(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            _connections.Clear();
        }
        else
        {
            _connections.RemoveAll(c => c.Id == id);
        }

        return Task.CompletedTask;
    }

    public Task SelectClashProxyAsync(string groupName, string nodeName)
    {
        var idx = _proxyGroups.FindIndex(g => g.Name == groupName);
        if (idx >= 0)
        {
            var old = _proxyGroups[idx];
            var nodes = old.Nodes.Select(n => n with { IsActive = n.Name == nodeName }).ToList();
            _proxyGroups[idx] = old with { Now = nodeName, Nodes = nodes };
        }

        return Task.CompletedTask;
    }

    public Task TestClashGroupDelayAsync(string groupName) => Task.CompletedTask;

    public Task UpdateSubscriptionsAsync(string? subId, bool viaProxy)
    {
        _pendingToasts.Enqueue(new PendingToast("Subscriptions updated", null, Tone.Success));
        return Task.CompletedTask;
    }

    public Task SaveSubscriptionAsync(SubItem item)
    {
        if (string.IsNullOrEmpty(item.Id))
        {
            item.Id = $"sub-{Guid.NewGuid():N}"[..10];
            _subs.Add(item);
        }
        else
        {
            var idx = _subs.FindIndex(s => s.Id == item.Id);
            if (idx >= 0)
            {
                _subs[idx] = item;
            }
            else
            {
                _subs.Add(item);
            }
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task DeleteSubscriptionAsync(string id)
    {
        _subs.RemoveAll(s => s.Id == id);
        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public int ReloadCount { get; private set; }

    public Task SaveRoutingAsync(RoutingItem item)
    {
        if (string.IsNullOrEmpty(item.Id))
        {
            item.Id = $"route-{Guid.NewGuid():N}"[..10];
            _routings.Add(item);
        }
        else
        {
            var idx = _routings.FindIndex(r => r.Id == item.Id);
            if (idx >= 0)
            {
                _routings[idx] = item;
            }
            else
            {
                _routings.Add(item);
            }
        }

        if (item.IsActive || string.Equals(item.Id, _activeRoutingId, StringComparison.Ordinal))
        {
            ReloadCount++;
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task DeleteRoutingAsync(string id)
    {
        var wasActive = string.Equals(id, _activeRoutingId, StringComparison.Ordinal);
        _routings.RemoveAll(r => r.Id == id);
        if (wasActive)
        {
            _activeRoutingId = _routings.FirstOrDefault()?.Id ?? string.Empty;
        }

        RebuildSnapshots();
        return Task.CompletedTask;
    }

    public Task ApplyRegionalPresetAsync(EPresetType preset)
    {
        _pendingToasts.Enqueue(new PendingToast($"Applied {preset} routing preset", null, Tone.Success));
        return Task.CompletedTask;
    }

    public Task SaveConfigAsync() => Task.CompletedTask;

    public Task WaitForUpdateAsync(CancellationToken ct) => Task.Delay(1000, ct);

    public void Dispose() { }

    private void RebuildSnapshots()
    {
        var subNames = _subs.ToDictionary(s => s.Id, s => s.Remarks ?? "Group");
        Servers = _profiles.Select(p =>
        {
            var delay = _delays.GetValueOrDefault(p.IndexId, 0);
            var speed = _speeds.GetValueOrDefault(p.IndexId, 0m);
            var subName = !string.IsNullOrEmpty(p.Subid) && subNames.TryGetValue(p.Subid, out var sn) ? sn : "Local";
            return new ServerRowSnapshot(
                p.IndexId,
                p.Remarks ?? string.Empty,
                p.Address ?? string.Empty,
                p.Port,
                p.ConfigType,
                p.Network ?? "raw",
                p.StreamSecurity ?? "none",
                p.Subid ?? string.Empty,
                subName,
                p.IndexId == _activeServerId,
                delay,
                speed,
                "12.4 MB",
                "148.2 MB",
                FmtHandler.GetShareUri(p) ?? string.Empty);
        }).ToList();

        Subscriptions = _subs.Select(s => new SubGroupSnapshot(
            s.Id,
            s.Remarks ?? string.Empty,
            s.Url ?? string.Empty,
            s.Enabled,
            _profiles.Count(p => p.Subid == s.Id),
            _profiles.Any(p => p.Subid == s.Id && p.IndexId == _activeServerId),
            s.AutoUpdateInterval,
            s.Filter ?? string.Empty,
            s.UserAgent ?? string.Empty,
            s.Sort)).ToList();

        Routings = _routings.Select(r => new RoutingProfileSnapshot(
            r.Id,
            r.Remarks ?? "Routing",
            r.Id == _activeRoutingId,
            r.RuleNum,
            r.DomainStrategy ?? "IPIfNonMatch",
            ServiceLib.Common.JsonUtils.Deserialize<List<RulesItem>>(r.RuleSet) ?? [],
            DomainStrategy4Singbox: r.DomainStrategy4Singbox ?? string.Empty,
            FinalOutboundTag: r.FinalOutboundTag ?? string.Empty,
            CustomRulesetPath4Singbox: r.CustomRulesetPath4Singbox ?? string.Empty,
            Url: r.Url ?? string.Empty,
            Sort: r.Sort,
            Locked: r.Locked,
            Enabled: r.Enabled,
            CustomIcon: r.CustomIcon ?? string.Empty)).ToList();

        var active = Servers.FirstOrDefault(s => s.IsActive);
        Speed = new LiveSpeedSnapshot(
            ProxyDownBps: 4_250_000,
            ProxyUpBps: 318_000,
            DirectDownBps: 120_000,
            DirectUpBps: 18_000,
            SparkSamples: _spark,
            InboundSummary: "Mixed :10808",
            ActiveServerSummary: active is null ? "No active server" : $"[{active.ConfigType}] {active.Remarks}",
            ActiveLatencyMs: active?.DelayMs ?? 0,
            TunEnabled: _tunEnabled,
            SysProxyType: _sysProxyType,
            ActiveRoutingId: _activeRoutingId,
            SampleSequence: _sampleSeq,
            RunningCoreName: _tunEnabled ? "sing-box" : "Xray");
    }
}
