using CuiSharp;
using ServiceLib;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Models.Configs;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Updates;

namespace Vanadium.App.Workspaces;

public sealed class SettingsWorkspace
{
    private static readonly string[] LogLevels = ["debug", "info", "warning", "error", "none"];
    private static readonly string[] TunStacks = ["gvisor", "system", "mixed"];
    private static readonly string[] BackdropLabels = ["Opaque (None)", "Window (Mica)", "Sidebar (Mica Alt)", "Popover (Acrylic)", "Translucent"];
    private static readonly Backdrop[] BackdropValues = [Backdrop.None, Backdrop.Window, Backdrop.Sidebar, Backdrop.Popover, Backdrop.Translucent];
    private static readonly string[] LanguageLabels = ["en", "zh-Hans", "zh-Hant", "fa-Ir", "ru", "ar"];
    private static readonly string[] ViewModeLabels = ["Table", "Cards"];
    private static readonly string[] UpdateChannelLabels = ["Stable", "Pre-release (RC)"];

    private string _settingsSearch = string.Empty;

    // Buffered text inputs synced from Config
    private bool _configLoaded;
    private string _socksPort = "10808";
    private bool _allowLan;
    private bool _sniffing = true;
    private bool _enableStatistics = true;
    private int _logLevelIdx = 2;
    private string _speedUrl = string.Empty;
    private string _speedTimeout = "10";
    private int _tunStackIdx;
    private string _tunMtu = "9000";
    private bool _tunAutoRoute = true;
    private bool _tunStrictRoute = true;
    private string _sysProxyExceptions = string.Empty;
    private bool _notProxyLocal = true;
    private bool _autoRun;

