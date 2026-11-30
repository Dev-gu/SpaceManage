# SpaceManage

A Windows 11 style disk space cleaner. It scans your PC for cache, temp and log files that Windows and your apps
recreate on their own, shows how much each one takes, and deletes only what you select, after you confirm.
It can also search your drives for the largest files.

## Download

Get **SpaceManage-Setup.exe** from the [latest release](https://github.com/Dev-gu/SpaceManage/releases/latest) and run it.
It installs to Program Files, adds a Start menu shortcut (and optionally a desktop one), and can be removed from
Settings > Apps like any other app. If you'd rather not install anything, download the portable `SpaceManage.exe`
from the same page instead.

## Run it

Double-click `SpaceManage.exe`. No install and no .NET runtime are needed (it is a self-contained, single-file exe
for 64-bit Windows 10 and 11). If you already have the .NET 8 Desktop Runtime, the much smaller
`SpaceManage-small.exe` build (about 400 KB) works the same way.

Because the setup and exe are not code-signed, Windows SmartScreen may say "Windows protected your PC" the first time.
Click **More info → Run anyway**.

## What it does

**Home** shows each drive's free space and how much can be cleaned.

**Cleanup** lists every location it found, grouped as Windows, Web browsers, Apps and Developer caches, with sizes.
Expand a row to see the exact folders (and open them in File Explorer). Tick what you want and press **Clean up**.
A confirmation dialog lists everything and the total before anything is deleted.

| Group | What's included | Selected by default |
|---|---|---|
| Windows | Your Temp folder and Windows\Temp (files untouched for 24 h), thumbnail cache, Windows Update downloads, Delivery Optimization files, INetCache, error reports | Yes |
| Windows | Recycle Bin, crash dump files, DirectX/GPU shader caches (games may stutter while they rebuild) | No |
| Web browsers | Chrome, Edge, Brave, Vivaldi, Opera, Firefox caches (never passwords, cookies, history or bookmarks) | Yes |
| Apps | Discord, Teams (classic), Slack, VS Code and Steam web caches | Yes |
| Apps | Adobe media cache | No |
| Developer caches | npm, Yarn, pip, NuGet HTTP, Cargo download and Go build caches | No |

Only apps that are actually installed are listed.

**Large files** searches the drives you pick for files above a size you choose (50 MB to 5 GB) and shows the 500
largest. You can filter, open the file's location, or tick files and move them to the **Recycle Bin**
(restorable). Files that belong to Windows or installed apps (Windows, Program Files, ProgramData, pagefile,
hiberfil, system files) are shown with a lock and cannot be deleted from here.

## Safety rules

- Nothing is deleted without the confirmation dialog, and "Cancel" is the default button.
- Only the known cache/temp folders above are touched. Documents, pictures, downloads and other personal files are never in scope.
- Temp folders only lose files that haven't been modified for 24 hours, so installers and apps that are running aren't disturbed.
- Files that are in use are skipped, not forced.
- Junctions and symbolic links are never followed, so cleaning can't escape a cache folder.
- A safety check refuses to clean any drive root, user profile, Windows, Program Files or similar top-level folder, even if a path resolves unexpectedly.
- The app starts without admin rights. **Restart as administrator** (bottom left) unlocks the system-wide locations (Windows\Temp, Windows Update, Delivery Optimization, system error reports, memory dumps).

## Build from source

1. Install the .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`
2. In this folder run `powershell -ExecutionPolicy Bypass -File build.ps1`
   (or `dotnet publish src\SpaceManage\SpaceManage.csproj -c Release -o publish`)
3. The exe is at `publish\SpaceManage.exe`.

To build the installer too, install [NSIS](https://nsis.sourceforge.io) and run
`makensis -DVERSION=1.0.0 installer\SpaceManage.nsi` after publishing. GitHub Actions does all of this
automatically: pushing a tag like `v1.0.1` builds the exe and setup and attaches them to a new release.

For development, open `src\SpaceManage\SpaceManage.csproj` in Visual Studio 2022 or VS Code and press F5.

## Project layout

```
src/SpaceManage/
  Core/          scanning and deleting (no UI): CleanupCatalog (what to clean), CleanupScanner,
                 LargeFileScanner, SafetyGuard, FileWalker, RecycleBin, Win32 interop
  ViewModels/    MVVM view models for Home, Cleanup, Large files and the confirm dialog
  Views/         XAML pages
  Themes/        Light/Dark colour tokens and the Fluent control styles
installer/       NSIS script for SpaceManage-Setup.exe
.github/         workflow that builds and publishes releases
```

The app follows the Windows light/dark setting and uses Mica on Windows 11 22H2 and later.
To add a new cleanup location, add an entry in `Core/CleanupCatalog.cs`.

## License

MIT
