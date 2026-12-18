# Development

## Project goals

- Give Windows users a simple way to browse local photos and daily Bing wallpapers, set a
  desktop background, and choose a folder for a slideshow.
- Demonstrate WPF and MVVM in a working app. Keep each feature easy to trace from its XAML
  binding to the view model and the service that does the work.
- Preserve existing features when simplifying the code. Use the automated tests and
  [Windows smoke checks](smoke-checks.md) to verify behavior.

## Build and run

Build on Windows with the [.NET 10 SDK][dotnet-10], which the GitHub workflows also use.
Debug and Release builds target Windows x64 and include the .NET 10 Desktop Runtime.
The publish step bundles the app and runtime into one executable.

```powershell
dotnet build .\DaywardGallery.slnx
dotnet run --project .\src\DaywardGallery.csproj
```

[Program.Main](../src/Program.cs) handles installation commands and calls
[StartupExtensions](../src/Infrastructure/StartupExtensions.cs) to configure Serilog and register services.
Startup loads settings, migrates SQLite, and applies the sign-in choice before WPF starts.
[App](../src/App.xaml.cs) manages the windows and tray.

The **DaywardGallery** launch profile runs **Dayward Gallery Dev** in Debug and Release.
Without an environment setting, a source build runs **Dayward Gallery** and shares the
installed app's settings, database, logs, and instance lock. It does not install itself.
Only the published single-file executable can install the app. Each data folder allows one running instance.
Launching the executable again without arguments asks that instance to show the gallery.
An automatic launch at sign-in leaves the gallery hidden.

`NotificationService` sends confirmations to the active gallery as in-app toasts. When the
gallery is inactive, minimized, or hidden, it sends them through `TrayIcon` to Windows.
Manual refresh confirmations use the same text in both places. The active gallery shows
warnings and empty-folder results inline and stays quiet during scheduled checks.
The gallery tracks Bing warnings separately from the latest refresh error. A local scan,
a folder error, or a paused check leaves the Bing warning suppressed. A successful Bing
check or a folder change resets it. New downloads and manual results still get feedback.
When Settings is active and the update button is in view, update results appear inline
without a duplicate Windows notification.

The Windows target framework exposes `Windows.UI.Notifications` without a separate app runtime.
On the first background notification, the app registers its name, icon, and URI protocol under
`HKCU\Software\Classes`. A click launches the executable without forwarding URI data.
Development launches use `--open-dev-gallery` to select the development profile before activation.
Each development data folder has its own notification identity and protocol. This lets Debug
and Release builds open the correct gallery when both run at the same time.
Source builds remove their separate notification registrations and history on exit.
Installed builds keep them until uninstall. Windows controls banner visibility.

| App | App data folder | Default wallpaper folder |
| --- | --- | --- |
| Dayward Gallery | `%LOCALAPPDATA%\DaywardGallery` | `%USERPROFILE%\Pictures\DaywardGallery` |
| Dayward Gallery Dev (Debug) | `DaywardGallery.Dev` beside `DaywardGallery.exe` | `%USERPROFILE%\Pictures\DaywardGallery.Dev` |
| Dayward Gallery Dev (Release) | `%LOCALAPPDATA%\DaywardGallery.Dev` | `%USERPROFILE%\Pictures\DaywardGallery.Dev` |

The development profile's Debug data folder is `src\bin\Debug\DaywardGallery.Dev`.
To reuse earlier settings, copy `appsettings.json` from the previous `DaywardGallery.Dev`
folder under `net10.0-windows` or `%LOCALAPPDATA%` before the first launch.

Earlier development builds used `%USERPROFILE%\Pictures\DaywardGallery Dev`.
The app leaves those photos in place. If you have no saved folder choice, select the
old folder in **Settings** to keep using it.

Use a test Windows profile to verify sign-in, installation, and changes to the desktop wallpaper.
[Windows smoke checks](smoke-checks.md)

## Follow a WPF command

1. In [App.xaml.cs](../src/App.xaml.cs), find `ShowWallpaperSetup`. It creates a new view model
   each time a new Settings window opens. The gallery keeps one view model while it runs.
2. [WallpaperSetupWindow](../src/Presentation/Settings/WallpaperSetupWindow.xaml.cs) sets its `DataContext`
   to the view model. The [XAML](../src/Presentation/Settings/WallpaperSetupWindow.xaml) binds the folder
   field to `WallpaperFolder` and the Save button to `SaveCommand`.
