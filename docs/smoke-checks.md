# Windows smoke checks

Build the solution and run the automated tests first. Use disposable folders for photo checks.
Use a Windows test profile for desktop, sign-in, installation, and update checks.
[Build and data paths](development.md)

## Local gallery

1. In a Windows test profile, unset `DOTNET_ENVIRONMENT` and run the Debug executable directly.
   Check that **Dayward Gallery** starts without an installation prompt and logs Production
   under `%LOCALAPPDATA%\DaywardGallery\Logs`. Exit and run with the **DaywardGallery** launch profile.
   Check that the gallery and tray show **Dayward Gallery Dev** and that
   `DaywardGallery.Dev` beside the executable contains the database. Check for the startup
   message in today's log under `%LOCALAPPDATA%\DaywardGallery.Dev\Logs`.
2. Open **Settings** (the gear icon). Choose a folder with more than 20 test photos in JPEG,
   PNG, and BMP formats. Include a text file and a photo in a subfolder. Save. After the Bing
   check, compare **Wallpapers** with the number of supported files directly in the folder.
   Include new Bing files. Check that the most recently modified photo appears first.
3. Scroll to the oldest photo. Repeat with the arrow keys. Check for gaps, duplicates, or a
   jump in the top row when the list loads another page. Make the window tall enough for more
   than 10 rows and check that the list fills the space.
4. In a wide window, select the seventh photo. Shrink the window until one row fits. Check that
   the row matches the preview. Scroll away without changing the selection. Check that the list
   stays where you scrolled.
5. Type the first letters of a loaded local filename in the list. Check the selection, preview,
   filename, and localized date. **Show in folder** should select the file in File Explorer.
   **Set as wallpaper** should apply the photo and show a brief result. Repeat with **Alt+D**
   and **Alt+S** at minimum width and height. Check that the selected row, full preview, and
   actions fit. Check the tooltips and keyboard focus on the compact buttons.
6. Add, replace, and remove other photos. Use **Refresh wallpapers**, then **Alt+R**. Check
   the total and selection. Check the progress bar and the refresh button's status tooltip.
   Refresh again with unchanged files in wide and stacked layouts. The preview should keep
   its size. The result should leave the refresh and Settings buttons visible.

### Missing files and recovery

1. Select a local photo in the middle of the list. Delete the file in File Explorer. Before
   refreshing, check that the preview shows **Wallpaper file unavailable.** and the path.
   Check that **Set as wallpaper** and **Show in folder** are disabled. Refresh and check
   that the next photo stays in view. Repeat with the last photo and check the new last
   photo is selected. Use local files so Bing cannot download the deleted photo again.
2. After a successful Bing check, move all test photos out of the active folder. Wait for the
   next five-minute scan. A manual refresh or a folder change can download a new wallpaper.
   Check for **No photos in this folder**, the path, and the supported formats. Tab past the
   empty list. Select **Choose folder…** and check that **Wallpaper folder** has focus.
   Cancel and resize the window to its minimum size. Use an empty folder with a long path.
   Check that you can scroll to the end of the path and still reach both toolbar buttons.
   Go offline and press **Alt+R**. Check that the progress bar appears during the scan and
   Bing check. Both recovery buttons must be hidden until the check fails. Confirm that
   **Retry** and **Choose folder…** then appear. Replace the empty folder with a file at
   the same path and select **Retry**. Check for **Wallpaper folder unavailable.** and the path.
   Restore the folder, add one test photo, reconnect, and select **Retry**. Check that the
   first row is selected, the preview appears, and the empty message disappears.
3. Rename the selected folder and put a file at its old path. Refresh. Check that the previous
   list remains. Point to **Folder unavailable.** to check the path. With Narrator on, confirm
   that the gallery announces the warning once. Tab to **Retry** and **Choose folder…**.
   Remove the test file, restore the folder, and select **Retry**. Check that the warning clears.
4. In a separate test folder, start with a fresh database. Check that startup creates the
   library and that repeated scans keep one row per photo. Change folders and confirm that
   the app shows photos from the new folder and leaves the original photos in place.
