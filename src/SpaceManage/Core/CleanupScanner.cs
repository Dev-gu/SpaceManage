namespace SpaceManage.Core;

/// <summary>Measures and cleans cleanup categories. Never follows junctions and never leaves a location's root.</summary>
public static class CleanupScanner
{
    public static CategoryMeasurement Measure(CleanupDefinition def, bool elevated, CancellationToken ct)
    {
        if (def.Kind == CleanupKind.RecycleBin)
        {
            var (bytes, items) = RecycleBin.Query();
            return new CategoryMeasurement(bytes, items, Array.Empty<LocationMeasurement>());
        }

        var results = new List<LocationMeasurement>();
        long total = 0, files = 0;
        var now = DateTime.UtcNow;
        foreach (var loc in def.Locations)
        {
            ct.ThrowIfCancellationRequested();
            if (loc.RequiresAdmin && !elevated)
            {
                results.Add(new LocationMeasurement(loc, 0, 0, BlockReason.NeedsAdmin));
                continue;
            }
            if (!FileWalker.CanRead(loc.Path))
            {
                results.Add(new LocationMeasurement(loc, 0, 0, BlockReason.NoAccess));
                continue;
            }
            long b = 0, n = 0;
            foreach (var f in FileWalker.Files(loc.Path, loc.Pattern, loc.Recursive, ct, Skipper(loc)))
            {
                if (!OldEnough(f, loc, now)) continue;
                b += f.Length; n++;
            }
            results.Add(new LocationMeasurement(loc, b, n, BlockReason.None));
            total += b; files += n;
        }
        return new CategoryMeasurement(total, files, results);
    }

    public static CleanResult Clean(CleanupDefinition def, bool elevated, CancellationToken ct, Action<long>? onProgress = null)
    {
        if (def.Kind == CleanupKind.RecycleBin)
        {
            var (bytes, items) = RecycleBin.Query();
            return RecycleBin.Empty() ? new CleanResult(bytes, items, 0) : new CleanResult(0, 0, items);
        }

        long freed = 0, deleted = 0, skipped = 0;
        var now = DateTime.UtcNow;
        foreach (var loc in def.Locations)
        {
            ct.ThrowIfCancellationRequested();
            if (loc.RequiresAdmin && !elevated) continue;
            if (!SafetyGuard.IsSafe(loc)) continue;

            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(loc.Path)) + Path.DirectorySeparatorChar;
            // Note which sub-folders were already old before we start (deleting files updates their timestamps).
            var tidy = loc.Recursive && loc.Pattern == "*";
            var oldDirs = tidy
                ? FileWalker.DirectoriesDeepestFirst(loc.Path, ct, Skipper(loc)).Where(d => IsOldDir(d, loc.MinAge, now)).ToList()
                : new List<string>();

            // Materialise first so deleting does not disturb the enumeration.
            var files = FileWalker.Files(loc.Path, loc.Pattern, loc.Recursive, ct, Skipper(loc)).Where(f => OldEnough(f, loc, now)).ToList();
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                if (!f.FullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { skipped++; continue; }
                try
                {
                    if ((f.Attributes & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(f.FullPath, f.Attributes & ~FileAttributes.ReadOnly);
                    File.Delete(f.FullPath);
                    freed += f.Length; deleted++;
                    onProgress?.Invoke(freed);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++; // in use or protected: leave it alone
                }
            }

            // Tidy up folders that are now empty (never the location root itself).
            foreach (var dir in oldDirs)
            {
                try
                {
                    if (!dir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Directory.EnumerateFileSystemEntries(dir).Any()) continue;
                    Directory.Delete(dir, recursive: false);
                }
                catch { }
            }
        }
        return new CleanResult(freed, deleted, skipped);
    }

    private static Func<string, bool>? Skipper(CleanupLocation loc)
    {
        if (loc.Excludes.Count == 0) return null;
        var set = new HashSet<string>(loc.Excludes.Select(e => Path.TrimEndingDirectorySeparator(e)),
            Platform.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return set.Contains;
    }

    private static bool IsOldDir(string dir, TimeSpan minAge, DateTime nowUtc)
    {
        if (minAge <= TimeSpan.Zero) return true;
        try { return nowUtc - Directory.GetLastWriteTimeUtc(dir) >= minAge; } catch { return false; }
    }

    private static bool OldEnough(in FileEntry f, CleanupLocation loc, DateTime nowUtc)
        => loc.MinAge <= TimeSpan.Zero || nowUtc - f.LastWriteUtc >= loc.MinAge;
}
