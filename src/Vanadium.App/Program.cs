using CuiSharp;
using ServiceLib.Manager;
using Vanadium.App.Bootstrap;
using Vanadium.App.Platform;
using Vanadium.App.Sheets;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Updates;

namespace Vanadium.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        using var singleInstance = new SingleInstanceGuard();
        using var lifecycle = new WindowLifecycleController();

        if (!singleInstance.TryAcquire(args, lifecycle.RequestShowFromTray))
        {
            return 0;
        }

        if (!AppManager.Instance.InitApp())
        {
            return 1;
        }

        var prefsStore = new UiPreferencesStore();
        var dialogBridge = new CuiWindowDialog();
        AppManager.Instance.WindowDialog = dialogBridge;
        AppManager.Instance.InitComponents();

        using var backend = new ServiceLibBackendBridge();
        _ = Task.Run(backend.InitializeAsync);

        using var shell = new AppShell(prefsStore, dialogBridge, lifecycle, backend);
        var updateService = new AppUpdateService();
        var updateSheet = new UpdateSheet(updateService);
        updateService.StatusChanged += status =>
        {
            shell.SetAvailableUpdateVersion(
                status.Phase is UpdatePhase.Available or UpdatePhase.ManualRequired
                    ? status.TargetVersion
                    : null);
        };
        shell.VersionPillClicked += () => updateSheet.Open(shell);
        shell.RegisterUpdateSheet((ui, s) => updateSheet.Draw(ui, s));

        if (args.Any(static a => string.Equals(a, "--after-update", StringComparison.Ordinal)))
        {
            shell.Toasts.Enqueue($"Updated to v{BuildIdentity.Current.Version}", Tone.Success);
        }

        if (shell.Preferences.AutoCheckUpdates)
        {
            _ = Task.Run(() => updateService.CheckForUpdatesAsync(
                shell.Preferences.UpdateChannel,
                shell.Preferences.SkippedUpdateVersion,
                userInitiated: false));
        }

        using ITrayService tray = OperatingSystem.IsWindows()
            ? new Win32TrayService()
            : new NullTrayService();

        tray.Initialize("Vanadium", false, shell.SysProxyMode, shell.TunEnabled);
        tray.ShowRequested += lifecycle.RequestShowFromTray;
        tray.ToggleWindowRequested += () =>
        {
            if (lifecycle.IsHiddenToTray)
            {
                lifecycle.RequestShowFromTray();
            }
            else
            {
                lifecycle.HideToTray();
            }
        };
        tray.SysProxySelected += mode => _ = backend.SetSysProxyTypeAsync(mode);
        tray.ToggleTunRequested += () => _ = backend.SetTunEnabledAsync(!backend.Speed.TunEnabled);
        tray.ReloadRequested += () => _ = backend.ReloadCoreAsync();
        tray.ExitRequested += lifecycle.RequestFullExit;

        shell.FrameRendered += () =>
            tray.UpdateState(
                $"Vanadium — {backend.Speed.ActiveServerSummary}",
                backend.Speed.ActiveLatencyMs > 0,
                backend.Speed.SysProxyType,
                backend.Speed.TunEnabled);

        var exitCode = 0;
        var isInitialLaunch = true;
        do
        {
            var initialPalette = ThemeEngine.ResolveActivePalette(shell.Preferences);
            var placement = lifecycle.GetStartupPlacement(1180, 760, 760, 500, centerOnScreen: isInitialLaunch);
            lifecycle.SetCenterOnAttach(isInitialLaunch);
            var options = new CuiAppOptions
            {
                Title = "Vanadium",
                Width = 1180,
                Height = 760,
                MinWidth = 760,
                MinHeight = 500,
                Theme = initialPalette.Mode,
                FollowSystemTheme = shell.Preferences.FollowSystemTheme,
                CustomTitleBar = true,
                Backdrop = shell.Preferences.BackdropMode,
                RuntimeBackdropSwitching = OperatingSystem.IsWindows(),
                Placement = placement,
                WindowCreated = lifecycle.AttachWindow,
                Closing = _ => lifecycle.HandleWindowClosing(shell.Preferences, tray.IsSupported),
                Closed = p =>
                {
                    shell.OnWindowClosed();
                    lifecycle.HandleWindowClosed(p, shell.Preferences, tray.IsSupported);
                },
            };

            exitCode = CuiApp.Run(options, shell);
            isInitialLaunch = false;
        }
        while (lifecycle.IsHiddenToTray && lifecycle.WaitForWakeOrExit());

        AppManager.Instance.AppExitAsync(false).GetAwaiter().GetResult();
        return exitCode;
    }
}
