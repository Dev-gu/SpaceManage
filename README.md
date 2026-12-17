# SpaceManage

A Windows 11 style disk space cleaner for **Windows and macOS**. It scans your computer for cache, temp and log
files that the system and your apps recreate on their own, shows how much each one takes, and deletes only what
you select, after you confirm. It can also search for your largest files.

## Download

Go to the [latest release](https://github.com/Dev-gu/SpaceManage/releases/latest) and pick the file for your computer:

| Your computer | Download |
|---|---|
| Windows 10 / 11 (64-bit) | **SpaceManage-Setup.exe** (installer) or `SpaceManage.exe` (portable, no install) |
| Mac with Apple silicon (M1 and later) | **SpaceManage-mac-apple-silicon.dmg** |
| Mac with an Intel processor | **SpaceManage-mac-intel.dmg** |

Not sure which Mac you have? Apple menu > **About This Mac**: "Chip: Apple M…" means Apple silicon, "Processor: Intel" means Intel.

Nothing else needs to be installed: each download includes everything it needs.

### Windows

Run **SpaceManage-Setup.exe**. It installs to Program Files, adds a Start menu shortcut (and optionally a desktop
one), and can be removed from Settings > Apps like any other app. The portable `SpaceManage.exe` runs from anywhere.

The files aren't code-signed, so SmartScreen may say "Windows protected your PC" the first time.
Click **More info > Run anyway**.

### Mac

Open the .dmg and drag **SpaceManage** onto **Applications**. The app isn't notarized by Apple, so the first time
you open it macOS says it can't verify the app:

1. Click **Done** (or **OK**).
2. Open **System Settings > Privacy & Security**, scroll down and click **Open Anyway** next to the SpaceManage message.
3. Confirm with **Open**. After that it opens normally.

(Terminal alternative: `xattr -dr com.apple.quarantine /Applications/SpaceManage.app`)

To let SpaceManage measure and empty your Trash, add it under **System Settings > Privacy & Security > Full Disk
Access**. Everything else works without it.

## What it does

**Home** shows each disk's free space and how much can be cleaned.

**Cleanup** lists every location it found, grouped by system (Windows or macOS), Web browsers, Apps and Developer
caches, with sizes. Expand a row to see the exact folders (and open them in File Explorer or Finder). Tick what you want and press **Clean up**.
A confirmation dialog lists everything and the total before anything is deleted.

| Group | What's included | Selected by default |
|---|---|---|
| Windows | Your Temp folder and Windows\Temp (files untouched for 24 h), thumbnail cache, Windows Update downloads, Delivery Optimization files, INetCache, error reports | Yes |
| Windows | Recycle Bin, crash dump files, DirectX/GPU shader caches (games may stutter while they rebuild) | No |
| Web browsers | Chrome, Edge, Brave, Vivaldi, Opera, Firefox caches (never passwords, cookies, history or bookmarks) | Yes |
| Apps | Discord, Teams (classic), Slack, VS Code and Steam web caches | Yes |
| Apps | Adobe media cache | No |
| Developer caches | npm, Yarn, pip, NuGet HTTP, Cargo download and Go build caches | No |

On a Mac:

| Group | What's included | Selected by default |
|---|---|---|
| macOS | App cache files in ~/Library/Caches (files untouched for 24 h), log files in ~/Library/Logs older than 24 h | Yes |
| macOS | Trash | No |
| Web browsers | Chrome, Edge, Brave, Vivaldi, Opera, Firefox caches (never passwords, cookies, history or bookmarks) | Yes |
| Apps | Discord, Slack and VS Code caches | Yes |
| Developer caches | Xcode DerivedData, iOS device support files, Simulator caches, Homebrew, npm, Yarn, pip, CocoaPods, NuGet, Cargo and Go caches | No |

The Mac version only touches your own user folders and never asks for an admin password.

Only apps that are actually installed are listed.

**Deep clean** finds things you no longer use and tells you, for each one, what it is, why it looks unused and when
it was last used. You choose where to look (your user folder and/or whole drives) and how long something must have
gone unused (3 months to 2 years). It looks for:

| Finder | What it lists | Marked |
|---|---|---|
| Old project build files | `node_modules`, Rust `target`, .NET `bin`/`obj`, Gradle, CMake and other build folders (or any folder tagged with `CACHEDIR.TAG`) inside projects where no file has changed for the chosen time. Source code is never listed. | Safe (Python virtual environments: Check first) |
| Old installers and archives | Installers, disk images and archives in Downloads or on the Desktop that haven't been opened for the chosen time | Check first |
| Duplicate files | Photos, videos, music, documents, archives and installers with byte-for-byte identical content (size, then a quick hash, then SHA-256 of the whole file). One copy is always kept. | Check first |
| Big files you don't open | Files over 200 MB not opened or changed for at least a year (virtual disks, mailboxes, databases and AI models are never listed) | Check first |
| Leftovers of uninstalled apps (Windows) | Folders in AppData and ProgramData that no installed app, Start menu shortcut, Store app, service, startup entry or running program points to, unchanged for at least 6 months | Check first |

Files inside app and game folders (anything containing `.dll` files and similar) and inside Git repositories are never
offered as personal files, so Deep clean can't break an app, game or mod setup. Every item is checked again right before
it is removed, goes to the Recycle Bin / Trash by default, and is written to a history file. **Protected folders**
(Safety and history tab) are never looked at.

The **Windows tools** tab uses Windows' own tools for space only they can free safely: Disk Cleanup's system files
(old Windows Update files, Windows.old, setup leftovers, upgrade logs, reset files, old driver versions), the component
store (DISM `/StartComponentCleanup`, optional `/ResetBase`), the hibernation file (off, reduced or full) and a shortcut
to System Protection for restore points. These need **Restart as administrator**.

**Large files** searches the drives (Windows) or your home folder and external disks (Mac) for files above a size
you choose (50 MB to 5 GB) and shows the 500 largest. You can filter, open the file's location, or tick files and
move them to the **Recycle Bin** or **Trash** (restorable). Files that belong to the system or installed apps
(Windows, Program Files, ProgramData, pagefile, hiberfil on Windows; /System, /Applications, app bundles and
~/Library on a Mac) are shown with a lock and cannot be deleted from here.

## Safety rules

- Nothing is deleted without the confirmation dialog, and "Cancel" is the default button.
- Cleanup only touches the known cache/temp folders above. Deep clean only suggests personal files you have not used for the time you choose, explains each one, and never removes anything you did not tick.
- Temp folders only lose files that haven't been modified for 24 hours, so installers and apps that are running aren't disturbed.
- Files that are in use are skipped, not forced.
- Junctions and symbolic links are never followed, so cleaning can't escape a cache folder.
- A safety check refuses to clean any drive root, user profile, Windows, Program Files, /System, /Applications, ~/Library itself or similar top-level folder, even if a path resolves unexpectedly.
- On Windows the app starts without admin rights. **Restart as administrator** (bottom left) unlocks the system-wide locations (Windows\Temp, Windows Update, Delivery Optimization, system error reports, memory dumps).

## Build from source

SpaceManage is a .NET 8 app built with [Avalonia](https://avaloniaui.net), so one codebase runs on Windows and macOS.

1. Install the .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8` on Windows, `brew install dotnet@8` on a Mac).
2. Windows: `powershell -ExecutionPolicy Bypass -File build.ps1` puts `SpaceManage.exe` in `publish\`.
   To build the installer too, install [NSIS](https://nsis.sourceforge.io) and run
   `makensis -DSRCDIR=..\publish installer\SpaceManage.nsi`.
3. Mac: `bash packaging/macos/build-mac.sh osx-arm64 1.2.0` (or `osx-x64` for Intel) builds
   `SpaceManage.app` and the .dmg in `publish/`.

To run it while developing: `dotnet run --project src/SpaceManage`.

GitHub Actions builds all of this on every push. When a release is published on GitHub (tag like `v1.2.0`),
the workflow builds the Windows setup and exe and both Mac .dmg files and attaches them to that release.

## Project layout

```
src/SpaceManage/
  Core/          scanning and deleting (no UI): CleanupCatalog (what to clean), CleanupScanner,
                 LargeFileScanner, SafetyGuard, FileWalker, Platform, Shell (Recycle Bin / Trash)
  ViewModels/    MVVM view models for Home, Cleanup, Deep clean, Large files and the confirm dialog
  Views/         Avalonia XAML pages
  Themes/        Light/Dark colour tokens, icons and the Fluent control styles
installer/       NSIS script for SpaceManage-Setup.exe
packaging/macos/ Info.plist, app icon and the script that builds the .app and .dmg
.github/         workflow that builds and publishes releases
```

The app follows the system light/dark setting and uses Mica on Windows 11 and a translucent sidebar on macOS.
To add a new cleanup location, add an entry in `Core/CleanupCatalog.cs`.

## License

MIT
