# Dayward Gallery

[![Build workflow status][build-badge]][build]
[![Latest stable release][release-badge]][download]

Dayward Gallery is a wallpaper gallery for Windows 11. Browse your photos, set one as your desktop
background, or use your photo folder for a Windows slideshow. The app adds new daily wallpapers
from Bing. It is an independent app by Ali Torabi.

The project also shows how to build a working Windows Presentation Foundation (WPF) app with
the Model-View-ViewModel (MVVM) pattern. To see how the parts fit together,
[follow the Save command](docs/development.md#follow-a-wpf-command) from the Settings window
to the code that saves your preferences.

**[Windows x64 releases][download]** · [Report an issue][issues]

See [what changed in version 1.3.3](docs/release-notes/1.3.3.md) for changes to tray clicks,
diagnostic logs, and upgrade instructions.

| At a glance | Details |
| --- | --- |
| **Platform** | Windows 11 (x64) |
| **Photo formats** | JPEG, PNG, BMP |

## Get started

1. Open a release and download **DaywardGallery.exe** under **Assets**.
2. Run the file and confirm installation for your Windows account. **Start when I sign in** is
   selected by default. Clear it to turn off automatic startup. The installer includes .NET.
3. Keep the default `Pictures\DaywardGallery` folder or open **Settings** (the gear icon).
   Choose **Browse…** or paste a full path into **Wallpaper folder**, then select **Save**.
   You can leave the quotation marks that File Explorer adds with **Copy as path**.
4. Select a photo in the gallery and choose **Set as wallpaper** to apply it.

## Browse the gallery

The gallery lists JPEG, PNG, and BMP files directly in the selected folder, most recently
modified first. Changing folders leaves your photos in place. The number beside **Wallpapers**
counts all supported files in that folder, including photos the list has yet to load.

Scroll or use the arrow keys to load more photos. Select a photo to preview it and see its date.
With the list in focus, type the start of a displayed name to select a loaded photo. Use the
Bing title if the list shows one. Otherwise, use the filename.

| Gallery shortcut | Action |
| --- | --- |
| **Alt+R** | Refresh the folder and check Bing |
| **Alt+E** | Open Settings |
| **Alt+S** | Set the selected photo as wallpaper |
| **Alt+D** | Select the file in File Explorer (**Show in folder**) |
| **Alt+P** | Open **Photo source** when available |

Point to **Refresh wallpapers** to see the current status or the last check time.
If you delete the selected file, refresh selects the photo at the same position or the last
remaining photo. If the folder is empty, the gallery shows its path and the supported formats.
If the folder becomes unavailable, reconnect it and choose **Retry**, or use **Choose folder…**.

The gallery, Settings, and About follow the Windows app color mode. You can resize or snap
each window. Each remembers its size and position. If you disconnect its monitor, the window
opens on an available screen.

## Set up a Windows slideshow

1. Choose **Settings** in the gallery or the tray menu.
2. Select **Copy path** to copy the full folder path without saving your edits.
3. Choose **Open Windows Background settings**. The app saves your edits before opening Settings.
4. In **Personalization > Background**, select **Slideshow**, choose the copied folder, and set
   how often Windows changes the picture. [Microsoft background settings guide][background]

## Daily wallpapers and photo sources

The first Bing check downloads up to 15 available wallpapers into the active wallpaper folder.
The app catches up on missed days the next time it starts, while those wallpapers are still
available from Bing. It checks every 12 hours while running, even if the gallery is hidden.
The app retries a failed check in about 15 minutes. To check immediately, choose **Retry**,
press **Alt+R**, or choose **Refresh wallpapers** in the gallery or the tray menu.

When a photo has source details, the preview shows its title, caption, credit, and publication
date where available. If Bing omits the title or supplies `Info`, the gallery shows the dated
filename. Open **Photo source** to browse the available Bing links. Choose
**Copy copyright text** to copy the caption and credit as plain text. Saved details remain available
offline. The app can add details to older downloads while Bing still lists them and the JPEG matches.

### Bing wallpaper rights

The copyright holders retain their rights to Bing wallpapers. Dayward Gallery's MIT License
does not cover these images.

Bing wallpapers are for personal, non-commercial use only. You may need permission from the
copyright holders to redistribute the images or use them commercially.

Dayward Gallery is an independent app and is not affiliated with or endorsed by Microsoft.

## Use the system tray

Start the app from the Start menu. A single left-click on the tray icon does nothing.
Double-click the tray icon to hide the gallery or restore it if it is hidden or minimized.
The title bar **X** and **Hide to tray** keep the app running.
Right-click the icon to open the tray menu. Choose **More > Open wallpapers folder** to browse
your files or **Exit** to stop the app.
To use the tray menu with the keyboard, press **Win+B**, select the Dayward Gallery icon,
and press **Shift+F10**.

While Dayward Gallery runs, it scans local files every five minutes. The tray tooltip shows
the refresh status. If Windows starts the app at sign-in, the gallery stays hidden until you
open it. To change the sign-in choice, open **Settings…** and use **Start when I sign in**.

If Windows puts the icon in the hidden icon menu, open **Settings > Personalization > Taskbar**.
Under **Other system tray icons**, turn on **Dayward Gallery**. [Microsoft taskbar guidance][taskbar]

## Update and uninstall

Automatic updates are on by default. The installed app checks GitHub at startup and every 12 hours.
It downloads and verifies new stable releases, then restarts automatically. If you have unsaved
edits in Settings or the folder picker is open, the restart waits until you close Settings.
If the gallery was hidden or minimized, it restarts in the tray. A message shows the new version.

Open **Settings > Startup and updates** to see your version. To turn off automatic updates,
clear **Automatically update Dayward Gallery** and select **Save**. To check now or retry a
failed update, select **Check for app updates** here or under **More** in the tray menu.
**A manual check also installs an available update and restarts the app.**

To remove the app, open **Windows Settings > Apps > Installed apps** or
**Control Panel > Programs > Programs and Features**. Find **Dayward Gallery**, select
**Uninstall**, and confirm removal. Your saved settings, image history, and photos stay on this PC.
If you have unsaved edits, choose **Return to Settings** and select **Save** before removal.

## Support and development

Choose **More > About Dayward Gallery…** from the tray menu to see your version.
Use **Alt+A** for **App license** and **Alt+T** for **Third-party notices**.
The installed app keeps up to seven text log files in `%LOCALAPPDATA%\DaywardGallery\Logs`.
Older `.jsonl` logs remain in the folder until you remove them.
If the app cannot read its settings, choose **Open settings folder** in the startup dialog. Repair
the file or move it to use the defaults, then choose **Retry**.

Build and test the app with the [development guide](docs/development.md) and
[Windows smoke checks](docs/smoke-checks.md).

[MIT License](LICENSE.txt) · [Third-party notices](THIRD-PARTY-NOTICES.txt)

[build]: https://github.com/torabi-ali/DaywardGallery/actions/workflows/build.yml
[build-badge]: https://github.com/torabi-ali/DaywardGallery/actions/workflows/build.yml/badge.svg
[release-badge]: https://img.shields.io/github/v/release/torabi-ali/DaywardGallery
[download]: https://github.com/torabi-ali/DaywardGallery/releases/latest
[issues]: https://github.com/torabi-ali/DaywardGallery/issues
[background]: https://support.microsoft.com/en-us/windows/experience/personalization/change-the-desktop-background-in-windows
[taskbar]: https://support.microsoft.com/en-us/windows/experience/personalization/customize-the-taskbar-in-windows
