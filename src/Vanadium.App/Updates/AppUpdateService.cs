using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Manager;
using Vanadium.App.Theme;

namespace Vanadium.App.Updates;

public sealed class AppUpdateService
{
    private const string DefaultReleasesEndpoint = "https://api.github.com/repos/black-baymax/vanadium/releases?per_page=15";

    private readonly BuildIdentity _identity;
    private readonly string _releasesApiUrl;

    public AppUpdateService(BuildIdentity? identity = null, string? releasesApiUrl = null)
    {
        _identity = identity ?? BuildIdentity.Current;
        _releasesApiUrl = string.IsNullOrWhiteSpace(releasesApiUrl) ? DefaultReleasesEndpoint : releasesApiUrl;
        Status = new UpdateStatus(UpdatePhase.Idle, _identity.Version);
    }

    public UpdateStatus Status { get; private set; }
    public event Action<UpdateStatus>? StatusChanged;

    public async Task<UpdateStatus> CheckForUpdatesAsync(
        UpdateChannelPreference channel,
        string? skippedVersion,
        bool userInitiated,
        CancellationToken ct = default)
    {
        SetStatus(new UpdateStatus(UpdatePhase.Checking, _identity.Version, DetailMessage: "Checking GitHub releases..."));

        try
        {
            var json = await FetchStringWithProxyFallbackAsync(_releasesApiUrl, ct);
            var releases = ParseReleasesJson(json);
            var includePre = channel == UpdateChannelPreference.PreRelease;

            var evaluated = EvaluateLatestRelease(_identity, releases, includePre, skippedVersion, userInitiated, IsInstallDirWritable());
            SetStatus(evaluated);
            return evaluated;
        }
        catch (Exception ex)
        {
            var failed = new UpdateStatus(
                UpdatePhase.Failed,
                _identity.Version,
                Failure: UpdateFailure.Network,
                DetailMessage: ex.Message);
            SetStatus(failed);
            return failed;
        }
    }