3. [WallpaperSetupViewModel](../src/Presentation/Settings/WallpaperSetupViewModel.cs) keeps the text as typed.
   For an edited path, `FolderSetting` trims surrounding whitespace and removes a pair of double
   quotes from File Explorer. `HasFolder` disables **Save**, **Open folder**, **Copy folder path**, and
   **Open Windows Background settings** if the result is blank. **Save** also requires an edit
   or a sign-in retry. Reversing all edits disables Save unless a retry is pending.
4. On **Save**, the view model validates a new folder and creates it if necessary. It passes
   changed preferences to [ISettingService.SaveData](../src/Services/Settings/ISettingService.cs). If the folder
   or the automatic Bing download preference changes, the callback in `ShowWallpaperSetup`
   starts a gallery refresh.
5. The window shows `FolderError` below the path and `Status` above **Save** and **Cancel**.
   After a successful save, the window handles `CloseRequested` and closes.

## Automated tests

Run the MSTest suite from the repository root on Windows.

```powershell
dotnet test .\DaywardGallery.slnx
```

To run the same Release build and tests as GitHub Actions, use
[`Test-Solution.ps1`](../scripts/Test-Solution.ps1) from PowerShell.
The script builds once and runs the tests against that output. For Debug, add `-Configuration Debug`.

```powershell
.\scripts\Test-Solution.ps1
```

After package restore, the tests run offline with temporary settings files and SQLite databases.
Mirror the source folder under `tests/`. Name each test file `<SourceFile>Tests.cs`, for example
`tests/Services/Settings/SettingServiceTests.cs`. Use the matching namespace, such as
`DaywardGallery.Tests.Services.Settings`. Keep shared test helpers in `tests/Infrastructure/`.

- Wallpaper tests cover Bing checks, downloads, index changes, paging, selection, and file actions.
  [WallpaperImageTests](../tests/Presentation/Gallery/WallpaperImageTests.cs) checks thumbnail size,
  frozen bitmaps, file access after decoding, and missing or damaged files.
- [StartupExtensionsTests](../tests/Infrastructure/StartupExtensionsTests.cs) covers environment
  selection and logging. [SettingServiceTests](../tests/Services/Settings/SettingServiceTests.cs)
  covers defaults, overrides, and recovery after a failed load or save.
  [WallpaperSetupViewModelTests](../tests/Presentation/Settings/WallpaperSetupViewModelTests.cs)
  covers folder input, validation, copying, and saving.
- [TrayMenuTests](../tests/Presentation/Tray/TrayMenuTests.cs) checks the **Exit** row height and
  the size and alignment of its icon at five display scales from 100% to 200%.
- Update and installer tests cover release selection, download verification, and rollback.

Use the [manual smoke checks](smoke-checks.md) for tray interaction, WPF bindings, registry and
shortcut changes, the desktop wallpaper, and the installed update process.

## Visual Studio Code

1. Open the repository folder in VS Code on Windows. Install the recommended **C#** extension
   from Microsoft.
2. Press **Ctrl+Shift+B** to build the app and tests in Debug mode with full code analysis.
3. Set a breakpoint in `Program.Main`. In **Run and Debug**, select **Debug DaywardGallery** and
   press **F5**. VS Code builds the solution and uses the **DaywardGallery** profile in
   [launchSettings.json](../src/Properties/launchSettings.json), the same profile as `dotnet run`.

Run `.\scripts\Test-Solution.ps1` in the PowerShell terminal for the Release build and tests.
Run `dotnet --version` to check which SDK the terminal uses. The **Build DaywardGallery**
task passes `--disable-build-servers` and `-maxcpucount:1` to MSBuild.

If the build reports that `DaywardGallery.exe` or `DaywardGallery.dll` is in use, stop the
debugger with **Shift+F5** or choose **Exit** from the **Dayward Gallery Dev** tray menu.
Closing the gallery window keeps the app running.

### Hot Reload

For C# Hot Reload during F5 debugging, install **C# Dev Kit**. In VS Code **User Settings**,
enable `csharp.experimental.debug.hotReload`. This machine setting defaults to off.
With `csharp.debug.hotReloadOnSave` enabled, save a change inside a method and run that
method again. Check **Output** > **.NET Hot Reload** for diagnostics.

