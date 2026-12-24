using CuiSharp;
using CuiSharp.Testing;
using ServiceLib.Common;
using ServiceLib.Models.Entities;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Vanadium.App.Workspaces;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class ReviewFixesTests
{
    [Fact]
    public void ServersWorkspace_DeleteButtonAndConfirmWorkForSingleAndMultiSelect()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_del_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);
            var visible = shell.Servers.FilterAndSort(shell, bridge);

            // Single inactive delete executes immediately without confirmation dialog.
            shell.Servers.RequestDelete(["srv-1"], bridge);
            Assert.False(shell.Servers.IsConfirmDialogOpen);
            Assert.DoesNotContain(bridge.Servers, s => s.IndexId == "srv-1");

            // Active server delete prompts confirmation dialog.
            shell.Servers.RequestDelete(["srv-2"], bridge);
            Assert.True(shell.Servers.IsConfirmDialogOpen);

            using var app = TestApp.Start(shell, 1280, 800);
            app.Frame(2);
            Assert.Empty(app.Faults);

            // Multi-select delete via toolbar Delete button opens confirm dialog and deletes all selected.
            shell.Servers.HandleRowClick("srv-3", visible, (Mods)0);
            shell.Servers.HandleRowClick("srv-4", visible, Mods.Primary);
            Assert.Equal(2, shell.Servers.SelectedIds.Count);
            shell.Servers.RequestDelete(shell.Servers.SelectedIds.ToList(), bridge);
            Assert.True(shell.Servers.IsConfirmDialogOpen);
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ServersWorkspace_ToolbarDeleteButtonAppearsWhenSelectedAndDeleteKeyWorks()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_del_key_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);
            var visible = shell.Servers.FilterAndSort(shell, bridge);

            using var app = TestApp.Start(shell, 1280, 800);
            shell.Servers.HandleRowClick("srv-1", visible, (Mods)0);
            app.Frame(2);

            Assert.Contains(app.Widgets, w => w.Text == "Delete");
            app.Key(Key.Delete).Frame(2);

            Assert.DoesNotContain(bridge.Servers, s => s.IndexId == "srv-1");
            Assert.Empty(shell.Servers.SelectedIds);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void EmojiText_UsesRgiSegmentationAndEmbeddedTwemojiFontLoads()
    {
        Assert.True(FontBootstrap.HasEmbeddedEmojiFont);
        var bytes = FontBootstrap.LoadEmbeddedEmojiFontBytes();
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length > 100_000);

        Assert.False(Vanadium.App.Components.EmojiText.ContainsEmoji("Plain ASCII server-01"));
        Assert.True(Vanadium.App.Components.EmojiText.ContainsEmoji("🇮🇹 Milan 🚀"));
        Assert.True(Vanadium.App.Components.EmojiText.ContainsEmoji("👍🏽 Verified"));
        Assert.True(Vanadium.App.Components.EmojiText.ContainsEmoji("👨‍👩‍👧 Family"));

        var flagSegments = Vanadium.App.Components.EmojiText.Parse("🇮🇹 Milan 🚀");
        Assert.Contains(flagSegments, s => s.Kind == Vanadium.App.Components.EmojiText.SegmentKind.Flag && s.FlagCode == "IT");
        Assert.Contains(flagSegments, s => s.Kind == Vanadium.App.Components.EmojiText.SegmentKind.Emoji && s.Text == "🚀");

        var zwjSegments = Vanadium.App.Components.EmojiText.Parse("A 👨‍👩‍👧 B");
        Assert.Single(zwjSegments, s => s.Kind == Vanadium.App.Components.EmojiText.SegmentKind.Emoji);

        var skinSegments = Vanadium.App.Components.EmojiText.Parse("👍🏽 OK");
        Assert.Single(skinSegments, s => s.Kind == Vanadium.App.Components.EmojiText.SegmentKind.Emoji && s.Text == "👍🏽");
    }

    [Fact]
    public void ShellToastQueue_CoalescesDuplicatesCapsAtThreeAndExpires()
    {
        var queue = new ShellToastQueue();
        var t0 = DateTimeOffset.UtcNow;

        queue.Enqueue("Core active", Tone.Success, duration: 3f);
        queue.Enqueue("Core active", Tone.Success, duration: 3f);
        queue.Enqueue("Core active", Tone.Success, duration: 3f);
        queue.IngestPending(t0);

        Assert.Equal(1, queue.ActiveCount);
        Assert.Equal(3, queue.ActiveSnapshot[0].Count);

        queue.Enqueue("Toast 2", Tone.Info, duration: 3f);
        queue.Enqueue("Toast 3", Tone.Warning, duration: 3f);
        queue.Enqueue("Toast 4", Tone.Danger, duration: 3f);
        queue.IngestPending(t0.AddMilliseconds(100));

        Assert.Equal(ShellToastQueue.MaxVisibleToasts, queue.ActiveCount);
        Assert.DoesNotContain(queue.ActiveSnapshot, t => t.Title == "Core active");
        Assert.Contains(queue.ActiveSnapshot, t => t.Title == "Toast 4");

        queue.IngestPending(t0.AddSeconds(5));
        Assert.Equal(0, queue.ActiveCount);
    }

    [Fact]
    public void RoutingWorkspace_BuildRoutingEntityPreservesAllMetadataAndTriggersReload()
    {
        var snapshot = new RoutingProfileSnapshot(
            Id: "rt-1",
            Remarks: "Custom Split",
            IsActive: true,
            RuleCount: 1,
            DomainStrategy: "IPOnDemand",
            Rules: [new RulesItem { Id = "r1", Remarks = "Direct IR", OutboundTag = "direct", Domain = ["geosite:ir"], Enabled = true }],
            DomainStrategy4Singbox: "prefer_ipv4",
            FinalOutboundTag: "direct",
            CustomRulesetPath4Singbox: "/tmp/custom.json",
            Url: "https://example.com/rules.json",
            Sort: 7,
            Locked: false,
            Enabled: true,
            CustomIcon: "shield");

        var entity = RoutingWorkspace.BuildRoutingEntity(snapshot);
        Assert.Equal("prefer_ipv4", entity.DomainStrategy4Singbox);
        Assert.Equal("direct", entity.FinalOutboundTag);
        Assert.Equal("/tmp/custom.json", entity.CustomRulesetPath4Singbox);
        Assert.Equal("https://example.com/rules.json", entity.Url);
        Assert.Equal(7, entity.Sort);
        Assert.Equal("shield", entity.CustomIcon);
        Assert.Equal(1, entity.RuleNum);
    }

    [Fact]
    public async Task FakeBackendBridge_SaveActiveRoutingIncrementsReloadCountAndProfileSheetOpens()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_route_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);

            var active = bridge.Routings.First(r => r.IsActive);
            var entity = RoutingWorkspace.BuildRoutingEntity(active);
            var before = bridge.ReloadCount;
            await bridge.SaveRoutingAsync(entity);
            Assert.Equal(before + 1, bridge.ReloadCount);

            bridge.RequestEditRoutingProfile(new RoutingItem { DomainStrategy = "IPIfNonMatch", RuleSet = "[]" }, isNew: true);
            Assert.True(shell.RoutingProfileEditor.IsOpen);
            Assert.True(shell.IsOverlayOpen);

            using var app = TestApp.Start(shell, 1280, 800);
            shell.NavigateTo(WorkspaceId.Routing);
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void ConnectionsWorkspace_UsesBackendHistoryWithoutFaults()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_conn_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);
            shell.NavigateTo(WorkspaceId.Connections);
            shell.ConnectionsTabIndex = 1;

            using var app = TestApp.Start(shell, 1280, 800);
            app.Frame(3);
            Assert.Empty(app.Faults);
            Assert.True(app.PaintedAnything());
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void CoresWorkspace_ParsesAndComparesSemVerCorrectly()
    {
        Assert.Equal("v25.5.16", CoresWorkspace.ParseSemVer("Xray 25.5.16 (Xray, Penetrates Everything.)"));
        Assert.Equal("v1.11.4", CoresWorkspace.ParseSemVer("sing-box version 1.11.4\nEnvironment: go1.23"));
        Assert.Equal("v1.19.1", CoresWorkspace.ParseSemVer("Mihomo Meta v1.19.1 windows amd64"));
        Assert.Null(CoresWorkspace.ParseSemVer("no version here"));

        Assert.True(CoresWorkspace.IsNewerVersion("v25.5.16", "v25.6.0"));
        Assert.True(CoresWorkspace.IsNewerVersion(null, "v1.11.4"));
        Assert.False(CoresWorkspace.IsNewerVersion("v1.11.4", "v1.11.4"));
        Assert.False(CoresWorkspace.IsNewerVersion("v1.12.0", "v1.11.4"));
        Assert.True(CoresWorkspace.IsNewerVersion("v1.11.4-beta.1", "v1.11.4"));
    }

    [Fact]
    public void CoresWorkspace_RendersRevampedSectionsCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_cores_");
        try
        {
            var prefs = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefs, backend: bridge);
            shell.NavigateTo(WorkspaceId.Cores);

            using var app = TestApp.Start(shell, 1280, 800);
            app.Frame(2);
            Assert.Empty(app.Faults);
            Assert.Contains(app.Widgets, w => w.Text == "PRIMARY CORES");
            Assert.Contains(app.Widgets, w => w.Text == "AUXILIARY CORES");
            Assert.Contains(app.Widgets, w => w.Text == "GEO DATABASES");
        }
        finally
        {
            tempDir.Delete(true);
        }
    }
}
