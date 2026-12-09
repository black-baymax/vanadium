using CuiSharp;
using ServiceLib.Models.Entities;
using Vanadium.App.State;

namespace Vanadium.App.Sheets;

public sealed class SubEditSheet
{
    private bool _open;
    private SubItem? _editing;
    private string _remarks = string.Empty;
    private string _url = string.Empty;
    private string _moreUrl = string.Empty;
    private string _filter = string.Empty;
    private string _userAgent = string.Empty;
    private string _autoInterval = "0";
    private bool _enabled = true;
    private string? _error;

    public bool IsOpen => _open;

    public void Open(SubItem item)
    {
        _editing = item;
        _remarks = item.Remarks ?? string.Empty;
        _url = item.Url ?? string.Empty;
        _moreUrl = item.MoreUrl ?? string.Empty;
        _filter = item.Filter ?? string.Empty;
        _userAgent = item.UserAgent ?? string.Empty;
        _autoInterval = item.AutoUpdateInterval.ToString();
        _enabled = item.Enabled;
        _error = null;
        _open = true;
    }

    public bool Draw(Ui ui, IBackendBridge bridge)
    {
        if (!_open)
        {
            return false;
        }

        var title = string.IsNullOrEmpty(_editing?.Id) ? "New Subscription" : "Edit Subscription";
        using (var sheet = ui.Sheet(title, ref _open, new SheetOpts { Side = Side.Right, Size = 440f }))
        {
            if (sheet.Open)
            {
                if (!string.IsNullOrEmpty(_error))
                {
                    ui.Alert(_error, new AlertOpts { Tone = Tone.Danger });
                }

                using (ui.Column(new Box { Width = Size.Fill, Gap = 10 }))
                {
                    ui.Input("sub-remarks", ref _remarks, new InputOpts { Label = "Remarks", Placeholder = "My Provider", Width = Size.Fill });
                    ui.Input("sub-url", ref _url, new InputOpts { Label = "Subscription URL", Placeholder = "https://...", Width = Size.Fill });
                    ui.Input("sub-more", ref _moreUrl, new InputOpts { Label = "Additional URL", Width = Size.Fill });
                    ui.Input("sub-filter", ref _filter, new InputOpts { Label = "Include/Exclude Filter Regex", Width = Size.Fill });
                    ui.Input("sub-ua", ref _userAgent, new InputOpts { Label = "Custom User-Agent", Width = Size.Fill });
                    ui.Input("sub-interval", ref _autoInterval, new InputOpts { Label = "Auto Update Interval (min, 0=off)", Width = Size.Fill });
                    ui.Switch("Enabled", ref _enabled);
                }

                ui.Spacer();
                using (ui.Row(new Box { Width = Size.Fill, Gap = 8, Justify = Justify.End }))
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        _open = false;
                    }

                    if (ui.Button("Save", new ButtonOpts { Variant = ButtonVariant.Primary, Icon = Icons.Check }))
                    {
                        if (string.IsNullOrWhiteSpace(_remarks) || string.IsNullOrWhiteSpace(_url))
                        {
                            _error = "Remarks and URL are required.";
                        }
                        else
                        {
                            var item = _editing ?? new SubItem();
                            item.Remarks = _remarks.Trim();
                            item.Url = _url.Trim();
                            item.MoreUrl = _moreUrl.Trim();
                            item.Filter = _filter.Trim();
                            item.UserAgent = _userAgent.Trim();
                            item.AutoUpdateInterval = int.TryParse(_autoInterval, out var mins) ? Math.Max(0, mins) : 0;
                            item.Enabled = _enabled;
                            _ = bridge.SaveSubscriptionAsync(item);
                            _open = false;
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }
}
