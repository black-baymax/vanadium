using CuiSharp;
using CuiSharp.Hosting;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Models.Entities;
using Vanadium.App.Bootstrap;
using Vanadium.App.Components;
using Vanadium.App.Sheets;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Updates;
using Vanadium.App.Workspaces;

namespace Vanadium.App.Shell;

public sealed class AppShell : Component
{
    private readonly UiPreferencesStore _prefsStore;
    private readonly UiPreferences _prefs;
    private readonly GradientWashCache _washes = new();
    private readonly FontBootstrap _fonts = new();
    private readonly ShellToastQueue _toasts = new();
    private readonly CuiWindowDialog? _windowDialog;
    private readonly DialogRouter _dialogRouter = new();
    private readonly WindowLifecycleController? _lifecycle;
    private readonly IBackendBridge _backend;

    private readonly LogsWorkspace _logsWorkspace = new();
    private readonly ServersWorkspace _serversWorkspace = new();
    private readonly ConnectionsWorkspace _connectionsWorkspace = new();
    private readonly SubscriptionsWorkspace _subscriptionsWorkspace = new();
    private readonly RoutingWorkspace _routingWorkspace = new();
    private readonly CoresWorkspace _coresWorkspace = new();
    private readonly SettingsWorkspace _settingsWorkspace = new();

    private readonly ServerEditorSheet _serverEditor = new();
    private readonly QrShareDialog _qrShareDialog = new();
    private readonly SubEditSheet _subEditor = new();
    private readonly RoutingRuleSheet _ruleEditor = new();
    private readonly RoutingProfileSheet _routingProfileEditor = new();
    private readonly BackupRestoreSheet _backupSheet = new();
    private Progressive<PulseTick>? _livePulse;

    private string? _lastAppliedThemeKey;
    private string _searchQuery = string.Empty;
    private bool _commandPaletteOpen;
    private bool _focusSearchRequested;

    private WorkspaceId _activeWorkspace = WorkspaceId.Servers;
    private ServerStatusFilter _statusFilter = ServerStatusFilter.All;
    private string? _selectedSubId;
    private string? _selectedProtocolFilter;

    private int _connectionsTabIndex;
    private int _routingTabIndex;
    private int _settingsSectionIndex;

    private static readonly string[] DefaultRoutingLabels = ["Default"];
    private static readonly string[] DefaultRoutingIds = [string.Empty];

    private string? _availableUpdateVersion;
    private string[] _cachedRoutingLabels = DefaultRoutingLabels;
    private string[] _cachedRoutingIds = DefaultRoutingIds;

    private readonly Dictionary<WorkspaceId, Action<Ui, AppShell>> _workspaceRenderers = new();
    private Action<Ui, AppShell>? _updateSheetRenderer;

    private static readonly Command[] PaletteCommands =
    [
        new("Go to Servers", Icons.Server, "Navigation", "Ctrl+1"),
        new("Go to Connections & Proxies", Icons.Activity, "Navigation", "Ctrl+2"),
        new("Go to Routing & DNS", Icons.GitBranch, "Navigation", "Ctrl+3"),
        new("Go to Subscriptions", Icons.Radio, "Navigation", "Ctrl+4"),
        new("Go to Logs", Icons.Terminal, "Navigation", "Ctrl+5"),
        new("Go to Cores & Geo", Icons.Cpu, "Navigation", "Ctrl+6"),
        new("Go to Settings", Icons.Settings, "Navigation", "Ctrl+,"),
        new("Theme: Flux Clean (Light)", Icons.Sun, "Themes", null),
        new("Theme: Cream & Ember (Light)", Icons.Sun, "Themes", null),
        new("Theme: Mist & Emerald (Light)", Icons.Sun, "Themes", null),
        new("Theme: Oryxis Emerald (Dark)", Icons.Moon, "Themes", null),
        new("Theme: Carbon & Amber (Dark)", Icons.Moon, "Themes", null),
        new("Theme: Midnight Violet (Dark)", Icons.Moon, "Themes", null),
        new("Toggle Table / Cards View", Icons.Grid3x3, "View", null),
        new("Toggle Sidebar", Icons.PanelLeft, "View", "Ctrl+B"),
        new("Toggle Mini Log Drawer", Icons.Terminal, "View", null),
        new("Reload Core", Icons.RefreshCw, "Actions", "Ctrl+R"),
        new("Ping Visible Servers", Icons.Zap, "Actions", "Ctrl+P"),
        new("Open Backup & WebDAV", Icons.Cloud, "Actions", null),
        new("Check for Updates", Icons.Sparkles, "Actions", null),
        new("Quit Vanadium", Icons.LogOut, "Actions", "Ctrl+Q"),
    ];

