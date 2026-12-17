using System.Runtime.InteropServices;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class WallpaperSetupViewModelTests
{
    private int _closeRequests;

    private static SettingService CreateService(TestWorkspace workspace) =>
        new(workspace.GetPath("appsettings.json"),
            StartupExtensions.CreateConfiguration(isDevelopment: false).GetApplicationDefaults());

    private static ApplicationSettings LoadSettings(TestWorkspace workspace) => CreateService(workspace).Load();

    [TestMethod]
    public void SavePersistsEditsBeforeApplyingAndClosing()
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

        Assert.AreSame(savedSettings, applied);
        Assert.AreEqual(folder, savedSettings.BasePath);
        Assert.IsFalse(savedSettings.RunOnStartup);
        Assert.AreEqual(12, savedSettings.InitialLoadingImageCount);
        Assert.IsTrue(Directory.Exists(folder));
        Assert.AreEqual(1, _closeRequests);
    }

    [TestMethod]
    public void SavingOnlyTheUpdateChoiceAppliesItAfterPersistence()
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

        var reopened = CreateSetup(service, LoadSettings(workspace), applyStartup: _ => { }, updatesChanged: applied.Add);
        Assert.IsFalse(reopened.AutomaticUpdates);
        reopened.AutomaticUpdates = true;
        reopened.SaveCommand.Execute(null);
        Assert.IsTrue(LoadSettings(workspace).AutomaticUpdates);
        CollectionAssert.AreEqual(new[] { false, true }, applied);
    }

    [TestMethod]
    [DataRow("{ \"ApplicationSettings\": ", false, DisplayName = "Malformed JSON")]
    [DataRow("{}", true, DisplayName = "Locked settings file")]
    public void HandoffStopsOnSaveFailureAndLeavesTheDraftOpen(string originalContents, bool lockFile)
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

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        StringAssert.Contains(viewModel.Status, "Could not save settings");
        Assert.AreEqual(originalContents, File.ReadAllText(settingsPath));
        Assert.AreEqual(originalSettings, savedSettings);
        Assert.AreEqual(folder, viewModel.WallpaperFolder);
        Assert.IsFalse(viewModel.RunOnStartup);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void CanDisableUpdatesWhenTheExistingPhotoFolderIsUnavailable()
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

        Assert.AreEqual(1, _closeRequests);
        Assert.IsFalse(viewModel.HasChanges);
        Assert.IsFalse(LoadSettings(workspace).AutomaticUpdates);
        Assert.AreEqual("Unavailable photo folder", File.ReadAllText(settings.BasePath));
    }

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

    [TestMethod]
    public void SaveWithAnUnavailableWallpaperFolderKeepsExistingSettings()
    {
        using var workspace = new TestWorkspace();
        var wallpaperPath = workspace.GetPath("Wallpapers");
        File.WriteAllText(wallpaperPath, "Existing file");
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        viewModel.WallpaperFolder = wallpaperPath;

        viewModel.CopyPathCommand.Execute(null);
        StringAssert.Contains(viewModel.FolderError, "A file already uses this path.");

        viewModel.SaveCommand.Execute(null);

        StringAssert.Contains(viewModel.FolderError, "A file already uses this path.");
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
        Assert.AreEqual(wallpaperPath, viewModel.WallpaperFolder);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void HandoffSavesTheNewFolderBeforeOpeningWindowsSettings()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var olderWallpaper = workspace.GetPath("OlderWallpaper.jpg");
        File.WriteAllText(olderWallpaper, "Existing wallpaper");
        var folder = workspace.GetPath("NewWallpapers");
        var opened = false;
        var viewModel = CreateSetup(service, savedSettings, applyStartup: _ => { }, openSettings: uri =>
        {
            Assert.AreEqual("ms-settings:personalization-background", uri);
            Assert.AreEqual(folder, LoadSettings(workspace).BasePath);
            Assert.AreEqual(folder, savedSettings.BasePath);
            Assert.IsTrue(Directory.Exists(folder));
            opened = true;
        });
        viewModel.WallpaperFolder = folder;

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.IsTrue(opened);
        Assert.AreEqual("Settings saved.", viewModel.Status);
        Assert.IsTrue(File.Exists(olderWallpaper));
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void HandoffReportsWhetherChangesWereSavedWhenWindowsSettingsFailsToOpen(bool editFolder)
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(CreateService(workspace), savedSettings, applyStartup: _ => { },
            openSettings: _ => throw new Win32Exception("Settings is unavailable."));
        if (editFolder)
        {
            viewModel.WallpaperFolder = workspace.GetPath("New folder");
        }

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        StringAssert.Contains(viewModel.Status, "Personalization > Background");
        Assert.AreEqual(editFolder, viewModel.Status.StartsWith("Settings saved.", StringComparison.Ordinal));
        Assert.AreEqual(viewModel.WallpaperFolder, savedSettings.BasePath);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void HandoffReportsPartialStartupFailureAndAllowsRetry()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath, RunOnStartup = false };
        var failStartup = true;
        var opened = false;
        var viewModel = CreateSetup(service, savedSettings, openSettings: _ => opened = true, applyStartup: _ =>
        {
            if (failStartup)
            {
                throw new UnauthorizedAccessException("The startup key is unavailable.");
            }
        });
        viewModel.RunOnStartup = true;

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.AreEqual("Settings saved. Windows could not change the sign-in setting. Select Save to try again.",
            viewModel.Status);
        Assert.AreEqual(savedSettings, LoadSettings(workspace));
        Assert.IsTrue(savedSettings.RunOnStartup);
        Assert.IsFalse(opened);
        Assert.AreEqual(0, _closeRequests);

        failStartup = false;
        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.IsTrue(opened);
        Assert.AreEqual("Settings saved.", viewModel.Status);
    }

    [TestMethod]
    public void CopyExpandsTheDraftPathAndKeepsItUnsaved()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        string? copiedPath = null;
        var viewModel = CreateSetup(new StubSettingService(), savedSettings, copyPath: path => copiedPath = path);
        viewModel.WallpaperFolder = @"%SystemRoot%\Wallpapers";

        viewModel.CopyPathCommand.Execute(null);

        var expectedPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Wallpapers");
        Assert.AreEqual(expectedPath, copiedPath);
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
        StringAssert.Contains(viewModel.Status, "path copied");
    }

    [TestMethod]
    public void CopyReportsAnUnavailableClipboard()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings,
            copyPath: _ => throw new ExternalException("Clipboard is busy."));

        viewModel.CopyPathCommand.Execute(null);

        StringAssert.Contains(viewModel.Status, "Could not copy the path");
    }

    [TestMethod]
    public void ExplorerQuotesAreRemovedBeforeCopyingAndSavingTheFolder()
    {
        using var workspace = new TestWorkspace();
        var service = CreateService(workspace);
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        string? copied = null;
        var setup = CreateSetup(service, settings, applyStartup: _ => { }, copyPath: path => copied = path);
        var folder = workspace.GetPath("My photos");
        setup.WallpaperFolder = $"  \"{folder}\"  ";

        setup.CopyPathCommand.Execute(null);

        Assert.AreEqual(folder, copied);
        Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
        setup.SaveCommand.Execute(null);
        Assert.AreEqual(folder, LoadSettings(workspace).BasePath);
        Assert.IsTrue(Directory.Exists(folder));
    }

    [TestMethod]
    public void BlankAndRelativeFolderDraftsCannotBeSaved()
    {
        var savedSettings = new ApplicationSettings { BasePath = "legacy-relative-path" };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings);
        viewModel.WallpaperFolder = " ";

        StringAssert.Contains(viewModel.FolderError, "Browse");
        Assert.IsFalse(viewModel.SaveCommand.CanExecute(null));
        Assert.IsFalse(viewModel.CopyPathCommand.CanExecute(null));
        Assert.IsFalse(viewModel.OpenBackgroundSettingsCommand.CanExecute(null));

        viewModel.WallpaperFolder = "\"\"";
        Assert.IsFalse(viewModel.SaveCommand.CanExecute(null));
        viewModel.WallpaperFolder = "new-relative-path";
        Assert.IsNull(viewModel.FolderError);
        viewModel.SaveCommand.Execute(null);

        StringAssert.Contains(viewModel.FolderError, "Enter a full folder path");
        Assert.AreEqual("legacy-relative-path", savedSettings.BasePath);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void ResetIsADraftUntilSavedAndIncludesThePageSize()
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
            AutomaticUpdates = false
        };
        var saved = original with { };
        var service = new SettingService(path, defaults);
        service.SaveData(saved);
        var before = File.ReadAllText(path);
        var draft = CreateSetup(service, saved);

        draft.ResetCommand.Execute(null);

        Assert.IsTrue(draft.HasChanges);
        Assert.AreEqual(defaults.BasePath, draft.WallpaperFolder);
        Assert.IsTrue(draft.RunOnStartup);
        Assert.IsTrue(draft.AutomaticUpdates);
        draft.CancelCommand.Execute(null);
        Assert.AreEqual(original, saved);
        Assert.AreEqual(before, File.ReadAllText(path));
        Assert.IsFalse(Directory.Exists(defaults.BasePath));

        var retry = CreateSetup(service, saved, applyStartup: _ => { });
        retry.ResetCommand.Execute(null);
        retry.SaveCommand.Execute(null);

        Assert.AreEqual(defaults, saved);
        Assert.IsFalse(retry.HasChanges);
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        Assert.AreEqual(0, file.RootElement.GetProperty(nameof(ApplicationSettings)).GetPropertyCount());
    }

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

    private WallpaperSetupViewModel CreateSetup(ISettingService service, ApplicationSettings savedSettings,
        Action<ApplicationSettings>? applyStartup = null, Action<string>? copyPath = null,
        Action<string>? openSettings = null, Action<bool>? updatesChanged = null)
    {
        var viewModel = new WallpaperSetupViewModel(service, savedSettings, NullLogger<WallpaperSetupViewModel>.Instance,
            applyStartup ?? (_ => Assert.Fail("Startup settings were applied.")),
            copyPath ?? (_ => Assert.Fail("The folder path was copied.")),
            openSettings ?? (_ => Assert.Fail("Windows Background settings opened.")), updatesChanged: updatesChanged);
        viewModel.CloseRequested += () => _closeRequests++;
        return viewModel;
    }

    private sealed class StubSettingService : ISettingService
    {
        public ApplicationSettings GetDefaults() => throw new AssertFailedException();

        public void SaveData(ApplicationSettings settings) => Assert.Fail("Settings were saved.");
    }
}
