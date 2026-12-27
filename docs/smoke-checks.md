# Windows smoke checks

Run these checks on Windows 10 22H2 (build 19045) and Windows 11 25H2 or later on x64.
On an older Windows 10 build, confirm the installer reports the minimum version
before it changes the installation.

Build the solution and run the automated tests first. On an interactive desktop, run
`./scripts/Test-WinUIGallery.ps1` to exercise the WinUI views with generated photos.
The script cancels the native picker, then selects a generated folder and checks the
selected row's accessible name and the scan and Bing history in Refresh help text.
Use an unmetered connection so Windows does not prompt for a manual Bing check.
The test starts the gallery with an unreachable HTTPS proxy. It adds a newer photo,
refreshes, removes that photo and refreshes again. It checks the count, selection,
photo actions and **Retry folder scan** after each refresh. The standard run uses **Refresh**.
The keyboard run uses **F5** and **Alt+R**.
On an unlocked desktop, run
`./scripts/Test-WinUIGallery.ps1 -Keyboard` to check Ctrl+F from compact Preview,
Tab from empty search to the selected photo, Down Arrow through all 85 rows,
selection by filename prefix, Alt+E for Settings, and Esc and Enter in the native picker.
The test also opens the source filter with Alt+Down and uses Down Arrow, Home and Enter
to select Bing, Local and All. It checks each selection against a local-only folder.
This mode sends keys
to the foreground window. Leave the keyboard and mouse alone until the script exits.
It leaves the wallpaper unchanged. Use disposable folders for photo checks.
Use a Windows test profile for desktop, sign-in, installation, and update checks.
[Build and data paths](development.md)

## Gallery search

1. Use at least 81 photos. Include a Bing photo with a title outside the first page.
   Select another photo. Press **Ctrl+F** and search for part of the title in mixed case.
   Repeat with part of its filename. Check the count, selection and preview.
2. Search for a common term. Tab to the list and use the arrow keys to load more matches.
   Type a displayed name prefix. Refresh and check that the selection stays on the same photo.
   Remove that test file and refresh. Check the next row or the last remaining match.
3. Enter a term with no matches. Check for **No matching photos** and a zero count.
   Select **Clear search** and check that the original photo returns. Repeat at minimum
   size. Check focus, Narrator announcements and contrast in each
   theme at 100%, 150% and 200% scaling.

## Photo source

1. Include a verified Bing photo and a local copy named `Bing-20261217.jpg` without credits.
   Tab to **Filter by photo source**. Press Alt+Down to open the list.
   Use the arrow keys and Enter to select **Bing**, **Local** and **All** in turn.
   Check that the list shows the selected filter after each change.
   Check that only Local and All include the copy. Check the count, selection and preview.
2. Search for a Bing title and switch to Local. Check for **No matching photos** and a zero
   count. Select **Clear search** and check that Local stays selected. Refresh after a photo gets
   Bing credits. Check that the photo moves from Local to Bing. Change folders and check
   that All is selected and the search field is empty.
3. Check keyboard focus, the Narrator name, help text and count announcements. Check the
   minimum window size in light, dark and high contrast at 100%, 150% and 200% scaling.

## Local gallery

1. In a Windows test profile, unset `DOTNET_ENVIRONMENT` and run the Debug executable directly.
   Check that **Dayward Gallery** starts without an installation prompt and logs Production
   under `%LOCALAPPDATA%\DaywardGallery\Logs`. Exit and run with the **DaywardGallery** launch profile.
   Check that the gallery and tray show **Dayward Gallery Dev** and that
   `DaywardGallery.Dev` beside the executable contains the database. Check for the startup
   message in today's log under `%LOCALAPPDATA%\DaywardGallery.Dev\Logs`.
   Check for the Dayward logo to the left of the title in the gallery, Settings, and About.
