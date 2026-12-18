<p align="center">
  <img src="src/Resources/logo.png" width="112" alt="Dayward Gallery logo">
</p>

<h1 align="center">Dayward Gallery</h1>

<p align="center">
  Your photos and daily Bing wallpapers, together on Windows 11.<br>
  Pick one for your desktop or let Windows rotate through the folder.
</p>

<p align="center">
  <a href="https://github.com/torabi-ali/DaywardGallery/releases/latest"><img
    src="https://img.shields.io/github/v/release/torabi-ali/DaywardGallery" alt="Latest stable release"></a>
  <a href="https://github.com/torabi-ali/DaywardGallery/actions/workflows/build.yml"><img
    src="https://github.com/torabi-ali/DaywardGallery/actions/workflows/build.yml/badge.svg" alt="Build status"></a>
</p>

<p align="center">
  <strong><a href="https://github.com/torabi-ali/DaywardGallery/releases/latest">Download for Windows x64</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/torabi-ali/DaywardGallery/releases/latest">What’s new in the latest release</a>
  &nbsp; · &nbsp; <a href="docs/development.md">Developer guide</a>
  &nbsp; · &nbsp; <a href="https://github.com/torabi-ali/DaywardGallery/issues">Report an issue</a>
</p>

## Get started

This guide describes the current code. Some features may differ from the [latest release][download].

1. **Install the app.** Download **DaywardGallery.exe** from **Assets** in the [latest release][download].
   Run it and confirm installation for your Windows account. The installer includes .NET.
   Clear **Start when I sign in** if you prefer to open the app yourself.
2. **Choose a folder.** Keep `Pictures\DaywardGallery` or open **Settings** using the gear icon.
   Select **Browse…** or paste a full path into **Wallpaper folder**, then select **Save**.
   You can keep the quotes that File Explorer adds with **Copy as path**.
3. **Set your wallpaper.** Select a photo. The app keeps the current Windows wallpaper
   position. Choose **Set as wallpaper** or press
   <kbd>Alt</kbd> + <kbd>S</kbd> once the preview loads. If the photo cannot load, use
   **Show in folder** to find and replace it, then choose **Retry preview**.

In **Settings**, **Open folder** shows the current path in File Explorer without saving edits.
**Reset to defaults** lets you review the default folder, sign-in choice, automatic Bing downloads
and automatic updates. It is disabled when all four already match their defaults.
Choose **Save** to apply changes or retry the sign-in setting. **Cancel** discards your edits.
Reset leaves your photos and custom image count unchanged.

## Set up a Windows slideshow

1. Open **Settings** from the gallery or tray menu. Check the full path under **Windows slideshow**.
   If the folder does not exist, select **Save** to create it and apply all edits. Reopen **Settings**.
2. Under **Windows slideshow**, select **Copy folder path**, then **Open Windows Background settings**.
   Neither action saves edits. Opening Windows settings leaves the clipboard unchanged.
3. Under **Personalization > Background**, choose **Slideshow**, use the copied folder, and set
   [how often Windows changes the picture][background].
4. If you still have edits in Dayward Gallery, select **Save** to apply them or **Cancel**
   to discard them. Cancel does not undo changes you made in Windows.

## Browse the gallery

The gallery lists **JPEG, PNG, and BMP** files directly in your selected folder, most recently modified first.
Switching folders leaves your photos in place. The count beside **Wallpapers** includes every
supported file, even while the list is loading. When you filter or search, it counts all matches.

Select the magnifying glass in the search field to choose **All**, **Bing** or **Local**.
The icon changes to a filter when you select Bing or Local. **Bing** shows photos with verified
Bing details. **Local** includes all other photos, even files with a Bing filename.

Press **Ctrl+F** and type part of a filename or Bing title. Search ignores case and includes
photos you have not scrolled to yet. Select **×** (Clear search) to return to the photo you selected
before the search if it still matches the selected source. Changing folders resets both filters.

The gallery shows the Bing publication date when available. Otherwise, it shows the file’s
local modification date. The list uses **Today** and **Yesterday** for recent photos.
The preview shows the full date.
Scroll or use the arrow keys to see more photos. To jump to a loaded photo, focus the list and
type the first few letters of its displayed name. Use the Bing title when shown, otherwise the filename.

Previews and brief confirmation messages fade in when Windows animation effects are on.
Thumbnails appear immediately after loading.

In a small window, choose **Show list** to select a wallpaper or access Settings. Choose
**Show photo** to see the preview, credits and photo actions.

