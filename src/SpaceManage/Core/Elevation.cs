using System.Diagnostics;
using System.Security.Principal;

namespace SpaceManage.Core;

/// <summary>Administrator mode only exists on Windows; on macOS every location we clean belongs to the user.</summary>
public static class Elevation
{
    public static bool IsElevated { get; } = Check();
    public static bool CanElevate => Platform.IsWindows && !IsElevated;

    private static bool Check()
    {
        if (!Platform.IsWindows) return false;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>Relaunches the app with a UAC prompt. Returns false if the user declined.</summary>
    public static bool RestartElevated()
    {
        var exe = Environment.ProcessPath;
        if (exe == null || !Platform.IsWindows) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