To run without the debugger, select **Tasks: Run Task** > **Watch DaywardGallery**.
Stop any previous app session first. Save a supported C# edit to apply it.
The task also watches WPF XAML files. Use **Ctrl+R** in the task terminal to rebuild and
restart if a change does not appear. Use **Ctrl+C** to stop the task.

To debug the running app, select **Attach to DaywardGallery** and pick the development
`DaywardGallery.exe` process. Attach again after a restart.

## Color palette

These sRGB colors come from the 256 × 256 image in [logo.ico](../src/Resources/logo.ico).

| Color | Hex | Use |
| --- | --- | --- |
| Sky blue | `#005CF8` | Sky and left edge of the action button |
| Ridge teal | `#03788A` | Distant hill and right edge of the action button |
| Deep blue | `#00119F` | Foreground hill |
| Turquoise | `#0DE4DF` | Photo behind the landscape |
| Sunrise orange | `#FA8144` | Top of the sun |
| Sunlight gold | `#FBCF31` | Center of the sun |

**Set as wallpaper** and the Settings **Save** button share the
`DaywardActionBrush` gradient in [ApplicationStyles.xaml](../src/Presentation/Styles/ApplicationStyles.xaml).
White text has at least 5:1 contrast across the gradient.
The selected row uses the same gradient for its vertical marker.
Keep the area around photos neutral.

`ThemeMode="System"` in [App.xaml](../src/App.xaml) lets WPF follow the Windows app mode.
[TrayIcon](../src/Infrastructure/Windows/TrayIcon.cs) keeps one icon until exit. It shows
the app name and `AppMenuCommands.Status` in the tooltip, up to 127 characters. Changes to
power or network settings alone do not refresh the tooltip.

`TrayIcon` creates a new menu each time it opens
because a closed tray menu has no parent window to refresh its theme resources.
`App.xaml` loads `ApplicationStyles.xaml` for the whole app. Its `DaywardActionButton` style
uses the gradient outside contrast themes. Each window and the tray menu load
[WindowStyles.xaml](../src/Presentation/Styles/WindowStyles.xaml) for text and icons. Use Fluent colors for hover,
pressed, and disabled states and for contrast themes.

## Window layout

The app saves each window's normal size, position, and maximized state in `window-layout.json`
in the active app data folder. It saves the gallery when you hide it or exit. It saves Settings
and About when you close them. These changes are independent of **Save** and **Cancel**.

Positions use WPF units relative to the monitor's work area. On startup, the app fits the window
to that area. If the saved monitor is missing, it centers the window on the screen with the pointer.
To reset the layout, exit the app and rename `window-layout.json`.

The [gallery window](../src/Presentation/Gallery/MainWindow.xaml.cs) stacks the list above the preview
when the window is narrow or tall enough to show two full rows above the preview. If the
stack has less than 376 device-independent units of height after the refresh warning, the
gallery shows one pane at a time. Keep the list arranged with `Visibility.Hidden` to preserve
its scroll position. The refresh warning and recovery actions stay outside both panes.
The gallery uses a minimum target size of 40 × 40 WPF units for the library toolbar,
Show in folder and Photo source. The Refresh tooltip and screen reader help text
show current activity and history. In the stacked layout, brief messages replace the heading.
The search icon opens the source filter. The arrow beside a Bing title opens **Photo source**.
Keep access keys and accessible names on icon buttons.
Use `ScrollableText` for read-only captions and messages that need keyboard focus only when
the text overflows.

## Application settings

The build embeds only `src/appsettings.json` and `src/appsettings.Development.json`
as settings files. The first file supplies defaults for application settings and Serilog.
The local launch profile sets `DOTNET_ENVIRONMENT=Development`. This selects separate
data paths and applies development defaults over the base defaults.
If the variable is missing or blank, the environment defaults to Production.
Source builds accept Development and Production, ignoring case and surrounding spaces.
Other values stop startup before the app locks a data folder.
The published single-file app ignores this variable and uses the production paths and base defaults.

`Program.Main` calls [StartupExtensions.CreateConfiguration](../src/Infrastructure/StartupExtensions.cs)
once and passes the same configuration to Serilog and service registration. `AddSettings` calls
`GetApplicationDefaults` to bind the `ApplicationSettings` section and expand variables in `BasePath`.
User settings cannot change Serilog.