5. Exit. In the test profile, back up `appsettings.json` and make the test copy invalid. Start
   the app. Check that the dialog shows the settings path and leaves the file intact. Select
   **Open settings folder** and check that File Explorer opens the correct folder. Select
   **Retry** while the file is invalid, then restore the backup and select **Retry** again.
   Confirm that the gallery opens with the restored settings. Repeat with **Cancel** to check exit.
   Restore the backup before the next test.

### Expanded photo

1. Select a landscape photo and scroll the list without changing the selection. Tab to
   **Expand photo** and press Enter. Check that Narrator announces **Back** and that it has
   focus. Press Escape. Check the selection, list position and focus on **Expand photo**.
2. Select a portrait photo and double-click the preview. Resize across the stacked and
   side-by-side layouts down to the minimum size. Check that the whole photo fits and **Back**
   stays visible. Hide and restore the gallery from the tray. Select **Back** and check that
   the list has focus and the layout fits the current window.
3. Expand a large photo. Tab through **Back**, **Zoom out**, **Zoom in** and **Fit**.
   Check the focus indicator and Narrator names. Activate each zoom control with Enter.
   Check that Tab and Shift+Tab can leave the viewer controls.
4. Hold Ctrl and turn the wheel rapidly over the photo. Check that zoom stops at fit and
   8 times fit. Drag and use the arrow keys to reach each edge. Resize the window.
   Check that only oversized dimensions pan and that the photo stays visible.
   Select **Fit** and check that the photo is centered and cannot move. Zoom again,
   press Escape, scroll the list with the wheel and expand another photo. Check that it fits.
5. Zoom in and pan. Add another photo to the folder and press **Alt+R**. Check that the
   expanded photo keeps its zoom and position. Repeat offline and check that the warning
   and **Retry** appear below the viewer. Reconnect and select **Retry** to clear the warning.
6. Expand a disposable photo and delete it in File Explorer. Check that the gallery returns
   with the missing file message. Repeat the viewer checks in light, dark and contrast themes
   and at 100%, 125%, 150% and 200% scaling.

### Image loading

Use large photos with different colors and include a damaged JPEG. Scroll quickly, then hold
the arrow keys to change the selection. Check that the rows and preview show the correct photos
when loading finishes. The damaged JPEG must show **Preview unavailable.** Select another photo,
hide the gallery while it loads, then reopen it. Check the selection and preview again.

Repeat with Windows **Animation effects** on and off. With effects on, only the current
preview should fade in briefly after it loads. With effects off, it should appear immediately.
Thumbnails and errors should never fade. Check that the restored preview reaches full opacity.

Check confirmations separately. Copy a Bing credit twice in quick succession. Check that the
message follows the same animation setting and Narrator announces it. Hide the gallery during
the confirmation and restore it from the tray. The old message should stay hidden.

## Windows network and power settings

1. On a test PC, mark the connection as metered. Select a new folder with a local photo.
   Check that the photo appears and the **Refresh wallpapers** tooltip reports a pause.
   Check that `bing-wallpaper.json` does not change and that no Bing files appear.
2. Turn off metering. Check that the next five-minute scan downloads the available images.
3. Turn on Energy Saver and select another test folder. Check that Bing pauses. Add a local
   photo and wait six minutes. Check that it appears only after **Refresh wallpapers** and
   that this manual action also checks Bing.
4. Turn off Energy Saver. Add a photo and check that the next scheduled scan finds it.
5. Start an automatic download with a fresh folder on an unrestricted connection. Turn on
   metering after the first photo arrives. Allow the current request to finish. Check that
   completed photos remain visible and no further requests start. Turn off metering and check
   that the next scan downloads the remaining photos. Restore the original Windows settings.

## Bing downloads

1. Use fresh app data. Before launch, set `ApplicationSettings.BasePath` in `appsettings.json`
   to an empty test folder. Start online. Confirm the available archive downloads, up to 15
   `Bing-yyyyMMdd.jpg` files. Confirm the newest photo appears first in the gallery. Scroll down
   to see the rest. Refresh and check for duplicate dates.
