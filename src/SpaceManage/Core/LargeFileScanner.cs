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
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "$WinREAgent", "$SysReset",
    };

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
        foreach (var f in FileWalker.Files(root, "*", recursive: true, ct, name => SkipDirs.Contains(name)))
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

    private static bool IsUnder(string path, string folder)
        => !string.IsNullOrEmpty(folder) &&
           path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