2. Open **Settings**. Choose a folder with more than 20 test photos in JPEG,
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
   and **Alt+S** at 320 × 300 with a long title, credits and a Bing failure. At 100%, 150% and
   200% scaling, check portrait and landscape photos. Check that all photo
   actions and the retry button fit. Scroll the credits and warning. Use Tab and Enter to switch
   between **List** and **Preview**. Check the button names with Narrator, keyboard
   focus, tooltips and list scroll position. Resize to two columns and check the same photo
   stays selected. Repeat in light, dark and high contrast themes.

   In a disposable Windows profile, set the desktop position to Center. Open the gallery
   and check that the desktop stays unchanged.
   Press Alt+S and verify that Windows applies the photo and still uses Center.
6. Add, replace, and remove other photos. Use **Refresh**, **F5** and **Alt+R**. Check
   the total and selection. Check the refresh button's status tooltip.
   Tab to **Refresh**. Check that Narrator can read the current activity and both timestamps
   from the help text. Check that the tooltip remains available during a scan.
   At minimum size and 200% scaling, use Narrator and the keyboard to select a photo
   and press **Alt+S**. Check focus outlines,
   names, announcements and unclipped labels in light, dark and high contrast themes.
   Refresh again with unchanged files in wide and compact layouts. The preview should keep
   its size. The result should leave the refresh and Settings buttons visible.

### Slow or disconnected drive

1. Use a disposable network share. Select a photo and disconnect the share. While Windows
   checks the file, switch photos and resize the window. Check that the gallery responds
   and that any missing file message names the current photo.
2. Hide the gallery during a check. Reconnect the share and restore the gallery. Check
   that the preview returns and the file actions work.
3. Disconnect the share again. In Settings, select **Browse…** and edit the path while the
   check runs. Check that no dialog opens for the old path. Repeat and close Settings.
   Exit the app during a gallery file check and confirm that it closes without waiting.

### Missing files and recovery

1. Select a local photo in the middle of the list. Delete the file in File Explorer. Before
   refreshing, check that the preview shows **Wallpaper file unavailable.** and the path.
   Check that **Set as wallpaper** and **Show in folder** are disabled. Refresh and check
   that the next photo stays in view. Repeat with the last photo and check the new last
   photo is selected. Use local files so Bing cannot download the deleted photo again.
2. After a successful Bing check, leave only a text file and a subfolder in the active folder.
   Put a JPEG in the subfolder. Wait for the next five-minute scan.
   **Refresh** or a folder change can download a new wallpaper.
   Check for **No photos in this folder** and the path. Tab past the empty list.
   Select **Choose folder** and check that **Wallpaper folder** has focus.
   Verify that both views explain that only JPEG, PNG, and BMP files directly in the folder
   appear and that changing folders leaves photos in place.
   Cancel, add a JPEG directly to the folder and wait for the next scan. Only this JPEG should appear.
   Move it back out, wait for the next scan and select **Choose folder** again.
   Cancel and resize the window to its minimum size. Use an empty folder with a long path.
   Check that you can scroll to the end of the path and still reach both toolbar buttons.
   Go offline and select **Refresh**. Check that the progress bar appears during the scan and
   Bing check. Both recovery buttons must be hidden until the check fails. Confirm that
   **Retry Bing** and **Choose folder** then appear. Replace the empty folder with a file at
   the same path and select **Retry Bing**. Check for **Wallpaper folder unavailable.** and the path.
   Restore the folder, add one test photo, reconnect, and select **Retry folder scan**. Check that the
   first row is selected, the preview appears, and the empty message disappears.
3. Rename the selected folder and put a file at its old path. Refresh. Check that the previous
   list remains. Point to **Folder unavailable.** to check the path. With Narrator on, confirm
   that the gallery announces the warning once. Tab to **Retry folder scan** and **Choose folder**.
   Remove the test file, restore the folder, and select **Retry folder scan**. Check that the warning clears.
4. In a separate test folder, start with a fresh database. Check that startup creates the
   library and that repeated scans keep one row per photo. Change folders and confirm that
   the app shows photos from the new folder and leaves the original photos in place.
5. Exit. In the test profile, back up `appsettings.json` and make the test copy invalid. Start
   the app. Check that the dialog shows the settings path and leaves the file intact. Select
   **Open settings folder** and check that File Explorer opens the correct folder. Select
   **Retry** while the file is invalid, then restore the backup and select **Retry** again.
   Confirm that the gallery opens with the restored settings. Repeat with **Cancel** to check exit.
   Restore the backup before the next test.

