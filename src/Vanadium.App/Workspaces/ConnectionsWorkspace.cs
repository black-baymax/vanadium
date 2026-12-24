using CuiSharp;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed class ConnectionsWorkspace
{
    private static readonly string[] TabNames = ["Live Connections", "Proxy Groups & Telemetry"];

    private readonly float[] _downHistory = new float[60];
    private readonly float[] _upHistory = new float[60];
    private readonly (float X, float Y)[] _downPts = new (float X, float Y)[60];
    private readonly (float X, float Y)[] _upPts = new (float X, float Y)[60];
    private int _sampleCount;
    private long _lastRecordedSeq = -1;
    private DateTimeOffset _lastAutoRefreshUtc = DateTimeOffset.MinValue;
    private string _hostFilter = string.Empty;

    public int SampleCount => _sampleCount;

    public void RecordSample(LiveSpeedSnapshot speed)
    {
        if (_sampleCount > 0 && speed.SampleSequence == _lastRecordedSeq)
        {
            return;
        }

        _lastRecordedSeq = speed.SampleSequence;
        var downKb = MathF.Max(0f, speed.ProxyDownBps / 1024f);
        var upKb = MathF.Max(0f, speed.ProxyUpBps / 1024f);
        if (_sampleCount < _downHistory.Length)
        {
            _downHistory[_sampleCount] = downKb;
            _upHistory[_sampleCount] = upKb;
            _sampleCount++;
        }
        else
        {
            Array.Copy(_downHistory, 1, _downHistory, 0, _downHistory.Length - 1);
            Array.Copy(_upHistory, 1, _upHistory, 0, _upHistory.Length - 1);
            _downHistory[^1] = downKb;
            _upHistory[^1] = upKb;
        }
    }

    public void Draw(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        if (ui.Window is not null && (DateTimeOffset.UtcNow - _lastAutoRefreshUtc) >= TimeSpan.FromSeconds(2))
        {
            _lastAutoRefreshUtc = DateTimeOffset.UtcNow;
            _ = bridge.RefreshClashAsync();
        }

        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 10 }))
            {
                ui.Heading("Connections & Proxies", 3);
                ui.Badge(bridge.Speed.RunningCoreName, new BadgeOpts { Tone = Tone.Info, Size = ControlSize.Sm, Dot = true });
                ui.Spacer();

                if (ui.Button("Refresh", new ButtonOpts { Icon = Icons.RefreshCw, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                {
                    _ = bridge.RefreshClashAsync();
                }
            }

            var tab = shell.ConnectionsTabIndex;
            if (ui.Tabs("conn-tabs", TabNames, ref tab))
            {
                shell.ConnectionsTabIndex = tab;
            }

            if (shell.ConnectionsTabIndex == 0)
            {
                DrawConnectionsTab(ui, bridge);
            }
            else
            {
                DrawProxiesAndTelemetryTab(ui, bridge);
            }
        }
    }

    private void DrawConnectionsTab(Ui ui, IBackendBridge bridge)
    {
        var query = _hostFilter.Trim();
        var rows = bridge.Connections
            .Where(c => string.IsNullOrEmpty(query) ||
                        c.Host.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        c.Chain.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        c.ProcessPath.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
        {
            ui.Search("conn-filter", ref _hostFilter, new InputOpts
            {
                Placeholder = "Filter host, chain, or process...",
                Size = ControlSize.Sm,
                Clearable = true,
                Width = Size.Px(280),
            });

            ui.Badge($"{rows.Count} active", new BadgeOpts { Tone = Tone.Accent, Size = ControlSize.Sm });
            ui.Spacer();

            if (ui.Button("Close All", new ButtonOpts
            {
                Icon = Icons.X,
                Size = ControlSize.Sm,
                Variant = ButtonVariant.Danger,
                Disabled = rows.Count == 0,
            }))
            {
                _ = bridge.CloseConnectionAsync(null);
            }
        }

        if (rows.Count == 0)
        {
            var coreName = bridge.Speed.RunningCoreName;
            var isDualCore = coreName.Contains("Xray +", StringComparison.OrdinalIgnoreCase);
            var isXray = string.Equals(coreName, "Xray", StringComparison.OrdinalIgnoreCase);
            var hint = isDualCore
                ? "Dual-core mode active: System Proxy traffic goes directly through Xray and is counted in throughput telemetry above. Only TUN-captured sockets appear in Live Connections."
                : isXray
                    ? "Xray core does not expose a per-socket Clash API. Enable TUN (sing-box) for live socket list, or monitor Proxy throughput in Proxy Groups & Telemetry."
                    : "No active connections reported. Traffic appears here automatically or click Refresh.";

            using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 10 }))
            {
                ui.Icon(Icons.Activity, 28f, Color.TextMuted);
                ui.Text("No active connections reported", new TextOpts { Font = Font.Medium, Size = 15f });
                ui.Text(hint, new TextOpts { Size = 12.5f, Color = Color.TextSecondary, Align = TextAlign.Center });

                using (ui.Row(new Box
                {
                    PadX = 14,
                    PadY = 8,
                    Gap = 16,
                    Bg = Color.Surface,
                    Border = 1f,
                    BorderColor = Color.FromToken(Token.BorderSubtle),
                    Radius = 8f,
                    Align = Align.Center,
                }))
                {
                    ui.Text($"Proxy ↓ {TrafficFormat.FormatRate(bridge.Speed.ProxyDownBps)}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.Accent });
                    ui.Text($"Proxy ↑ {TrafficFormat.FormatRate(bridge.Speed.ProxyUpBps)}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.Success });
                    ui.Text($"Direct ↓ {TrafficFormat.FormatRate(bridge.Speed.DirectDownBps)}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.TextSecondary });
                }
            }

            return;
        }

        using (ui.VirtualList("conn-vl", rows.Count, rowHeight: 46f, Size.Fill, out var first, out var last))
        {
            for (var i = first; i < last; i++)
            {
                var conn = rows[i];
                using (ui.Id(conn.Id))
                using (ui.Row(new Box
                {
                    Width = Size.Fill,
                    Height = Size.Px(42),
                    PadX = 12,
                    Gap = 10,
                    Align = Align.Center,
                    Bg = Color.Surface,
                    Border = 1f,
                    BorderColor = Color.FromToken(Token.BorderSubtle),
                    Radius = 8f,
                }))
                {
                    using (ui.Column(new Box { Width = Size.Fill, Gap = 2 }))
                    {
                        ui.Text(conn.Host, new TextOpts { Font = Font.Medium, Size = 13f, NoWrap = true });
                        var sub = $"{conn.Network.ToUpperInvariant()} · {conn.Chain}" +
                                  (string.IsNullOrEmpty(conn.ProcessPath) ? string.Empty : $" · {Path.GetFileName(conn.ProcessPath)}");
                        ui.Text(sub, new TextOpts { Size = 11f, Color = Color.TextSecondary, NoWrap = true });
                    }

                    ui.Text($"↓ {TrafficFormat.FormatBytes((long)conn.DownloadBytes)}  ↑ {TrafficFormat.FormatBytes((long)conn.UploadBytes)}",
                        new TextOpts { Size = 11.5f, Font = Font.Mono, Tabular = true, Color = Color.TextSecondary, NoWrap = true });

                    ui.Text(conn.Elapsed, new TextOpts { Size = 11f, Font = Font.Mono, Color = Color.TextMuted, NoWrap = true });

                    if (ui.IconButton(Icons.X, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Close connection" }))
                    {
                        _ = bridge.CloseConnectionAsync(conn.Id);
                    }
                }
            }
        }
    }

    private void DrawProxiesAndTelemetryTab(Ui ui, IBackendBridge bridge)
    {
        var speed = bridge.Speed;
        var hasBackendHistory = speed.DownHistoryKbps is { Length: > 0 } && speed.UpHistoryKbps is { Length: > 0 };
        var downSource = hasBackendHistory ? speed.DownHistoryKbps! : _downHistory;
        var upSource = hasBackendHistory ? speed.UpHistoryKbps! : _upHistory;
        var count = Math.Clamp(hasBackendHistory ? Math.Min(downSource.Length, upSource.Length) : _sampleCount, 1, 60);
        var peakKb = 0f;
        for (var i = 0; i < count; i++)
        {
            if (downSource[i] > peakKb) peakKb = downSource[i];
            if (upSource[i] > peakKb) peakKb = upSource[i];
        }

        using (ui.Scroll(new ScrollOpts { Id = "proxies-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 12 }))
        {
            using (ui.Box(new Box { Dir = Dir.Grid, Columns = 4, MinColumnWidth = 170f, Width = Size.Fill, Gap = 10 }))
            {
                DrawKpiTile(ui, "Download", TrafficFormat.FormatRate(speed.ProxyDownBps), Color.Accent);
                DrawKpiTile(ui, "Upload", TrafficFormat.FormatRate(speed.ProxyUpBps), Color.Success);
                DrawKpiTile(ui, "Direct", $"{TrafficFormat.FormatRate(speed.DirectDownBps)} / {TrafficFormat.FormatRate(speed.DirectUpBps)}", Color.Foreground);
                DrawKpiTile(ui, "Active Core", $"{speed.RunningCoreName} · {speed.InboundSummary}", Color.Foreground);
            }

            using (ui.Column(new Box
            {
                Id = "telemetry-chart-card",
                Width = Size.Fill,
                Bg = Color.Surface,
                Border = 1f,
                BorderColor = Color.FromToken(Token.BorderSubtle),
                Radius = 12f,
                Pad = 14,
                Gap = 10,
            }))
            {
                using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 12 }))
                {
                    ui.Text("Live Proxy Throughput", new TextOpts { Font = Font.Medium, Size = 13.5f });
                    ui.Spacer();

                    StatusBadges.StatusDot(ui, Color.Accent, 6f);
                    ui.Text($"↓ {TrafficFormat.FormatRate(speed.ProxyDownBps)}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.Accent, NoWrap = true });

                    StatusBadges.StatusDot(ui, Color.Success, 6f);
                    ui.Text($"↑ {TrafficFormat.FormatRate(speed.ProxyUpBps)}", new TextOpts { Size = 12f, Font = Font.Mono, Tabular = true, Color = Color.Success, NoWrap = true });

                    ui.Text($"Peak {TrafficFormat.FormatKbRate(peakKb)}", new TextOpts { Size = 11.5f, Font = Font.Mono, Tabular = true, Color = Color.TextMuted, NoWrap = true });
                }

                ui.Canvas("live-speed-chart", Size.Fill, Size.Px(170), (paint, rect) =>
                {
                    DrawGradientThroughputChart(paint, rect, downSource, upSource, count, peakKb);
                });
            }

            if (bridge.ProxyGroups.Count == 0)
            {
                using (ui.Column(new Box
                {
                    Width = Size.Fill,
                    Bg = Color.Surface,
                    Border = 1f,
                    BorderColor = Color.FromToken(Token.BorderSubtle),
                    Radius = 12f,
                    Pad = 18,
                    Gap = 4,
                    Align = Align.Center,
                }))
                {
                    ui.Text("No proxy groups available yet", new TextOpts { Font = Font.Medium, Size = 13.5f });
                    ui.Text("Add or connect a server profile to view core node selection and delays.", new TextOpts { Size = 12f, Color = Color.TextSecondary });
                }

                return;
            }

            foreach (var group in bridge.ProxyGroups)
            {
                using (ui.Id(group.Name))
                using (ui.Column(new Box
                {
                    Width = Size.Fill,
                    Bg = Color.Surface,
                    Border = 1f,
                    BorderColor = Color.FromToken(Token.BorderSubtle),
                    Radius = 12f,
                    Pad = 14,
                    Gap = 10,
                }))
                {
                    using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                    {
                        ui.Text(group.Name, new TextOpts { Font = Font.Medium, Size = 14f });
                        ui.Badge(group.Type, new BadgeOpts { Tone = Tone.Info, Size = ControlSize.Sm });

                        if (!string.IsNullOrEmpty(group.Now))
                        {
                            ui.Badge("Active", new BadgeOpts { Tone = Tone.Success, Size = ControlSize.Sm, Dot = true });
                            EmojiText.Draw(ui, group.Now, new TextOpts { Size = 12f, Color = Color.TextSecondary, NoWrap = true });
                        }

                        ui.Spacer();
                        if (ui.Button("Test Delays", new ButtonOpts { Icon = Icons.Zap, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                        {
                            if (group.IsClashGroup)
                            {
                                _ = bridge.TestClashGroupDelayAsync(group.Name);
                            }
                            else
                            {
                                var ids = group.Nodes
                                    .Where(n => !string.IsNullOrEmpty(n.IndexId))
                                    .Select(n => n.IndexId!)
                                    .ToList();
                                if (ids.Count > 0)
                                {
                                    _ = bridge.RunPingAsync(ids, realDelay: true);
                                }
                            }
                        }
                    }

                    using (ui.Box(new Box { Dir = Dir.Grid, MinColumnWidth = 220f, Width = Size.Fill, Gap = 8 }))
                    {
                        foreach (var node in group.Nodes)
                        {
                            var nodeHitId = $"pg-node-{group.Name}-{node.IndexId ?? node.Name}";
                            using (ui.Id(node.IndexId ?? node.Name))
                            {
                                using (ui.Row(new Box
                                {
                                    Id = nodeHitId,
                                    Width = Size.Fill,
                                    Height = Size.Px(34),
                                    PadX = 10,
                                    Gap = 8,
                                    Align = Align.Center,
                                    Bg = node.IsActive ? Color.FromToken(Token.AccentSubtle) : Color.SurfaceMuted,
                                    Border = node.IsActive ? 1.5f : 1f,
                                    BorderColor = node.IsActive ? Color.Accent : Color.FromToken(Token.BorderSubtle),
                                    Radius = 8f,
                                }))
                                {
                                    if (node.IsActive)
                                    {
                                        StatusBadges.StatusDot(ui, Color.Success, 6f);
                                    }

                                    using (ui.Box(new Box { Width = Size.Fill, Clip = true }))
                                    {
                                        var displayName = string.IsNullOrWhiteSpace(node.Name)
                                            ? (string.IsNullOrWhiteSpace(node.Type) ? "Node" : node.Type)
                                            : node.Name;
                                        EmojiText.Draw(ui, displayName, new TextOpts
                                        {
                                            Font = Font.Medium,
                                            Size = 12f,
                                            Color = node.IsActive ? Color.Accent : Color.Foreground,
                                            NoWrap = true,
                                        });
                                    }

                                    if (node.DelayMs > 0)
                                    {
                                        StatusBadges.LatencyPill(ui, node.DelayMs);
                                    }
                                    else if (node.DelayMs < 0)
                                    {
                                        ui.Badge("Timeout", new BadgeOpts { Tone = Tone.Danger, Size = ControlSize.Sm });
                                    }
                                }

                                var rect = ui.RectOf(nodeHitId);
                                if (rect.W > 0f && rect.H > 0f)
                                {
                                    var hit = ui.HitRegion($"pg-hit-{group.Name}-{node.IndexId ?? node.Name}", rect, new HitRegionOpts
                                    {
                                        Label = node.Name,
                                        State = node.IsActive ? SemanticState.Selected : SemanticState.None,
                                    });
                                    if (hit.Clicked)
                                    {
                                        if (group.IsClashGroup)
                                        {
                                            _ = bridge.SelectClashProxyAsync(group.Name, node.Name);
                                        }
                                        else if (!string.IsNullOrEmpty(node.IndexId))
                                        {
                                            _ = bridge.ActivateServerAsync(node.IndexId);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private static void DrawKpiTile(Ui ui, string label, string value, Color valueColor)
    {
        using (ui.Column(new Box
        {
            Width = Size.Fill,
            Bg = Color.Surface,
            Border = 1f,
            BorderColor = Color.FromToken(Token.BorderSubtle),
            Radius = 10f,
            PadX = 12,
            PadY = 10,
            Gap = 3,
        }))
        {
            ui.Text(label, new TextOpts { Size = 11f, Color = Color.TextMuted, NoWrap = true });
            ui.Text(value, new TextOpts { Font = Font.Mono, Tabular = true, Size = 13.5f, Color = valueColor, NoWrap = true });
        }
    }

    private void DrawGradientThroughputChart(Ui paint, RectF rect, float[] downSource, float[] upSource, int sampleCount, float peakKb)
    {
        const float leftPad = 64f;
        const float rightPad = 8f;
        const float topPad = 10f;
        const float bottomPad = 10f;

        var plotX = rect.X + leftPad;
        var plotY = rect.Y + topPad;
        var plotW = MathF.Max(24f, rect.W - leftPad - rightPad);
        var plotH = MathF.Max(24f, rect.H - topPad - bottomPad);
        var baselineY = plotY + plotH;

        var maxVal = ComputeNiceMaxKb(peakKb);
        var gridColor = paint.ColorOf(Color.FromToken(Token.BorderSubtle));
        var mutedColor = paint.ColorOf(Color.TextMuted);
        var downColor = paint.ColorOf(Color.Accent);
        var upColor = paint.ColorOf(Color.Success);

        for (var g = 0; g <= 3; g++)
        {
            var frac = g / 3f;
            var y = baselineY - (plotH * frac);
            paint.DrawLine(plotX, y, plotX + plotW, y, 1f, gridColor);
            paint.DrawText(TrafficFormat.FormatKbRate(maxVal * frac), rect.X + 2f, y - 6f, mutedColor, 10f, Font.Mono);
        }

        // Right-aligned 60-sample timeline so new samples enter cleanly on the right without stretching jitter.
        var totalSlots = _downPts.Length;
        var n = Math.Clamp(sampleCount, 1, Math.Min(totalSlots, Math.Min(downSource.Length, upSource.Length)));
        var padLeftSlots = totalSlots - n;
        var downSpan = _downPts.AsSpan(0, totalSlots);
        var upSpan = _upPts.AsSpan(0, totalSlots);

        for (var i = 0; i < totalSlots; i++)
        {
            var t = i / (float)(totalSlots - 1);
            var x = plotX + (t * plotW);
            var downVal = 0f;
            var upVal = 0f;
            if (i >= padLeftSlots)
            {
                var srcIdx = i - padLeftSlots;
                downVal = downSource[srcIdx];
                upVal = upSource[srcIdx];
            }

            var yDown = baselineY - (Math.Clamp(downVal / maxVal, 0f, 1f) * plotH);
            var yUp = baselineY - (Math.Clamp(upVal / maxVal, 0f, 1f) * plotH);
            downSpan[i] = (x, yDown);
            upSpan[i] = (x, yUp);
        }

        const int strips = 96;
        var stripW = (plotW / strips) + 0.75f;
        var downTop = new Color(downColor.R, downColor.G, downColor.B, 92);
        var downBottom = new Color(downColor.R, downColor.G, downColor.B, 4);
        var upTop = new Color(upColor.R, upColor.G, upColor.B, 60);
        var upBottom = new Color(upColor.R, upColor.G, upColor.B, 2);

        for (var s = 0; s < strips; s++)
        {
            var t = (s + 0.5f) / strips;
            var sx = plotX + (s * (plotW / strips));

            var yDown = SamplePolylineY(downSpan, t);
            if (baselineY - yDown > 1f)
            {
                paint.DrawRectGradient(new RectF(sx, yDown, stripW, baselineY - yDown), downTop, downBottom, 0f);
            }

            var yUp = SamplePolylineY(upSpan, t);
            if (baselineY - yUp > 1f)
            {
                paint.DrawRectGradient(new RectF(sx, yUp, stripW, baselineY - yUp), upTop, upBottom, 0f);
            }
        }

        paint.DrawPolyline(upSpan, 1.75f, upColor, closed: false);
        paint.DrawPolyline(downSpan, 2.0f, downColor, closed: false);

        var lastUp = upSpan[^1];
        var lastDown = downSpan[^1];
        paint.DrawCircle(lastUp.X, lastUp.Y, 3f, upColor);
        paint.DrawCircle(lastDown.X, lastDown.Y, 3.5f, downColor);
    }

    private static float ComputeNiceMaxKb(float peakKb)
    {
        if (peakKb <= 12f)
        {
            return 12f;
        }

        var target = peakKb * 1.15f;
        var mag = MathF.Pow(10f, MathF.Floor(MathF.Log10(target)));
        var norm = target / mag;
        var nice = norm switch
        {
            <= 1.5f => 1.5f,
            <= 3f => 3f,
            <= 6f => 6f,
            _ => 10f,
        };
        return MathF.Ceiling((nice * mag) / 3f) * 3f;
    }

    private static float SamplePolylineY(ReadOnlySpan<(float X, float Y)> pts, float t)
    {
        var scaled = Math.Clamp(t, 0f, 1f) * (pts.Length - 1);
        var idx = (int)MathF.Floor(scaled);
        if (idx >= pts.Length - 1)
        {
            return pts[^1].Y;
        }

        var frac = scaled - idx;
        return pts[idx].Y + ((pts[idx + 1].Y - pts[idx].Y) * frac);
    }
}
