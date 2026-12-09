using ServiceLib;
using ServiceLib.Common;

namespace Vanadium.App.Platform;

public sealed class SingleInstanceGuard : IDisposable
{
    private EventWaitHandle? _winEvent;
    private Mutex? _unixMutex;
    private RegisteredWaitHandle? _waitRegistration;
    private bool _disposed;

    public bool TryAcquire(string[] args, Action onSecondInstanceSignaled)
    {
        if (OperatingSystem.IsWindows())
        {
            var exePathKey = Utils.GetMd5(Utils.GetExePath());
            var rebootAs = args.Any(static a => string.Equals(a, Global.RebootAs, StringComparison.Ordinal));
            var afterUpdate = args.Any(static a => string.Equals(a, "--after-update", StringComparison.Ordinal));

            _winEvent = new EventWaitHandle(false, EventResetMode.AutoReset, exePathKey, out var createdNew);
            if (!rebootAs && !afterUpdate && !createdNew)
            {
                _winEvent.Set();
                return false;
            }

            _waitRegistration = ThreadPool.RegisterWaitForSingleObject(
                _winEvent,
                (_, _) => onSecondInstanceSignaled(),
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
            return true;
        }

        _unixMutex = new Mutex(true, "Vanadium.SingleInstance", out var onlyOne);
        if (!onlyOne)
        {
            return false;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _waitRegistration?.Unregister(null);
        _winEvent?.Dispose();
        if (_unixMutex is not null)
        {
            try
            {
                _unixMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if not owned
            }

            _unixMutex.Dispose();
        }
    }
}