### Photo preview

In the two-column layout, check that the result count, source selector, Refresh and
Settings share one row above search on the left. The preview should start level
with this row. In compact List mode, check that the count and source selector sit
between the navigation buttons and search. Check that folder
warnings and recovery actions appear below the list and the photo caption stays
in place. In compact mode, check both toolbar buttons in List and Preview.

Check Gallery, Settings and About in light, dark and contrast themes. Check that card
edges and secondary text stay visible with transparency effects off. At 320 × 300,
check the tooltips for Refresh and Settings. Scroll Settings and confirm that Save and
Cancel stay visible. Switch between local and Bing photos without resizing the window.
Check that the photo actions stay on one row below the scrolling caption. Narrow the
preview and check the tooltips for the folder and source icons. Widen it again and
check that their labels return. The wallpaper button should keep its label at both sizes.
In narrow Settings, check that the Browse icon stays beside the folder path.

1. Select landscape and portrait photos. Resize the window through the two-column and\n   single-pane layouts. Check that each preview fills the frame and stays
   centered. The edges can be cropped. Check that circles stay round.
   Double-click the photo and press **Alt+X**. Neither action should expand the preview.
2. Use local photos modified today, yesterday and two days ago. Check for **Today**,
   **Yesterday** and the local short date in the list. Check the full date in the preview
   and with Narrator. For a Bing photo with a publication date, check that date in both views.
3. Delete a disposable selected photo in File Explorer. Check for the missing file message.

### Image loading

Use large portrait and landscape photos with different colors and include a damaged JPEG.
In a wide preview, check that the date appears above the pixel dimensions and file size
on the right, with the title and credit on the left. Narrow the window and check that
the date and file details move below the credit. Widen it again to check both columns.
Check the pixel dimensions and file size against file properties. Check the decimal separator
against the Windows region settings. Switch back and forth between photos with single-line
titles and credits that take one or two lines. Check that the preview, title and buttons
stay in place. Scroll longer credits and check that the file details
remain available when you narrow the window and scroll the caption.
Scroll quickly, then hold the arrow keys to change the selection.
When the selected row has a thumbnail, check that the preview shows that photo
while loading. It should sharpen in place. Check that **Set as wallpaper** stays
disabled until the full preview loads.
Check that the rows and preview show the correct photos
when loading finishes. Check that the details match the current preview. Select the damaged
JPEG. The dimensions and size should disappear. Narrator should announce the read error once.
Check that **Set as wallpaper** is disabled and Alt+S leaves the desktop unchanged.
Use **Show in folder** to replace the damaged file with a valid JPEG at the same path.
Tab to **Retry preview** and press Enter. Check the replacement's dimensions and file size.
Check that the error clears and **Set as wallpaper** becomes available when the preview loads.
Select another photo, hide the gallery while it
loads, then reopen it. Check the selection and preview again.

Repeat with Windows **Animation effects** on and off. With effects on, only the current
preview should fade in briefly after it loads. With effects off, it should appear immediately.
Thumbnails and errors should never fade. Check that the restored preview reaches full opacity.

Check confirmations separately. Copy a Bing credit twice in quick succession. Check that the
message follows the same animation setting and Narrator announces it. Check that the overlay
leaves the preview and buttons in place and disappears four seconds after the last copy.
Hide the gallery during
the confirmation and restore it from the tray. The old message should stay hidden.
For an update failure in the active gallery, check that the warning stays visible after
four seconds and can be dismissed with the close button.

## Windows network and power settings

1. On a test PC, mark the connection as metered. Select an empty folder. Check that the
   gallery explains the pause and when downloads resume. Check the path and **Choose folder**.
   Select a new folder with local photos. Check that the pause is visible without hovering
   and that there is no warning icon or **Retry**. Select a photo and wait for another scan.
   Check that the selection stays in place and no repeated notification appears.
   Check that `bing-wallpaper.json` does not change and that no Bing files appear.
   Add a photo and select **Refresh**. Check that Narrator reads the data
   warning and Enter selects **Refresh folder only**. Check that the photo appears and
   the Bing state file stays unchanged. Select **Refresh** and dismiss with Esc. Repeat
   from the tray with the gallery hidden. Check that the prompt is visible, the gallery
   stays hidden and Bing is skipped. Try **Retry Bing** after a failed check. Verify the
   same prompt and choose **Check Bing** on a test connection that permits downloads.
   Check keyboard focus, light, dark and high contrast themes, and high display scaling
   with the gallery at minimum size.
