namespace SpaceManage.Core;

public sealed record VolumeInfo(string Root, string Title, long Total, long Free);

/// <summary>A place the large-file search can look: a drive on Windows, your home folder or an external disk on macOS.</summary>
public sealed record SearchTarget(string Label, string Path, string Detail);

public static class Storage
{
    public static List<VolumeInfo> Volumes()
    {
        var list = new List<VolumeInfo>();
        if (Platform.IsWindows)
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0)
                        list.Add(new VolumeInfo(d.Name, $"{Label(d, "Local Disk")} ({d.Name.TrimEnd('\\')})", d.TotalSize, d.AvailableFreeSpace));
                }
                catch { }
            }
            return list;
        }

        Add(list, "/", Platform.IsMac ? "Macintosh HD" : "System disk");
        foreach (var v in ExternalVolumes()) Add(list, v, System.IO.Path.GetFileName(v));
        return list;
    }

    public static List<SearchTarget> SearchTargets()
    {
        if (Platform.IsWindows)
            return Volumes().Select(v => new SearchTarget(v.Root.TrimEnd('\\'), v.Root, v.Title)).ToList();

        var list = new List<SearchTarget> { new("Home folder", Platform.Home, Platform.Home) };
        foreach (var v in ExternalVolumes()) list.Add(new SearchTarget(System.IO.Path.GetFileName(v), v, v));
        return list;
    }

    /// <summary>Disks mounted under /Volumes (macOS) or /media and /mnt (Linux), skipping the startup-disk alias.</summary>
    private static IEnumerable<string> ExternalVolumes()
    {
        var roots = Platform.IsMac ? new[] { "/Volumes" } : new[] { "/media/" + Environment.UserName, "/mnt" };
        foreach (var r in roots)
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(r).ToList(); } catch { continue; }
            foreach (var d in dirs)
            {
                FileAttributes a;
                try { a = File.GetAttributes(d); } catch { continue; }
                if ((a & FileAttributes.ReparsePoint) != 0) continue; // "Macintosh HD" -> / symlink
                yield return d;
            }
        }
    }

    private static void Add(List<VolumeInfo> list, string root, string title)
    {
        try
        {
            var d = new DriveInfo(root);
            if (d.IsReady && d.TotalSize > 0 && list.All(v => v.Total != d.TotalSize || v.Free != d.AvailableFreeSpace))
                list.Add(new VolumeInfo(root, title, d.TotalSize, d.AvailableFreeSpace));
        }
        catch { }
    }

    private static string Label(DriveInfo d, string fallback)
    {
        try { return string.IsNullOrWhiteSpace(d.VolumeLabel) ? fallback : d.VolumeLabel; } catch { return fallback; }
    }
}
