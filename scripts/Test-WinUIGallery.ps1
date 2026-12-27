# Run on an interactive Windows desktop. Only the isolated Debug build is started.
param([switch] $Keyboard)

$ErrorActionPreference = 'Stop'
if ($Keyboard) { Add-Type -AssemblyName System.Windows.Forms }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$project = Join-Path $PSScriptRoot '../src/DaywardGallery.csproj'
$output = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../artifacts/winui-desktop'))
dotnet build $project -c Debug --artifacts-path $output -m:1 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'WinUI build failed.' }

$bin = Join-Path $output 'bin/DaywardGallery/debug_win-x64'
$data = Join-Path $bin 'DaywardGallery.Dev'
$photos = Join-Path $output ([guid]::NewGuid().ToString('N'))
$currentFolder = $photos
New-Item $data, $photos -ItemType Directory -Force | Out-Null
@{
    ApplicationSettings = @{
        BasePath = $photos
        AutomaticBingDownloads = $false
        AutomaticUpdates = $false
        RunOnStartup = $false
    }
} | ConvertTo-Json | Set-Content "$data/appsettings.json" -Encoding UTF8

$bitmap = New-Object Drawing.Bitmap(120, 80)
$album = Join-Path $photos 'Mixed photos'
New-Item "$album/Nested" -ItemType Directory | Out-Null
try {
    # Give every row a distinct sort position, even on a fast disk.
    $now = [DateTime]::UtcNow
    1..85 | ForEach-Object {
        $bitmap.Save("$photos/sample$_.png", [Drawing.Imaging.ImageFormat]::Png)
        (Get-Item "$photos/sample$_.png").LastWriteTimeUtc = $now.AddMinutes(-$_)
    }
    1..21 | ForEach-Object { $bitmap.Save("$album/photo$_.png", [Drawing.Imaging.ImageFormat]::Png) }
    $bitmap.Save("$album/older.bmp", [Drawing.Imaging.ImageFormat]::Bmp)
    $bitmap.Save("$album/newest.jpg", [Drawing.Imaging.ImageFormat]::Jpeg)
    $bitmap.Save("$album/Nested/ignored.jpg", [Drawing.Imaging.ImageFormat]::Jpeg)
    Set-Content "$album/ignored.txt" 'Not a photo'
    (Get-Item "$album/newest.jpg").LastWriteTimeUtc = [DateTime]::UtcNow.AddMinutes(1)
}
finally {
    $bitmap.Dispose()
}

function Wait-GalleryControl([string] $Name, [bool] $Enabled = $true) {
    $match = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $Name)
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        if ($app.HasExited) { throw "Gallery exited with code $($app.ExitCode)." }
        $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $processFilter)
        foreach ($window in $windows) {
            $element = $window.FindFirst('Subtree', $match)
            if ($element -and $element.Current.IsEnabled -eq $Enabled) { return $element }
        }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    $names = foreach ($window in $windows) {
        $window.FindAll('Subtree', [Windows.Automation.Condition]::TrueCondition) |
            ForEach-Object { $_.Current.Name } | Select-Object -First 35
    }
    throw "Could not find '$Name' with IsEnabled=$Enabled. Found $names."
}

