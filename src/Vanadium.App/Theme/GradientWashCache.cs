using CuiSharp;

namespace Vanadium.App.Theme;

/// <summary>
/// Generates and caches tiny RGBA8 procedural gradient textures in the active CUI context
/// for subtle ambient corner washes, horizontal Oryxis-style card washes, and active pill sheens.
/// </summary>
public sealed class GradientWashCache
{
    private struct NativeWashState
    {
        public ulong AmbientCorner;
        public ulong AccentCardWash;
        public ulong PrimarySheen;
        public int PaletteHash;
    }

    public ulong AmbientCornerTexture { get; private set; }
    public ulong AccentCardWashTexture { get; private set; }
    public ulong PrimarySheenTexture { get; private set; }

    public void EnsureTextures(Ui ui, AppThemePalette palette, bool enabled)
    {
        ref var state = ref ui.State<NativeWashState>("vanadium-gradient-washes")[0];

        if (!enabled)
        {
            ReleaseTextures(ui, ref state);
            AmbientCornerTexture = 0;
            AccentCardWashTexture = 0;
            PrimarySheenTexture = 0;
            return;
        }

        var expectedHash = StringComparer.Ordinal.GetHashCode(palette.CacheKey);
        if (state.PaletteHash == expectedHash &&
            state.AmbientCorner != 0 &&
            state.AccentCardWash != 0 &&
            state.PrimarySheen != 0)
        {
            AmbientCornerTexture = state.AmbientCorner;
            AccentCardWashTexture = state.AccentCardWash;
            PrimarySheenTexture = state.PrimarySheen;
            return;
        }

        ReleaseTextures(ui, ref state);

        var isLight = palette.Mode == CuiSharp.Theme.Light;
        var glow = palette.GradientGlow;

        state.AmbientCorner = CreateRadialCornerTexture(
            ui,
            width: 64,
            height: 64,
            color: glow,
            maxAlpha: isLight ? 0.055f : 0.11f);

        state.AccentCardWash = CreateHorizontalFadeTexture(
            ui,
            width: 128,
            height: 8,
            color: glow,
            leftAlpha: isLight ? 0.09f : 0.14f,
            rightAlpha: 0.00f);

        state.PrimarySheen = CreateVerticalSheenTexture(
            ui,
            width: 8,
            height: 48,
            topColor: Color.Rgb(0xFFFFFF),
            topAlpha: isLight ? 0.16f : 0.12f,
            bottomAlpha: 0.00f);

        state.PaletteHash = expectedHash;

        AmbientCornerTexture = state.AmbientCorner;
        AccentCardWashTexture = state.AccentCardWash;
        PrimarySheenTexture = state.PrimarySheen;
    }

    public void Invalidate(Ui ui)
    {
        ref var state = ref ui.State<NativeWashState>("vanadium-gradient-washes")[0];
        ReleaseTextures(ui, ref state);
        AmbientCornerTexture = 0;
        AccentCardWashTexture = 0;
        PrimarySheenTexture = 0;
    }

    private static void ReleaseTextures(Ui ui, ref NativeWashState state)
    {
        if (state.AmbientCorner != 0)
        {
            ui.DestroyImage(state.AmbientCorner);
            state.AmbientCorner = 0;
        }

        if (state.AccentCardWash != 0)
        {
            ui.DestroyImage(state.AccentCardWash);
            state.AccentCardWash = 0;
        }

        if (state.PrimarySheen != 0)
        {
            ui.DestroyImage(state.PrimarySheen);
            state.PrimarySheen = 0;
        }

        state.PaletteHash = 0;
    }

    private static ulong CreateRadialCornerTexture(Ui ui, int width, int height, Color color, float maxAlpha)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var ny = y / (float)(height - 1);
            for (var x = 0; x < width; x++)
            {
                var nx = x / (float)(width - 1);
                var dist = MathF.Sqrt((nx * nx) + (ny * ny));
                var falloff = MathF.Max(0f, 1f - dist);
                var smooth = falloff * falloff * (3f - (2f * falloff));
                var a = (byte)Math.Clamp((int)MathF.Round(smooth * maxAlpha * 255f), 0, 255);
                var idx = ((y * width) + x) * 4;
                rgba[idx] = color.R;
                rgba[idx + 1] = color.G;
                rgba[idx + 2] = color.B;
                rgba[idx + 3] = a;
            }
        }

        return ui.CreateImage(width, height, rgba);
    }

    private static ulong CreateHorizontalFadeTexture(Ui ui, int width, int height, Color color, float leftAlpha, float rightAlpha)
    {
        var rgba = new byte[width * height * 4];
        for (var x = 0; x < width; x++)
        {
            var t = x / (float)(width - 1);
            var curve = MathF.Pow(1f - t, 1.6f);
            var alpha = rightAlpha + ((leftAlpha - rightAlpha) * curve);
            var a = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);

            for (var y = 0; y < height; y++)
            {
                var idx = ((y * width) + x) * 4;
                rgba[idx] = color.R;
                rgba[idx + 1] = color.G;
                rgba[idx + 2] = color.B;
                rgba[idx + 3] = a;
            }
        }

        return ui.CreateImage(width, height, rgba);
    }

    private static ulong CreateVerticalSheenTexture(Ui ui, int width, int height, Color topColor, float topAlpha, float bottomAlpha)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var t = y / (float)(height - 1);
            var alpha = bottomAlpha + ((topAlpha - bottomAlpha) * (1f - t));
            var a = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);

            for (var x = 0; x < width; x++)
            {
                var idx = ((y * width) + x) * 4;
                rgba[idx] = topColor.R;
                rgba[idx + 1] = topColor.G;
                rgba[idx + 2] = topColor.B;
                rgba[idx + 3] = a;
            }
        }

        return ui.CreateImage(width, height, rgba);
    }
}
