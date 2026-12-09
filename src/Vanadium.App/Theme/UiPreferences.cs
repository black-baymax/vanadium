using System.Text.Json;
using System.Text.Json.Serialization;
using CuiSharp;
using ServiceLib.Common;

namespace Vanadium.App.Theme;

public sealed class UiPreferences
{
    public AppThemeId ThemeId { get; set; } = AppThemeId.FluxClean;
    public AppThemeId PreferredLightTheme { get; set; } = AppThemeId.FluxClean;
    public AppThemeId PreferredDarkTheme { get; set; } = AppThemeId.OryxisEmerald;
    public string? CustomThemeFile { get; set; }
    public bool FollowSystemTheme { get; set; }
    public bool EnableGradients { get; set; }
    public bool EnableGlassCards { get; set; }
    public ServerViewMode ServerViewMode { get; set; } = ServerViewMode.Table;
    public bool SidebarOpen { get; set; } = true;
    public bool ShowBottomDrawer { get; set; } = true;
    public float FontScale { get; set; } = 1.0f;
    public Backdrop BackdropMode { get; set; } = Backdrop.None;
    public bool CloseToTray { get; set; } = true;
    public UpdateChannelPreference UpdateChannel { get; set; } = UpdateChannelPreference.Stable;
    public bool AutoCheckUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
}

public sealed class UiPreferencesStore
{
    private readonly string _filePath;

    public UiPreferencesStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Utils.GetConfigPath("vanadium_ui.json")
            : filePath;
    }

    public string FilePath => _filePath;

    public UiPreferences Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new UiPreferences();
            }

            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize(json, ThemeJsonContext.Default.UiPreferences);
            return Normalize(loaded ?? new UiPreferences());
        }
        catch
        {
            return new UiPreferences();
        }
    }

    public void Save(UiPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var normalized = Normalize(preferences);

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{_filePath}.tmp";
        var json = JsonSerializer.Serialize(normalized, ThemeJsonContext.Default.UiPreferences);
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, _filePath, overwrite: true);
    }

    private static UiPreferences Normalize(UiPreferences prefs)
    {
        prefs.FontScale = Math.Clamp(prefs.FontScale, 0.85f, 1.35f);
        return prefs;
    }
}
