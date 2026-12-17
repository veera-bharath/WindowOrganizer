# Window Organizer

Window Organizer is a native Windows desktop app for saving and applying app-window layouts.

## Project structure

- `WindowOrganizer.sln` is the solution entry point.
- `src/WindowOrganizer` contains the WPF app, default profiles, and icon assets.
- Build and publish outputs are generated locally and excluded from Git.

## Run

- Double-click `WindowOrganizer.bat` to run the project with the .NET 10 SDK.
- Install Inno Setup 6, then run `publish.bat` to build the self-contained Windows x64 app and `publish\WindowOrganizerSetup.exe`. The installer lets you choose the install folder, adds Start menu shortcuts, and makes `windows-organizer.exe` available on the current user's `PATH`. If Inno Setup is installed elsewhere, set the `ISCC` environment variable to its compiler path.
- The app can also be run directly from `publish\windows-organizer.exe`.

## Command line

Apply a saved profile without opening the layout editor:

```powershell
windows-organizer.exe --profile "Dev"
```

`-profile` and `-p` are accepted aliases; a profile name can also be supplied as the only argument. Profile matching is case-insensitive. The command arranges matching windows that are already open and does not launch apps.

## Profile storage

Profiles and appearance settings are saved in `%LOCALAPPDATA%\WindowOrganizer`, a per-user folder protected by the Windows account's normal file permissions. On first launch after this update, existing profile and settings files are copied from `%APPDATA%\WindowOrganizer` if the new files do not already exist. Uninstalling the app leaves this user data in place.

## Layout editor

- Add one to four tiled windows. The preview fills the display, splits into left/right halves, stacks a third window on a selectable side, and uses four quadrants for the fourth.
- Add one floating window at any time, independently of the tiled window count. Use its labeled Move and Resize handles.
- Select a preview region, then choose an installed app by name in the side panel. The catalog combines Windows app registrations, Start Menu shortcuts, and installed desktop-app entries.
- Applying a profile arranges matching open windows and skips apps that do not currently have an available open window; it does not launch apps.
- Drag shared tile boundaries to resize the regions. Two-, three-, and four-window layouts retain their custom proportions in the profile.
- Select a display and apply the layout.
- Choose System, Light, or Dark appearance; System is the default and follows the Windows app theme.
- Profiles are saved to `%LOCALAPPDATA%\WindowOrganizer\profiles.json`.
