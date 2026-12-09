using System.Globalization;
using CuiSharp;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Workspaces;

public sealed class LogsWorkspace : IDisposable
{
    public sealed record ParsedLogEntry(
        string TimeText,
        LogLevel Level,
        string Category,
        string Message,
        string RawText);

    private const int MaxEntries = 1500;
    private static readonly string[] LevelFilters = ["All", "Info", "Warn", "Error"];
    private static readonly string[] ViewModes = ["Structured", "Raw"];
    private static readonly string[] LevelTags = ["[Info]", "[Warning]", "[Warn]", "[Error]", "[Debug]", "[Trace]"];

    private readonly LogBuffer _buffer = new(maxLines: MaxEntries, maxChars: 256 * 1024);
    private readonly List<ParsedLogEntry> _entries = new(256);
    private int _errorCount;
    private int _warnCount;
    private int _infoCount;
    private int _viewModeIdx;
    private int _levelFilterIdx;
    private string _searchQuery = string.Empty;
    private bool _autoScroll = true;
    private int _lastFilteredCount;
    private bool _disposed;

    public IReadOnlyList<ParsedLogEntry> Entries => _entries;
    public int LineCount => _entries.Count;
    public int ErrorCount => _errorCount;
    public int WarnCount => _warnCount;
    public int InfoCount => _infoCount;

    public void Ingest(IReadOnlyList<LogEntrySnapshot> entries)
    {
        if (_disposed || entries.Count == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            AppendParsedLines(entry.Text, entry.Level, entry.Timestamp);
        }
    }

    public void AppendLocal(string line, LogLevel level = LogLevel.Info)
    {
        if (_disposed || string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        AppendParsedLines(line, level, ts);
    }

    public void Clear()
    {
        if (_disposed)
        {
            return;
        }

        _buffer.Clear();
        _entries.Clear();
        _errorCount = 0;
        _warnCount = 0;
        _infoCount = 0;
        _lastFilteredCount = 0;
    }

    public IReadOnlyList<ParsedLogEntry> FilterEntries()
    {
        var query = _searchQuery.Trim();
        var levelFilter = _levelFilterIdx;
        if (levelFilter == 0 && string.IsNullOrEmpty(query))
        {
            return _entries;
        }

        var result = new List<ParsedLogEntry>(_entries.Count);
        foreach (var entry in _entries)
        {
            var matchesLevel = levelFilter switch
            {
                1 => entry.Level is LogLevel.Info or LogLevel.Debug or LogLevel.Trace,
                2 => entry.Level == LogLevel.Warn,
                3 => entry.Level == LogLevel.Error,
                _ => true,
            };

            if (!matchesLevel)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query) &&
                !entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.TimeText.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(entry);
        }

        return result;
    }

