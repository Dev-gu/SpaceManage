using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SpaceManage.Core;

/// <summary>A Windows Disk Cleanup handler (the "Clean up system files" list), run through cleanmgr itself.</summary>
public sealed record DiskCleanupHandler(string Key, string Name, string Description, bool SelectedByDefault, string? MeasurePath);

public enum HibernationMode { Off, Reduced, Full }

/// <summary>
/// Space that only Windows' own tools can free safely: superseded updates, a previous Windows installation,
/// the component store, and the hibernation file. SpaceManage runs Microsoft's tools rather than deleting these files itself.
/// </summary>
public static class WindowsTools
{
    private const string VolumeCaches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
    private const string StateFlags = "StateFlags0777"; // our own Disk Cleanup profile number

    private static string SystemDrive => (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";

    private static readonly DiskCleanupHandler[] Known =
    {
        new("Update Cleanup", "Old Windows Update files",
            "Copies of Windows updates that newer updates replaced. Afterwards you can't uninstall the updates that were cleaned up.", true, null),
        new("Temporary Setup Files", "Windows setup temporary files",
            "Files left by Windows setup and feature updates that finished installing.", true, "$Windows.~BT"),
        new("Windows Upgrade Log Files", "Windows upgrade logs",
            "Logs from past Windows upgrades. Only useful for troubleshooting a failed upgrade.", true, null),
        new("Setup Log Files", "Windows setup logs",
            "Logs written while Windows or its features were installed.", true, null),
        new("Previous Installations", "Previous Windows installation (Windows.old)",
            "Lets you go back to your earlier Windows version within 10 days of an upgrade. Afterwards you can't go back.", false, "Windows.old"),
        new("Windows ESD installation files", "Windows reset files",
            "Used by \"Reset this PC\". Without them, a reset downloads Windows from the internet instead.", false, "ESD"),
        new("Device Driver Packages", "Old driver versions",
            "Older copies of drivers that newer versions replaced. Afterwards you can't roll those drivers back.", false, null),
    };

    public static IReadOnlyList<DiskCleanupHandler> AvailableHandlers()
    {
        if (!Platform.IsWindows) return Array.Empty<DiskCleanupHandler>();
        try
        {
            using var caches = Registry.LocalMachine.OpenSubKey(VolumeCaches);
            if (caches == null) return Array.Empty<DiskCleanupHandler>();
            var names = new HashSet<string>(caches.GetSubKeyNames(), StringComparer.OrdinalIgnoreCase);
            return Known.Where(h => names.Contains(h.Key)).ToList();
        }
        catch { return Array.Empty<DiskCleanupHandler>(); }
    }

    /// <summary>Size of the folder a handler cleans, when it has one we can measure (-1 if unknown).</summary>
    public static long MeasureHandler(DiskCleanupHandler h, CancellationToken ct)
    {
        if (h.MeasurePath == null) return -1;
        var path = Path.Combine(SystemDrive, h.MeasurePath);
        if (!Directory.Exists(path)) return 0;
        return UnusedFinder.Measure(path, ct).Bytes;
    }

    /// <summary>
    /// Runs Windows Disk Cleanup (cleanmgr /sagerun) for the chosen handlers only. Needs administrator.
    /// The temporary profile is removed afterwards so nothing stays configured.
    /// </summary>
    public static async Task RunDiskCleanupAsync(IReadOnlyCollection<string> handlerKeys)
    {
        using (var caches = Registry.LocalMachine.OpenSubKey(VolumeCaches, writable: true))
        {
            if (caches == null) throw new InvalidOperationException("Windows Disk Cleanup isn't available on this PC.");
            foreach (var name in caches.GetSubKeyNames())
            {
                using var k = caches.OpenSubKey(name, writable: true);
                if (k == null) continue;
                if (handlerKeys.Contains(name, StringComparer.OrdinalIgnoreCase)) k.SetValue(StateFlags, 2, RegistryValueKind.DWord);
                else k.DeleteValue(StateFlags, throwOnMissingValue: false);
            }
        }
        try
        {
            await RunAsync("cleanmgr.exe", "/sagerun:777", hidden: false);
        }
        finally
        {
            try
            {
                using var caches = Registry.LocalMachine.OpenSubKey(VolumeCaches, writable: true);
                if (caches != null)
                    foreach (var name in caches.GetSubKeyNames())
                    {
                        using var k = caches.OpenSubKey(name, writable: true);
                        k?.DeleteValue(StateFlags, throwOnMissingValue: false);
                    }
            }
            catch { }
        }
    }

    public sealed record ComponentStoreInfo(string ActualSize, string Reclaimable, bool CleanupRecommended, string Raw);

    /// <summary>DISM /AnalyzeComponentStore. Needs administrator and takes a minute or two.</summary>
    public static async Task<ComponentStoreInfo> AnalyzeComponentStoreAsync()
    {
        var (code, output) = await RunAsync("dism.exe", "/Online /Cleanup-Image /AnalyzeComponentStore /English");
        if (code != 0) throw new InvalidOperationException(LastLine(output) ?? $"DISM stopped with error {code}.");
        string Find(string label)
        {
            var m = Regex.Match(output, Regex.Escape(label) + @"\s*:\s*(.+)");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
        return new ComponentStoreInfo(
            Find("Actual Size of Component Store"),
            Find("Number of Reclaimable Packages"),
            Find("Component Store Cleanup Recommended").StartsWith("Yes", StringComparison.OrdinalIgnoreCase),
            output);
    }

    /// <summary>DISM /StartComponentCleanup (optionally /ResetBase). Needs administrator; can take several minutes.</summary>
    public static async Task CleanComponentStoreAsync(bool resetBase)
    {
        var (code, output) = await RunAsync("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup" + (resetBase ? " /ResetBase" : "") + " /English");
        if (code != 0) throw new InvalidOperationException(LastLine(output) ?? $"DISM stopped with error {code}.");
    }

    // ---------------- Hibernation ----------------

    public static long HibernationFileBytes()
    {
        try
        {
            var f = Directory.EnumerateFiles(SystemDrive, "hiberfil.sys", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }).FirstOrDefault();
            return f == null ? 0 : new FileInfo(f).Length;
        }
        catch { return 0; }
    }

    public static HibernationMode CurrentHibernation()
    {
        try
        {
            using var power = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            if (power?.GetValue("HibernateEnabled") is int enabled && enabled == 0) return HibernationMode.Off;
            if (power?.GetValue("HiberFileType") is int type && type == 1) return HibernationMode.Reduced;
            return HibernationFileBytes() > 0 || power?.GetValue("HibernateEnabled") is 1 ? HibernationMode.Full : HibernationMode.Off;
        }
        catch { return HibernationFileBytes() > 0 ? HibernationMode.Full : HibernationMode.Off; }
    }

    /// <summary>powercfg /hibernate. Needs administrator.</summary>
    public static async Task SetHibernationAsync(HibernationMode mode)
    {
        if (mode == HibernationMode.Off)
        {
            await Check(RunAsync("powercfg.exe", "/hibernate off"));
            return;
        }
        await Check(RunAsync("powercfg.exe", "/hibernate on"));
        await Check(RunAsync("powercfg.exe", "/hibernate /type " + (mode == HibernationMode.Reduced ? "reduced" : "full")));
    }

    private static async Task Check(Task<(int Code, string Output)> run)
    {
        var (code, output) = await run;
        if (code != 0) throw new InvalidOperationException(LastLine(output) ?? $"Windows reported error {code}.");
    }

    // ---------------- Other ----------------

    /// <summary>Opens System Properties > System Protection, where restore point space is managed.</summary>
    public static void OpenSystemProtection()
    {
        try { Process.Start(new ProcessStartInfo("SystemPropertiesProtection.exe") { UseShellExecute = true }); } catch { }
    }

    /// <summary>
    /// True if NTFS doesn't record when files were last opened (a common Windows default). Then "last used"
    /// can only mean "last changed", which Deep clean says on screen.
    /// </summary>
    public static bool LastAccessTrackingOff()
    {
        if (!Platform.IsWindows) return false;
        try
        {
            using var fs = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
            var v = fs?.GetValue("NtfsDisableLastAccessUpdate");
            long value = v switch { int i => (uint)i, long l => l, _ => 0 };
            return (value & 1) == 1;
        }
        catch { return false; }
    }

    private static string? LastLine(string output)
        => output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);

    private static async Task<(int Code, string Output)> RunAsync(string exe, string args, bool hidden = true)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
        {
            UseShellExecute = false,
            CreateNoWindow = hidden,
            RedirectStandardOutput = hidden,
            RedirectStandardError = hidden,
        };
        if (hidden) { psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8; }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Couldn't start {exe}.");
        var sb = new StringBuilder();
        if (hidden)
        {
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            sb.Append(await outTask).Append(await errTask);
        }
        else await p.WaitForExitAsync();
        return (p.ExitCode, sb.ToString());
    }
}
