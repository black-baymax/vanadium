using System.Collections.Concurrent;
using CuiSharp;
using ServiceLib.Base;

namespace Vanadium.App.Bootstrap;

public sealed class PendingDialogEntry
{
    public PendingDialogEntry(object viewModel, TaskCompletionSource<bool> tcs)
    {
        ViewModel = viewModel;
        Completion = tcs;
    }

    public object ViewModel { get; }
    public TaskCompletionSource<bool> Completion { get; }
}

/// <summary>
/// Implements ServiceLib's <see cref="IWindowDialog"/> by bridging ViewModels to in-window CUI sheets/dialogs.
/// </summary>
public sealed class CuiWindowDialog : IWindowDialog
{
    private readonly ConcurrentQueue<PendingDialogEntry> _queue = new();
    private readonly Action? _wakeFrame;
    private PendingDialogEntry? _active;
    private Func<Ui, object, bool?>? _customRenderer;

    public CuiWindowDialog(Action? wakeFrame = null)
    {
        _wakeFrame = wakeFrame;
    }

    public void RegisterRenderer(Func<Ui, object, bool?> renderer)
    {
        _customRenderer = renderer;
    }

    public bool HasActiveOrPending => _active is not null || !_queue.IsEmpty;

    public Task<bool> ShowDialogAsync<TViewModel>(TViewModel vm) where TViewModel : class
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(new PendingDialogEntry(vm, tcs));
        _wakeFrame?.Invoke();
        return tcs.Task;
    }

    public void DrawActive(Ui ui)
    {
        if (_active is null && _queue.TryDequeue(out var next))
        {
            _active = next;
        }

        if (_active is null)
        {
            return;
        }

        if (_customRenderer is not null)
        {
            var customResult = _customRenderer(ui, _active.ViewModel);
            if (customResult is { } finished)
            {
                _active.Completion.TrySetResult(finished);
                _active = null;
                return;
            }
        }

        var active = _active;
        var open = true;
        var vmName = active.ViewModel.GetType().Name;
        using (var d = ui.Dialog(vmName, ref open, new DialogOpts { Width = 460 }))
        {
            if (d)
            {
                ui.Text($"Dialog handler for {vmName}.", new TextOpts { Color = Color.TextSecondary });
                using (ui.DialogFooter())
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        active.Completion.TrySetResult(false);
                        _active = null;
                    }

                    if (ui.Button("OK", new ButtonOpts { Variant = ButtonVariant.Primary }))
                    {
                        active.Completion.TrySetResult(true);
                        _active = null;
                    }
                }
            }
        }

        if (!open && _active is not null)
        {
            active.Completion.TrySetResult(false);
            _active = null;
        }
    }
}
