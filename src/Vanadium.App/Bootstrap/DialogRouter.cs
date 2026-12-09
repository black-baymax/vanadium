using CuiSharp;
using ServiceLib.ViewModels;
using Vanadium.App.Shell;

namespace Vanadium.App.Bootstrap;

/// <summary>
/// Maps all 15 ServiceLib ViewModel dialog requests onto native CUI sheets, dialogs, or workspace jumps.
/// </summary>
public sealed class DialogRouter
{
    private object? _initializedForVm;

    public bool? Render(Ui ui, object vm, AppShell shell)
    {
        switch (vm)
        {
            case AddServerViewModel addVm:
                if (!ReferenceEquals(_initializedForVm, addVm))
                {
                    _initializedForVm = addVm;
                    shell.ServerEditor.Open(addVm.SelectedSource);
                }

                shell.ServerEditor.Draw(ui, shell, shell.Backend, out var saved1);
                if (!shell.ServerEditor.IsOpen)
                {
                    _initializedForVm = null;
                    return saved1;
                }

                return null;

            case AddServer2ViewModel add2Vm:
                if (!ReferenceEquals(_initializedForVm, add2Vm))
                {
                    _initializedForVm = add2Vm;
                    shell.ServerEditor.Open(add2Vm.SelectedSource);
                }

                shell.ServerEditor.Draw(ui, shell, shell.Backend, out var saved2);
                if (!shell.ServerEditor.IsOpen)
                {
                    _initializedForVm = null;
                    return saved2;
                }

                return null;

            case AddGroupServerViewModel groupVm:
                if (!ReferenceEquals(_initializedForVm, groupVm))
                {
                    _initializedForVm = groupVm;
                    shell.ServerEditor.Open(groupVm.SelectedSource);
                }

                shell.ServerEditor.Draw(ui, shell, shell.Backend, out var savedGroup);
                if (!shell.ServerEditor.IsOpen)
                {
                    _initializedForVm = null;
                    return savedGroup;
                }

                return null;

            case SubEditViewModel subEditVm:
                if (!ReferenceEquals(_initializedForVm, subEditVm))
                {
                    _initializedForVm = subEditVm;
                    shell.SubEditor.Open(subEditVm.SelectedSource);
                }

                var subSaved = shell.SubEditor.Draw(ui, shell.Backend);
                if (!shell.SubEditor.IsOpen)
                {
                    _initializedForVm = null;
                    return subSaved;
                }

                return null;

            case RoutingRuleDetailsViewModel ruleDetailsVm:
                if (!ReferenceEquals(_initializedForVm, ruleDetailsVm))
                {
                    _initializedForVm = ruleDetailsVm;
                    var routing = new ServiceLib.Models.Entities.RoutingItem();
                    shell.RuleEditor.Open(routing, ruleDetailsVm.SelectedSource);
                }

                var ruleSaved = shell.RuleEditor.Draw(ui, shell.Backend);
                if (!shell.RuleEditor.IsOpen)
                {
                    _initializedForVm = null;
                    return ruleSaved;
                }

                return null;

            case SubSettingViewModel:
                shell.NavigateTo(WorkspaceId.Subscriptions);
                return false;

            case RoutingSettingViewModel:
            case RoutingRuleSettingViewModel:
                shell.RoutingTabIndex = 0;
                shell.NavigateTo(WorkspaceId.Routing);
                return false;

            case DNSSettingViewModel:
                shell.RoutingTabIndex = 1;
                shell.NavigateTo(WorkspaceId.Routing);
                return false;

            case FullConfigTemplateViewModel:
                shell.RoutingTabIndex = 2;
                shell.NavigateTo(WorkspaceId.Routing);
                return false;

            case OptionSettingViewModel:
                shell.SettingsSectionIndex = 1;
                shell.NavigateTo(WorkspaceId.Settings);
                return false;

            case GlobalHotkeySettingViewModel:
                shell.SettingsSectionIndex = 3;
                shell.NavigateTo(WorkspaceId.Settings);
                return false;

            case CheckUpdateViewModel:
                shell.OpenUpdates();
                return false;

            case BackupAndRestoreViewModel:
                shell.BackupSheet.Open(shell.Backend);
                return false;

            case ProfilesSelectViewModel selectVm:
                return RenderProfileSelectorDialog(ui, selectVm);

            default:
                return null;
        }
    }

    private static bool? RenderProfileSelectorDialog(Ui ui, ProfilesSelectViewModel selectVm)
    {
        var open = true;
        bool? decision = null;

        using (var d = ui.Dialog("Select Server Profile", ref open, new DialogOpts { Width = 480f }))
        {
            if (d.Open)
            {
                using (ui.Scroll(new ScrollOpts { Id = "dlg-prof-sel", Width = Size.Fill, Height = Size.Px(300), Gap = 6 }))
                {
                    foreach (var p in selectVm.ProfileItems)
                    {
                        using (ui.Id(p.IndexId))
                        {
                            var isSel = selectVm.SelectedProfile?.IndexId == p.IndexId;
                            if (ui.Button($"{p.Remarks} ({p.ConfigType})", new ButtonOpts
                            {
                                Variant = isSel ? ButtonVariant.Primary : ButtonVariant.Ghost,
                                Size = ControlSize.Sm,
                                FullWidth = true,
                            }))
                            {
                                selectVm.SelectedProfile = p;
                                decision = true;
                            }
                        }
                    }
                }

                using (ui.DialogFooter())
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        decision = false;
                    }

                    if (ui.Button("Confirm", new ButtonOpts { Variant = ButtonVariant.Primary }))
                    {
                        decision = selectVm.SelectedProfile is not null;
                    }
                }
            }
        }

        if (!open && decision is null)
        {
            decision = false;
        }

        return decision;
    }
}
