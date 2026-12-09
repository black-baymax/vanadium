using CuiSharp;
using ServiceLib.Models.Entities;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed class SubscriptionsWorkspace
{
    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        var subs = bridge.Subscriptions;

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
            {
                ui.Heading("Subscriptions", 3);
                ui.Badge($"{subs.Count}", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });
                ui.Spacer();

                if (ui.Button("Update All", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                {
                    _ = bridge.UpdateSubscriptionsAsync(null, viaProxy: false);
                }

                if (ui.Button("Update via Proxy", new ButtonOpts { Icon = Icons.Shield, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                {
                    _ = bridge.UpdateSubscriptionsAsync(null, viaProxy: true);
                }

                if (ui.Button("New Subscription", new ButtonOpts { Icon = Icons.Plus, Size = ControlSize.Sm, Variant = ButtonVariant.Primary }))
                {
                    RequestEdit(bridge, new SubItem { Enabled = true });
                }
            }

            if (subs.Count == 0)
            {
                using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 8 }))
                {
                    ui.Icon(Icons.Radio, 30f, Color.TextMuted);
                    ui.Text("No subscriptions configured", new TextOpts { Font = Font.Medium, Size = 15f });
                    ui.Text("Add a subscription feed URL to automatically sync remote servers.", new TextOpts { Size = 12.5f, Color = Color.TextSecondary });
                }

                return;
            }

            using (ui.Scroll(new ScrollOpts { Id = "subs-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
            {
                var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;
                foreach (var sub in subs)
                {
                    using (ui.Id(sub.Id))
                    {
                        ui.DrawGlassCard($"sub-card-{sub.Id}", shell.Washes, glass, cardUi =>
                        {
                            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
                            {
                                if (sub.HasActiveServer)
                                {
                                    StatusBadges.StatusDot(cardUi, Color.Success, 8f);
                                }

                                using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                                {
                                    using (cardUi.Row(new Box { Gap = 8, Align = Align.Center }))
                                    {
                                        EmojiText.Draw(cardUi, sub.Remarks, new TextOpts { Font = Font.Medium, Size = 14f, NoWrap = true });
                                        cardUi.Badge($"{sub.ServerCount} servers", new BadgeOpts { Tone = Tone.Accent, Size = ControlSize.Sm });
                                        if (!sub.Enabled)
                                        {
                                            cardUi.Badge("Disabled", new BadgeOpts { Tone = Tone.Warning, Size = ControlSize.Sm });
                                        }
                                    }

                                    cardUi.Text(sub.Url, new TextOpts { Size = 11.5f, Font = Font.Mono, Color = Color.TextSecondary, NoWrap = true });
                                }

                                if (cardUi.Button("Update", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                                {
                                    _ = bridge.UpdateSubscriptionsAsync(sub.Id, viaProxy: true);
                                }

                                if (cardUi.IconButton(Icons.Pencil, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Edit" }))
                                {
                                    RequestEdit(bridge, new SubItem
                                    {
                                        Id = sub.Id,
                                        Remarks = sub.Remarks,
                                        Url = sub.Url,
                                        Enabled = sub.Enabled,
                                        AutoUpdateInterval = sub.AutoUpdateInterval,
                                        Filter = sub.Filter,
                                        UserAgent = sub.UserAgent,
                                        Sort = sub.Sort,
                                    });
                                }

                                if (cardUi.IconButton(Icons.Trash2, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Delete" }))
                                {
                                    _ = bridge.DeleteSubscriptionAsync(sub.Id);
                                }
                            }
                        }, active: sub.HasActiveServer);
                    }
                }
            }
        }
    }

    private static void RequestEdit(IBackendBridge bridge, SubItem item)
    {
        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestEditSub(item);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestEditSub(item);
        }
    }
}
