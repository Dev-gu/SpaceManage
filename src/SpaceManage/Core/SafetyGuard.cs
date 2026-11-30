namespace SpaceManage.Core;

/// <summary>
/// Defense in depth: refuses to clean any location that is not clearly a cache/temp folder,
/// e.g. if an environment variable resolved to something unexpected.
/// </summary>
public static class SafetyGuard
{
    private static readonly HashSet<string> Forbidden = BuildForbidden();

    private static HashSet<string> BuildForbidden()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) set.Add(Normalize(p)); }
        foreach (var f in new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
            Environment.SpecialFolder.SystemX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonDocuments, Environment.SpecialFolder.CommonDesktopDirectory,
        })
        {
            try { Add(Environment.GetFolderPath(f)); } catch { }
        }
        try { Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")); } catch { }
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Add(Path.Combine(win, "SoftwareDistribution"));
        Add(Path.Combine(win, "WinSxS"));
        Add(Path.Combine(win, "Installer"));
        var users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(users);
        return set;
    }

    private static string Normalize(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));

    /// <summary>
    /// A location is safe if it is a dedicated cache/temp folder, or if it only matches specific
    /// file names directly inside a folder (e.g. MEMORY.DMP in the Windows folder).
    /// </summary>
    public static bool IsSafe(CleanupLocation loc)
    {
        if (!loc.Recursive && loc.Pattern != "*" && !loc.Pattern.StartsWith("*.", StringComparison.Ordinal))
            return !string.IsNullOrWhiteSpace(loc.Path) && Path.IsPathFullyQualified(loc.Path);
        return IsSafeRoot(loc.Path);
    }

    public static bool IsSafeRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        string full;
        try { full = Normalize(path); } catch { return false; }
        if (Forbidden.Contains(full)) return false;
        // Must be at least two folders below a drive root, e.g. C:\Windows\Temp.
        var root = Path.GetPathRoot(full) ?? "";
        var rest = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        return rest.Length >= 2;
    }
}
