using CuiSharp;
using ServiceLib.Enums;
using ServiceLib.Models.Entities;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;
using Vanadium.App.Theme;

namespace Vanadium.App.Workspaces;

public sealed class ServersWorkspace
{
    private static readonly string[] SortLabels = ["Default", "Remarks", "Latency", "Protocol"];
    private static readonly string[] ViewModeLabels = ["Table", "Cards"];

    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    private string? _focusedId;
    private string? _anchorId;
    private int _sortIndex;
    private string? _pendingClipboardCopy;
    private bool _confirmDeleteOpen;
    private List<string> _pendingDeleteIds = [];
    private string _pendingDeleteSummary = string.Empty;

    public IReadOnlyCollection<string> SelectedIds => _selectedIds;
    public int SortIndex { get => _sortIndex; set => _sortIndex = value; }

    public IReadOnlyList<ServerRowSnapshot> FilterAndSort(AppShell shell, IBackendBridge bridge)
    {
        var query = shell.SearchQuery?.Trim() ?? string.Empty;
        IEnumerable<ServerRowSnapshot> items = bridge.Servers;

        items = shell.StatusFilter switch
        {
            ServerStatusFilter.Active => items.Where(s => s.IsActive),
            ServerStatusFilter.Fast => items.Where(s => s.DelayMs is > 0 and <= 150),
            ServerStatusFilter.Untested => items.Where(s => s.DelayMs == 0),
            ServerStatusFilter.Failed => items.Where(s => s.DelayMs < 0),
            _ => items,
        };

        if (!string.IsNullOrEmpty(shell.SelectedSubId))
        {
            items = items.Where(s => string.Equals(s.SubId, shell.SelectedSubId, StringComparison.Ordinal));
        }

        if (!string.IsNullOrEmpty(shell.SelectedProtocolFilter))
        {
            items = items.Where(s => string.Equals(s.ConfigType.ToString(), shell.SelectedProtocolFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(query))
        {
            items = items.Where(s =>
                s.Remarks.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Address.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.SubRemarks.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.ConfigType.ToString().Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        items = _sortIndex switch
        {
            1 => items.OrderBy(s => s.Remarks, StringComparer.OrdinalIgnoreCase),
            2 => items.OrderBy(s => s.DelayMs <= 0 ? int.MaxValue : s.DelayMs),
            3 => items.OrderBy(s => s.ConfigType.ToString(), StringComparer.OrdinalIgnoreCase),
            _ => items,
        };

        return items.ToList();
    }

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge, LogsWorkspace logs)
    {
        if (Interlocked.Exchange(ref _pendingClipboardCopy, null) is { } clipText)
        {
            ui.SetClipboard(clipText);
            shell.Toasts.Enqueue("Copied share URI to clipboard", Tone.Info);
        }

        if (_selectedIds.Count > 0)
        {
            _selectedIds.RemoveWhere(id => !bridge.Servers.Any(s => string.Equals(s.IndexId, id, StringComparison.Ordinal)));
        }

        HandleWorkspaceShortcuts(ui, shell, bridge);
        var filtered = FilterAndSort(shell, bridge);

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill }))
        {
            DrawToolbar(ui, shell, bridge, filtered);
            ui.Separator();

            using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 12, Gap = 8 }))
            {
                if (filtered.Count == 0)
                {
                    DrawEmptyState(ui, shell, bridge);
                }
                else if (shell.Preferences.ServerViewMode == ServerViewMode.Cards)
                {
                    DrawGlassCardsView(ui, shell, bridge, filtered);
                }
                else
                {
                    DrawTableView(ui, shell, bridge, filtered);
                }
            }

            if (shell.Preferences.ShowBottomDrawer)
            {
                ui.Separator();
                logs.DrawMiniDrawer(ui, shell, bridge);
            }
        }

        DrawDeleteConfirmDialog(ui, bridge);
    }

    public bool IsConfirmDialogOpen => _confirmDeleteOpen;

    public void HandleRowClick(string id, IReadOnlyList<ServerRowSnapshot> visibleRows, Mods mods)
    {
        var ctrl = (mods & (Mods.Primary | Mods.Ctrl)) != 0;
        var shift = (mods & Mods.Shift) != 0;

        if (shift && !string.IsNullOrEmpty(_anchorId))
        {
            var aIdx = -1;
            var bIdx = -1;
            for (var i = 0; i < visibleRows.Count; i++)
            {
                if (string.Equals(visibleRows[i].IndexId, _anchorId, StringComparison.Ordinal))
                {
                    aIdx = i;
                }

                if (string.Equals(visibleRows[i].IndexId, id, StringComparison.Ordinal))
                {
                    bIdx = i;
                }
            }

            if (aIdx >= 0 && bIdx >= 0)
            {
                if (!ctrl)
                {
                    _selectedIds.Clear();
                }

                var lo = Math.Min(aIdx, bIdx);
                var hi = Math.Max(aIdx, bIdx);
                for (var i = lo; i <= hi; i++)
                {
                    _selectedIds.Add(visibleRows[i].IndexId);
                }

                _focusedId = id;
                return;
            }
        }

        if (ctrl)
        {
            if (!_selectedIds.Add(id))
            {
                _selectedIds.Remove(id);
            }

            _anchorId = id;
            _focusedId = id;
            return;
        }

        if (_selectedIds.Count == 1 && _selectedIds.Contains(id))
        {
            _selectedIds.Clear();
            _focusedId = null;
        }
        else
        {
            _selectedIds.Clear();
            _selectedIds.Add(id);
            _anchorId = id;
            _focusedId = id;
        }
    }

    public void ClearSelection()
    {
        _selectedIds.Clear();
        _focusedId = null;
        _anchorId = null;
    }

    private void HandleWorkspaceShortcuts(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (ui.WantsKeyboard)
        {
            return;
        }

        if (!shell.IsOverlayOpen && !_confirmDeleteOpen && _selectedIds.Count > 0)
        {
            if (ui.KeyPressed(Key.Escape))
            {
                ClearSelection();
            }
            else if (ui.KeyPressed(Key.Delete) || ui.Shortcut(Mods.Primary, Key.Backspace))
            {
                RequestDelete(_selectedIds.ToList(), bridge);
            }
        }

        if (ui.Shortcut(Mods.Primary, Key.V))
        {
            var clip = ui.GetClipboard();
            if (!string.IsNullOrWhiteSpace(clip))
            {
                _ = bridge.ImportFromTextAsync(clip, shell.SelectedSubId);
            }
        }
    }

    private void DrawToolbar(Ui ui, AppShell shell, IBackendBridge bridge, IReadOnlyList<ServerRowSnapshot> filtered)
    {
        using (ui.Row(new Box
        {
            Id = "servers-toolbar",
            Width = Size.Fill,
            PadX = 14,
            PadY = 8,
            Gap = 8,
            Align = Align.Center,
            Bg = Color.Surface,
        }))
        {
            ui.Text("Servers", new TextOpts { Font = Font.Medium, Size = 14f });
            ui.Badge($"{filtered.Count}", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });

            if (_selectedIds.Count > 0)
            {
                ui.Badge($"{_selectedIds.Count} selected", new BadgeOpts { Tone = Tone.Accent, Size = ControlSize.Sm });
                if (ui.Button("Delete", new ButtonOpts
                {
                    Icon = Icons.Trash2,
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Danger,
                    Tooltip = "Delete selected server(s) (Del)",
                }))
                {
                    RequestDelete(_selectedIds.ToList(), bridge);
                }

                if (ui.Button("Clear", new ButtonOpts { Icon = Icons.X, Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Clear selection (Esc)" }))
                {
                    ClearSelection();
                }
            }

            ui.Spacer();

            ui.Select("servers-sort", SortLabels, ref _sortIndex, new SelectOpts { Width = Size.Px(115) });

            if (ui.Button("Ping", new ButtonOpts
            {
                Icon = Icons.Zap,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Outline,
                Tooltip = "TCP Ping visible/selected servers (Ctrl+P)",
            }))
            {
                var ids = TargetIds(filtered);
                _ = bridge.RunPingAsync(ids, realDelay: false);
            }

            if (ui.Button("Real Delay", new ButtonOpts
            {
                Icon = Icons.Activity,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Outline,
                Tooltip = "Measure real proxy delay",
            }))
            {
                var ids = TargetIds(filtered);
                _ = bridge.RunPingAsync(ids, realDelay: true);
            }

            if (ui.Button("Import", new ButtonOpts
            {
                Icon = Icons.Clipboard,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Outline,
                Tooltip = "Import URI(s) from clipboard (Ctrl+V)",
            }))
            {
                var clip = ui.GetClipboard();
                if (!string.IsNullOrWhiteSpace(clip))
                {
                    _ = bridge.ImportFromTextAsync(clip, shell.SelectedSubId);
                }
            }

            if (ui.Button("Add", new ButtonOpts
            {
                Icon = Icons.Plus,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Primary,
                Tooltip = "Create a new server profile",
            }))
            {
                OpenNewServerEditor(shell, bridge);
            }

            var viewIdx = (int)shell.Preferences.ServerViewMode;
            if (ui.Segmented("servers-view-mode", ViewModeLabels, ref viewIdx, new SegmentedOpts { Size = ControlSize.Sm }))
            {
                shell.SetServerViewMode((ServerViewMode)viewIdx);
            }
        }
    }

    private void DrawTableView(Ui ui, AppShell shell, IBackendBridge bridge, IReadOnlyList<ServerRowSnapshot> rows)
    {
        using (ui.Row(new Box
        {
            Width = Size.Fill,
            Height = Size.Px(28),
            PadX = 12,
            Gap = 10,
            Align = Align.Center,
            Bg = Color.SurfaceMuted,
            Radius = 8f,
        }))
        {
            ui.Text("Server / Endpoint", new TextOpts { Width = Size.Fill, Size = 11f, Font = Font.Medium, Color = Color.TextMuted });
            ui.Text("Protocol", new TextOpts { Width = Size.Px(105), Size = 11f, Font = Font.Medium, Color = Color.TextMuted });
            ui.Text("Latency", new TextOpts { Width = Size.Px(90), Size = 11f, Font = Font.Medium, Color = Color.TextMuted });
            ui.Text("Traffic / Speed", new TextOpts { Width = Size.Px(120), Size = 11f, Font = Font.Medium, Color = Color.TextMuted });
            ui.Text("Action", new TextOpts { Width = Size.Px(176), Size = 11f, Font = Font.Medium, Color = Color.TextMuted, Align = TextAlign.Right });
        }

        using (ui.VirtualList("servers-vl", rows.Count, rowHeight: 54f, Size.Fill, out var first, out var last))
        {
            for (var i = first; i < last; i++)
            {
                var row = rows[i];
                var selected = _selectedIds.Contains(row.IndexId);
                using (ui.Id(row.IndexId))
                {
                    DrawTableRow(ui, shell, bridge, row, rows, selected);
                }
            }
        }
    }

    private void DrawTableRow(Ui ui, AppShell shell, IBackendBridge bridge, ServerRowSnapshot row, IReadOnlyList<ServerRowSnapshot> visibleRows, bool selected)
    {
        var rowBg = row.IsActive
            ? Color.FromToken(Token.AccentSubtle)
            : selected
                ? Color.FromToken(Token.Active)
                : Color.Surface;

        var borderColor = row.IsActive
            ? Color.Accent
            : selected
                ? Color.BorderStrong
                : Color.FromToken(Token.BorderSubtle);

        using (ui.Row(new Box
        {
            Id = $"srv-row-{row.IndexId}",
            Width = Size.Fill,
            Height = Size.Px(50),
            PadX = 12,
            Gap = 10,
            Align = Align.Center,
            Bg = rowBg,
            Border = row.IsActive ? 1.5f : 1f,
            BorderColor = borderColor,
            Radius = 8f,
        }))
        {
            using (ui.Row(new Box
            {
                Id = $"srv-hit-{row.IndexId}",
                Width = Size.Fill,
                Height = Size.Fill,
                Align = Align.Center,
                Gap = 10,
            }))
            {
                if (row.IsActive)
                {
                    StatusBadges.StatusDot(ui, Color.Success, 7f);
                }

                CountryBadge.Draw(ui, row.Remarks, row.Address);

                using (ui.Column(new Box { Width = Size.Fill, Gap = 2 }))
                {
                    using (ui.Box(new Box { Width = Size.Fill, Clip = true }))
                    {
                        EmojiText.Draw(ui, row.Remarks, new TextOpts
                        {
                            Font = Font.Medium,
                            Size = 13f,
                            Color = row.IsActive ? Color.Accent : Color.Foreground,
                            NoWrap = true,
                        });
                    }

                    var subLine = $"{row.SubRemarks} · {row.Network} · {row.StreamSecurity} · {row.Address}:{row.Port}";
                    ui.Text(subLine, new TextOpts
                    {
                        Size = 11f,
                        Color = Color.TextSecondary,
                        NoWrap = true,
                    });
                }

                using (ui.Box(new Box { Width = Size.Px(105), Align = Align.Start }))
                {
                    StatusBadges.ProtocolPill(ui, row.ConfigType.ToString());
                }

                using (ui.Box(new Box { Width = Size.Px(90), Align = Align.Start }))
                {
                    StatusBadges.LatencyPill(ui, row.DelayMs);
                }

                var statText = row.SpeedMbps > 0
                    ? $"{row.SpeedMbps:0.0} MB/s"
                    : !string.IsNullOrEmpty(row.TotalDown)
                        ? $"↓ {row.TotalDown}"
                        : "—";
                ui.Text(statText, new TextOpts
                {
                    Width = Size.Px(120),
                    Size = 11f,
                    Font = Font.Mono,
                    Tabular = true,
                    Color = Color.TextSecondary,
                    NoWrap = true,
                });
            }

            if (!shell.IsOverlayOpen)
            {
                var hitRect = ui.RectOf($"srv-hit-{row.IndexId}");
                if (hitRect.W > 0f && hitRect.H > 0f)
                {
                    var hit = ui.HitRegion($"srv-sel-{row.IndexId}", hitRect, new HitRegionOpts
                    {
                        Label = row.Remarks,
                        State = selected ? SemanticState.Selected : SemanticState.None,
                    });
                    if (hit.Clicked)
                    {
                        HandleRowClick(row.IndexId, visibleRows, ui.Modifiers);
                    }
                }
            }

            using (ui.Row(new Box { Width = Size.Px(176), Gap = 4, Justify = Justify.End, Align = Align.Center }))
            {
                if (ui.IconButton(Icons.Pencil, new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Ghost,
                    Tooltip = "Edit profile",
                }))
                {
                    _ = OpenEditServerAsync(bridge, row.IndexId);
                }

                if (ui.IconButton(Icons.Share2, new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Ghost,
                    Tooltip = "Share QR / URI",
                }))
                {
                    _ = OpenShareQrAsync(bridge, row);
                }

                if (ui.IconButton(Icons.Trash2, new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Ghost,
                    Tooltip = "Delete profile",
                }))
                {
                    RequestDelete([row.IndexId], bridge);
                }

                if (ui.Button("Connect", new ButtonOpts
                {
                    Size = ControlSize.Sm,
                    Variant = ButtonVariant.Outline,
                    Disabled = row.IsActive,
                    Tooltip = row.IsActive ? "Currently connected" : "Connect to this server",
                }))
                {
                    _ = bridge.ActivateServerAsync(row.IndexId);
                }
            }
        }

        DrawRowContextMenu(ui, shell, bridge, row);
    }

    private void DrawGlassCardsView(Ui ui, AppShell shell, IBackendBridge bridge, IReadOnlyList<ServerRowSnapshot> rows)
    {
        using (ui.Scroll(new ScrollOpts { Id = "servers-cards-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 10 }))
        using (ui.Box(new Box { Dir = Dir.Grid, MinColumnWidth = 285f, Width = Size.Fill, Gap = 12 }))
        {
            foreach (var row in rows)
            {
                var selected = _selectedIds.Contains(row.IndexId);
                using (ui.Id(row.IndexId))
                {
                    ui.DrawGlassCard(
                        $"card-{row.IndexId}",
                        shell.Washes,
                        false,
                        cardUi =>
                        {
                            using (cardUi.Column(new Box { Id = $"card-hit-{row.IndexId}", Width = Size.Fill, Gap = 8 }))
                            {
                                using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                                {
                                    CountryBadge.Draw(cardUi, row.Remarks, row.Address);
                                    using (cardUi.Column(new Box { Width = Size.Fill, Gap = 2 }))
                                    {
                                        using (cardUi.Box(new Box { Width = Size.Fill, Clip = true }))
                                        {
                                            EmojiText.Draw(cardUi, row.Remarks, new TextOpts
                                            {
                                                Font = Font.Medium,
                                                Size = 13.5f,
                                                Color = row.IsActive ? Color.Accent : Color.Foreground,
                                                NoWrap = true,
                                            });
                                        }

                                        cardUi.Text($"{row.Address}:{row.Port}", new TextOpts { Size = 11f, Font = Font.Mono, Color = Color.TextMuted, NoWrap = true });
                                    }

                                    if (row.IsActive)
                                    {
                                        StatusBadges.StatusDot(cardUi, Color.Success, 8f);
                                    }
                                }

                                using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 6 }))
                                {
                                    StatusBadges.ProtocolPill(cardUi, row.ConfigType.ToString());
                                    cardUi.Badge(row.Network, new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });
                                    cardUi.Spacer();
                                    StatusBadges.LatencyPill(cardUi, row.DelayMs);
                                }
                            }

                            if (!shell.IsOverlayOpen)
                            {
                                var hitRect = cardUi.RectOf($"card-hit-{row.IndexId}");
                                if (hitRect.W > 0f && hitRect.H > 0f)
                                {
                                    var hit = cardUi.HitRegion($"card-sel-{row.IndexId}", hitRect, new HitRegionOpts
                                    {
                                        Label = row.Remarks,
                                        State = selected ? SemanticState.Selected : SemanticState.None,
                                    });
                                    if (hit.Clicked)
                                    {
                                        HandleRowClick(row.IndexId, rows, cardUi.Modifiers);
                                    }
                                }
                            }

                            using (cardUi.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 6 }))
                            {
                                cardUi.Text(row.SubRemarks, new TextOpts { Size = 11f, Color = Color.TextSecondary, NoWrap = true });
                                cardUi.Spacer();

                                if (cardUi.IconButton(Icons.Pencil, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Edit" }))
                                {
                                    _ = OpenEditServerAsync(bridge, row.IndexId);
                                }

                                if (cardUi.IconButton(Icons.Share2, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Share QR / URI" }))
                                {
                                    _ = OpenShareQrAsync(bridge, row);
                                }

                                if (cardUi.IconButton(Icons.Trash2, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Delete profile" }))
                                {
                                    RequestDelete([row.IndexId], bridge);
                                }

                                if (cardUi.Button("Connect", new ButtonOpts
                                {
                                    Size = ControlSize.Sm,
                                    Variant = ButtonVariant.Outline,
                                    Disabled = row.IsActive,
                                    Tooltip = row.IsActive ? "Currently connected" : "Connect to this server",
                                }))
                                {
                                    _ = bridge.ActivateServerAsync(row.IndexId);
                                }
                            }
                        },
                        selected: selected,
                        active: row.IsActive);

                    DrawRowContextMenu(ui, shell, bridge, row);
                }
            }
        }
    }

    private void DrawRowContextMenu(Ui ui, AppShell shell, IBackendBridge bridge, ServerRowSnapshot row)
    {
        using (var ctx = ui.ContextMenu($"ctx-{row.IndexId}"))
        {
            if (!ctx.Open)
            {
                return;
            }

            if (ui.MenuItem("Set Active Server", new MenuItemOpts { Icon = Icons.Check }))
            {
                _ = bridge.ActivateServerAsync(row.IndexId);
            }

            if (ui.MenuItem("Edit Profile...", new MenuItemOpts { Icon = Icons.Pencil }))
            {
                _ = OpenEditServerAsync(bridge, row.IndexId);
            }

            if (ui.MenuItem("Share QR / URI...", new MenuItemOpts { Icon = Icons.Share2 }))
            {
                _ = OpenShareQrAsync(bridge, row);
            }

            if (ui.MenuItem("Copy Share URI", new MenuItemOpts { Icon = Icons.Copy }))
            {
                if (!string.IsNullOrEmpty(row.ShareUri))
                {
                    ui.SetClipboard(row.ShareUri);
                    shell.Toasts.Enqueue("Copied share URI to clipboard", Tone.Info);
                }
                else
                {
                    _ = QueueCopyShareUriAsync(bridge, row.IndexId);
                }
            }

            ui.MenuSeparator();
            if (ui.MenuItem("TCP Ping", new MenuItemOpts { Icon = Icons.Zap }))
            {
                _ = bridge.RunPingAsync([row.IndexId], realDelay: false);
            }

            if (ui.MenuItem("Real Delay", new MenuItemOpts { Icon = Icons.Activity }))
            {
                _ = bridge.RunPingAsync([row.IndexId], realDelay: true);
            }

            if (ui.MenuItem("Speedtest", new MenuItemOpts { Icon = Icons.TrendingUp }))
            {
                _ = bridge.RunSpeedtestAsync([row.IndexId]);
            }

            ui.MenuSeparator();
            if (ui.MenuItem("Duplicate", new MenuItemOpts { Icon = Icons.Layers }))
            {
                _ = bridge.DuplicateServersAsync([row.IndexId]);
            }

            var deleteIds = _selectedIds.Contains(row.IndexId) && _selectedIds.Count > 1
                ? _selectedIds.ToList()
                : [row.IndexId];
            var deleteLabel = deleteIds.Count > 1 ? $"Delete {deleteIds.Count} Selected" : "Delete";
            if (ui.MenuItem(deleteLabel, new MenuItemOpts { Icon = Icons.Trash2, Danger = true }))
            {
                RequestDelete(deleteIds, bridge);
            }
        }
    }

    public void RequestDelete(IReadOnlyList<string> ids, IBackendBridge bridge)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var distinctIds = ids.Distinct(StringComparer.Ordinal).ToList();
        var targets = bridge.Servers.Where(s => distinctIds.Contains(s.IndexId)).ToList();
        var includesActive = targets.Any(s => s.IsActive);

        if (distinctIds.Count > 1 || includesActive)
        {
            _pendingDeleteIds = distinctIds;
            _pendingDeleteSummary = distinctIds.Count == 1
                ? $"Delete the active server \"{targets.FirstOrDefault()?.Remarks ?? distinctIds[0]}\"? The core will switch to another server or stop if none remain."
                : includesActive
                    ? $"Delete {distinctIds.Count} selected servers (including the currently active server)?"
                    : $"Delete {distinctIds.Count} selected servers? This cannot be undone.";
            _confirmDeleteOpen = true;
            return;
        }

        ExecuteDelete(distinctIds, bridge);
    }

    private void ExecuteDelete(IReadOnlyList<string> ids, IBackendBridge bridge)
    {
        foreach (var id in ids)
        {
            _selectedIds.Remove(id);
            if (string.Equals(_focusedId, id, StringComparison.Ordinal))
            {
                _focusedId = null;
            }

            if (string.Equals(_anchorId, id, StringComparison.Ordinal))
            {
                _anchorId = null;
            }
        }

        _ = bridge.DeleteServersAsync(ids);
    }

    private void DrawDeleteConfirmDialog(Ui ui, IBackendBridge bridge)
    {
        if (!_confirmDeleteOpen)
        {
            return;
        }

        var title = _pendingDeleteIds.Count > 1 ? $"Delete {_pendingDeleteIds.Count} Servers?" : "Delete Active Server?";
        using var dlg = ui.Dialog(title, ref _confirmDeleteOpen, new DialogOpts { Width = 420f });
        if (!dlg.Open)
        {
            return;
        }

        ui.Text(_pendingDeleteSummary, new TextOpts { Size = 13f, Color = Color.TextSecondary });

        using (ui.DialogFooter())
        {
            if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
            {
                _confirmDeleteOpen = false;
                _pendingDeleteIds.Clear();
            }

            if (ui.Button("Delete", new ButtonOpts { Variant = ButtonVariant.Danger, Icon = Icons.Trash2 }))
            {
                var ids = _pendingDeleteIds.ToList();
                _pendingDeleteIds.Clear();
                _confirmDeleteOpen = false;
                ExecuteDelete(ids, bridge);
            }
        }
    }

    private static void DrawEmptyState(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 10 }))
        {
            ui.Icon(Icons.Server, 32f, Color.TextMuted);
            ui.Text("No matching servers", new TextOpts { Font = Font.Medium, Size = 16f });
            ui.Text("Import links from clipboard (Ctrl+V), adjust filters, or add a profile manually.",
                new TextOpts { Size = 13f, Color = Color.TextSecondary });

            using (ui.Row(new Box { Gap = 8 }))
            {
                if (ui.Button("Import Clipboard", new ButtonOpts { Icon = Icons.Clipboard, Variant = ButtonVariant.Outline }))
                {
                    var clip = ui.GetClipboard();
                    if (!string.IsNullOrWhiteSpace(clip))
                    {
                        _ = bridge.ImportFromTextAsync(clip, shell.SelectedSubId);
                    }
                }

                if (ui.Button("Add VLESS Server", new ButtonOpts { Icon = Icons.Plus, Variant = ButtonVariant.Primary }))
                {
                    OpenNewServerEditor(shell, bridge);
                }
            }
        }
    }

    private IReadOnlyList<string> TargetIds(IReadOnlyList<ServerRowSnapshot> visible)
    {
        if (_selectedIds.Count > 0)
        {
            return _selectedIds.ToList();
        }

        if (!string.IsNullOrEmpty(_focusedId) && visible.Any(r => r.IndexId == _focusedId))
        {
            return [_focusedId];
        }

        return visible.Select(r => r.IndexId).ToList();
    }

    private static void OpenNewServerEditor(AppShell shell, IBackendBridge bridge)
    {
        var item = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Port = 443,
            Network = "raw",
            StreamSecurity = "reality",
            Subid = shell.SelectedSubId ?? string.Empty,
        };

        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestEditServer(item);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestEditServer(item);
        }
    }

    private static async Task OpenEditServerAsync(IBackendBridge bridge, string indexId)
    {
        var item = await bridge.GetProfileItemAsync(indexId);
        if (item is null)
        {
            return;
        }

        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestEditServer(item);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestEditServer(item);
        }
    }

    private static async Task OpenShareQrAsync(IBackendBridge bridge, ServerRowSnapshot row)
    {
        var uri = string.IsNullOrEmpty(row.ShareUri)
            ? await bridge.GetShareUriAsync(row.IndexId)
            : row.ShareUri;

        if (string.IsNullOrWhiteSpace(uri))
        {
            return;
        }

        if (bridge is FakeBackendBridge fake)
        {
            fake.RequestShareQr(row.Remarks, uri);
        }
        else if (bridge is ServiceLibBackendBridge real)
        {
            real.RequestShareQr(row.Remarks, uri);
        }
    }

    private async Task QueueCopyShareUriAsync(IBackendBridge bridge, string indexId)
    {
        var uri = await bridge.GetShareUriAsync(indexId);
        if (!string.IsNullOrWhiteSpace(uri))
        {
            Interlocked.Exchange(ref _pendingClipboardCopy, uri);
        }
    }
}
