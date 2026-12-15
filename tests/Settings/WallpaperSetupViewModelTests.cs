using System.ComponentModel;
using System.Runtime.InteropServices;
using DaywardGallery.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Settings;

[TestClass]
public class WallpaperSetupViewModelTests
{
    private int _closeRequests;

    [TestMethod]
    public void SavePersistsEditsBeforeApplyingAndClosing()
    {
        using var workspace = new TestWorkspace();
        var service = new SettingService(workspace.GetPath("appsettings.json"));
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
            Assert.AreEqual(settings, service.LoadData());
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
        var service = new SettingService(workspace.GetPath("appsettings.json"));
        var settings = service.LoadData() with { BasePath = workspace.DirectoryPath };
        var applied = new List<bool>();
        var viewModel = CreateSetup(service, settings, applyStartup: _ => { }, updatesChanged: enabled =>
        {
            Assert.AreEqual(enabled, service.LoadData().AutomaticUpdates);
            Assert.AreEqual(enabled, settings.AutomaticUpdates);
            applied.Add(enabled);
        });
        Assert.IsTrue(viewModel.AutomaticUpdates);
        viewModel.AutomaticUpdates = false;
        viewModel.SaveCommand.Execute(null);

        var reopened = CreateSetup(service, service.LoadData(), applyStartup: _ => { }, updatesChanged: applied.Add);
        Assert.IsFalse(reopened.AutomaticUpdates);
        reopened.AutomaticUpdates = true;
        reopened.SaveCommand.Execute(null);
        Assert.IsTrue(service.LoadData().AutomaticUpdates);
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
        var service = new SettingService(settingsPath);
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
        var service = new SettingService(workspace.GetPath("appsettings.json"));
        var settings = service.LoadData() with { BasePath = workspace.GetPath("Offline") };
        File.WriteAllText(settings.BasePath, "Unavailable photo folder");
        var viewModel = CreateSetup(service, settings, applyStartup: _ => { });

        Assert.IsFalse(viewModel.HasChanges);
        viewModel.AutomaticUpdates = false;
        Assert.IsTrue(viewModel.HasChanges);
        viewModel.SaveCommand.Execute(null);

        Assert.AreEqual(1, _closeRequests);
        Assert.IsFalse(viewModel.HasChanges);
        Assert.IsFalse(service.LoadData().AutomaticUpdates);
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

        StringAssert.Contains(viewModel.FolderError, "Could not use the wallpaper folder");
        Assert.AreEqual(workspace.DirectoryPath, savedSettings.BasePath);
        Assert.AreEqual(wallpaperPath, viewModel.WallpaperFolder);
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void HandoffSavesTheNewFolderBeforeOpeningWindowsSettings()
    {
        using var workspace = new TestWorkspace();
        var service = new SettingService(workspace.GetPath("appsettings.json"));
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var olderWallpaper = workspace.GetPath("OlderWallpaper.jpg");
        File.WriteAllText(olderWallpaper, "Existing wallpaper");
        var folder = workspace.GetPath("NewWallpapers");
        var opened = false;
        var viewModel = CreateSetup(service, savedSettings, applyStartup: _ => { }, openSettings: uri =>
        {
            Assert.AreEqual("ms-settings:personalization-background", uri);
            Assert.AreEqual(folder, service.LoadData().BasePath);
            Assert.AreEqual(folder, savedSettings.BasePath);
            Assert.IsTrue(Directory.Exists(folder));
            opened = true;
        });
        viewModel.WallpaperFolder = folder;

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.IsTrue(opened);
        Assert.IsTrue(File.Exists(olderWallpaper));
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void HandoffWithTheCurrentFolderReportsHowToRecoverFromALaunchFailure()
    {
        using var workspace = new TestWorkspace();
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var viewModel = CreateSetup(new StubSettingService(), savedSettings,
            openSettings: _ => throw new Win32Exception("Settings is unavailable."));

        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        StringAssert.Contains(viewModel.Status, "Personalization > Background");
        Assert.AreEqual(0, _closeRequests);
    }

    [TestMethod]
    public void HandoffReportsPartialStartupFailureAndAllowsRetry()
    {
        using var workspace = new TestWorkspace();
        var service = new SettingService(workspace.GetPath("appsettings.json"));
        var savedSettings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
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

        StringAssert.Contains(viewModel.Status, "Windows could not apply the startup choice");
        Assert.AreEqual(savedSettings, service.LoadData());
        Assert.IsTrue(savedSettings.RunOnStartup);
        Assert.IsFalse(opened);
        Assert.AreEqual(0, _closeRequests);

        failStartup = false;
        viewModel.OpenBackgroundSettingsCommand.Execute(null);

        Assert.IsTrue(opened);
        Assert.IsNull(viewModel.Status);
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
        var service = new SettingService(workspace.GetPath("appsettings.json"));
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        string? copied = null;
        var setup = CreateSetup(service, settings, applyStartup: _ => { }, copyPath: path => copied = path);
        var folder = workspace.GetPath("My photos");
        setup.WallpaperFolder = $"  \"{folder}\"  ";

        setup.CopyPathCommand.Execute(null);

        Assert.AreEqual(folder, copied);
        Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
        setup.SaveCommand.Execute(null);
        Assert.AreEqual(folder, service.LoadData().BasePath);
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
    public void CancelDiscardsEdits()
    {
        var savedSettings = new ApplicationSettings { BasePath = "original" };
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
        public ApplicationSettings LoadData() => throw new InvalidOperationException("Unexpected settings load.");

        public void SaveData(ApplicationSettings settings) => Assert.Fail("Settings were saved.");
    }
}
