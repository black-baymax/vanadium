using System.Globalization;
using System.Text;
using CuiSharp;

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
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsSurrogate(c) || c >= '\u2000')
            {
                if (char.IsHighSurrogate(c))
                {
                    return true;
                }

                if (IsEmojiCodePoint(c) || c == '\uFE0F' || c == '\u200D' || c == '\u20E3')
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static IReadOnlyList<TextSegment> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var segments = new List<TextSegment>();
        var textRun = new StringBuilder();
        var enumerator = StringInfo.GetTextElementEnumerator(text);

        while (enumerator.MoveNext())
        {
            var cluster = enumerator.GetTextElement();
            if (TryGetFlagCode(cluster, out var flagCode))
            {
                FlushText(segments, textRun);
                segments.Add(new TextSegment(SegmentKind.Flag, cluster, flagCode));
            }
            else if (IsEmojiCluster(cluster))
            {
                FlushText(segments, textRun);
                segments.Add(new TextSegment(SegmentKind.Emoji, cluster));
            }
            else
            {
                textRun.Append(cluster);
            }
        }

        FlushText(segments, textRun);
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

    private static void FlushText(List<TextSegment> segments, StringBuilder textRun)
    {
        if (textRun.Length == 0)
        {
            return;
        }

        segments.Add(new TextSegment(SegmentKind.Text, textRun.ToString()));
        textRun.Clear();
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

    private static bool IsEmojiCluster(string cluster)
    {
        for (var i = 0; i < cluster.Length; i++)
        {
            var cp = char.ConvertToUtf32(cluster, i);
            if (char.IsSurrogatePair(cluster, i))
            {
                i++;
            }

            if (cp is 0xFE0F or 0x200D or 0x20E3 || IsEmojiCodePoint(cp))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsEmojiCodePoint(int cp)
        => cp is (>= 0x1F300 and <= 0x1FAFF)
            or (>= 0x1F000 and <= 0x1F02F)
            or (>= 0x1F0A0 and <= 0x1F0FF)
            or (>= 0x2600 and <= 0x27BF)
            or (>= 0x231A and <= 0x23FF)
            or (>= 0x2B05 and <= 0x2B55)
            or 0x3030
            or 0x303D
            or 0x3297
            or 0x3299;
}
