using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Security.Cryptography;

namespace SpaceManage.Core;

public enum UnusedKind { BuildFolder, OldInstaller, Duplicate, StaleLargeFile, AppLeftover }

/// <summary>Safe: rebuilt or re-downloaded automatically. Review: probably unneeded, but only you can tell.</summary>
public enum Confidence { Safe, Review }

/// <summary>One file or folder Deep clean thinks you no longer need, with the reasons in plain words.</summary>
public sealed record UnusedItem(
    string Path,
    bool IsFolder,
    long Bytes,
    long Files,
    DateTime LastUsedUtc,
    UnusedKind Kind,
    Confidence Confidence,
    string What,
    string Why,
    bool RequiresAdmin = false,
    string? DuplicateOf = null);

public sealed class UnusedScanOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public required int UnusedDays { get; init; }
    public required IReadOnlySet<UnusedKind> Kinds { get; init; }
    public required Func<string, bool> IsProtected { get; init; }
}

public sealed class UnusedScanProgress
{
    private long _filesSeen, _found, _hashed;
    public long FilesSeen => Interlocked.Read(ref _filesSeen);
    public long Found => Interlocked.Read(ref _found);
    public long BytesHashed => Interlocked.Read(ref _hashed);
    public volatile string Phase = "Looking through your files";
    public volatile string CurrentFolder = "";
    internal void Seen(int n) => Interlocked.Add(ref _filesSeen, n);
    internal void Hit() => Interlocked.Increment(ref _found);
    internal void Hashed(long n) => Interlocked.Add(ref _hashed, n);
}

/// <summary>
/// Finds things you don't use: build folders of projects you stopped working on, installers and archives you
/// already used, duplicate copies, big files untouched for a long time, and data left by uninstalled apps.
/// It only reports; <see cref="UnusedCleaner"/> removes what you confirm.
///
/// Safety rules applied everywhere:
/// - Never follows junctions or symbolic links, never enters Windows, Program Files, ProgramData (except the
///   leftover check, which looks at top-level folders only), game libraries or other users' profiles.
/// - "Used" means the newest of created, changed and opened, so anything you touched recently is left alone.
/// - Files inside app or game folders (any folder with .dll files and similar) and Git repositories are never
///   offered as personal files, because deleting one piece would break the whole.
/// - OneDrive "online only" files are skipped: they take no space on this PC.
/// - Protected folders from the settings are skipped completely.
/// </summary>
public static class UnusedFinder
{
    public const long MinBuildFolderBytes = 10L << 20;
    public const long MinInstallerBytes = 5L << 20;
    public const long MinStaleFileBytes = 200L << 20;
    public const long MinDuplicateBytes = 1L << 20;
    public const long MinLeftoverBytes = 50L << 20;

    private readonly record struct Entry(string Name, string FullPath, bool IsDir, long Length, DateTime Write, DateTime Access, DateTime Create, FileAttributes Attr)
    {
        public DateTime LastUsed => Max(Write, Max(Access, Create));
        public string Ext => System.IO.Path.GetExtension(Name).ToLowerInvariant();
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    // Folders never entered while walking. Matched by name, case-insensitive.
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "Recovery", "PerfLogs", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "Windows.old", "$GetCurrent",
        "OneDriveTemp", "MSOCache", "Config.Msi", "AppData", "steamapps", "SteamLibrary", "XboxGames", "WindowsApps",
        "Epic Games", "GOG Games", "Riot Games", "EA Games", ".git", ".svn", ".hg", ".Trash", ".Trashes", "Library",
    };

