using CuiSharp;
using ServiceLib.Enums;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;

namespace Vanadium.App.State;

public sealed record ServerRowSnapshot(
    string IndexId,
    string Remarks,
    string Address,
    int Port,
    EConfigType ConfigType,
    string Network,
    string StreamSecurity,
    string SubId,
    string SubRemarks,
    bool IsActive,
    int DelayMs,
    decimal SpeedMbps,
    string TotalUp,
    string TotalDown,
    string ShareUri);

public sealed record SubGroupSnapshot(
    string Id,
    string Remarks,
    string Url,
    bool Enabled,
    int ServerCount,
    bool HasActiveServer,
    int AutoUpdateInterval,
    string Filter,
    string UserAgent,
    int Sort);

public sealed record RoutingProfileSnapshot(
    string Id,
    string Remarks,
    bool IsActive,
    int RuleCount,
    string DomainStrategy,
    IReadOnlyList<RulesItem> Rules,
    string DomainStrategy4Singbox = "",
    string FinalOutboundTag = "",
    string CustomRulesetPath4Singbox = "",
    string Url = "",
    int Sort = 0,
    bool Locked = false,
    bool Enabled = true,
    string CustomIcon = "");

public sealed record LiveSpeedSnapshot(
    long ProxyDownBps,
    long ProxyUpBps,
    long DirectDownBps,
    long DirectUpBps,
    float[] SparkSamples,
    string InboundSummary,
    string ActiveServerSummary,
    int ActiveLatencyMs,
    bool TunEnabled,
    ESysProxyType SysProxyType,
    string ActiveRoutingId,
    long SampleSequence = 0,
    string RunningCoreName = "Xray",
    float[]? DownHistoryKbps = null,
    float[]? UpHistoryKbps = null);

public sealed record ConnectionRowSnapshot(
    string Id,
    string Host,
    string Network,
    string Type,
    string Chain,
    string ProcessPath,
    ulong DownloadBytes,
    ulong UploadBytes,
    string Elapsed);

public sealed record ProxyNodeSnapshot(
    string Name,
    string Type,
    int DelayMs,
    bool IsActive,
    string? IndexId = null);

public sealed record ProxyGroupSnapshot(
    string Name,
    string Type,
    string? Now,
    IReadOnlyList<ProxyNodeSnapshot> Nodes,
    bool IsClashGroup = true);

public sealed record LogEntrySnapshot(
    string Text,
    LogLevel Level,
    double Timestamp);
