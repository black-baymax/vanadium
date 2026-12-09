using CuiSharp;

namespace Vanadium.App.Components;

public static class StatusBadges
{
    public static void LatencyPill(Ui ui, int delayMs)
    {
        if (delayMs == 0)
        {
            ui.Badge("—", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });
            return;
        }

        if (delayMs < 0)
        {
            ui.Badge("Timeout", new BadgeOpts { Tone = Tone.Danger, Size = ControlSize.Sm });
            return;
        }

        var tone = delayMs switch
        {
            <= 150 => Tone.Success,
            <= 400 => Tone.Warning,
            _ => Tone.Danger,
        };

        ui.Badge($"{delayMs} ms", new BadgeOpts { Tone = tone, Size = ControlSize.Sm, Dot = true });
    }

    public static void ProtocolPill(Ui ui, string protocol)
    {
        var tone = protocol.ToUpperInvariant() switch
        {
            "VLESS" => Tone.Accent,
            "HYSTERIA2" or "HY2" => Tone.Violet,
            "TUIC" => Tone.Teal,
            "TROJAN" => Tone.Info,
            "VMESS" => Tone.Warning,
            "WIREGUARD" => Tone.Success,
            _ => Tone.Neutral,
        };

        ui.Badge(protocol, new BadgeOpts { Tone = tone, Size = ControlSize.Sm });
    }

    public static void StatusDot(Ui ui, Color color, float diameter = 7f)
    {
        ui.Canvas("dot", Size.Px(diameter + 2f), Size.Px(diameter + 2f), (paint, rect) =>
        {
            var resolved = paint.ColorOf(color);
            paint.DrawCircle(rect.X + (rect.W * 0.5f), rect.Y + (rect.H * 0.5f), diameter * 0.5f, resolved);
        });
    }

    public static void SparkBar(Ui ui, string id, float[] samples, float width = 64f, float height = 16f, Color? color = null)
    {
        var accent = color ?? Color.Accent;
        // Copy snapshot only up to 24 bars for lightweight canvas rendering
        var barCount = Math.Min(samples.Length, 24);
        var copy = new float[barCount];
        var start = samples.Length - barCount;
        var max = 1f;
        for (var i = 0; i < barCount; i++)
        {
            var v = MathF.Max(0f, samples[start + i]);
            copy[i] = v;
            if (v > max)
            {
                max = v;
            }
        }

        ui.Canvas(id, Size.Px(width), Size.Px(height), (paint, rect) =>
        {
            if (copy.Length == 0)
            {
                return;
            }

            var resolved = paint.ColorOf(accent);
            var bottom = new Color(resolved.R, resolved.G, resolved.B, 45);
            var gap = 1.5f;
            var barW = MathF.Max(1.5f, (rect.W - (gap * (copy.Length - 1))) / copy.Length);

            for (var i = 0; i < copy.Length; i++)
            {
                var norm = Math.Clamp(copy[i] / max, 0.08f, 1f);
                var barH = MathF.Max(2f, rect.H * norm);
                var x = rect.X + (i * (barW + gap));
                var y = rect.Y + rect.H - barH;
                paint.DrawRectGradient(new RectF(x, y, barW, barH), resolved, bottom, radius: 1f);
            }
        });
    }
}
