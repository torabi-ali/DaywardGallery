# DaywardGallery agent guide

Dayward Gallery is an unpackaged WinUI 3 application for downloading Bing wallpapers, browsing local photos,
and setting up a Windows wallpaper or slideshow.
`src/DaywardGallery.csproj` targets `net10.0-windows10.0.26100.0` and requires
Windows 10 22H2 (build 19045) or later on x64.

The project demonstrates WinUI 3 and MVVM in a working app. Keep the code easy to follow and
preserve existing features when simplifying it. Keep layout and window interactions in the
views, expose state and commands through view models, and use services for data access.
See the [Settings example](docs/development.md#follow-a-winui-command).

| Folder | Where to work |
| --- | --- |
| `src/Presentation/` | WinUI views in `Gallery/`, settings logic in `Settings/`, notices in `About/` and MVVM types in `Common/`. |
| `src/Services/Wallpapers/` | Bing downloader and local wallpaper index. |
| `src/Services/Settings/` | Settings model, validation, and user file storage. |
| `src/Resources/` | Application manifest, executable icon, and README logo. |
| `src/Data/` | EF Core context and design-time factory, models, and migrations. |
| `src/Infrastructure/Windows/` | Installation, updates, tray icon, registry, and native calls. |
| `tests/` | MSTest coverage organized by source folder. |
| `docs/` | Development guide, smoke checks, and release procedure. |

`src/Program.cs` coordinates startup, loads settings, and applies SQLite migrations.
`src/Infrastructure/StartupExtensions.cs` registers services and configures Serilog.
`src/App.cs` starts WinUI. `GalleryWindow.Lifetime.cs` manages the windows and system tray.
`src/Infrastructure/GlobalUsings.cs` contains the app's explicit global imports. The SDK supplies
the implicit imports.

- Start with a short, ordered checklist. Read the affected code, keep changes focused, and
  follow `.editorconfig` and the conventions in nearby files. Use file-scoped namespaces,
  four-space C# indentation, and braces on their own lines.
- Record future work in `TASKS.md`. Update tickets as work progresses and move
  completed tickets to Done.
- Reuse `BaseViewModel`, `RelayCommand`, and the existing bindings. Use the WinUI dispatcher queue
  to update bound collections from background work.
- Use `IBingDownloaderService` in `MainViewModel`. Handle [Bing download](docs/development.md#bing-downloads)
  flags independently so a partial failure still shows new photos and updated credits.
- `WallpaperLibrary` indexes files directly in the selected folder, newest modification first.
  Leave source files in place. Keep unchanged rows out of EF Core change tracking and preserve
  the SQLite index if a scan fails or is canceled.
- `WallpaperImage` decodes previews and thumbnails off the UI thread. Keep stale results out
  of recycled rows and the preview.
  See [gallery scans and image loading](docs/development.md#gallery-scans-and-image-loading).
- `StartupExtensions` binds defaults from the embedded `src/appsettings.json` and, in Development,
  `src/appsettings.Development.json`. `SettingService` loads and saves overrides in the active app data folder.
  See the [data paths](docs/development.md#build-and-run) and
  [defaults](docs/development.md#application-settings). Update defaults when adding, renaming,
  or changing a setting.
- Keep EF Core operations sequential when they share the singleton `ApplicationDbContext`.
  Add an EF Core migration in `src/Data/Migrations/` for schema changes.
- Keep installed app data in `%LOCALAPPDATA%\DaywardGallery` and the executable in
  `%LOCALAPPDATA%\Programs\DaywardGallery`.
  See [Uninstall from Windows](docs/development.md#uninstall-from-windows).
- Run `dotnet build .\DaywardGallery.slnx` and `dotnet test .\DaywardGallery.slnx --no-build`
  from the repository root. Run `Test-WinUIGallery.ps1` on an interactive desktop. Follow the relevant [manual smoke checks](docs/smoke-checks.md).
  Review the final diff and report any checks you could not run. Keep generated build and
  installer output, databases, logs, and downloaded images out of commits.

When asked to **prepare the next release**, follow the [release procedure](docs/releasing.md).
Prepare the version, release notes, verified commit, and local annotated tag. A request to
**publish** authorizes the tag push that starts the GitHub release workflow.

See the [development guide](docs/development.md) for run, migration, and packaging commands.

## Commit messages

Use the same format when you suggest a commit message or create a commit.

1. Write a short subject in the form `<type>: <summary>`. Choose the type that best describes
   the main change, such as `feat`, `fix`, `refactor`, `docs`, `test`, `build`, `ci`, or `chore`.
   For a release, use `Release vX.Y.Z: <summary>`.
2. Leave one blank line. Use a short `- ` bullet for each distinct change. Put user-visible
   changes first, then implementation details, tests, and documentation. For a release,
   mention the version and release notes in the last bullet.
3. Start the summary and each bullet with an imperative verb. Omit final periods.
   Group related edits and include only changes in the commit.

```text
Release v1.3.1: improve tray controls and automate app updates

- Let users double-click the tray icon to hide or restore the gallery
- Restart after verified updates when there are no unsaved settings
- Add tests for update failures and recovery
- Set the version to 1.3.1 and add release notes
```
