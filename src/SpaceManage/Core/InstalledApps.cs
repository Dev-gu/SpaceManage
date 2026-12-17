using System.Diagnostics;
using Microsoft.Win32;

namespace SpaceManage.Core;

/// <summary>
/// Everything that tells us an app is installed on this PC: uninstall entries, Program Files folders,
/// Start menu shortcuts, Store apps, services, startup entries and running programs.
/// Used to tell an app's data folder apart from a folder left behind by an app that is gone.
/// Deliberately generous: if anything at all points at an app, its folder counts as in use.
/// </summary>
public sealed class InstalledAppIndex
{
    private readonly HashSet<string> _tokens = new(StringComparer.Ordinal);
    private readonly List<string> _referencedPaths = new();
    private readonly List<string> _runningPaths = new();

    public static InstalledAppIndex Build()
    {
        var index = new InstalledAppIndex();
        if (!Platform.IsWindows) return index;
        try { index.AddUninstallEntries(); } catch { }
        try { index.AddProgramFolders(); } catch { }
        try { index.AddStartMenu(); } catch { }
        try { index.AddStoreApps(); } catch { }
        try { index.AddServicesAndStartup(); } catch { }
        try { index.AddRunningProcesses(); } catch { }
        return index;
    }

    /// <summary>Lowercase letters and digits only, so "Logitech G HUB" and "logitech-g-hub" compare equal.</summary>
    public static string Norm(string s)
    {
        Span<char> buf = stackalloc char[Math.Min(s.Length, 256)];
        int n = 0;
        foreach (var c in s)
        {
            if (n == buf.Length) break;
            if (char.IsLetterOrDigit(c)) buf[n++] = char.ToLowerInvariant(c);
        }
        return new string(buf[..n]);
    }

    private void AddName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var n = Norm(name);
        if (n.Length >= 3) _tokens.Add(n);
        // Also each word, e.g. "Logitech" from "Logitech G HUB", and the initials-plus-last-word ("lghub").
        var words = name.Split(new[] { ' ', '-', '_', '.', '(', ')', ',' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words)
        {
            var nw = Norm(w);
            if (nw.Length >= 4 && !CommonWords.Contains(nw)) _tokens.Add(nw);
        }
        if (words.Length >= 2)
        {
            var initials = string.Concat(words.Take(words.Length - 1).Select(w => char.ToLowerInvariant(w[0]))) + Norm(words[^1]);
            if (initials.Length >= 4) _tokens.Add(initials);
            var initialsAll = string.Concat(words.Select(w => char.ToLowerInvariant(w[0])));
            if (initialsAll.Length >= 3) _tokens.Add(initialsAll);
        }
    }

    // Words that appear in many product names and would make everything look installed.
    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "microsoft", "windows", "corporation", "software", "update", "runtime", "redistributable", "visual", "version",
        "edition", "driver", "drivers", "games", "studios", "studio", "launcher", "client", "service", "services",
        "system", "tools", "player", "desktop", "setup", "installer", "helper", "package", "framework", "components",
        "english", "x64", "x86", "64bit", "32bit", "inc", "ltd", "llc", "gmbh", "limited", "company", "group", "technologies",
        "entertainment", "interactive", "online", "plugin", "plugins", "extension", "support", "common", "shared", "files",
    };

    private void AddPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var p = path.Trim().Trim('"');
        int exe = p.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) p = p[..(exe + 4)];
        p = Environment.ExpandEnvironmentVariables(p).Trim('"');
        if (p.Length < 4 || !Path.IsPathRooted(p)) return;
        _referencedPaths.Add(p);
        try
        {
            var dir = File.Exists(p) || p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(p) : p;
            if (dir != null) AddName(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)));
            if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) AddName(Path.GetFileNameWithoutExtension(p));
        }
        catch { }
    }

    private void AddUninstallEntries()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
                                             (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(key);
            if (uninstall == null) continue;
            foreach (var sub in uninstall.GetSubKeyNames())
            {
                using var app = uninstall.OpenSubKey(sub);
                if (app == null) continue;
                AddName(app.GetValue("DisplayName") as string);
                AddName(app.GetValue("Publisher") as string);
                AddPath(app.GetValue("InstallLocation") as string);
                AddPath(app.GetValue("DisplayIcon") as string);
                AddPath(app.GetValue("UninstallString") as string);
                if (!sub.StartsWith('{')) AddName(sub);
            }
        }
    }

    private void AddProgramFolders()
    {
        var roots = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var d in SafeDirs(root))
            {
                AddName(Path.GetFileName(d));
                foreach (var d2 in SafeDirs(d)) AddName(Path.GetFileName(d2));
            }
        }
    }

    private void AddStartMenu()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                 })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var f in Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                AddName(Path.GetFileNameWithoutExtension(f));
                AddName(Path.GetFileName(Path.GetDirectoryName(f)));
            }
        }
    }

    private void AddStoreApps()
    {
        // Package folders are named Publisher.App_hash, e.g. "SpotifyAB.SpotifyMusic_zpdnekdrzrea0".
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        foreach (var d in SafeDirs(packages))
        {
            var name = Path.GetFileName(d);
            var us = name.LastIndexOf('_');
            if (us > 0) name = name[..us];
            AddName(name);
            foreach (var part in name.Split('.')) AddName(part);
        }
    }

    private void AddServicesAndStartup()
    {
        using (var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
        {
            if (services != null)
                foreach (var s in services.GetSubKeyNames())
                {
                    using var svc = services.OpenSubKey(s);
                    AddPath(svc?.GetValue("ImagePath") as string);
                }
        }
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce" })
            {
                using var run = hive.OpenSubKey(path);
                if (run == null) continue;
                foreach (var v in run.GetValueNames()) { AddName(v); AddPath(run.GetValue(v) as string); }
            }
        }
    }

    private void AddRunningProcesses()
    {
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                AddName(p.ProcessName);
                var file = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(file)) { _runningPaths.Add(file); AddPath(file); }
            }
            catch { /* protected or exited */ }
            finally { p.Dispose(); }
        }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); } catch { return Array.Empty<string>(); }
    }

    /// <summary>True if a program that is running right now lives inside this folder.</summary>
    public bool HasRunningProgramIn(string folder) => _runningPaths.Any(p => PathUtil.IsSameOrUnder(p, folder));

    /// <summary>True if anything we know about suggests this folder belongs to an installed app.</summary>
    public bool LooksInstalled(string folderName, string folderPath)
    {
        var n = Norm(folderName);
        if (n.Length < 3) return true; // too short to judge: assume it's in use
        if (_tokens.Contains(n)) return true;
        foreach (var t in _tokens)
        {
            if (t.Length >= 4 && n.Length >= 4 && t.Contains(n, StringComparison.Ordinal)) return true;
            if (t.Length >= 5 && n.Contains(t, StringComparison.Ordinal)) return true;
        }
        foreach (var p in _referencedPaths)
            if (PathUtil.IsSameOrUnder(p, folderPath)) return true;
        return HasRunningProgramIn(folderPath);
    }
}
