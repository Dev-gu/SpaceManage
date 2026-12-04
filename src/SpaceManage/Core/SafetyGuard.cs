namespace SpaceManage.Core;

/// <summary>
/// Defense in depth: refuses to clean any location that is not clearly a cache/temp folder,
/// e.g. if an environment variable resolved to something unexpected.
/// </summary>
public static class SafetyGuard
{
    private static readonly HashSet<string> Forbidden = BuildForbidden();
    private static StringComparer Cmp => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static HashSet<string> BuildForbidden()
    {
        var set = new HashSet<string>(Cmp);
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
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var sub in new[] { "Downloads", "Library", "Library/Application Support", "Library/Mobile Documents",
                                     "Library/Containers", "Library/Group Containers", "Pictures", "Movies", "Music", "Documents", "Desktop" })
            try { Add(Path.Combine(home, sub)); } catch { }
        if (!OperatingSystem.IsWindows())
            foreach (var p in new[] { "/", "/System", "/Library", "/Applications", "/Users", "/home", "/usr", "/bin", "/sbin",
                                       "/private", "/var", "/etc", "/opt", "/Volumes" })
                Add(p);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(win))
        {
            Add(Path.Combine(win, "SoftwareDistribution"));
            Add(Path.Combine(win, "WinSxS"));
            Add(Path.Combine(win, "Installer"));
        }
        var users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(users);
        return set;
    }

    private static string Normalize(string p)
    {
        var full = Path.GetFullPath(p);
        return full.Length > 1 ? Path.TrimEndingDirectorySeparator(full) : full;
    }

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