    private static readonly string[] SysProxyLabels = ["Clear Proxy", "Set Proxy", "Keep Proxy", "PAC Mode"];
    private static readonly string[] ViewModeLabels = ["Table", "Cards"];
    private static readonly string[] Protocols = ["All", "VLESS", "VMess", "Trojan", "Hysteria2", "Shadowsocks"];
    private static readonly (string Title, string Icon)[] SettingsSections =
    [
        ("Appearance", Icons.Palette),
        ("Core & Inbounds", Icons.Server),
        ("TUN & System Proxy", Icons.Shield),
        ("Shortcuts & System", Icons.Keyboard),
        ("Backup & WebDAV", Icons.Cloud),
        ("Updates & About", Icons.Sparkles),
    ];

    private static readonly (WorkspaceId Id, string Label, string Icon, bool Bottom)[] NavItems =
    [
        (WorkspaceId.Servers, "Servers", Icons.Server, false),
        (WorkspaceId.Connections, "Connections", Icons.Activity, false),
        (WorkspaceId.Routing, "Routing", Icons.GitBranch, false),
        (WorkspaceId.Subscriptions, "Subscriptions", Icons.Radio, false),
        (WorkspaceId.Logs, "Logs", Icons.Terminal, false),
        (WorkspaceId.Cores, "Cores", Icons.Cpu, true),
        (WorkspaceId.Settings, "Settings", Icons.Settings, true),
    ];

    public AppShell(
        UiPreferencesStore? prefsStore = null,
        CuiWindowDialog? windowDialog = null,
        WindowLifecycleController? lifecycle = null,
        IBackendBridge? backend = null)
    {
        _prefsStore = prefsStore ?? new UiPreferencesStore();
        _prefs = _prefsStore.Load();
        _windowDialog = windowDialog;
        _lifecycle = lifecycle;
        _backend = backend ?? new FakeBackendBridge();

        _windowDialog?.RegisterRenderer((ui, vm) => _dialogRouter.Render(ui, vm, this));

        _backend.EditServerRequested += _serverEditor.Open;
        _backend.ShareQrRequested += _qrShareDialog.Open;
        _backend.EditSubscriptionRequested += _subEditor.Open;
        _backend.EditRoutingRuleRequested += _ruleEditor.Open;
        _backend.EditRoutingProfileRequested += _routingProfileEditor.Open;
        _backend.OpenUpdateSheetRequested += OpenUpdates;
    }

    public override string Title => "Vanadium";
    protected override bool WantsFrames => _backend.HasPendingUiWork || _backend.IsReloading || _toasts.HasActiveToasts;

    public UiPreferences Preferences => _prefs;
    public IBackendBridge Backend => _backend;
    public GradientWashCache Washes => _washes;
    public ShellToastQueue Toasts => _toasts;
    public LogsWorkspace Logs => _logsWorkspace;
    public ServersWorkspace Servers => _serversWorkspace;
    public ConnectionsWorkspace Connections => _connectionsWorkspace;
    public SubscriptionsWorkspace SubscriptionsWorkspace => _subscriptionsWorkspace;
    public RoutingWorkspace RoutingWorkspace => _routingWorkspace;
    public CoresWorkspace CoresWorkspace => _coresWorkspace;
    public SettingsWorkspace SettingsWorkspace => _settingsWorkspace;

    public ServerEditorSheet ServerEditor => _serverEditor;
    public QrShareDialog QrShare => _qrShareDialog;
    public SubEditSheet SubEditor => _subEditor;
    public RoutingRuleSheet RuleEditor => _ruleEditor;
    public RoutingProfileSheet RoutingProfileEditor => _routingProfileEditor;
    public BackupRestoreSheet BackupSheet => _backupSheet;

    public WorkspaceId ActiveWorkspace => _activeWorkspace;
    public ServerStatusFilter StatusFilter => _statusFilter;
    public string? SelectedSubId => _selectedSubId;
    public string? SelectedProtocolFilter => _selectedProtocolFilter;
    public string SearchQuery => _searchQuery;
    public bool IsCommandPaletteOpen => _commandPaletteOpen;
    public bool IsOverlayOpen =>
        _commandPaletteOpen ||
        _serverEditor.IsOpen ||
        _qrShareDialog.IsOpen ||
        _subEditor.IsOpen ||
        _ruleEditor.IsOpen ||
        _routingProfileEditor.IsOpen ||
        _serversWorkspace.IsConfirmDialogOpen ||
        _routingWorkspace.IsConfirmDialogOpen ||
        _backupSheet.IsOpen ||
        (_windowDialog?.HasActiveOrPending ?? false);

    public int ConnectionsTabIndex { get => _connectionsTabIndex; set => _connectionsTabIndex = value; }
    public int RoutingTabIndex { get => _routingTabIndex; set => _routingTabIndex = value; }
    public int SettingsSectionIndex { get => _settingsSectionIndex; set => _settingsSectionIndex = value; }
    public bool TunEnabled => _backend.Speed.TunEnabled;
    public ESysProxyType SysProxyMode => _backend.Speed.SysProxyType;

    public event Action? VersionPillClicked;
    public event Action? FrameRendered;

