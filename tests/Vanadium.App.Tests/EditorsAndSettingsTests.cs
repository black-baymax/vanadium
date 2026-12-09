using CuiSharp.Testing;
using ServiceLib.Enums;
using ServiceLib.Models.Entities;
using ServiceLib.ViewModels;
using Vanadium.App.Bootstrap;
using Vanadium.App.Sheets;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class EditorsAndSettingsTests
{
    [Fact]
    public void SettingsWorkspaceRendersAllSectionsAndLiveSearchCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p4_set_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            shell.NavigateTo(WorkspaceId.Settings);
            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);

            for (var i = 0; i < 6; i++)
            {
                shell.SettingsSectionIndex = i;
                app.Frame(2);
                Assert.Empty(app.Faults);
            }

            // Live search filtering
            shell.SettingsWorkspace.SettingsSearch = "gradient";
            app.Frame(2);
            Assert.Empty(app.Faults);

            shell.SettingsWorkspace.SettingsSearch = "nonexistent-xyz";
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ServerEditorSheetValidatesBuildsAndRendersProtocols()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p4_ed_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            // Validate empty address rejection
            shell.ServerEditor.Open(new ProfileItem { ConfigType = EConfigType.VLESS, Port = 443 });
            Assert.False(shell.ServerEditor.TryBuildValidatedItem(out _, out var err));
            Assert.Contains("address", err, StringComparison.OrdinalIgnoreCase);

            // Render VLESS, VMess, Hysteria2, WireGuard sheets
            EConfigType[] types = [EConfigType.VLESS, EConfigType.VMess, EConfigType.Hysteria2, EConfigType.WireGuard];
            using var app = TestApp.Start(shell, 1280, 800);

            foreach (var proto in types)
            {
                shell.ServerEditor.Open(new ProfileItem
                {
                    ConfigType = proto,
                    Remarks = $"Test-{proto}",
                    Address = "edge.example.com",
                    Port = 443,
                    Password = "secret-key-or-uuid",
                    Network = "raw",
                    StreamSecurity = "tls",
                });
                app.Frame(2);
                Assert.True(shell.ServerEditor.IsOpen);
                Assert.Empty(app.Faults);
                Assert.True(shell.ServerEditor.TryBuildValidatedItem(out var built, out _));
                Assert.NotNull(built);
                Assert.Equal(proto, built!.ConfigType);
            }

            app.Settle();
            app.FindButton("Save Server").Click();
            app.Settle();
            Assert.False(shell.ServerEditor.IsOpen);
            Assert.Contains(bridge.Servers, s => s.Remarks == "Test-WireGuard");
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void QrShareDialogGeneratesCrispRgbaTextureAndRenders()
    {
        var (size, rgba) = QrShareDialog.GenerateQrRgba("vless://11111111-1111-1111-1111-111111111111@example.com:443#Demo");
        Assert.True(size > 50);
        Assert.Equal(size * size * 4, rgba.Length);

        var hasDark = false;
        var hasLight = false;
        for (var i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] < 50) hasDark = true;
            if (rgba[i] > 200) hasLight = true;
            if (hasDark && hasLight) break;
        }
        Assert.True(hasDark && hasLight);

        var tempDir = Directory.CreateTempSubdirectory("vanadium_p4_qr_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            using var shell = new AppShell(prefs, backend: new FakeBackendBridge());
            shell.QrShare.Open("Europe West", "vless://demo@example.com:443#EuropeWest");

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.True(shell.QrShare.IsOpen);

            app.FindButton("Close").Click();
            app.Frame(2);
            Assert.False(shell.QrShare.IsOpen);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void SubscriptionsRoutingAndCoresWorkspacesRenderCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p4_ws_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            using var app = TestApp.Start(shell, 1280, 800);

            shell.NavigateTo(WorkspaceId.Subscriptions);
            app.Frame(2);
            Assert.Empty(app.Faults);

            shell.NavigateTo(WorkspaceId.Routing);
            for (var tab = 0; tab < 3; tab++)
            {
                shell.RoutingTabIndex = tab;
                app.Frame(2);
                Assert.Empty(app.Faults);
            }

            shell.NavigateTo(WorkspaceId.Cores);
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public async Task DialogRouterDispatchesServiceLibViewModels()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p4_dlg_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var dialog = new CuiWindowDialog();
            using var shell = new AppShell(prefs, dialog, backend: new FakeBackendBridge());

            using var app = TestApp.Start(shell, 1280, 800);

            var dnsVm = (DNSSettingViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DNSSettingViewModel));
            var navTask = dialog.ShowDialogAsync(dnsVm);
            app.Frame(2);
            await navTask.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Equal(WorkspaceId.Routing, shell.ActiveWorkspace);
            Assert.Equal(1, shell.RoutingTabIndex);
            Assert.Empty(app.Faults);

            var subVm = (SubEditViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SubEditViewModel));
            subVm.SelectedSource = new SubItem { Remarks = "TestFeed", Url = "https://example.com/sub" };
            var subTask = dialog.ShowDialogAsync(subVm);
            app.Frame(2);
            Assert.True(shell.SubEditor.IsOpen);
            app.FindButton("Cancel").Click();
            app.Frame(2);
            var subAccepted = await subTask.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(subAccepted);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }
}
