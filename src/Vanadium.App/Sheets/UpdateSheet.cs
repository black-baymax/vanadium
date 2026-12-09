using CuiSharp;
using Vanadium.App.Shell;
using Vanadium.App.Updates;

namespace Vanadium.App.Sheets;

public sealed class UpdateSheet
{
    private readonly AppUpdateService _service;
    private bool _open;

    public UpdateSheet(AppUpdateService service)
    {
        _service = service;
    }

    public bool IsOpen => _open;

    public void Open(AppShell shell)
    {
        _open = true;
        if (_service.Status.Phase is UpdatePhase.Idle or UpdatePhase.UpToDate or UpdatePhase.Failed)
        {
            _ = _service.CheckForUpdatesAsync(
                shell.Preferences.UpdateChannel,
                shell.Preferences.SkippedUpdateVersion,
                userInitiated: true);
        }
    }

    public void Draw(Ui ui, AppShell shell)
    {
        if (!_open)
        {
            return;
        }

        var st = _service.Status;
        var title = st.TargetVersion is not null ? $"Update Available — v{st.TargetVersion}" : "Software Update";

        using var sheet = ui.Sheet(title, ref _open, new SheetOpts
        {
            Side = Side.Right,
            Size = 480f,
            Description = $"Current version: v{st.CurrentVersion}",
        });

        if (!sheet.Open)
        {
            return;
        }

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Gap = 12 }))
        {
            var bannerTone = st.Phase switch
            {
                UpdatePhase.Available or UpdatePhase.ReadyToInstall => Tone.Accent,
                UpdatePhase.UpToDate => Tone.Success,
                UpdatePhase.ManualRequired => Tone.Warning,
                UpdatePhase.Failed => Tone.Danger,
                _ => Tone.Info,
            };

            if (!string.IsNullOrEmpty(st.DetailMessage))
            {
                ui.Alert(st.DetailMessage, new AlertOpts { Tone = bannerTone, Dismissible = false });
            }

            if (st.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying)
            {
                ui.Progress(st.Progress, new ProgressOpts { Width = Size.Fill });
            }

            if (st.SelectedAsset is { } asset)
            {
                ui.Text($"Package: {asset.Name} ({asset.SizeBytes / (1024f * 1024f):0.1} MB)",
                    new TextOpts { Size = 12f, Font = Font.Mono, Color = Color.TextSecondary });
            }

            if (!string.IsNullOrWhiteSpace(st.ReleaseNotes))
            {
                ui.Separator();
                ui.Text("Release Notes", new TextOpts { Font = Font.Medium, Size = 13f });
                using (ui.Scroll(new ScrollOpts { Id = "upd-notes-scroll", Width = Size.Fill, Height = Size.Fill }))
                {
                    ui.Markdown("upd-notes", st.ReleaseNotes, new MarkdownOpts { Width = Size.Fill });
                }
            }
            else
            {
                ui.Spacer();
            }

            ui.Separator();
            using (ui.Row(new Box { Width = Size.Fill, PadTop = 6, Gap = 8, Justify = Justify.End }))
            {
                if (st.Phase == UpdatePhase.Available && st.TargetVersion is not null)
                {
                    if (ui.Button("Skip Version", new ButtonOpts { Variant = ButtonVariant.Ghost }))
                    {
                        shell.Preferences.SkippedUpdateVersion = st.TargetVersion;
                        shell.SavePreferences();
                        _open = false;
                    }
                }

                if (st.Phase == UpdatePhase.ManualRequired && !string.IsNullOrEmpty(st.ReleasePageUrl))
                {
                    if (ui.Button("Open Release Page", new ButtonOpts { Icon = Icons.ExternalLink, Variant = ButtonVariant.Primary }))
                    {
                        CuiWindow.OpenUrl(st.ReleasePageUrl);
                    }
                }

                if (ui.Button("Check Now", new ButtonOpts
                {
                    Icon = Icons.RefreshCw,
                    Variant = ButtonVariant.Outline,
                    Disabled = st.Phase is UpdatePhase.Checking or UpdatePhase.Downloading,
                }))
                {
                    _ = _service.CheckForUpdatesAsync(
                        shell.Preferences.UpdateChannel,
                        shell.Preferences.SkippedUpdateVersion,
                        userInitiated: true);
                }

                if (st.Phase == UpdatePhase.Available)
                {
                    if (ui.Button("Install & Restart", new ButtonOpts { Icon = Icons.Download, Variant = ButtonVariant.Primary }))
                    {
                        _ = InstallAndExitAsync();
                    }
                }
            }
        }
    }

    private async Task InstallAndExitAsync()
    {
        var launched = await _service.DownloadVerifyAndLaunchUpdaterAsync();
        if (launched)
        {
            Environment.Exit(0);
        }
    }
}
