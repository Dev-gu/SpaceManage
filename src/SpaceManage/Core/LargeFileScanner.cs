namespace SpaceManage.Core;

public sealed class LargeFileScanProgress
{
    private long _filesSeen;
    private long _matches;
    public long FilesSeen => Interlocked.Read(ref _filesSeen);
    public long Matches => Interlocked.Read(ref _matches);
    public volatile string CurrentFolder = "";
    internal void Seen() => Interlocked.Increment(ref _filesSeen);
    internal void Matched() => Interlocked.Increment(ref _matches);
}

public static class LargeFileScanner
{
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "$WinREAgent", "$SysReset", ".Trash", ".Trashes", ".Spotlight-V100", ".fseventsd",
    };

    private static bool Skip(string fullPath)
    {
        if (SkipDirNames.Contains(Path.GetFileName(fullPath))) return true;
        // On macOS/Linux never wander into system and virtual file systems.
        return !Platform.IsWindows && (fullPath.StartsWith("/System/", StringComparison.Ordinal) || fullPath == "/System" ||
               fullPath == "/proc" || fullPath == "/sys" || fullPath == "/dev" || fullPath == "/Volumes" ||
               fullPath == "/private/var/vm" || fullPath == "/run" || fullPath == "/snap");
    }

    /// <summary>Finds the largest files (>= minBytes) on the given drives. Drives are scanned in parallel.</summary>
    public static async Task<List<FileEntry>> FindAsync(IReadOnlyList<string> driveRoots, long minBytes, int maxResults,
        LargeFileScanProgress progress, CancellationToken ct)
    {
        var tasks = driveRoots.Select(root => Task.Run(() => ScanDrive(root, minBytes, maxResults, progress, ct), ct)).ToList();
        var perDrive = await Task.WhenAll(tasks);
        return perDrive.SelectMany(x => x).OrderByDescending(f => f.Length).Take(maxResults).ToList();
    }

    private static List<FileEntry> ScanDrive(string root, long minBytes, int max, LargeFileScanProgress progress, CancellationToken ct)
    {
        var heap = new PriorityQueue<FileEntry, long>(max + 1);
        int counter = 0;
        foreach (var f in FileWalker.Files(root, "*", recursive: true, ct, Skip))
        {
            progress.Seen();
            if (++counter % 4096 == 0)
                progress.CurrentFolder = Path.GetDirectoryName(f.FullPath) ?? root;
            if (f.Length < minBytes) continue;
            if (heap.Count < max) { heap.Enqueue(f, f.Length); progress.Matched(); }
            else if (f.Length > heap.Peek().Length) { heap.EnqueueDequeue(f, f.Length); }
        }
        var list = new List<FileEntry>(heap.Count);
        while (heap.Count > 0) list.Add(heap.Dequeue());
        return list;
    }

    /// <summary>Returns why a file should not be deleted from this app, or null if it is a normal user file.</summary>
    public static string? ProtectionReason(string path, FileAttributes attributes)
        => Platform.IsWindows ? WindowsReason(path, attributes) : UnixReason(path);

    private static string? WindowsReason(string path, FileAttributes attributes)
    {
        var name = Path.GetFileName(path);
        if (name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase))
            return "Windows virtual memory. Change its size in System > About > Advanced system settings.";
        if (name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase))
            return "Windows hibernation file. Turn off hibernation to remove it.";
        if (IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)))
            return "Part of Windows.";
        if (IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ||
            IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)) ||
            IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)))
            return "Belongs to an installed app. Uninstall the app from Settings > Apps instead.";
        if ((attributes & FileAttributes.System) != 0)
            return "Marked as a system file.";
        return null;
    }

    // Package folders that look like one file in Finder. Deleting pieces from inside them breaks them.
    private static readonly string[] PackageExtensions =
        { ".app", ".photoslibrary", ".musiclibrary", ".tvlibrary", ".imovielibrary", ".fcpbundle", ".logicx", ".band", ".bundle", ".framework" };

    private static string? UnixReason(string path)
    {
        foreach (var sys in new[] { "/System", "/Library", "/usr", "/bin", "/sbin", "/private", "/opt", "/etc", "/var", "/Applications" })
            if (path.StartsWith(sys + "/", StringComparison.Ordinal))
                return sys == "/Applications" ? "Part of an installed app. Move the app to the Trash instead." : "Part of the operating system.";
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments.Take(segments.Length - 1))
            if (PackageExtensions.Any(ext => seg.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                return $"Inside \"{seg}\". Manage it from its app instead of deleting pieces of it.";
        if (IsUnder(path, Path.Combine(Platform.Home, "Library")))
            return "App data in your Library folder. Manage it from the app, or in System Settings > General > Storage.";
        return null;
    }

    private static bool IsUnder(string path, string folder)
        => !string.IsNullOrEmpty(folder) &&
           path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar,
               Platform.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