2. Turn off metering. Check that the next five-minute scan downloads the available images,
   clears the pause notice and keeps the selected photo.
3. Turn on Energy Saver and select another test folder. Check that Bing pauses. Add a local
   photo and wait six minutes. Check that the scheduled scan skips it.
   Select **Refresh** and verify that the photo appears and Bing is checked.
4. Turn off Energy Saver. Add a photo and check that the next scheduled scan finds it.
5. Start an automatic download with a fresh folder on an unrestricted connection. Turn on
   metering after the first photo arrives. Allow the current request to finish. Check that
   completed photos remain visible and no further requests start. Turn off metering and check
   that the next scan downloads the remaining photos. Restore the original Windows settings.

## Local-only gallery

1. Clear **Download Bing wallpapers automatically** in Settings. Cancel and reopen to
   confirm the choice was discarded. Clear it again, save and restart. Check that existing
   files and credits remain and that the app update preference has not changed.
2. Change folders, add a local photo and wait for a scheduled scan. Check that the
   photo appears without Bing requests or metered prompts.
3. Check **Refresh** in the gallery and tray, F5 and Alt+R. On a metered connection, dismiss the
   prompt, then repeat and allow the check on a test connection. Confirm the choice stays
   off after the check. Turn it back on and save. Verify that scheduled checks resume.
4. Check the names and help text with Narrator, keyboard focus, and button visibility at
   minimum size and high scaling in light, dark and high contrast themes.

## Bing downloads

1. Use fresh app data. Before launch, set `ApplicationSettings.BasePath` in `appsettings.json`
   to an empty test folder. Start online. Confirm the available archive downloads, up to 15
   `Bing-yyyyMMdd.jpg` files. Confirm the newest photo appears first in the gallery. Scroll down
   to see the rest. Refresh and check for duplicate dates.
2. Exit and restart within 12 hours. Check that the time in `bing-wallpaper.json` stays the same
   and that a downloaded photo still opens.
3. Take the test machine offline and select **Refresh**. Check that saved
   photos remain selectable and today's file under `Logs` records a Bing warning. Confirm that
   Narrator announces the warning once. Wait 10 seconds. The warning and **Retry Bing** must stay
   visible below the gallery. **Choose folder** must be hidden.
   Confirm that only **Refresh** advertises F5 and Alt+R. Disable automatic downloads
   and repeat the failed check. Verify that **Retry folder scan** works offline without a
   Bing request. Turn automatic downloads back on.
   Compare the gallery and tray tooltips. Restart offline and check that the last successful
   Bing check time is unchanged. Press F5 and Alt+R. Confirm that only the scan time changes
   and keyboard focus stays in the gallery. Repeat from the tray with the window hidden.
   Select **Refresh** again to show the error.
   Reconnect. Check that **Retry Bing** clears the error. The automated tests cover the 15-minute retry.
4. After a successful check, close the app for three days. Start it online and confirm that the
   gallery shows the available Bing wallpapers published during the gap. The automated tests
   simulate this startup and a retry after one missed wallpaper fails to download.
5. Type the first letters of a loaded Bing title in the list. Check the selected photo's
   title, caption, credit, and publication date where available.
   For a regional photo with an `Info` title, check that a matching UK title or the regional
   caption appears in both the list and preview. Restart offline and check the title again.
   Use Tab to reach **Photo source** and Enter to open it. Use the arrow keys to reach **About this
   photo** and **Open image on Bing** when they are available. Check the browser
   destinations. Use **Copy copyright text** and paste into a text editor. Check that the text
   matches the caption and credit in the preview.
   Narrow the preview and widen it again. Check **Photo source**, **Show in folder** and the **Set as wallpaper** label at each size.
   At each size, test the buttons by mouse and with **Alt+S**, **Alt+D** and **Alt+P**.
   From the list, press **Alt+P**, then **Esc**. Confirm focus returns to the menu button.
   Check that Narrator identifies the photo source actions.
   Check that missing Bing links stay hidden.