    // Files with these extensions mark an app or game folder: nothing inside is offered as a personal file.
    private static readonly HashSet<string> AppFolderMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".asi", ".pak", ".rpf", ".ucas", ".utoc", ".assets", ".bsa", ".ba2", ".vpk", ".forge", ".so", ".dylib",
        ".jar", ".bank", ".wad",
    };

    private static readonly HashSet<string> InstallerExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso", ".img", ".zip", ".7z", ".rar", ".tar",
        ".gz", ".tgz", ".xz", ".bz2", ".cab", ".dmg", ".pkg",
    };

    private static readonly HashSet<string> DuplicateExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".heic", ".webp", ".bmp", ".tif", ".tiff", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".psd",
        ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg",
        ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".epub",
        ".zip", ".7z", ".rar", ".iso", ".exe", ".msi",
    };

    // Data stores that look like "one big old file" but are in use by an app (virtual disks, mailboxes, databases...).
    private static readonly HashSet<string> NeverStaleExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vhd", ".vhdx", ".vmdk", ".vdi", ".qcow2", ".avhdx", ".pst", ".ost", ".db", ".sqlite", ".sqlite3", ".mdf", ".ldf",
        ".kdbx", ".wallet", ".dat", ".sys", ".bin", ".blob", ".gguf", ".safetensors", ".ckpt", ".pt", ".onnx",
    };

    public static async Task<List<UnusedItem>> ScanAsync(UnusedScanOptions options, UnusedScanProgress progress, CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromDays(Math.Max(30, options.UnusedDays));
        var results = new ConcurrentBag<UnusedItem>();
        var dupCandidates = new ConcurrentBag<Entry>();

        var roots = DistinctRoots(options.Roots);
        var walks = roots.Select(r => Task.Run(() => Walk(r, options, cutoff, results, dupCandidates, progress, ct), ct));
        await Task.WhenAll(walks);

        if (options.Kinds.Contains(UnusedKind.AppLeftover) && Platform.IsWindows)
        {
            progress.Phase = "Looking for data left by uninstalled apps";
            await Task.Run(() => FindLeftovers(options, cutoff, results, progress, ct), ct);
        }

        if (options.Kinds.Contains(UnusedKind.Duplicate))
        {
            progress.Phase = "Comparing possible duplicates";
            await FindDuplicatesAsync(dupCandidates.ToList(), results, progress, ct);
        }

        return results
            .GroupBy(r => r.Path, PathUtil.Comparer).Select(g => g.First()) // one entry per path
            .OrderBy(r => r.Kind).ThenByDescending(r => r.Bytes).ToList();
    }

    /// <summary>Drops roots that are inside another selected root, so nothing is scanned twice.</summary>
    private static List<string> DistinctRoots(IEnumerable<string> roots)
    {
        var list = roots.Where(Directory.Exists).Select(PathUtil.Normalize).Distinct(PathUtil.Comparer).ToList();
        return list.Where(r => !list.Any(o => !o.Equals(r, PathUtil.Comparison) && PathUtil.IsSameOrUnder(r, o))).ToList();
    }

    // ------------------------------------------------------------------------------------------------
    // Walk: one pass over a root finds build folders, installers, stale big files and duplicate candidates.
    // ------------------------------------------------------------------------------------------------

    private static void Walk(string root, UnusedScanOptions o, DateTime cutoff, ConcurrentBag<UnusedItem> results,
        ConcurrentBag<Entry> dupCandidates, UnusedScanProgress progress, CancellationToken ct)
    {
        var home = PathUtil.Normalize(Platform.Home);
        var usersDir = Path.GetDirectoryName(home);
        var downloads = PathUtil.Normalize(Path.Combine(home, "Downloads"));
        var desktop = PathUtil.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

        var stack = new Stack<(string Dir, bool Personal)>();
        stack.Push((root, true));
        int counter = 0;

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, personal) = stack.Pop();
            if (o.IsProtected(dir)) continue;

            var entries = List(dir);
            progress.Seen(entries.Count);
            if (++counter % 64 == 0) progress.CurrentFolder = dir;

            var files = entries.Where(e => !e.IsDir).ToList();
            var dirs = entries.Where(e => e.IsDir && (e.Attr & FileAttributes.ReparsePoint) == 0).ToList();

            // Is this an app/game folder or a source repository? Then its files are not "personal files".
            bool appFolder = files.Any(f => AppFolderMarkers.Contains(f.Ext));
            bool repo = dirs.Any(d => d.Name.Equals(".git", StringComparison.OrdinalIgnoreCase));
            bool childPersonal = personal && !appFolder && !repo;
            bool filesPersonal = personal && !appFolder && !repo;

            // ---- Build folders of projects in this folder ----
            var buildDirs = new HashSet<string>(PathUtil.Comparer);
            if (o.Kinds.Contains(UnusedKind.BuildFolder))
            {
                var markers = new HashSet<string>(files.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirs)
                {
                    var kind = BuildKind(d, markers, files);
                    if (kind == null) continue;
                    buildDirs.Add(d.FullPath);
                    if (o.IsProtected(d.FullPath)) continue;
                    TryAddBuildFolder(dir, d, kind.Value, cutoff, results, progress, ct);
                }
            }

            // ---- Files ----
            if (filesPersonal)
            {
                bool inDownloads = PathUtil.IsSameOrUnder(dir, downloads);
                bool onDesktop = dir.Equals(desktop, PathUtil.Comparison);
                foreach (var f in files)
                {
                    if (IsCloudOnly(f.Attr) || (f.Attr & FileAttributes.System) != 0) continue;
                    var ext = f.Ext;
                    bool old = f.LastUsed < cutoff;

                    if (o.Kinds.Contains(UnusedKind.OldInstaller) && old && (inDownloads || onDesktop) &&
                        InstallerExts.Contains(ext) && f.Length >= MinInstallerBytes)
                    {
                        results.Add(Installer(f));
                        progress.Hit();
                        continue;
                    }

                    if (o.Kinds.Contains(UnusedKind.StaleLargeFile) && f.Length >= MinStaleFileBytes &&
                        f.LastUsed < DateTime.UtcNow.AddDays(-Math.Max(365, o.UnusedDays)) && !NeverStaleExts.Contains(ext))
                    {
                        results.Add(new UnusedItem(f.FullPath, false, f.Length, 1, f.LastUsed, UnusedKind.StaleLargeFile, Confidence.Review,
                            TypeName(ext), $"Not opened or changed since {Date(f.LastUsed)}."));
                        progress.Hit();
                        continue;
                    }

                    if (o.Kinds.Contains(UnusedKind.Duplicate) && f.Length >= MinDuplicateBytes && DuplicateExts.Contains(ext))
                        dupCandidates.Add(f);
                }
            }

            // ---- Recurse ----
            foreach (var d in dirs)
            {
                if (buildDirs.Contains(d.FullPath)) continue;
                if (SkipDirNames.Contains(d.Name)) continue;
                if (d.Name.StartsWith('.') && !d.Name.Equals(".github", StringComparison.OrdinalIgnoreCase)) continue; // tool data (.cargo, .ollama...)
                if (d.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue; // without package.json beside it: leave alone
                // Only the signed-in user's profile under C:\Users.
                if (usersDir != null && dir.Equals(usersDir, PathUtil.Comparison) && !d.FullPath.Equals(home, PathUtil.Comparison)) continue;
                stack.Push((d.FullPath, childPersonal));
            }
        }
    }

    private enum Build { Node, NodeCache, Rust, DotNet, Gradle, CMake, PythonVenv, Tagged }

    private static Build? BuildKind(in Entry d, HashSet<string> markers, List<Entry> files)
    {
        var name = d.Name.ToLowerInvariant();
        bool hasPackageJson = markers.Contains("package.json");
        switch (name)
        {
            case "node_modules" when hasPackageJson: return Build.Node;
            case ".next" or ".nuxt" or ".parcel-cache" or ".turbo" or ".angular" or ".svelte-kit" when hasPackageJson: return Build.NodeCache;
            case "target" when markers.Contains("Cargo.toml"): return Build.Rust;
            case "bin" or "obj" when files.Any(f => f.Ext is ".csproj" or ".fsproj" or ".vbproj"): return Build.DotNet;
            case "build" or ".gradle" when markers.Contains("build.gradle") || markers.Contains("build.gradle.kts") ||
                                           markers.Contains("settings.gradle") || markers.Contains("settings.gradle.kts"): return Build.Gradle;
            case "venv" or ".venv" or "env" when File.Exists(Path.Combine(d.FullPath, "pyvenv.cfg")): return Build.PythonVenv;
        }
        if (File.Exists(Path.Combine(d.FullPath, "CMakeCache.txt")) && markers.Contains("CMakeLists.txt")) return Build.CMake;
        // CACHEDIR.TAG is the standard marker build tools put in folders that are safe to delete.
        if (File.Exists(Path.Combine(d.FullPath, "CACHEDIR.TAG"))) return Build.Tagged;
        return null;
    }

    private static readonly HashSet<string> BuildDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".next", ".nuxt", ".parcel-cache", ".turbo", ".angular", ".svelte-kit", "target", "bin", "obj",
        "build", ".gradle", "venv", ".venv", "env", ".git", "dist", "out", "__pycache__",
    };

    private static void TryAddBuildFolder(string project, Entry d, Build kind, DateTime cutoff, ConcurrentBag<UnusedItem> results,
        UnusedScanProgress progress, CancellationToken ct)
    {
        // The project itself must be idle: no source file changed since the cutoff.
        if (HasRecentFile(project, cutoff, BuildDirNames, ct, maxFiles: 50_000)) return;
        var (bytes, count, newest) = Measure(d.FullPath, ct);
        if (bytes < MinBuildFolderBytes || newest >= cutoff) return;

        var projectName = Path.GetFileName(project);
        var lastUsed = Max(newest, ProjectNewest(project));
        var (what, rebuild, confidence) = kind switch
        {
            Build.Node => ("Node.js packages (node_modules)", "They are reinstalled with \"npm install\" the next time you work on", Confidence.Safe),
            Build.NodeCache => ($"Web framework build cache ({d.Name})", "It is rebuilt automatically the next time you build", Confidence.Safe),
            Build.Rust => ("Rust build output (target)", "It is rebuilt automatically the next time you build", Confidence.Safe),
            Build.DotNet => ($".NET build output ({d.Name})", "It is rebuilt automatically the next time you build", Confidence.Safe),
            Build.Gradle => ($"Gradle build output ({d.Name})", "It is rebuilt automatically the next time you build", Confidence.Safe),
            Build.CMake => ($"CMake build folder ({d.Name})", "It is rebuilt the next time you build", Confidence.Safe),
            Build.PythonVenv => ($"Python virtual environment ({d.Name})", "You can recreate it from the project's requirements if you return to", Confidence.Review),
            _ => ($"Build cache ({d.Name})", "Its build tool marked it as safe to delete and recreates it when needed for", Confidence.Safe),
        };
        results.Add(new UnusedItem(d.FullPath, true, bytes, count, lastUsed, UnusedKind.BuildFolder, confidence, what,
            $"{rebuild} {projectName}. The project hasn't changed since {Date(lastUsed)}."));
        progress.Hit();
    }

    private static DateTime ProjectNewest(string project)
    {
        var newest = DateTime.MinValue;
        foreach (var e in List(project))
            if (!e.IsDir) newest = Max(newest, e.Write);
        return newest == DateTime.MinValue ? DateTime.UtcNow : newest;
    }

    private static UnusedItem Installer(in Entry f)
    {
        var ext = f.Ext;
        string what, why;
        if (ext is ".exe" or ".msi" or ".msix" or ".msixbundle" or ".appx" or ".appxbundle" or ".dmg" or ".pkg")
        {
            what = "Installer you downloaded";
            why = $"Not opened since {Date(f.LastUsed)}. Installers are only needed once, and you can download it again if you ever need it.";
        }
        else if (ext is ".iso" or ".img")
        {
            what = "Disk image";
            why = $"Not opened since {Date(f.LastUsed)}. Disk images are usually only needed to install something once.";
        }
        else
        {
            what = "Downloaded archive";
            why = $"Not opened since {Date(f.LastUsed)}. If you already extracted it, the archive is just a spare copy.";
        }
        return new UnusedItem(f.FullPath, false, f.Length, 1, f.LastUsed, UnusedKind.OldInstaller, Confidence.Review, what, why);
    }

    // ------------------------------------------------------------------------------------------------
    // Leftovers of uninstalled apps (Windows): top-level folders of AppData and ProgramData.
    // ------------------------------------------------------------------------------------------------

    private static readonly HashSet<string> NeverLeftover = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Programs", "Temp", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps",
        "PlaceholderTileLogoFolder", "Publishers", "VirtualStore", "IsolatedStorage", "ElevatedDiagnostics", "Package Cache",
        "regid.1991-06.com.microsoft", "USOPrivate", "USOShared", "ssh", "SoftwareDistribution", "Windows", "Microsoft Help",
        "Application Data", "History", "Temporary Internet Files", "Desktop", "Documents", "Start Menu", "Templates",
        "Favorites", "Intel", "NVIDIA", "NVIDIA Corporation", "AMD", "ATI", "Realtek", "Apple", "Apple Computer", "Google",
        "Mozilla", "Adobe", "Oracle", "Java", "Sun", "dotnet", ".NET", "NuGet", "npm", "npm-cache", "pip", "pypa", "uv",
        "Yarn", "pnpm", "pnpm-cache", "go-build", "node-gyp", "Python", "pypoetry", "Docker", "wsl", "SpaceManage",
        "Squirrel", "SquirrelTemp", "Downloaded Installations", "Identities", "Media Center Programs", "MicrosoftEdge",
        "OneDrive", "Steam", "Unity", "UnrealEngine", "CEF", "fontconfig", "GitHub", "Git", "JetBrains", "Visual Studio",
        "Package Manager", "Logs", "Diagnostics", "ProgramData", "Users", "Default", "Public", "Mozilla Firefox", "chocolatey",
        "scoop", "WindowsHolographicDevices", "Sophos", "McAfee", "Norton", "Avast Software", "AVG", "Kaspersky Lab",
        "Malwarebytes", "ESET", "Bitdefender", "Windows Defender", "Windows Defender Advanced Threat Protection",
    };

    private static void FindLeftovers(UnusedScanOptions o, DateTime cutoff, ConcurrentBag<UnusedItem> results,
        UnusedScanProgress progress, CancellationToken ct)
    {
        var index = InstalledAppIndex.Build();
        var leftoverCutoff = DateTime.UtcNow - TimeSpan.FromDays(Math.Max(180, o.UnusedDays));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new[]
        {
            (Path: local, Admin: false),
            (Path: Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Admin: false),
            (Path: Path.Combine(Platform.Home, "AppData", "LocalLow"), Admin: false),
            (Path: Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Admin: true),
        };
        foreach (var (rootPath, admin) in roots)
        {
            if (!Directory.Exists(rootPath)) continue;
            foreach (var d in List(rootPath).Where(e => e.IsDir && (e.Attr & FileAttributes.ReparsePoint) == 0))
            {
                ct.ThrowIfCancellationRequested();
                progress.CurrentFolder = d.FullPath;
                if (NeverLeftover.Contains(d.Name) || d.Name.StartsWith('.') || d.Name.StartsWith('{') || d.Name.StartsWith('$')) continue;
                if ((d.Attr & FileAttributes.System) != 0) continue;
                if (o.IsProtected(d.FullPath)) continue;
                if (index.LooksInstalled(d.Name, d.FullPath)) continue;
                if (HasRecentFile(d.FullPath, leftoverCutoff, null, ct, maxFiles: 200_000)) continue;
                var (bytes, count, newest) = Measure(d.FullPath, ct);
                if (bytes < MinLeftoverBytes) continue;
                var where = rootPath.Equals(local, PathUtil.Comparison) ? "AppData\\Local" : Path.GetFileName(rootPath);
                results.Add(new UnusedItem(d.FullPath, true, bytes, count, newest, UnusedKind.AppLeftover, Confidence.Review,
                    $"\"{d.Name}\" app data ({where})",
                    $"No installed app, shortcut, service or running program matches \"{d.Name}\", and nothing in it has changed since {Date(newest)}. " +
                    "Apps often leave this behind when they are uninstalled.",
                    RequiresAdmin: admin));
                progress.Hit();
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // Duplicates: same size -> same first/last 64 KB -> same SHA-256 of the whole file.
    // ------------------------------------------------------------------------------------------------

    private static async Task FindDuplicatesAsync(List<Entry> candidates, ConcurrentBag<UnusedItem> results,
        UnusedScanProgress progress, CancellationToken ct)
    {
        var bySize = candidates.GroupBy(c => c.Length).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
        var po = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct };
        await Parallel.ForEachAsync(bySize, po, (group, token) =>
        {
            var byQuick = group.GroupBy(f => QuickHash(f.FullPath, progress)).Where(g => g.Key != null && g.Count() > 1);
            foreach (var q in byQuick)
            {
                var byFull = q.GroupBy(f => FullHash(f.FullPath, progress, token)).Where(g => g.Key != null && g.Count() > 1);
                foreach (var set in byFull)
                {
                    var copies = set.ToList();
                    var keep = PickKeeper(copies);
                    foreach (var c in copies.Where(c => !c.FullPath.Equals(keep.FullPath, PathUtil.Comparison)))
                    {
                        results.Add(new UnusedItem(c.FullPath, false, c.Length, 1, c.LastUsed, UnusedKind.Duplicate, Confidence.Review,
                            "Duplicate copy", $"Exactly the same content as \"{keep.FullPath}\", which is kept.", DuplicateOf: keep.FullPath));
                        progress.Hit();
                    }
                }
            }
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>Keeps the copy outside Downloads if there is one, then the oldest (most likely the original).</summary>
    private static Entry PickKeeper(List<Entry> copies)
    {
        var downloads = Path.Combine(Platform.Home, "Downloads");
        return copies
            .OrderBy(c => PathUtil.IsSameOrUnder(c.FullPath, downloads) ? 1 : 0)
            .ThenBy(c => c.Create)
            .ThenBy(c => c.FullPath.Length)
            .First();
    }

    private static string? QuickHash(string path, UnusedScanProgress progress)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            const int chunk = 64 * 1024;
            var buf = new byte[chunk * 2];
            int n = fs.Read(buf, 0, chunk);
            if (fs.Length > chunk * 2)
            {
                fs.Seek(-chunk, SeekOrigin.End);
                n += fs.Read(buf, n, chunk);
            }
            progress.Hashed(n);
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, n)));
        }
        catch { return null; }
    }

    private static string? FullHash(string path, UnusedScanProgress progress, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 20];
            int n;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(buf, 0, n);
                progress.Hashed(n);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    // ------------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------------

    private static List<Entry> List(string dir)
    {
        try
        {
            return new FileSystemEnumerable<Entry>(dir,
                (ref FileSystemEntry e) => new Entry(e.FileName.ToString(), e.ToFullPath(), e.IsDirectory, e.Length,
                    e.LastWriteTimeUtc.UtcDateTime, e.LastAccessTimeUtc.UtcDateTime, e.CreationTimeUtc.UtcDateTime, e.Attributes),
                new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false })
                .ToList();
        }
        catch { return new List<Entry>(); }
    }

    /// <summary>OneDrive and other cloud files that are not stored on this PC.</summary>
    public static bool IsCloudOnly(FileAttributes a)
        => (a & FileAttributes.Offline) != 0 || ((int)a & 0x00040000) != 0 /* RECALL_ON_OPEN */ || ((int)a & 0x00400000) != 0 /* RECALL_ON_DATA_ACCESS */;

    /// <summary>Total size, file count and newest change inside a folder (never following links).</summary>
    public static (long Bytes, long Files, DateTime Newest) Measure(string dir, CancellationToken ct)
    {
        long bytes = 0, files = 0;
        var newest = DateTime.MinValue;
        foreach (var f in FileWalker.Files(dir, "*", recursive: true, ct))
        {
            if (IsCloudOnly(f.Attributes)) continue;
            bytes += f.Length; files++;
            if (f.LastWriteUtc > newest) newest = f.LastWriteUtc;
        }
        if (newest == DateTime.MinValue) try { newest = Directory.GetLastWriteTimeUtc(dir); } catch { newest = DateTime.UtcNow; }
        return (bytes, files, newest);
    }

    /// <summary>
    /// True if any file under <paramref name="dir"/> was created or changed after <paramref name="cutoff"/>.
    /// Stops at the first one. If the folder is too big to check fully, it is treated as recently used (the safe answer).
    /// </summary>
    public static bool HasRecentFile(string dir, DateTime cutoff, HashSet<string>? skipNames, CancellationToken ct, int maxFiles)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = 0 };
        int seen = 0;
        try
        {
            var e = new FileSystemEnumerable<bool>(dir, (ref FileSystemEntry x) =>
                    x.LastWriteTimeUtc.UtcDateTime > cutoff || x.CreationTimeUtc.UtcDateTime > cutoff, options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry x) => !x.IsDirectory,
                ShouldRecursePredicate = (ref FileSystemEntry x) =>
                    (x.Attributes & FileAttributes.ReparsePoint) == 0 && (skipNames == null || !skipNames.Contains(x.FileName.ToString())),
            };
            foreach (var recent in e)
            {
                if (recent) return true;
                if (++seen > maxFiles) return true;
                if ((seen & 1023) == 0) ct.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return true; }
        return false;
    }

    public static string Date(DateTime utc) => utc.ToLocalTime().ToString("d MMM yyyy");

    public static string TypeName(string ext) => ext switch
    {
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm" or ".m4v" or ".mpg" or ".mpeg" => "Video",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".psd" or ".raw" or ".heic" or ".exr" or ".hdr" => "Picture",
        ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".m4a" or ".aiff" => "Audio",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".cab" or ".xz" => "Archive",
        ".iso" or ".img" or ".dmg" => "Disk image",
        ".exe" or ".msi" or ".msix" or ".appx" or ".pkg" => "Program or installer",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".xlsx" or ".pptx" => "Document",
        "" => "File",
        _ => ext.TrimStart('.').ToUpperInvariant() + " file",
    };
}
