using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Infrastructure.Windows;

internal sealed class WindowsInstallation : IDisposable
{
    private const string InstallationId = "DaywardGallery";
    private const string DevelopmentDataName = "DaywardGallery.Dev";
    private const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallKey = UninstallRoot + @"\" + InstallationId;
    private const string UninstallArgument = "--uninstall";
    private const string UpdateArgument = "--apply-update";
    private const string FinishUpdateArgument = "--finish-update";
    internal const string ConfirmInstallArgument = "--confirm-install";
    private const string MaintenanceFileName = "DaywardGallery-maintenance.exe";
    private const string DatabaseName = "DaywardGallery.db";

    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string ProductName { get; } = typeof(WindowsInstallation).Assembly
        .GetCustomAttribute<AssemblyProductAttribute>()?.Product
        ?? throw new InvalidOperationException("The product name is unavailable.");

    private static readonly string InstallDirectory = Path.Combine(LocalAppData, "Programs", InstallationId);
    private static readonly string InstalledExecutable = Path.Combine(InstallDirectory, "DaywardGallery.exe");
    private static readonly string MaintenanceExecutable = Path.Combine(InstallDirectory, MaintenanceFileName);
    private static readonly string UpdateHelperExecutable = Path.Combine(InstallDirectory, "DaywardGallery-update.exe");
    private static readonly string PreviousExecutable = Path.Combine(InstallDirectory, "DaywardGallery.previous");
    private static readonly string RepairMarker = Path.Combine(InstallDirectory, "DaywardGallery.repair");
    private static readonly string FailedUpdate = Path.Combine(InstallDirectory, "DaywardGallery.failed");
    private static readonly string ProgramsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    private static readonly string ShortcutPath = Path.Combine(ProgramsDirectory, ProductName + ".lnk");
    private static readonly TimeSpan InstallationLockTimeout = TimeSpan.FromSeconds(2);

    private FileStream? _applicationLock;
    private EventWaitHandle? _startupReady;
    private bool _signIn;
    internal Exception? UpdateFailure { get; private set; }
    internal bool IsStartingUpdate => _startupReady is not null && File.Exists(PreviousExecutable);

    public static bool IsDevelopment => StartupExtensions.IsDevelopment;

    private static readonly string LocalDataDirectory = Path.Combine(LocalAppData,
        IsDevelopment ? DevelopmentDataName : InstallationId);
    public static string DataDirectory { get; } = GetDataDirectory();
    public static string DatabasePath => Path.Combine(DataDirectory, DatabaseName);
    public static string UserSettingsPath => Path.Combine(DataDirectory, "appsettings.json");
    public static string LogDirectory => Path.Combine(LocalDataDirectory, "Logs");
    public static string DisplayName => IsDevelopment ? $"{ProductName} Dev" : ProductName;
    public static string PendingExecutable { get; } = Path.Combine(InstallDirectory, "DaywardGallery.pending");
    public static Version CurrentVersion { get; } = ReadVersion(ProcessPath);
    public static bool IsInstalled => StartupExtensions.IsPublished && IsRunningFrom(InstalledExecutable);

    /// <summary>
    /// Checks whether the installed copy is registered to run at sign-in.
    /// </summary>
    internal static bool HasStartupRegistration() => NativeMethods.HasStartupRegistration(InstalledExecutable);

    private static string ProcessPath => Environment.ProcessPath
        ?? throw new InvalidOperationException("The app executable path is unavailable.");

    /// <summary>
    /// Selects the data folder for the current build and environment.
    /// </summary>
    private static string GetDataDirectory()
    {
#if DEBUG
        if (IsDevelopment)
        {
            return Path.Combine(AppContext.BaseDirectory, DevelopmentDataName);
        }
#endif
        return LocalDataDirectory;
    }

