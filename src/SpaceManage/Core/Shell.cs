using System.Diagnostics;

namespace SpaceManage.Core;

public static class Shell
{
    public static void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    public static void ShowInExplorer(string filePath)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true }); } catch { }
    }

    public static void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    /// <summary>
    /// Sends files to the Recycle Bin (restorable). Windows warns before permanently deleting
    /// a file that cannot be recycled (e.g. too large, or a drive without a Recycle Bin).
    /// </summary>
    public static bool SendToRecycleBin(IReadOnlyCollection<string> paths, IntPtr owner)
    {
        if (paths.Count == 0) return true;
        var op = new Native.SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = Native.FO_DELETE,
            pFrom = string.Join('\0', paths) + '\0', // marshaller adds the final terminator
            fFlags = (ushort)(Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION | Native.FOF_WANTNUKEWARNING),
        };
        int hr = Native.SHFileOperation(ref op);
        return hr == 0 && op.fAnyOperationsAborted == 0;
    }
}