2. Exit and restart within 12 hours. Check that the time in `bing-wallpaper.json` stays the same
   and that a downloaded photo still opens.
3. Take the test machine offline and select **Refresh wallpapers**. Check that saved
   photos remain selectable and today's file under `Logs` records a Bing warning. Confirm that
   Narrator announces the warning once. Wait 10 seconds. The warning and **Retry** must stay
   visible below the gallery. **Choose folder…** must be hidden.
   Reconnect. Check that **Retry** clears the error. The automated tests cover the 15-minute retry.
4. After a successful check, close the app for three days. Start it online and confirm that the
   gallery shows the available Bing wallpapers published during the gap. The automated tests
   simulate this startup and a retry after one missed wallpaper fails to download.
5. Type the first letters of a loaded Bing title in the list. Check the selected photo's
   title, caption, credit, and publication date where available.
   Use Tab to reach **Photo source** and Enter to open it. Use the arrow keys to reach **About this
   photo**, **Open image on Bing**, and **Bing quiz** when they are available. Check the browser
   destinations. Use **Copy copyright text** and paste into a text editor. Check that the text
   matches the caption and credit in the preview.
   Narrow the preview until **Photo source** changes to **More** (…) and then **Show in folder**
   changes to a folder icon. Widen it again. Keep **Set as wallpaper** labeled throughout.
   At each size, test the buttons by mouse and with **Alt+S**, **Alt+D** and **Alt+P**.
   From the list, press **Alt+P**, then **Esc**. Confirm focus returns to the menu button.
   Check that Narrator and the **More** tooltip identify the photo source actions.
   Check that missing Bing links stay hidden.
6. With a saved Bing photo selected, exit and restart offline. Confirm that its credit is still
   visible. Add a local photo and refresh. Select it and check its filename and modification date.
   Check for **Set as wallpaper** and **Show in folder**. Resize as above and check that
   neither **Photo source** nor **More** appears and **Alt+P** opens no menu.

## Wallpaper setup and slideshow

1. Press **Alt+E** to open **Settings** from the gallery. Use **Settings…** in the tray to return to
   the same window. Check the label and focus for **Wallpaper folder**.
   Use the native folder picker and test both confirmation and cancellation.
   In Dayward Gallery Dev, scroll to **Startup and updates**. Check that the version and the
   installed app requirement are visible. Both checkboxes and **Check for and install updates** must
   be disabled.
2. Clear the path, then try `""`. Check for an immediate message below the field. **Save**,
   **Copy path**, and **Open Windows Background settings** should be disabled. Try a relative
   path and a full path occupied by a file. Select **Save**. Check that the field has focus,
   the error is visible, and the draft stays open.
3. At minimum height, paste a quoted folder path with spaces from File Explorer. **Browse…**
   should start in that folder. Dismiss the picker. Use **Copy path** and paste into a text
   editor. Check for the full path without quotes and a message above **Save** and **Cancel**.
   Cancel and reopen Settings. Check that the original folder is still active.
4. Paste the quoted path again. Choose **Open Windows Background settings**. Check that
   the gallery switches folders and the app saves the path without quotes. Check for
   **Settings saved.** In Windows Settings, select **Slideshow** and choose the folder. Check that Windows cycles the photos.
