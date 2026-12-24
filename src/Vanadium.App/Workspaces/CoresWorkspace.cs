using System.Text.RegularExpressions;
using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Services;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed partial class CoresWorkspace
{
    private static readonly ECoreType[] PrimaryCores =
    [
        ECoreType.Xray,
        ECoreType.sing_box,
        ECoreType.mihomo,
    ];

    private static readonly ECoreType[] AuxiliaryCores =
    [
        ECoreType.hysteria2,
        ECoreType.tuic,
        ECoreType.naiveproxy,
    ];

    private static readonly ECoreType[] ManagedCores = [.. PrimaryCores, .. AuxiliaryCores];

    public sealed record CoreStatusEntry(
        ECoreType CoreType,
        string DisplayName,
        bool Installed,
        string ExecPath,
        bool SupportsUpdate,
        string? InstalledVersion = null,
        string? AvailableVersion = null,
        bool HasUpdate = false,
        bool CheckingUpdate = false,
        string? UpdateError = null);

    private sealed record CoreInventorySnapshot(
        IReadOnlyList<CoreStatusEntry> Cores,
        bool HasGeo,
        string GeoIpPath,
        string GeoSitePath,
        long GeoIpSize,
        long GeoSiteSize,
        DateTimeOffset? GeoLastModifiedUtc);

    private volatile CoreInventorySnapshot _inventory = CreateDefaultInventory();
    private int _inventoryRequested;
    private int _updateCheckRequested;
    private string _statusLog = string.Empty;
    private Tone _statusTone = Tone.Info;
    private bool _busy;
    private bool _checkingUpdates;
    private ECoreType? _downloadingCore;
    private bool _preReleaseCores;

    public static string GetDisplayName(ECoreType coreType) => coreType switch
    {
        ECoreType.Xray => "Xray-core",
        ECoreType.sing_box => "sing-box",
        ECoreType.mihomo => "Mihomo",
        ECoreType.hysteria2 => "Hysteria2",
        ECoreType.tuic => "TUIC",
        ECoreType.naiveproxy => "NaiveProxy",
        _ => coreType.ToString(),
    };

    [GeneratedRegex(@"v?(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex SemVerRegex();

    public static string? ParseSemVer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var match = SemVerRegex().Match(raw);
        return match.Success ? $"v{match.Groups["version"].Value}" : null;
    }

    public static bool IsNewerVersion(string? installedVersion, string? availableVersion)
    {
        var avail = ParseSemVer(availableVersion);
        if (avail is null)
        {
            return false;
        }

        var inst = ParseSemVer(installedVersion);
        if (inst is null)
        {
            return true;
        }

        return CompareVersionStrings(avail.TrimStart('v'), inst.TrimStart('v')) > 0;
    }

    private static int CompareVersionStrings(string a, string b)
    {
        var aParts = a.Split('-', 2);
        var bParts = b.Split('-', 2);
        var aNums = aParts[0].Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var bNums = bParts[0].Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var len = Math.Max(aNums.Length, bNums.Length);
        for (var i = 0; i < len; i++)
        {
            var av = i < aNums.Length ? aNums[i] : 0;
            var bv = i < bNums.Length ? bNums[i] : 0;
            if (av != bv)
            {
                return av.CompareTo(bv);
            }
        }

        var aPre = aParts.Length > 1 ? aParts[1] : null;
        var bPre = bParts.Length > 1 ? bParts[1] : null;
        if (aPre is null && bPre is null) return 0;
        if (aPre is null) return 1;
        if (bPre is null) return -1;
        return string.Compare(aPre, bPre, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task ExtractCoreArchiveAsync(string archivePath, string targetDir, string coreTypeStr)
    {
        Directory.CreateDirectory(targetDir);

        if (archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            FileUtils.DecompressTarFile(archivePath, targetDir);
            var dir = new DirectoryInfo(targetDir);
            if (dir.Exists)
            {
                foreach (var subDir in dir.GetDirectories())
                {
                    FileUtils.CopyDirectory(subDir.FullName, targetDir, false, true);
                    subDir.Delete(true);
                }
            }
        }
        else if (archivePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            FileUtils.DecompressFile(archivePath, targetDir, coreTypeStr);
        }
        else
        {
            FileUtils.ZipExtractToFile(archivePath, targetDir, "geo");
        }

        if (Utils.IsNonWindows())
        {
            var info = Enum.TryParse<ECoreType>(coreTypeStr, out var parsed)
                ? CoreInfoManager.Instance.GetCoreInfo(parsed)
                : null;
            if (info?.CoreExes is { Count: > 0 } exes)
            {
                foreach (var exe in exes)
                {
                    var candidate = Path.Combine(targetDir, Utils.GetExeName(exe));
                    if (File.Exists(candidate))
                    {
                        await Utils.SetLinuxChmod(candidate);
                    }
                }
            }
            else
            {
                var fallback = Path.Combine(targetDir, coreTypeStr.ToLowerInvariant());
                if (File.Exists(fallback))
                {
                    await Utils.SetLinuxChmod(fallback);
                }
            }
        }

        if (File.Exists(archivePath))
        {
            try
            {
                File.Delete(archivePath);
            }
            catch
            {
            }
        }
    }

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (Interlocked.CompareExchange(ref _inventoryRequested, 1, 0) == 0)
        {
            TriggerInventoryRefresh();
        }

        if (bridge.Config is not null && ui.Window is not null && Interlocked.CompareExchange(ref _updateCheckRequested, 1, 0) == 0)
        {
            _ = CheckAvailableUpdatesAsync(bridge);
        }

        var inventory = _inventory;
        var activeCoreName = bridge.Speed.RunningCoreName;

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10, Wrap = true }))
            {
                ui.Heading("Cores & Geo Databases", 3);
                ui.Spacer();

                var prevPre = _preReleaseCores;
                if (ui.Switch("Pre-release", ref _preReleaseCores) && _preReleaseCores != prevPre)
                {
                    _ = CheckAvailableUpdatesAsync(bridge);
                }

                if (ui.Button(_checkingUpdates ? "Checking..." : "Check Updates", new ButtonOpts
                {
                    Icon = Icons.Sparkles,
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Outline,
                    Disabled = _busy || _checkingUpdates,
                }))
                {
                    _ = CheckAvailableUpdatesAsync(bridge);
                }

                if (ui.Button("Refresh", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    TriggerInventoryRefresh();
                }

                if (ui.Button("Update GeoIP & GeoSite", new ButtonOpts { Icon = Icons.Globe, Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    _ = UpdateGeoFilesAsync(bridge, shell);
                }
            }

            if (!string.IsNullOrEmpty(_statusLog))
            {
                using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                {
                    using (ui.Box(new Box { Width = Size.Fill }))
                    {
                        ui.Alert(_statusLog, new AlertOpts { Tone = _statusTone });
                    }

                    if (!_busy && ui.IconButton(Icons.X, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Dismiss message" }))
                    {
                        _statusLog = string.Empty;
                    }
                }
            }

            using (ui.Scroll(new ScrollOpts { Id = "cores-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
            {
                var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;

                ui.Text("PRIMARY CORES", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                foreach (var entry in inventory.Cores.Where(c => PrimaryCores.Contains(c.CoreType)))
                {
                    DrawCoreCard(ui, shell, bridge, entry, activeCoreName, glass);
                }

                ui.Gap(6);
                ui.Text("AUXILIARY CORES", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                foreach (var entry in inventory.Cores.Where(c => AuxiliaryCores.Contains(c.CoreType)))
                {
                    DrawCoreCard(ui, shell, bridge, entry, activeCoreName, glass);
                }

                ui.Gap(6);
                ui.Text("GEO DATABASES", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                DrawGeoCard(ui, shell, bridge, inventory, glass);
            }
        }
    }

    private void DrawCoreCard(Ui ui, AppShell shell, IBackendBridge bridge, CoreStatusEntry entry, string activeCoreName, bool glass)
    {
        var coreType = entry.CoreType;
        var installed = entry.Installed;
        var isRunning = installed && (
            (coreType == ECoreType.Xray && activeCoreName.Contains("Xray", StringComparison.OrdinalIgnoreCase)) ||
            (coreType == ECoreType.sing_box && activeCoreName.Contains("sing-box", StringComparison.OrdinalIgnoreCase)) ||
            (coreType == ECoreType.mihomo && activeCoreName.Contains("Mihomo", StringComparison.OrdinalIgnoreCase)));
        var isDownloadingThis = _downloadingCore == coreType;

        using (ui.Id(coreType.ToString()))
        {
            ui.DrawGlassCard($"core-{coreType}", shell.Washes, glass, cardUi =>
            {
                using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
                {
                    StatusBadges.StatusDot(cardUi, isRunning ? Color.Success : installed ? Color.Accent : Color.TextMuted, 8f);

                    using (cardUi.Column(new Box { Width = Size.Fill, Gap = 3 }))
                    {
                        using (cardUi.Row(new Box { Gap = 6, Align = Align.Center, Wrap = true }))
                        {
                            cardUi.Text(entry.DisplayName, new TextOpts { Font = Font.Medium, Size = 14f });
                            cardUi.Badge(installed ? "Installed" : "Missing", new BadgeOpts
                            {
                                Tone = installed ? Tone.Success : Tone.Warning,
                                Size = ControlSize.Sm,
                            });

                            if (isRunning)
                            {
                                cardUi.Badge("Active", new BadgeOpts { Tone = Tone.Accent, Size = ControlSize.Sm, Dot = true });
                            }

                            if (entry.CheckingUpdate)
                            {
                                cardUi.Badge("Checking...", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });
                            }
                            else if (entry.HasUpdate && !string.IsNullOrEmpty(entry.AvailableVersion))
                            {
                                cardUi.Badge(installed ? "Update Available" : "Available", new BadgeOpts { Tone = Tone.Info, Size = ControlSize.Sm });
                            }
                            else if (installed && !string.IsNullOrEmpty(entry.AvailableVersion))
                            {
                                cardUi.Badge("Up to date", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });
                            }
                        }

                        var versionLine = BuildVersionSummary(entry);
                        cardUi.Text(versionLine, new TextOpts
                        {
                            Size = 12f,
                            Font = Font.Mono,
                            Color = entry.HasUpdate ? Color.Accent : Color.TextSecondary,
                            NoWrap = true,
                        });

                        var pathDisplay = installed
                            ? entry.ExecPath
                            : $"Expected in bin/{coreType.ToString().ToLowerInvariant()}";
                        cardUi.Text(pathDisplay, new TextOpts { Size = 11f, Font = Font.Mono, Color = Color.TextMuted, NoWrap = true });
                    }

                    if (entry.SupportsUpdate)
                    {
                        var buttonLabel = isDownloadingThis
                            ? "Installing..."
                            : entry.HasUpdate && !string.IsNullOrEmpty(entry.AvailableVersion)
                                ? (installed ? $"Update to {entry.AvailableVersion}" : $"Download {entry.AvailableVersion}")
                                : (installed ? "Reinstall / Check" : "Download Core");
                        var variant = !installed || entry.HasUpdate ? ButtonVariant.Primary : ButtonVariant.Outline;

                        if (cardUi.Button(buttonLabel, new ButtonOpts
                        {
                            Icon = Icons.Download,
                            Size = ControlSize.Sm,
                            Variant = variant,
                            Disabled = _busy,
                        }))
                        {
                            _ = DownloadCoreAsync(coreType, bridge, shell);
                        }
                    }
                }
            }, active: isRunning);
        }
    }

    private void DrawGeoCard(Ui ui, AppShell shell, IBackendBridge bridge, CoreInventorySnapshot inventory, bool glass)
    {
        ui.DrawGlassCard("core-geo-files", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                StatusBadges.StatusDot(cardUi, inventory.HasGeo ? Color.Success : Color.Warning, 8f);
                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 3 }))
                {
                    using (cardUi.Row(new Box { Gap = 6, Align = Align.Center }))
                    {
                        cardUi.Text("GeoIP & GeoSite Rule Databases", new TextOpts { Font = Font.Medium, Size = 14f });
                        cardUi.Badge(inventory.HasGeo ? "Ready" : "Missing", new BadgeOpts
                        {
                            Tone = inventory.HasGeo ? Tone.Success : Tone.Warning,
                            Size = ControlSize.Sm,
                        });
                    }

                    var metaLine = inventory.HasGeo
                        ? $"geoip.dat ({TrafficFormat.FormatBytes(inventory.GeoIpSize)})  ·  geosite.dat ({TrafficFormat.FormatBytes(inventory.GeoSiteSize)})" +
                          (inventory.GeoLastModifiedUtc.HasValue ? $"  ·  Updated {inventory.GeoLastModifiedUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}" : string.Empty)
                        : "Missing geoip.dat / geosite.dat (Lite mode)";
                    cardUi.Text(metaLine, new TextOpts { Size = 12f, Font = Font.Mono, Color = Color.TextSecondary, NoWrap = true });

                    cardUi.Text($"{inventory.GeoIpPath}  •  {inventory.GeoSitePath}", new TextOpts { Size = 11f, Font = Font.Mono, Color = Color.TextMuted, NoWrap = true });
                }

                if (cardUi.Button("Update", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    _ = UpdateGeoFilesAsync(bridge, shell);
                }
            }
        });
    }

    private static string BuildVersionSummary(CoreStatusEntry entry)
    {
        var installedText = entry.Installed
            ? $"Installed: {entry.InstalledVersion ?? "unknown"}"
            : "Installed: —";

        string latestText;
        if (entry.CheckingUpdate)
        {
            latestText = "Latest: checking...";
        }
        else if (!string.IsNullOrEmpty(entry.AvailableVersion))
        {
            latestText = $"Latest: {entry.AvailableVersion}";
        }
        else if (!entry.SupportsUpdate)
        {
            latestText = "Manual install only";
        }
        else if (!string.IsNullOrEmpty(entry.UpdateError))
        {
            latestText = $"Latest: check failed";
        }
        else
        {
            latestText = "Latest: not checked";
        }

        return $"{installedText}  ·  {latestText}";
    }

    private static CoreInventorySnapshot CreateDefaultInventory()
    {
        var defaults = ManagedCores
            .Select(c => new CoreStatusEntry(c, GetDisplayName(c), false, $"Expected in bin/{c.ToString().ToLowerInvariant()}", false))
            .ToArray();
        return new CoreInventorySnapshot(defaults, false, "bin/geoip.dat", "bin/geosite.dat", 0, 0, null);
    }

    private void TriggerInventoryRefresh()
    {
        _ = Task.Run(RefreshInventoryAsync);
    }

    private async Task RefreshInventoryAsync()
    {
        try
        {
            var prevMap = _inventory.Cores.ToDictionary(c => c.CoreType);
            var tasks = ManagedCores.Select(async coreType =>
            {
                var info = CoreInfoManager.Instance.GetCoreInfo(coreType);
                var execPath = CoreInfoManager.Instance.GetCoreExecFile(info, out _);
                var installed = !string.IsNullOrEmpty(execPath) && File.Exists(execPath);
                var supportsUpdate = info is not null && CoreInfoManager.Instance.IsCheckUpdateSupported(coreType);

                string? installedVersion = null;
                if (installed && !string.IsNullOrEmpty(info?.VersionArg))
                {
                    installedVersion = await ProbeInstalledVersionAsync(execPath, info.VersionArg).ConfigureAwait(false);
                }

                prevMap.TryGetValue(coreType, out var prev);
                var available = prev?.AvailableVersion;
                var hasUpdate = !string.IsNullOrEmpty(available) && (!installed || IsNewerVersion(installedVersion, available));

                return new CoreStatusEntry(
                    coreType,
                    GetDisplayName(coreType),
                    installed,
                    execPath,
                    supportsUpdate,
                    InstalledVersion: installedVersion,
                    AvailableVersion: available,
                    HasUpdate: hasUpdate,
                    CheckingUpdate: prev?.CheckingUpdate ?? false,
                    UpdateError: prev?.UpdateError);
            });

            var entries = await Task.WhenAll(tasks).ConfigureAwait(false);

            var geoipPath = Utils.GetBinPath("geoip.dat");
            var geositePath = Utils.GetBinPath("geosite.dat");
            var hasGeo = File.Exists(geoipPath) && File.Exists(geositePath);
            long geoIpSize = 0, geoSiteSize = 0;
            DateTimeOffset? geoModified = null;
            if (hasGeo)
            {
                var fi1 = new FileInfo(geoipPath);
                var fi2 = new FileInfo(geositePath);
                geoIpSize = fi1.Length;
                geoSiteSize = fi2.Length;
                geoModified = fi1.LastWriteTimeUtc > fi2.LastWriteTimeUtc ? fi1.LastWriteTimeUtc : fi2.LastWriteTimeUtc;
            }

            _inventory = new CoreInventorySnapshot(entries, hasGeo, geoipPath, geositePath, geoIpSize, geoSiteSize, geoModified);
        }
        catch
        {
            // Keep last valid snapshot if backend paths aren't initialized yet
        }
    }

    private static async Task<string?> ProbeInstalledVersionAsync(string execPath, string versionArg)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var output = await Utils.GetCliWrapOutput(execPath, versionArg, cts.Token).ConfigureAwait(false);
            return ParseSemVer(output);
        }
        catch
        {
            return null;
        }
    }

    private async Task CheckAvailableUpdatesAsync(IBackendBridge bridge)
    {
        if (bridge.Config is null || _checkingUpdates)
        {
            return;
        }

        _checkingUpdates = true;
        try
        {
            // Mark updatable cores as checking.
            var snapshot = _inventory;
            _inventory = snapshot with
            {
                Cores = snapshot.Cores
                    .Select(c => c.SupportsUpdate ? c with { CheckingUpdate = true, UpdateError = null } : c)
                    .ToArray(),
            };

            using var dl = await DownloadService.CreateDownloadServiceWithCheck(preferProxy: true).ConfigureAwait(false);
            var svc = new UpdateService(dl, bridge.Config, static (_, _) => Task.CompletedTask);

            var currentCores = _inventory.Cores.ToArray();
            for (var i = 0; i < currentCores.Length; i++)
            {
                var entry = currentCores[i];
                if (!entry.SupportsUpdate)
                {
                    continue;
                }

                try
                {
                    var result = await svc.CheckHasUpdateOnly(entry.CoreType, _preReleaseCores).ConfigureAwait(false);
                    var available = result.Success && result.Version is not null ? $"v{result.Version}" : null;
                    var hasUpdate = !string.IsNullOrEmpty(available) && (!entry.Installed || IsNewerVersion(entry.InstalledVersion, available));
                    currentCores[i] = entry with
                    {
                        AvailableVersion = available,
                        HasUpdate = hasUpdate,
                        CheckingUpdate = false,
                        UpdateError = result.Success ? null : (string.IsNullOrWhiteSpace(result.Msg) ? "Failed" : result.Msg),
                    };
                }
                catch (Exception ex)
                {
                    currentCores[i] = entry with
                    {
                        CheckingUpdate = false,
                        UpdateError = ex.Message,
                    };
                }

                _inventory = _inventory with { Cores = currentCores.ToArray() };
            }
        }
        catch (Exception ex)
        {
            _statusTone = Tone.Warning;
            _statusLog = $"Update check failed: {ex.Message}";
        }
        finally
        {
            _checkingUpdates = false;
        }
    }

    private async Task DownloadCoreAsync(ECoreType coreType, IBackendBridge bridge, AppShell shell)
    {
        if (bridge.Config is null)
        {
            return;
        }

        _busy = true;
        _downloadingCore = coreType;
        var displayName = GetDisplayName(coreType);
        _statusTone = Tone.Info;
        _statusLog = $"Checking latest {displayName} release...";

        string? downloadedArchive = null;
        try
        {
            using var dl = await DownloadService.CreateDownloadServiceWithCheck(preferProxy: true);
            var svc = new UpdateService(dl, bridge.Config, (success, msg) =>
            {
                if (success && !string.IsNullOrWhiteSpace(msg) && File.Exists(msg))
                {
                    downloadedArchive = msg;
                    _statusLog = $"Downloaded {displayName}, installing...";
                }
                else if (!string.IsNullOrWhiteSpace(msg) && !IsTempArchivePath(msg))
                {
                    _statusLog = msg;
                }

                return Task.CompletedTask;
            });

            await svc.CheckUpdateCore(coreType, _preReleaseCores);

            if (!string.IsNullOrEmpty(downloadedArchive) && File.Exists(downloadedArchive))
            {
                _statusLog = $"Stopping active core to install {displayName}...";
                await CoreManager.Instance.CoreStop();
                await Task.Delay(500);

                var targetDir = Utils.GetBinPath("", coreType.ToString());
                _statusLog = $"Extracting {displayName}...";
                await ExtractCoreArchiveAsync(downloadedArchive, targetDir, coreType.ToString());

                await RefreshInventoryAsync();
                var updatedVersion = _inventory.Cores.FirstOrDefault(c => c.CoreType == coreType)?.InstalledVersion;
                await bridge.ReloadCoreAsync();

                var doneMsg = !string.IsNullOrEmpty(updatedVersion)
                    ? $"Updated {displayName} to {updatedVersion}"
                    : $"Installed {displayName} successfully";
                _statusTone = Tone.Success;
                _statusLog = doneMsg;
                shell.Toasts.Enqueue(doneMsg, Tone.Success);
            }
            else if (string.IsNullOrWhiteSpace(_statusLog) || IsTempArchivePath(_statusLog))
            {
                _statusTone = Tone.Warning;
                _statusLog = $"No downloadable archive returned for {displayName}.";
            }
        }
        catch (Exception ex)
        {
            _statusTone = Tone.Danger;
            _statusLog = $"Failed to install {displayName}: {ex.Message}";
            shell.Toasts.Enqueue($"Failed to install {displayName}", Tone.Danger, ex.Message);
        }
        finally
        {
            _busy = false;
            _downloadingCore = null;
            TriggerInventoryRefresh();
        }
    }

    private static bool IsTempArchivePath(string msg)
        => msg.Contains("guiTemps", StringComparison.OrdinalIgnoreCase) &&
           (msg.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            msg.EndsWith(".gz", StringComparison.OrdinalIgnoreCase));

    private async Task UpdateGeoFilesAsync(IBackendBridge bridge, AppShell shell)
    {
        if (bridge.Config is null)
        {
            return;
        }

        _busy = true;
        _statusTone = Tone.Info;
        _statusLog = "Updating GeoIP and GeoSite rule databases...";
        try
        {
            using var dl = await DownloadService.CreateDownloadServiceWithCheck(preferProxy: true);
            var svc = new UpdateService(dl, bridge.Config, (_, msg) =>
            {
                if (!string.IsNullOrWhiteSpace(msg) && !IsTempArchivePath(msg))
                {
                    _statusLog = msg;
                }

                return Task.CompletedTask;
            });
            await svc.UpdateGeoFileAll();
            _statusTone = Tone.Success;
            _statusLog = "GeoIP and GeoSite databases updated.";
            shell.Toasts.Enqueue("GeoIP & GeoSite updated", Tone.Success);
        }
        catch (Exception ex)
        {
            _statusTone = Tone.Danger;
            _statusLog = $"Geo database update failed: {ex.Message}";
            shell.Toasts.Enqueue("Geo update failed", Tone.Danger, ex.Message);
        }
        finally
        {
            _busy = false;
            TriggerInventoryRefresh();
        }
    }
}