The preview fills its frame without stretching the photo. The edges may be cropped
in the preview. The original file stays unchanged.
Choose **Set as wallpaper** or press **Alt+S** to apply the selected photo with the
current Windows wallpaper position.

| Shortcut | Action |
| :--- | :--- |
| <kbd>Alt</kbd> + <kbd>S</kbd> | Set the selected photo as wallpaper |
| <kbd>Alt</kbd> + <kbd>D</kbd> | Show the file in File Explorer |
| <kbd>Alt</kbd> + <kbd>P</kbd> | Open **Photo source** when available |
| <kbd>F5</kbd> or <kbd>Alt</kbd> + <kbd>R</kbd> | Scan the folder and check Bing once |
| <kbd>Alt</kbd> + <kbd>E</kbd> | Open **Settings** |

<details>
<summary><strong>Refresh status, missing photos, and unavailable folders</strong></summary>

The app scans the folder every five minutes unless Windows Energy Saver is on.
Select **Refresh** in the gallery or tray to scan local files and check Bing. Point to **Refresh**
to see the current activity, last folder scan and last successful Bing check.

- If you delete the selected file, the next refresh selects the photo at the same position or
  the last remaining photo.
- If the gallery is empty, add JPEG, PNG, or BMP files directly to the folder shown and press **Alt+R**.
  The gallery skips subfolders.
  You can also select **Choose folder…**.
- If a refresh fails while photos are visible, the warning stays below the gallery until
  the next check.
- If a drive is slow, you can still select another photo. **Browse…** can take longer to open
  while Windows checks the folder. If you edit the path during the check, select **Browse…** again.
- If the folder is unavailable, reconnect it and choose **Retry folder scan**, or select **Choose folder…**.

</details>

<details>
<summary><strong>Window layout and color mode</strong></summary>

The gallery, Settings, and About windows follow the Windows app color mode. You can resize or
snap each window. Each remembers its size and position. If you disconnect a monitor, the app
opens its windows on an available screen.

</details>

## Privacy

Dayward Gallery indexes photos on your computer. It does not upload your photos, folder
paths or search terms. If you choose a shared or cloud-synced folder, its sharing rules apply.
The local database and logs can contain file paths. Review them before sharing.

Bing receives a market code based on your Windows region and language. The installed app
checks GitHub for updates. Both services can see your IP address and app version.
The app's download and update clients do not store or send cookies.

To stop background requests, clear **Automatically download Bing wallpapers** and
**Automatically update Dayward Gallery** in **Settings**, then select **Save**.
**Refresh** still contacts Bing. A manual update check contacts GitHub.
Links you open in your browser use its privacy settings.

## Daily Bing wallpapers

To stop automatic downloads, clear **Automatically download Bing wallpapers** in **Settings**
and save. Scheduled scans still find local photos. **Refresh** in the gallery or tray checks
Bing once, even with automatic downloads off. **Retry folder scan** scans only local files.
This setting does not affect existing photos, credits or app updates.

The first check downloads up to **15 wallpapers** into your selected folder. After that, the app
checks every **12 hours**, even with the gallery hidden. At startup, it catches up on missed days
while Bing still offers those images.

Automatic Bing downloads pause on metered connections and while Windows Energy Saver is on.
They also wait when Windows reports no network or the connection cost is unknown or pending.
A request in progress can finish. The gallery shows a pause notice even if the folder is empty.
The next scheduled scan resumes downloads when restrictions clear.

On a metered connection, **Refresh** scans the folder first. Choose **Check Bing**
to download wallpapers using metered data. Press Enter for **Refresh folder only** or
close the prompt to skip Bing. **Refresh** is disabled while a scan runs.

With automatic downloads on, the app retries failed checks in about 15 minutes.
After a Bing error, select **Retry Bing** if automatic downloads are on. Otherwise, select **Refresh**.
The result tells you whether Bing had new wallpapers. A failed check keeps the previous
successful check time, even after a restart.

<details>
<summary><strong>Photo credits, source links, and offline details</strong></summary>

Select a photo to see its date and any title, caption and credit from Bing.
The pixel dimensions and file size appear to the right of the action buttons when space allows.
You can also hover over the preview to see them.
If the title is missing or reads `Info`, the gallery uses the dated filename.

- Select the arrow beside the photo title or press **Alt+P** to open **Photo source**
  and browse the available Bing links. Press **Esc** to return to the button.
- Choose **Copy copyright text** to copy the caption and credit as plain text.

Saved details stay available offline. The app can fill in details for older downloads while
Bing still lists them and the JPEG matches.

</details>

## Use the system tray

