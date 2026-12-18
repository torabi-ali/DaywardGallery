using System.Windows.Interop;
using DaywardGallery.Presentation.Settings;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Presentation;

internal sealed class ExitPrompt
{
    // The modal dialog can dispatch update continuations before the user answers.
    private TaskCompletionSource? _closed;

    public bool IsOpen => _closed is not null;
    public string? Status { get; private set; }
    public Task Closed => _closed?.Task ?? Task.CompletedTask;

    /// <summary>
    /// Coordinates tray exit confirmation with any pending update.
    /// </summary>
    public bool ShowTrayExit(WallpaperSetupWindow? setup, Action<Window> showWindow,
        Func<IntPtr, Forms.TaskDialogPage, Forms.TaskDialogButton> show, Action cancelUpdate) =>
        Show("Confirm exit", () => ConfirmTrayExit(setup, showWindow, show), cancelUpdate);

    /// <summary>
    /// Checks whether unsaved settings may be discarded before exit.
    /// </summary>
    private static bool ConfirmTrayExit(WallpaperSetupWindow? setup, Action<Window> showWindow,
        Func<IntPtr, Forms.TaskDialogPage, Forms.TaskDialogButton> show)
    {
        if (setup?.ViewModel.HasChanges != true)
        {
            return true;
        }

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
        if (show(new WindowInteropHelper(setup).Handle, page) == discard)
        {
            return true;
        }

        showWindow(setup);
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
