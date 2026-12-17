using System.Text.Json;

namespace SpaceManage.Core;

/// <summary>User choices that should survive a restart: protected folders and how Deep clean behaves.</summary>
public sealed class AppSettings
{
    /// <summary>Folders SpaceManage must never suggest or delete anything from (and everything inside them).</summary>
    public List<string> ProtectedFolders { get; set; } = new();

    /// <summary>Deep clean only suggests things that have not been used for at least this many days.</summary>
    public int UnusedDays { get; set; } = 180;

    /// <summary>False (default): Deep clean moves things to the Recycle Bin / Trash so they can be restored.</summary>
    public bool DeletePermanently { get; set; }

    public static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpaceManage");

    private static string FilePath => Path.Combine(DataFolder, "settings.json");

    public static AppSettings Current { get; } = Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* unreadable settings: start fresh rather than crash */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public bool IsProtected(string path) => ProtectedFolders.Any(p => PathUtil.IsSameOrUnder(path, p));
}

public static class PathUtil
{
    public static StringComparison Comparison => Platform.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static StringComparer Comparer => Platform.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return full.Length > 3 ? Path.TrimEndingDirectorySeparator(full) : full;
        }
        catch { return path; }
    }

    /// <summary>True if <paramref name="path"/> is <paramref name="folder"/> or anywhere inside it.</summary>
    public static bool IsSameOrUnder(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
        var p = Normalize(path);
        var f = Normalize(folder);
        if (p.Equals(f, Comparison)) return true;
        var prefix = f.EndsWith(Path.DirectorySeparatorChar) ? f : f + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, Comparison);
    }
}
