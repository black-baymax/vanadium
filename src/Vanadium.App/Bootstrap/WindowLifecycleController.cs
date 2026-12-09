using CuiSharp;
using CuiSharp.Hosting;
using ServiceLib.Common;
using Vanadium.App.Theme;

namespace Vanadium.App.Bootstrap;

public sealed class WindowLifecycleController : IDisposable
{
    private readonly WindowPlacementStore _placementStore;
    private readonly AutoResetEvent _wakeSignal = new(false);
    private volatile bool _exitRequested;
    private volatile bool _hiddenToTray;
    private volatile bool _showRequested;
    private volatile bool _centerNextWindow;
    private volatile CuiWindow? _activeWindow;

    public WindowLifecycleController(string? placementFile = null)
    {
        var path = string.IsNullOrWhiteSpace(placementFile)
            ? Utils.GetConfigPath("vanadium_window.txt")
            : placementFile;
        _placementStore = new WindowPlacementStore(path);
    }

    public WindowPlacement? SavedPlacement => _placementStore.Placement;
    public Action<WindowPlacement?> OnClosed => _placementStore.Closed;
    public bool IsExitRequested => _exitRequested;
    public bool IsHiddenToTray => _hiddenToTray;
    public CuiWindow? ActiveWindow => _activeWindow;

    public void SetCenterOnAttach(bool center) => _centerNextWindow = center;

    public static WindowPlacement ComputeCenteredPlacement(
        ScreenRectangle workArea,
        float dpiScale,
        int width,
        int height,
        WindowState state = WindowState.Normal)
    {
        var scale = dpiScale > 0f ? dpiScale : 1f;
        var pixelW = (int)MathF.Round(width * scale);
        var pixelH = (int)MathF.Round(height * scale);
        var x = workArea.X + Math.Max(0, (workArea.Width - pixelW) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - pixelH) / 2);
        return new WindowPlacement
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
            State = state,
            HasPosition = true,
        };
    }

    public WindowPlacement? GetStartupPlacement(
        int defaultWidth,
        int defaultHeight,
        int minWidth,
        int minHeight,
        bool centerOnScreen)
    {
        var saved = _placementStore.Placement;
        var w = saved is { Width: > 0 } ? Math.Max(minWidth, saved.Value.Width) : defaultWidth;
        var h = saved is { Height: > 0 } ? Math.Max(minHeight, saved.Value.Height) : defaultHeight;
        var state = saved?.State ?? WindowState.Normal;

        if (centerOnScreen && Monitors.IsSupported)
        {
            var all = Monitors.All();
            var primary = all.FirstOrDefault(m => m.IsPrimary) ?? all.FirstOrDefault();
            if (primary is not null)
            {
                return ComputeCenteredPlacement(primary.WorkArea, primary.DpiScale, w, h, state);
            }
        }

        return saved;
    }

    public void CenterWindowIfSupported(CuiWindow window)
    {
        if (!Monitors.IsSupported || window.IsMaximized)
        {
            return;
        }

        var monitor = window.Monitor ?? Monitors.All().FirstOrDefault(m => m.IsPrimary) ?? Monitors.All().FirstOrDefault();
        if (monitor is null)
        {
            return;
        }

        var (pxW, pxH) = window.PixelSize;
        if (pxW <= 0 || pxH <= 0)
        {
            return;
        }

        var workArea = monitor.WorkArea;
        var x = workArea.X + Math.Max(0, (workArea.Width - pxW) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - pxH) / 2);
        window.SetPosition(x, y);
    }

    public void AttachWindow(CuiWindow window)
    {
        _activeWindow = window;
        _hiddenToTray = false;
        if (_centerNextWindow)
        {
            _centerNextWindow = false;
            CenterWindowIfSupported(window);
        }
    }

    public void DetachWindow()
    {
        _activeWindow = null;
    }

    public void ObserveFrame(Ui ui)
    {
        _placementStore.Observe(ui);
    }

    public bool HandleWindowClosing(UiPreferences prefs, bool traySupported = true)
    {
        if (_exitRequested || !traySupported || !prefs.CloseToTray)
        {
            return true;
        }

        _hiddenToTray = true;
        return true;
    }

    public void HandleWindowClosed(WindowPlacement? placement, UiPreferences prefs, bool traySupported = true)
    {
        _placementStore.Closed(placement);
        _activeWindow = null;

        if (_exitRequested)
        {
            _hiddenToTray = false;
            return;
        }

        if (traySupported && prefs.CloseToTray)
        {
            _hiddenToTray = true;
        }
    }

    public void RequestShowFromTray()
    {
        _showRequested = true;
        _hiddenToTray = false;
        _wakeSignal.Set();
    }

    public void HideToTray()
    {
        _hiddenToTray = true;
        var win = _activeWindow;
        if (win is not null)
        {
            win.RequestClose();
        }
    }

    public void RequestFullExit()
    {
        _exitRequested = true;
        _hiddenToTray = false;
        _wakeSignal.Set();
        var win = _activeWindow;
        if (win is not null)
        {
            win.RequestClose();
        }
    }

    public bool WaitForWakeOrExit()
    {
        while (!_exitRequested)
        {
            if (_showRequested)
            {
                _showRequested = false;
                return true;
            }

            _wakeSignal.WaitOne(250);
        }

        return false;
    }

    public void Dispose()
    {
        _exitRequested = true;
        _wakeSignal.Set();
        _wakeSignal.Dispose();
    }
}
