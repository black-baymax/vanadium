using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CuiSharp;
using ServiceLib.Common;
using CTheme = CuiSharp.Theme;

namespace Vanadium.App.Theme;

public sealed record AppThemePalette(
    AppThemeId Id,
    string Name,
    string Subtitle,
    CTheme Mode,
    Color Background,
    Color Surface,
    Color SurfaceRaised,
    Color SurfaceMuted,
    Color Foreground,
    Color TextSecondary,
    Color TextMuted,
    Color Border,
    Color BorderSubtle,
    Color BorderStrong,
    Color Accent,
    Color AccentStrong,
    Color AccentSubtle,
    Color AccentForeground,
    Color Hover,
    Color Active,
    Color Success,
    Color Warning,
    Color Danger,
    Color Info,
    Color GradientGlow,
    Color CardWashTop,
    Color CardWashBottom)
{
    public string CacheKey =>
        $"{Id}:{Name}:{(int)Mode}:{Background}:{Accent}:{GradientGlow}:{CardWashTop}";
}

public sealed class CustomThemeJson
{
    public string Name { get; set; } = "Custom";
    public string Subtitle { get; set; } = "User theme";
    public string Mode { get; set; } = "Dark";
    public string Background { get; set; } = "#0B1413";
    public string Surface { get; set; } = "#111D1B";
    public string SurfaceRaised { get; set; } = "#172724";
    public string SurfaceMuted { get; set; } = "#0F1A18";
    public string Foreground { get; set; } = "#ECFDF5";
    public string TextSecondary { get; set; } = "#A7C4BE";
    public string TextMuted { get; set; } = "#6E8E87";
    public string Border { get; set; } = "#223935";
    public string BorderSubtle { get; set; } = "#1B2E2B";
    public string BorderStrong { get; set; } = "#2E4E48";
    public string Accent { get; set; } = "#14B8A6";
    public string AccentStrong { get; set; } = "#0D9488";
    public string AccentSubtle { get; set; } = "#13322E";
    public string AccentForeground { get; set; } = "#041210";
    public string Hover { get; set; } = "#182A27";
    public string Active { get; set; } = "#1E3531";
    public string Success { get; set; } = "#22C55E";
    public string Warning { get; set; } = "#F59E0B";
    public string Danger { get; set; } = "#EF4444";
    public string Info { get; set; } = "#38BDF8";
    public string GradientGlow { get; set; } = "#14B8A6";
}