    public void OnWindowClosed()
    {
        _livePulse?.Dispose();
        _livePulse = null;
        _lastAppliedThemeKey = null;
    }

    public void RegisterWorkspace(WorkspaceId id, Action<Ui, AppShell> renderer)
    {
        _workspaceRenderers[id] = renderer;
    }

    public void RegisterUpdateSheet(Action<Ui, AppShell> renderer)
    {
        _updateSheetRenderer = renderer;
    }

    public void OpenUpdates()
    {
        VersionPillClicked?.Invoke();
    }

    public void NavigateTo(WorkspaceId workspace) => _activeWorkspace = workspace;
    public void SetStatusFilter(ServerStatusFilter filter) => _statusFilter = filter;
    public void SetSubFilter(string? subId) => _selectedSubId = subId;
    public void SetProtocolFilter(string? protocol) => _selectedProtocolFilter = protocol;
    public void SetSearchQuery(string query) => _searchQuery = query;
    public void SetAvailableUpdateVersion(string? version) => _availableUpdateVersion = version;

    public void SelectTheme(AppThemeId id, string? customFile = null)
    {
        _prefs.FollowSystemTheme = false;
        _prefs.ThemeId = id;
        if (id == AppThemeId.Custom)
        {
            _prefs.CustomThemeFile = customFile;
        }
        else
        {
            var palette = ThemeEngine.GetPalette(id);
            if (palette.Mode == CuiSharp.Theme.Light)
            {
                _prefs.PreferredLightTheme = id;
            }
            else
            {
                _prefs.PreferredDarkTheme = id;
            }
        }

        _lastAppliedThemeKey = null;
        SavePreferences();
    }

    public void ToggleLightDark()
    {
        var current = ThemeEngine.ResolveActivePalette(_prefs);
        var nextId = current.Mode == CuiSharp.Theme.Dark
            ? _prefs.PreferredLightTheme
            : _prefs.PreferredDarkTheme;
        SelectTheme(nextId);
    }

    public void SetGradientsEnabled(bool enabled)
    {
        _prefs.EnableGradients = enabled;
        SavePreferences();
    }

    public void SetGlassCardsEnabled(bool enabled)
    {
        _prefs.EnableGlassCards = enabled;
        SavePreferences();
    }

    public void SetServerViewMode(ServerViewMode mode)
    {
        _prefs.ServerViewMode = mode;
        SavePreferences();
    }

    public void SetFontScale(float scale)
    {
        _prefs.FontScale = Math.Clamp(scale, 0.85f, 1.35f);
        _lastAppliedThemeKey = null;
        SavePreferences();
    }

    public void SavePreferences() => _prefsStore.Save(_prefs);
    public void OpenCommandPalette() => _commandPaletteOpen = true;
    public AppThemePalette ActivePalette => ThemeEngine.ResolveActivePalette(_prefs);

