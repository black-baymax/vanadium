using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServiceLib.Enums;

namespace Vanadium.App.Platform;

[SupportedOSPlatform("windows")]
public sealed class Win32TrayService : ITrayService
{
    private const uint WmUser = 0x0400;
    private const uint WmTrayCallback = WmUser + 42;
    private const uint WmAppUpdateState = WmUser + 43;
    private const uint WmAppExitThread = WmUser + 44;

    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmNonotify = 0x0080;
    private const uint TpmReturncmd = 0x0100;

    private const int CmdShow = 1001;
    private const int CmdReload = 1002;
    private const int CmdTun = 1003;
    private const int CmdProxyClear = 1010;
    private const int CmdProxySet = 1011;
    private const int CmdProxyNothing = 1012;
    private const int CmdProxyPac = 1013;
    private const int CmdExit = 1099;

    private readonly Lock _lock = new();
    private Thread? _thread;
    private nint _hwnd;
    private nint _hIcon;
    private WndProcDelegate? _wndProcKeepAlive;
    private string _tooltip = "Vanadium";
    private ESysProxyType _sysProxyType = ESysProxyType.ForcedClear;
    private bool _enableTun;
    private bool _suppressNextLeftUp;
    private bool _disposed;

    public bool IsSupported => true;

    public event Action? ShowRequested;
    public event Action? ToggleWindowRequested;
    public event Action<ESysProxyType>? SysProxySelected;
    public event Action? ToggleTunRequested;
    public event Action? ReloadRequested;
    public event Action? ExitRequested;

    public void Initialize(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun)
    {
        lock (_lock)
        {
            if (_thread is not null || _disposed)
            {
                return;
            }

            _tooltip = TruncateTip(tooltip);
            _sysProxyType = sysProxyType;
            _enableTun = enableTun;

            using var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() => RunMessageLoop(ready))
            {
                IsBackground = true,
                Name = "Vanadium.Win32Tray",
            };
            _thread.Start();
            ready.Wait(TimeSpan.FromSeconds(2));
        }
    }

    public void UpdateState(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun)
    {
        lock (_lock)
        {
            _tooltip = TruncateTip(tooltip);
            _sysProxyType = sysProxyType;
            _enableTun = enableTun;
            if (_hwnd != 0)
            {
                PostMessage(_hwnd, WmAppUpdateState, 0, 0);
            }
        }
    }

    public void Dispose()
    {
        Thread? threadToJoin;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_hwnd != 0)
            {
                PostMessage(_hwnd, WmAppExitThread, 0, 0);
            }

            threadToJoin = _thread;
            _thread = null;
        }

        threadToJoin?.Join(TimeSpan.FromSeconds(2));
    }

    private void RunMessageLoop(ManualResetEventSlim ready)
    {
        var className = $"Vanadium_Tray_{Environment.ProcessId}";
        var hInstance = GetModuleHandle(null);
        _wndProcKeepAlive = WndProc;

        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
            hInstance = hInstance,
            lpszClassName = className,
        };

        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, className, "Vanadium Tray", 0, 0, 0, 0, 0, new nint(-3) /* HWND_MESSAGE */, 0, hInstance, 0);

        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exePath))
        {
            _hIcon = ExtractIcon(hInstance, exePath, 0);
        }

        if (_hIcon == 0)
        {
            _hIcon = LoadIcon(0, new nint(32512)); // IDI_APPLICATION
        }

        AddOrModifyTrayIcon(NimAdd);
        ready.Set();

        while (GetMessage(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        DeleteTrayIcon();
        if (_hwnd != 0)
        {
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }

        UnregisterClass(className, hInstance);
    }

    private nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == WmTrayCallback)
        {
            var mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                _suppressNextLeftUp = true;
                ShowRequested?.Invoke();
            }
            else if (mouseMsg == WmLButtonUp)
            {
                if (_suppressNextLeftUp)
                {
                    _suppressNextLeftUp = false;
                }
                else
                {
                    ToggleWindowRequested?.Invoke();
                }
            }
            else if (mouseMsg is WmRButtonUp or WmContextMenu)
            {
                ShowContextMenu(hwnd);
            }

            return 0;
        }

        if (msg == WmAppUpdateState)
        {
            AddOrModifyTrayIcon(NimModify);
            return 0;
        }

        if (msg == WmAppExitThread)
        {
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowContextMenu(nint hwnd)
    {
        var menu = CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }

        try
        {
            AppendMenu(menu, MfString, CmdShow, "Open Vanadium");
            AppendMenu(menu, MfSeparator, 0, string.Empty);

            ESysProxyType proxy;
            bool tun;
            lock (_lock)
            {
                proxy = _sysProxyType;
                tun = _enableTun;
            }

            AppendMenu(menu, MfString | (proxy == ESysProxyType.ForcedClear ? MfChecked : 0), CmdProxyClear, "Clear System Proxy");
            AppendMenu(menu, MfString | (proxy == ESysProxyType.ForcedChange ? MfChecked : 0), CmdProxySet, "Set System Proxy");
            AppendMenu(menu, MfString | (proxy == ESysProxyType.Unchanged ? MfChecked : 0), CmdProxyNothing, "Keep System Proxy");
            AppendMenu(menu, MfString | (proxy == ESysProxyType.Pac ? MfChecked : 0), CmdProxyPac, "PAC Mode");
            AppendMenu(menu, MfSeparator, 0, string.Empty);
            AppendMenu(menu, MfString | (tun ? MfChecked : 0), CmdTun, "Enable TUN");
            AppendMenu(menu, MfString, CmdReload, "Reload Core");
            AppendMenu(menu, MfSeparator, 0, string.Empty);
            AppendMenu(menu, MfString, CmdExit, "Exit");

            GetCursorPos(out var pt);
            SetForegroundWindow(hwnd);
            var cmd = TrackPopupMenuEx(menu, TpmRightButton | TpmReturncmd | TpmNonotify, pt.X, pt.Y, hwnd, 0);

            switch (cmd)
            {
                case CmdShow:
                    ShowRequested?.Invoke();
                    break;
                case CmdProxyClear:
                    SysProxySelected?.Invoke(ESysProxyType.ForcedClear);
                    break;
                case CmdProxySet:
                    SysProxySelected?.Invoke(ESysProxyType.ForcedChange);
                    break;
                case CmdProxyNothing:
                    SysProxySelected?.Invoke(ESysProxyType.Unchanged);
                    break;
                case CmdProxyPac:
                    SysProxySelected?.Invoke(ESysProxyType.Pac);
                    break;
                case CmdTun:
                    ToggleTunRequested?.Invoke();
                    break;
                case CmdReload:
                    ReloadRequested?.Invoke();
                    break;
                case CmdExit:
                    ExitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void AddOrModifyTrayIcon(uint action)
    {
        if (_hwnd == 0)
        {
            return;
        }

        string tip;
        lock (_lock)
        {
            tip = _tooltip;
        }

        var nid = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayCallback,
            hIcon = _hIcon,
            szTip = tip,
        };

        Shell_NotifyIcon(action, ref nid);
    }

    private void DeleteTrayIcon()
    {
        if (_hwnd == 0)
        {
            return;
        }

        var nid = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
        };

        Shell_NotifyIcon(NimDelete, ref nid);
    }

    private static string TruncateTip(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Vanadium";
        }

        return value.Length <= 120 ? value : value[..120];
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public Point pt;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string lpClassName, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern nint LoadIcon(nint hInstance, nint lpIconName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ExtractIcon(nint hInst, string lpszExeFileName, uint nIconIndex);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint hMenu, uint uFlags, nuint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);
}