    public async Task<bool> DownloadVerifyAndLaunchUpdaterAsync(CancellationToken ct = default)
    {
        var currentStatus = Status;
        if (currentStatus.SelectedAsset is null)
        {
            return false;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), $"vanadium_upd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var asset = currentStatus.SelectedAsset;
            var payloadPath = Path.Combine(tempRoot, asset.Name);

            SetStatus(currentStatus with
            {
                Phase = UpdatePhase.Downloading,
                Progress = 0.05f,
                DetailMessage = $"Downloading {asset.Name}...",
            });

            await DownloadFileAsync(asset.DownloadUrl, payloadPath, p =>
            {
                SetStatus(Status with { Progress = p });
            }, ct);

            // Check SHA256SUMS.txt if present in release assets (required when available)
            SetStatus(Status with
            {
                Phase = UpdatePhase.Verifying,
                Progress = 0.92f,
                DetailMessage = "Verifying SHA-256 checksum...",
            });

            if ((currentStatus.ChecksumsAssetUrl is not null || currentStatus.ReleasePageUrl is not null) &&
                await TryVerifyAgainstReleaseChecksumsAsync(asset.Name, payloadPath, currentStatus, ct) == false)
            {
                SetStatus(currentStatus with
                {
                    Phase = UpdatePhase.Failed,
                    Failure = UpdateFailure.Verify,
                    DetailMessage = "SHA-256 verification failed. Update aborted.",
                });
                return false;
            }

            SetStatus(Status with
            {
                Phase = UpdatePhase.ReadyToInstall,
                Progress = 1.0f,
                DetailMessage = "Launching updater...",
            });

            return LaunchUpdaterProcess(payloadPath, tempRoot);
        }
        catch (Exception ex)
        {
            SetStatus(currentStatus with
            {
                Phase = UpdatePhase.Failed,
                Failure = UpdateFailure.Install,
                DetailMessage = ex.Message,
            });
            return false;
        }
    }

    public static UpdateStatus EvaluateLatestRelease(
        BuildIdentity identity,
        IReadOnlyList<ReleaseInfo> releases,
        bool includePreRelease,
        string? skippedVersion,
        bool userInitiated,
        bool isInstallLocationWritable)
    {
        if (!SemVer.TryParse(identity.Version, out var currentVer))
        {
            currentVer = new SemVer(0, 0, 0, "dev");
        }

        ReleaseInfo? bestRelease = null;
        SemVer bestVer = default;

        foreach (var rel in releases)
        {
            if (rel.IsPreRelease && !includePreRelease)
            {
                continue;
            }

            if (!SemVer.TryParse(rel.TagName, out var ver))
            {
                continue;
            }

            if (bestRelease is null || ver.CompareTo(bestVer) > 0)
            {
                bestRelease = rel;
                bestVer = ver;
            }
        }

        if (bestRelease is null || bestVer.CompareTo(currentVer) <= 0)
        {
            return new UpdateStatus(
                UpdatePhase.UpToDate,
                identity.Version,
                DetailMessage: $"v{identity.Version} is up to date.");
        }

        var targetVerStr = bestVer.ToString();
        if (!userInitiated && string.Equals(skippedVersion, targetVerStr, StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateStatus(
                UpdatePhase.UpToDate,
                identity.Version,
                DetailMessage: $"Skipped v{targetVerStr}.");
        }

        var manualReason = DetermineManualReason(identity, isInstallLocationWritable);
        var asset = ResolveAssetForIdentity(bestRelease, identity);
        var checksumsAsset = bestRelease.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));

        if (asset is null && manualReason == UpdateManualReason.None)
        {
            manualReason = UpdateManualReason.NoAsset;
        }

        if (manualReason != UpdateManualReason.None)
        {
            return new UpdateStatus(
                UpdatePhase.ManualRequired,
                identity.Version,
                TargetVersion: targetVerStr,
                ReleaseNotes: bestRelease.BodyMarkdown,
                ReleasePageUrl: bestRelease.HtmlUrl,
                SelectedAsset: asset,
                ManualReason: manualReason,
                DetailMessage: DescribeManualReason(manualReason, identity.InstallKind),
                ChecksumsAssetUrl: checksumsAsset?.DownloadUrl);
        }

        return new UpdateStatus(
            UpdatePhase.Available,
            identity.Version,
            TargetVersion: targetVerStr,
            ReleaseNotes: bestRelease.BodyMarkdown,
            ReleasePageUrl: bestRelease.HtmlUrl,
            SelectedAsset: asset,
            DetailMessage: $"v{targetVerStr} available ({asset!.Name}).",
            ChecksumsAssetUrl: checksumsAsset?.DownloadUrl);
    }

    public static UpdateManualReason DetermineManualReason(BuildIdentity identity, bool isInstallLocationWritable)
    {
        if (string.Equals(identity.InstallKind, "linux-deb", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(identity.InstallKind, "linux-appimage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(identity.InstallKind, "macos-dmg", StringComparison.OrdinalIgnoreCase))
        {
            return UpdateManualReason.ManagedPackage;
        }

        if (!isInstallLocationWritable)
        {
            return UpdateManualReason.ReadOnlyLocation;
        }

        return UpdateManualReason.None;
    }

    public static ReleaseAssetInfo? ResolveAssetForIdentity(ReleaseInfo release, BuildIdentity identity)
    {
        var osToken = identity.Rid switch
        {
            var r when r.StartsWith("win-", StringComparison.OrdinalIgnoreCase) => "windows",
            var r when r.StartsWith("linux-", StringComparison.OrdinalIgnoreCase) => "linux",
            var r when r.StartsWith("osx-", StringComparison.OrdinalIgnoreCase) => "macos",
            _ => "linux",
        };

        var archToken = identity.Rid.Contains("arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
        var variantToken = identity.IsFull ? "full" : "lite";

        var expectedFragment = (osToken, identity.InstallKind.ToLowerInvariant()) switch
        {
            ("windows", "windows-setup") => $"windows-{archToken}-{variantToken}-setup.exe",
            ("windows", _) => $"windows-{archToken}-{variantToken}-portable.zip",
            ("linux", "linux-deb") => $"linux-{archToken}-{variantToken}.deb",
            ("linux", "linux-appimage") => $"linux-{archToken}-{variantToken}.AppImage",
            ("linux", _) => $"linux-{archToken}-{variantToken}.tar.gz",
            ("macos", "macos-dmg") => $"macos-{archToken}-{variantToken}.dmg",
            ("macos", _) => $"macos-{archToken}-{variantToken}.tar.gz",
            _ => $"{osToken}-{archToken}-{variantToken}",
        };

        return release.Assets.FirstOrDefault(a =>
            a.Name.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content))
        {
            return map;
        }

        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var spaceIdx = line.IndexOfAny([' ', '\t']);
            if (spaceIdx <= 0 || spaceIdx >= line.Length - 1)
            {
                continue;
            }

            var hash = line[..spaceIdx].Trim();
            var fileName = line[(spaceIdx + 1)..].Trim().TrimStart('*');
            fileName = Path.GetFileName(fileName);
            if (hash.Length == 64 && !string.IsNullOrEmpty(fileName))
            {
                map[fileName] = hash.ToLowerInvariant();
            }
        }

        return map;
    }

    public static bool VerifyFileSha256(string filePath, string expectedHex)
    {
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedHex))
        {
            return false;
        }

        using var stream = File.OpenRead(filePath);
        var hashBytes = SHA256.HashData(stream);
        var actual = Convert.ToHexStringLower(hashBytes);
        return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<ReleaseInfo> ParseReleasesJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<ReleaseInfo>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean())
            {
                continue;
            }

            var tag = el.GetProperty("tag_name").GetString() ?? string.Empty;
            var name = el.TryGetProperty("name", out var np) ? np.GetString() ?? tag : tag;
            var body = el.TryGetProperty("body", out var bp) ? bp.GetString() ?? string.Empty : string.Empty;
            var pre = el.TryGetProperty("prerelease", out var pp) && pp.GetBoolean();
            var html = el.TryGetProperty("html_url", out var hp) ? hp.GetString() ?? string.Empty : string.Empty;

            var assets = new List<ReleaseAssetInfo>();
            if (el.TryGetProperty("assets", out var ap) && ap.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in ap.EnumerateArray())
                {
                    var aName = a.GetProperty("name").GetString() ?? string.Empty;
                    var aUrl = a.GetProperty("browser_download_url").GetString() ?? string.Empty;
                    var aSize = a.TryGetProperty("size", out var sp) ? sp.GetInt64() : 0L;
                    if (!string.IsNullOrEmpty(aName) && !string.IsNullOrEmpty(aUrl))
                    {
                        assets.Add(new ReleaseAssetInfo(aName, aUrl, aSize));
                    }
                }
            }

            list.Add(new ReleaseInfo(tag, name, body, pre, html, assets));
        }

        return list;
    }

    public static string DescribeManualReason(UpdateManualReason reason, string installKind) => reason switch
    {
        UpdateManualReason.ManagedPackage => $"Installed as managed package ({installKind}). Please update via your package manager or download the latest release.",
        UpdateManualReason.ReadOnlyLocation => "Application directory is read-only. Re-run elevated or install the latest release manually.",
        UpdateManualReason.NoAsset => "No matching release binary was found for this platform/variant.",
        UpdateManualReason.UnofficialBuild => "Development/unofficial build cannot auto-update.",
        _ => "Manual update required.",
    };

    private async Task<bool?> TryVerifyAgainstReleaseChecksumsAsync(string assetName, string payloadPath, UpdateStatus status, CancellationToken ct)
    {
        var hasExplicitChecksumsAsset = !string.IsNullOrWhiteSpace(status.ChecksumsAssetUrl);
        var checksumsUrl = hasExplicitChecksumsAsset
            ? status.ChecksumsAssetUrl
            : status.SelectedAsset?.DownloadUrl is { } url
                ? url[..(url.LastIndexOf('/') + 1)] + "SHA256SUMS.txt"
                : null;
        if (string.IsNullOrEmpty(checksumsUrl))
        {
            return hasExplicitChecksumsAsset ? false : null;
        }

        try
        {
            var text = await FetchStringWithProxyFallbackAsync(checksumsUrl, ct);
            var sums = ParseSha256Sums(text);
            if (!sums.TryGetValue(assetName, out var expectedHex))
            {
                return hasExplicitChecksumsAsset ? false : null;
            }

            return VerifyFileSha256(payloadPath, expectedHex);
        }
        catch
        {
            return hasExplicitChecksumsAsset ? false : null;
        }
    }

    private bool LaunchUpdaterProcess(string payloadPath, string tempRoot)
    {
        var targetDir = AppDomain.CurrentDomain.BaseDirectory;
        var updaterName = OperatingSystem.IsWindows() ? "Vanadium.Updater.exe" : "Vanadium.Updater";
        var updaterPath = Path.Combine(targetDir, updaterName);
        if (!File.Exists(updaterPath))
        {
            return false;
        }

        var tempUpdater = Path.Combine(tempRoot, updaterName);
        File.Copy(updaterPath, tempUpdater, overwrite: true);
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode execBits = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            File.SetUnixFileMode(tempUpdater, File.GetUnixFileMode(tempUpdater) | execBits);
        }

        if (payloadPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(tempUpdater)
            {
                ArgumentList =
                {
                    "--pid", Environment.ProcessId.ToString(),
                    "--installer", payloadPath,
                    "--args", "/VERYSILENT /SUPPRESSMSGBOXES /RESTARTAPPLICATIONS",
                },
                UseShellExecute = false,
            });
            return true;
        }

        var stageDir = Path.Combine(tempRoot, "stage");
        Directory.CreateDirectory(stageDir);

        if (payloadPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(payloadPath, stageDir, overwriteFiles: true);
        }
        else if (payloadPath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            using var fileStream = File.OpenRead(payloadPath);
            using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);
            System.Formats.Tar.TarFile.ExtractToDirectory(
                gzipStream,
                stageDir,
                overwriteFiles: true);
        }

        // Flatten single nested root directory if archive wraps contents
        var subDirs = Directory.GetDirectories(stageDir);
        var files = Directory.GetFiles(stageDir);
        var swapSource = (files.Length == 0 && subDirs.Length == 1) ? subDirs[0] : stageDir;

        var exeName = OperatingSystem.IsWindows() ? "Vanadium.exe" : "Vanadium";
        var preserve = _identity.IsFull ? "guiConfigs" : "guiConfigs,bin";

        Process.Start(new ProcessStartInfo(tempUpdater)
        {
            ArgumentList =
            {
                "--pid", Environment.ProcessId.ToString(),
                "--source", swapSource,
                "--target", targetDir,
                "--exe", exeName,
                "--preserve", preserve,
            },
            UseShellExecute = false,
        });

        return true;
    }

    private static bool IsInstallDirWritable()
    {
        try
        {
            var probe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $".write_probe_{Guid.NewGuid():N}");
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> FetchStringWithProxyFallbackAsync(string url, CancellationToken ct)
    {
        try
        {
            var socksPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            if (socksPort > 0)
            {
                using var proxyClient = CreateClient(new WebProxy($"socks5://127.0.0.1:{socksPort}"));
                proxyClient.Timeout = TimeSpan.FromSeconds(10);
                return await proxyClient.GetStringAsync(url, ct);
            }
        }
        catch
        {
            // Fall back to direct connection
        }

        using var direct = CreateClient(null);
        direct.Timeout = TimeSpan.FromSeconds(15);
        return await direct.GetStringAsync(url, ct);
    }

    private static async Task DownloadFileAsync(string url, string destination, Action<float> onProgress, CancellationToken ct)
    {
        using var client = CreateClient(null);
        client.Timeout = TimeSpan.FromMinutes(5);
        using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(destination);

        var buffer = new byte[64 * 1024];
        long readTotal = 0;
        while (true)
        {
            var read = await input.ReadAsync(buffer, ct);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0)
            {
                onProgress(Math.Clamp(0.05f + (0.85f * readTotal / total), 0.05f, 0.90f));
            }
        }
    }

    private static HttpClient CreateClient(IWebProxy? proxy)
    {
        var handler = new SocketsHttpHandler();
        if (proxy is not null)
        {
            handler.Proxy = proxy;
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Vanadium", BuildIdentity.Current.Version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private void SetStatus(UpdateStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }
}
