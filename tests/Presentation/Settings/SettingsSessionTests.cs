using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class SettingsSessionTests
{
    [TestMethod]
    public async Task RestartWaitsForPickerAndUnsavedChangesUntilSettingsCloses()
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var draft = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var session = new SettingsSession(draft);
        Assert.IsFalse(session.NeedsAttention);
        Task? restart = null;
        await session.BrowseAsync(Directory.Exists, initial =>
        {
            Assert.AreEqual(settings.BasePath, initial);
            Assert.IsTrue(session.NeedsAttention);
            restart = session.WaitForCloseAsync(CancellationToken.None);
            return workspace.GetPath("Draft");
        });
        Assert.IsTrue(session.NeedsAttention);
        Assert.IsNotNull(restart);
        Assert.IsFalse(restart.IsCompleted);
        using var cancel = new CancellationTokenSource();
        var canceled = session.WaitForCloseAsync(cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);
        Assert.IsFalse(restart.IsCompleted);
        session.Close();
        await restart.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
    }

    [STATestMethod]
    [DataRow("Cancel", false, false)]
    [DataRow("&Return to Settings", true, false)]
    [DataRow("&Uninstall", false, true)]
    public void UninstallRequiresExplicitConfirmation(string choice, bool restore, bool remove)
    {
        var restored = false;
        var canceled = false;
        var prompt = new ExitPrompt();
        var confirmed = prompt.Show("Confirm uninstall", () =>
            GalleryCommands.ConfirmUninstall(true, () => restored = true, page =>
            {
                Assert.IsTrue(prompt.IsOpen);
                Assert.AreSame(page.Buttons.Last(), page.DefaultButton);
                Assert.AreEqual(Forms.TaskDialogButton.Cancel.Text, page.DefaultButton?.Text);
                StringAssert.Contains(page.Text!, "unsaved changes");
                return choice == "Cancel" ? page.DefaultButton! :
                    page.Buttons.Single(button => button.Text == choice);
            }), () => canceled = true);
        Assert.AreEqual(restore, restored);
        Assert.AreEqual(remove, confirmed);
        Assert.AreEqual(remove, canceled);
    }
}
