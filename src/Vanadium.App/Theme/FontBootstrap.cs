using CuiSharp;

namespace Vanadium.App.Theme;

public sealed class FontBootstrap
{
    public const string EmbeddedEmojiResourceName = "Vanadium.App.Assets.Twemoji.Mozilla.ttf";

    private static readonly byte[]? EmbeddedEmojiBytes = LoadEmbeddedEmojiFontBytes();

    public static bool HasEmbeddedEmojiFont => EmbeddedEmojiBytes is { Length: > 0 };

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
            var loaded = false;
            if (EmbeddedEmojiBytes is { Length: > 0 })
            {
                loaded = ui.EmojiFontLoadMemory(EmbeddedEmojiBytes, copy: true);
            }

            if (!loaded)
            {
                ui.EmojiFontLoadSystem();
            }
        }

        var fallbackCount = ui.UseSystemFontFallbacks();
        if (fallbackCount != state.LastFallbackCount)
        {
            state.LastFallbackCount = fallbackCount;
            ui.RequestRedraw();
        }
    }

    public static byte[]? LoadEmbeddedEmojiFontBytes()
    {
        var asm = typeof(FontBootstrap).Assembly;
        using var stream = asm.GetManifestResourceStream(EmbeddedEmojiResourceName);
        if (stream is null)
        {
            return null;
        }

        using var ms = new MemoryStream((int)(stream.CanSeek ? stream.Length : 0));
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
