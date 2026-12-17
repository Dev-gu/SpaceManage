namespace SpaceManage.Core;

public sealed record UnusedRemoveResult(List<UnusedItem> Removed, List<(UnusedItem Item, string Reason)> Kept, long BytesFreed);

/// <summary>
/// Removes Deep clean items the user confirmed. Every item is checked again right before it is removed,
/// and every removal is written to the history file.
/// </summary>
public static class UnusedCleaner
{
    /// <summary>Why an item may not be removed right now, or null if it may.</summary>
    public static string? Recheck(UnusedItem item, bool elevated)
    {
        if (item.RequiresAdmin && !elevated) return "needs administrator";
        if (AppSettings.Current.IsProtected(item.Path)) return "inside a protected folder";
        if (item.IsFolder ? !Directory.Exists(item.Path) : !File.Exists(item.Path)) return "already gone";
        if (item.IsFolder && !SafetyGuard.IsSafeRoot(item.Path)) return "a top-level folder";
        if (!item.IsFolder && LargeFileScanner.ProtectionReason(item.Path, SafeAttributes(item.Path)) is { } reason) return reason;
        try
        {
            var attr = File.GetAttributes(item.Path);
            if ((attr & FileAttributes.ReparsePoint) != 0) return "a link to another place";
        }
        catch { return "can't be read"; }
        // Was it used since the scan?
        if (!item.IsFolder)
        {
            try
            {
                var fi = new FileInfo(item.Path);
                var used = new[] { fi.LastWriteTimeUtc, fi.LastAccessTimeUtc, fi.CreationTimeUtc }.Max();
                if (used > item.LastUsedUtc.AddMinutes(1) && item.Kind != UnusedKind.Duplicate) return "used since the scan";
                if (fi.Length != item.Bytes) return "changed since the scan";
            }
            catch { return "can't be read"; }
            if (item.DuplicateOf != null && !File.Exists(item.DuplicateOf)) return "the copy being kept is gone";
        }
        return null;
    }

    private static FileAttributes SafeAttributes(string path)
    {
        try { return File.GetAttributes(path); } catch { return FileAttributes.Normal; }
    }

    /// <summary>
    /// Moves items to the Recycle Bin / Trash, or deletes them permanently. On Windows the Recycle Bin call may
    /// show Windows' own prompts, so call this on the UI thread when <paramref name="permanent"/> is false.
    /// </summary>
    public static UnusedRemoveResult Remove(IReadOnlyList<UnusedItem> items, bool permanent, bool elevated)
    {
        var removed = new List<UnusedItem>();
        var kept = new List<(UnusedItem, string)>();
        long freed = 0;

        var ok = new List<UnusedItem>();
        foreach (var i in items)
        {
            var why = Recheck(i, elevated);
            if (why == null) ok.Add(i); else kept.Add((i, why));
        }

        if (!permanent)
        {
            // Shell.MoveToTrash's own report only checks files, so check files and folders here.
            Shell.MoveToTrash(ok.Select(i => i.Path).ToList());
            foreach (var i in ok)
            {
                bool gone = i.IsFolder ? !Directory.Exists(i.Path) : !File.Exists(i.Path);
                if (gone)
                {
                    removed.Add(i);
                    History.Record(Platform.IsWindows ? "Moved to Recycle Bin" : "Moved to Trash", i.Path, i.Bytes, i.What);
                }
                else kept.Add((i, "in use or kept"));
            }
            return new UnusedRemoveResult(removed, kept, 0);
        }

        foreach (var i in ok)
        {
            long bytes = i.IsFolder ? DeleteTree(i.Path) : DeleteFile(i.Path);
            bool gone = i.IsFolder ? !Directory.Exists(i.Path) : !File.Exists(i.Path);
            freed += bytes;
            if (gone)
            {
                removed.Add(i);
                History.Record("Deleted", i.Path, bytes, i.What);
            }
            else
            {
                if (bytes > 0) History.Record("Partly deleted", i.Path, bytes, i.What);
                kept.Add((i, bytes > 0 ? "partly removed (some files were in use)" : "in use"));
            }
        }
        return new UnusedRemoveResult(removed, kept, freed);
    }

    private static long DeleteFile(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            long len = fi.Length;
            if (fi.IsReadOnly) fi.IsReadOnly = false;
            fi.Delete();
            return len;
        }
        catch { return 0; }
    }

    /// <summary>Deletes a folder's files, then its empty folders, never following links out of it.</summary>
    private static long DeleteTree(string root)
    {
        long freed = 0;
        var rootPrefix = PathUtil.Normalize(root) + Path.DirectorySeparatorChar;
        foreach (var f in FileWalker.Files(root, "*", recursive: true, CancellationToken.None).ToList())
        {
            if (!f.FullPath.StartsWith(rootPrefix, PathUtil.Comparison)) continue;
            try
            {
                if ((f.Attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(f.FullPath, f.Attributes & ~FileAttributes.ReadOnly);
                File.Delete(f.FullPath);
                freed += f.Length;
            }
            catch { }
        }
        foreach (var d in FileWalker.DirectoriesDeepestFirst(root, CancellationToken.None))
        {
            try { Directory.Delete(d, recursive: false); } catch { }
        }
        // Links inside the folder are removed as links (their targets are untouched).
        try
        {
            foreach (var link in Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 }))
            {
                try
                {
                    if ((File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0) continue;
                    if (Directory.Exists(link)) Directory.Delete(link, recursive: false); else File.Delete(link);
                }
                catch { }
            }
            Directory.Delete(root, recursive: false);
        }
        catch { }
        return freed;
    }
}
