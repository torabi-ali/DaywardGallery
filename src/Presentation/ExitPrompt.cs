using Forms = System.Windows.Forms;

namespace DaywardGallery.Presentation;

internal sealed class ExitPrompt
{
    // The modal dialog can dispatch update continuations before the user answers.
    private TaskCompletionSource? _closed;

    public bool IsOpen => _closed is not null;
    public string? Status { get; private set; }
    public Task Closed => _closed?.Task ?? Task.CompletedTask;

    internal bool ShowTrayExit(bool hasChanges, IntPtr owner, Action returnToSettings,
        Func<IntPtr, Forms.TaskDialogPage, Forms.TaskDialogButton> show, Action cancelUpdate) =>
        Show("Confirm exit", () => !hasChanges || ConfirmDiscard(owner, returnToSettings, show), cancelUpdate);

    /// <summary>
    /// Checks whether unsaved settings may be discarded before exit.
    /// </summary>
    private static bool ConfirmDiscard(IntPtr owner, Action returnToSettings,
        Func<IntPtr, Forms.TaskDialogPage, Forms.TaskDialogButton> show)
    {
        var edit = new Forms.TaskDialogButton("&Return to Settings");
        var discard = new Forms.TaskDialogButton("&Discard and exit");
        var page = new Forms.TaskDialogPage
        {
            Caption = WindowsInstallation.ProductName,
            Heading = "Discard unsaved changes and exit?",
            Text = "Return to Settings to review or save your changes.",
            AllowCancel = true,
            DefaultButton = edit
        };
        page.Buttons.Add(edit);
        page.Buttons.Add(discard);
        if (show(owner, page) == discard)
        {
            return true;
        }

        returnToSettings();
        return false;
    }

    /// <summary>
    /// Keeps restart waiting until the prompt closes and cancels the update only on confirmation.
    /// </summary>
    public bool Show(string status, Func<bool> confirm, Action cancelUpdate)
    {
        if (IsOpen)
        {
            return false;
        }

        Status = status;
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
            Status = null;
        }
    }
}