function Invoke-GalleryButton([string] $Name) {
    $button = Wait-GalleryControl $Name
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

Add-Type -Name WindowIcon -Namespace GalleryProbe -MemberDefinition @'
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr kind, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
'@

function Send-GalleryKeys($Window, [string] $Keys, [switch] $KeepFocus) {
    # SendKeys targets the foreground window, which can change during the test.
    if (!$KeepFocus) { $Window.SetFocus() }
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    if ($handle -eq [IntPtr]::Zero -or [GalleryProbe.WindowIcon]::GetForegroundWindow() -ne $handle) {
        throw "Expected $($Window.Current.Name) in the foreground before sending $Keys."
    }
    [Windows.Forms.SendKeys]::SendWait($Keys)
}

function Assert-TitleIcon($Window) {
    # WM_GETICON, ICON_SMALL is the icon Windows displays in the title bar.
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    $icon = [GalleryProbe.WindowIcon]::SendMessage($handle, 0x7F, [IntPtr]::Zero, [IntPtr]::Zero)
    if ($icon -eq [IntPtr]::Zero) { throw "Missing title bar icon on $($Window.Current.Name)." }
}

function Assert-PhotoActions {
    $primary = (Wait-GalleryControl 'Set as wallpaper').Current
    $folder = (Wait-GalleryControl 'Show in folder').Current
    $left = $primary.BoundingRectangle
    $right = $folder.BoundingRectangle
    if ($primary.IsOffscreen -or $folder.IsOffscreen -or $left.Height -lt 39 -or
        $right.Height -lt 39 -or $left.Right -ge $right.Left -or
        $left.Top -ge $right.Bottom -or $right.Top -ge $left.Bottom -or
        !$gallery.Current.BoundingRectangle.Contains($right)) {
        throw "Expected visible photo actions on one row. Wallpaper $left, folder $right."
    }
}

function Assert-LibraryToolbar([switch] $Compact) {
    $searchBox = (Wait-GalleryControl 'Search wallpapers').Current.BoundingRectangle
    $count = (Wait-GalleryControl '85 wallpapers').Current.BoundingRectangle
    $source = (Wait-GalleryControl 'Filter by photo source').Current.BoundingRectangle
    $refresh = (Wait-GalleryControl 'Refresh').Current.BoundingRectangle
    $settings = (Wait-GalleryControl 'Settings').Current.BoundingRectangle
    if ($count.Left -lt $searchBox.Left -or $count.Right -gt $source.Left -or
        $count.Bottom -le $source.Top -or $count.Top -ge $source.Bottom -or
        $source.Right -gt $searchBox.Right -or $source.Bottom -gt $searchBox.Top -or
        ($Compact -and $source.Top -lt $refresh.Bottom) -or
        (!$Compact -and ($source.Right -gt $refresh.Left -or $source.Top -ge $refresh.Bottom))) {
        throw "Expected count and source together above search. Compact $Compact, count $count, source $source, refresh $refresh, search $searchBox."
    }
    if ($refresh.Left -lt $searchBox.Left -or $refresh.Right -gt $settings.Left -or
        $settings.Right -gt $searchBox.Right -or $refresh.Bottom -gt $searchBox.Top -or
        $settings.Bottom -gt $searchBox.Top) {
        throw "Expected Refresh and Settings above the library. Refresh $refresh, Settings $settings, search $searchBox."
    }
}

function Get-PhotoName([string] $File) {
    $item = Get-Item -LiteralPath $File
    return "$($item.Name), $($item.LastWriteTime.ToString('D'))"
}

function Assert-SelectedPhoto([string] $Expected, $Selection) {
    $Expected = Get-PhotoName (Join-Path $currentFolder $Expected)
    if (!$Selection) {
        $list = Wait-GalleryControl 'Wallpapers'
        $Selection = $list.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern)
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(3)
    do {
        $rows = $Selection.Current.GetSelection()
        $name = if ($rows.Count -eq 1) { $rows[0].Current.Name }
        if ($name -eq $Expected) { return }
        Start-Sleep -Milliseconds 50
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Expected the selected row to announce '$Expected', got '$name'."
}

# The first attempt must fail. Retry uses a valid replacement without a refresh.
Set-Content -LiteralPath "$photos/sample85.png" -Value 'damaged'
(Get-Item -LiteralPath "$photos/sample85.png").LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-1)
$environment = $env:DOTNET_ENVIRONMENT
try {
    $env:DOTNET_ENVIRONMENT = 'Development'
    # Manual refresh checks Bing even with automatic downloads off. Keep the fixture local.
    $httpsProxy = $env:HTTPS_PROXY
    $noProxy = $env:NO_PROXY
    try {
        $env:HTTPS_PROXY = 'http://127.0.0.1:9'
        $env:NO_PROXY = $null
        $app = Start-Process "$bin/DaywardGallery.exe" -PassThru -WindowStyle Hidden
    }
    finally {
        $env:HTTPS_PROXY = $httpsProxy
        $env:NO_PROXY = $noProxy
    }
    $processFilter = New-Object Windows.Automation.PropertyCondition(
        [Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
    Wait-GalleryControl '85 wallpapers' | Out-Null
    $gallery = Wait-GalleryControl 'Dayward Gallery Dev'
    Assert-TitleIcon $gallery
    $resize = $gallery.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern)
    $bounds = $gallery.Current.BoundingRectangle
    $resize.Resize(320, 300)
    Invoke-GalleryButton 'List'
    Assert-LibraryToolbar -Compact
    Invoke-GalleryButton 'Preview'
    Assert-PhotoActions
    if ($Keyboard) {
        Send-GalleryKeys $gallery '^f'
        $field = Wait-GalleryControl 'Search wallpapers'
        if (!$field.Current.HasKeyboardFocus) { throw 'Ctrl+F did not focus compact search.' }
        Assert-LibraryToolbar -Compact
        Write-Host 'Verified Ctrl+F from compact Preview.'
    }
    $resize.Resize($bounds.Width, $bounds.Height)
    Assert-LibraryToolbar
    Write-Host 'Verified compact gallery navigation.'
    $help = (Wait-GalleryControl 'Refresh').Current.HelpText
    # The isolated Debug database can retain a successful check from an earlier run.
    if ($help -notmatch 'Folder scanned .+' -or
        $help -notmatch 'No successful Bing check recorded|Last successful Bing check .+') {
        throw "Missing scan or Bing history in Refresh help text. Found '$help'."
    }
    # A visible row can still have a valid thumbnail after the file becomes unreadable.
    Set-Content -LiteralPath "$photos/sample2.png" -Value 'damaged'
    (Get-Item "$photos/sample2.png").LastWriteTimeUtc = $now.AddMinutes(-2)
    (Wait-GalleryControl (Get-PhotoName "$photos/sample2.png")).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-SelectedPhoto 'sample2.png'
    Wait-GalleryControl 'Retry preview' | Out-Null
    Wait-GalleryControl 'Set as wallpaper' $false | Out-Null
    Copy-Item -LiteralPath "$photos/sample1.png" -Destination "$photos/sample2.png" -Force
    (Get-Item "$photos/sample2.png").LastWriteTimeUtc = $now.AddMinutes(-2)
    Invoke-GalleryButton 'Retry preview'
    Assert-PhotoActions
    (Wait-GalleryControl (Get-PhotoName "$photos/sample1.png")).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-SelectedPhoto 'sample1.png'
    Write-Host 'Verified that a visible thumbnail cannot enable a damaged preview.'

    if ($Keyboard) {
        $field.SetFocus()
        Send-GalleryKeys $gallery '{TAB}' -KeepFocus
        $list = Wait-GalleryControl 'Wallpapers'
        $selection = $list.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern)
        Assert-SelectedPhoto 'sample1.png' $selection
        if (!$selection.Current.GetSelection()[0].Current.HasKeyboardFocus) {
            throw 'Tab from empty search did not focus the selected photo.'
        }
        foreach ($index in 2..85) {
            Send-GalleryKeys $gallery '{DOWN}' -KeepFocus
            Assert-SelectedPhoto "sample$index.png" $selection
        }
        Wait-GalleryControl 'Retry preview' | Out-Null
        Send-GalleryKeys $gallery 'sample42' -KeepFocus
        Assert-SelectedPhoto 'sample42.png'
        Assert-PhotoActions
        Write-Host 'Verified Tab from search, arrow navigation through all 85 rows and filename prefix selection.'
    }
    $search = (Wait-GalleryControl 'Search wallpapers').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $search.SetValue('SAMPLE1.')
    Wait-GalleryControl '1 wallpaper' | Out-Null
    Assert-PhotoActions
    Assert-SelectedPhoto 'sample1.png'

    # Only change the generated test file. Never invoke the desktop wallpaper command.
    Rename-Item -LiteralPath "$photos/sample1.png" -NewName 'offline.tmp'
    Wait-GalleryControl 'Show in folder' $false | Out-Null
    Wait-GalleryControl 'Set as wallpaper' $false | Out-Null
    Rename-Item -LiteralPath "$photos/offline.tmp" -NewName 'sample1.png'
    Wait-GalleryControl 'Set as wallpaper' | Out-Null
    $search.SetValue('sample85.')
    Wait-GalleryControl 'Retry preview' | Out-Null
    Wait-GalleryControl 'Set as wallpaper' $false | Out-Null
    Copy-Item -LiteralPath "$photos/sample2.png" -Destination "$photos/sample85.png" -Force
    Invoke-GalleryButton 'Retry preview'
    Wait-GalleryControl 'Set as wallpaper' | Out-Null
    $search.SetValue('absent')
    Wait-GalleryControl '0 wallpapers' | Out-Null
    Wait-GalleryControl 'No matching photos' | Out-Null
    Invoke-GalleryButton 'Clear search'
    Wait-GalleryControl '85 wallpapers' | Out-Null
    $filter = Wait-GalleryControl 'Filter by photo source'
    if (!$filter.Current.IsKeyboardFocusable) { throw 'The source filter must accept keyboard focus.' }
    $menu = $filter.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    foreach ($source in 'Bing', 'Local', 'All') {
        Write-Host "Selecting $source."
        if ($Keyboard) {
            $filter.SetFocus()
            Send-GalleryKeys $gallery '%{DOWN}' -KeepFocus
            Wait-GalleryControl $source | Out-Null
            $key = if ($source -eq 'All') { '{HOME}' } else { '{DOWN}' }
            Send-GalleryKeys $gallery $key -KeepFocus
            Send-GalleryKeys $gallery '{ENTER}' -KeepFocus
        }
        else {
            $menu.Expand()
            $option = Wait-GalleryControl $source
            $option.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $menu.Collapse()
        }
        $selected = $filter.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
        if ($selected.Count -ne 1 -or $selected[0].Current.Name -ne $source) {
            throw "Expected the source filter to select '$source'."
        }
        if ($source -eq 'Bing') {
            Wait-GalleryControl 'No matching photos' | Out-Null
        }
        else {
            Wait-GalleryControl '85 wallpapers' | Out-Null
        }
    }
    Write-Host 'Verified search, source filters, preview readiness and missing-file recovery.'

    if ($Keyboard) { Send-GalleryKeys $gallery '%e' }
    else { Invoke-GalleryButton 'Settings' }
    $settingsWindow = Wait-GalleryControl 'Dayward Gallery Dev settings'
    Assert-TitleIcon $settingsWindow
    Wait-GalleryControl 'Check for and install updates' $false | Out-Null
    Wait-GalleryControl 'Start when I sign in' $false | Out-Null
    $save = Wait-GalleryControl 'Save' $false
    $cancel = Wait-GalleryControl 'Cancel'
    if ($save.Current.IsOffscreen -or $cancel.Current.IsOffscreen) {
        throw 'Save and Cancel must be visible without scrolling Settings.'
    }
    Invoke-GalleryButton "Browse$([char]0x2026)"
    $picker = Wait-GalleryControl 'Choose a wallpaper folder'
    if ($Keyboard) { Send-GalleryKeys $picker '{ESC}' }
    else { $picker.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    Wait-GalleryControl 'Save' $false | Out-Null
    Write-Host 'Verified native folder picker cancellation.'
    $pathField = Wait-GalleryControl 'Wallpaper folder'
    $pathValue = $pathField.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $initialPath = $pathValue.Current.Value
    $pathValue.SetValue("$photos/sample1.png")
    $settingsSize = $settingsWindow.Current.BoundingRectangle
    $settingsResize = $settingsWindow.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern)
    $settingsResize.Resize($settingsSize.Width, 300)
    (Wait-GalleryControl 'About').SetFocus()
    Invoke-GalleryButton 'Save'
    $errorLabel = Wait-GalleryControl 'A file already uses this path. Choose a folder instead.'
    # UI Automation can see the text before WinUI finishes focus and scrolling.
    $deadline = [DateTime]::UtcNow.AddSeconds(3)
    while (!$pathField.Current.HasKeyboardFocus -or $errorLabel.Current.IsOffscreen) {
        if ([DateTime]::UtcNow -ge $deadline) {
            throw "Invalid Save left folder focus=$($pathField.Current.HasKeyboardFocus), error offscreen=$($errorLabel.Current.IsOffscreen)."
        }
        Start-Sleep -Milliseconds 50
    }
    $settingsResize.Resize($settingsSize.Width, $settingsSize.Height)
    $pathValue.SetValue($initialPath)
    Wait-GalleryControl 'Save' $false | Out-Null
    Write-Host 'Verified folder error visibility and keyboard focus.'
    $draft = Wait-GalleryControl 'Download Bing wallpapers automatically'
    $draft.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Wait-GalleryControl 'Save' | Out-Null
    Invoke-GalleryButton 'About'
    Invoke-GalleryButton 'Third-party notices'
    Invoke-GalleryButton 'App license'
    $about = Wait-GalleryControl 'About Dayward Gallery'
    Assert-TitleIcon $about
    $about.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    # Exercise placement changes immediately before closing a reopened window.
    Invoke-GalleryButton 'About'
    $about = Wait-GalleryControl 'About Dayward Gallery'
    $about.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern).Resize(640, 480)
    $about.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Invoke-GalleryButton 'Cancel'
    if ((Get-Content "$data/appsettings.json" -Raw | ConvertFrom-Json).ApplicationSettings.AutomaticBingDownloads) {
        throw 'Cancel persisted the draft.'
    }
    Write-Host 'Verified Settings and About controls.'

    Invoke-GalleryButton 'Settings'
    Invoke-GalleryButton "Browse$([char]0x2026)"
    $picker = Wait-GalleryControl 'Choose a wallpaper folder'
    $folder = Wait-GalleryControl 'Mixed photos'
    $folder.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    # The native confirmation button has a localized caption. IDOK is always 1.
    $confirm = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty, '1')
    $confirmButton = $picker.FindFirst('Descendants', $confirm)
    if ($Keyboard) {
        $confirmButton.SetFocus()
        Send-GalleryKeys $picker '{ENTER}' -KeepFocus
    }
    else { $confirmButton.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
    Wait-GalleryControl $album | Out-Null
    Invoke-GalleryButton 'Save'
    Wait-GalleryControl '23 wallpapers' | Out-Null
    $currentFolder = $album
    Wait-GalleryControl 'Set as wallpaper' | Out-Null
    Assert-SelectedPhoto 'newest.jpg'
    if ((Get-ChildItem $photos -Filter '*.png').Count -ne 85) { throw 'Original files changed.' }
    Write-Host 'Verified folder selection, mixed formats, direct files only and newest selection.'

    Copy-Item -LiteralPath "$album/older.bmp" -Destination "$album/added.bmp"
    (Get-Item "$album/added.bmp").LastWriteTimeUtc = $now.AddMinutes(5)
    if ($Keyboard) { Send-GalleryKeys $gallery '{F5}' }
    else { Invoke-GalleryButton 'Refresh' }
    Wait-GalleryControl '24 wallpapers' | Out-Null
    Wait-GalleryControl 'Refresh' | Out-Null
    Wait-GalleryControl 'Retry folder scan' | Out-Null
    Assert-SelectedPhoto 'newest.jpg'
    Assert-PhotoActions

    Rename-Item -LiteralPath "$album/added.bmp" -NewName 'removed.tmp'
    if ($Keyboard) { Send-GalleryKeys $gallery '%r' }
    else { Invoke-GalleryButton 'Refresh' }
    Wait-GalleryControl '23 wallpapers' | Out-Null
    Wait-GalleryControl 'Refresh' | Out-Null
    Wait-GalleryControl 'Retry folder scan' | Out-Null
    Assert-SelectedPhoto 'newest.jpg'
    Assert-PhotoActions
    Write-Host 'Verified local counts and selection after adding and removing a newer photo.'

    # Simulate Explorer's NotifyIcon callbacks only for this isolated process.
    Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class TrayProbe {
    delegate bool Callback(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr id, IntPtr data);
    public static void Click(int process, int mouseMessage) {
        EnumWindows((window, state) => {
            int id;
            GetWindowThreadProcessId(window, out id);
            if (id == process) {
                var name = new StringBuilder(256);
                GetClassName(window, name, name.Capacity);
                if (name.ToString().StartsWith("WindowsForms10.Window.")) {
                    PostMessage(window, 0x800, (IntPtr)1, (IntPtr)mouseMessage);
                }
            }
            return true;
        }, IntPtr.Zero);
    }
}
'@
    [TrayProbe]::Click($app.Id, 0x202)
    Start-Sleep -Milliseconds 1100
    $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $processFilter)
    if ($windows.Count -ne 1 -or $windows[0].Current.Name -ne 'Dayward Gallery Dev') {
        throw 'A single left-click should leave only the gallery visible.'
    }
    [TrayProbe]::Click($app.Id, 0x205)
    Invoke-GalleryButton 'About'
    $about = Wait-GalleryControl 'About Dayward Gallery'
    $about.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Write-Host 'Verified single-click and About from the tray menu.'
    [TrayProbe]::Click($app.Id, 0x205)
    Invoke-GalleryButton 'Hide to tray'
    [TrayProbe]::Click($app.Id, 0x202)
    Start-Sleep -Milliseconds 1100
    if ([Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $processFilter)) {
        throw 'A single left-click should leave the gallery hidden.'
    }
    # The offline refresh reports its result through Windows while the gallery is hidden.
    [TrayProbe]::Click($app.Id, 0x205)
    Invoke-GalleryButton 'Refresh'
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 150
        $icon = Get-ChildItem -LiteralPath $data -Filter 'DaywardGallery.Dev.*.notification.png' |
            Where-Object { $_.LastWriteTimeUtc -ge $now } | Select-Object -First 1
    } while (!$icon -and [DateTime]::UtcNow -lt $deadline)
    if (!$icon -or (Get-FileHash -LiteralPath $icon.FullName).Hash -ne
        (Get-FileHash -LiteralPath "$PSScriptRoot/../src/Resources/logo.png").Hash) {
        throw 'Windows notification registration did not write the application logo.'
    }
    Write-Host 'Verified the notification icon for the development profile.'
    [TrayProbe]::Click($app.Id, 0x205)
    Invoke-GalleryButton 'Show gallery'
    Assert-SelectedPhoto 'newest.jpg'
    Write-Host 'Verified tray hide and restore.'
    # First button up, double-click, second button up.
    foreach ($message in 0x202, 0x203, 0x202) { [TrayProbe]::Click($app.Id, $message) }
    Start-Sleep -Milliseconds 1100
    if ([Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $processFilter)) {
        throw 'Double-click should hide the gallery without opening another window.'
    }
    [TrayProbe]::Click($app.Id, 0x205)
    Wait-GalleryControl 'Show gallery' | Out-Null
    Invoke-GalleryButton 'Exit'
    if (!$app.WaitForExit(5000) -or $app.ExitCode -ne 0) { throw 'Tray exit failed.' }
    Write-Host 'Verified tray double-click and exit.'
}
finally {
    $env:DOTNET_ENVIRONMENT = $environment
    # Closing the main window only hides it in the tray.
    if ($app -and !$app.HasExited) {
        $app.Kill()
        $app.WaitForExit()
    }
}
