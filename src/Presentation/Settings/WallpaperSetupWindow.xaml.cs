using System.Runtime.InteropServices;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DaywardGallery.Presentation.Settings;

public partial class WallpaperSetupWindow : Window
{
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isPickingFolder;

    public WallpaperSetupViewModel ViewModel { get; }
    internal bool NeedsAttention => ViewModel.HasChanges || _isPickingFolder;

    internal Task WaitForCloseAsync(CancellationToken cancellationToken) => _closed.Task.WaitAsync(cancellationToken);

    public WallpaperSetupWindow(WallpaperSetupViewModel viewModel)
        : this(viewModel, WindowsInstallation.IsInstalled)
    {
    }

    internal WallpaperSetupWindow(WallpaperSetupViewModel viewModel, bool isInstalled)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += Close;
        Closed += (_, _) => _closed.TrySetResult();
        Title = $"{WindowsInstallation.DisplayName} settings";
        if (!isInstalled)
        {
            StartAtSignIn.IsEnabled = AutoUpdate.IsEnabled = false;
            UpdateHelp.Text = "Only the installed app can start at sign-in and check for updates.";
        }
    }

    internal void FocusFolder()
    {
        FolderPath.Focus();
        FolderPath.SelectAll();
    }

    internal Func<string, bool> FolderExists { get; set; } = Directory.Exists;

    private async void BrowseFolder(object sender, RoutedEventArgs e) => await BrowseFolderAsync();

    internal async Task BrowseFolderAsync()
    {
        if (_isPickingFolder)
        {
            return;
        }

        try
        {
            _isPickingFolder = true;
            var folder = ViewModel.FolderSetting;
            var currentPath = Environment.ExpandEnvironmentVariables(folder);
            var exists = await Task.Run(() => FolderExists(currentPath));
            if (_closed.Task.IsCompleted || folder != ViewModel.FolderSetting)
            {
                return;
            }

            var picker = new OpenFolderDialog { Title = "Choose a wallpaper folder" };
            if (exists)
            {
                picker.InitialDirectory = Path.GetFullPath(currentPath);
            }
            if (picker.ShowDialog(this) == true)
            {
                ViewModel.SelectBrowsedFolder(picker.FolderName);
                FocusFolder();
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            ViewModel.ReportFolderPickerFailure(ex);
        }
        finally
        {
            _isPickingFolder = false;
        }
    }

    private void FolderFeedbackUpdated(object sender, DataTransferEventArgs e)
    {
        if (!string.IsNullOrEmpty(FolderFeedback.Text))
        {
            if (!FolderPath.IsKeyboardFocused)
            {
                FocusFolder();
            }
            Announce(FolderFeedback);
        }
    }

    private void StatusUpdated(object sender, DataTransferEventArgs e)
    {
        StatusScroll.ScrollToTop();
        Announce((TextBlock)sender);
    }

    internal bool IsUpdateButtonInView
    {
        get
        {
            var top = UpdateButton.TranslatePoint(default, Sections).Y;
            return UpdateButton.ActualHeight > 0 && top >= 0
                && top + UpdateButton.ActualHeight <= Sections.ViewportHeight;
        }
    }

    private void UpdateFeedbackChanged(object sender, DataTransferEventArgs e)
    {
        var status = (TextBlock)sender;
        if ((UpdateControls.IsKeyboardFocusWithin || IsActive && IsUpdateButtonInView)
            && !string.IsNullOrEmpty(status.Text))
        {
            status.BringIntoView();
        }
        Announce(status);
    }

    private void Announce(TextBlock feedback)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (feedback.IsVisible && !string.IsNullOrEmpty(feedback.Text))
            {
                UIElementAutomationPeer.CreatePeerForElement(feedback)
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }, DispatcherPriority.Loaded);
    }
}
