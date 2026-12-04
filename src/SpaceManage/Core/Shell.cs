using System.Diagnostics;

namespace SpaceManage.Core;

public static class Shell
{
    public static void OpenFolder(string path)
    {
        if (Platform.IsWindows) Start("explorer.exe", $"\"{path}\"");
        else if (Platform.IsMac) Start("open", path);
        else Start("xdg-open", path);
    }

    public static void ShowInFileManager(string filePath)
    {
        if (Platform.IsWindows) Start("explorer.exe", $"/select,\"{filePath}\"");
        else if (Platform.IsMac) Start("open", "-R", filePath);
        else Start("xdg-open", Path.GetDirectoryName(filePath) ?? filePath);
    }

    private static void Start(string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (Platform.IsWindows) { psi.Arguments = string.Join(' ', args); psi.UseShellExecute = true; }
            else foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }
        catch { }
    }

    /// <summary>
    /// Moves files to the Recycle Bin / Trash so they can be restored. Returns the paths that were moved.
    /// On Windows, Windows itself warns before deleting a file that is too big for the Recycle Bin.
    /// </summary>
    public static List<string> MoveToTrash(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0) return new();
        if (Platform.IsWindows)
        {
            var op = new Native.SHFILEOPSTRUCT
            {
                wFunc = Native.FO_DELETE,
                pFrom = string.Join('\0', paths) + '\0',
                fFlags = (ushort)(Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION | Native.FOF_WANTNUKEWARNING),
            };
            Native.SHFileOperation(ref op);
            return paths.Where(p => !File.Exists(p)).ToList();
        }

        var moved = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Platform.IsMac) MacTrash.Move(p);
                else MoveToFreedesktopTrash(p);
                moved.Add(p);
            }
            catch { /* different volume, no permission, etc.: leave the file where it is */ }
        }
        return moved;
    }

    private static string MoveIntoFolder(string file, string folder)
    {
        Directory.CreateDirectory(folder);
        var name = Path.GetFileNameWithoutExtension(file);
        var ext = Path.GetExtension(file);
        var target = Path.Combine(folder, name + ext);
        for (int i = 2; File.Exists(target) || Directory.Exists(target); i++)
            target = Path.Combine(folder, $"{name} {i}{ext}");
        // rename(2) only works on the same volume, so a file on another disk is never copied
        // (File.Move would silently fall back to copy + delete).
        if (UnixRename(file, target) != 0)
            throw new IOException($"Could not move {file} to the trash (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        return target;
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "rename", SetLastError = true)]
    private static extern int UnixRename(string oldPath, string newPath);

    private static void MoveToFreedesktopTrash(string file)
    {
        var trash = Platform.UnixTrashFolder;
        var target = MoveIntoFolder(file, Path.Combine(trash, "files"));
        Directory.CreateDirectory(Path.Combine(trash, "info"));
        File.WriteAllText(Path.Combine(trash, "info", Path.GetFileName(target) + ".trashinfo"),
            $"[Trash Info]\nPath={Uri.EscapeDataString(file).Replace("%2F", "/")}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
    }
}

/// <summary>
/// macOS: NSFileManager.trashItemAtURL, the same call Finder uses. It needs no extra permission,
/// puts files from other disks into that disk's own trash, and makes "Put Back" work.
/// </summary>
internal static class MacTrash
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [System.Runtime.InteropServices.DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [System.Runtime.InteropServices.DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr sel);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr sel, IntPtr arg);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendUtf8(IntPtr target, IntPtr sel, byte[] utf8);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendTrash(IntPtr target, IntPtr sel, IntPtr url, IntPtr resultingUrl, IntPtr error);

    public static void Move(string path)
    {
        var pool = Send(Send(objc_getClass("NSAutoreleasePool"), sel_registerName("alloc")), sel_registerName("init"));
        try
        {
            var utf8 = System.Text.Encoding.UTF8.GetBytes(path + "\0");
            var nsPath = SendUtf8(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), utf8);
            var url = Send(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), nsPath);
            var fm = Send(objc_getClass("NSFileManager"), sel_registerName("defaultManager"));
            if (url == IntPtr.Zero || fm == IntPtr.Zero ||
                SendTrash(fm, sel_registerName("trashItemAtURL:resultingItemURL:error:"), url, IntPtr.Zero, IntPtr.Zero) == 0)
                throw new IOException($"Could not move {path} to the Trash.");
        }
        finally
        {
            Send(pool, sel_registerName("drain"));
        }
    }
}