    /// <summary>
    /// Handles installation and maintenance requests and decides whether this process should start WinUI.
    /// </summary>
    public bool StartApplication(string[] arguments)
    {
        // A source build needs its adjacent files and cannot install itself by copying the executable.
        if (!StartupExtensions.IsPublished)
        {
            StartupExtensions.ValidateEnvironment(StartupExtensions.EnvironmentName);
            _applicationLock = AcquireApplicationLock(arguments);
            return _applicationLock is not null;
        }

        if (IsRunningFrom(MaintenanceExecutable))
        {
            if (arguments is not [UninstallArgument, var parentId, var handoff]
                || !Guid.TryParseExact(handoff, "N", out _))
            {
                throw new InvalidOperationException("The uninstall command is invalid.");
            }

            if (!ConfirmHandoff(handoff))
            {
                return false;
            }
            WaitForExit(parentId);
            using var installLock = AcquireLock();
            Uninstall();
            return false;
        }

        if (IsRunningFrom(UpdateHelperExecutable))
        {
            CompleteUpdate(arguments);
            return false;
        }

        if (!IsInstalled)
        {
            InstallFromDownload();
            return false;
        }

        if (arguments is [UninstallArgument])
        {
            if (GalleryActivation.ForCurrentProcess().TryRequest(300, uninstall: true))
            {
                return false;
            }
            if (Confirm($"Uninstall {ProductName}? Your settings, image history, and wallpapers will be kept."))
            {
                using var installLock = AcquireLock();
                ClearUpdateFiles();
                StartUninstall();
            }

            return false;
        }

        if (arguments is [FinishUpdateArgument, var helperId, ..])
        {
            WaitForExit(helperId);
            if (arguments is [_, _, "--update-failed", ..])
            {
                UpdateFailure = new InvalidOperationException("The update failed. The previous version was restored.");
            }
        }

        if (arguments is [ConfirmInstallArgument, var token, ..] && Guid.TryParseExact(token, "N", out _))
        {
            EventWaitHandle.TryOpenExisting(StartupEventName(token), out _startupReady);
        }

        // The installer can still hold the lock when its first app process starts.
        var applicationLock = _startupReady is null ? AcquireApplicationLock(arguments)
            : TryAcquireLock(DataDirectory, InstallationLockTimeout, handoff: true);
        if (applicationLock is null)
        {
            return false;
        }

        _applicationLock = applicationLock;
        if (_startupReady is not null)
        {
            return true;
        }

        try
        {
            File.Delete(UpdateHelperExecutable);
            File.Delete(MaintenanceExecutable);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            // A helper is waiting for its parent to exit.
            return false;
        }
        if (File.Exists(RepairMarker))
        {
            RepairRegistration();
        }

        _signIn = arguments is [NativeMethods.SignInArgument];
        return true;
    }