    public void DrawMiniDrawer(Ui ui, AppShell shell, IBackendBridge bridge)
    {
        using (ui.Column(new Box
        {
            Id = "servers-mini-drawer",
            Width = Size.Fill,
            Height = Size.Px(132),
            PadX = 14,
            PadY = 8,
            Gap = 5,
            Bg = Color.SurfaceMuted,
            Clip = true,
        }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
            {
                var lastLevel = _entries.Count > 0 ? _entries[^1].Level : LogLevel.Info;
                var dotColor = lastLevel == LogLevel.Error
                    ? Color.Danger
                    : lastLevel == LogLevel.Warn
                        ? Color.Warning
                        : bridge.Speed.ActiveLatencyMs > 0
                            ? Color.Success
                            : Color.TextMuted;
                StatusBadges.StatusDot(ui, dotColor, 7f);

                ui.Text("Live Log", new TextOpts { Font = Font.Medium, Size = 11.5f, Color = Color.TextSecondary, NoWrap = true });
                ui.Text("•", new TextOpts { Size = 11.5f, Color = Color.TextMuted, NoWrap = true });
                EmojiText.Draw(ui, bridge.Speed.ActiveServerSummary, new TextOpts { Size = 11.5f, Color = Color.TextMuted, NoWrap = true });

                if (_errorCount > 0)
                {
                    ui.Badge($"{_errorCount} err", new BadgeOpts { Tone = Tone.Danger, Size = ControlSize.Sm });
                }

                if (_warnCount > 0)
                {
                    ui.Badge($"{_warnCount} warn", new BadgeOpts { Tone = Tone.Warning, Size = ControlSize.Sm });
                }

                ui.Spacer();

                if (ui.IconButton(Icons.Copy, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Copy logs" }))
                {
                    ui.SetClipboard(_buffer.Text());
                    shell.Toasts.Enqueue("Copied logs to clipboard", Tone.Info);
                }

                if (ui.IconButton(Icons.Trash2, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Clear logs" }))
                {
                    Clear();
                }

                if (ui.Button("Full Logs", new ButtonOpts { Icon = Icons.Maximize2, Size = ControlSize.Sm, Variant = ButtonVariant.Ghost }))
                {
                    shell.NavigateTo(WorkspaceId.Logs);
                }

                if (ui.IconButton(Icons.X, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Hide drawer" }))
                {
                    shell.Preferences.ShowBottomDrawer = false;
                    shell.SavePreferences();
                }
            }

            if (_entries.Count == 0)
            {
                ui.Text("Waiting for core events...", new TextOpts { Size = 11.5f, Font = Font.Mono, Color = Color.TextMuted });
                return;
            }

            var start = Math.Max(0, _entries.Count - 4);
            for (var i = start; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                using (ui.Id(i))
                using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
                {
                    ui.Text(entry.TimeText, new TextOpts
                    {
                        Width = Size.Px(58),
                        Size = 11f,
                        Font = Font.Mono,
                        Tabular = true,
                        Color = Color.TextMuted,
                        NoWrap = true,
                    });

                    DrawLevelBadge(ui, entry.Level);

                    ui.Text(entry.Category, new TextOpts
                    {
                        Width = Size.Px(56),
                        Size = 10.5f,
                        Font = Font.Mono,
                        Color = Color.TextMuted,
                        NoWrap = true,
                    });

                    var msgColor = entry.Level switch
                    {
                        LogLevel.Error => Color.Danger,
                        LogLevel.Warn => Color.Warning,
                        _ => Color.TextSecondary,
                    };

                    using (ui.Box(new Box { Width = Size.Fill, Clip = true }))
                    {
                        EmojiText.Draw(ui, entry.Message, new TextOpts
                        {
                            Size = 11.5f,
                            Font = Font.Mono,
                            Color = msgColor,
                            NoWrap = true,
                        });
                    }
                }
            }
        }
    }

    public void Draw(Ui ui)
    {
        using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Pad = 16, Gap = 12 }))
        {
            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
            {
                ui.Heading("Core & Application Logs", 3);
                ui.Badge($"{LineCount} lines", new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });

                if (_errorCount > 0)
                {
                    ui.Badge($"{_errorCount} error", new BadgeOpts { Tone = Tone.Danger, Size = ControlSize.Sm });
                }

                if (_warnCount > 0)
                {
                    ui.Badge($"{_warnCount} warn", new BadgeOpts { Tone = Tone.Warning, Size = ControlSize.Sm });
                }

                if (_infoCount > 0)
                {
                    ui.Badge($"{_infoCount} info", new BadgeOpts { Tone = Tone.Info, Size = ControlSize.Sm });
                }

                ui.Spacer();

                ui.Segmented("logs-view-mode", ViewModes, ref _viewModeIdx, new SegmentedOpts { Size = ControlSize.Sm });

                if (ui.Button("Copy All", new ButtonOpts { Icon = Icons.Copy, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                {
                    ui.SetClipboard(_buffer.Text());
                }

                if (ui.Button("Clear", new ButtonOpts { Icon = Icons.Trash2, Size = ControlSize.Sm, Variant = ButtonVariant.Outline }))
                {
                    Clear();
                }
            }

            if (_viewModeIdx == 1)
            {
                var (_, vh) = ui.ViewportSize();
                var logHeight = MathF.Max(220f, vh - 160f);
                ui.LogView("main-log-view", _buffer, new LogViewOpts
                {
                    Width = Size.Fill,
                    Height = logHeight,
                    Timestamps = true,
                });
                return;
            }

            using (ui.Row(new Box { Width = Size.Fill, Align = Align.Center, Gap = 8 }))
            {
                ui.Search("logs-search", ref _searchQuery, new InputOpts
                {
                    Placeholder = "Filter logs by host, category, or message...",
                    Size = ControlSize.Sm,
                    Clearable = true,
                    Width = Size.Px(300),
                });

                ui.Segmented("logs-level-filter", LevelFilters, ref _levelFilterIdx, new SegmentedOpts { Size = ControlSize.Sm });

                ui.Spacer();
                ui.Switch("Auto-scroll", ref _autoScroll);
            }

            var filtered = FilterEntries();
            if (filtered.Count == 0)
            {
                using (ui.Column(new Box { Width = Size.Fill, Height = Size.Fill, Align = Align.Center, Justify = Justify.Center, Gap = 8 }))
                {
                    ui.Icon(Icons.Terminal, 28f, Color.TextMuted);
                    ui.Text(_entries.Count == 0 ? "No logs recorded yet" : "No matching log entries", new TextOpts { Font = Font.Medium, Size = 15f });
                    ui.Text("Core startup, connection events, and ping diagnostics appear here.", new TextOpts { Size = 12.5f, Color = Color.TextSecondary });
                }

                _lastFilteredCount = 0;
                return;
            }

            var errorTint = ui.TokenColor(Token.Danger).WithAlpha(0.08f);
            var warnTint = ui.TokenColor(Token.Warning).WithAlpha(0.08f);

            using (ui.VirtualList("logs-vl", filtered.Count, rowHeight: 34f, Size.Fill, out var first, out var last))
            {
                for (var i = first; i < last; i++)
                {
                    var entry = filtered[i];
                    var rowBg = entry.Level switch
                    {
                        LogLevel.Error => errorTint,
                        LogLevel.Warn => warnTint,
                        _ => Color.Surface,
                    };

                    var msgColor = entry.Level switch
                    {
                        LogLevel.Error => Color.Danger,
                        LogLevel.Warn => Color.Warning,
                        _ => Color.Foreground,
                    };

                    using (ui.Id(i))
                    using (ui.Row(new Box
                    {
                        Width = Size.Fill,
                        Height = Size.Px(30),
                        PadX = 10,
                        Gap = 8,
                        Align = Align.Center,
                        Bg = rowBg,
                        Border = 1f,
                        BorderColor = Color.FromToken(Token.BorderSubtle),
                        Radius = 6f,
                    }))
                    {
                        ui.Text(entry.TimeText, new TextOpts
                        {
                            Width = Size.Px(58),
                            Size = 11f,
                            Font = Font.Mono,
                            Tabular = true,
                            Color = Color.TextMuted,
                            NoWrap = true,
                        });

                        DrawLevelBadge(ui, entry.Level);

                        ui.Badge(entry.Category, new BadgeOpts { Tone = Tone.Neutral, Size = ControlSize.Sm });

                        using (ui.Box(new Box { Width = Size.Fill, Clip = true }))
                        {
                            EmojiText.Draw(ui, entry.Message, new TextOpts
                            {
                                Size = 12f,
                                Font = Font.Mono,
                                Color = msgColor,
                                NoWrap = true,
                            });
                        }

                        if (ui.IconButton(Icons.Copy, new ButtonOpts { Size = ControlSize.Sm, Variant = ButtonVariant.Ghost, Tooltip = "Copy line" }))
                        {
                            ui.SetClipboard(entry.RawText);
                        }
                    }
                }
            }

            if (_autoScroll && _lastFilteredCount != filtered.Count)
            {
                ui.ScrollTo("logs-vl", 1_000_000f);
            }

            _lastFilteredCount = filtered.Count;
        }
    }

    public static ParsedLogEntry ParseLine(string rawLine, LogLevel hintLevel, double timestamp)
    {
        var text = rawLine.Trim();
        var level = RefineLevel(text, hintLevel);
        var timeText = ExtractTime(text, timestamp, out var remainder);
        var message = StripLevelTag(remainder).Trim();
        if (string.IsNullOrEmpty(message))
        {
            message = text;
        }

        var category = InferCategory(text);
        return new ParsedLogEntry(timeText, level, category, message, rawLine);
    }

    private void AppendParsedLines(string text, LogLevel hintLevel, double timestamp)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var parsed = ParseLine(raw, hintLevel, timestamp);
            _buffer.Append(raw, parsed.Level, timestamp);
            _entries.Add(parsed);
            AdjustCount(parsed.Level, 1);

            if (_entries.Count > MaxEntries)
            {
                var evicted = _entries[0];
                _entries.RemoveAt(0);
                AdjustCount(evicted.Level, -1);
            }
        }
    }

    private void AdjustCount(LogLevel level, int delta)
    {
        switch (level)
        {
            case LogLevel.Error:
                _errorCount = Math.Max(0, _errorCount + delta);
                break;
            case LogLevel.Warn:
                _warnCount = Math.Max(0, _warnCount + delta);
                break;
            default:
                _infoCount = Math.Max(0, _infoCount + delta);
                break;
        }
    }

    private static void DrawLevelBadge(Ui ui, LogLevel level)
    {
        var (label, tone) = level switch
        {
            LogLevel.Error => ("ERR", Tone.Danger),
            LogLevel.Warn => ("WRN", Tone.Warning),
            LogLevel.Debug or LogLevel.Trace => ("DBG", Tone.Neutral),
            _ => ("INF", Tone.Info),
        };

        ui.Badge(label, new BadgeOpts { Tone = tone, Size = ControlSize.Sm });
    }

    private static LogLevel RefineLevel(string text, LogLevel hint)
    {
        if (text.Contains("[Error]", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("ERROR", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("failed to", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("fatal", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("panic", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("rejected", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Error;
        }

        if (text.Contains("[Warning]", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("[Warn]", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("WARN", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("fallback", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Warn;
        }

        if (text.Contains("[Debug]", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Debug;
        }

        return hint;
    }

    private static string ExtractTime(string text, double timestamp, out string remainder)
    {
        remainder = text;
        // Match YYYY/MM/DD HH:MM:SS(.ffffff) or YYYY-MM-DD HH:MM:SS(.ffffff)
        if (text.Length >= 19 &&
            char.IsDigit(text[0]) && char.IsDigit(text[1]) && char.IsDigit(text[2]) && char.IsDigit(text[3]) &&
            (text[4] is '/' or '-') &&
            char.IsDigit(text[5]) && char.IsDigit(text[6]) &&
            (text[7] is '/' or '-') &&
            char.IsDigit(text[8]) && char.IsDigit(text[9]) &&
            text[10] == ' ' &&
            char.IsDigit(text[11]) && char.IsDigit(text[12]) &&
            text[13] == ':' &&
            char.IsDigit(text[14]) && char.IsDigit(text[15]) &&
            text[16] == ':' &&
            char.IsDigit(text[17]) && char.IsDigit(text[18]))
        {
            var time = text.Substring(11, 8);
            var endIdx = 19;
            if (endIdx < text.Length && text[endIdx] == '.')
            {
                endIdx++;
                while (endIdx < text.Length && char.IsDigit(text[endIdx]))
                {
                    endIdx++;
                }
            }

            while (endIdx < text.Length && text[endIdx] == ' ')
            {
                endIdx++;
            }

            remainder = text[endIdx..];
            return time;
        }

        if (timestamp > 0)
        {
            return DateTimeOffset.FromUnixTimeSeconds((long)timestamp).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static string StripLevelTag(string text)
    {
        var span = text.AsSpan().TrimStart();
        foreach (var tag in LevelTags)
        {
            if (span.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
            {
                span = span[tag.Length..].TrimStart();
                break;
            }
        }

        return span.ToString();
    }

    private static string InferCategory(string text)
    {
        if (text.Contains("AutoPing", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("real delay", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("speedtest", StringComparison.OrdinalIgnoreCase))
        {
            return "PING";
        }

        if (text.Contains("accepted", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("socks >>", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(" >> ", StringComparison.Ordinal))
        {
            return "TRAFFIC";
        }

        if (text.Contains("router", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("dns", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("routing", StringComparison.OrdinalIgnoreCase))
        {
            return "ROUTER";
        }

        if (text.Contains("subscription", StringComparison.OrdinalIgnoreCase))
        {
            return "SUB";
        }

        if (text.Contains("Reading config", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Failed to start", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("anti-censorship", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Xray", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("sing-box", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("inbound", StringComparison.OrdinalIgnoreCase))
        {
            return "CORE";
        }

        return "APP";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _buffer.Dispose();
    }
}
