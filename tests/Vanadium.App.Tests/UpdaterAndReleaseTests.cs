using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using CuiSharp.Testing;
using Vanadium.App.Sheets;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Updates;
using Vanadium.Updater;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class UpdaterAndReleaseTests
{
    [Fact]
    public void SemVer_ParsesFormatsAndOrdersPreReleasesCorrectly()
    {
        Assert.True(SemVer.TryParse("v1.2.3", out var v123));
        Assert.Equal(new SemVer(1, 2, 3), v123);

        Assert.True(SemVer.TryParse("1.2.3+sha.abcdef12", out var vMeta));
        Assert.Equal(v123, vMeta);

        Assert.True(SemVer.TryParse("2.4", out var v240));
        Assert.Equal(new SemVer(2, 4, 0), v240);

        Assert.False(SemVer.TryParse("", out _));
        Assert.False(SemVer.TryParse("invalid", out _));
        Assert.False(SemVer.TryParse("1", out _));
        Assert.False(SemVer.TryParse("1.2.3.4", out _));

        string[] unsorted =
        [
            "1.0.0",
            "1.0.0-alpha",
            "1.0.0-rc.2",
            "0.9.9",
            "1.0.0-beta.10",
            "1.0.0-beta.2",
            "1.0.0-rc.1",
        ];

        var sorted = unsorted
            .Select(s =>
            {
                Assert.True(SemVer.TryParse(s, out var sv));
                return sv;
            })
            .OrderBy(static sv => sv)
            .Select(static sv => sv.ToString())
            .ToArray();

        string[] expected =
        [
            "0.9.9",
            "1.0.0-alpha",
            "1.0.0-beta.2",
            "1.0.0-beta.10",
            "1.0.0-rc.1",
            "1.0.0-rc.2",
            "1.0.0",
        ];

        Assert.Equal(expected, sorted);
    }

    [Theory]
    [InlineData("win-x64", "full", "portable", "Vanadium-1.2.0-windows-x64-full-portable.zip")]
    [InlineData("win-x64", "lite", "portable", "Vanadium-1.2.0-windows-x64-lite-portable.zip")]
    [InlineData("win-x64", "full", "windows-setup", "Vanadium-1.2.0-windows-x64-full-setup.exe")]
    [InlineData("win-x64", "lite", "windows-setup", "Vanadium-1.2.0-windows-x64-lite-setup.exe")]
    [InlineData("win-arm64", "full", "portable", "Vanadium-1.2.0-windows-arm64-full-portable.zip")]
    [InlineData("win-arm64", "lite", "windows-setup", "Vanadium-1.2.0-windows-arm64-lite-setup.exe")]
    [InlineData("linux-x64", "full", "portable", "Vanadium-1.2.0-linux-x64-full.tar.gz")]
    [InlineData("linux-x64", "lite", "portable", "Vanadium-1.2.0-linux-x64-lite.tar.gz")]
    [InlineData("linux-x64", "full", "linux-deb", "Vanadium-1.2.0-linux-x64-full.deb")]
    [InlineData("linux-x64", "lite", "linux-appimage", "Vanadium-1.2.0-linux-x64-lite.AppImage")]
    [InlineData("linux-arm64", "full", "portable", "Vanadium-1.2.0-linux-arm64-full.tar.gz")]
    [InlineData("linux-arm64", "full", "linux-deb", "Vanadium-1.2.0-linux-arm64-full.deb")]
    [InlineData("linux-arm64", "lite", "linux-appimage", "Vanadium-1.2.0-linux-arm64-lite.AppImage")]
    [InlineData("osx-arm64", "full", "portable", "Vanadium-1.2.0-macos-arm64-full.tar.gz")]
    [InlineData("osx-arm64", "lite", "portable", "Vanadium-1.2.0-macos-arm64-lite.tar.gz")]
    [InlineData("osx-arm64", "full", "macos-dmg", "Vanadium-1.2.0-macos-arm64-full.dmg")]
    [InlineData("osx-arm64", "lite", "macos-dmg", "Vanadium-1.2.0-macos-arm64-lite.dmg")]
    public void ResolveAssetForIdentity_MatchesAllRidsVariantsAndInstallKinds(
        string rid,
        string variant,
        string installKind,
        string expectedAssetName)
    {
        var release = CreateFullReleaseInfo("v1.2.0");
        var identity = new BuildIdentity("1.0.0", "deadbeef", "2026-12-08T00:00:00Z", rid, variant, installKind, true);

        var selected = AppUpdateService.ResolveAssetForIdentity(release, identity);

        Assert.NotNull(selected);
        Assert.Equal(expectedAssetName, selected.Name);
    }

    [Fact]
    public void EvaluateLatestRelease_EnforcesChannelsSkipReadOnlyAndChecksums()
    {
        var stableRelease = CreateFullReleaseInfo("v1.1.0", isPreRelease: false);
        var preRelease = CreateFullReleaseInfo("v1.2.0-rc.1", isPreRelease: true);
        IReadOnlyList<ReleaseInfo> releases = [preRelease, stableRelease];

        var portableLinux = new BuildIdentity("1.0.0", "deadbeef", "2026-12-08", "linux-x64", "full", "portable", true);

        // Stable ignores pre-release
        var stableEval = AppUpdateService.EvaluateLatestRelease(portableLinux, releases, includePreRelease: false, null, false, true);
        Assert.Equal(UpdatePhase.Available, stableEval.Phase);
        Assert.Equal("1.1.0", stableEval.TargetVersion);
        Assert.Equal("Vanadium-1.1.0-linux-x64-full.tar.gz", stableEval.SelectedAsset?.Name);
        Assert.EndsWith("/SHA256SUMS.txt", stableEval.ChecksumsAssetUrl);

        // PreRelease picks 1.2.0-rc.1
        var preEval = AppUpdateService.EvaluateLatestRelease(portableLinux, releases, includePreRelease: true, null, false, true);
        Assert.Equal(UpdatePhase.Available, preEval.Phase);
        Assert.Equal("1.2.0-rc.1", preEval.TargetVersion);

        // Skipped version suppresses background notification, but allows user-initiated check
        var skippedAuto = AppUpdateService.EvaluateLatestRelease(portableLinux, releases, false, "1.1.0", userInitiated: false, true);
        Assert.Equal(UpdatePhase.UpToDate, skippedAuto.Phase);

        var skippedManual = AppUpdateService.EvaluateLatestRelease(portableLinux, releases, false, "1.1.0", userInitiated: true, true);
        Assert.Equal(UpdatePhase.Available, skippedManual.Phase);

        // Managed packages require manual update
        foreach (var kind in new[] { "linux-deb", "linux-appimage", "macos-dmg" })
        {
            var managedId = portableLinux with { Rid = kind.StartsWith("macos") ? "osx-arm64" : "linux-x64", InstallKind = kind };
            var managedEval = AppUpdateService.EvaluateLatestRelease(managedId, releases, false, null, true, true);
            Assert.Equal(UpdatePhase.ManualRequired, managedEval.Phase);
            Assert.Equal(UpdateManualReason.ManagedPackage, managedEval.ManualReason);
        }

        // Read-only install directory requires manual update
        var readOnlyEval = AppUpdateService.EvaluateLatestRelease(portableLinux, releases, false, null, true, isInstallLocationWritable: false);
        Assert.Equal(UpdatePhase.ManualRequired, readOnlyEval.Phase);
        Assert.Equal(UpdateManualReason.ReadOnlyLocation, readOnlyEval.ManualReason);
    }

    [Fact]
    public void Sha256Sums_ParsesAndVerifiesFileIntegrity()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p5_sha_");
        try
        {
            var payloadPath = Path.Combine(tempDir.FullName, "Vanadium-1.0.0-linux-x64-lite.tar.gz");
            File.WriteAllBytes(payloadPath, "vanadium-release-payload-bytes"u8.ToArray());

            var expectedHex = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(payloadPath)));
            var sumsText = $"""
                {expectedHex} *./Vanadium-1.0.0-linux-x64-lite.tar.gz
                0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  other-file.zip
                malformed line
                """;

            var parsed = AppUpdateService.ParseSha256Sums(sumsText);
            Assert.Equal(2, parsed.Count);
            Assert.Equal(expectedHex, parsed["Vanadium-1.0.0-linux-x64-lite.tar.gz"]);
            Assert.True(AppUpdateService.VerifyFileSha256(payloadPath, expectedHex));

            // Tamper with payload
            File.WriteAllBytes(payloadPath, "tampered-release-payload-bytes"u8.ToArray());
            Assert.False(AppUpdateService.VerifyFileSha256(payloadPath, expectedHex));
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public async Task UpdateSheet_RendersHeadlesslyWithAppUpdateService()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p5_ui_");
        using var server = new LoopbackJsonServer("[]");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            var identity = new BuildIdentity("1.0.0", "abc12345", "2026-12-08T00:00:00Z", "linux-x64", "lite", "portable", true);
            var updateService = new AppUpdateService(identity, server.Url);
            var updateSheet = new UpdateSheet(updateService);

            using var shell = new AppShell(prefs, backend: bridge);
            shell.VersionPillClicked += () => updateSheet.Open(shell);
            shell.RegisterUpdateSheet((ui, s) => updateSheet.Draw(ui, s));

            await updateService.CheckForUpdatesAsync(UpdateChannelPreference.Stable, null, userInitiated: true);

            using var app = TestApp.Start(shell, 1280, 800);
            shell.OpenUpdates();
            app.Settle();

            Assert.Empty(app.Faults);
            Assert.True(updateSheet.IsOpen);
            Assert.True(app.TryFind("Software Update", out _));
            Assert.NotNull(app.FindButton("Check Now"));

            // Also verify sheet rendering when an update is available and Skip Version closes & persists preference
            const string releaseJson = """
                [{
                  "tag_name": "v1.5.0",
                  "name": "Vanadium v1.5.0",
                  "body": "## Highlights\n- Improved core switching",
                  "prerelease": false,
                  "draft": false,
                  "html_url": "https://github.com/black-baymax/vanadium/releases/tag/v1.5.0",
                  "assets": [
                    {
                      "name": "Vanadium-1.5.0-linux-x64-lite.tar.gz",
                      "browser_download_url": "http://127.0.0.1/Vanadium-1.5.0-linux-x64-lite.tar.gz",
                      "size": 1048576
                    }
                  ]
                }]
                """;
            using var availServer = new LoopbackJsonServer(releaseJson);
            var availService = new AppUpdateService(identity, availServer.Url);
            var availSheet = new UpdateSheet(availService);
            var shell2Prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui2.json"));
            using var shell2 = new AppShell(shell2Prefs, backend: bridge);
            shell2.VersionPillClicked += () => availSheet.Open(shell2);
            shell2.RegisterUpdateSheet((ui, s) => availSheet.Draw(ui, s));

            await availService.CheckForUpdatesAsync(UpdateChannelPreference.Stable, null, userInitiated: false);

            using var app2 = TestApp.Start(shell2, 1280, 800);
            shell2.OpenUpdates();
            app2.Settle();

            Assert.Empty(app2.Faults);
            Assert.True(availSheet.IsOpen);
            Assert.True(app2.TryFind("Update Available — v1.5.0", out _));
            Assert.NotNull(app2.FindButton("Install & Restart"));
            app2.FindButton("Skip Version").Click();
            app2.Settle();

            Assert.False(availSheet.IsOpen);
            Assert.Equal("1.5.0", shell2.Preferences.SkippedUpdateVersion);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void DirectorySwapper_ReplacesPreservesPermissionsAndRollsBackOnFailure()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p5_swap_");
        try
        {
            var sourceDir = Path.Combine(tempDir.FullName, "source");
            var targetDir = Path.Combine(tempDir.FullName, "target");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(Path.Combine(sourceDir, "bin"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "guiConfigs"));
            Directory.CreateDirectory(targetDir);
            Directory.CreateDirectory(Path.Combine(targetDir, "bin"));
            Directory.CreateDirectory(Path.Combine(targetDir, "guiConfigs"));

            File.WriteAllText(Path.Combine(targetDir, "Vanadium"), "old-bin");
            File.WriteAllText(Path.Combine(targetDir, "guiConfigs", "user.db"), "keep-me");
            File.WriteAllText(Path.Combine(targetDir, "bin", "custom.txt"), "keep-bin");

            File.WriteAllText(Path.Combine(sourceDir, "Vanadium"), "new-bin");
            File.WriteAllText(Path.Combine(sourceDir, "Vanadium.Updater"), "new-updater");
            File.WriteAllText(Path.Combine(sourceDir, "guiConfigs", "user.db"), "overwrite-attempt");
            File.WriteAllText(Path.Combine(sourceDir, "bin", "xray"), "xray-elf");
            File.WriteAllText(Path.Combine(sourceDir, "bin", "geosite.dat"), "geo-data");

            // 1. Swap preserving guiConfigs + bin (Lite mode)
            DirectorySwapper.Swap(sourceDir, targetDir, ["guiConfigs", "bin"]);
            Assert.Equal("new-bin", File.ReadAllText(Path.Combine(targetDir, "Vanadium")));
            Assert.Equal("keep-me", File.ReadAllText(Path.Combine(targetDir, "guiConfigs", "user.db")));
            Assert.Equal("keep-bin", File.ReadAllText(Path.Combine(targetDir, "bin", "custom.txt")));
            Assert.False(File.Exists(Path.Combine(targetDir, "bin", "xray")));

            // 2. Swap preserving only guiConfigs (Full mode) + verify Unix permissions
            DirectorySwapper.Swap(sourceDir, targetDir, ["guiConfigs"]);
            Assert.Equal("xray-elf", File.ReadAllText(Path.Combine(targetDir, "bin", "xray")));
            Assert.Equal("geo-data", File.ReadAllText(Path.Combine(targetDir, "bin", "geosite.dat")));

            if (!OperatingSystem.IsWindows())
            {
                var appMode = File.GetUnixFileMode(Path.Combine(targetDir, "Vanadium"));
                var xrayMode = File.GetUnixFileMode(Path.Combine(targetDir, "bin", "xray"));
                var geoMode = File.GetUnixFileMode(Path.Combine(targetDir, "bin", "geosite.dat"));

                Assert.True((appMode & UnixFileMode.UserExecute) != 0);
                Assert.True((xrayMode & UnixFileMode.UserExecute) != 0);
                Assert.True((geoMode & UnixFileMode.UserExecute) == 0);
            }

            // 3. Deterministic rollback test:
            // CopyDirectoryWithBackup processes files before subdirectories, so payload/existing.dll
            // and payload/created.dll are copied before payload/blocker/ throws because target has a file named "blocker".
            var rbSource = Path.Combine(tempDir.FullName, "rb_src");
            var rbTarget = Path.Combine(tempDir.FullName, "rb_tgt");
            Directory.CreateDirectory(Path.Combine(rbSource, "payload", "blocker"));
            Directory.CreateDirectory(Path.Combine(rbTarget, "payload"));

            var existingTargetFile = Path.Combine(rbTarget, "payload", "existing.dll");
            File.WriteAllText(existingTargetFile, "v1-original");
            File.WriteAllText(Path.Combine(rbTarget, "payload", "blocker"), "file-blocks-dir-creation");

            File.WriteAllText(Path.Combine(rbSource, "payload", "existing.dll"), "v2-corrupted");
            File.WriteAllText(Path.Combine(rbSource, "payload", "created.dll"), "v2-new");
            File.WriteAllText(Path.Combine(rbSource, "payload", "blocker", "inner.txt"), "fail");

            Assert.ThrowsAny<IOException>(() => DirectorySwapper.Swap(rbSource, rbTarget, ["guiConfigs"]));

            Assert.Equal("v1-original", File.ReadAllText(existingTargetFile));
            Assert.False(File.Exists(Path.Combine(rbTarget, "payload", "created.dll")));
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    private static ReleaseInfo CreateFullReleaseInfo(string tagName, bool isPreRelease = false)
    {
        var ver = tagName.TrimStart('v');
        var baseUrl = $"https://github.com/black-baymax/vanadium/releases/download/{tagName}";
        string[] names =
        [
            $"Vanadium-{ver}-windows-x64-full-portable.zip",
            $"Vanadium-{ver}-windows-x64-lite-portable.zip",
            $"Vanadium-{ver}-windows-x64-full-setup.exe",
            $"Vanadium-{ver}-windows-x64-lite-setup.exe",
            $"Vanadium-{ver}-windows-arm64-full-portable.zip",
            $"Vanadium-{ver}-windows-arm64-lite-portable.zip",
            $"Vanadium-{ver}-windows-arm64-full-setup.exe",
            $"Vanadium-{ver}-windows-arm64-lite-setup.exe",
            $"Vanadium-{ver}-linux-x64-full.tar.gz",
            $"Vanadium-{ver}-linux-x64-lite.tar.gz",
            $"Vanadium-{ver}-linux-x64-full.deb",
            $"Vanadium-{ver}-linux-x64-lite.deb",
            $"Vanadium-{ver}-linux-x64-full.AppImage",
            $"Vanadium-{ver}-linux-x64-lite.AppImage",
            $"Vanadium-{ver}-linux-arm64-full.tar.gz",
            $"Vanadium-{ver}-linux-arm64-lite.tar.gz",
            $"Vanadium-{ver}-linux-arm64-full.deb",
            $"Vanadium-{ver}-linux-arm64-lite.deb",
            $"Vanadium-{ver}-linux-arm64-full.AppImage",
            $"Vanadium-{ver}-linux-arm64-lite.AppImage",
            $"Vanadium-{ver}-macos-arm64-full.tar.gz",
            $"Vanadium-{ver}-macos-arm64-lite.tar.gz",
            $"Vanadium-{ver}-macos-arm64-full.dmg",
            $"Vanadium-{ver}-macos-arm64-lite.dmg",
            "SHA256SUMS.txt",
        ];

        var assets = names.Select(n => new ReleaseAssetInfo(n, $"{baseUrl}/{n}", 1024 * 1024)).ToArray();
        return new ReleaseInfo(tagName, $"Vanadium {tagName}", "Release notes", isPreRelease,
            $"https://github.com/black-baymax/vanadium/releases/tag/{tagName}", assets);
    }

    private sealed class LoopbackJsonServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly string _body;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;

        public LoopbackJsonServer(string body)
        {
            _body = body;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Url = $"http://127.0.0.1:{port}/releases";
            _loop = Task.Run(ServeAsync);
        }

        public string Url { get; }

        private async Task ServeAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    await using var stream = client.GetStream();
                    var buf = new byte[2048];
                    _ = await stream.ReadAsync(buf, _cts.Token);

                    var bodyBytes = Encoding.UTF8.GetBytes(_body);
                    var header =
                        "HTTP/1.1 200 OK\r\n" +
                        "Content-Type: application/json\r\n" +
                        $"Content-Length: {bodyBytes.Length}\r\n" +
                        "Connection: close\r\n\r\n";
                    var headerBytes = Encoding.ASCII.GetBytes(header);
                    await stream.WriteAsync(headerBytes, _cts.Token);
                    await stream.WriteAsync(bodyBytes, _cts.Token);
                }
                catch
                {
                    if (_cts.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
        }
    }
}
