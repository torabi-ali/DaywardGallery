# Windows smoke checks

Build the solution and run the automated tests first. Use disposable folders for photo checks.
Use a Windows test profile for desktop, sign-in, installation, and update checks.
[Build and data paths](development.md)

## Local gallery

1. Run the Debug build. Check that the gallery and tray show **Dayward Gallery Dev** and that
   `DaywardGallery.Dev` beside the executable contains the database and `Logs` folder.
2. In the gallery, choose **Settings** (the gear icon). Choose a folder with more than 20 test photos
   in JPEG, PNG, and BMP formats. Include a text file and a photo in a subfolder. Save. Check that
   the gallery shows the top-level photos by newest modification date first.
3. Check the total beside **Wallpapers**. Scroll to the oldest photo and check for gaps or duplicates.
   Repeat with the arrow keys. Make the window taller than the first 10 rows and check that more
   photos appear. Add, replace, and remove photos. Use **Refresh wallpapers**, then **Alt+R**.
   Check the total and the selection. Refresh again with the same files. Check that the preview
   keeps its size in both wide and stacked layouts. Try an empty folder and check **Choose folder…**.
4. Select a photo. Check the preview, filename, and localized date. Choose **Show in folder** to
   select the file in File Explorer. **Set as wallpaper** applies the photo and shows a brief result.
   Repeat at minimum width and height. Check that the selected row, the full preview, and all
   actions fit. Check the tooltips and keyboard focus on the compact buttons.
5. Rename the selected folder and put a file at its old path. Refresh. Check the unavailable
   folder message, **Retry**, and **Choose folder…**. Remove the test file and restore the
   folder. Refresh again and confirm that the gallery recovers.
6. In a separate test folder, start with a fresh database. Check that startup creates the
   library and that repeated scans keep one row per photo. Change folders and confirm that
   the app shows photos from the new folder and leaves the original photos in place.
7. Exit. In the test profile, back up `appsettings.json` and make the test copy invalid. Start
   the app. Check that the dialog shows the settings path and leaves the file intact. Select
   **Open settings folder** and check that File Explorer opens the correct folder. Select
   **Retry** while the file is invalid, then restore the backup and select **Retry** again.
   Confirm that the gallery opens with the restored settings. Repeat with **Cancel** to check exit.

## Bing downloads

1. Use fresh app data. Before launch, set `ApplicationSettings.BasePath` in `appsettings.json`
   to an empty test folder. Start online. Confirm the available archive downloads, up to 15
   `Bing-yyyyMMdd.jpg` files. Confirm the newest photo appears first in the gallery. Scroll down
   to see the rest. Refresh and check for duplicate dates.
2. Exit and restart within 12 hours. Check that the time in `bing-wallpaper.json` stays the same
   and that a downloaded photo still opens.
3. Take the test machine offline and select **Refresh wallpapers**. Check that saved
   photos remain visible, **Retry** appears, and today's file under `Logs` records a Bing warning.
   Reconnect. Check that **Retry** clears the error. The automated tests cover the 15-minute retry.
4. After a successful check, close the app for three days. Start it online and confirm that the
   gallery shows the available Bing wallpapers published during the gap. The automated tests
   simulate this startup and a retry after one missed wallpaper fails to download.
5. Select a Bing photo in the gallery. Check its title, caption, credit, and publication date.
   Use Tab to reach **Photo source** and Enter to open it. Use the arrow keys to reach **About this
   photo**, **Open image on Bing**, and **Bing quiz** when they are available. Check the browser
   destinations. Use **Copy copyright text** and paste into a text editor. Check that the text
   matches the caption and credit in the preview.
   Press Escape to dismiss the menu and repeat at the minimum window size.
6. With a saved Bing photo selected, exit and restart offline. Confirm that its credit is still
   visible. Select a local photo and confirm that it shows its filename and modification date.
   Check for **Set as wallpaper** and **Show in folder**. Check that **Photo source** is hidden.

