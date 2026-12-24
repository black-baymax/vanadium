using CuiSharp;
using QRCoder;

namespace Vanadium.App.Sheets;

public sealed class QrShareDialog
{
    private struct QrTextureState
    {
        public ulong Texture;
        public int UriHash;
    }

    private bool _open;
    private string _title = string.Empty;
    private string _uri = string.Empty;

    public bool IsOpen => _open;

    public void Open(string title, string shareUri)
    {
        _title = string.IsNullOrWhiteSpace(title) ? "Share Server" : title;
        _uri = shareUri;
        _open = true;
    }

    public static (int Size, byte[] Rgba) GenerateQrRgba(string content, int pixelsPerModule = 6, int quietZoneModules = 2)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        var moduleCount = modules.Count;
        var totalModules = moduleCount + (quietZoneModules * 2);
        var size = totalModules * pixelsPerModule;
        var rgba = new byte[size * size * 4];

        // Fill crisp white background
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 255;
            rgba[i + 1] = 255;
            rgba[i + 2] = 255;
            rgba[i + 3] = 255;
        }

        for (var my = 0; my < moduleCount; my++)
        {
            var row = modules[my];
            for (var mx = 0; mx < moduleCount; mx++)
            {
                if (!row[mx])
                {
                    continue;
                }

                var startX = (mx + quietZoneModules) * pixelsPerModule;
                var startY = (my + quietZoneModules) * pixelsPerModule;
                for (var py = 0; py < pixelsPerModule; py++)
                {
                    var yOffset = ((startY + py) * size + startX) * 4;
                    for (var px = 0; px < pixelsPerModule; px++)
                    {
                        var idx = yOffset + (px * 4);
                        rgba[idx] = 17;
                        rgba[idx + 1] = 24;
                        rgba[idx + 2] = 39;
                        rgba[idx + 3] = 255;
                    }
                }
            }
        }

        return (size, rgba);
    }

    public void Draw(Ui ui, Vanadium.App.Shell.ShellToastQueue? toasts = null)
    {
        if (!_open)
        {
            return;
        }

        using var dlg = ui.Dialog(_title, ref _open, new DialogOpts { Width = 390f });
        if (!dlg.Open)
        {
            return;
        }

        ref var state = ref ui.State<QrTextureState>("qr-share-tex")[0];
        var hash = StringComparer.Ordinal.GetHashCode(_uri);
        if (state.Texture == 0 || state.UriHash != hash)
        {
            if (state.Texture != 0)
            {
                ui.DestroyImage(state.Texture);
            }

            var (qrSize, rgba) = GenerateQrRgba(_uri);
            state.Texture = ui.CreateImage(qrSize, qrSize, rgba);
            state.UriHash = hash;
        }

        var tex = state.Texture;
        using (ui.Column(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
        {
            ui.Canvas("qr-preview", Size.Px(220), Size.Px(220), (paint, rect) =>
            {
                if (tex != 0)
                {
                    paint.DrawImage(tex, rect, Color.Rgb(0xFFFFFF), radius: 10f);
                }
            });

            var editableUri = _uri;
            ui.Input("qr-uri-box", ref editableUri, new InputOpts { ReadOnly = true, Width = Size.Fill });
        }

        using (ui.DialogFooter())
        {
            if (ui.Button("Copy URI", new ButtonOpts { Icon = Icons.Copy, Variant = ButtonVariant.Primary }))
            {
                ui.SetClipboard(_uri);
                if (toasts is not null)
                {
                    toasts.Enqueue("Share URI copied", Tone.Success);
                }
                else
                {
                    ui.Toast("Share URI copied", new ToastOpts { Tone = Tone.Success });
                }
            }

            if (ui.Button("Close", new ButtonOpts { Variant = ButtonVariant.Outline }))
            {
                _open = false;
            }
        }
    }
}
