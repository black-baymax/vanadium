using CuiSharp;
using CuiSharp.Hosting;

namespace Vanadium.App;

public sealed class AppRootComponent : Component
{
    public override string Title => "Vanadium";

    protected override void Draw(Ui ui)
    {
        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 24, Gap = 12 }))
        {
            ui.Heading("Vanadium", 2);
            ui.Text("CuiSharp + ServiceLib foundation ready.", new TextOpts { Color = Color.TextSecondary });
        }
    }
}