    /// <summary>
    /// Attempts to launch an eligible staged update before the gallery opens.
    /// </summary>
    internal bool TryApplyStagedUpdate(bool automaticUpdates)
    {
        if (!IsInstalled || _startupReady is not null)
        {
            return false;
        }

        if (automaticUpdates && UpdateFailure is null && File.Exists(PendingExecutable + ".json")
            && File.Exists(PendingExecutable))
        {
            try
            {
                var update = ReleaseUpdates.ReadStagedUpdate(PendingExecutable, CurrentVersion);
                if (!FailedPreviously(update))
                {
                    ReleaseUpdates.VerifyStagedUpdateAsync(PendingExecutable, update).GetAwaiter().GetResult();
                    ApplyUpdate(update, _signIn);
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or JsonException or Win32Exception or InvalidOperationException)
            {
                UpdateFailure = ex;
            }
        }
        ClearStagedUpdate();
        return false;
    }

    /// <summary>
    /// Signals successful startup and removes rollback files.
    /// </summary>
    internal void ConfirmStartup()
    {
        if (!IsInstalled)
        {
            return;
        }
        _startupReady?.Set();
        TryDelete(PreviousExecutable);
        TryDelete(RepairMarker);
        if (_startupReady is not null)
        {
            TryDelete(FailedUpdate);
            // The helper exits as soon as it receives the signal.
            _ = Task.Run(() =>
            {
                for (var attempt = 0; attempt < 20 && !TryDelete(UpdateHelperExecutable); attempt++)
                {
                    Thread.Sleep(100);
                }
            });
        }
    }

    /// <summary>
    /// Checks whether the supplied failure marker contains this update's digest.
    /// </summary>
    internal static bool FailedPreviously(ReleaseUpdate update, string marker) =>
        File.Exists(marker) && File.ReadAllText(marker) == Convert.ToHexString(update.Digest);

    /// <summary>
    /// Checks whether this installation already failed to apply the same update.
    /// </summary>
    internal static bool FailedPreviously(ReleaseUpdate update) => FailedPreviously(update, FailedUpdate);

    /// <summary>
    /// Rebuilds installation entries and restores sign-in startup when the repair marker requests it.
    /// </summary>
    private static void RepairRegistration()
    {
        RegisterInstallation();
        if (File.Exists(RepairMarker) && File.ReadAllText(RepairMarker) == "restore-startup")
        {
            NativeMethods.EnableRunOnStartup(InstalledExecutable);
        }
        File.Delete(RepairMarker);
    }

    /// <summary>
    /// Tries to claim the profile for startup or contact the running instance.
    /// </summary>
    private static FileStream? AcquireApplicationLock(string[] arguments)
    {
        if (arguments.Length != 0)
        {
            return TryAcquireLock(DataDirectory, InstallationLockTimeout);
        }

        var started = Stopwatch.GetTimestamp();
        var activation = GalleryActivation.ForCurrentProcess();
        while (true)
        {
            var applicationLock = TryAcquireLock(DataDirectory);
            if (applicationLock is not null)
            {
                return applicationLock;
            }
            if (Stopwatch.GetElapsedTime(started) >= InstallationLockTimeout || activation.TryRequest(100))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Records the update digest before starting the helper so failures can be recognized.
    /// </summary>
    internal static void BeginUpdate(ReleaseUpdate update, string marker, Action<string> startHelper)
    {
        // ConfirmStartup removes the marker only after the new version is running.
        var digest = Convert.ToHexString(update.Digest);
        File.WriteAllText(marker, digest);
        startHelper(digest);
    }

    /// <summary>
    /// Hands the staged update to a helper that can replace the running executable.
    /// </summary>
    public void ApplyUpdate(ReleaseUpdate update, bool signIn = false)
    {
        BeginUpdate(update, FailedUpdate, digest =>
            StartHelper(UpdateHelperExecutable, handoff =>
            {
                var startInfo = CreateStartInfo(UpdateHelperExecutable);
                startInfo.ArgumentList.Add(UpdateArgument);
                startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
                startInfo.ArgumentList.Add(handoff);
                startInfo.ArgumentList.Add(digest);
                if (signIn)
                {
                    startInfo.ArgumentList.Add(NativeMethods.SignInArgument);
                }
                return startInfo;
            }));
    }

    /// <summary>
    /// Releases the startup signal and the lock on the active profile.
    /// </summary>
    public void Dispose()
    {
        _startupReady?.Dispose();
        _applicationLock?.Dispose();
    }

    /// <summary>
    /// Reads the major, minor, and build numbers from an executable.
    /// </summary>
    public static Version ReadVersion(string executable)
    {
        var metadata = FileVersionInfo.GetVersionInfo(executable);
        return new Version(metadata.FileMajorPart, metadata.FileMinorPart, metadata.FileBuildPart);
    }

    /// <summary>
    /// Confirms the requested installation and launches the installed copy.
    /// </summary>
    private static void InstallFromDownload()
    {
        var installed = File.Exists(InstalledExecutable) ? ReadVersion(InstalledExecutable) : null;
        bool? startupChoice = null;
        if (installed is null && !File.Exists(UserSettingsPath))
        {
            var install = new Forms.TaskDialogButton("&Install");
            var cancel = Forms.TaskDialogButton.Cancel;
            var startup = new Forms.TaskDialogVerificationCheckBox("&Start when I sign in") { Checked = true };
            var page = new Forms.TaskDialogPage
            {
                Caption = ProductName,
                Heading = $"Install {ProductName} {CurrentVersion} for your Windows account?",
                Text = "Dayward Gallery installs updates and restarts automatically. "
                    + "You can turn this off in Settings.",
                Verification = startup,
                AllowCancel = true,
                DefaultButton = cancel
            };
            page.Buttons.Add(install);
            page.Buttons.Add(cancel);
            if (Forms.TaskDialog.ShowDialog(page) != install)
            {
                return;
            }
            startupChoice = startup.Checked;
        }
        else
        {
            if (installed is not null && CurrentVersion <= installed
                && GalleryActivation.ForCurrentProcess().TryRequest(300))
            {
                return;
            }
            var message = installed switch
            {
                null => $"Reinstall {ProductName} {CurrentVersion} using your saved settings?",
                _ when CurrentVersion > installed => $"Update {ProductName} from {installed} to {CurrentVersion}?",
                _ => $"{ProductName} {installed} is already installed. Open it now?"
            };
            if (!Confirm(message))
            {
                return;
            }
        }

        using var installLock = AcquireLock();
        Directory.CreateDirectory(InstallDirectory);
        if (!File.Exists(InstalledExecutable) || CurrentVersion > ReadVersion(InstalledExecutable))
        {
            ClearUpdateFiles();
            try
            {
                File.Copy(ProcessPath, PendingExecutable, overwrite: true);
                InstallPendingExecutable(installLock, startupChoice: startupChoice);
            }
            finally
            {
                TryDelete(PendingExecutable);
            }
        }
        else
        {
            RepairRegistration();
            using var child = StartChild();
        }
    }

    /// <summary>
    /// Builds the session event name for a maintenance request.
    /// </summary>
    private static string HandoffEventName(string handoff) => $@"Local\DaywardGallery-maintenance-{handoff}";

    /// <summary>
    /// Signals helper readiness and waits for the parent to confirm the request.
    /// </summary>
    internal static bool ConfirmHandoff(string handoff)
    {
        var eventName = HandoffEventName(handoff);
        try
        {
            using var ready = EventWaitHandle.OpenExisting(eventName);
            using var proceed = EventWaitHandle.OpenExisting(eventName + "-confirmed");
            ready.Set();
            return proceed.WaitOne(TimeSpan.FromSeconds(30));
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The parent already abandoned this request.
            return false;
        }
    }

    /// <summary>
    /// Launches a temporary helper to remove the installed copy after exit.
    /// </summary>
    internal static void StartUninstall()
    {
        if (!IsInstalled)
        {
            throw new InvalidOperationException("Only the installed copy can start uninstall.");
        }

        // The Windows command processor waits for the helper so it can remove the helper after it exits.
        // The working directory carries the path. The only variable arguments are a PID and a hex GUID.
        StartHelper(MaintenanceExecutable, handoff => new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /v:off /c start \"\" /wait .\\{MaintenanceFileName} {UninstallArgument} {Environment.ProcessId} {handoff}"
                + $" & del /q {MaintenanceFileName}",
            WorkingDirectory = InstallDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    /// <summary>
    /// Starts a copy of the executable and confirms the handoff once it signals readiness.
    /// </summary>
    private static void StartHelper(string executable, Func<string, ProcessStartInfo> command)
    {
        var handoff = Guid.NewGuid().ToString("N");
        var eventName = HandoffEventName(handoff);
        using var proceed = new EventWaitHandle(false, EventResetMode.ManualReset, eventName + "-confirmed");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        try
        {
            File.Copy(ProcessPath, executable, overwrite: true);
            using var process = Process.Start(command(handoff))
                ?? throw new InvalidOperationException("Windows could not start the maintenance helper.");
            var elapsed = Stopwatch.StartNew();
            while (!ready.WaitOne(100))
            {
                if (process.HasExited || elapsed.Elapsed >= TimeSpan.FromSeconds(30))
                {
                    throw new InvalidOperationException($"Could not start maintenance. {ProductName} is still installed.");
                }
            }
            proceed.Set();
        }
        catch
        {
            TryDelete(executable);
            throw;
        }
    }

    /// <summary>
    /// Finishes the pending upgrade after the original process exits.
    /// </summary>
    private static void CompleteUpdate(string[] arguments)
    {
        if (arguments is not [UpdateArgument, var parentId, var handoff, var digest, ..]
            || !Guid.TryParseExact(handoff, "N", out _))
        {
            throw new InvalidOperationException("The update command is invalid.");
        }
        if (!ConfirmHandoff(handoff))
        {
            return;
        }

        WaitForExit(parentId);
        using var installLock = AcquireLock();
        var signIn = arguments is [_, _, _, _, NativeMethods.SignInArgument];
        try
        {
            var update = ReleaseUpdates.ReadStagedUpdate(PendingExecutable, CurrentVersion);
            if (ReadVersion(InstalledExecutable) != CurrentVersion || Convert.ToHexString(update.Digest) != digest)
            {
                throw new InvalidOperationException("The update cannot be applied to this installation.");
            }

            ReleaseUpdates.VerifyStagedUpdateAsync(PendingExecutable, update).GetAwaiter().GetResult();
            File.Delete(PendingExecutable + ".json");
            InstallPendingExecutable(installLock, signIn);
        }
        catch
        {
            ClearStagedUpdate();
            if (File.Exists(InstalledExecutable) && ReadVersion(InstalledExecutable) == CurrentVersion)
            {
                using var child = StartChild(FinishUpdateArgument, Environment.ProcessId.ToString(), signIn);
                return;
            }
            throw;
        }
    }

    /// <summary>
    /// Waits for the specified process to exit if it is still running.
    /// </summary>
    private static void WaitForExit(string processIdText)
    {
        if (!int.TryParse(processIdText, out var processId) || processId <= 0 || processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("The installation process ID is invalid.");
        }

        Process parent;
        try
        {
            parent = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return;
        }

        using (parent)
        {
            if (!parent.WaitForExit(30000))
            {
                throw new InvalidOperationException($"{ProductName} is still running. Exit it and try again.");
            }
        }
    }

    /// <summary>
    /// Builds the event name used by a newly installed process to confirm startup.
    /// </summary>
    private static string StartupEventName(string token) => $@"Local\DaywardGallery-startup-{token}";

    /// <summary>
    /// Opens the gate that excludes competing launches during a startup handoff.
    /// </summary>
    private static FileStream OpenStartupGate(string directory) =>
        new(Path.Combine(directory, "startup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    /// <summary>
    /// Replaces the installed executable and waits for the new copy to confirm startup.
    /// </summary>
    private static void InstallPendingExecutable(FileStream installLock, bool signIn = false, bool? startupChoice = null)
    {
        // Keep other launches out while the child takes over the application lock.
        using var gate = OpenStartupGate(DataDirectory);
        byte[]? savedChoice = null;
        File.WriteAllText(RepairMarker, "install");
        ReplaceExecutable(PendingExecutable, InstalledExecutable, PreviousExecutable, RegisterInstallation,
            StartAndWait, UndoFirstInstall);

        // Launches the installed copy and waits for its startup signal.
        void StartAndWait()
        {
            if (startupChoice is bool runOnStartup && !File.Exists(UserSettingsPath))
            {
                SettingService.SaveStartupChoice(UserSettingsPath, runOnStartup);
                savedChoice = File.ReadAllBytes(UserSettingsPath);
            }

            var token = Guid.NewGuid().ToString("N");
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, StartupEventName(token));
            using var child = StartChild(ConfirmInstallArgument, token, signIn);
            installLock.Dispose();
            while (!ready.WaitOne(100))
            {
                if (child.HasExited && !ready.WaitOne(0))
                {
                    throw new InvalidOperationException($"{ProductName} could not finish startup.");
                }
            }
        }

        // Removes registration left by an unsuccessful first installation.
        void UndoFirstInstall()
        {
            NativeMethods.DisableRunOnStartup(InstalledExecutable);
            UnregisterInstallation();
            if (savedChoice is not null && File.Exists(UserSettingsPath)
                && savedChoice.AsSpan().SequenceEqual(File.ReadAllBytes(UserSettingsPath)))
            {
                File.Delete(UserSettingsPath);
            }
            TryDelete(RepairMarker);
        }
    }

    /// <summary>
    /// Registers and launches the replacement, rolling back if either step fails.
    /// </summary>
    internal static void ReplaceExecutable(string pending, string installed, string previous,
        Action register, Action start, Action unregister)
    {
        var replacing = File.Exists(installed);
        if (replacing)
        {
            File.Copy(installed, previous, overwrite: true);
            using var backup = File.OpenWrite(previous);
            backup.Flush(flushToDisk: true);
        }

        File.Move(pending, installed, overwrite: replacing);
        try
        {
            register();
            start();
        }
        catch
        {
            if (replacing)
            {
                RetryRollback(() => File.Move(previous, installed, overwrite: true));
                register();
            }
            else
            {
                RetryRollback(() => File.Delete(installed));
                unregister();
            }

            throw;
        }
    }

    /// <summary>
    /// Retries file recovery while Windows still holds the executable.
    /// </summary>
    private static void RetryRollback(Action restoreFile)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                restoreFile();
                return;
            }
            catch (Exception ex) when (attempt < 20 && (ex is IOException or UnauthorizedAccessException)
                && (ex.HResult & 0xFFFF) is 5 or 32 or 33)
            {
                // Windows can hold the executable briefly after a failed launch.
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>
    /// Starts the installed application with optional maintenance or sign-in arguments.
    /// </summary>
    private static Process StartChild(string? command = null, string? argument = null, bool signIn = false)
    {
        var startInfo = CreateStartInfo(InstalledExecutable);
        if (command is not null && argument is not null)
        {
            startInfo.ArgumentList.Add(command);
            startInfo.ArgumentList.Add(argument);
        }
        if (command == FinishUpdateArgument)
        {
            startInfo.ArgumentList.Add("--update-failed");
        }
        if (signIn)
        {
            startInfo.ArgumentList.Add(NativeMethods.SignInArgument);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Windows could not start {ProductName}.");
    }

    /// <summary>
    /// Prepares a launch using the installation's working directory.
    /// </summary>
    private static ProcessStartInfo CreateStartInfo(string executable) => new()
    {
        FileName = executable,
        WorkingDirectory = InstallDirectory,
        UseShellExecute = false
    };

    /// <summary>
    /// Attempts to remove a file and treats an absent file as success.
    /// </summary>
    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes maintenance helpers and staged files unless a helper is still busy.
    /// </summary>
    private static void ClearUpdateFiles()
    {
        if (!TryDelete(UpdateHelperExecutable) || !TryDelete(MaintenanceExecutable))
        {
            throw new InvalidOperationException($"{ProductName} is finishing an update. Try again shortly.");
        }

        ClearStagedUpdate();
    }

    /// <summary>
    /// Discards the pending update, its manifest, and incomplete downloads.
    /// </summary>
    internal static void ClearStagedUpdate()
    {
        TryDelete(PendingExecutable + ".json");
        TryDelete(PendingExecutable + ".json.tmp");
        TryDelete(PendingExecutable + ".download");
        TryDelete(PendingExecutable);
    }

    /// <summary>
    /// Clears pending updates and removes the installed application.
    /// </summary>
    private static void Uninstall()
    {
        ClearStagedUpdate();
        File.Delete(FailedUpdate);
        File.Delete(PreviousExecutable);
        File.Delete(UpdateHelperExecutable);
        var startup = HasStartupRegistration();
        RemoveInstallation(InstalledExecutable, RepairMarker,
            () =>
            {
                NativeMethods.DisableRunOnStartup(InstalledExecutable);
                UnregisterInstallation();
            },
            () =>
            {
                if (startup)
                {
                    NativeMethods.EnableRunOnStartup(InstalledExecutable);
                }
                RegisterInstallation();
            }, startup);
        WindowsNotifications.Unregister();
    }

    /// <summary>
    /// Unregisters the application before deleting it and restores registration on failure.
    /// </summary>
    internal static void RemoveInstallation(string installed, string marker, Action unregister, Action restore,
        bool startup = false)
    {
        File.WriteAllText(marker, startup ? "restore-startup" : "uninstall");
        try
        {
            unregister();
            RetryRollback(() => File.Delete(installed));
        }
        catch
        {
            restore();
            TryDelete(marker);
            throw;
        }
        TryDelete(marker);
    }

    /// <summary>
    /// Creates the Start menu shortcut and Windows uninstall entry.
    /// </summary>
    private static void RegisterInstallation()
    {
        var metadata = FileVersionInfo.GetVersionInfo(InstalledExecutable);
        var version = new Version(metadata.FileMajorPart, metadata.FileMinorPart, metadata.FileBuildPart);
        Directory.CreateDirectory(ProgramsDirectory);
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)
            ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Could not start Windows Script Host.");
        try
        {
            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            try
            {
                shortcut.TargetPath = InstalledExecutable;
                shortcut.WorkingDirectory = InstallDirectory;
                shortcut.Save();
            }
            finally
            {
                Marshal.FinalReleaseComObject(shortcut);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayVersion", version.ToString());
        key.SetValue("Publisher", "Ali Torabi");
        key.SetValue("InstallLocation", InstallDirectory);
        key.SetValue("DisplayIcon", InstalledExecutable);
        key.SetValue("UninstallString", $"\"{InstalledExecutable}\" {UninstallArgument}");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
        key.SetValue("DisplayName", ProductName);
    }

    /// <summary>
    /// Removes the application's Windows registrations and shortcut.
    /// </summary>
    private static void UnregisterInstallation()
    {
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        File.Delete(ShortcutPath);
    }

    /// <summary>
    /// Claims the profile lock for maintenance or fails if it remains busy.
    /// </summary>
    private static FileStream AcquireLock() => TryAcquireLock(DataDirectory, InstallationLockTimeout)
        ?? throw new InvalidOperationException($"{ProductName} is running. Right-click its icon in the system tray, "
            + $"choose Exit {ProductName}, then try again.");

    /// <summary>
    /// Attempts to lock the data folder within the specified timeout.
    /// </summary>
    internal static FileStream? TryAcquireLock(string dataDirectory, TimeSpan timeout = default, bool handoff = false)
    {
        Directory.CreateDirectory(dataDirectory);
        // The app and its maintenance helpers share this lock.
        var lockPath = Path.Combine(dataDirectory, "installation.lock");
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                var instance = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                try
                {
                    using var gate = handoff ? null : OpenStartupGate(dataDirectory);
                    return instance;
                }
                catch
                {
                    instance.Dispose();
                    throw;
                }
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                if (Stopwatch.GetElapsedTime(started) >= timeout)
                {
                    return null;
                }

                Thread.Sleep(100);
            }
        }
    }

    /// <summary>
    /// Recognizes Windows sharing and lock violations.
    /// </summary>
    private static bool IsSharingViolation(IOException exception) => (exception.HResult & 0xFFFF) is 32 or 33;

    /// <summary>
    /// Compares the current executable path with the specified path.
    /// </summary>
    private static bool IsRunningFrom(string executable) =>
        string.Equals(ProcessPath, executable, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Asks the user to confirm an installation action.
    /// </summary>
    private static bool Confirm(string message) =>
        Forms.MessageBox.Show(message, ProductName, Forms.MessageBoxButtons.YesNo, Forms.MessageBoxIcon.Question,
            Forms.MessageBoxDefaultButton.Button2) == Forms.DialogResult.Yes;
}
