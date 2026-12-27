using System.Runtime.InteropServices;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class WallpaperSetupViewModelTests
{
    private int _closeRequests;

    [TestMethod]
    public async Task ClosingDuringFolderCheckPreventsDuplicateActionsAndLateSave()
    {
        using var workspace = new TestWorkspace();
        var saved = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var draft = CreateSetup(new StubSettingService(), saved);
        var session = new SettingsSession(draft);
        draft.WallpaperFolder = workspace.GetPath("Photos");
        var checking = false;
        draft.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(draft.IsCheckingFolder) && draft.IsCheckingFolder)
            {
                checking = true;
                Assert.IsFalse(draft.SaveCommand.CanExecute(null));
                Assert.IsFalse(draft.OpenFolderCommand.CanExecute(null));
                Assert.IsFalse(draft.CopyPathCommand.CanExecute(null));
                draft.CopyPathCommand.Execute(null);
                session.Close();
            }
        };

        draft.SaveCommand.Execute(null);
        await draft.FolderAction;
        Assert.IsTrue(checking);
        Assert.IsFalse(draft.IsCheckingFolder);
        Assert.AreEqual(workspace.DirectoryPath, saved.BasePath);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void EditingSettingsNotifiesBoundCommandsWithoutKeyboardOrMouseInput()
    {
        using var workspace = new TestWorkspace();
        var saved = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var draft = CreateSetup(new SettingService(workspace.GetPath("appsettings.json"), saved), saved);
        var saveEnabled = false;
        var copyEnabled = true;
        draft.SaveCommand.CanExecuteChanged += (_, _) => saveEnabled = draft.SaveCommand.CanExecute(null);
        draft.CopyPathCommand.CanExecuteChanged += (_, _) => copyEnabled = draft.CopyPathCommand.CanExecute(null);

        draft.AutomaticUpdates = !saved.AutomaticUpdates;
        Assert.IsTrue(saveEnabled);
        draft.WallpaperFolder = " ";
        Assert.IsFalse(saveEnabled);
        Assert.IsFalse(copyEnabled);
        draft.WallpaperFolder = saved.BasePath;
        Assert.IsTrue(copyEnabled);
        Assert.IsTrue(saveEnabled);
    }

    /// <summary>
    /// Creates a settings store with production defaults in the test directory.
    /// </summary>
    private static SettingService CreateService(TestWorkspace workspace) =>
        new(workspace.GetPath("appsettings.json"),
            StartupExtensions.CreateConfiguration(isDevelopment: false).GetApplicationDefaults());

    /// <summary>
    /// Reloads the persisted preferences from the test directory.
    /// </summary>
    private static ApplicationSettings LoadSettings(TestWorkspace workspace) => CreateService(workspace).Load();

    /// <summary>
    /// Checks Save and Reset availability as users edit and revert default preferences.
    /// </summary>
    [TestMethod]
    public void SaveAndResetTrackEachEditAndReversalAtDefaults()
    {
        using var workspace = new TestWorkspace();
        var saved = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var draft = CreateSetup(new SettingService(workspace.GetPath("appsettings.json"), saved), saved);
        Assert.IsFalse(draft.ResetCommand.CanExecute(null));
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));

        draft.WallpaperFolder = workspace.GetPath("New");
        Assert.IsTrue(draft.SaveCommand.CanExecute(null));
        Assert.IsTrue(draft.ResetCommand.CanExecute(null));
        draft.WallpaperFolder = $"\"{saved.BasePath}\"";
        Assert.IsFalse(draft.ResetCommand.CanExecute(null));
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));
        draft.AutomaticBingDownloads = !saved.AutomaticBingDownloads;
        Assert.IsTrue(draft.ResetCommand.CanExecute(null));
        Assert.IsTrue(draft.SaveCommand.CanExecute(null));
        draft.AutomaticBingDownloads = saved.AutomaticBingDownloads;
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));
        draft.RunOnStartup = !saved.RunOnStartup;
        Assert.IsTrue(draft.ResetCommand.CanExecute(null));
        Assert.IsTrue(draft.SaveCommand.CanExecute(null));
        draft.RunOnStartup = saved.RunOnStartup;
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));
        draft.AutomaticUpdates = !saved.AutomaticUpdates;
        Assert.IsTrue(draft.ResetCommand.CanExecute(null));
        Assert.IsTrue(draft.SaveCommand.CanExecute(null));
        draft.AutomaticUpdates = saved.AutomaticUpdates;
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));

        draft.AutomaticBingDownloads = false;
        draft.ResetCommand.Execute(null);
        Assert.IsFalse(draft.SaveCommand.CanExecute(null));
        Assert.IsFalse(draft.ResetCommand.CanExecute(null));
        Assert.IsFalse(draft.HasChanges);
    }

    /// <summary>
    /// Verifies that saving reaches disk before settings take effect and the window closes.
    /// </summary>
    [TestMethod]
    public async Task SavePersistsEditsBeforeApplyingAndClosing()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings
        {
            BasePath = workspace.DirectoryPath,
            RunOnStartup = true,
            InitialLoadingImageCount = 12
        };
        service.SaveData(savedSettings);
        ApplicationSettings? applied = null;
        var viewModel = CreateSetup(service, savedSettings, applyStartup: settings =>
        {
            Assert.AreEqual(settings, LoadSettings(workspace));
            applied = settings;
        });
        var folder = workspace.GetPath("Wallpapers");
        viewModel.WallpaperFolder = folder;
        viewModel.RunOnStartup = false;

        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        Assert.AreSame(savedSettings, applied);
        Assert.AreEqual(folder, savedSettings.BasePath);
        Assert.IsFalse(savedSettings.RunOnStartup);
        Assert.AreEqual(12, savedSettings.InitialLoadingImageCount);
        Assert.IsTrue(Directory.Exists(folder));
        Assert.AreEqual(1, _closeRequests);
    }

    /// <summary>
    /// Checks that changing Bing downloads alone preserves the application update preference.
    /// </summary>
    [TestMethod]
    public async Task SavingOnlyTheBingChoicePreservesAppUpdates()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var settings = LoadSettings(workspace) with { BasePath = workspace.DirectoryPath };
        var draft = CreateSetup(service, settings, applyStartup: _ => { },
            updatesChanged: _ => Assert.Fail("App updates changed."));
        draft.AutomaticBingDownloads = false;
        Assert.IsTrue(draft.HasChanges);
        draft.SaveCommand.Execute(null);
        await draft.FolderAction;

        Assert.IsFalse(settings.AutomaticBingDownloads);
        Assert.AreEqual(settings, LoadSettings(workspace));
        Assert.IsTrue(settings.AutomaticUpdates);
        Assert.IsFalse(draft.HasChanges);
    }

    /// <summary>
    /// Verifies that update scheduling changes only after the new preference is saved.
    /// </summary>
    [TestMethod]
    public async Task SavingOnlyTheUpdateChoiceAppliesItAfterPersistence()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var settings = LoadSettings(workspace) with { BasePath = workspace.DirectoryPath };
        var applied = new List<bool>();
        var viewModel = CreateSetup(service, settings, applyStartup: _ => { }, updatesChanged: enabled =>
        {
            Assert.AreEqual(enabled, LoadSettings(workspace).AutomaticUpdates);
            Assert.AreEqual(enabled, settings.AutomaticUpdates);
            applied.Add(enabled);
        });
        Assert.IsTrue(viewModel.AutomaticUpdates);
        viewModel.AutomaticUpdates = false;
        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        var reopened = CreateSetup(service, LoadSettings(workspace), applyStartup: _ => { }, updatesChanged: applied.Add);
        Assert.IsFalse(reopened.AutomaticUpdates);
        reopened.AutomaticUpdates = true;
        reopened.SaveCommand.Execute(null);
        await reopened.FolderAction;
        Assert.IsTrue(LoadSettings(workspace).AutomaticUpdates);
        CollectionAssert.AreEqual(new[] { false, true }, applied);
    }

    /// <summary>
    /// Checks that a persistence error keeps unsaved edits available.
    /// </summary>
    [TestMethod]
    [DataRow("{ \"ApplicationSettings\": ", false, DisplayName = "Malformed JSON")]
    [DataRow("{}", true, DisplayName = "Locked settings file")]
    public async Task SaveFailureLeavesTheDraftOpen(string originalContents, bool lockFile)
    {
        using var workspace = new TestWorkspace();
        var settingsPath = workspace.GetPath("appsettings.json");
        File.WriteAllText(settingsPath, originalContents);
        using var locked = lockFile ? File.OpenRead(settingsPath) : null;
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath, RunOnStartup = true };
        var originalSettings = savedSettings with { };
        var viewModel = CreateSetup(service, savedSettings, updatesChanged: _ => Assert.Fail("Unexpected change."));
        viewModel.AutomaticUpdates = false;
        var folder = workspace.GetPath("Wallpapers");
        viewModel.WallpaperFolder = folder;
        viewModel.RunOnStartup = false;

        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        StringAssert.Contains(viewModel.Status, "Could not save settings");
        Assert.IsTrue(viewModel.SaveCommand.CanExecute(null));
        Assert.AreEqual(originalContents, File.ReadAllText(settingsPath));
        Assert.AreEqual(originalSettings, savedSettings);
        Assert.AreEqual(folder, viewModel.WallpaperFolder);
        Assert.IsFalse(viewModel.RunOnStartup);
        Assert.AreEqual(0, _closeRequests);
    }

    /// <summary>
    /// Verifies that an offline photo folder does not block disabling updates.
    /// </summary>
    [TestMethod]
    public async Task CanDisableUpdatesWhenTheExistingPhotoFolderIsUnavailable()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var settings = LoadSettings(workspace) with { BasePath = workspace.GetPath("Offline") };
        File.WriteAllText(settings.BasePath, "Unavailable photo folder");
        var viewModel = CreateSetup(service, settings, applyStartup: _ => { });

        Assert.IsFalse(viewModel.HasChanges);
        viewModel.AutomaticUpdates = false;
        Assert.IsTrue(viewModel.HasChanges);
        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        Assert.AreEqual(1, _closeRequests);
        Assert.IsFalse(viewModel.HasChanges);
        Assert.IsFalse(LoadSettings(workspace).AutomaticUpdates);
        Assert.AreEqual("Unavailable photo folder", File.ReadAllText(settings.BasePath));
    }

    /// <summary>
    /// Checks that a failed browse preserves edits and a later selection clears the error.
    /// </summary>
    [TestMethod]
    public void FolderPickerFailureKeepsTheDraftAndBrowsingAgainClearsTheError()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        var draft = workspace.GetPath("NewWallpapers");
        viewModel.WallpaperFolder = draft;

        viewModel.ReportFolderPickerFailure(new COMException("Picker unavailable."));

        StringAssert.Contains(viewModel.FolderError, "Enter the folder path directly.");
        Assert.AreEqual(draft, viewModel.WallpaperFolder);
        Assert.AreEqual(0, _closeRequests);

        viewModel.SelectBrowsedFolder(draft);

        Assert.IsNull(viewModel.FolderError);
        Assert.AreEqual(draft, viewModel.WallpaperFolder);
    }

    /// <summary>
    /// Verifies that saving an inaccessible new folder leaves prior settings intact.
    /// </summary>
    [TestMethod]
    public async Task SaveWithAnUnavailableWallpaperFolderKeepsExistingSettings()
    {
        using var workspace = new TestWorkspace();
        var wallpaperPath = workspace.GetPath("Wallpapers");
        File.WriteAllText(wallpaperPath, "Existing file");
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        viewModel.WallpaperFolder = wallpaperPath;

        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;
        StringAssert.Contains(viewModel.FolderError, "A file already uses this path.");

        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        StringAssert.Contains(viewModel.FolderError, "A file already uses this path.");
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
        Assert.AreEqual(wallpaperPath, viewModel.WallpaperFolder);
        Assert.AreEqual(0, _closeRequests);
    }

    /// <summary>
    /// Checks that reopening Settings keeps edits pending until the user saves or cancels.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task HandoffKeepsEditsPendingUntilSaveOrCancel(bool launchFails, bool save)
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        service.SaveData(savedSettings);
        var original = savedSettings with { };
        var settingsPath = workspace.GetPath("appsettings.json");
        var contents = File.ReadAllText(settingsPath);
        var folder = workspace.GetPath("NewWallpapers");
        var startupCalls = 0;
        var refreshes = 0;
        var updates = new List<bool>();
        string? opened = null;
        var viewModel = CreateSetup(service, savedSettings, applyStartup: _ => startupCalls++,
            updatesChanged: updates.Add, gallerySettingsChanged: () => refreshes++, openSettings: uri =>
            {
                opened = uri;
                if (launchFails)
                {
                    throw new Win32Exception("Settings is unavailable.");
                }
            });
        viewModel.WallpaperFolder = folder;
        viewModel.RunOnStartup = false;
        viewModel.AutomaticUpdates = false;
        viewModel.AutomaticBingDownloads = false;

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.AreEqual("ms-settings:personalization-background", opened);
        if (launchFails)
        {
            StringAssert.Contains(viewModel.Status, "Personalization > Background");
        }
        Assert.AreEqual(0, _closeRequests);
        Assert.IsTrue(viewModel.HasChanges);
        Assert.AreEqual(folder, viewModel.WallpaperFolder);
        Assert.IsFalse(viewModel.RunOnStartup);
        Assert.IsFalse(viewModel.AutomaticUpdates);
        Assert.IsFalse(viewModel.AutomaticBingDownloads);

        // Verifies that pending edits have not changed the saved preferences.
        void AssertUnchanged()
        {
            Assert.IsFalse(Directory.Exists(folder));
            Assert.AreEqual(contents, File.ReadAllText(settingsPath));
            Assert.AreEqual(original, savedSettings);
            Assert.AreEqual(0, startupCalls);
            Assert.AreEqual(0, refreshes);
            Assert.AreEqual(0, updates.Count);
        }

        AssertUnchanged();
        if (save)
        {
            viewModel.SaveCommand.Execute(null);
            await viewModel.FolderAction;

            Assert.IsTrue(Directory.Exists(folder));
            Assert.AreEqual(original with
            {
                BasePath = folder,
                RunOnStartup = false,
                AutomaticUpdates = false,
                AutomaticBingDownloads = false
            }, savedSettings);
            Assert.AreEqual(savedSettings, LoadSettings(workspace));
            Assert.AreEqual(1, startupCalls);
            Assert.AreEqual(1, refreshes);
            CollectionAssert.AreEqual(new[] { false }, updates);
        }
        else
        {
            viewModel.CancelCommand.Execute(null);
            AssertUnchanged();
        }
        Assert.AreEqual(1, _closeRequests);
    }

    /// <summary>
    /// Checks that a failed sign-in change can be retried after preferences are saved.
    /// </summary>
    [TestMethod]
    public async Task SaveReportsPartialStartupFailureAndAllowsRetry()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath, RunOnStartup = false };
        var attempts = 0;
        var viewModel = CreateSetup(service, savedSettings, openSettings: _ => { }, applyStartup: _ =>
        {
            if (++attempts == 1)
            {
                throw new UnauthorizedAccessException("The startup key is unavailable.");
            }
        });
        viewModel.RunOnStartup = true;

        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        Assert.AreEqual("Settings saved. Windows could not change the sign-in setting. Select Save to try again.",
            viewModel.Status);
        Assert.AreEqual(savedSettings, LoadSettings(workspace));
        Assert.IsTrue(savedSettings.RunOnStartup);
        Assert.AreEqual(0, _closeRequests);

        viewModel.OpenBackgroundSettingsCommand.Execute(null);
        Assert.AreEqual(1, attempts);
        Assert.IsTrue(viewModel.SaveCommand.CanExecute(null));
        StringAssert.Contains(viewModel.Status, "Select Save to try again.");

        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        Assert.AreEqual(2, attempts);
        Assert.IsFalse(viewModel.SaveCommand.CanExecute(null));
        Assert.AreEqual(1, _closeRequests);
    }

    /// <summary>
    /// Verifies that Open Folder uses an existing draft path without saving changes.
    /// </summary>
    [TestMethod]
    public async Task OpenFolderUsesOnlyAnExistingDraftDirectoryWithoutSaving()
    {
        using var workspace = new TestWorkspace();
        var saved = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var opened = new List<string>();
        var draft = CreateSetup(CreateService(workspace), saved, openSettings: opened.Add);
        var path = workspace.GetPath("New folder");
        draft.WallpaperFolder = $"\"{path}\"";
        draft.OpenFolderCommand.Execute(null);
        await draft.FolderAction;
        Assert.IsNotNull(draft.FolderError);
        Assert.IsFalse(Directory.Exists(path));
        Directory.CreateDirectory(path);
        draft.OpenFolderCommand.Execute(null);
        await draft.FolderAction;
        Assert.IsNull(draft.FolderError);
        CollectionAssert.AreEqual(new[] { path }, opened);
        Assert.AreEqual(workspace.DirectoryPath, saved.BasePath);
        Assert.IsFalse(File.Exists(workspace.GetPath("appsettings.json")));
    }

    /// <summary>
    /// Checks that copying expands the draft path without committing the edit.
    /// </summary>
    [TestMethod]
    public async Task CopyExpandsTheDraftPathAndKeepsItUnsaved()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        string? copiedPath = null;
        var viewModel = CreateSetup(new StubSettingService(), savedSettings, copyPath: path => copiedPath = path);
        Assert.AreEqual(workspace.DirectoryPath, viewModel.FullFolderPath);
        viewModel.WallpaperFolder = @"%SystemRoot%\Wallpapers";

        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;

        var expectedPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Wallpapers");
        Assert.AreEqual(expectedPath, copiedPath);
        Assert.AreEqual(copiedPath, viewModel.FullFolderPath);
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
        StringAssert.Contains(viewModel.Status, "path copied");
    }

    /// <summary>
    /// Verifies clipboard retry and cancellation without creating the proposed folder.
    /// </summary>
    [TestMethod]
    public async Task CopyCanRetryAfterClipboardFailureAndCancelWithoutCreatingTheFolder()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var attempts = 0;
        string? copied = null;
        var viewModel = CreateSetup(new StubSettingService(), savedSettings, copyPath: path =>
        {
            if (++attempts == 1)
            {
                throw new ExternalException("Clipboard is busy.");
            }
            copied = path;
        });
        var folder = workspace.GetPath("New folder");
        viewModel.WallpaperFolder = $"\"{folder}\"";

        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;

        StringAssert.Contains(viewModel.Status, "Could not copy the path");
        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;
        Assert.AreEqual(folder, copied);
        Assert.AreEqual(copied, viewModel.FullFolderPath);
        viewModel.CancelCommand.Execute(null);
        Assert.AreEqual(1, _closeRequests);
        Assert.IsFalse(Directory.Exists(folder));
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
    }

    /// <summary>
    /// Checks that copied Explorer quotes are stripped before copying or saving a path.
    /// </summary>
    [TestMethod]
    public async Task ExplorerQuotesAreRemovedBeforeCopyingAndSavingTheFolder()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        string? copied = null;
        var setup = CreateSetup(service, settings, applyStartup: _ => { }, copyPath: path => copied = path);
        var folder = workspace.GetPath("My photos");
        setup.WallpaperFolder = $"  \"{folder}\"  ";

        setup.CopyPathCommand.Execute(null);
        await setup.FolderAction;

        Assert.AreEqual(folder, copied);
        Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
        setup.SaveCommand.Execute(null);
        await setup.FolderAction;
        Assert.AreEqual(folder, LoadSettings(workspace).BasePath);
        Assert.IsTrue(Directory.Exists(folder));
    }

    /// <summary>
    /// Verifies that empty and relative paths cannot replace the saved folder.
    /// </summary>
    [TestMethod]
    public async Task BlankAndRelativeFolderDraftsCannotBeSaved()
    {
        var savedSettings = new ApplicationSettings { BasePath = "legacy-relative-path" };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        viewModel.WallpaperFolder = " ";

        StringAssert.Contains(viewModel.FolderError, "Browse");
        Assert.IsFalse(viewModel.SaveCommand.CanExecute(null));
        Assert.IsFalse(viewModel.CopyPathCommand.CanExecute(null));
        Assert.IsFalse(viewModel.OpenFolderCommand.CanExecute(null));
        Assert.IsFalse(viewModel.OpenBackgroundSettingsCommand.CanExecute(null));

        viewModel.WallpaperFolder = "\"\"";
        Assert.IsFalse(viewModel.SaveCommand.CanExecute(null));
        viewModel.WallpaperFolder = "C:\\bad\0path";
        Assert.IsNull(viewModel.FullFolderPath);
        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;
        Assert.IsNotNull(viewModel.FolderError);
        viewModel.WallpaperFolder = "new-relative-path";
        Assert.IsNull(viewModel.FolderError);
        Assert.IsNull(viewModel.FullFolderPath);
        viewModel.CopyPathCommand.Execute(null);
        await viewModel.FolderAction;
        StringAssert.Contains(viewModel.FolderError, "Enter a full folder path");
        viewModel.SaveCommand.Execute(null);
        await viewModel.FolderAction;

        StringAssert.Contains(viewModel.FolderError, "Enter a full folder path");
        Assert.AreEqual("legacy-relative-path", savedSettings.BasePath);
        Assert.AreEqual(0, _closeRequests);
    }

    /// <summary>
    /// Checks that reset restores editable defaults and preserves other values across reload.
    /// </summary>
    [TestMethod]
    public async Task ResetOnlyChangesVisiblePreferencesAndPreservesCustomSettingsOnReload()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("appsettings.json");
        var defaults = new ApplicationSettings
        {
            BasePath = workspace.GetPath("Default"),
            InitialLoadingImageCount = 10,
            RunOnStartup = true
        };
        var original = new ApplicationSettings
        {
            BasePath = workspace.DirectoryPath,
            InitialLoadingImageCount = 25,
            RunOnStartup = false,
            AutomaticUpdates = false,
            AutomaticBingDownloads = false
        };
        var saved = original with { };
        var service = new SettingService(path, defaults);
        File.WriteAllText(path, """{"ApplicationSettings":{"FutureOption":true},"Other":42}""");
        service.SaveData(saved);
        var before = File.ReadAllText(path);
        var draft = CreateSetup(service, saved);

        draft.ResetCommand.Execute(null);

        Assert.IsTrue(draft.HasChanges);
        Assert.AreEqual(defaults.BasePath, draft.WallpaperFolder);
        StringAssert.Contains(draft.Status, "automatic Bing downloads");
        Assert.IsTrue(draft.SaveCommand.CanExecute(null));
        Assert.IsFalse(draft.ResetCommand.CanExecute(null));
        Assert.IsTrue(draft.RunOnStartup);
        Assert.IsTrue(draft.AutomaticUpdates);
        Assert.IsTrue(draft.AutomaticBingDownloads);
        draft.CancelCommand.Execute(null);
        Assert.AreEqual(original, saved);
        Assert.AreEqual(before, File.ReadAllText(path));
        Assert.IsFalse(Directory.Exists(defaults.BasePath));

        var retry = CreateSetup(service, saved, applyStartup: _ => { });
        retry.ResetCommand.Execute(null);
        retry.SaveCommand.Execute(null);
        await retry.FolderAction;

        var expected = defaults with { InitialLoadingImageCount = 25 };
        Assert.AreEqual(expected, saved);
        Assert.AreEqual(expected, new SettingService(path, defaults).Load());
        Assert.IsFalse(retry.HasChanges);
        Assert.IsFalse(retry.ResetCommand.CanExecute(null));
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var section = file.RootElement.GetProperty(nameof(ApplicationSettings));
        Assert.IsFalse(section.TryGetProperty(nameof(ApplicationSettings.BasePath), out _));
        Assert.IsTrue(section.GetProperty("FutureOption").GetBoolean());
        Assert.AreEqual(42, file.RootElement.GetProperty("Other").GetInt32());
    }

    /// <summary>
    /// Verifies that canceling leaves the saved preferences unchanged.
    /// </summary>
    [TestMethod]
    public void CancelDiscardsEdits()
    {
        var savedSettings = new ApplicationSettings { BasePath = "original", RunOnStartup = false };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        viewModel.WallpaperFolder = "edited";
        viewModel.RunOnStartup = true;
        viewModel.AutomaticUpdates = false;

        viewModel.CancelCommand.Execute(null);

        Assert.AreEqual("original", savedSettings.BasePath);
        Assert.IsTrue(savedSettings.AutomaticUpdates);
        Assert.IsFalse(savedSettings.RunOnStartup);
        Assert.AreEqual(1, _closeRequests);
    }

    /// <summary>
    /// Creates a settings draft with test callbacks for Windows and file operations.
    /// </summary>
    private WallpaperSetupViewModel CreateSetup(ISettingService service, ApplicationSettings savedSettings,
        Action<ApplicationSettings>? applyStartup = null, Action<string>? copyPath = null,
        Action<string>? openSettings = null, Action<bool>? updatesChanged = null,
        Action? gallerySettingsChanged = null)
    {
        var viewModel = new WallpaperSetupViewModel(service, savedSettings, NullLogger<WallpaperSetupViewModel>.Instance,
            applyStartup ?? (_ => Assert.Fail("Startup settings were applied.")),
            copyPath ?? (_ => Assert.Fail("The folder path was copied.")),
            openSettings ?? (_ => Assert.Fail("Windows Background settings opened.")),
            gallerySettingsChanged, updatesChanged);
        viewModel.CloseRequested += () => _closeRequests++;
        return viewModel;
    }

    private sealed class StubSettingService : ISettingService
    {
        /// <summary>
        /// Supplies a predictable default folder for the settings window tests.
        /// </summary>
        public ApplicationSettings GetDefaults() => new() { BasePath = "Default" };

        /// <summary>
        /// Fails the test if the window attempts to persist settings.
        /// </summary>
        public void SaveData(ApplicationSettings settings) => Assert.Fail("Settings were saved.");
    }
}