    public string SettingsSearch { get => _settingsSearch; set => _settingsSearch = value; }

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge, Action openBackupSheet, Action openUpdateSheet)
    {
        EnsureConfigLoaded(bridge);

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                ui.Heading("Settings", 3);
                ui.Spacer();
                ui.Search("settings-search", ref _settingsSearch, new InputOpts
                {
                    Placeholder = "Search settings...",
                    Size = ControlSize.Sm,
                    Clearable = true,
                    Width = Size.Px(260),
                });
            }

            var filter = _settingsSearch.Trim();
            var searching = !string.IsNullOrEmpty(filter);

            using (ui.Scroll(new ScrollOpts { Id = "settings-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 14 }))
            {
                var showAppearance = searching ? Matches(filter, "appearance theme gradient glass card backdrop font language view") : shell.SettingsSectionIndex == 0;
                var showCore = searching ? Matches(filter, "core inbound port lan sniffing log speedtest") : shell.SettingsSectionIndex == 1;
                var showTun = searching ? Matches(filter, "tun proxy mtu stack route exceptions") : shell.SettingsSectionIndex == 2;
                var showShortcuts = searching ? Matches(filter, "shortcuts hotkey tray startup autostart") : shell.SettingsSectionIndex == 3;
                var showBackup = searching ? Matches(filter, "backup restore webdav sync zip") : shell.SettingsSectionIndex == 4;
                var showUpdates = searching ? Matches(filter, "updates version channel release commit about") : shell.SettingsSectionIndex == 5;

                if (showAppearance)
                {
                    DrawAppearanceSection(ui, shell);
                }

                if (showCore)
                {
                    DrawCoreInboundsSection(ui, shell, bridge);
                }

                if (showTun)
                {
                    DrawTunAndProxySection(ui, shell, bridge);
                }

                if (showShortcuts)
                {
                    DrawShortcutsAndSystemSection(ui, shell, bridge);
                }

                if (showBackup)
                {
                    DrawBackupSection(ui, shell, openBackupSheet);
                }

                if (showUpdates)
                {
                    DrawUpdatesAndAboutSection(ui, shell, openUpdateSheet);
                }

                if (searching && !showAppearance && !showCore && !showTun && !showShortcuts && !showBackup && !showUpdates)
                {
                    ui.Text($"No settings match \"{filter}\".", new TextOpts { Color = Color.TextSecondary });
                }
            }
        }
    }

    private void DrawAppearanceSection(Ui ui, AppShell shell)
    {
        var prefs = shell.Preferences;
        var glass = prefs.EnableGradients && prefs.EnableGlassCards;

        ui.Text("Appearance & Theme Studio", new TextOpts { Font = Font.Medium, Size = 14f });
        ui.DrawGlassCard("set-appearance-card", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                {
                    cardUi.Text("Color Mode", new TextOpts { Font = Font.Medium, Size = 13f });
                    cardUi.Text("Follow OS light/dark preference or pin a specific preset below.", new TextOpts { Size = 11.5f, Color = Color.TextSecondary });
                }

                var followSys = prefs.FollowSystemTheme;
                if (cardUi.Switch("Follow System", ref followSys))
                {
                    prefs.FollowSystemTheme = followSys;
                    shell.SavePreferences();
                }
            }

            cardUi.Separator();
            cardUi.Text("Curated Themes (Light & Dark)", new TextOpts { Font = Font.Medium, Size = 12f, Color = Color.TextSecondary });

            using (cardUi.Box(new Box { Dir = Dir.Grid, Columns = 3, Width = Size.Fill, Gap = 8 }))
            {
                foreach (var preset in ThemeEngine.Presets)
                {
                    var selected = prefs.ThemeId == preset.Id && !prefs.FollowSystemTheme;
                    using (cardUi.Id($"swatch-{preset.Id}"))
                    using (cardUi.Card(new Card
                    {
                        Id = $"swatch-card-{preset.Id}",
                        Hoverable = true,
                        Selected = selected,
                        Pad = 10,
                        Gap = 6,
                    }, out var clicked))
                    {
                        using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                        {
                            cardUi.Canvas("swatch-dot", Size.Px(20), Size.Px(20), (paint, r) =>
                            {
                                paint.DrawRect(r, preset.Background, preset.BorderStrong, 1f, 6f);
                                paint.DrawCircle(r.X + (r.W * 0.5f), r.Y + (r.H * 0.5f), 5f, preset.Accent);
                            });

                            using (cardUi.Column(new Box { Width = Size.Fill, Gap = 1 }))
                            {
                                cardUi.Text(preset.Name, new TextOpts { Font = Font.Medium, Size = 12.5f });
                                cardUi.Text(preset.Subtitle, new TextOpts { Size = 11f, Color = Color.TextSecondary, NoWrap = true });
                            }
                        }

                        if (clicked)
                        {
                            shell.SelectTheme(preset.Id);
                        }
                    }
                }
            }

            var customFiles = ThemeEngine.DiscoverCustomThemeFiles();
            if (customFiles.Count > 0)
            {
                cardUi.Text("Custom JSON Themes (guiConfigs/themes)", new TextOpts { Font = Font.Medium, Size = 12f, Color = Color.TextSecondary });
                using (cardUi.Row(new Box { Gap = 6, Wrap = true }))
                {
                    foreach (var file in customFiles)
                    {
                        if (cardUi.Button(Path.GetFileNameWithoutExtension(file), new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                        {
                            shell.SelectTheme(AppThemeId.Custom, file);
                        }
                    }
                }
            }

            cardUi.Separator();

            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                cardUi.Text("Default Server View", new TextOpts { Font = Font.Medium, Size = 13f, Width = Size.Fill });
                var viewIdx = (int)prefs.ServerViewMode;
                if (cardUi.Segmented("set-view-mode", ViewModeLabels, ref viewIdx, new SegmentedOpts { Size = ControlSize.Sm }))
                {
                    shell.SetServerViewMode((ServerViewMode)viewIdx);
                }
            }

            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                cardUi.Text("Window Backdrop (Win11)", new TextOpts { Font = Font.Medium, Size = 13f, Width = Size.Fill });
                var bdIdx = Math.Max(0, Array.IndexOf(BackdropValues, prefs.BackdropMode));
                if (cardUi.Select("set-backdrop", BackdropLabels, ref bdIdx, new SelectOpts { Width = Size.Px(190) }))
                {
                    prefs.BackdropMode = BackdropValues[bdIdx];
                    shell.SavePreferences();
                    cardUi.Window?.SetBackdrop(prefs.BackdropMode);
                }
            }

            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                cardUi.Text("Font Scale", new TextOpts { Font = Font.Medium, Size = 13f, Width = Size.Fill });
                var scale = prefs.FontScale;
                if (cardUi.Slider("set-font-scale", ref scale, 0.85f, 1.30f, new SliderOpts { Step = 0.05f, ShowValue = true, Format = "{0:0.00}x", Width = Size.Px(180) }))
                {
                    shell.SetFontScale(scale);
                }
            }
        });
    }

    private void DrawCoreInboundsSection(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
        ui.Text("Core & Inbounds", new TextOpts { Font = Font.Medium, Size = 14f });

        ui.DrawGlassCard("set-core-card", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Gap = 10 }))
            {
                cardUi.Input("set-port", ref _socksPort, new InputOpts { Label = "Mixed / SOCKS Port", Width = Size.Px(160) });
                cardUi.Select("set-loglevel", LogLevels, ref _logLevelIdx, new SelectOpts { Label = "Core Log Level", Width = Size.Px(160) });
                cardUi.Input("set-speed-timeout", ref _speedTimeout, new InputOpts { Label = "Test Timeout (s)", Width = Size.Px(140) });
            }

            cardUi.Input("set-speed-url", ref _speedUrl, new InputOpts { Label = "Speedtest URL", Width = Size.Fill });
            cardUi.Switch("Allow connections from LAN", ref _allowLan);
            cardUi.Switch("Enable traffic sniffing (http/tls)", ref _sniffing);
            cardUi.Switch("Enable real-time speed & traffic statistics", ref _enableStatistics);

            using (cardUi.Row(new Box { Width = Size.Fill, Justify = Justify.End }))
            {
                if (cardUi.Button("Apply Core Settings", new ButtonOpts { Icon = Icons.Check, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    ApplyCoreSettings(shell, bridge);
                }
            }
        });
    }

    private void DrawTunAndProxySection(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
        ui.Text("TUN & System Proxy", new TextOpts { Font = Font.Medium, Size = 14f });

        ui.DrawGlassCard("set-tun-card", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Gap = 10 }))
            {
                cardUi.Select("set-tun-stack", TunStacks, ref _tunStackIdx, new SelectOpts { Label = "TUN Stack", Width = Size.Px(160) });
                cardUi.Input("set-tun-mtu", ref _tunMtu, new InputOpts { Label = "TUN MTU", Width = Size.Px(140) });
            }

            cardUi.Switch("TUN Auto Route", ref _tunAutoRoute);
            cardUi.Switch("TUN Strict Route", ref _tunStrictRoute);
            cardUi.Input("set-proxy-exc", ref _sysProxyExceptions, new InputOpts { Label = "System Proxy Bypass List", Width = Size.Fill });
            cardUi.Switch("Bypass Local / Private Addresses", ref _notProxyLocal);

            using (cardUi.Row(new Box { Width = Size.Fill, Justify = Justify.End }))
            {
                if (cardUi.Button("Apply TUN & Proxy", new ButtonOpts { Icon = Icons.Check, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    ApplyTunAndProxySettings(shell, bridge);
                }
            }
        });
    }

    private void DrawShortcutsAndSystemSection(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
        ui.Text("Shortcuts & System", new TextOpts { Font = Font.Medium, Size = 14f });

        ui.DrawGlassCard("set-system-card", shell.Washes, glass, cardUi =>
        {
            var closeToTray = shell.Preferences.CloseToTray;
            DrawToggleRow(cardUi, "Close window to system tray", "Keep proxy running in background with near-zero GPU/UI overhead.", closeToTray, v =>
            {
                shell.Preferences.CloseToTray = v;
                shell.SavePreferences();
            });

            if (cardUi.Switch("Start Vanadium on OS Login", ref _autoRun))
            {
                if (bridge.Config is not null)
                {
                    bridge.Config.GuiItem.AutoRun = _autoRun;
                    _ = AutoStartupHandler.UpdateTask(bridge.Config);
                    _ = bridge.SaveConfigAsync();
                }
            }

            var langIdx = Math.Max(0, Array.IndexOf(LanguageLabels, bridge.Config?.UiItem?.CurrentLanguage ?? "en"));
            if (cardUi.Select("set-lang", LanguageLabels, ref langIdx, new SelectOpts { Label = "Backend Locale", Width = Size.Px(160) }))
            {
                if (bridge.Config?.UiItem is not null)
                {
                    bridge.Config.UiItem.CurrentLanguage = LanguageLabels[langIdx];
                    _ = bridge.SaveConfigAsync();
                }
            }

            cardUi.Separator();
            cardUi.Text("Keyboard Shortcuts: Ctrl+K Command Palette • Ctrl+F Search • Ctrl+B Toggle Sidebar • Ctrl+V Import • Ctrl+P Ping • Ctrl+R Reload",
                new TextOpts { Size = 11.5f, Color = Color.TextSecondary });
        });
    }

    private static void DrawBackupSection(Ui ui, AppShell shell, Action openBackupSheet)
    {
        var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
        ui.Text("Backup & Sync", new TextOpts { Font = Font.Medium, Size = 14f });

        ui.DrawGlassCard("set-backup-card", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                {
                    cardUi.Text("Local ZIP & WebDAV Cloud Sync", new TextOpts { Font = Font.Medium, Size = 13f });
                    cardUi.Text("Export or restore guiConfigs, profiles, subscriptions, and routing rules.", new TextOpts { Size = 11.5f, Color = Color.TextSecondary });
                }

                if (cardUi.Button("Open Backup & WebDAV", new ButtonOpts { Icon = Icons.Cloud, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    openBackupSheet();
                }
            }
        });
    }

    private static void DrawUpdatesAndAboutSection(Ui ui, AppShell shell, Action openUpdateSheet)
    {
        var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
        var identity = BuildIdentity.Current;
        ui.Text("Updates & About", new TextOpts { Font = Font.Medium, Size = 14f });

        ui.DrawGlassCard("set-about-card", shell.Washes, glass, cardUi =>
        {
            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                {
                    cardUi.Text($"Vanadium v{identity.Version}", new TextOpts { Font = Font.Medium, Size = 14f });
                    cardUi.Text($"RID: {identity.Rid} · Variant: {identity.Variant.ToUpperInvariant()} · Install: {identity.InstallKind} · Commit: {identity.Commit}",
                        new TextOpts { Size = 11.5f, Font = Font.Mono, Color = Color.TextSecondary });
                }

                if (cardUi.Button("Check for Updates", new ButtonOpts { Icon = Icons.Sparkles, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    openUpdateSheet();
                }
            }

            cardUi.Separator();

            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
            {
                cardUi.Text("Release Channel", new TextOpts { Font = Font.Medium, Size = 13f, Width = Size.Fill });
                var chIdx = (int)shell.Preferences.UpdateChannel;
                if (cardUi.Segmented("set-upd-channel", UpdateChannelLabels, ref chIdx, new SegmentedOpts { Size = ControlSize.Sm }))
                {
                    shell.Preferences.UpdateChannel = (UpdateChannelPreference)chIdx;
                    shell.SavePreferences();
                }
            }

            var autoCheck = shell.Preferences.AutoCheckUpdates;
            DrawToggleRow(cardUi, "Silent background update check", "Displays a quiet pill in the footer without interrupting your workflow.", autoCheck, v =>
            {
                shell.Preferences.AutoCheckUpdates = v;
                shell.SavePreferences();
            });
        });
    }

    private void EnsureConfigLoaded(IBackendBridge bridge)
    {
        if (_configLoaded || bridge.Config is not { } cfg)
        {
            return;
        }

        _configLoaded = true;
        var socks = cfg.Inbound?.FirstOrDefault(i => i.Protocol == nameof(EInboundProtocol.socks));
        _socksPort = (socks?.LocalPort ?? 10808).ToString();
        _allowLan = socks?.AllowLANConn ?? false;
        _sniffing = socks?.SniffingEnabled ?? true;
        _enableStatistics = (cfg.GuiItem?.EnableStatistics ?? true) || (cfg.GuiItem?.DisplayRealTimeSpeed ?? true);
        _logLevelIdx = Math.Max(0, Array.IndexOf(LogLevels, cfg.CoreBasicItem?.Loglevel ?? "warning"));
        _speedUrl = cfg.SpeedTestItem?.SpeedTestUrl ?? Global.SpeedTestUrls.FirstOrDefault() ?? string.Empty;
        _speedTimeout = (cfg.SpeedTestItem?.SpeedTestTimeout ?? 10).ToString();
        _tunStackIdx = Math.Max(0, Array.IndexOf(TunStacks, cfg.TunModeItem?.Stack ?? "gvisor"));
        _tunMtu = (cfg.TunModeItem?.Mtu ?? 9000).ToString();
        _tunAutoRoute = cfg.TunModeItem?.AutoRoute ?? true;
        _tunStrictRoute = cfg.TunModeItem?.StrictRoute ?? true;
        _sysProxyExceptions = cfg.SystemProxyItem?.SystemProxyExceptions ?? string.Empty;
        _notProxyLocal = cfg.SystemProxyItem?.NotProxyLocalAddress ?? true;
        _autoRun = cfg.GuiItem?.AutoRun ?? false;
    }

    private void ApplyCoreSettings(AppShell shell, IBackendBridge bridge)
    {
        if (bridge.Config is not { } cfg)
        {
            return;
        }

        var socks = cfg.Inbound?.FirstOrDefault(i => i.Protocol == nameof(EInboundProtocol.socks));
        if (socks is not null && int.TryParse(_socksPort.Trim(), out var port) && port is >= 1 and <= 65535)
        {
            socks.LocalPort = port;
            socks.AllowLANConn = _allowLan;
            socks.SniffingEnabled = _sniffing;
        }

        cfg.CoreBasicItem.Loglevel = LogLevels[_logLevelIdx];
        cfg.GuiItem.EnableStatistics = _enableStatistics;
        cfg.GuiItem.DisplayRealTimeSpeed = _enableStatistics;
        cfg.SpeedTestItem.SpeedTestUrl = _speedUrl.Trim();
        if (int.TryParse(_speedTimeout.Trim(), out var timeout) && timeout > 0)
        {
            cfg.SpeedTestItem.SpeedTestTimeout = timeout;
        }

        _ = bridge.SaveConfigAsync();
        _ = bridge.ReloadCoreAsync();
        shell.Toasts.Enqueue("Core settings applied", Tone.Success);
    }

    private void ApplyTunAndProxySettings(AppShell shell, IBackendBridge bridge)
    {
        if (bridge.Config is not { } cfg)
        {
            return;
        }

        cfg.TunModeItem.Stack = TunStacks[_tunStackIdx];
        if (int.TryParse(_tunMtu.Trim(), out var mtu) && mtu >= 1280)
        {
            cfg.TunModeItem.Mtu = mtu;
        }

        cfg.TunModeItem.AutoRoute = _tunAutoRoute;
        cfg.TunModeItem.StrictRoute = _tunStrictRoute;
        cfg.SystemProxyItem.SystemProxyExceptions = _sysProxyExceptions.Trim();
        cfg.SystemProxyItem.NotProxyLocalAddress = _notProxyLocal;

        _ = bridge.SaveConfigAsync();
        _ = bridge.ReloadCoreAsync();
        shell.Toasts.Enqueue("TUN & System Proxy settings applied", Tone.Success);
    }

    private static void DrawToggleRow(Ui ui, string title, string description, bool value, Action<bool> onChanged)
    {
        using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
        {
            using (ui.Column(new Box { Width = Size.Fill, Gap = 2 }))
            {
                ui.Text(title, new TextOpts { Font = Font.Medium, Size = 13f });
                ui.Text(description, new TextOpts { Size = 11.5f, Color = Color.TextSecondary });
            }

            if (ui.Switch(string.Empty, ref value))
            {
                onChanged(value);
            }
        }
    }

    private static bool Matches(string filter, string keywords)
        => keywords.Contains(filter, StringComparison.OrdinalIgnoreCase);
}
