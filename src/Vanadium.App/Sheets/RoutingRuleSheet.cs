using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Models.Entities;
using Vanadium.App.State;

namespace Vanadium.App.Sheets;

public sealed class RoutingRuleSheet
{
    private static readonly string[] OutboundTags = ["proxy", "direct", "block"];

    private bool _open;
    private RoutingItem? _parentRouting;
    private RulesItem? _editingRule;
    private string _remarks = string.Empty;
    private int _outboundIdx;
    private string _domains = string.Empty;
    private string _ips = string.Empty;
    private string _port = string.Empty;
    private string _network = string.Empty;
    private string _protocols = string.Empty;
    private string _processes = string.Empty;
    private bool _enabled = true;

    public bool IsOpen => _open;

    public void Open(RoutingItem routing, RulesItem? rule)
    {
        _parentRouting = routing;
        _editingRule = rule;
        _remarks = rule?.Remarks ?? string.Empty;
        _outboundIdx = Math.Max(0, Array.IndexOf(OutboundTags, rule?.OutboundTag ?? "proxy"));
        _domains = string.Join('\n', rule?.Domain ?? []);
        _ips = string.Join('\n', rule?.Ip ?? []);
        _port = rule?.Port ?? string.Empty;
        _network = rule?.Network ?? string.Empty;
        _protocols = string.Join(',', rule?.Protocol ?? []);
        _processes = string.Join('\n', rule?.Process ?? []);
        _enabled = rule?.Enabled ?? true;
        _open = true;
    }

    public bool Draw(Ui ui, IBackendBridge bridge)
    {
        if (!_open || _parentRouting is null)
        {
            return false;
        }

        var title = _editingRule is null ? "New Routing Rule" : "Edit Routing Rule";
        using (var sheet = ui.Sheet(title, ref _open, new SheetOpts { Side = Side.Right, Size = 460f }))
        {
            if (sheet.Open)
            {
                using (ui.Scroll(new ScrollOpts { Id = "rule-sheet-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
                {
                    ui.Input("rule-remarks", ref _remarks, new InputOpts { Label = "Remarks", Width = Size.Fill });
                    ui.Select("rule-outbound", OutboundTags, ref _outboundIdx, new SelectOpts { Label = "Outbound Tag", Width = Size.Fill });

                    using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
                    {
                        ui.Input("rule-port", ref _port, new InputOpts { Label = "Port(s)", Placeholder = "80,443", Width = Size.Fill });
                        ui.Input("rule-net", ref _network, new InputOpts { Label = "Network", Placeholder = "tcp,udp", Width = Size.Fill });
                    }

                    ui.Input("rule-protos", ref _protocols, new InputOpts { Label = "Protocols (comma separated)", Placeholder = "http,tls,bittorrent", Width = Size.Fill });
                    ui.TextArea("rule-domains", ref _domains, new InputOpts { Label = "Domains (one per line)", Height = 90f, Width = Size.Fill });
                    ui.TextArea("rule-ips", ref _ips, new InputOpts { Label = "IP / CIDR (one per line)", Height = 75f, Width = Size.Fill });
                    ui.TextArea("rule-procs", ref _processes, new InputOpts { Label = "Processes (one per line)", Height = 65f, Width = Size.Fill });
                    ui.Switch("Rule Enabled", ref _enabled);
                }

                ui.Separator();
                using (ui.Row(new Box { Width = Size.Fill, PadTop = 8, Gap = 8, Justify = Justify.End }))
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        _open = false;
                    }

                    if (ui.Button("Save Rule", new ButtonOpts { Variant = ButtonVariant.Primary, Icon = Icons.Check }))
                    {
                        var rules = JsonUtils.Deserialize<List<RulesItem>>(_parentRouting.RuleSet) ?? [];
                        var target = _editingRule ?? new RulesItem { Id = Utils.GetGuid(false) };
                        target.Remarks = _remarks.Trim();
                        target.OutboundTag = OutboundTags[_outboundIdx];
                        target.Port = _port.Trim();
                        target.Network = _network.Trim();
                        target.Protocol = SplitList(_protocols, [',', '\n', '\r']);
                        target.Domain = SplitList(_domains, ['\n', '\r']);
                        target.Ip = SplitList(_ips, ['\n', '\r']);
                        target.Process = SplitList(_processes, ['\n', '\r']);
                        target.Enabled = _enabled;

                        if (_editingRule is null)
                        {
                            rules.Add(target);
                        }
                        else
                        {
                            var idx = rules.FindIndex(r => r.Id == _editingRule.Id);
                            if (idx >= 0)
                            {
                                rules[idx] = target;
                            }
                            else
                            {
                                rules.Add(target);
                            }
                        }

                        _parentRouting.RuleNum = rules.Count;
                        _parentRouting.RuleSet = JsonUtils.Serialize(rules, false);
                        _ = bridge.SaveRoutingAsync(_parentRouting);
                        _open = false;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static List<string> SplitList(string raw, char[] separators)
        => raw.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
