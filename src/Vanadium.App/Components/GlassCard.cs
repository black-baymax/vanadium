using CuiSharp;
using Vanadium.App.Theme;

namespace Vanadium.App.Components;

public static class GlassCardUi
{
    public static void DrawGlassCard(
        this Ui ui,
        string id,
        GradientWashCache washes,
        bool enableGlassWash,
        DrawFn content,
        bool selected = false,
        bool active = false,
        float radius = 12f,
        float pad = 14f,
        float gap = 8f,
        Size? width = null,
        Color? customWashTint = null)
    {
        _ = washes;
        _ = enableGlassWash;
        _ = customWashTint;

        var borderColor = active
            ? Color.Accent
            : selected
                ? Color.BorderStrong
                : Color.FromToken(Token.BorderSubtle);

        var bg = active
            ? Color.FromToken(Token.AccentSubtle)
            : selected
                ? Color.FromToken(Token.Active)
                : Color.Surface;

        using (ui.Id(id))
        using (ui.Column(new Box
        {
            Id = id,
            Width = width ?? Size.Fill,
            Bg = bg,
            Border = active ? 1.5f : 1f,
            BorderColor = borderColor,
            Radius = radius,
            Pad = pad,
            Gap = gap,
            Clip = true,
        }))
        {
            content(ui);
        }
    }
}