When startup first requests `ApplicationSettings`, the service container calls
[SettingService.Load](../src/Services/Settings/SettingService.cs). It reads the user's JSON overrides
and fills missing keys from the defaults. If loading fails, **Retry** reads the file again.
After a successful load, the app shares one settings instance. `GetDefaults()` returns a separate
copy so resetting the Settings draft leaves the active preferences intact until the user saves.

Each save reads the latest file first. The installer updates only `RunOnStartup`.

The user file, `appsettings.json` in the active app data folder, is separate from the embedded
files. Saving removes values that match the active defaults and preserves unknown keys.
Installed copies always save `RunOnStartup` so the Windows startup entry cannot override a saved choice.

**Reset to defaults** is available when the draft folder, sign-in choice, automatic Bing downloads
or automatic updates differ from the embedded defaults. Reset changes only these four fields in
the draft. **Cancel** discards the draft. **Save** applies it and omits the default folder override.
Reset preserves `InitialLoadingImageCount`, unrelated JSON entries and photos.

Restart after editing the file by hand. If startup reports a settings error, select **Open settings folder**. Repair
the file or move it to use the defaults, then select **Retry**.

Use JSON booleans and integers without quotes. Use unique property names in each JSON object.
You can omit `ApplicationSettings` to use the defaults. If present, it must be a JSON object.
Startup reports a settings error if a value has the wrong JSON type.

- `BasePath` accepts a full folder path and expands Windows environment variables.
- `RunOnStartup` controls the installed app's **Start when I sign in** option. It is on by default
  for new installs. Users can clear it during installation or later in **Settings…**.
  Upgrades keep the saved choice or use the existing Windows startup entry when the settings file
  has no choice saved.
- `AutomaticBingDownloads` defaults to true in both configurations and for existing files
  that omit it. Saving a change triggers a gallery scan.
- `AutomaticUpdates` defaults to true in the base settings and false in the development settings.
  Clearing **Automatically update Dayward Gallery** in Settings cancels a background
  download on save. A manual check still installs an available update and restarts the app.
- `InitialLoadingImageCount` defaults to 10 for missing or non-positive values. The app
  caps this setting at 100 and can load more rows to fill the window or keep the selection.

## Gallery scans and image loading

The gallery scans the selected folder on startup and after folder changes. It also scans every
five minutes unless Windows Energy Saver is on.
Select **Refresh** in the gallery or tray, or press **F5** or **Alt+R**. Each action
scans local files and then checks Bing once. The scan lists JPEG,
PNG, and BMP files directly in the folder. Settings and the empty gallery explain this
limit and that changing folders leaves existing photos in place.
The retry command, label and empty gallery hint use the same refresh mode. A Bing failure
with automatic downloads on offers **Retry Bing**. All other failures offer **Retry folder scan**.
On startup, the gallery can show the selected
folder's SQLite index while the first scan runs.

[WallpaperLibrary](../src/Services/Wallpapers/WallpaperLibrary.cs) reads index rows without EF Core
change tracking. It adds new paths and updates modification times in place, keeping each
edited photo's ID. It removes missing paths and rows from other folders only after it reads
the entire folder. A failed or canceled scan preserves the previous index.

[MainViewModel](../src/Presentation/Gallery/MainViewModel.cs) keeps the full list in modification order,
newest first. Before paging, the gallery filters by source and searches filenames and Bing
titles with `OrdinalIgnoreCase`. Bing requires `ImageInfo.BingDetails`. The library checks
the file path, modification time and length and reads the saved archive entry. Photos
without matching, readable details appear under Local regardless of filename.
The header counts all matches. Folder status uses the full index count.
Refresh reapplies both filters, including after credit updates. Changing folders or emptying
the folder resets the source to All and clears the search.
The bound list adds up to 10 rows as you
approach its end. Typing in the list searches the loaded rows by `ImageInfo.DisplayName`.
Refresh keeps the selected path in the same folder. If it disappears, the gallery selects the
same row or the new last row. The window keeps the top row stable when it adds a page.

