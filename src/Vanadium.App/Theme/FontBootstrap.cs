using CuiSharp;

namespace Vanadium.App.Theme;

public sealed class FontBootstrap
{
    private struct FontInitState
    {
        public byte EmojiLoaded;
        public int LastFallbackCount;
    }

    public void EnsureFallbacks(Ui ui)
    {
        ref var state = ref ui.State<FontInitState>("vanadium-font-state")[0];
        if (state.EmojiLoaded == 0)
        {
            state.EmojiLoaded = 1;
            ui.EmojiFontLoadSystem();
        }

        var fallbackCount = ui.UseSystemFontFallbacks();
        if (fallbackCount != state.LastFallbackCount)
        {
            state.LastFallbackCount = fallbackCount;
            ui.RequestRedraw();
        }
    }
}
