namespace DaywardGallery.Presentation;

internal sealed class UninstallPrompt
{
    // The modal dialog can dispatch update continuations before the user answers.
    private TaskCompletionSource? _closed;

    public bool IsOpen => _closed is not null;
    public Task Closed => _closed?.Task ?? Task.CompletedTask;

    public bool Show(Func<bool> confirm, Action cancelUpdate)
    {
        if (IsOpen)
        {
            return false;
        }

        _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (!confirm())
            {
                return false;
            }

            cancelUpdate();
            return true;
        }
        finally
        {
            _closed.SetResult();
            _closed = null;
        }
    }
}
