using System.Diagnostics;

namespace Vanadium.Updater;

internal static class Program
{
    private static int Main(string[] args)
    {
        var parsed = ParseArgs(args);
        if (parsed.ContainsKey("help") || args.Length == 0)
        {
            Console.WriteLine("Vanadium.Updater --pid <pid> --source <dir> --target <dir> --exe <name> [--preserve guiConfigs,bin]");
            return 0;
        }

        if (parsed.TryGetValue("pid", out var pidStr) && int.TryParse(pidStr, out var pid) && pid > 0)
        {
            WaitForProcessExit(pid, TimeSpan.FromSeconds(30));
        }

        if (parsed.TryGetValue("installer", out var installerPath) && File.Exists(installerPath))
        {
            var installerArgs = parsed.GetValueOrDefault("args", string.Empty);
            Process.Start(new ProcessStartInfo(installerPath, installerArgs)
            {
                UseShellExecute = true,
            });
            return 0;
        }

        if (!parsed.TryGetValue("source", out var source) || !parsed.TryGetValue("target", out var target))
        {
            Console.Error.WriteLine("Missing --source or --target.");
            return 2;
        }

        var preserve = parsed.TryGetValue("preserve", out var preserveRaw)
            ? preserveRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : ["guiConfigs"];

        DirectorySwapper.Swap(source, target, preserve);
        CleanupTempSource(source, parsed.ContainsKey("cleanup"));

        if (parsed.TryGetValue("exe", out var exeName) && !string.IsNullOrWhiteSpace(exeName))
        {
            var exePath = Path.Combine(target, exeName);
            if (File.Exists(exePath))
            {
                if (!OperatingSystem.IsWindows())
                {
                    const UnixFileMode execBits = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                    File.SetUnixFileMode(exePath, File.GetUnixFileMode(exePath) | execBits);
                }

                Process.Start(new ProcessStartInfo(exePath, "--after-update")
                {
                    WorkingDirectory = target,
                    UseShellExecute = false,
                });
            }
        }

        return 0;
    }

    private static void CleanupTempSource(string source, bool forceCleanup)
    {
        try
        {
            var fullSource = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
            var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if ((forceCleanup || fullSource.StartsWith(tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                && Directory.Exists(fullSource))
            {
                Directory.Delete(fullSource, recursive: true);
            }
        }
        catch
        {
            // Non-fatal temp cleanup failure
        }
    }

    private static void WaitForProcessExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch
        {
            // Process already exited.
        }
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var key = token[2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                map[key] = args[++i];
            }
            else
            {
                map[key] = "true";
            }
        }

        return map;
    }
}
