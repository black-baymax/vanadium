using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Handler.Data;
using ServiceLib.Manager;
using ServiceLib.ViewModels;
using Vanadium.App.State;

namespace Vanadium.App.Sheets;

public sealed class BackupRestoreSheet
{
    private bool _open;
    private string _webDavUrl = string.Empty;
    private string _webDavUser = string.Empty;
    private string _webDavPass = string.Empty;
    private string _webDavDir = "Vanadium";
    private string _statusMessage = string.Empty;
    private bool _busy;

    public bool IsOpen => _open;

    public void Open(IBackendBridge bridge)
    {
        var wd = bridge.Config?.WebDavItem;
        _webDavUrl = wd?.Url ?? string.Empty;
        _webDavUser = wd?.UserName ?? string.Empty;
        _webDavPass = wd?.Password ?? string.Empty;
        _webDavDir = string.IsNullOrWhiteSpace(wd?.DirName) ? "Vanadium" : wd.DirName;
        _statusMessage = string.Empty;
        _open = true;
    }

    public void Draw(Ui ui, IBackendBridge bridge)
    {
        if (!_open)
        {
            return;
        }

        using var sheet = ui.Sheet("Backup & WebDAV Sync", ref _open, new SheetOpts { Side = Side.Right, Size = 440f });
        if (!sheet.Open)
        {
            return;
        }

        using (ui.Column(new Box { Width = Size.Fill, Gap = 12 }))
        {
            if (!string.IsNullOrEmpty(_statusMessage))
            {
                ui.Alert(_statusMessage, new AlertOpts { Tone = Tone.Info });
            }

            ui.Text("LOCAL BACKUP", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
            using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
            {
                if (ui.Button("Export Backup ZIP", new ButtonOpts { Icon = Icons.Download, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    var picked = ui.Window?.PickFile(new FileDialogOpts
                    {
                        Kind = FileDialogKind.Save,
                        Title = "Save Vanadium Backup",
                        FilterName = "ZIP Archive",
                        Filter = "zip",
                        DefaultName = $"vanadium_backup_{DateTime.Now:yyyyMMdd}.zip",
                    });

                    if (picked is { Picked: true, Path: { } path })
                    {
                        _ = RunLocalBackupAsync(path);
                    }
                }

                if (ui.Button("Restore Backup ZIP", new ButtonOpts { Icon = Icons.Upload, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    var picked = ui.Window?.PickFile(new FileDialogOpts
                    {
                        Kind = FileDialogKind.Open,
                        Title = "Restore Vanadium Backup",
                        FilterName = "ZIP Archive",
                        Filter = "zip",
                    });

                    if (picked is { Picked: true, Path: { } path })
                    {
                        _ = RunLocalRestoreAsync(path, bridge);
                    }
                }
            }

            ui.Separator();
            ui.Text("WEBDAV SYNC", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
            ui.Input("wd-url", ref _webDavUrl, new InputOpts { Label = "WebDAV Server URL", Placeholder = "https://dav.example.com", Width = Size.Fill });
            ui.Input("wd-user", ref _webDavUser, new InputOpts { Label = "Username", Width = Size.Fill });
            ui.Input("wd-pass", ref _webDavPass, new InputOpts { Label = "Password / App Token", Password = true, Width = Size.Fill });
            ui.Input("wd-dir", ref _webDavDir, new InputOpts { Label = "Remote Folder", Width = Size.Fill });

            using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
            {
                if (ui.Button("Test Connection", new ButtonOpts { Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    SyncWebDavToConfig(bridge);
                    _ = RunWebDavTestAsync();
                }

                if (ui.Button("Upload", new ButtonOpts { Icon = Icons.Upload, Variant = ButtonVariant.Primary, Disabled = _busy }))
                {
                    SyncWebDavToConfig(bridge);
                    _ = RunWebDavUploadAsync();
                }

                if (ui.Button("Download", new ButtonOpts { Icon = Icons.Download, Variant = ButtonVariant.Outline, Disabled = _busy }))
                {
                    SyncWebDavToConfig(bridge);
                    _ = RunWebDavDownloadAsync(bridge);
                }
            }
        }
    }

    private void SyncWebDavToConfig(IBackendBridge bridge)
    {
        if (bridge.Config is null)
        {
            return;
        }

        bridge.Config.WebDavItem.Url = _webDavUrl.Trim();
        bridge.Config.WebDavItem.UserName = _webDavUser.Trim();
        bridge.Config.WebDavItem.Password = _webDavPass;
        bridge.Config.WebDavItem.DirName = _webDavDir.Trim();
        _ = bridge.SaveConfigAsync();
    }

    private async Task RunLocalBackupAsync(string path)
    {
        _busy = true;
        try
        {
            var ok = await Task.Run(() => FileUtils.CreateFromDirectory(Utils.GetConfigPath(), path));
            _statusMessage = ok ? $"Saved backup to {path}" : "Backup failed.";
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RunLocalRestoreAsync(string path, IBackendBridge bridge)
    {
        _busy = true;
        try
        {
            var ok = await Task.Run(() => FileUtils.ZipExtractToFile(path, Utils.GetConfigPath(), string.Empty));
            if (ok)
            {
                ConfigTextHandler.Init();
            }

            await bridge.RefreshServersAsync();
            _statusMessage = ok ? "Restored configuration successfully." : "Restore failed.";
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RunWebDavTestAsync()
    {
        _busy = true;
        try
        {
            var ok = await WebDavManager.Instance.CheckConnection();
            _statusMessage = ok ? "WebDAV connection succeeded." : $"WebDAV failed: {WebDavManager.Instance.GetLastError()}";
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RunWebDavUploadAsync()
    {
        _busy = true;
        try
        {
            var localZip = Utils.GetTempPath("webdav_upload.zip");
            if (FileUtils.CreateFromDirectory(Utils.GetConfigPath(), localZip))
            {
                var ok = await WebDavManager.Instance.PutFile(localZip);
                _statusMessage = ok ? "Uploaded backup to WebDAV." : WebDavManager.Instance.GetLastError();
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RunWebDavDownloadAsync(IBackendBridge bridge)
    {
        _busy = true;
        try
        {
            var localZip = Utils.GetTempPath("webdav_download.zip");
            var ok = await WebDavManager.Instance.GetRawFile(localZip);
            if (ok && File.Exists(localZip))
            {
                await RunLocalRestoreAsync(localZip, bridge);
            }
            else
            {
                _statusMessage = WebDavManager.Instance.GetLastError();
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
