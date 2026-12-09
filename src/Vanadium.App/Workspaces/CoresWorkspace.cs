using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Services;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed class CoresWorkspace
{
    private static readonly ECoreType[] ManagedCores =
    [
        ECoreType.Xray,
        ECoreType.sing_box,
        ECoreType.mihomo,
        ECoreType.hysteria2,
        ECoreType.tuic,
        ECoreType.naiveproxy,
    ];

    private sealed record CoreStatusEntry(
        ECoreType CoreType,
        bool Installed,
        string ExecPath,
        bool SupportsUpdate);

    private sealed record CoreInventorySnapshot(
        IReadOnlyList<CoreStatusEntry> Cores,
        bool HasGeo,
        string GeoIpPath,
        string GeoSitePath);

    private volatile CoreInventorySnapshot _inventory = CreateDefaultInventory();
    private int _inventoryRequested;
    private string _statusLog = string.Empty;
    private bool _busy;
    private bool _preReleaseCores;

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (Interlocked.CompareExchange(ref _inventoryRequested, 1, 0) == 0)
        {
            TriggerInventoryRefresh();
        }

        var inventory = _inventory;

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                ui.Heading("Cores & Geo Databases", 3);
                ui.Spacer();
                ui.Switch("Pre-release cores", ref _preReleaseCores);

                if (ui.Button("Refresh", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    TriggerInventoryRefresh();
                }

                if (ui.Button("Update GeoIP & GeoSite", new ButtonOpts { Icon = Icons.Globe, Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    _ = UpdateGeoFilesAsync(bridge);
                }
            }

            if (!string.IsNullOrEmpty(_statusLog))
            {
                ui.Alert(_statusLog, new AlertOpts { Tone = Tone.Info });
            }

            using (ui.Scroll(new ScrollOpts { Id = "cores-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
            {
                var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
                foreach (var entry in inventory.Cores)
                {
                    var coreType = entry.CoreType;
                    var installed = entry.Installed;

                    using (ui.Id(coreType.ToString()))
                    {
                        ui.DrawGlassCard($"core-{coreType}", shell.Washes, glass, cardUi =>
                        {
                            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
                            {
                                StatusBadges.StatusDot(cardUi, installed ? Color.Success : Color.TextMuted, 8f);

                                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                                {
                                    using (cardUi.Row(new Box { Gap = 8, Align = Align.Center }))
                                    {
                                        cardUi.Text(coreType.ToString(), new TextOpts { Font = Font.Medium, Size = 14f });
                                        cardUi.Badge(installed ? "Installed" : "Missing", new BadgeOpts
                                        {
                                            Tone = installed ? Tone.Success : Tone.Warning,
                                            Size = ControlSize.Sm,
                                        });
                                    }

                                    var pathDisplay = installed
                                        ? entry.ExecPath
                                        : $"Expected in bin/{coreType.ToString().ToLowerInvariant()}";
                                    cardUi.Text(pathDisplay, new TextOpts { Size = 11.5f, Font = Font.Mono, Color = Color.TextSecondary, NoWrap = true });
                                }

                                if (entry.SupportsUpdate)
                                {
                                    if (cardUi.Button(installed ? "Check / Update" : "Download Core", new ButtonOpts
                                    {
                                        Icon = Icons.Download,
                                        Size = ControlSize.Sm,
                                        Variant = installed ? ButtonVariant.Outline : ButtonVariant.Primary,
                                        Disabled = _busy,
                                    }))
                                    {
                                        _ = DownloadCoreAsync(coreType, bridge);
                                    }
                                }
                            }
                        }, active: installed);
                    }
                }

                // Geo files card
                ui.DrawGlassCard("core-geo-files", shell.Washes, glass, cardUi =>
                {
                    using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
                    {
                        StatusBadges.StatusDot(cardUi, inventory.HasGeo ? Color.Success : Color.Warning, 8f);
                        using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                        {
                            cardUi.Text("GeoIP & GeoSite Rule Databases", new TextOpts { Font = Font.Medium, Size = 14f });
                            cardUi.Text(
                                inventory.HasGeo
                                    ? $"{inventory.GeoIpPath} • {inventory.GeoSitePath}"
                                    : "Missing geoip.dat / geosite.dat (Lite mode)",
                                new TextOpts { Size = 11.5f, Font = Font.Mono, Color = Color.TextSecondary, NoWrap = true });
                        }
                    }
                });
            }
        }
    }

    private static CoreInventorySnapshot CreateDefaultInventory()
    {
        var defaults = ManagedCores
            .Select(c => new CoreStatusEntry(c, false, $"Expected in bin/{c.ToString().ToLowerInvariant()}", false))
            .ToArray();
        return new CoreInventorySnapshot(defaults, false, "bin/geoip.dat", "bin/geosite.dat");
    }

    private void TriggerInventoryRefresh()
    {
        _ = Task.Run(RefreshInventory);
    }

    private void RefreshInventory()
    {
        try
        {
            var entries = new List<CoreStatusEntry>(ManagedCores.Length);
            foreach (var coreType in ManagedCores)
            {
                var info = CoreInfoManager.Instance.GetCoreInfo(coreType);
                var execPath = CoreInfoManager.Instance.GetCoreExecFile(info, out _);
                var installed = !string.IsNullOrEmpty(execPath) && File.Exists(execPath);
                var supportsUpdate = info is not null && CoreInfoManager.Instance.IsCheckUpdateSupported(coreType);
                entries.Add(new CoreStatusEntry(coreType, installed, execPath, supportsUpdate));
            }

            var geoipPath = Utils.GetBinPath("geoip.dat");
            var geositePath = Utils.GetBinPath("geosite.dat");
            var hasGeo = File.Exists(geoipPath) && File.Exists(geositePath);

            _inventory = new CoreInventorySnapshot(entries, hasGeo, geoipPath, geositePath);
        }
        catch
        {
            // Keep last valid snapshot if backend paths aren't initialized yet
        }
    }

    private async Task DownloadCoreAsync(ECoreType coreType, IBackendBridge bridge)
    {
        if (bridge.Config is null)
        {
            return;
        }

        _busy = true;
        _statusLog = $"Checking {coreType} release...";
        try
        {
            using var dl = await DownloadService.CreateDownloadServiceWithCheck(preferProxy: true);
            var svc = new UpdateService(dl, bridge.Config, (_, msg) =>
            {
                _statusLog = msg;
                return Task.CompletedTask;
            });
            await svc.CheckUpdateCore(coreType, _preReleaseCores);
        }
        catch (Exception ex)
        {
            _statusLog = ex.Message;
        }
        finally
        {
            _busy = false;
            TriggerInventoryRefresh();
        }
    }

    private async Task UpdateGeoFilesAsync(IBackendBridge bridge)
    {
        if (bridge.Config is null)
        {
            return;
        }

        _busy = true;
        _statusLog = "Updating GeoIP and GeoSite files...";
        try
        {
            using var dl = await DownloadService.CreateDownloadServiceWithCheck(preferProxy: true);
            var svc = new UpdateService(dl, bridge.Config, (_, msg) =>
            {
                _statusLog = msg;
                return Task.CompletedTask;
            });
            await svc.UpdateGeoFileAll();
        }
        catch (Exception ex)
        {
            _statusLog = ex.Message;
        }
        finally
        {
            _busy = false;
            TriggerInventoryRefresh();
        }
    }
}