public static class ThemeEngine
{
    private static readonly IReadOnlyDictionary<AppThemeId, AppThemePalette> BuiltInPalettes =
        new Dictionary<AppThemeId, AppThemePalette>
        {
            // 1. Flux Clean (Default Light - loyal to FluxDown white/cool-grey)
            [AppThemeId.FluxClean] = new(
                Id: AppThemeId.FluxClean,
                Name: "Flux Clean",
                Subtitle: "Crisp white & cool grey",
                Mode: CTheme.Light,
                Background: Color.Rgb(0xF5F6F8),
                Surface: Color.Rgb(0xFFFFFF),
                SurfaceRaised: Color.Rgb(0xFFFFFF),
                SurfaceMuted: Color.Rgb(0xEFF1F5),
                Foreground: Color.Rgb(0x111827),
                TextSecondary: Color.Rgb(0x4B5563),
                TextMuted: Color.Rgb(0x8B93A1),
                Border: Color.Rgb(0xE2E6ED),
                BorderSubtle: Color.Rgb(0xECEFF4),
                BorderStrong: Color.Rgb(0xCBD5E1),
                Accent: Color.Rgb(0x2563EB),
                AccentStrong: Color.Rgb(0x1D4ED8),
                AccentSubtle: Color.Rgb(0xEAF1FF),
                AccentForeground: Color.Rgb(0xFFFFFF),
                Hover: Color.Rgb(0xEEF2F7),
                Active: Color.Rgb(0xE2E9F5),
                Success: Color.Rgb(0x16A34A),
                Warning: Color.Rgb(0xD97706),
                Danger: Color.Rgb(0xDC2626),
                Info: Color.Rgb(0x0284C7),
                GradientGlow: Color.Rgb(0x3B82F6),
                CardWashTop: Color.Rgb(0xEFF6FF),
                CardWashBottom: Color.Rgb(0xFFFFFF)),

            // 2. Cream & Ember (Warm ivory / stone / terracotta orange)
            [AppThemeId.CreamEmber] = new(
                Id: AppThemeId.CreamEmber,
                Name: "Cream & Ember",
                Subtitle: "Warm ivory & terracotta",
                Mode: CTheme.Light,
                Background: Color.Rgb(0xF6F1E9),
                Surface: Color.Rgb(0xFFFDF9),
                SurfaceRaised: Color.Rgb(0xFFFFFF),
                SurfaceMuted: Color.Rgb(0xEFE8DC),
                Foreground: Color.Rgb(0x1F1A16),
                TextSecondary: Color.Rgb(0x61564C),
                TextMuted: Color.Rgb(0x96897D),
                Border: Color.Rgb(0xE4DACE),
                BorderSubtle: Color.Rgb(0xECE4DA),
                BorderStrong: Color.Rgb(0xCEBFB0),
                Accent: Color.Rgb(0xE05D26),
                AccentStrong: Color.Rgb(0xC24A19),
                AccentSubtle: Color.Rgb(0xFDECE3),
                AccentForeground: Color.Rgb(0xFFFFFF),
                Hover: Color.Rgb(0xF2EAE0),
                Active: Color.Rgb(0xEADCD0),
                Success: Color.Rgb(0x15803D),
                Warning: Color.Rgb(0xD97706),
                Danger: Color.Rgb(0xDC2626),
                Info: Color.Rgb(0x0284C7),
                GradientGlow: Color.Rgb(0xF97316),
                CardWashTop: Color.Rgb(0xFFF3EB),
                CardWashBottom: Color.Rgb(0xFFFDF9)),

            // 3. Mist & Emerald (Light grey / pure white cards / deep emerald)
            [AppThemeId.MistEmerald] = new(
                Id: AppThemeId.MistEmerald,
                Name: "Mist & Emerald",
                Subtitle: "Light grey & emerald",
                Mode: CTheme.Light,
                Background: Color.Rgb(0xEFF3F2),
                Surface: Color.Rgb(0xFFFFFF),
                SurfaceRaised: Color.Rgb(0xFFFFFF),
                SurfaceMuted: Color.Rgb(0xE6ECEA),
                Foreground: Color.Rgb(0x10201E),
                TextSecondary: Color.Rgb(0x475E5A),
                TextMuted: Color.Rgb(0x7E9490),
                Border: Color.Rgb(0xD8E2E0),
                BorderSubtle: Color.Rgb(0xE5ECEA),
                BorderStrong: Color.Rgb(0xBDCBC8),
                Accent: Color.Rgb(0x0D9488),
                AccentStrong: Color.Rgb(0x0F766E),
                AccentSubtle: Color.Rgb(0xE3F7F4),
                AccentForeground: Color.Rgb(0xFFFFFF),
                Hover: Color.Rgb(0xE8EFEE),
                Active: Color.Rgb(0xDCE8E6),
                Success: Color.Rgb(0x10B981),
                Warning: Color.Rgb(0xD97706),
                Danger: Color.Rgb(0xDC2626),
                Info: Color.Rgb(0x0284C7),
                GradientGlow: Color.Rgb(0x14B8A6),
                CardWashTop: Color.Rgb(0xECFDF9),
                CardWashBottom: Color.Rgb(0xFFFFFF)),

            // 4. Oryxis Emerald (Default Dark - deep obsidian-teal & glowing teal)
            [AppThemeId.OryxisEmerald] = new(
                Id: AppThemeId.OryxisEmerald,
                Name: "Oryxis Emerald",
                Subtitle: "Obsidian teal & glow",
                Mode: CTheme.Dark,
                Background: Color.Rgb(0x0A1312),
                Surface: Color.Rgb(0x101C1B),
                SurfaceRaised: Color.Rgb(0x162624),
                SurfaceMuted: Color.Rgb(0x0E1817),
                Foreground: Color.Rgb(0xECFDF8),
                TextSecondary: Color.Rgb(0x9BBAB4),
                TextMuted: Color.Rgb(0x64827C),
                Border: Color.Rgb(0x213633),
                BorderSubtle: Color.Rgb(0x192B28),
                BorderStrong: Color.Rgb(0x2E4A46),
                Accent: Color.Rgb(0x14B8A6),
                AccentStrong: Color.Rgb(0x2DD4BF),
                AccentSubtle: Color.Rgb(0x13332F),
                AccentForeground: Color.Rgb(0x041513),
                Hover: Color.Rgb(0x162725),
                Active: Color.Rgb(0x1D3330),
                Success: Color.Rgb(0x22C55E),
                Warning: Color.Rgb(0xF59E0B),
                Danger: Color.Rgb(0xF87171),
                Info: Color.Rgb(0x38BDF8),
                GradientGlow: Color.Rgb(0x14B8A6),
                CardWashTop: Color.Rgb(0x162B28),
                CardWashBottom: Color.Rgb(0x101C1B)),

            // 5. Carbon & Amber (Warm graphite & warm amber-orange)
            [AppThemeId.CarbonAmber] = new(
                Id: AppThemeId.CarbonAmber,
                Name: "Carbon & Amber",
                Subtitle: "Warm graphite & amber",
                Mode: CTheme.Dark,
                Background: Color.Rgb(0x111113),
                Surface: Color.Rgb(0x18181B),
                SurfaceRaised: Color.Rgb(0x202025),
                SurfaceMuted: Color.Rgb(0x141417),
                Foreground: Color.Rgb(0xFAFAFA),
                TextSecondary: Color.Rgb(0xB4B4BC),
                TextMuted: Color.Rgb(0x767680),
                Border: Color.Rgb(0x2A2A31),
                BorderSubtle: Color.Rgb(0x222228),
                BorderStrong: Color.Rgb(0x3A3A44),
                Accent: Color.Rgb(0xF59E0B),
                AccentStrong: Color.Rgb(0xFBBF24),
                AccentSubtle: Color.Rgb(0x32250D),
                AccentForeground: Color.Rgb(0x171003),
                Hover: Color.Rgb(0x222227),
                Active: Color.Rgb(0x2B2B32),
                Success: Color.Rgb(0x22C55E),
                Warning: Color.Rgb(0xF59E0B),
                Danger: Color.Rgb(0xF87171),
                Info: Color.Rgb(0x38BDF8),
                GradientGlow: Color.Rgb(0xF97316),
                CardWashTop: Color.Rgb(0x241E15),
                CardWashBottom: Color.Rgb(0x18181B)),

            // 6. Midnight Violet (Deep zinc & electric violet)
            [AppThemeId.MidnightViolet] = new(
                Id: AppThemeId.MidnightViolet,
                Name: "Midnight Violet",
                Subtitle: "Deep zinc & indigo",
                Mode: CTheme.Dark,
                Background: Color.Rgb(0x0C0D12),
                Surface: Color.Rgb(0x13151D),
                SurfaceRaised: Color.Rgb(0x1A1D28),
                SurfaceMuted: Color.Rgb(0x101219),
                Foreground: Color.Rgb(0xF4F4FB),
                TextSecondary: Color.Rgb(0xA6AAC2),
                TextMuted: Color.Rgb(0x6D728E),
                Border: Color.Rgb(0x242838),
                BorderSubtle: Color.Rgb(0x1D202D),
                BorderStrong: Color.Rgb(0x343A50),
                Accent: Color.Rgb(0x8B5CF6),
                AccentStrong: Color.Rgb(0xA78BFA),
                AccentSubtle: Color.Rgb(0x231B3E),
                AccentForeground: Color.Rgb(0xFFFFFF),
                Hover: Color.Rgb(0x1B1E2B),
                Active: Color.Rgb(0x232738),
                Success: Color.Rgb(0x22C55E),
                Warning: Color.Rgb(0xF59E0B),
                Danger: Color.Rgb(0xF87171),
                Info: Color.Rgb(0x38BDF8),
                GradientGlow: Color.Rgb(0x8B5CF6),
                CardWashTop: Color.Rgb(0x1C192E),
                CardWashBottom: Color.Rgb(0x13151D)),
        };