`ImageInfo.DisplayDate` uses the Bing publication date when available and the local file
modification date otherwise. [PhotoDateConverter](../src/Presentation/Gallery/PhotoDateConverter.cs)
shows **Today**, **Yesterday** or the local short date in the list. The gallery updates
the current date when it becomes visible and on each one-second file check. The preview
and the accessible name of each row use the long date.

The gallery centers the preview with `Stretch="UniformToFill"`. The viewport clips
overflow at its rounded edges. **Set as wallpaper** uses the original file.

[WallpaperImage](../src/Presentation/Gallery/WallpaperImage.cs) decodes images off the UI thread.
One full-size preview and two 152-pixel-wide thumbnails can decode at the same time.
The preview uses the decoded bitmap dimensions and the length of the same file stream.
It formats the size with the current culture and decimal units (1 kB = 1,000 bytes).
The details clear when the preview reloads and appear only after a successful decode.
The control loads each bitmap into memory, freezes it for use on the UI thread, and closes
the file. It ignores results from earlier requests when the selection changes, WPF reuses
a row, or the gallery hides. Only the full-size preview can enable **Set as wallpaper**.

The view reports the load state to `MainViewModel`, which ignores results for an old selection.
If decoding fails, **Retry preview** reads the file again without checking Bing.
Selection starts the preview without waiting for a file check. While visible, the gallery
checks the selected file on a worker thread once per second. It skips ticks while a check
is pending and ignores results after selection changes, hide or shutdown. **Show in folder**
and **Set as wallpaper** each verify the file again before acting.

**Browse** checks the initial folder on a worker thread. If the user changes the path or
closes Settings during the check, the app discards the result and skips the dialog.

**Set as wallpaper** calls `SetDesktopWallpaper` with a null position to preserve the
Windows wallpaper position.

## Bing downloads

For automatic downloads or an explicit Bing check, `MainViewModel` scans the folder and calls
[IBingDownloaderService.CheckAsync](../src/Services/Wallpapers/IBingDownloaderService.cs).
[BingDownloaderService](../src/Services/Wallpapers/BingDownloaderService.cs) can return several
[BingDownloadResult](../src/Services/Wallpapers/BingDownloadResult.cs) flags together.
`Downloaded` or `MetadataUpdated` triggers a second scan. If `Failed` is also set, the gallery
shows the new photos or credits and offers **Retry Bing** when automatic downloads are on. See the offline retry test in
[MainViewModelTests](../tests/Presentation/Gallery/MainViewModelTests.cs).

The downloader uses the Windows region and preferred language. Its first check requests two
overlapping archive pages for up to 15 dates. The app keeps completed files if a download fails.
`bing-wallpaper.json` records the check time, archive status, and latest publication date from
the last completed check. It also tracks the Bing market and metadata backfill status.
`LastSuccessfulCheck` retains the last success across failed attempts. For older files, use
`CheckedAt` only if the attempt succeeded. Skipped and paused checks leave the time unchanged.
The gallery tracks the most recent local scan separately for the current folder and session.

With automatic downloads off, only **Refresh** in the gallery or tray can call the downloader.
A folder change during a one-time check starts a new scan under the saved preference.

With automatic downloads on, each automatic scan checks whether Bing is due. Successful checks are due after 12 hours and
failed checks after 15 minutes. A folder change makes the check due immediately.

Before each automatic archive or image request, the downloader checks Energy Saver and the
cost of the default Internet connection. It pauses if Energy Saver is on, the cost is metered,
unknown or pending, or Windows reports no network. If the cost API is unsupported or inaccessible,
the normal schedule applies. **Refresh** or **Retry Bing** bypasses the schedule and
Energy Saver. After the folder scan, `AppMenuCommands` checks the current network cost.
On metered connections, only **Check Bing** allows the downloader to run. The default
**Refresh folder only** and dismissal leave the Bing check state unchanged. The gallery
and tray disable **Refresh** while a scan runs.

A request in progress can finish. A pause keeps completed photos and credits and leaves
`bing-wallpaper.json` unchanged so the next scheduled scan can retry immediately.
The gallery shows the pause in the refresh footer without a warning or Retry button.
If the result also includes `Failed`, the failure message and Retry take priority.

The downloader reads the recent archive and stops when
it reaches the last completed publication date. It checks a second page if needed to fill a
longer gap. A failed check keeps the previous date so a retry can fill any remaining gaps.

