using ServiceLib.Enums;

namespace Vanadium.App.Platform;

public interface ITrayService : IDisposable
{
    bool IsSupported { get; }
    void Initialize(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun);
    void UpdateState(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun);

    event Action? ShowRequested;
    event Action? ToggleWindowRequested;
    event Action<ESysProxyType>? SysProxySelected;
    event Action? ToggleTunRequested;
    event Action? ReloadRequested;
    event Action? ExitRequested;
}

public sealed class NullTrayService : ITrayService
{
    public bool IsSupported => false;

    public event Action? ShowRequested;
    public event Action? ToggleWindowRequested;
    public event Action<ESysProxyType>? SysProxySelected;
    public event Action? ToggleTunRequested;
    public event Action? ReloadRequested;
    public event Action? ExitRequested;

    public void Initialize(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun) { }
    public void UpdateState(string tooltip, bool isConnected, ESysProxyType sysProxyType, bool enableTun) { }
    public void Dispose() { }

    // Keep unused event compiler warning silent across platforms
    internal void RaiseShow() => ShowRequested?.Invoke();
    internal void RaiseToggleWindow() => ToggleWindowRequested?.Invoke();
    internal void RaiseSysProxy(ESysProxyType mode) => SysProxySelected?.Invoke(mode);
    internal void RaiseToggleTun() => ToggleTunRequested?.Invoke();
    internal void RaiseReload() => ReloadRequested?.Invoke();
    internal void RaiseExit() => ExitRequested?.Invoke();
}
