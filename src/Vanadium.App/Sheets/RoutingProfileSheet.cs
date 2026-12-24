using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Models.Entities;
using Vanadium.App.State;

namespace Vanadium.App.Sheets;

public sealed class RoutingProfileSheet
{
    private static readonly string[] DomainStrategies = ["AsIs", "IPIfNonMatch", "IPOnDemand"];
    private static readonly string[] SingboxDomainStrategies = ["(Default)", "prefer_ipv4", "prefer_ipv6", "ipv4_only", "ipv6_only"];
    private static readonly string[] FinalOutboundTags = ["(Default: proxy)", "proxy", "direct", "block"];

    private bool _open;
    private bool _isNew;
    private RoutingItem? _editingProfile;
    private string _remarks = string.Empty;
    private int _domainStrategyIdx = 1;
    private int _singboxDomainStrategyIdx;
    private int _finalOutboundIdx;
    private string _customRulesetPath = string.Empty;
    private string _url = string.Empty;
    private bool _enabled = true;
    private string? _validationError;

    public bool IsOpen => _open;

    public void Open(RoutingItem profile, bool isNew)
    {
        _editingProfile = profile;
        _isNew = isNew;
        _remarks = profile.Remarks ?? string.Empty;
        _domainStrategyIdx = Math.Max(0, Array.IndexOf(DomainStrategies, profile.DomainStrategy ?? "IPIfNonMatch"));
        _singboxDomainStrategyIdx = string.IsNullOrWhiteSpace(profile.DomainStrategy4Singbox)
            ? 0
            : Math.Max(0, Array.IndexOf(SingboxDomainStrategies, profile.DomainStrategy4Singbox));
        _finalOutboundIdx = string.IsNullOrWhiteSpace(profile.FinalOutboundTag)
            ? 0
            : Math.Max(0, Array.IndexOf(FinalOutboundTags, profile.FinalOutboundTag));
        _customRulesetPath = profile.CustomRulesetPath4Singbox ?? string.Empty;
        _url = profile.Url ?? string.Empty;
        _enabled = profile.Enabled;
        _validationError = null;
        _open = true;
    }

    public bool Draw(Ui ui, IBackendBridge bridge)
    {
        if (!_open || _editingProfile is null)
        {
            return false;
        }

        var title = _isNew ? "New Routing Ruleset" : "Edit Routing Ruleset";
        using (var sheet = ui.Sheet(title, ref _open, new SheetOpts { Side = Side.Right, Size = 440f }))
        {
            if (sheet.Open)
            {
                using (ui.Scroll(new ScrollOpts { Id = "routing-profile-sheet-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
                {
                    if (!string.IsNullOrEmpty(_validationError))
                    {
                        ui.Alert(_validationError, new AlertOpts { Tone = Tone.Danger });
                    }

                    ui.Input("rp-remarks", ref _remarks, new InputOpts { Label = "Ruleset Name", Placeholder = "e.g. Custom Split Routing", Width = Size.Fill });
                    ui.Select("rp-domain-strategy", DomainStrategies, ref _domainStrategyIdx, new SelectOpts { Label = "Domain Strategy (Xray)", Width = Size.Fill });
                    ui.Select("rp-sbox-strategy", SingboxDomainStrategies, ref _singboxDomainStrategyIdx, new SelectOpts { Label = "Domain Strategy (sing-box)", Width = Size.Fill });
                    ui.Select("rp-final-outbound", FinalOutboundTags, ref _finalOutboundIdx, new SelectOpts { Label = "Default / Final Outbound", Width = Size.Fill });
                    ui.Input("rp-custom-ruleset", ref _customRulesetPath, new InputOpts { Label = "Custom sing-box Ruleset Path (optional)", Placeholder = "Path to local ruleset JSON/SRS", Width = Size.Fill });
                    ui.Input("rp-url", ref _url, new InputOpts { Label = "Source URL (optional)", Placeholder = "https://...", Width = Size.Fill });
                    ui.Switch("Ruleset Enabled", ref _enabled);
                }

                ui.Separator();
                using (ui.Row(new Box { Width = Size.Fill, PadTop = 8, Gap = 8, Justify = Justify.End }))
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        _open = false;
                    }

                    if (ui.Button(_isNew ? "Create Ruleset" : "Save Ruleset", new ButtonOpts { Variant = ButtonVariant.Primary, Icon = Icons.Check }))
                    {
                        var trimmedName = _remarks.Trim();
                        if (string.IsNullOrWhiteSpace(trimmedName))
                        {
                            _validationError = "Ruleset name is required.";
                            return false;
                        }

                        var target = _editingProfile;
                        if (_isNew && string.IsNullOrWhiteSpace(target.Id))
                        {
                            target.Id = Utils.GetGuid(false);
                        }

                        target.Remarks = trimmedName;
                        target.DomainStrategy = DomainStrategies[_domainStrategyIdx];
                        target.DomainStrategy4Singbox = _singboxDomainStrategyIdx == 0 ? string.Empty : SingboxDomainStrategies[_singboxDomainStrategyIdx];
                        target.FinalOutboundTag = _finalOutboundIdx == 0 ? string.Empty : FinalOutboundTags[_finalOutboundIdx];
                        target.CustomRulesetPath4Singbox = _customRulesetPath.Trim();
                        target.Url = _url.Trim();
                        target.Enabled = _enabled;
                        target.RuleSet ??= "[]";

                        _ = bridge.SaveRoutingAsync(target);
                        _open = false;
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