    public static IReadOnlyList<AppThemePalette> Presets { get; } =
    [
        BuiltInPalettes[AppThemeId.FluxClean],
        BuiltInPalettes[AppThemeId.CreamEmber],
        BuiltInPalettes[AppThemeId.MistEmerald],
        BuiltInPalettes[AppThemeId.OryxisEmerald],
        BuiltInPalettes[AppThemeId.CarbonAmber],
        BuiltInPalettes[AppThemeId.MidnightViolet],
    ];

    public static AppThemePalette GetPalette(AppThemeId id, string? customThemeFile = null, string? themesDir = null)
    {
        if (id == AppThemeId.Custom && !string.IsNullOrWhiteSpace(customThemeFile))
        {
            var custom = TryLoadCustomPalette(customThemeFile, themesDir);
            if (custom is not null)
            {
                return custom;
            }
        }

        return BuiltInPalettes.TryGetValue(id, out var palette)
            ? palette
            : BuiltInPalettes[AppThemeId.FluxClean];
    }

    public static AppThemePalette ResolveActivePalette(UiPreferences prefs, CTheme? systemThemeOverride = null, string? themesDir = null)
    {
        if (prefs.FollowSystemTheme && systemThemeOverride is { } sysMode)
        {
            var targetId = sysMode == CTheme.Dark ? prefs.PreferredDarkTheme : prefs.PreferredLightTheme;
            return GetPalette(targetId, prefs.CustomThemeFile, themesDir);
        }

        return GetPalette(prefs.ThemeId, prefs.CustomThemeFile, themesDir);
    }

