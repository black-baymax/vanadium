extern alias EmojiTextLib;
using CuiSharp;
using UnicodeEmoji = EmojiTextLib::EmojiText.Emoji;

namespace Vanadium.App.Components;

public static class EmojiText
{
    public enum SegmentKind
    {
        Text,
        Emoji,
        Flag,
    }

    public readonly record struct TextSegment(SegmentKind Kind, string Text, string? FlagCode = null);

    public static bool ContainsEmoji(string? text)
        => !string.IsNullOrEmpty(text) && UnicodeEmoji.HasEmoji(text);

    public static IReadOnlyList<TextSegment> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var segments = new List<TextSegment>();
        var cursor = 0;

        foreach (var match in UnicodeEmoji.EnumerateMatches(text))
        {
            if (match.Index > cursor)
            {
                segments.Add(new TextSegment(SegmentKind.Text, text[cursor..match.Index]));
            }

            if (TryGetFlagCode(match.Value, out var flagCode))
            {
                segments.Add(new TextSegment(SegmentKind.Flag, match.Value, flagCode));
            }
            else
            {
                segments.Add(new TextSegment(SegmentKind.Emoji, match.Value));
            }

            cursor = match.Index + match.Length;
        }

        if (cursor < text.Length)
        {
            segments.Add(new TextSegment(SegmentKind.Text, text[cursor..]));
        }

        return segments;
    }

    public static void Draw(Ui ui, string? text, TextOpts opts = default)
    {
        if (!ContainsEmoji(text))
        {
            ui.Text(text ?? string.Empty, opts);
            return;
        }

        var segments = Parse(text);
        if (segments.Count == 0)
        {
            ui.Text(string.Empty, opts);
            return;
        }

        if (segments.Count == 1 && segments[0].Kind == SegmentKind.Text)
        {
            ui.Text(segments[0].Text, opts);
            return;
        }

        var emojiSize = opts.Size > 0f ? opts.Size + 1.5f : 14f;
        var textOpts = opts;
        textOpts.Width = Size.Fit;
        textOpts.NoWrap = true;

        using (ui.Row(new Box { Align = Align.Center, Gap = 2 }))
        {
            for (var i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                using (ui.Id(i))
                {
                    switch (seg.Kind)
                    {
                        case SegmentKind.Text:
                            if (!string.IsNullOrEmpty(seg.Text))
                            {
                                ui.Text(seg.Text, textOpts);
                            }

                            break;

                        case SegmentKind.Emoji:
                            if (ui.EmojiSupported(seg.Text))
                            {
                                ui.Emoji(seg.Text, emojiSize);
                            }
                            else
                            {
                                ui.Text(seg.Text, textOpts);
                            }

                            break;

                        case SegmentKind.Flag:
                            if (ui.EmojiSupported(seg.Text))
                            {
                                ui.Emoji(seg.Text, emojiSize);
                            }
                            else
                            {
                                var code = seg.FlagCode ?? "GL";
                                var accent = CountryBadge.GetAccentColor(code);
                                using (ui.Box(new Box
                                {
                                    PadX = 4,
                                    PadY = 1,
                                    Bg = new Color(accent.R, accent.G, accent.B, 34),
                                    Border = 1f,
                                    BorderColor = new Color(accent.R, accent.G, accent.B, 85),
                                    Radius = 4f,
                                    Align = Align.Center,
                                    Justify = Justify.Center,
                                }))
                                {
                                    ui.Text(code, new TextOpts
                                    {
                                        Font = Font.Mono,
                                        Size = 9.5f,
                                        Color = accent,
                                        NoWrap = true,
                                    });
                                }
                            }

                            break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Draws mixed text and emoji directly using low-level draw commands (used by floating overlays such as toasts).
    /// </summary>
    public static void DrawAt(Ui ui, string? text, float x, float y, float maxWidth, Color color, float size, Font font = Font.Body)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (!ContainsEmoji(text))
        {
            using (ui.Clip(new RectF(x, y - 2f, maxWidth, size + 8f)))
            {
                ui.DrawText(text, x, y, color, size, font);
            }

            return;
        }

        var segments = Parse(text);
        var emojiSize = size + 1.5f;
        var cursorX = x;
        var limitX = x + maxWidth;

        using (ui.Clip(new RectF(x, y - 2f, maxWidth, emojiSize + 8f)))
        {
            foreach (var seg in segments)
            {
                if (cursorX >= limitX)
                {
                    break;
                }

                if (seg.Kind == SegmentKind.Text)
                {
                    if (!string.IsNullOrEmpty(seg.Text))
                    {
                        ui.DrawText(seg.Text, cursorX, y, color, size, font);
                        cursorX += ui.MeasureText(seg.Text, size, font).Width;
                    }
                }
                else if (ui.EmojiSupported(seg.Text))
                {
                    var emojiY = y + ((size - emojiSize) * 0.5f) + 1f;
                    ui.DrawEmoji(seg.Text, new RectF(cursorX, emojiY, emojiSize, emojiSize));
                    cursorX += emojiSize + 2f;
                }
                else if (seg.Kind == SegmentKind.Flag && !string.IsNullOrEmpty(seg.FlagCode))
                {
                    var accent = CountryBadge.GetAccentColor(seg.FlagCode);
                    var pillW = 20f;
                    var pillH = size + 1f;
                    var pillRect = new RectF(cursorX, y, pillW, pillH);
                    ui.DrawRect(pillRect, new Color(accent.R, accent.G, accent.B, 34), new Color(accent.R, accent.G, accent.B, 90), 1f, 3f);
                    ui.DrawText(seg.FlagCode, cursorX + 3.5f, y + 1f, accent, 9.5f, Font.Mono);
                    cursorX += pillW + 3f;
                }
                else
                {
                    ui.DrawText(seg.Text, cursorX, y, color, size, font);
                    cursorX += ui.MeasureText(seg.Text, size, font).Width;
                }
            }
        }
    }

    private static bool TryGetFlagCode(string cluster, out string code)
    {
        code = string.Empty;
        if (cluster.Length == 4 &&
            char.IsHighSurrogate(cluster[0]) && char.IsLowSurrogate(cluster[1]) &&
            char.IsHighSurrogate(cluster[2]) && char.IsLowSurrogate(cluster[3]))
        {
            var cp1 = char.ConvertToUtf32(cluster[0], cluster[1]);
            var cp2 = char.ConvertToUtf32(cluster[2], cluster[3]);
            if (cp1 is >= 0x1F1E6 and <= 0x1F1FF && cp2 is >= 0x1F1E6 and <= 0x1F1FF)
            {
                var c1 = (char)('A' + (cp1 - 0x1F1E6));
                var c2 = (char)('A' + (cp2 - 0x1F1E6));
                code = $"{c1}{c2}";
                return true;
            }
        }

        return false;
    }
}