6. With a saved Bing photo selected, exit and restart offline. Confirm that its credit is still
   visible. Add a local photo and refresh. Select it and check its filename and modification date.
   Check for **Set as wallpaper** and **Show in folder**. Resize as above and check that
   the **Photo source** button is hidden and **Alt+P** opens no menu.

## Wallpaper setup and slideshow

1. Press **Alt+E** to open **Settings** from the gallery. Use **Settings…** in the tray to return to
   the same window. Check the label and focus for **Wallpaper folder**.
   Use the native folder picker and test both confirmation and cancellation.
   In Dayward Gallery Dev, scroll to **Startup and updates**. Check that the version and the
   installed app requirement are visible. Both checkboxes and **Check for and install updates** must
   be disabled.
   Verify that **Save** starts disabled. Change each available preference separately and undo
   the edit. Check that **Save** becomes disabled again in light and dark themes. Check that
   **Open Background settings** keeps the standard button style.
2. Clear the path, then try `""`. Check for an immediate message below the field. **Save**,
   **Open folder**, **Copy folder path**, and **Open Background settings** should be disabled. Try a relative
   path and a full path occupied by a file. Select **Save**. Check that the field has focus,
   the error is visible, and the draft stays open.
3. At minimum height, paste a quoted folder path with spaces from File Explorer. **Browse…**
   should start in that folder. Dismiss the picker. Press Alt+F to open that folder in File Explorer.
   Return to Settings at minimum width. Under **Windows slideshow**, check that a long path
   wraps without quotes. Tab from **Copy folder path** to **Open Background settings**.
   Press Alt+C for **Copy folder path** and paste into a text
   editor. Check for the full path without quotes and a message above **Save** and **Cancel**.
   Cancel and reopen Settings. Check that the original folder is still active.
4. Enter a quoted path to a new folder. In an installed copy, also change sign-in and automatic
   updates. Copy unrelated text, then select **Open Background settings**.
   Paste into a text editor. Check that the unrelated text remains and the draft stays open.
   Select **Cancel** and reopen Settings. Verify that the folder was not created and the
   settings file, startup entry, gallery and update preferences did not change.
   Repeat with **Save**. Check that the folder now exists, the path was saved without quotes,
   the gallery refreshed and the installed app applied both choices. Add photos to the folder.
   In Windows Settings, select **Slideshow**, choose the folder and check that Windows cycles the photos.