The downloader tries UHD first, then the standard JPEG if needed. It saves `Bing-yyyyMMdd.jpg`
with the publication date as its modification date and leaves any existing file with the same
name in place. A folder change keeps previously downloaded photos in their original folder.

SQLite stores each downloaded photo's complete archive entry with its requested market and the
URL of the saved JPEG. The gallery shows the title, caption, photo credit, and publication date.
**Photo source** contains the available Bing links and **Copy copyright text**.
This command copies the caption and credit as plain text. It is disabled if Bing omits the copyright text.

On upgrade or a change of folder or Bing market, the downloader checks both recent archive pages
for existing photos. It compares the bytes of an existing JPEG to the UHD or standard image before
saving a credit. The app keeps saved details across folder changes. A file with a different size
or modification time loses its displayed details until the downloader verifies it again.

## Wallpaper setup

Open **Settings** from the gallery or tray menu. **Open folder** opens the existing draft folder
in File Explorer without applying edits. **Windows slideshow** shows `FullFolderPath`, the same
path that **Copy folder path** uses. It expands environment variables and removes enclosing
quotes without checking the file system while the user types. Only **Copy folder path** writes
to the clipboard. Neither slideshow action creates a folder or applies edits.
The draft stays open even if Windows cannot open
the page. Select **Save** to create a new folder before choosing it for a slideshow.

**Save** lets you change preferences while the existing photo folder is offline. An unavailable
new folder or a settings file error keeps the draft open and the active settings in use.
If Windows rejects the startup choice after the app saves the file, the dialog reports the
partial save so you can retry. Only the installed app enables sign-in and update controls.

## Logging

Serilog writes `DaywardGallery_YYYYMMDD.log` to `%LOCALAPPDATA%\DaywardGallery\Logs` for the
Production environment. Both Debug and Release development builds use `%LOCALAPPDATA%\DaywardGallery.Dev\Logs`.
Serilog starts a new file each day or when the file reaches 100 MiB.
It keeps the seven most recent text logs. This limit excludes older `.jsonl` logs, which
remain in their original folders. Each entry includes the time, level, thread ID,
source and message. Only the startup message includes the environment (`Development`
or `Production`). Check for local paths before sharing a log.

