using CuiSharp;
using CuiSharp.Testing;
using Vanadium.App.Bootstrap;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;
using Xunit;

namespace Vanadium.App.Tests;

public sealed class ThemeAndShellTests
{
    [Fact]
    public void AppShellRendersAllSixThemesWithGradientsOnAndOff()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_theme_test_");
        try
        {
            var prefsStore = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var shell = new AppShell(prefsStore);

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.True(app.PaintedAnything());

            foreach (var preset in ThemeEngine.Presets)
            {
                shell.SelectTheme(preset.Id);
                shell.SetGradientsEnabled(true);
                app.Frame(3);
                Assert.Empty(app.Faults);
                Assert.True(app.PaintedAnything());

                shell.SetGradientsEnabled(false);
                app.Frame(2);
                Assert.Empty(app.Faults);
                Assert.True(app.PaintedAnything());
            }
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void AppShellSwitchesAllWorkspacesAndTogglesSidebarAndCommandPalette()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_shell_test_");
        try
        {
            var prefsStore = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var shell = new AppShell(prefsStore);

            using var app = TestApp.Start(shell, 1280, 800);
            foreach (WorkspaceId ws in Enum.GetValues<WorkspaceId>())
            {
                shell.NavigateTo(ws);
                app.Frame(2);
                Assert.Equal(ws, shell.ActiveWorkspace);
                Assert.Empty(app.Faults);
            }

            // Toggle sidebar and view mode
            shell.Preferences.SidebarOpen = false;
            shell.SetServerViewMode(ServerViewMode.Cards);
            app.Frame(2);
            Assert.False(shell.Preferences.SidebarOpen);
            Assert.Equal(ServerViewMode.Cards, shell.Preferences.ServerViewMode);

            // Command palette renders cleanly
            shell.OpenCommandPalette();
            app.Frame(2);
            Assert.True(shell.IsCommandPaletteOpen);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void UiPreferencesStorePersistsAndRestoresPreferences()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_prefs_test_");
        try
        {
            var path = Path.Combine(tempDir.FullName, "vanadium_ui.json");
            var store = new UiPreferencesStore(path);

            var defaults = new UiPreferences();
            Assert.False(defaults.EnableGradients);
            Assert.False(defaults.EnableGlassCards);

            var prefs = new UiPreferences
            {
                ThemeId = AppThemeId.CreamEmber,
                EnableGradients = false,
                ServerViewMode = ServerViewMode.Cards,
                FontScale = 1.15f,
                UpdateChannel = UpdateChannelPreference.PreRelease,
            };
            store.Save(prefs);

            var loaded = store.Load();
            Assert.Equal(AppThemeId.CreamEmber, loaded.ThemeId);
            Assert.False(loaded.EnableGradients);
            Assert.Equal(ServerViewMode.Cards, loaded.ServerViewMode);
            Assert.Equal(1.15f, loaded.FontScale, precision: 2);
            Assert.Equal(UpdateChannelPreference.PreRelease, loaded.UpdateChannel);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void CustomJsonThemeLoadsAndAppliesCleanly()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_custom_theme_");
        try
        {
            var themeFile = Path.Combine(tempDir.FullName, "nord-frost.json");
            File.WriteAllText(themeFile, """
            {
              "name": "Nord Frost",
              "subtitle": "Arctic slate",
              "mode": "Dark",
              "background": "#2E3440",
              "surface": "#3B4252",
              "accent": "#88C0D0"
            }
            """);

            var palette = ThemeEngine.TryLoadCustomPalette("nord-frost.json", tempDir.FullName);
            Assert.NotNull(palette);
            Assert.Equal("Nord Frost", palette!.Name);
            Assert.Equal(CuiSharp.Theme.Dark, palette.Mode);
            Assert.Equal(0x88, palette.Accent.R);
            Assert.Equal(0xC0, palette.Accent.G);
            Assert.Equal(0xD0, palette.Accent.B);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void CountryBadgeExtractsFlagEmojiAndLocationNames()
    {
        var (codeFlag, _) = CountryBadge.Extract("🇮🇹 Europe West", null);
        Assert.Equal("IT", codeFlag);

        var (codeCity, _) = CountryBadge.Extract("Ashburn Edge 02", "us2.edge.net");
        Assert.Equal("US", codeCity);

        var (codeFallback, _) = CountryBadge.Extract("Random Node", "node.de");
        Assert.Equal("DE", codeFallback);
    }

    [Fact]
    public void EmojiText_ParsesFlagsAndEmojisAndRendersCleanly()
    {
        Assert.False(Vanadium.App.Components.EmojiText.ContainsEmoji("Europe West-01"));
        Assert.True(Vanadium.App.Components.EmojiText.ContainsEmoji("🇮🇹 Europe West 🚀-01"));

        var segments = Vanadium.App.Components.EmojiText.Parse("🇮🇹 Europe West 🚀-01");
        Assert.Equal(4, segments.Count);
        Assert.Equal(new Vanadium.App.Components.EmojiText.TextSegment(Vanadium.App.Components.EmojiText.SegmentKind.Flag, "🇮🇹", "IT"), segments[0]);
        Assert.Equal(new Vanadium.App.Components.EmojiText.TextSegment(Vanadium.App.Components.EmojiText.SegmentKind.Text, " Europe West "), segments[1]);
        Assert.Equal(new Vanadium.App.Components.EmojiText.TextSegment(Vanadium.App.Components.EmojiText.SegmentKind.Emoji, "🚀"), segments[2]);
        Assert.Equal(new Vanadium.App.Components.EmojiText.TextSegment(Vanadium.App.Components.EmojiText.SegmentKind.Text, "-01"), segments[3]);

        var tempDir = Directory.CreateTempSubdirectory("vanadium_emoji_test_");
        try
        {
            var prefsStore = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var bridge = new FakeBackendBridge();
            using var shell = new AppShell(prefsStore, backend: bridge);

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);
            Assert.True(app.PaintedAnything());

            shell.SetServerViewMode(ServerViewMode.Cards);
            app.Frame(2);
            Assert.Empty(app.Faults);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void AppShell_NoBackgroundGradientOverlayAndTitleBarIsClean()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_titlebar_test_");
        try
        {
            var prefsStore = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            using var shell = new AppShell(prefsStore, backend: new FakeBackendBridge());

            using var app = TestApp.Start(shell, 1280, 800);
            Assert.Empty(app.Faults);

            // Ensure no full-window canvas overlaps the titlebar drag region (top 40px)
            Assert.DoesNotContain(app.Widgets, w => w.Kind == "Canvas" && w.Rect.Y < 40f && w.Rect.W > 500f);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void WindowLifecycleController_ComputeCenteredPlacementHandlesDpiAndTaskbarOffsets()
    {
        var centered100 = WindowLifecycleController.ComputeCenteredPlacement(
            new ScreenRectangle(0, 0, 1920, 1080),
            dpiScale: 1.0f,
            width: 1180,
            height: 760);
        Assert.True(centered100.HasPosition);
        Assert.Equal(370, centered100.X);
        Assert.Equal(160, centered100.Y);
        Assert.Equal(1180, centered100.Width);
        Assert.Equal(760, centered100.Height);

        var centered125 = WindowLifecycleController.ComputeCenteredPlacement(
            new ScreenRectangle(0, 0, 1920, 1080),
            dpiScale: 1.25f,
            width: 1180,
            height: 760);
        Assert.Equal(222, centered125.X);
        Assert.Equal(65, centered125.Y);

        var centeredTopTaskbar = WindowLifecycleController.ComputeCenteredPlacement(
            new ScreenRectangle(0, 40, 1920, 1040),
            dpiScale: 1.0f,
            width: 1180,
            height: 760);
        Assert.Equal(370, centeredTopTaskbar.X);
        Assert.Equal(180, centeredTopTaskbar.Y);

        var clampedSmall = WindowLifecycleController.ComputeCenteredPlacement(
            new ScreenRectangle(100, 50, 1024, 700),
            dpiScale: 1.0f,
            width: 1180,
            height: 760);
        Assert.Equal(100, clampedSmall.X);
        Assert.Equal(50, clampedSmall.Y);
    }

    [Fact]
    public void WindowLifecycleController_DefaultCloseGoesToTrayUnlessExitRequestedOrDisabled()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_tray_lifecycle_");
        try
        {
            var prefs = new UiPreferences();
            Assert.True(prefs.CloseToTray);

            using var lifecycle = new WindowLifecycleController(Path.Combine(tempDir.FullName, "win.txt"));

            // Custom titlebar X button triggers Closed without Closing; default CloseToTray hides to tray on supported hosts
            lifecycle.HandleWindowClosed(null, prefs, traySupported: true);
            Assert.True(lifecycle.IsHiddenToTray);

            lifecycle.RequestShowFromTray();
            Assert.False(lifecycle.IsHiddenToTray);
            Assert.True(lifecycle.WaitForWakeOrExit());

            // Disabled preference terminates instead of hiding to tray
            prefs.CloseToTray = false;
            lifecycle.HandleWindowClosed(null, prefs, traySupported: true);
            Assert.False(lifecycle.IsHiddenToTray);

            // Unsupported tray host (Linux/macOS NullTrayService) terminates cleanly even if CloseToTray is true
            prefs.CloseToTray = true;
            lifecycle.HandleWindowClosed(null, prefs, traySupported: false);
            Assert.False(lifecycle.IsHiddenToTray);

            // Explicit full exit overrides CloseToTray
            lifecycle.RequestFullExit();
            lifecycle.HandleWindowClosed(null, prefs, traySupported: true);
            Assert.False(lifecycle.IsHiddenToTray);
            Assert.True(lifecycle.IsExitRequested);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public async Task CuiWindowDialogRendersAndResolvesDialogRequests()
    {
        var tempDir = Directory.CreateTempSubdirectory("vanadium_dialog_test_");
        try
        {
            var prefsStore = new UiPreferencesStore(Path.Combine(tempDir.FullName, "ui.json"));
            var dialog = new CuiWindowDialog();
            var shell = new AppShell(prefsStore, dialog);

            using var app = TestApp.Start(shell, 1024, 720);
            var pendingTask = dialog.ShowDialogAsync("SampleVm");
            app.Frame(2);

            Assert.True(dialog.HasActiveOrPending);
            Assert.Empty(app.Faults);

            app.FindButton("OK").Click();
            app.Frame(2);

            var accepted = await pendingTask.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(accepted);
            Assert.False(dialog.HasActiveOrPending);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }
}