## Wallpaper setup and slideshow

1. Press **Alt+E** to open **Settings** from the gallery. Use **Settings…** in the tray to return to
   the same window. Check the label and focus for **Wallpaper folder**.
   Use the native folder picker and test both confirmation and cancellation.
   In Dayward Gallery Dev, scroll to **Startup and updates**. Check that the version and the
   installed app requirement are visible. Both checkboxes and **Check for app updates** must
   be disabled.
2. Check that **Save** is disabled for a blank path. Try a relative path and a full path occupied
   by a file. Check that **Save** shows the error and keeps the draft open. Use **Copy path** on a
   valid draft and paste it into a test window. Cancel, then reopen setup to check the saved path.
3. Choose **Open Windows Background settings** with a valid new folder. Confirm that the folder
   is saved and the gallery switches to it. In Windows Settings, select **Slideshow** and
   choose the folder. Check that Windows cycles the photos.
4. Restore the original Windows wallpaper or slideshow settings after this check.

## Tray, accessibility, and appearance

1. In a fresh test profile, hide the gallery with the title bar **X**. Check the tray notification
   that explains how to open it again. Use **Win+B** and **Shift+F10** to open the tray menu.
   Use **Open gallery** to restore the same window and selection. Use **Hide to tray** and then launch
   from Start with the icon in tray overflow. Confirm the same window opens and one process remains.
   Double-click the tray icon to hide the gallery. Double-click again to restore the same selection.
   Minimize the gallery and double-click to restore it. After each double-click, check that the
   window stays in the expected state. Hide the gallery and check that a single click opens it.
   Right-click the icon and check that **More** opens with the keyboard and mouse. Check the
   menu in light, dark, and high contrast modes. Press **Esc** or click outside to dismiss it.
   Confirm that only installed builds show update and uninstall actions under **More**.
2. With the gallery hidden, refresh from the tray. Check the notification and the last-check
   time in the tooltip. Use **Exit** and confirm the icon and process are gone.
3. Check keyboard navigation and Narrator in the gallery and Settings. Narrator should
   announce the list name, the selected filename and date, input labels, and action results.
4. Switch Windows between light, dark, and a contrast theme with both windows open. Check text,
   keyboard focus, and selection. Check **Set as wallpaper** and **Open Windows Background settings**.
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
   check both tabs, license scrolling, and **Close**.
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
   Cancel, then run it again and install with the default. Confirm the `DaywardGallery` value
   under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` points to the installed executable
   with `--sign-in`. In another clean profile, clear the checkbox and install. Confirm that the
   `DaywardGallery` value is absent.
2. Check Start and **Settings > Apps > Installed apps** for **Dayward Gallery** and its
   landscape icon. Confirm the executable is at
   `%LOCALAPPDATA%\Programs\DaywardGallery\DaywardGallery.exe`.
3. Install a starting build configured for the test release repository. Check the installed version
   in **Settings**. Choose **More > Check for app updates** with a current release and then with a
   newer release that lacks the installer. Compare the messages. Go offline and check the failure
   message. Restore the connection and publish a newer test release with an installer.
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
   open. While a manual update waits for Settings, choose **Uninstall** and cancel the uninstall.
   Close Settings and confirm the update installs without another download.
   Enable automatic updates again while the existing photo folder is disconnected.
6. In the test profile, alter a staged file before launch. Confirm the installed version opens.
   Test a release that exits before startup confirmation. Check that the prior version reopens,
   the Installed apps version matches, and the same release requires a manual retry.
   Repeat with a helper that fails before it verifies the staged file. Confirm the previous
   version stays open and does not start another update for the same release.
7. Test uninstall from the tray. Reinstall and use **Installed apps** while the app runs in the
   tray. Cancel the confirmation once, then confirm removal. Repeat after exiting the app.
   Check that each uninstall removes the executable, shortcut, Installed apps entry, and startup
   entry. Reinstall again and confirm that the folder setting and photos are available.