The embedded `appsettings.json` sets the default level to `Information`.
The [development settings](#application-settings) enable `Debug` for app code.
Most Microsoft and System messages require `Warning` or higher.

Use `Information` to follow startup, gallery changes, Bing checks, settings saves, updates and exit.
`Debug` includes routine scans, skipped checks and download details. For individual Bing archive
entries, set `Serilog.MinimumLevel.Override.DaywardGallery.Services.Wallpapers.BingDownloaderService`
to `Verbose` in the embedded development settings and rebuild. Use the full class name as one
key under `Override`. Serilog writes these `Trace` events as `VRB`.

Check `Warning` for recoverable problems such as an unavailable Bing service. Check `Error`
for failed operations such as a gallery refresh or a settings save. Exceptions follow the message.

## SQLite migrations

Restore the repository's EF Core 10 `dotnet-ef` tool before adding a migration. Replace
`MigrationName` with a descriptive name. The project contains the EF Core context and the
design-time factory.

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add MigrationName --project .\src\DaywardGallery.csproj `
    --context ApplicationDbContext --output-dir Data/Migrations
```

Review the migration and snapshot in `src/Data/Migrations/`. Test the change with a fresh database
and a copy of an existing database.

## Windows release

Use the [release procedure](releasing.md) to select a version, write release notes, and tag or
publish a verified commit. See the [public release review](public-release.md) for the name and
icon, redistribution terms, and installer verification.

Set `<Version>` in `src/DaywardGallery.csproj` to a new three-part version. The release is a
self-contained executable for 64-bit Windows. The same executable installs the app and runs it from
`%LOCALAPPDATA%\Programs\DaywardGallery`.

### Installation and update handoff

With automatic updates enabled, the installed app checks GitHub at startup and every 12 hours.
The app retries a failed check or download after about an hour. Tray **Exit** prompts only
when Settings has unsaved edits. **Return to Settings** is the default. **Esc** also keeps
the draft and leaves background work running. Exit and uninstall share one confirmation
guard so a restart waits for the decision. Only a confirmed exit or uninstall cancels an
active download when edits are pending.

The app verifies the size, SHA-256 digest, and file version before it saves
`DaywardGallery.pending` and `DaywardGallery.pending.json` in the installation folder.
The app discards incomplete or invalid downloads on startup.

After a manual or automatic download, the app checks the manifest against the release metadata
and verifies the file again. If Settings has unsaved changes or the folder picker is open,
the app waits for Settings to close and repeats verification. If the app exits before the
restart, the next launch can apply a verified download when automatic updates are on.
The app records the release digest before it starts `DaywardGallery-update.exe`. If it cannot
save the digest, the app stays open. It waits for the helper to confirm startup before it exits.
The helper waits for the app to exit, takes the installation lock, and checks the file against
the manifest and the digest from the parent. A hidden or minimized gallery restarts in the tray.

An ordinary launch that finds a running app asks that instance to show the gallery. The request
uses a same-user named pipe scoped to the Windows session and app data folder. A second sign-in
launch keeps the gallery quiet.

Installation and upgrades place the new executable with a same-directory rename. A second
lock excludes competing launches while the child takes the application lock. The installer
keeps a backup until the child loads settings, migrates SQLite, and creates the gallery and
tray icon. Keep support for `--confirm-install <token>` and the older `--finish-update <process-id>`
in future versions. A registration failure, a launch failure, or an exit before confirmation
triggers rollback. The updater reopens the previous version. After an update failure, the app
waits one hour before the next automatic check. Automatic checks and startup skip a recorded
digest until the user retries manually or a different release replaces it. Successful startup
of the new version clears the record.

### Uninstall from Windows

**Installed apps** and **Programs and Features** both run the registered executable with
`--uninstall`. If the app is running,
[GalleryActivation](../src/Infrastructure/Windows/GalleryActivation.cs) forwards the request
to [AppMenuCommands.UninstallAsync](../src/Presentation/AppMenuCommands.cs).
The tray menu has no uninstall action. With unsaved edits, the dialog offers **Return to Settings**.
A pending restart waits for the decision. Canceling the dialog keeps the update in progress.

After confirmation, the maintenance helper waits for the parent to exit. It removes the startup
entry, shortcut, and Installed apps entry before deleting the executable. It keeps app data and
photos. If removal fails, it restores registration. Windows uses `cmd.exe` to remove the helper
after it exits.

### Recovery

Installation and updates span files, the registry, and SQLite. A repair marker tells the next launch
to restore registration for the executable on disk after an interruption. If Start is missing,
run the installer again. Rollback covers the executable and registration. Keep database and
settings changes compatible with the previous release.

### Local publish

In VS Code, select **Tasks: Run Task** > **Publish DaywardGallery (Windows x64)**. This task and
GitHub Actions run [`Publish-Windows.ps1`](../scripts/Publish-Windows.ps1) to package the app and
verify the installer metadata. To run it from the repository root, use PowerShell.

```powershell
.\scripts\Publish-Windows.ps1
```

The publish settings in [DaywardGallery.csproj](../src/DaywardGallery.csproj) produce one
self-contained Windows x64 installer at `artifacts\windows\DaywardGallery.exe`.
Compression reduces download size but can increase packaging and startup time.
Release publishes use ReadyToRun to compile code ahead of time. This can reduce
startup work but increases publish time and can make the installer larger.
The SDK compiles assemblies separately and skips `Microsoft.Windows.SDK.NET.dll`
to limit installer size. The app still uses the .NET runtime and JIT compiler.
To compare builds, pass
`-p:PublishReadyToRun=false` to `dotnet publish` and use a separate output folder.

C# Dev Kit's solution publish command runs `dotnet publish .\DaywardGallery.slnx` directly.
It uses the same settings and skips the test project. Use the named VS Code task
to also check the installer metadata.

Run the published executable on a test Windows profile before you push the release tag. Follow the
[installation and update checks](smoke-checks.md#installed-app).

To check the installer before you create a tag, replace `vX.Y.Z` with the planned tag.
[`Test-Release.ps1`](../scripts/Test-Release.ps1) compares the tag with the project version.
With `-InstallerPath`, it also checks the metadata shown in File Explorer under **Properties > Details**.

```powershell
.\scripts\Test-Release.ps1 -Tag vX.Y.Z -InstallerPath .\artifacts\windows\DaywardGallery.exe
```

When you change a bundled dependency or the Windows runtime, check the published files against
the [third-party notices](../THIRD-PARTY-NOTICES.txt). The .NET runtime pack supplies its
`LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`. The app embeds the project license and the notices
so users can read them offline from **More > About Dayward Gallery…** in the tray menu.

### GitHub Actions

The [build workflow](../.github/workflows/build.yml) builds and tests pull requests to `main`
when they are opened, updated, or reopened. It also builds and tests every push to `main`, including merges.
Pushing a new `vMAJOR.MINOR.PATCH` tag starts the [release workflow](../.github/workflows/release.yml).
It builds, tests, and packages the tagged commit, then publishes the Windows installer on GitHub Releases.

The README and updater use `torabi-ali/DaywardGallery`. The publish job checks out the scripts
and release notes from the tagged commit. Only the
[`Publish-GitHubRelease.ps1`](../scripts/Publish-GitHubRelease.ps1) step receives `GH_TOKEN`.
It uses PowerShell 7.4 or later and the GitHub CLI. The local build and verification scripts
do not publish a release or require a token.

Builds can run in parallel. GitHub queues publication jobs in the `stable-release` group.
Each job fetches the full history and checks that the tag points to the checked-out commit
and that the commit is on `origin/main`. Before changing a release, the job compares the
three numeric version parts with all published stable tags. A newer stable release blocks
an older candidate, including a retry of an old draft. Drafts and prereleases do not count.
A retry can verify the same published version without setting it as latest again.

The tag run checks the version, builds the solution, runs the tests, and packages the same
Windows x64 executable as the local publish. It checks the published executable's product name,
company, description, copyright, file version, and product version against the project metadata.
The job uploads `DaywardGallery.exe`, reads the release back by ID, and checks that it has one
asset with the expected name, size, and SHA-256 digest. It then publishes the draft as the
latest stable release. On retry it reuses the release for that tag. If a public release and
draft share a tag, the job uses the public release. The job stops if it finds extra assets or
an installer that differs from the build artifact.

For a transient failure, rerun **Publish stable release** from the original run to reuse its
tested artifact. A rerun uses the workflow from the tagged commit. If the workflow needs a
code fix or the release cannot be edited, merge the fix and use a new patch version and tag.

### Verify the release

In a test repository with Actions enabled, open a pull request to `main` and confirm that **Windows
build** passes. Merge the pull request and confirm that the build runs once for the push to `main`.
Push a commit directly to `main` and confirm that the build passes again.
Push a three-part tag that differs from the project version and confirm that
**Check release tag** fails and **Publish stable release** is skipped. Include the versioned
notes in the test commit. Push the matching tag and confirm that both jobs pass.

From an empty directory on Windows, use the GitHub CLI to inspect the release. Set `$repository`
to the repository you are testing. To test the in-app update, build the starting version with
`ReleaseUpdates.Repository` set to the test repository and use the installed app smoke checks.
[Updater source](../src/Infrastructure/Windows/ReleaseUpdates.cs) ·
[Installed app smoke checks](smoke-checks.md#installed-app)

```powershell
$repository = 'torabi-ali/DaywardGallery'
$name = 'DaywardGallery.exe'
$release = gh api "repos/$repository/releases/latest" | ConvertFrom-Json
$release | Select-Object name, tag_name, draft, prerelease
$release.body
$release.assets | Select-Object name, size, digest
gh release download $release.tag_name --repo $repository --pattern $name
$file = Get-Item -LiteralPath $name
$version = $file.VersionInfo
"v$($version.FileMajorPart).$($version.FileMinorPart).$($version.FileBuildPart)"
$file.Length
'sha256:' + (Get-FileHash -LiteralPath $name -Algorithm SHA256).Hash.ToLowerInvariant()
```

Confirm that the latest release has the expected tag, that both `draft` and `prerelease` are
false, and that the release has one installer named `DaywardGallery.exe`. Compare the displayed file
version with the tag and compare the file length and SHA-256 digest with the asset fields.
Compare the title with `Dayward Gallery vX.Y.Z` and the notes with the tagged Markdown file.
Open the README **Download for Windows x64** link while signed out and
download the installer. Use a test Windows profile to check the install and in-app update
with the [installed app smoke checks](smoke-checks.md#installed-app).

[dotnet-10]: https://dotnet.microsoft.com/en-us/download/dotnet/10.0
