using CuiSharp;
using CuiSharp.Testing;
using ServiceLib.Enums;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Workspaces;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class DailyDriverWorkspaceTests
{
    [Fact]
    public void ServersWorkspaceRendersTableAndGlassCardsAndFiltersCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p3_srv_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.True(app.PaintedAnything());

            // Table mode shows all 5 sample servers
            Assert.Equal(5, shell.Servers.FilterAndSort(shell, bridge).Count);

            // Switch to Glass Cards mode
            shell.SetServerViewMode(ServerViewMode.Cards);
            app.Frame(2);
            Assert.Empty(app.Faults);
            Assert.Equal(ServerViewMode.Cards, shell.Preferences.ServerViewMode);

            // Search query filtering
            shell.SetSearchQuery("Ashburn");
            app.Frame(2);
            var filtered = shell.Servers.FilterAndSort(shell, bridge);
            Assert.Single(filtered);
            Assert.Equal("srv-3", filtered[0].IndexId);

            // Status + Protocol filtering
            shell.SetSearchQuery(string.Empty);
            shell.SetStatusFilter(ServerStatusFilter.Fast);
            app.Frame(1);
            Assert.Equal(2, shell.Servers.FilterAndSort(shell, bridge).Count);

            shell.SetStatusFilter(ServerStatusFilter.All);
            shell.SetProtocolFilter("Hysteria2");
            app.Frame(1);
            Assert.Single(shell.Servers.FilterAndSort(shell, bridge));

            shell.SetProtocolFilter(null);
            shell.SetSubFilter("sub-it");
            app.Frame(1);
            Assert.Equal(2, shell.Servers.FilterAndSort(shell, bridge).Count);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public async Task ServersWorkspaceImportAndActivateUpdatesSnapshotsAndFooter()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p3_act_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            using var app = TestApp.Start(shell, 1280, 800);
            var added = await bridge.ImportFromTextAsync("vless://11111111-1111-1111-1111-111111111111@nl.example.com:443?security=tls&type=ws#AmsterdamEdge");
            Assert.Equal(1, added);
            Assert.Equal(6, bridge.Servers.Count);

            await bridge.ActivateServerAsync("srv-3");
            app.Frame(2);
            Assert.Empty(app.Faults);
            Assert.Contains("Ashburn Edge 02", bridge.Speed.ActiveServerSummary);
            Assert.True(bridge.Servers.Single(s => s.IndexId == "srv-3").IsActive);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ServersWorkspace_SelectionFollowsSingleCtrlShiftAndClearSemantics()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p6_sel_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);
            var visible = shell.Servers.FilterAndSort(shell, bridge);

            // Plain click selects only that single row
            shell.Servers.HandleRowClick("srv-1", visible, (Mods)0);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains("srv-1", shell.Servers.SelectedIds);

            // Plain click another row clears previous selection (no sticky multi-select)
            shell.Servers.HandleRowClick("srv-3", visible, (Mods)0);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains("srv-3", shell.Servers.SelectedIds);
            Assert.DoesNotContain("srv-1", shell.Servers.SelectedIds);

            // Plain click same single row unselects it
            shell.Servers.HandleRowClick("srv-3", visible, (Mods)0);
            Assert.Empty(shell.Servers.SelectedIds);

            // Ctrl/Primary click toggles multiple items
            shell.Servers.HandleRowClick("srv-1", visible, (Mods)0);
            shell.Servers.HandleRowClick("srv-3", visible, Mods.Primary);
            Assert.Equal(2, shell.Servers.SelectedIds.Count);
            Assert.Contains("srv-1", shell.Servers.SelectedIds);
            Assert.Contains("srv-3", shell.Servers.SelectedIds);

            shell.Servers.HandleRowClick("srv-1", visible, Mods.Primary);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains("srv-3", shell.Servers.SelectedIds);

            // Shift click selects inclusive range from anchor (srv-1 -> srv-3)
            shell.Servers.HandleRowClick("srv-1", visible, (Mods)0);
            shell.Servers.HandleRowClick("srv-3", visible, Mods.Shift);
            Assert.Equal(3, shell.Servers.SelectedIds.Count);

            // Plain click collapses selection to single item
            shell.Servers.HandleRowClick("srv-2", visible, (Mods)0);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains("srv-2", shell.Servers.SelectedIds);

            shell.Servers.ClearSelection();
            Assert.Empty(shell.Servers.SelectedIds);

            // Real UI pointer clicks select single row cleanly and Connect does not select rows
            using var app = TestApp.Start(shell, 1280, 800);
            app.Frame(2);

            var row0Hit = app.Widgets.First(w => w.Text == visible[0].Remarks && w.Rect.W > 100f);
            app.MoveTo(row0Hit.Rect.X + 20f, row0Hit.Rect.Y + (row0Hit.Rect.H * 0.5f))
                .Press(MouseButton.Left)
                .Release(MouseButton.Left)
                .Frame(2);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains(visible[0].IndexId, shell.Servers.SelectedIds);

            var row1Hit = app.Widgets.First(w => w.Text == visible[1].Remarks && w.Rect.W > 100f);
            app.MoveTo(row1Hit.Rect.X + 20f, row1Hit.Rect.Y + (row1Hit.Rect.H * 0.5f))
                .Press(MouseButton.Left)
                .Release(MouseButton.Left)
                .Frame(2);
            Assert.Single(shell.Servers.SelectedIds);
            Assert.Contains(visible[1].IndexId, shell.Servers.SelectedIds);

            row1Hit = app.Widgets.First(w => w.Text == visible[1].Remarks && w.Rect.W > 100f);
            app.MoveTo(row1Hit.Rect.X + 20f, row1Hit.Rect.Y + (row1Hit.Rect.H * 0.5f))
                .Press(MouseButton.Left)
                .Release(MouseButton.Left)
                .Frame(2);
            Assert.Empty(shell.Servers.SelectedIds);

            var firstEnabledConnect = app.Widgets.First(w => w.Kind == "Button" && w.Text == "Connect" && (w.State & SemanticState.Enabled) != 0);
            app.MoveTo(firstEnabledConnect.Rect.X + (firstEnabledConnect.Rect.W * 0.5f), firstEnabledConnect.Rect.Y + (firstEnabledConnect.Rect.H * 0.5f))
                .Press(MouseButton.Left)
                .Release(MouseButton.Left)
                .Frame(2);
            Assert.Empty(shell.Servers.SelectedIds);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ServersWorkspace_TableShowsEditAndDisabledConnectInsteadOfActiveBadge()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p6_tbl_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);

            Assert.DoesNotContain(app.Widgets, w => w.Kind == "Button" && w.Text == "Active");
            var connectButtons = app.Widgets.Where(w => w.Kind == "Button" && w.Text == "Connect").ToList();
            Assert.Equal(5, connectButtons.Count);
            Assert.Equal(1, connectButtons.Count(w => (w.State & SemanticState.Enabled) == 0));
            Assert.Equal(4, connectButtons.Count(w => (w.State & SemanticState.Enabled) != 0));

            // Table row exposes an Edit button that opens the right-side ServerEditorSheet
            var editButtons = app.Widgets.Where(w => w.Kind == "IconButton" && w.Text == "Edit profile").ToList();
            Assert.Equal(5, editButtons.Count);

            var firstEdit = editButtons[0];
            app.MoveTo(firstEdit.Rect.X + (firstEdit.Rect.W * 0.5f), firstEdit.Rect.Y + (firstEdit.Rect.H * 0.5f))
                .Press(MouseButton.Left)
                .Release(MouseButton.Left)
                .Settle();

            Assert.True(shell.ServerEditor.IsOpen);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public async Task ServersWorkspace_ActivateServerAutoPingsUntestedServer()
    {
        var bridge = new FakeBackendBridge();
        var before = bridge.Servers.Single(s => s.IndexId == "srv-5");
        Assert.Equal(0, before.DelayMs);

        await bridge.ActivateServerAsync("srv-5");

        var after = bridge.Servers.Single(s => s.IndexId == "srv-5");
        Assert.True(after.IsActive);
        Assert.True(after.DelayMs > 0);
        Assert.True(bridge.Speed.ActiveLatencyMs > 0);
    }

    [Fact]
    public void TrafficFormat_FormatsBytesAndRatesWithoutKbConfusion()
    {
        Assert.Equal("0 B", TrafficFormat.FormatBytes(0));
        Assert.Equal("512 B", TrafficFormat.FormatBytes(512));
        Assert.Equal("1.0 KB", TrafficFormat.FormatBytes(1024));
        Assert.Equal("1.5 MB", TrafficFormat.FormatBytes(1_572_864));
        Assert.Equal("1.0 GB", TrafficFormat.FormatBytes(1_073_741_824));

        Assert.Equal("0.0 B/s", TrafficFormat.FormatRate(0));
        Assert.Equal("4.1 MB/s", TrafficFormat.FormatRate(4_250_000));
        Assert.Equal("0 KB/s", TrafficFormat.FormatKbRate(0f));
        Assert.Equal("42 KB/s", TrafficFormat.FormatKbRate(42f));
        Assert.Equal("2.0 MB/s", TrafficFormat.FormatKbRate(2048f));
    }

    [Fact]
    public void LogsWorkspaceIngestsRendersAndClearsLogs()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p3_logs_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            shell.NavigateTo(WorkspaceId.Logs);
            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.Equal(3, shell.Logs.LineCount);

            bridge.PushLog("core restarted cleanly", LogLevel.Info);
            app.Frame(2);
            Assert.Equal(4, shell.Logs.LineCount);
            Assert.Empty(app.Faults);

            app.FindButton("Clear").Click();
            app.Frame(2);
            Assert.Equal(0, shell.Logs.LineCount);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void LogsWorkspace_ParsesLevelsCategoriesFiltersAndRendersBriefAndFull()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p6_logs_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            shell.Logs.Ingest(
            [
                new LogEntrySnapshot("2026/12/08 19:21:06.126507 [Info] infra/conf/serial: Reading config: config.json", LogLevel.Info, 0),
                new LogEntrySnapshot("Failed to start: app/proxyman/inbound: failed to listen TCP on 10808", LogLevel.Info, 0),
                new LogEntrySnapshot("[Warning] app/router: fallback rule used", LogLevel.Warn, 0),
                new LogEntrySnapshot("[AutoPing] Active server real delay: 115 ms", LogLevel.Info, 0),
            ]);

            Assert.Equal(4, shell.Logs.LineCount);
            Assert.Equal(1, shell.Logs.ErrorCount);
            Assert.Equal(1, shell.Logs.WarnCount);
            Assert.Equal("19:21:06", shell.Logs.Entries[0].TimeText);
            Assert.Equal("CORE", shell.Logs.Entries[0].Category);
            Assert.Equal(LogLevel.Error, shell.Logs.Entries[1].Level);
            Assert.Equal("PING", shell.Logs.Entries[3].Category);

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.True(app.PaintedAnything());

            shell.NavigateTo(WorkspaceId.Logs);
            app.Frame(2);
            Assert.Empty(app.Faults);

            app.Find("Segment", "Raw").Click();
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ConnectionsWorkspaceAndFooterTunToggleWorkCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_p3_conn_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            shell.NavigateTo(WorkspaceId.Connections);
            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);

            // Switch to Proxy Groups & Telemetry tab
            shell.ConnectionsTabIndex = 1;
            app.Frame(2);
            Assert.Empty(app.Faults);

            // Toggle TUN from slim footer button
            Assert.False(bridge.Speed.TunEnabled);
            app.FindButton("TUN Off").Click();
            app.Frame(2);
            Assert.True(bridge.Speed.TunEnabled);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ConnectionsWorkspace_DeduplicatesSamplesAndRendersCleanTelemetry()
    {
        var ws = new ConnectionsWorkspace();
        var s1 = new LiveSpeedSnapshot(1024_000, 256_000, 0, 0, [], "Mixed :10808", "Node A", 80, false, ESysProxyType.ForcedClear, "r1", SampleSequence: 1, RunningCoreName: "Xray");
        for (var i = 0; i < 5; i++)
        {
            ws.RecordSample(s1);
        }

        Assert.Equal(1, ws.SampleCount);

        var s2 = s1 with { SampleSequence = 2, ProxyDownBps = 2048_000 };
        ws.RecordSample(s2);
        Assert.Equal(2, ws.SampleCount);
    }
}
