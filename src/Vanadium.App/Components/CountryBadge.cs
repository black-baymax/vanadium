using CuiSharp;

namespace Vanadium.App.Components;

public static class CountryBadge
{
    private static readonly (string Keyword, string Code, uint ColorHex)[] KeywordMap =
    [
        ("italy", "IT", 0x16A34A),
        ("milan", "IT", 0x16A34A),
        ("rome", "IT", 0x16A34A),
        ("it-", "IT", 0x16A34A),
        ("united states", "US", 0x2563EB),
        ("ashburn", "US", 0x2563EB),
        ("new york", "US", 0x2563EB),
        ("los angeles", "US", 0x2563EB),
        ("seattle", "US", 0x2563EB),
        ("dallas", "US", 0x2563EB),
        ("usa", "US", 0x2563EB),
        ("us-", "US", 0x2563EB),
        ("germany", "DE", 0xD97706),
        ("frankfurt", "DE", 0xD97706),
        ("de-", "DE", 0xD97706),
        ("netherlands", "NL", 0xEA580C),
        ("amsterdam", "NL", 0xEA580C),
        ("nl-", "NL", 0xEA580C),
        ("united kingdom", "GB", 0x4F46E5),
        ("london", "GB", 0x4F46E5),
        ("uk-", "GB", 0x4F46E5),
        ("france", "FR", 0x2563EB),
        ("paris", "FR", 0x2563EB),
        ("japan", "JP", 0xE11D48),
        ("tokyo", "JP", 0xE11D48),
        ("osaka", "JP", 0xE11D48),
        ("singapore", "SG", 0xDC2626),
        ("hong kong", "HK", 0xE11D48),
        ("taiwan", "TW", 0x0284C7),
        ("korea", "KR", 0x2563EB),
        ("seoul", "KR", 0x2563EB),
        ("turkey", "TR", 0xDC2626),
        ("istanbul", "TR", 0xDC2626),
        ("finland", "FI", 0x0284C7),
        ("helsinki", "FI", 0x0284C7),
        ("sweden", "SE", 0x0284C7),
        ("switzerland", "CH", 0xDC2626),
        ("zurich", "CH", 0xDC2626),
        ("canada", "CA", 0xDC2626),
        ("toronto", "CA", 0xDC2626),
        ("russia", "RU", 0x2563EB),
        ("moscow", "RU", 0x2563EB),
        ("uae", "AE", 0x16A34A),
        ("dubai", "AE", 0x16A34A),
        ("iran", "IR", 0x16A34A),
    ];

    public static (string Code, Color Accent) Extract(string? remarks, string? address = null)
    {
        if (!string.IsNullOrEmpty(remarks))
        {
            // Check Unicode regional indicator flag pairs (U+1F1E6..U+1F1FF).
            for (var i = 0; i < remarks.Length - 1; i++)
            {
                if (char.IsHighSurrogate(remarks[i]) && char.IsLowSurrogate(remarks[i + 1]))
                {
                    var cp1 = char.ConvertToUtf32(remarks[i], remarks[i + 1]);
                    if (cp1 is >= 0x1F1E6 and <= 0x1F1FF && i + 3 < remarks.Length &&
                        char.IsHighSurrogate(remarks[i + 2]) && char.IsLowSurrogate(remarks[i + 3]))
                    {
                        var cp2 = char.ConvertToUtf32(remarks[i + 2], remarks[i + 3]);
                        if (cp2 is >= 0x1F1E6 and <= 0x1F1FF)
                        {
                            var c1 = (char)('A' + (cp1 - 0x1F1E6));
                            var c2 = (char)('A' + (cp2 - 0x1F1E6));
                            var code = $"{c1}{c2}";
                            return (code, ColorForCode(code));
                        }
                    }
                }
            }

            var lower = remarks.ToLowerInvariant();
            foreach (var (keyword, code, hex) in KeywordMap)
            {
                if (lower.Contains(keyword, StringComparison.Ordinal))
                {
                    return (code, Color.Rgb(hex));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(address))
        {
            var trimmed = address.Trim();
            var dot = trimmed.LastIndexOf('.');
            if (dot > 0 && trimmed.Length - dot - 1 == 2)
            {
                var tld = trimmed[(dot + 1)..].ToUpperInvariant();
                if (tld.All(char.IsAsciiLetterUpper) && tld is not "IO" and not "CO" and not "ME" and not "TV")
                {
                    return (tld, ColorForCode(tld));
                }
            }
        }

        return ("GL", Color.Rgb(0x64748B));
    }

    public static void Draw(Ui ui, string? remarks, string? address = null)
    {
        var (code, accent) = Extract(remarks, address);
        var fill = new Color(accent.R, accent.G, accent.B, 34);
        var border = new Color(accent.R, accent.G, accent.B, 85);

        using (ui.Box(new Box
        {
            Width = Size.Px(30),
            Height = Size.Px(22),
            Align = Align.Center,
            Justify = Justify.Center,
            Bg = fill,
            Border = 1f,
            BorderColor = border,
            Radius = 6f,
        }))
        {
            ui.Text(code, new TextOpts
            {
                Font = Font.Mono,
                Size = 10f,
                Color = accent,
                NoWrap = true,
            });
        }
    }

    public static Color GetAccentColor(string code) => ColorForCode(code);

    private static Color ColorForCode(string code)
    {
        foreach (var (_, mappedCode, hex) in KeywordMap)
        {
            if (string.Equals(mappedCode, code, StringComparison.OrdinalIgnoreCase))
            {
                return Color.Rgb(hex);
            }
        }

        return Color.Rgb(0x0EA5E9);
    }
}
