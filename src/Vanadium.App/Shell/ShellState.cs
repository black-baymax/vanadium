using System.Collections.Concurrent;
using CuiSharp;
using Vanadium.App.Theme;

namespace Vanadium.App.Shell;

public sealed record PendingToast(string Title, string? Description, Tone Tone, float Duration = 3.5f);

public sealed record ShellSidebarItem(
    string Id,
    string Label,
    string Icon,
    int? Count = null,
    bool IsActiveDot = false);

public sealed class ShellToastQueue
{
    private readonly ConcurrentQueue<PendingToast> _queue = new();

    public void Enqueue(string title, Tone tone = Tone.Info, string? description = null, float duration = 3.5f)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        _queue.Enqueue(new PendingToast(title, description, tone, duration));
    }

    public void Drain(Ui ui)
    {
        while (_queue.TryDequeue(out var toast))
        {
            ui.Toast(toast.Title, new ToastOpts
            {
                Description = toast.Description,
                Tone = toast.Tone,
                Duration = toast.Duration,
            });
        }
    }
}
