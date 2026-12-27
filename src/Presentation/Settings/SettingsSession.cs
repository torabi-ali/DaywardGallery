using System.Runtime.InteropServices;

namespace DaywardGallery.Presentation.Settings;

/// <summary>
/// Keeps a restart pending while the user edits Settings or chooses a folder.
/// </summary>
internal sealed class SettingsSession(WallpaperSetupViewModel draft)
{
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _picking;

    internal bool NeedsAttention => draft.HasChanges || _picking || draft.IsCheckingFolder;

    internal void Close()
    {
        draft.Close();
        _closed.TrySetResult();
    }

    internal Task WaitForCloseAsync(CancellationToken token) => _closed.Task.WaitAsync(token);

    internal async Task BrowseAsync(Func<string, bool> exists, Func<string?, string?> pick)
    {
        if (_picking || draft.IsCheckingFolder || _closed.Task.IsCompleted)
        {
            return;
        }

        _picking = true;
        try
        {
            var folder = draft.FolderSetting;
            var path = Environment.ExpandEnvironmentVariables(folder);
            var available = await Task.Run(() => exists(path));
            if (_closed.Task.IsCompleted || draft.IsCheckingFolder || folder != draft.FolderSetting)
            {
                return;
            }
            var selected = pick(available ? Path.GetFullPath(path) : null);
            if (selected is not null && !_closed.Task.IsCompleted && folder == draft.FolderSetting)
            {
                draft.SelectBrowsedFolder(selected);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            draft.ReportFolderPickerFailure(ex);
        }
        finally
        {
            _picking = false;
        }
    }
}
