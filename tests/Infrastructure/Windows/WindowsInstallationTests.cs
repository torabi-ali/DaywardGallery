namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class WindowsInstallationTests
{
    private readonly TestWorkspace _workspace = new();

    private string Pending => _workspace.GetPath("DaywardGallery.pending");
    private string Installed => _workspace.GetPath("DaywardGallery.exe");
    private string Previous => _workspace.GetPath("DaywardGallery.previous");

    /// <summary>
    /// Removes temporary installation files after each test.
    /// </summary>
    [TestCleanup]
    public void DeleteTemporaryDirectory() => _workspace.Dispose();

    /// <summary>
    /// Checks that a source build uses its environment without installing a copy.
    /// </summary>
    [TestMethod]
    public void SourceBuildUsesTheCurrentEnvironmentWithoutInstalling()
    {
        var development = string.Equals(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")?.Trim(),
            "Development", StringComparison.OrdinalIgnoreCase);
        Assert.AreEqual(development, WindowsInstallation.IsDevelopment);
        Assert.IsFalse(StartupExtensions.IsPublished);
        Assert.IsFalse(WindowsInstallation.IsInstalled);
        Assert.AreEqual(development ? "Dayward Gallery Dev" : "Dayward Gallery", WindowsInstallation.DisplayName);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = development ? "DaywardGallery.Dev" : "DaywardGallery";
        Assert.AreEqual(Path.Combine(localAppData, folder, "Logs"), WindowsInstallation.LogDirectory);
        var expected = Path.Combine(localAppData, folder);
#if DEBUG
        if (development)
        {
            expected = Path.Combine(AppContext.BaseDirectory, folder);
        }
#endif
        Assert.AreEqual(Path.Combine(expected, "appsettings.json"), WindowsInstallation.UserSettingsPath);
        Assert.AreEqual(Path.Combine(expected, "DaywardGallery.db"), WindowsInstallation.DatabasePath);
    }

    /// <summary>
    /// Verifies that each profile allows one instance and releases its lock on exit.
    /// </summary>
    [TestMethod]
    public void InstanceLockAllowsOneAppInEachProfileAndCanBeReopened()
    {
        var releaseProfile = _workspace.GetPath("DaywardGallery");
        var devProfile = _workspace.GetPath("DaywardGallery.Dev");

        using (var release = WindowsInstallation.TryAcquireLock(releaseProfile))
        using (var dev = WindowsInstallation.TryAcquireLock(devProfile))
        {
            Assert.IsNotNull(release);
            Assert.IsNotNull(dev);
            using var duplicateRelease = WindowsInstallation.TryAcquireLock(releaseProfile);
            using var duplicateDev = WindowsInstallation.TryAcquireLock(devProfile);
            Assert.IsNull(duplicateRelease);
            Assert.IsNull(duplicateDev);
        }

        using var reopened = WindowsInstallation.TryAcquireLock(releaseProfile);
        Assert.IsNotNull(reopened);
    }

    /// <summary>
    /// Checks that startup can wait for an installer to release the profile lock.
    /// </summary>
    [TestMethod]
    public async Task StartingAppCanWaitForInstallerToReleaseTheLock()
    {
        var profile = _workspace.DirectoryPath;
        using var installer = WindowsInstallation.TryAcquireLock(profile);
        Assert.IsNotNull(installer);

        var startup = Task.Run(() => WindowsInstallation.TryAcquireLock(profile, TimeSpan.FromSeconds(5)));
        await Task.Delay(TimeSpan.FromMilliseconds(250));
        installer.Dispose();

        using var app = await startup;
        Assert.IsNotNull(app);
    }

    /// <summary>
    /// Verifies that competing launches stay out during the transfer of the startup lock.
    /// </summary>
    [TestMethod]
    public void StartupHandoffExcludesOtherLaunchesUntilTheChildOwnsTheLock()
    {
        var directory = _workspace.DirectoryPath;
        using var installer = WindowsInstallation.TryAcquireLock(directory);
        Assert.IsNotNull(installer);
        using var gate = File.Open(_workspace.GetPath("startup.lock"), FileMode.Open);
        installer.Dispose();
        Assert.IsNull(WindowsInstallation.TryAcquireLock(directory));
        using var child = WindowsInstallation.TryAcquireLock(directory, handoff: true);
        Assert.IsNotNull(child);
        gate.Dispose();
        Assert.IsNull(WindowsInstallation.TryAcquireLock(directory));
    }

    /// <summary>
    /// Checks that unregistration runs while the installed executable is still available.
    /// </summary>
    [TestMethod]
    public void UninstallKeepsTheExecutableUntilRegistrationIsRemoved()
    {
        File.WriteAllText(Installed, "old");
        var marker = _workspace.GetPath("repair");
        WindowsInstallation.RemoveInstallation(Installed, marker, () =>
        {
            Assert.IsTrue(File.Exists(marker));
            Assert.IsTrue(File.Exists(Installed));
        }, () => Assert.Fail("Unexpected rollback."));
        Assert.IsFalse(File.Exists(Installed));
        Assert.IsFalse(File.Exists(marker));
    }

    /// <summary>
    /// Verifies that failed removal restores registration and permits a second attempt.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FailedUninstallRestoresRegistrationAndCanBeRetried(bool failRegistration)
    {
        File.WriteAllText(Installed, "old");
        var marker = _workspace.GetPath("repair");
        var registered = true;
        using (var locked = File.OpenRead(Installed))
        {
            Assert.Throws<IOException>(() => WindowsInstallation.RemoveInstallation(Installed, marker, () =>
            {
                registered = false;
                if (failRegistration)
                {
                    throw new IOException("Registration failed.");
                }
            }, () => registered = true));
        }
        Assert.IsTrue(registered);
        Assert.IsFalse(File.Exists(marker));
        Assert.AreEqual("old", File.ReadAllText(Installed));
        WindowsInstallation.RemoveInstallation(Installed, marker, () => registered = false, () => Assert.Fail());
        Assert.IsFalse(registered);
        Assert.IsFalse(File.Exists(Installed));
    }

    /// <summary>
    /// Checks that an expired handoff prevents a delayed uninstall.
    /// </summary>
    [TestMethod]
    public void LateUninstallHelperAbandonsExpiredRequest()
    {
        Assert.IsFalse(WindowsInstallation.ConfirmHandoff(Guid.NewGuid().ToString("N")));
    }

    /// <summary>
    /// Verifies that the helper waits for parent approval before removing files.
    /// </summary>
    [TestMethod]
    public async Task UninstallHelperWaitsForParentConfirmation()
    {
        var handoff = Guid.NewGuid().ToString("N");
        var eventName = $@"Local\DaywardGallery-maintenance-{handoff}";
        using var proceed = new EventWaitHandle(false, EventResetMode.ManualReset, eventName + "-confirmed");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        var helper = Task.Run(() => WindowsInstallation.ConfirmHandoff(handoff));
        try
        {
            Assert.IsTrue(ready.WaitOne(TimeSpan.FromSeconds(5)));
            Assert.IsFalse(helper.IsCompleted);
        }
        finally
        {
            proceed.Set();
        }
        Assert.IsTrue(await helper.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    /// <summary>
    /// Checks the order of file replacement, Windows registration, and launch.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReplacementInstallsRegistersAndStartsInOrder(bool upgrade)
    {
        File.WriteAllText(Pending, "new");
        if (upgrade)
        {
            File.WriteAllText(Installed, "old");
        }

        var registered = false;
        var started = false;

        WindowsInstallation.ReplaceExecutable(Pending, Installed, Previous,
            () =>
            {
                Assert.AreEqual("new", File.ReadAllText(Installed));
                registered = true;
            },
            () =>
            {
                Assert.IsTrue(registered);
                started = true;
            },
            () => Assert.Fail("Unexpected uninstall."));

        Assert.IsTrue(started);
        Assert.IsFalse(File.Exists(Pending));
        Assert.AreEqual(upgrade, File.Exists(Previous));
        if (upgrade)
        {
            Assert.AreEqual("old", File.ReadAllText(Previous));
        }
    }

    /// <summary>
    /// Verifies that a failed upgrade restores the old file and registration.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FailedUpgradeRestoresThePreviousExecutableAndRegistration(bool failRegistration)
    {
        File.WriteAllText(Installed, "old");
        File.WriteAllText(Pending, "new");
        var registrations = new List<string>();
        var failure = new InvalidOperationException("Upgrade failed.");

        var error = Assert.ThrowsExactly<InvalidOperationException>(() =>
            WindowsInstallation.ReplaceExecutable(Pending, Installed, Previous,
                () =>
                {
                    var version = File.ReadAllText(Installed);
                    registrations.Add(version);
                    if (failRegistration && version == "new")
                    {
                        throw failure;
                    }
                },
                () => throw failure,
                () => Assert.Fail("Unexpected uninstall.")));

        Assert.AreSame(failure, error);
        Assert.AreEqual("old", File.ReadAllText(Installed));
        CollectionAssert.AreEqual(new[] { "new", "old" }, registrations);
        Assert.IsFalse(File.Exists(Previous));
    }

    /// <summary>
    /// Checks that failed first startup leaves no installed executable or registration.
    /// </summary>
    [TestMethod]
    public void FailedFirstInstallRemovesExecutableAndRegistration()
    {
        File.WriteAllText(Pending, "new");
        var removed = false;

        Assert.ThrowsExactly<InvalidOperationException>(() => WindowsInstallation.ReplaceExecutable(
            Pending, Installed, Previous, () => { }, () => throw new InvalidOperationException("Launch failed."),
            () => removed = true));

        Assert.IsTrue(removed);
        Assert.IsFalse(File.Exists(Installed));
        Assert.IsFalse(File.Exists(Previous));
    }

    /// <summary>
    /// Verifies that rollback retries while Windows holds the failed executable.
    /// </summary>
    [TestMethod]
    public async Task FailedLaunchRetriesRollbackWhileTheExecutableIsInUse()
    {
        File.WriteAllText(Installed, "old");
        File.WriteAllText(Pending, "new");
        var registrations = new List<string>();
        var failure = new InvalidOperationException("Launch failed.");
        var releaseFile = Task.CompletedTask;

        try
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => WindowsInstallation.ReplaceExecutable(
                Pending, Installed, Previous, () => registrations.Add(File.ReadAllText(Installed)), () =>
                {
                    var locked = File.OpenRead(Installed);
                    releaseFile = Task.Run(async () =>
                    {
                        using (locked)
                        {
                            await Task.Delay(TimeSpan.FromMilliseconds(250));
                        }
                    });
                    throw failure;
                }, () => Assert.Fail("Unexpected uninstall.")));

            Assert.AreSame(failure, error);
            Assert.AreEqual("old", File.ReadAllText(Installed));
            CollectionAssert.AreEqual(new[] { "new", "old" }, registrations);
            Assert.IsFalse(File.Exists(Previous));
        }
        finally
        {
            await releaseFile;
        }
    }

    /// <summary>
    /// Checks that a locked installation stays intact until replacement can be retried.
    /// </summary>
    [TestMethod]
    public void LockedExecutableIsKeptAndReplacementCanBeRetried()
    {
        File.WriteAllText(Installed, "old");
        File.WriteAllText(Pending, "new");
        using (new FileStream(Installed, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = Assert.Throws<Exception>(() => WindowsInstallation.ReplaceExecutable(
                Pending, Installed, Previous,
                () => Assert.Fail("Unexpected registration."), () => Assert.Fail("Unexpected launch."),
                () => Assert.Fail("Unexpected uninstall.")));
            Assert.IsTrue(failure is IOException or UnauthorizedAccessException);
        }

        Assert.AreEqual("old", File.ReadAllText(Installed));
        Assert.AreEqual("new", File.ReadAllText(Pending));

        WindowsInstallation.ReplaceExecutable(Pending, Installed, Previous, () => { }, () => { }, () => { });

        Assert.AreEqual("new", File.ReadAllText(Installed));
        Assert.AreEqual("old", File.ReadAllText(Previous));
    }

}
