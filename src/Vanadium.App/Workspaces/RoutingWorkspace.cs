using System.Text.Json;
using CuiSharp;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler.Data;
using ServiceLib.Models.Entities;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed class RoutingWorkspace
{
    private static readonly string[] DnsCoreNames = ["Xray", "sing-box"];
    private static readonly ECoreType[] DnsCores = [ECoreType.Xray, ECoreType.sing_box];

    private int _selectedProfileIdx;
    private int _dnsCoreIdx;
    private bool _dnsLoaded;
    private string _dnsNormalJson = "{\n  \"servers\": [\"1.1.1.1\", \"8.8.8.8\"]\n}";
    private string _dnsTunJson = "{\n  \"servers\": [\"1.1.1.1\"]\n}";
    private bool _dnsEnabled;
    private bool _dnsUseSystemHosts;
    private string? _dnsValidationMsg;

    private bool _tplLoaded;
    private bool _tplEnabled;
    private string _tplJson = "{\n  \"remarks\": \"Custom template\"\n}";
    private string? _tplValidationMsg;

    private bool _confirmDeleteProfileOpen;
    private string? _pendingDeleteProfileId;
    private string _pendingDeleteProfileName = string.Empty;

    public bool IsConfirmDialogOpen => _confirmDeleteProfileOpen;

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                ui.Heading("Routing, DNS & Templates", 3);
                var tab = shell.RoutingTabIndex;
                if (ui.Tabs("routing-tabs", ["Routing Rules", "DNS Config", "Full Config Templates"], ref tab))
                {
                    shell.RoutingTabIndex = tab;
                }
            }

            switch (shell.RoutingTabIndex)
            {
                case 0:
                    DrawRoutingRulesTab(ui, shell, bridge);
                    break;
                case 1:
                    DrawDnsTab(ui, shell, bridge);
                    break;
                default:
                    DrawTemplatesTab(ui, shell, bridge);
                    break;
            }
        }

        DrawDeleteProfileConfirmDialog(ui, bridge);
    }

    private void DrawRoutingRulesTab(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        var routings = bridge.Routings;
        if (routings.Count == 0)
        {
            using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 10 }))
            {
                ui.Icon(Icons.GitBranch, 28f, Color.TextMuted);
                ui.Text("No routing rulesets found.", new TextOpts { Font = Font.Medium });
                if (ui.Button("New Ruleset", new ButtonOpts { Icon = Icons.Plus, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    RequestEditProfile(bridge, new RoutingItem { DomainStrategy = "IPIfNonMatch", RuleSet = "[]", Enabled = true }, isNew: true);
                }
            }

            return;
        }

        _selectedProfileIdx = Math.Clamp(_selectedProfileIdx, 0, routings.Count - 1);
        var profileNames = routings.Select(r => r.IsActive ? $"{r.Remarks} (Active)" : r.Remarks).ToArray();
        var current = routings[_selectedProfileIdx];

        using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 6, Wrap = true }))
        {
            ui.Select("routing-profile-sel", profileNames, ref _selectedProfileIdx, new SelectOpts { Width = Size.Px(220) });

            if (!current.IsActive && ui.Button("Activate", new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Primary, Tooltip = "Set this ruleset active and reload core" }))
            {
                _ = bridge.SelectRoutingAsync(current.Id);
            }

            if (ui.IconButton(Icons.Plus, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Tooltip = "New Ruleset" }))
            {
                var created = new RoutingItem
                {
                    DomainStrategy = "IPIfNonMatch",
                    RuleSet = "[]",
                    Enabled = true,
                    Sort = routings.Count + 1,
                };
                RequestEditProfile(bridge, created, isNew: true);
            }

            if (ui.IconButton(Icons.Pencil, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Tooltip = "Edit Ruleset" }))
            {
                RequestEditProfile(bridge, BuildRoutingEntity(current), isNew: false);
            }

            if (ui.IconButton(Icons.Copy, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline, Tooltip = "Duplicate Ruleset" }))
            {
                var copy = BuildRoutingEntity(current);
                copy.Id = Utils.GetGuid(false);
                copy.Remarks = $"{current.Remarks} (Copy)";
                copy.IsActive = false;
                copy.Locked = false;
                copy.Sort = routings.Count + 1;
                _ = bridge.SaveRoutingAsync(copy);
            }

            if (ui.IconButton(Icons.Trash2, new ButtonOpts
            {
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Outline,
                Disabled = routings.Count <= 1 || current.Locked,
                Tooltip = current.Locked ? "Locked ruleset cannot be deleted" : routings.Count <= 1 ? "At least one ruleset is required" : "Delete Ruleset",
            }))
            {
                _pendingDeleteProfileId = current.Id;
                _pendingDeleteProfileName = current.Remarks;
                _confirmDeleteProfileOpen = true;
            }

            ui.Spacer();

            if (ui.Button("Preset: Default", new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
            {
                _ = bridge.ApplyRegionalPresetAsync(EPresetType.Default);
            }

            if (ui.Button("Preset: Iran", new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
            {
                _ = bridge.ApplyRegionalPresetAsync(EPresetType.Iran);
            }

            if (ui.Button("Preset: Russia", new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
            {
                _ = bridge.ApplyRegionalPresetAsync(EPresetType.Russia);
            }

            if (ui.Button("Add Rule", new ButtonOpts { Icon = Icons.Plus, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
            {
                var routingEntity = BuildRoutingEntity(current);
                RequestEditRule(bridge, routingEntity, null);
            }
        }

        var rules = current.Rules;
        if (rules.Count == 0)
        {
            using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 6 }))
            {
                ui.Icon(Icons.GitBranch, 28f, Color.TextMuted);
                ui.Text($"Profile \"{current.Remarks}\" has {current.RuleCount} rule(s).", new TextOpts { Font = Font.Medium });
                ui.Text("Click Add Rule to create domain, IP, port, or process rules.", new TextOpts { Size = 12.5f, Color = Color.TextSecondary });
            }

            return;
        }

        using (ui.Scroll(new ScrollOpts { Id = "rules-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 8 }))
        {
            var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
            for (var i = 0; i < rules.Count; i++)
            {
                var idx = i;
                var rule = rules[i];
                using (ui.Id(rule.Id ?? idx.ToString()))
                {
                    ui.DrawGlassCard($"rule-{idx}", shell.Washes, glass, cardUi =>
                    {
                        using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                        {
                            var tagTone = rule.OutboundTag?.ToLowerInvariant() switch
                            {
                                "proxy" => Tone.Accent,
                                "direct" => Tone.Success,
                                "block" => Tone.Danger,
                                _ => Tone.Neutral,
                            };
                            cardUi.Badge(rule.OutboundTag ?? "proxy", new BadgeOpts { Tone = tagTone, Size = ControlSize.Sm });

                            using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                            {
                                var title = string.IsNullOrWhiteSpace(rule.Remarks) ? $"Rule #{idx + 1}" : rule.Remarks;
                                cardUi.Text(title, new TextOpts { Font = Font.Medium, Size = 13f });
                                var summary = $"Domain: {rule.Domain?.Count ?? 0} · IP: {rule.Ip?.Count ?? 0} · Port: {rule.Port ?? "*"}";
                                cardUi.Text(summary, new TextOpts { Size = 11.5f, Color = Color.TextSecondary });
                            }

                            var enabled = rule.Enabled;
                            if (cardUi.Switch(string.Empty, ref enabled))
                            {
                                rule.Enabled = enabled;
                                SaveUpdatedRules(bridge, current, rules);
                            }

                            if (cardUi.IconButton(Icons.ArrowUp, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Disabled = idx == 0 }))
                            {
                                var mutable = rules.ToList();
                                (mutable[idx - 1], mutable[idx]) = (mutable[idx], mutable[idx - 1]);
                                SaveUpdatedRules(bridge, current, mutable);
                            }

                            if (cardUi.IconButton(Icons.ArrowDown, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Disabled = idx == rules.Count - 1 }))
                            {
                                var mutable = rules.ToList();
                                (mutable[idx + 1], mutable[idx]) = (mutable[idx], mutable[idx + 1]);
                                SaveUpdatedRules(bridge, current, mutable);
                            }

                            if (cardUi.IconButton(Icons.Pencil, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost }))
                            {
                                RequestEditRule(bridge, BuildRoutingEntity(current), rule);
                            }

                            if (cardUi.IconButton(Icons.Trash2, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost }))
                            {
                                var mutable = rules.ToList();
                                mutable.RemoveAt(idx);
                                SaveUpdatedRules(bridge, current, mutable);
                            }
                        }
                    });
                }
            }
        }
    }

    private void DrawDnsTab(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (!_dnsLoaded)
        {
            LoadDnsFromDb();
        }

        using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
        {
            if (ui.Segmented("dns-core", DnsCoreNames, ref _dnsCoreIdx, new SegmentedOpts { Size = ControlSize.Sm }))
            {
                LoadDnsFromDb();
            }

            ui.Switch("Enable Custom DNS", ref _dnsEnabled);
            ui.Switch("Use System Hosts", ref _dnsUseSystemHosts);
            ui.Spacer();

            if (ui.Button("Save DNS", new ButtonOpts { Icon = Icons.Save, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
            {
                if (!ValidateJson(_dnsNormalJson, out var err) || !ValidateJson(_dnsTunJson, out err))
                {
                    _dnsValidationMsg = $"Invalid JSON: {err}";
                }
                else
                {
                    _dnsValidationMsg = "DNS configuration saved and applying...";
                    _ = SaveDnsAsync(shell, bridge);
                }
            }
        }

        if (!string.IsNullOrEmpty(_dnsValidationMsg))
        {
            var isErr = _dnsValidationMsg.StartsWith("Invalid", StringComparison.Ordinal);
            ui.Alert(_dnsValidationMsg, new AlertOpts { Tone = isErr ? Tone.Danger : Tone.Success });
        }

        ui.Text("Normal Mode DNS JSON", new TextOpts { Font = Font.Medium, Size = 12f, Color = Color.TextSecondary });
        ui.CodeEditor("dns-normal-editor", ref _dnsNormalJson, 65536, new CodeEditorOpts { Lang = "json", Width = Size.Fill, Height = 210f });

        ui.Text("TUN Mode DNS JSON", new TextOpts { Font = Font.Medium, Size = 12f, Color = Color.TextSecondary });
        ui.CodeEditor("dns-tun-editor", ref _dnsTunJson, 65536, new CodeEditorOpts { Lang = "json", Width = Size.Fill, Height = 170f });
    }

    private void DrawTemplatesTab(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (!_tplLoaded)
        {
            LoadTemplateFromDb();
        }

        using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
        {
            if (ui.Segmented("tpl-core", DnsCoreNames, ref _dnsCoreIdx, new SegmentedOpts { Size = ControlSize.Sm }))
            {
                LoadTemplateFromDb();
            }

            ui.Switch("Enable Full Config Template", ref _tplEnabled);
            ui.Spacer();

            if (ui.Button("Save Template", new ButtonOpts { Icon = Icons.Save, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
            {
                if (!ValidateJson(_tplJson, out var err))
                {
                    _tplValidationMsg = $"Invalid JSON: {err}";
                }
                else
                {
                    _tplValidationMsg = "Full config template saved and applying...";
                    _ = SaveTemplateAsync(shell, bridge);
                }
            }
        }

        if (!string.IsNullOrEmpty(_tplValidationMsg))
        {
            var isErr = _tplValidationMsg.StartsWith("Invalid", StringComparison.Ordinal);
            ui.Alert(_tplValidationMsg, new AlertOpts { Tone = isErr ? Tone.Danger : Tone.Success });
        }

        ui.CodeEditor("tpl-json-editor", ref _tplJson, 131072, new CodeEditorOpts { Lang = "json", Width = Size.Fill, Height = 380f });
    }

    private void LoadDnsFromDb()
    {
        _dnsLoaded = true;
        try
        {
            var item = ConfigDbQuery.GetDNSItem(DnsCores[_dnsCoreIdx]).GetAwaiter().GetResult();
            if (item is not null)
            {
                _dnsEnabled = item.Enabled;
                _dnsUseSystemHosts = item.UseSystemHosts;
                if (!string.IsNullOrWhiteSpace(item.NormalDNS))
                {
                    _dnsNormalJson = item.NormalDNS;
                }

                if (!string.IsNullOrWhiteSpace(item.TunDNS))
                {
                    _dnsTunJson = item.TunDNS;
                }
            }
        }
        catch
        {
            // Keep editable defaults in headless/test runs without SQLite DB
        }
    }

    private async Task SaveDnsAsync(AppShell shell, IBackendBridge bridge)
    {
        try
        {
            var core = DnsCores[_dnsCoreIdx];
            var item = await ConfigDbQuery.GetDNSItem(core) ?? new DNSItem { Id = Utils.GetGuid(false), CoreType = core, Remarks = core.ToString() };
            item.Enabled = _dnsEnabled;
            item.UseSystemHosts = _dnsUseSystemHosts;
            item.NormalDNS = _dnsNormalJson;
            item.TunDNS = _dnsTunJson;
            await ConfigDbHandler.SaveDNSItems(item);
            await bridge.ReloadCoreAsync();
            shell.Toasts.Enqueue("DNS configuration saved & applied", Tone.Success);
        }
        catch (Exception ex)
        {
            _dnsValidationMsg = ex.Message;
        }
    }

    private void LoadTemplateFromDb()
    {
        _tplLoaded = true;
        try
        {
            var item = ConfigDbQuery.GetFullConfigTemplateItem(DnsCores[_dnsCoreIdx]).GetAwaiter().GetResult();
            if (item is not null)
            {
                _tplEnabled = item.Enabled;
                if (!string.IsNullOrWhiteSpace(item.Config))
                {
                    _tplJson = item.Config;
                }
            }
        }
        catch
        {
            // Keep editable default in headless/test runs
        }
    }

    private async Task SaveTemplateAsync(AppShell shell, IBackendBridge bridge)
    {
        try
        {
            var core = DnsCores[_dnsCoreIdx];
            var item = await ConfigDbQuery.GetFullConfigTemplateItem(core) ?? new FullConfigTemplateItem { Id = Utils.GetGuid(false), CoreType = core, Remarks = core.ToString() };
            item.Enabled = _tplEnabled;
            item.Config = _tplJson;
            await ConfigDbHandler.SaveFullConfigTemplate(item);
            await bridge.ReloadCoreAsync();
            shell.Toasts.Enqueue("Full config template saved & applied", Tone.Success);
        }
        catch (Exception ex)
        {
            _tplValidationMsg = ex.Message;
        }
    }

    private void DrawDeleteProfileConfirmDialog(Ui ui, IBackendBridge bridge)
    {
        if (!_confirmDeleteProfileOpen || string.IsNullOrEmpty(_pendingDeleteProfileId))
        {
            return;
        }

        using var dlg = ui.Dialog("Delete Ruleset?", ref _confirmDeleteProfileOpen, new DialogOpts { Width = 400f });
        if (!dlg.Open)
        {
            return;
        }

        ui.Text($"Delete routing ruleset \"{_pendingDeleteProfileName}\" and all its rules? This cannot be undone.",
            new TextOpts { Size = 13f, Color = Color.TextSecondary });

        using (ui.DialogFooter())
        {
            if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
            {
                _confirmDeleteProfileOpen = false;
                _pendingDeleteProfileId = null;
            }

            if (ui.Button("Delete", new ButtonOpts { Variant = ButtonVariant.Danger, Icon = Icons.Trash2 }))
            {
                var id = _pendingDeleteProfileId!;
                _pendingDeleteProfileId = null;
                _confirmDeleteProfileOpen = false;
                _selectedProfileIdx = Math.Max(0, _selectedProfileIdx - 1);
                _ = bridge.DeleteRoutingAsync(id);
            }
        }
    }

    private static bool ValidateJson(string json, out string? error)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static RoutingItem BuildRoutingEntity(RoutingProfileSnapshot profile)
        => new()
        {
            Id = profile.Id,
            Remarks = profile.Remarks,
            IsActive = profile.IsActive,
            DomainStrategy = profile.DomainStrategy,
            DomainStrategy4Singbox = profile.DomainStrategy4Singbox,
            FinalOutboundTag = profile.FinalOutboundTag,
            CustomRulesetPath4Singbox = profile.CustomRulesetPath4Singbox,
            Url = profile.Url,
            Sort = profile.Sort,
            Locked = profile.Locked,
            Enabled = profile.Enabled,
            CustomIcon = profile.CustomIcon,
            RuleNum = profile.Rules.Count,
            RuleSet = JsonUtils.Serialize(profile.Rules.ToList(), false),
        };

    private static void SaveUpdatedRules(IBackendBridge bridge, RoutingProfileSnapshot profile, IReadOnlyList<RulesItem> updated)
    {
        var entity = BuildRoutingEntity(profile);
        entity.RuleNum = updated.Count;
        entity.RuleSet = JsonUtils.Serialize(updated.ToList(), false);
        _ = bridge.SaveRoutingAsync(entity);
    }

    private static void RequestEditRule(IBackendBridge bridge, RoutingItem routing, RulesItem? rule)
    {
        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestEditRoutingRule(routing, rule);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestEditRoutingRule(routing, rule);
        }
    }

    private static void RequestEditProfile(IBackendBridge bridge, RoutingItem routing, bool isNew)
    {
        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestEditRoutingProfile(routing, isNew);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestEditRoutingProfile(routing, isNew);
        }
    }
}
