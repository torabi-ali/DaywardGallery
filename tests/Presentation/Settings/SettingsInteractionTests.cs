using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class SettingsInteractionTests
{
    /// <summary>
    /// Checks that a delayed folder lookup cannot reopen a closed window.
    /// </summary>
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task DelayedBrowseIgnoresClosedWindow()
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var draft = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var session = new SettingsSession(draft);
        using var release = new ManualResetEventSlim();
        var browse = session.BrowseAsync(path =>
        {
            Assert.AreEqual(settings.BasePath, path);
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
            return false;
        }, _ => throw new AssertFailedException("Picker opened after close."));
        Assert.IsTrue(session.NeedsAttention);
        await session.BrowseAsync(Directory.Exists, _ => throw new AssertFailedException("Duplicate picker."));
        session.Close();
        release.Set();
        await browse;
        Assert.IsFalse(session.NeedsAttention);
    }

    /// <summary>
    /// Verifies that exiting from the tray requires confirmation before discarding edits.
    /// </summary>
    [STATestMethod]
    [DoNotParallelize]
    [DataRow(null, true)]
    [DataRow("Return to Settings", false)]
    [DataRow("Escape", false)]
    [DataRow("Discard and exit", true)]
    public void TrayExitOnlyDiscardsEditsAfterExplicitConfirmation(string? choice, bool shouldExit)
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var draft = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        if (choice is not null)
        {
            draft.SelectBrowsedFolder(workspace.GetPath("Draft"));
        }
        var prompt = new ExitPrompt();
        using var update = new CancellationTokenSource();
        var prompts = 0;
        var restored = false;
        var exit = prompt.ShowTrayExit(draft.HasChanges, IntPtr.Zero, () => restored = true, (_, page) =>
        {
            prompts++;
            Assert.IsFalse(update.IsCancellationRequested);
            Assert.IsFalse(prompt.Closed.IsCompleted);
            Assert.IsFalse(prompt.Show("Confirm uninstall", () => true, update.Cancel));
            Assert.IsTrue(page.AllowCancel);
            Assert.AreEqual("&Return to Settings", page.DefaultButton?.Text);
            return choice == "Escape" ? Forms.TaskDialogButton.Cancel
                : page.Buttons.Single(button => button.Text?.Replace("&", "") == choice);
        }, update.Cancel);

        Assert.AreEqual(shouldExit, exit);
        Assert.AreEqual(shouldExit, update.IsCancellationRequested);
        Assert.AreEqual(choice is null ? 0 : 1, prompts);
        Assert.AreEqual(!shouldExit, restored);
        Assert.AreEqual(choice is null ? workspace.DirectoryPath : workspace.GetPath("Draft"), draft.FolderSetting);
        Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
    }
}
