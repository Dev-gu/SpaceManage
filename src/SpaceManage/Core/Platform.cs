namespace SpaceManage.Core;

public static class Platform
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsMac => OperatingSystem.IsMacOS();
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>"Recycle Bin" on Windows, "Trash" elsewhere.</summary>
    public static string TrashName => IsWindows ? "Recycle Bin" : "Trash";

    /// <summary>Where a file that was moved to the Trash still lives until the Trash is emptied (macOS/Linux).</summary>
    public static string UnixTrashFolder => IsMac
        ? Path.Combine(Home, ".Trash")
        : Path.Combine(Home, ".local", "share", "Trash");

    public static string FileManagerName => IsWindows ? "File Explorer" : IsMac ? "Finder" : "the file manager";
}
