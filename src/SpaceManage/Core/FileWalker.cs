using System.IO.Enumeration;

namespace SpaceManage.Core;

public readonly record struct FileEntry(string FullPath, long Length, DateTime LastWriteUtc, FileAttributes Attributes);

/// <summary>
/// Fast recursive file enumeration that never follows junctions/symlinks (reparse points),
/// includes hidden/system files, and silently skips folders we are not allowed to read.
/// </summary>
public static class FileWalker
{
    public static IEnumerable<FileEntry> Files(string root, string pattern, bool recursive, CancellationToken ct,
        Func<string, bool>? skipDirectory = null)
    {
        if (!Directory.Exists(root)) yield break;

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        IEnumerator<FileEntry> e;
        try
        {
            e = new FileSystemEnumerable<FileEntry>(root,
                (ref FileSystemEntry x) => new FileEntry(x.ToFullPath(), x.Length, x.LastWriteTimeUtc.UtcDateTime, x.Attributes),
                options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry x) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return !x.IsDirectory && (pattern == "*" || FileSystemName.MatchesSimpleExpression(pattern, x.FileName, ignoreCase: true));
                },
                ShouldRecursePredicate = (ref FileSystemEntry x) =>
                    (x.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    (skipDirectory == null || !skipDirectory(x.ToFullPath())),
            }.GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        using (e)
        {
            while (true)
            {
                bool moved;
                try { moved = e.MoveNext(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
                if (!moved) yield break;
                yield return e.Current;
            }
        }
    }

    /// <summary>Sub-directories (not following reparse points), deepest first. The root itself is not returned.</summary>
    public static List<string> DirectoriesDeepestFirst(string root, CancellationToken ct, Func<string, bool>? skipDirectory = null)
    {
        var result = new List<string>();
        if (!Directory.Exists(root)) return result;
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = 0 };
        try
        {
            var dirs = new FileSystemEnumerable<string>(root, (ref FileSystemEntry x) => x.ToFullPath(), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry x) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return x.IsDirectory && (x.Attributes & FileAttributes.ReparsePoint) == 0 &&
                           (skipDirectory == null || !skipDirectory(x.ToFullPath()));
                },
                ShouldRecursePredicate = (ref FileSystemEntry x) => (x.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    (skipDirectory == null || !skipDirectory(x.ToFullPath())),
            };
            result.AddRange(dirs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        result.Sort((a, b) => b.Length.CompareTo(a.Length));
        return result;
    }

    /// <summary>False if the folder exists but we may not list it (e.g. macOS privacy protection).</summary>
    public static bool CanRead(string dir)
    {
        try { using var e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator(); e.MoveNext(); return true; }
        catch (UnauthorizedAccessException) { return false; }
        catch { return true; }
    }
}