5. Use a custom folder and turn off automatic Bing downloads. Exit the app, set
   `InitialLoadingImageCount` to 25 in `appsettings.json` and restart. In Settings, select
   **Reset to defaults**. Check that Reset is disabled and the message mentions Bing downloads.
   Select **Cancel**. Check that the file, active folder and download choice remain unchanged.
   Reopen Settings, reset and save. Restart and check the [default folder](development.md#build-and-run),
   sign-in choice, automatic Bing downloads and automatic updates. Both Reset and Save should be disabled.
   Check that `appsettings.json` omits `BasePath` and keeps `InitialLoadingImageCount` at 25.
   An installed copy should keep `RunOnStartup`. Check that the old folder still contains the test photos.
6. Restore the original Windows wallpaper or slideshow settings after this check.

## Tray, accessibility, and appearance

1. In a fresh test profile, hide the gallery with the title bar **X**. Check the tray notification
   that explains how to open it again. Use **Win+B** and **Shift+F10** to open the tray menu.
   Use **Show gallery** to restore the same window and selection. Choose **Hide to tray**.
   Launch the same executable again without arguments. For an installed copy, use Start with
   the icon in tray overflow. Confirm the same window opens and one process remains.
   Double-click the tray icon to hide the gallery. Double-click again to restore the same selection.
   Minimize the gallery and double-click to restore it. After each double-click, check that the
   window stays in the expected state. With the gallery visible, minimized, and hidden,
   left-click the tray icon once. Check that no window opens and the gallery stays in
   the same state. Repeat with the taskbar on a second monitor at another DPI.
   Right-click the icon. Repeat with Shift+F10 while the tray icon has focus. Check the
   menu in light, dark, and high contrast modes. Press **Esc** or click outside to dismiss it.
   At 100%, 125%, 150%, 175%, and 200% scaling, compare **Exit** with the other rows. Check that
   the full row highlights when you point to it.
   Check that **Open wallpaper folder** and **About** are available directly in the menu.
   Check that the tray menu has no **Uninstall** action in any build.
   Choose **Exit** with unchanged Settings. Check that the app closes without a prompt
   and the icon disappears from the tray.
   Restart, edit the folder, minimize Settings and choose **Exit**. Press **Enter** to select
   **Return to Settings**. Check that the same window opens with the edit intact. Repeat with
   **Esc** and the dialog close button. Check keyboard focus and Narrator button names in each
   theme at high scaling. Choose **Discard and exit** and verify the saved folder on restart.
2. With the gallery hidden, refresh a large folder from the tray. Hover over the icon
   during the scan and after it finishes. Check for the scan status and then the scan time.
   With automatic Bing downloads enabled, use a metered connection for a scheduled check.
   Check that the tooltip reports the pause. Turn off metering and confirm the message
   stays until the next status change. During an app update, check for the update status.
   The icon must stay the same throughout. Long messages must end in an ellipsis.
   Press **Win+N** and check for one notification with the app name and icon. Select it and
   confirm the same gallery and selection return. Repeat while minimized and behind another
   window. Refresh in the active gallery with photos present and check that Windows shows
   no duplicate. Check for **Bing checked. No new wallpapers.** or **Downloaded new Bing wallpapers.**
   Verify that only one progress message appears at a time.
   Check that a new Bing download causes a background notification and an unchanged scan
   stays quiet. With the gallery hidden, let a scheduled Bing check fail. Refresh the
   folder from the tray, pause an automatic check, then let Bing fail again. Expect one
   Bing warning plus the manual result. Check that a folder error gets its own warning.
   After Bing succeeds, verify that the next Bing failure warns again.
   When Windows notifications for the app are disabled, check that no balloon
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
   At 320 × 300 with Bing offline, check the empty gallery hint, **Retry Bing** and Choose folder.
   Add a photo and retry. Check the row, toolbar, photo actions and warning text against
   their backgrounds in light, dark and contrast themes.
   Check the Settings descriptions, About version, both license tabs and dialog buttons.
   On Windows 11, repeat with transparency effects on and off. With transparency off
   or on Windows 10, check for a solid background that matches the app mode.
   In a contrast theme, check that the dialogs use the selected window and text colors.
   Try a contrast theme. Reopen **Photo source** and the tray menu after each change.
   Hide the gallery, change the app mode again, and check the tray menu before you restore it.
   Check text, keyboard focus, and selection. Check **Set as wallpaper** and the Settings
   **Save** button after you edit a preference.
   In light and dark themes, check that enabled buttons are distinct from disabled buttons.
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
   duplicate Windows notification. Repeat in Settings with a newer release that lacks the installer.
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
   unsaved Settings edits. After the ready notification, choose **Exit** and press **Esc**.
   Check that the restart still waits for Settings. Choose **Exit** and **Discard and exit**, disconnect
   the network, and start again. Confirm the staged version opens.
5. In Settings, confirm **Automatically update Dayward Gallery** is selected on a fresh
   install and on upgrade from a version without this setting. Clear it during a download and
   save. Confirm the download stops and the choice persists. With automatic updates off,
   check manually with unsaved edits. Confirm that Settings keeps the edits and shows the
   pending restart. Save and confirm the app restarts automatically with the new version,
   saved changes, and automatic updates still off. Repeat with Cancel and with the folder picker
   open. While a manual update waits for Settings, start an uninstall from **Installed apps**.
   Cancel the uninstall in Dayward Gallery. Check that no exit prompt appears and edits remain.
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