5. Select **Reset to defaults** and then **Cancel**. Reopen Settings and check that the previous
   folder and choices remain. Select **Reset to defaults** again and select **Save**. Restart
   the app and check the [default folder for the active environment](development.md#build-and-run).
   In the app data folder, check that `appsettings.json` omits `BasePath` after reset.
   An installed copy should keep `RunOnStartup`. Check that the old folder still contains the test photos.
6. Restore the original Windows wallpaper or slideshow settings after this check.

## Tray, accessibility, and appearance

1. In a fresh test profile, hide the gallery with the title bar **X**. Check the tray notification
   that explains how to open it again. Use **Win+B** and **Shift+F10** to open the tray menu.
   Use **Open gallery** to restore the same window and selection. Choose **Hide to tray**.
   Launch the same executable again without arguments. For an installed copy, use Start with
   the icon in tray overflow. Confirm the same window opens and one process remains.
   Double-click the tray icon to hide the gallery. Double-click again to restore the same selection.
   Minimize the gallery and double-click to restore it. After each double-click, check that the
   window stays in the expected state. With the gallery visible, minimized, and hidden,
   left-click the tray icon once. Wait two seconds and check that the window state does not change.
   Right-click the icon and check that **More** opens with the keyboard and mouse. Check the
   menu in light, dark, and high contrast modes. Press **Esc** or click outside to dismiss it.
   At 100%, 125%, 150%, 175%, and 200% scaling, compare **Exit** with the other rows. Check that
   the X is centered in the icon column and that the full row highlights when you point to it.
   Confirm that only installed builds show **More > Check for and install updates**.
   Check that the tray menu has no **Uninstall** action in any build.
2. With the gallery hidden, refresh from the tray. Check the last-check time in the tooltip.
   For a refresh longer than one second, check that a blue ellipsis appears and then clears.
   Toggle Energy Saver and metering separately and together. Check that the gold dot and
   tooltip follow both settings without a refresh. During an app update, check that the green
   arrow replaces the ellipsis and the gold dot stays visible if either setting is on.
   Press **Win+N** and check for one notification with the app name and icon. Select it and
   confirm the same gallery and selection return. Repeat while minimized and behind another
   window. Refresh in the active gallery with photos present and check that Windows shows
   no duplicate. Both destinations should show **Gallery refreshed at** with the check time
   for an unchanged scan or **Downloaded new Bing wallpapers.** for a new download.
   Check that a new Bing download causes a background notification and an unchanged scan
   stays quiet. When Windows notifications for the app are disabled, check that no balloon
   appears. Restore the original Windows setting. Use **Exit** and confirm the icon and
   process are gone. For an installed copy, select a missed notification to reopen the app.
   Run Debug and Release with the development profile at the same time. Hide both galleries
   and refresh each from the tray. Select the Debug notification and confirm only Debug opens.
   Exit Debug, then select the Release notification and confirm Release opens.
3. Restart the app. Check keyboard navigation and Narrator in the gallery and Settings.
   Narrator should announce the list name, the displayed title or filename and date, input
   labels, folder errors, and action results. At minimum size, use Tab to reach long captions
   and status messages. Check that you can scroll them and that Tab skips text that fits.
4. Start the app once in light mode and once in dark mode. Check that the gallery matches
   the Windows app mode. Select a Bing photo with source details. Open Settings and About.
   Change the Windows app mode and check that all three windows update without a restart.
   At 320 × 300 with Bing offline, check the empty gallery hint, Retry and Choose folder.
   Add a photo and retry. Check the row, toolbar, photo actions and warning text against
   their backgrounds in light, dark and contrast themes.
   Check the Settings descriptions, About version, both license tabs and dialog buttons.
   On Windows 11, repeat with transparency effects on and off. With transparency off
   or on Windows 10, check for a solid background that matches the app mode.
   In a contrast theme, check that the dialogs use the selected window and text colors.
   Try a contrast theme. Reopen **Photo source** and the tray menu after each change.
   Hide the gallery, change the app mode again, and check the tray menu before you restore it.
   Check text, keyboard focus, and selection. Check **Set as wallpaper** and
   **Open Windows Background settings**.
   In light and dark themes, enabled buttons at rest have white text on a blue-to-teal gradient.
   In a contrast theme, both buttons use system colors. Repeat at a higher display scaling and
   with the gallery narrow.
5. For an installed copy, change **Start when I sign in** and sign out and back in. Confirm no
   launch with the setting off. With it on, confirm that the tray is available, the gallery stays
   hidden, and Start opens the same process. Pin the icon outside overflow in Windows taskbar
   settings. Exit, restart, and confirm Windows keeps the choice.

## Window size and position

1. Resize the gallery, Settings, and About at 100%, 125%, 150%, and 200% Windows display scaling.
   Try Windows Snap and each window's minimum size. Check the preview and photo actions.
   Scroll Settings to the end and check that **Save** and **Cancel** stay visible. In About,
   use **Alt+A** and **Alt+T** to select each tab. Check license scrolling and **Close**.
2. Position each window separately. Close Settings and About. Hide the gallery, exit from the tray,
   and restart. Check that each window reopens at its saved position and size. Repeat with a
   maximized window. Minimize the gallery, exit, and check that the next launch is visible.
3. Move a window between monitors with different scaling. Disconnect its monitor while the
   window is visible, while the gallery is hidden, and while the app is closed. Check that
   the title bar and actions remain reachable when you return to the window.
4. With the test app closed, put invalid JSON in `window-layout.json` in the test app data folder.
   Check that the windows open at their defaults and that the next close saves a usable layout.

## Installed app

1. In a clean Windows profile, check **Properties > Details** and the icon for
   `DaywardGallery.exe`. Run it and confirm **Start when I sign in** is selected by default.
   Use **Alt+S** twice to clear and restore the check mark.
   Cancel, then run it again and install with the default. Confirm the `DaywardGallery` value
   under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` points to the installed executable
   with `--sign-in`. In another clean profile, clear the checkbox and install. Confirm that the
   `DaywardGallery` value is absent.
2. Check Start and **Settings > Apps > Installed apps** for **Dayward Gallery** and its
   landscape icon. Confirm the executable is at
   `%LOCALAPPDATA%\Programs\DaywardGallery\DaywardGallery.exe`.
3. Install a starting build configured for the test release repository. Open **Settings** and
   check the version. At minimum height, focus **Check for and install updates**. Press **Alt+K** with
   the current release available. Check that the update status scrolls into view without a
   duplicate Windows notification. Try **More > Check for and install updates** with a newer
   release that lacks the installer.
   Compare the messages. Go offline and check for updates again. Check the failure message.
   Restore the connection and publish a newer test release with an installer.
   Check the failure notification with an unavailable asset URL or invalid installer.
   Retry with a valid installer. Check for download and success notifications without prompts.
   Confirm the app restarts at the new version, keeps the selected folder and sign-in choice,
   and removes the helper and backup. The automated tests cover invalid size, checksum, and version.
   [Set up a release test](development.md#verify-the-release)
4. Start the older test version with a new stable test release available. Confirm that the download
   and restart need no input. Repeat with the gallery hidden, minimized, and at sign-in.
   Confirm the gallery stays hidden and a second launch opens the same process. Repeat with
   unsaved Settings edits. After the ready notification, exit from the tray, disconnect
   the network, and start again. Confirm the staged version opens.
5. In Settings, confirm **Automatically update Dayward Gallery** is selected on a fresh
   install and on upgrade from a version without this setting. Clear it during a download and
   save. Confirm the download stops and the choice persists. With automatic updates off,
   check manually with unsaved edits. Confirm that Settings keeps the edits and shows the
   pending restart. Save and confirm the app restarts automatically with the new version,
   saved changes, and automatic updates still off. Repeat with Cancel and with the folder picker
   open. While a manual update waits for Settings, start an uninstall from **Installed apps**.
   Cancel the uninstall in Dayward Gallery.
   Close Settings and confirm the update installs without another download.
   Enable automatic updates again while the existing photo folder is disconnected.
6. In the test profile, alter a staged file before launch. Confirm the installed version opens.
   Test a release that exits before startup confirmation. Check that the prior version reopens,
   the Installed apps version matches, and the same release requires a manual retry.
   Repeat with a helper that fails before it verifies the staged file. Confirm the previous
   version stays open and does not start another update for the same release.
7. Leave an unsaved edit in Settings. Start an uninstall from **Installed apps**. Choose
   **Return to Settings** and check that the draft is intact. Cancel the edit. Repeat the
   uninstall while the app runs in the tray. Cancel the confirmation once, then confirm
   removal. Reinstall, exit the app, and repeat from
   **Control Panel > Programs > Programs and Features**.
   Check that each uninstall removes the executable, shortcut, Installed apps entry, and startup
   entry. Reinstall again and confirm that the folder setting and photos are available.