    public static AppThemePalette? TryLoadCustomPalette(string fileName, string? themesDir = null)
    {
        try
        {
            var baseDir = string.IsNullOrWhiteSpace(themesDir)
                ? Utils.GetConfigPath("themes")
                : themesDir;
            var fullPath = Path.IsPathRooted(fileName) ? fileName : Path.Combine(baseDir, fileName);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var json = File.ReadAllText(fullPath);
            var dto = JsonSerializer.Deserialize(json, ThemeJsonContext.Default.CustomThemeJson);
            if (dto is null)
            {
                return null;
            }

            var mode = string.Equals(dto.Mode, "Light", StringComparison.OrdinalIgnoreCase)
                ? CTheme.Light
                : CTheme.Dark;

            var accent = ParseHex(dto.Accent, Color.Rgb(0x14B8A6));
            var surface = ParseHex(dto.Surface, Color.Rgb(0x101C1B));
            var surfaceRaised = ParseHex(dto.SurfaceRaised, surface);

            return new AppThemePalette(
                Id: AppThemeId.Custom,
                Name: string.IsNullOrWhiteSpace(dto.Name) ? Path.GetFileNameWithoutExtension(fullPath) : dto.Name,
                Subtitle: string.IsNullOrWhiteSpace(dto.Subtitle) ? "Custom JSON theme" : dto.Subtitle,
                Mode: mode,
                Background: ParseHex(dto.Background, Color.Rgb(0x0A1312)),
                Surface: surface,
                SurfaceRaised: surfaceRaised,
                SurfaceMuted: ParseHex(dto.SurfaceMuted, surface),
                Foreground: ParseHex(dto.Foreground, Color.Rgb(0xECFDF8)),
                TextSecondary: ParseHex(dto.TextSecondary, Color.Rgb(0x9BBAB4)),
                TextMuted: ParseHex(dto.TextMuted, Color.Rgb(0x64827C)),
                Border: ParseHex(dto.Border, Color.Rgb(0x213633)),
                BorderSubtle: ParseHex(dto.BorderSubtle, Color.Rgb(0x192B28)),
                BorderStrong: ParseHex(dto.BorderStrong, Color.Rgb(0x2E4A46)),
                Accent: accent,
                AccentStrong: ParseHex(dto.AccentStrong, accent),
                AccentSubtle: ParseHex(dto.AccentSubtle, Color.Rgb(0x13332F)),
                AccentForeground: ParseHex(dto.AccentForeground, Color.Rgb(0x041513)),
                Hover: ParseHex(dto.Hover, surfaceRaised),
                Active: ParseHex(dto.Active, surfaceRaised),
                Success: ParseHex(dto.Success, Color.Rgb(0x22C55E)),
                Warning: ParseHex(dto.Warning, Color.Rgb(0xF59E0B)),
                Danger: ParseHex(dto.Danger, Color.Rgb(0xEF4444)),
                Info: ParseHex(dto.Info, Color.Rgb(0x38BDF8)),
                GradientGlow: ParseHex(dto.GradientGlow, accent),
                CardWashTop: surfaceRaised,
                CardWashBottom: surface);
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<string> DiscoverCustomThemeFiles(string? themesDir = null)
    {
        try
        {
            var baseDir = string.IsNullOrWhiteSpace(themesDir)
                ? Utils.GetConfigPath("themes")
                : themesDir;
            if (!Directory.Exists(baseDir))
            {
                return [];
            }

            return Directory.EnumerateFiles(baseDir, "*.json")
                .Select(Path.GetFileName)
                .Where(static name => !string.IsNullOrEmpty(name))
                .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()!;
        }
        catch
        {
            return [];
        }
    }

    public static void Apply(Ui ui, AppThemePalette palette, float fontScale, ref string? lastAppliedKey)
    {
        // Only change ui.Theme when the Light/Dark mode differs so CUI doesn't reset custom tokens on subsequent frames.
        if (ui.Theme != palette.Mode)
        {
            ui.Theme = palette.Mode;
            lastAppliedKey = null;
        }

        var style = ui.Style;
        style.FontScale = Math.Clamp(fontScale, 0.85f, 1.35f);

        var expectedKey = $"{palette.CacheKey}:{style.FontScale:0.##}";
        if (string.Equals(lastAppliedKey, expectedKey, StringComparison.Ordinal))
        {
            return;
        }

        style.RadiusControl = 8f;
        style.RadiusPanel = 12f;
        style.RadiusSurface = 14f;
        style.ControlSm = 28f;
        style.ControlMd = 34f;
        style.ControlLg = 40f;

        style[Token.Background] = palette.Background;
        style[Token.Surface] = palette.Surface;
        style[Token.SurfaceRaised] = palette.SurfaceRaised;
        style[Token.SurfaceMuted] = palette.SurfaceMuted;
        style[Token.Foreground] = palette.Foreground;
        style[Token.TextSecondary] = palette.TextSecondary;
        style[Token.TextMuted] = palette.TextMuted;
        style[Token.Border] = palette.Border;
        style[Token.BorderSubtle] = palette.BorderSubtle;
        style[Token.BorderStrong] = palette.BorderStrong;
        style[Token.Accent] = palette.Accent;
        style[Token.AccentStrong] = palette.AccentStrong;
        style[Token.AccentSubtle] = palette.AccentSubtle;
        style[Token.AccentForeground] = palette.AccentForeground;
        style[Token.Hover] = palette.Hover;
        style[Token.Active] = palette.Active;
        style[Token.FocusRing] = palette.Accent;
        style[Token.Success] = palette.Success;
        style[Token.Warning] = palette.Warning;
        style[Token.Danger] = palette.Danger;
        style[Token.Info] = palette.Info;
        style[Token.ControlOn] = palette.Accent;
        style[Token.ControlThumbOn] = palette.AccentForeground;
        style[Token.ControlTrack] = palette.Border;
        style[Token.ControlTrackHover] = palette.BorderStrong;

        style.ToneInfo = palette.Info;
        style.ToneTeal = palette.Accent;

        lastAppliedKey = expectedKey;
    }

    public static Color ParseHex(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#"))
        {
            span = span[1..];
        }

        if (span.Length == 6 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.Rgb(rgb);
        }

        if (span.Length == 8 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
        {
            return Color.Rgba(rgba);
        }

        return fallback;
    }
}
