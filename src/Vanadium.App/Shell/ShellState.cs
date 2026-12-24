using System.Collections.Concurrent;
using CuiSharp;
using Vanadium.App.Components;
using Vanadium.App.Theme;

namespace Vanadium.App.Shell;

public sealed record PendingToast(string Title, string? Description, Tone Tone, float Duration = 3.5f);

public sealed record ShellSidebarItem(
    string Id,
    string Label,
    string Icon,
    int? Count = null,
    bool IsActiveDot = false);

public sealed class ActiveToastItem
{
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public Tone Tone { get; init; }
    public int Count { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
}

public sealed class ShellToastQueue
{
    public const int MaxVisibleToasts = 3;
    public const float FooterClearancePx = 56f;
    public const float RightMarginPx = 16f;
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromSeconds(2);

    private readonly ConcurrentQueue<PendingToast> _queue = new();
    private readonly List<ActiveToastItem> _active = [];
    private int _nextId = 1;

    public bool HasActiveToasts => !_queue.IsEmpty || _active.Count > 0;
    public int ActiveCount => _active.Count;
    public IReadOnlyList<ActiveToastItem> ActiveSnapshot => _active.ToArray();

    public void Enqueue(string title, Tone tone = Tone.Info, string? description = null, float duration = 3.5f)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        _queue.Enqueue(new PendingToast(title.Trim(), string.IsNullOrWhiteSpace(description) ? null : description.Trim(), tone, duration));
    }

    public void IngestPending(DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;

        while (_queue.TryDequeue(out var toast))
        {
            var effectiveDuration = toast.Duration > 0f ? toast.Duration : 3.5f;
            var expiresAt = now.AddSeconds(effectiveDuration);

            // Coalesce identical active toasts (or duplicates arriving within CoalesceWindow).
            ActiveToastItem? match = null;
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var candidate = _active[i];
                if (candidate.Tone == toast.Tone &&
                    string.Equals(candidate.Title, toast.Title, StringComparison.OrdinalIgnoreCase))
                {
                    if (candidate.ExpiresAtUtc > now || (now - candidate.CreatedAtUtc) <= CoalesceWindow)
                    {
                        match = candidate;
                        break;
                    }
                }
            }

            if (match is not null)
            {
                match.Count++;
                match.CreatedAtUtc = now;
                match.ExpiresAtUtc = expiresAt;
                continue;
            }

            _active.Add(new ActiveToastItem
            {
                Id = _nextId++,
                Title = toast.Title,
                Description = toast.Description,
                Tone = toast.Tone,
                Count = 1,
                CreatedAtUtc = now,
                ExpiresAtUtc = expiresAt,
            });

            while (_active.Count > MaxVisibleToasts)
            {
                _active.RemoveAt(0);
            }
        }

        _active.RemoveAll(t => now >= t.ExpiresAtUtc);
    }

    public void Dismiss(int id)
    {
        _active.RemoveAll(t => t.Id == id);
    }

    public void Clear()
    {
        while (_queue.TryDequeue(out _))
        {
        }

        _active.Clear();
    }

    public void Drain(Ui ui)
    {
        IngestPending();
        if (_active.Count == 0)
        {
            return;
        }

        var (vpW, vpH) = ui.ViewportSize();
        if (vpW <= 0f || vpH <= 0f)
        {
            var rootRect = ui.RectOf("vanadium-root");
            vpW = rootRect.W;
            vpH = rootRect.H;
        }

        if (vpW <= 0f || vpH <= 0f)
        {
            return;
        }

        var cardW = Math.Clamp(vpW - (RightMarginPx * 2f), 220f, 360f);
        var x = vpW - RightMarginPx - cardW;
        var cursorBottom = vpH - FooterClearancePx;

        var surface = ui.ColorOf(Color.Surface);
        var borderBase = ui.ColorOf(Color.FromToken(Token.BorderStrong));
        var fg = ui.ColorOf(Color.Foreground);
        var muted = ui.ColorOf(Color.TextSecondary);
        var accentBg = ui.ColorOf(Color.SurfaceMuted);

        // Render newest at bottom (just above footer clearance), older stacked upward.
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var toast = _active[i];
            var hasDesc = !string.IsNullOrEmpty(toast.Description);
            var cardH = hasDesc ? 56f : 40f;
            var y = cursorBottom - cardH;
            if (y < 44f)
            {
                break;
            }

            var rect = new RectF(x, y, cardW, cardH);
            var toneColor = ui.ColorOf(toast.Tone switch
            {
                Tone.Success => Color.Success,
                Tone.Warning => Color.Warning,
                Tone.Danger => Color.Danger,
                _ => Color.Accent,
            });
            var icon = toast.Tone switch
            {
                Tone.Success => Icons.CircleCheck,
                Tone.Warning => Icons.TriangleAlert,
                Tone.Danger => Icons.CircleX,
                _ => Icons.Info,
            };

            ui.DrawShadow(rect, new Color(0, 0, 0, 44), blur: 16f, spread: 0f, dx: 0f, dy: 4f, radius: 10f);
            ui.DrawRect(rect, surface, borderBase, 1f, 10f);

            // Subtle left tone indicator bar
            ui.DrawRect(new RectF(x + 1f, y + 8f, 3f, cardH - 16f), toneColor, 1.5f);

            var iconRect = new RectF(x + 12f, y + (hasDesc ? 12f : 11f), 18f, 18f);
            ui.DrawIcon(icon, iconRect, toneColor, 16f);

            var dismissSize = 22f;
            var dismissRect = new RectF(x + cardW - dismissSize - 8f, y + ((cardH - dismissSize) * 0.5f), dismissSize, dismissSize);
            ui.DrawIcon(Icons.X, new RectF(dismissRect.X + 4f, dismissRect.Y + 4f, 14f, 14f), muted, 13f);

            var countBadgeW = 0f;
            if (toast.Count > 1)
            {
                var badgeText = $"×{toast.Count}";
                var measured = ui.MeasureText(badgeText, 10.5f, Font.Mono).Width;
                countBadgeW = MathF.Max(22f, measured + 10f);
                var badgeRect = new RectF(dismissRect.X - countBadgeW - 6f, y + (hasDesc ? 11f : 11f), countBadgeW, 18f);
                ui.DrawRect(badgeRect, accentBg, borderBase, 1f, 9f);
                ui.DrawText(badgeText, badgeRect.X + 5f, badgeRect.Y + 2.5f, muted, 10.5f, Font.Mono);
                countBadgeW += 10f;
            }

            var textX = x + 36f;
            var textMaxW = Math.Max(40f, dismissRect.X - textX - 6f - countBadgeW);
            var titleY = hasDesc ? y + 10f : y + 12f;
            EmojiText.DrawAt(ui, toast.Title, textX, titleY, textMaxW, fg, 12.5f, Font.Medium);

            if (hasDesc)
            {
                EmojiText.DrawAt(ui, toast.Description, textX, y + 30f, textMaxW + countBadgeW, muted, 11f, Font.Body);
            }

            var hit = ui.HitRegion($"toast-dismiss-{toast.Id}", dismissRect, new HitRegionOpts { Label = "Dismiss notification" });
            if (hit.Clicked)
            {
                Dismiss(toast.Id);
            }

            cursorBottom = y - 8f;
        }
    }
}