    protected override void Draw(Ui ui)
    {
        _lifecycle?.ObserveFrame(ui);
        _fonts.EnsureFallbacks(ui);

        if (ui.Window is not null)
        {
            _livePulse ??= new Progressive<PulseTick>(PulseAsync)
            {
                Name = "backend-live-pulse",
                FrameRate = 2f,
            };

            if (!_livePulse.IsRunning)
            {
                _livePulse.Run();
            }
        }

        DrainBackendEvents();

        var palette = ThemeEngine.ResolveActivePalette(_prefs);
        ThemeEngine.Apply(ui, palette, _prefs.FontScale, ref _lastAppliedThemeKey);

        HandleShortcuts(ui);

        using (ui.Column(new Box
        {
            Id = "vanadium-root",
            Width = Size.Fill,
            Height = Size.Fill,
            Bg = Color.Background,
        }))
        {
            DrawTitleBar(ui, palette);

            using (ui.Row(new Box { Width = Size.Fill, Height = Size.Fill }))
            {
                DrawIconRail(ui);
                ui.Separator();

                if (_prefs.SidebarOpen)
                {
                    DrawSecondarySidebar(ui);
                    ui.Separator();
                }

                using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill }))
                {
                    DrawMainWorkspace(ui);
                }
            }

            ui.Separator();
            DrawStatusFooter(ui, palette);
        }

        DrawCommandPalette(ui);
        _serverEditor.Draw(ui, this, _backend, out _);
        _qrShareDialog.Draw(ui, _toasts);
        _subEditor.Draw(ui, _backend);
        _ruleEditor.Draw(ui, _backend);
        _routingProfileEditor.Draw(ui, _backend);
        _backupSheet.Draw(ui, _backend);
        _updateSheetRenderer?.Invoke(ui, this);
        _windowDialog?.DrawActive(ui);
        _toasts.Drain(ui);
        FrameRendered?.Invoke();
    }

    private void DrainBackendEvents()
    {
        var logs = _backend.DrainPendingLogs();
        if (logs.Count > 0)
        {
            _logsWorkspace.Ingest(logs);
        }

        var toasts = _backend.DrainPendingToasts();
        foreach (var toast in toasts)
        {
            _toasts.Enqueue(toast.Title, toast.Tone, toast.Description, toast.Duration);
        }

        _connectionsWorkspace.RecordSample(_backend.Speed);
    }

    private void HandleShortcuts(Ui ui)
    {
        if (ui.Shortcut(Mods.Primary, Key.K))
        {
            _commandPaletteOpen = !_commandPaletteOpen;
        }

        if (ui.Shortcut(Mods.Primary, Key.F))
        {
            _focusSearchRequested = true;
        }

        if (ui.WantsKeyboard)
        {
            return;
        }

        if (ui.Shortcut(Mods.Primary, Key.B))
        {
            _prefs.SidebarOpen = !_prefs.SidebarOpen;
            SavePreferences();
        }
        else if (ui.Shortcut(Mods.Primary, Key.D1))
        {
            _activeWorkspace = WorkspaceId.Servers;
        }
        else if (ui.Shortcut(Mods.Primary, Key.D2))
        {
            _activeWorkspace = WorkspaceId.Connections;
        }
        else if (ui.Shortcut(Mods.Primary, Key.D3))
        {
            _activeWorkspace = WorkspaceId.Routing;
        }
        else if (ui.Shortcut(Mods.Primary, Key.D4))
        {
            _activeWorkspace = WorkspaceId.Subscriptions;
        }
        else if (ui.Shortcut(Mods.Primary, Key.D5))
        {
            _activeWorkspace = WorkspaceId.Logs;
        }
        else if (ui.Shortcut(Mods.Primary, Key.Comma))
        {
            _activeWorkspace = WorkspaceId.Settings;
        }
        else if (ui.Shortcut(Mods.Primary, Key.P))
        {
            var visible = _serversWorkspace.FilterAndSort(this, _backend);
            _ = _backend.RunPingAsync(visible.Select(s => s.IndexId).ToList(), realDelay: false);
        }
        else if (ui.Shortcut(Mods.Primary, Key.R))
        {
            _ = _backend.ReloadCoreAsync();
        }
        else if (ui.Shortcut(Mods.Primary, Key.Q))
        {
            _lifecycle?.RequestFullExit();
        }
    }

    private void DrawTitleBar(Ui ui, AppThemePalette palette)
    {
        using (ui.TitleBar("vanadium-titlebar", default, new TitleBarOpts
        {
            Icon = Icons.Shield,
        }))
        {
            if (ui.IconButton(Icons.PanelLeft, new ButtonOpts
            {
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Ghost,
                Selected = _prefs.SidebarOpen,
                Tooltip = _prefs.SidebarOpen ? "Hide sidebar (Ctrl+B)" : "Show sidebar (Ctrl+B)",
            }))
            {
                _prefs.SidebarOpen = !_prefs.SidebarOpen;
                SavePreferences();
            }

            using (var addMenu = ui.Menu("Add", new MenuOpts
            {
                Icon = Icons.Plus,
                IconOnly = true,
                Variant = ButtonVariant.Ghost,
            }))
            {
                if (addMenu.Open)
                {
                    if (ui.MenuItem("Import from Clipboard", new MenuItemOpts { Icon = Icons.Clipboard, Shortcut = "Ctrl+V" }))
                    {
                        var clip = ui.GetClipboard();
                        if (!string.IsNullOrWhiteSpace(clip))
                        {
                            _ = _backend.ImportFromTextAsync(clip, _selectedSubId);
                        }
                    }

                    if (ui.MenuItem("New Server Profile...", new MenuItemOpts { Icon = Icons.Server }))
                    {
                        _serverEditor.Open(new ProfileItem
                        {
                            ConfigType = EConfigType.VLESS,
                            Port = 443,
                            Network = "raw",
                            StreamSecurity = "reality",
                            Subid = _selectedSubId ?? string.Empty,
                        });
                    }

                    if (ui.MenuItem("New Subscription...", new MenuItemOpts { Icon = Icons.Radio }))
                    {
                        _activeWorkspace = WorkspaceId.Subscriptions;
                        _subEditor.Open(new SubItem { Enabled = true });
                    }

                    ui.MenuSeparator();
                    if (ui.MenuItem("Ping All Servers", new MenuItemOpts { Icon = Icons.Zap, Shortcut = "Ctrl+P" }))
                    {
                        var visible = _serversWorkspace.FilterAndSort(this, _backend);
                        _ = _backend.RunPingAsync(visible.Select(s => s.IndexId).ToList(), realDelay: false);
                    }

                    if (ui.MenuItem("Speedtest Visible", new MenuItemOpts { Icon = Icons.Activity }))
                    {
                        var visible = _serversWorkspace.FilterAndSort(this, _backend);
                        _ = _backend.RunSpeedtestAsync(visible.Select(s => s.IndexId).ToList());
                    }

                    if (ui.MenuItem("Reload Core", new MenuItemOpts { Icon = Icons.RefreshCw, Shortcut = "Ctrl+R" }))
                    {
                        _ = _backend.ReloadCoreAsync();
                    }
                }
            }

            ui.Text("Vanadium", new TextOpts
            {
                Font = Font.Medium,
                Size = 13f,
                Color = Color.Foreground,
                NoWrap = true,
            });

            ui.Spacer();

            var autoFocusSearch = _focusSearchRequested;
            _focusSearchRequested = false;
            ui.Search("global-search", ref _searchQuery, new InputOpts
            {
                Placeholder = "Search servers, rules, settings... (Ctrl+F)",
                Size = ControlSize.Sm,
                Clearable = true,
                AutoFocus = autoFocusSearch,
                Width = Size.Px(310),
            });

            ui.Spacer();

            if (ui.Button("View", new ButtonOpts
            {
                Icon = Icons.SlidersHorizontal,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Ghost,
                Tooltip = "Layout & themes",
            }))
            {
                ui.PopoverToggle("view-options");
            }

            using (var pop = ui.Popover("view-options", new PopoverOpts { Width = 270, Pad = 14, Gap = 10 }))
            {
                if (pop.Open)
                {
                    ui.Text("SERVER LAYOUT", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                    var viewIdx = (int)_prefs.ServerViewMode;
                    if (ui.Segmented("view-mode", ViewModeLabels, ref viewIdx))
                    {
                        SetServerViewMode((ServerViewMode)viewIdx);
                    }

                    var drawer = _prefs.ShowBottomDrawer;
                    if (ui.Switch("Bottom quick log drawer", ref drawer))
                    {
                        _prefs.ShowBottomDrawer = drawer;
                        SavePreferences();
                    }

                    ui.Separator();
                    ui.Text("THEME PRESET", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                    foreach (var preset in ThemeEngine.Presets)
                    {
                        using (ui.Id(preset.Name))
                        {
                            var isCurrent = palette.Id == preset.Id;
                            if (ui.Button(preset.Name, new ButtonOpts
                            {
                                Variant = isCurrent ? ButtonVariant.Primary : ButtonVariant.Ghost,
                                Size = ControlSize.Sm,
                                FullWidth = true,
                                Icon = preset.Mode == CuiSharp.Theme.Dark ? Icons.Moon : Icons.Sun,
                            }))
                            {
                                SelectTheme(preset.Id);
                            }
                        }
                    }
                }
            }

            if (ui.IconButton(
                palette.Mode == CuiSharp.Theme.Dark ? Icons.Sun : Icons.Moon,
                new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Ghost,
                    Tooltip = palette.Mode == CuiSharp.Theme.Dark ? "Switch to Light Theme" : "Switch to Dark Theme",
                }))
            {
                ToggleLightDark();
            }

            if (ui.IconButton(Icons.Command, new ButtonOpts
            {
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Ghost,
                Tooltip = "Command Palette (Ctrl+K)",
            }))
            {
                _commandPaletteOpen = true;
            }
        }
    }

    private void DrawIconRail(Ui ui)
    {
        using (ui.Column(new Box
        {
            Id = "icon-rail",
            Width = Size.Px(46),
            Height = Size.Fill,
            PadY = 10,
            PadX = 6,
            Gap = 6,
            Align = Align.Center,
            Bg = Color.SurfaceMuted,
        }))
        {
            foreach (var item in NavItems)
            {
                if (item.Bottom)
                {
                    continue;
                }

                DrawRailButton(ui, item.Id, item.Label, item.Icon);
            }

            ui.Spacer();

            foreach (var item in NavItems)
            {
                if (!item.Bottom)
                {
                    continue;
                }

                DrawRailButton(ui, item.Id, item.Label, item.Icon);
            }
        }
    }

    private void DrawRailButton(Ui ui, WorkspaceId id, string label, string icon)
    {
        var active = _activeWorkspace == id;
        using (ui.Id($"rail-{id}"))
        {
            if (ui.IconButton(icon, new ButtonOpts
            {
                Size = ControlSize.Md,
                Variant = active ? ButtonVariant.Primary : ButtonVariant.Ghost,
                Selected = active,
                Tooltip = label,
            }))
            {
                _activeWorkspace = id;
            }
        }
    }

    private void DrawSecondarySidebar(Ui ui)
    {
        using (ui.Column(new Box
        {
            Id = "secondary-sidebar",
            Width = Size.Px(212),
            Height = Size.Fill,
            Pad = 10,
            Gap = 4,
            Bg = Color.SurfaceMuted,
        }))
        {
            switch (_activeWorkspace)
            {
                case WorkspaceId.Servers:
                    DrawServersSidebar(ui);
                    break;
                case WorkspaceId.Connections:
                    DrawConnectionsSidebar(ui);
                    break;
                case WorkspaceId.Routing:
                    DrawRoutingSidebar(ui);
                    break;
                case WorkspaceId.Settings:
                    DrawSettingsSidebar(ui);
                    break;
                case WorkspaceId.Subscriptions:
                    ui.Text("SUBSCRIPTIONS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                    ui.Gap(4);
                    ui.NavItem("All Feeds", new NavOpts { Icon = Icons.Radio, Badge = _backend.Subscriptions.Count.ToString(), Selected = true, Group = "sub-nav" });
                    ui.Text("Manage subscription links, auto-update intervals, and user agents.",
                        new TextOpts { Size = 12f, Color = Color.TextSecondary });
                    break;
                case WorkspaceId.Logs:
                    ui.Text("DIAGNOSTICS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                    ui.Gap(4);
                    ui.NavItem("Core & App Logs", new NavOpts { Icon = Icons.Terminal, Badge = _logsWorkspace.LineCount.ToString(), Selected = true, Group = "log-nav" });
                    ui.Text("Live output from Xray / sing-box and ServiceLib events.",
                        new TextOpts { Size = 12f, Color = Color.TextSecondary });
                    break;
                case WorkspaceId.Cores:
                    ui.Text("CORE RUNTIME", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                    ui.Gap(4);
                    ui.NavItem("Cores & Geo Data", new NavOpts { Icon = Icons.Cpu, Selected = true, Group = "core-nav" });
                    ui.Text("Inspect or download Xray, sing-box, GeoIP, and GeoSite databases.",
                        new TextOpts { Size = 12f, Color = Color.TextSecondary });
                    break;
            }
        }
    }

    private void DrawServersSidebar(Ui ui)
    {
        var servers = _backend.Servers;
        var allCount = servers.Count;
        var activeCount = servers.Count(s => s.IsActive);
        var fastCount = servers.Count(s => s.DelayMs is > 0 and <= 150);
        var untestedCount = servers.Count(s => s.DelayMs == 0);
        var failedCount = servers.Count(s => s.DelayMs < 0);

        ui.Text("STATUS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);

        DrawStatusNav(ui, ServerStatusFilter.All, "All Servers", Icons.Layers, allCount);
        DrawStatusNav(ui, ServerStatusFilter.Active, "Active Node", Icons.CircleDot, activeCount);
        DrawStatusNav(ui, ServerStatusFilter.Fast, "Fast (< 150 ms)", Icons.Zap, fastCount);
        DrawStatusNav(ui, ServerStatusFilter.Untested, "Untested", Icons.Circle, untestedCount);
        DrawStatusNav(ui, ServerStatusFilter.Failed, "Timeout / Failed", Icons.TriangleAlert, failedCount);

        ui.Gap(10);
        ui.Text("PROTOCOLS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);
        foreach (var proto in Protocols)
        {
            var target = proto == "All" ? null : proto;
            var selected = string.Equals(_selectedProtocolFilter, target, StringComparison.OrdinalIgnoreCase);
            using (ui.Id($"proto-{proto}"))
            {
                if (ui.NavItem(proto, new NavOpts { Icon = Icons.Globe, Selected = selected, Group = "proto-nav" }))
                {
                    _selectedProtocolFilter = target;
                }
            }
        }

        ui.Gap(10);
        ui.Text("SUBSCRIPTIONS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);
        if (ui.NavItem("All Groups", new NavOpts { Icon = Icons.Database, Badge = allCount.ToString(), Selected = _selectedSubId is null, Group = "sub-filter" }))
        {
            _selectedSubId = null;
        }

        foreach (var sub in _backend.Subscriptions)
        {
            using (ui.Id($"sub-{sub.Id}"))
            {
                var selected = string.Equals(_selectedSubId, sub.Id, StringComparison.Ordinal);
                if (ui.NavItem(sub.Remarks, new NavOpts
                {
                    Icon = sub.HasActiveServer ? Icons.CircleDot : Icons.Radio,
                    Badge = sub.ServerCount.ToString(),
                    Selected = selected,
                    Group = "sub-filter",
                }))
                {
                    _selectedSubId = sub.Id;
                }
            }
        }
    }

    private void DrawStatusNav(Ui ui, ServerStatusFilter filter, string label, string icon, int count)
    {
        using (ui.Id($"status-{filter}"))
        {
            if (ui.NavItem(label, new NavOpts
            {
                Icon = icon,
                Badge = count > 0 ? count.ToString() : null,
                Selected = _statusFilter == filter,
                Group = "status-nav",
            }))
            {
                _statusFilter = filter;
            }
        }
    }

    private void DrawConnectionsSidebar(Ui ui)
    {
        ui.Text("TRAFFIC", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);
        if (ui.NavItem("Live Connections", new NavOpts
        {
            Icon = Icons.Activity,
            Badge = _backend.Connections.Count.ToString(),
            Selected = _connectionsTabIndex == 0,
            Group = "conn-nav",
        }))
        {
            _connectionsTabIndex = 0;
        }

        if (ui.NavItem("Proxy Groups", new NavOpts
        {
            Icon = Icons.Layers,
            Badge = _backend.ProxyGroups.Count.ToString(),
            Selected = _connectionsTabIndex == 1,
            Group = "conn-nav",
        }))
        {
            _connectionsTabIndex = 1;
        }
    }

    private void DrawRoutingSidebar(Ui ui)
    {
        ui.Text("PIPELINE", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);
        if (ui.NavItem("Routing Rules", new NavOpts { Icon = Icons.GitBranch, Selected = _routingTabIndex == 0, Group = "route-nav" }))
        {
            _routingTabIndex = 0;
        }

        if (ui.NavItem("DNS Configuration", new NavOpts { Icon = Icons.Globe, Selected = _routingTabIndex == 1, Group = "route-nav" }))
        {
            _routingTabIndex = 1;
        }

        if (ui.NavItem("Full Config Templates", new NavOpts { Icon = Icons.Code, Selected = _routingTabIndex == 2, Group = "route-nav" }))
        {
            _routingTabIndex = 2;
        }
    }

    private void DrawSettingsSidebar(Ui ui)
    {
        ui.Text("SETTINGS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
        ui.Gap(2);

        for (var i = 0; i < SettingsSections.Length; i++)
        {
            using (ui.Id($"settings-nav-{i}"))
            {
                if (ui.NavItem(SettingsSections[i].Title, new NavOpts
                {
                    Icon = SettingsSections[i].Icon,
                    Selected = _settingsSectionIndex == i,
                    Group = "settings-nav",
                }))
                {
                    _settingsSectionIndex = i;
                }
            }
        }
    }

    private void DrawMainWorkspace(Ui ui)
    {
        if (_workspaceRenderers.TryGetValue(_activeWorkspace, out var renderer))
        {
            renderer(ui, this);
            return;
        }

        switch (_activeWorkspace)
        {
            case WorkspaceId.Servers:
                _serversWorkspace.Draw(ui, this, _backend, _logsWorkspace);
                break;
            case WorkspaceId.Connections:
                _connectionsWorkspace.Draw(ui, this, _backend);
                break;
            case WorkspaceId.Routing:
                _routingWorkspace.Draw(ui, this, _backend);
                break;
            case WorkspaceId.Subscriptions:
                _subscriptionsWorkspace.Draw(ui, this, _backend);
                break;
            case WorkspaceId.Logs:
                _logsWorkspace.Draw(ui);
                break;
            case WorkspaceId.Cores:
                _coresWorkspace.Draw(ui, this, _backend);
                break;
            case WorkspaceId.Settings:
                _settingsWorkspace.Draw(ui, this, _backend, () => _backupSheet.Open(_backend), OpenUpdates);
                break;
        }
    }

    private void DrawStatusFooter(Ui ui, AppThemePalette palette)
    {
        var speed = _backend.Speed;
        var downStr = TrafficFormat.FormatRate(speed.ProxyDownBps);
        var upStr = TrafficFormat.FormatRate(speed.ProxyUpBps);

        var routings = _backend.Routings;
        if (routings.Count > 0)
        {
            if (_cachedRoutingLabels.Length != routings.Count)
            {
                _cachedRoutingLabels = new string[routings.Count];
                _cachedRoutingIds = new string[routings.Count];
            }

            for (var i = 0; i < routings.Count; i++)
            {
                _cachedRoutingLabels[i] = routings[i].Remarks;
                _cachedRoutingIds[i] = routings[i].Id;
            }
        }
        else
        {
            _cachedRoutingLabels = DefaultRoutingLabels;
            _cachedRoutingIds = DefaultRoutingIds;
        }

        var routingIdx = Math.Max(0, Array.IndexOf(_cachedRoutingIds, speed.ActiveRoutingId));
        var sysProxyIdx = Math.Clamp((int)speed.SysProxyType, 0, SysProxyLabels.Length - 1);

        using (ui.Row(new Box
        {
            Id = "status-footer",
            Width = Size.Fill,
            Height = Size.Px(42),
            PadX = 12,
            PadY = 6,
            Gap = 8,
            Align = Align.Center,
            Bg = Color.Surface,
        }))
        {
            ui.Text($"↓ {downStr}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.TextSecondary, NoWrap = true });
            ui.Text($"↑ {upStr}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.TextSecondary, NoWrap = true });
            StatusBadges.SparkBar(ui, "footer-spark", speed.SparkSamples, width: 52f, height: 14f);

            ui.Text($"• {speed.InboundSummary}", new TextOpts { Size = 12f, Color = Color.TextMuted, NoWrap = true });

            ui.Spacer();

            if (speed.ActiveLatencyMs != 0)
            {
                StatusBadges.LatencyPill(ui, speed.ActiveLatencyMs);
            }

            using (ui.Box(new Box { MaxWidth = 240f, Clip = true }))
            {
                EmojiText.Draw(ui, speed.ActiveServerSummary, new TextOpts { Size = 12f, Color = Color.TextSecondary, NoWrap = true });
            }

            using (var style = ui.OverrideStyle())
            {
                style.ControlSm = 26f;
                style.ControlMd = 26f;
                style.RadiusControl = 6f;
                style.TextBody = 12f;

                if (ui.Button(speed.TunEnabled ? "TUN On" : "TUN Off", new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Icon = Icons.Shield,
                    Variant = speed.TunEnabled ? ButtonVariant.Primary : ButtonVariant.Outline,
                    Selected = speed.TunEnabled,
                    Tooltip = "Toggle TUN virtual adapter",
                }))
                {
                    _ = _backend.SetTunEnabledAsync(!speed.TunEnabled);
                }

                if (ui.Select("footer-proxy", SysProxyLabels, ref sysProxyIdx, new SelectOpts { Width = Size.Px(120) }))
                {
                    _ = _backend.SetSysProxyTypeAsync((ESysProxyType)sysProxyIdx);
                }

                if (ui.Select("footer-routing", _cachedRoutingLabels, ref routingIdx, new SelectOpts { Width = Size.Px(165) }))
                {
                    if ((uint)routingIdx < (uint)_cachedRoutingIds.Length && !string.IsNullOrEmpty(_cachedRoutingIds[routingIdx]))
                    {
                        _ = _backend.SelectRoutingAsync(_cachedRoutingIds[routingIdx]);
                    }
                }

                var versionLabel = string.IsNullOrEmpty(_availableUpdateVersion)
                    ? $"v{BuildIdentity.Current.Version}"
                    : $"Update v{_availableUpdateVersion}";

                if (ui.Button(versionLabel, new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = string.IsNullOrEmpty(_availableUpdateVersion) ? ButtonVariant.Ghost : ButtonVariant.Outline,
                    Icon = string.IsNullOrEmpty(_availableUpdateVersion) ? null : Icons.Sparkles,
                    Color = string.IsNullOrEmpty(_availableUpdateVersion) ? Color.TextMuted : palette.Accent,
                    Tooltip = "App version & updates",
                }))
                {
                    OpenUpdates();
                }
            }
        }
    }

    private void DrawCommandPalette(Ui ui)
    {
        var chosen = ui.CommandPalette(ref _commandPaletteOpen, PaletteCommands);
        switch (chosen)
        {
            case 0: _activeWorkspace = WorkspaceId.Servers; break;
            case 1: _activeWorkspace = WorkspaceId.Connections; break;
            case 2: _activeWorkspace = WorkspaceId.Routing; break;
            case 3: _activeWorkspace = WorkspaceId.Subscriptions; break;
            case 4: _activeWorkspace = WorkspaceId.Logs; break;
            case 5: _activeWorkspace = WorkspaceId.Cores; break;
            case 6: _activeWorkspace = WorkspaceId.Settings; break;
            case 7: SelectTheme(AppThemeId.FluxClean); break;
            case 8: SelectTheme(AppThemeId.CreamEmber); break;
            case 9: SelectTheme(AppThemeId.MistEmerald); break;
            case 10: SelectTheme(AppThemeId.OryxisEmerald); break;
            case 11: SelectTheme(AppThemeId.CarbonAmber); break;
            case 12: SelectTheme(AppThemeId.MidnightViolet); break;
            case 13:
                SetServerViewMode(_prefs.ServerViewMode == ServerViewMode.Table ? ServerViewMode.Cards : ServerViewMode.Table);
                break;
            case 14:
                _prefs.SidebarOpen = !_prefs.SidebarOpen;
                SavePreferences();
                break;
            case 15:
                _prefs.ShowBottomDrawer = !_prefs.ShowBottomDrawer;
                SavePreferences();
                break;
            case 16:
                _ = _backend.ReloadCoreAsync();
                break;
            case 17:
                var visible = _serversWorkspace.FilterAndSort(this, _backend);
                _ = _backend.RunPingAsync(visible.Select(s => s.IndexId).ToList(), realDelay: false);
                break;
            case 18:
                _backupSheet.Open(_backend);
                break;
            case 19:
                OpenUpdates();
                break;
            case 20:
                _lifecycle?.RequestFullExit();
                break;
        }
    }

    private sealed record PulseTick(long Sequence);

    private async Task PulseAsync(CancellationToken ct, Action<PulseTick> publish)
    {
        long tick = 0;
        while (!ct.IsCancellationRequested)
        {
            await _backend.WaitForUpdateAsync(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested)
            {
                break;
            }

            publish(new PulseTick(++tick));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _livePulse?.Dispose();
            _livePulse = null;
            _backend.EditServerRequested -= _serverEditor.Open;
            _backend.ShareQrRequested -= _qrShareDialog.Open;
            _backend.EditSubscriptionRequested -= _subEditor.Open;
            _backend.EditRoutingRuleRequested -= _ruleEditor.Open;
            _backend.EditRoutingProfileRequested -= _routingProfileEditor.Open;
            _backend.OpenUpdateSheetRequested -= OpenUpdates;
            _logsWorkspace.Dispose();
        }

        base.Dispose(disposing);
    }
}