The tray icon stays the same during scans and app updates. Hover over it to see the latest
status. If Windows pauses automatic Bing downloads, the message can stay visible until
the next scan, even after you turn off Energy Saver or switch networks.

**Double-click** the tray icon to hide or restore the gallery. **Right-click** to open the menu.
A single left-click has no effect. The title bar **X** and **Hide to tray** keep the app running.

- Choose **More > Open wallpaper folder** to browse your files.
- Choose **Exit** to stop the app. If you have unsaved edits, choose **Return to Settings**
  or press **Esc** to keep editing. Choose **Discard and exit** to quit without saving.
  Open the app again from the Start menu.

When the gallery is hidden, minimized, or inactive, Windows can notify you about new Bing
wallpapers, refresh errors, manual refresh results, and app updates. Press **Win+N** to
review missed notifications. Select a notification to open the gallery.
For each folder, automatic checks warn once about a Bing failure until Bing succeeds.
Folder errors have their own warnings. Manual checks always report their result.

<details>
<summary><strong>Sign-in, hidden icons, and keyboard access</strong></summary>

When Windows starts Dayward Gallery at sign-in, the gallery stays hidden until you open it.
To change this behavior, open **Settings** and change **Start when I sign in**.

To keep the icon visible, open **Windows Settings > Personalization > Taskbar** and turn on
**Dayward Gallery** under **Other system tray icons**. See [Microsoft’s taskbar guide][taskbar].

To open the menu with the keyboard, press <kbd>Win</kbd> + <kbd>B</kbd>, select the Dayward Gallery
icon, then press <kbd>Shift</kbd> + <kbd>F10</kbd>.

</details>

## Updates and support

Automatic updates are on by default. See your version and update preferences in
**Settings > Startup and updates**.

<details>
<summary><strong>Check for updates or turn off automatic updates</strong></summary>

The installed app checks GitHub at startup and every 12 hours. It downloads and verifies new
stable releases, then restarts. If you have unsaved edits or the folder picker is open, the
restart waits until you close Settings. A hidden or minimized gallery restarts in the tray.
A message shows the new version.

- To turn off automatic updates, clear **Automatically update Dayward Gallery** and select **Save**.
- To check now or retry, choose **Check for and install updates** in Settings.
  **A manual check installs any available update and restarts the app.**

</details>

<details>
<summary><strong>Find logs or recover from a settings error</strong></summary>

The installed app keeps up to seven text logs in `%LOCALAPPDATA%\DaywardGallery\Logs`.
Older `.jsonl` files stay there until you remove them.

If the app cannot read its settings, choose **Open settings folder** in the startup dialog.
Repair the file or move it to use the defaults, then choose **Retry**.

</details>

<details>
<summary><strong>Uninstall Dayward Gallery</strong></summary>

Open **Windows Settings > Apps > Installed apps** or **Control Panel > Programs > Programs and Features**.
Find **Dayward Gallery**, select **Uninstall**, and confirm removal. If you have unsaved edits,
choose **Return to Settings** and select **Save** before removal.

Your photos, image history, and saved settings stay on this PC.

</details>

## Explore the code

Dayward Gallery is a .NET 10 desktop app built with Windows Presentation Foundation (WPF) and
the Model-View-ViewModel (MVVM) pattern. To see how they work together,
[follow the Save command](docs/development.md#follow-a-wpf-command) from the Settings window
to the service that stores your preferences.

[Build and run](docs/development.md#build-and-run) · [Run the tests](docs/development.md#automated-tests) ·
[Windows smoke checks](docs/smoke-checks.md)

## License and photo rights

Dayward Gallery is an independent app by Ali Torabi. Microsoft does not endorse it and has no
affiliation with the project.

The [MIT License](LICENSE.txt) covers the app. See the [third-party notices](THIRD-PARTY-NOTICES.txt)
for dependencies. In the tray menu, choose **More > About Dayward Gallery…** to see the version.
Press <kbd>Alt</kbd> + <kbd>A</kbd> for the license or <kbd>Alt</kbd> + <kbd>T</kbd> for third-party notices.

**Bing wallpapers are for personal, non-commercial use only.** Their copyright holders retain
their rights. The MIT License excludes these images. You may need permission to redistribute
them or use them commercially.

[download]: https://github.com/torabi-ali/DaywardGallery/releases/latest
[background]: https://support.microsoft.com/en-us/windows/experience/personalization/change-the-desktop-background-in-windows
[taskbar]: https://support.microsoft.com/en-us/windows/experience/personalization/customize-the-taskbar-in-windows
