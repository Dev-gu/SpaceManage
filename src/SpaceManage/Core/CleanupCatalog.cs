namespace SpaceManage.Core;

/// <summary>
/// The list of things SpaceManage knows how to clean. Every entry is a cache, temp or log location
/// that Windows or the owning app recreates on its own. Personal files are never included.
/// </summary>
public static class CleanupCatalog
{
    public const string GroupSystem = "Windows";
    public const string GroupBrowsers = "Web browsers";
    public const string GroupApps = "Apps";
    public const string GroupDev = "Developer caches";

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static IReadOnlyList<CleanupDefinition> Build()
    {
        var list = new List<CleanupDefinition>();

        // ---------------- Windows ----------------
        list.Add(new()
        {
            Id = "user-temp", Group = GroupSystem, Glyph = "\uE7C3", SelectedByDefault = true,
            Name = "Temporary files",
            Description = "Files apps left in your Temp folder. Only files untouched for 24 hours are removed.",
            Locations = Existing(Loc(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), minAge: OneDay)),
        });
        list.Add(new()
        {
            Id = "windows-temp", Group = GroupSystem, Glyph = "\uE7C3", SelectedByDefault = true,
            Name = "Windows temporary files",
            Description = "Temporary files created by Windows and installers. Only files untouched for 24 hours are removed.",
            Locations = Existing(Loc(Path.Combine(WinDir, "Temp"), minAge: OneDay, admin: true)),
        });
        list.Add(new()
        {
            Id = "recycle-bin", Group = GroupSystem, Glyph = "\uE74D", SelectedByDefault = false,
            Kind = CleanupKind.RecycleBin,
            Name = "Recycle Bin",
            Description = "Files you already deleted. Emptying it means they can no longer be restored.",
            Note = "Not selected by default, so you can check it for anything you still want first.",
        });
        list.Add(new()
        {
            Id = "thumbnails", Group = GroupSystem, Glyph = "\uE91B", SelectedByDefault = true,
            Name = "Thumbnail cache",
            Description = "Picture and video previews File Explorer has saved. They are rebuilt when you browse folders.",
            Note = "Explorer keeps some of these open, so a few may be skipped.",
            Locations = Existing(
                Loc(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db", recursive: false),
                Loc(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "iconcache_*.db", recursive: false)),
        });
        list.Add(new()
        {
            Id = "windows-update", Group = GroupSystem, Glyph = "\uE895", SelectedByDefault = true,
            Name = "Windows Update downloads",
            Description = "Update packages Windows already downloaded. Windows downloads them again if it still needs them.",
            Note = "Files that an update is using right now are skipped.",
            Locations = Existing(Loc(Path.Combine(WinDir, @"SoftwareDistribution\Download"), minAge: OneDay, admin: true)),
        });
        list.Add(new()
        {
            Id = "delivery-optimization", Group = GroupSystem, Glyph = "\uE896", SelectedByDefault = true,
            Name = "Delivery Optimization files",
            Description = "Update pieces Windows keeps to share with other PCs. Safe to remove.",
            Locations = Existing(Loc(Path.Combine(WinDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"), admin: true)),
        });
        list.Add(new()
        {
            Id = "inetcache", Group = GroupSystem, Glyph = "\uE774", SelectedByDefault = true,
            Name = "Windows internet cache",
            Description = "Web content cached by Windows components and older apps (INetCache).",
            Locations = Existing(Loc(Path.Combine(Local, @"Microsoft\Windows\INetCache"))),
        });
        list.Add(new()
        {
            Id = "shader-cache", Group = GroupSystem, Glyph = "\uE7F4", SelectedByDefault = false,
            Name = "Graphics shader caches",
            Description = "DirectX and graphics driver shader caches (DirectX, NVIDIA, AMD, Intel). Rebuilt automatically.",
            Note = "Not selected by default: games may stutter or load slower until the caches rebuild.",
            Locations = Existing(
                Loc(Path.Combine(Local, "D3DSCache")),
                Loc(Path.Combine(Local, @"NVIDIA\DXCache")),
                Loc(Path.Combine(Local, @"NVIDIA\GLCache")),
                Loc(Path.Combine(Local, @"AMD\DxCache")),
                Loc(Path.Combine(Local, @"AMD\DxcCache")),
                Loc(Path.Combine(Local, @"AMD\GLCache")),
                Loc(Path.Combine(Local, @"AMD\VkCache")),
                Loc(Path.Combine(Local, @"Intel\ShaderCache"))),
        });
        list.Add(new()
        {
            Id = "error-reports", Group = GroupSystem, Glyph = "\uE7BA", SelectedByDefault = true,
            Name = "Windows error reports",
            Description = "Crash and problem reports that Windows has already processed or queued.",
            Locations = Existing(
                Loc(Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive")),
                Loc(Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue")),
                Loc(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive"), admin: true),
                Loc(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue"), admin: true)),
        });
        list.Add(new()
        {
            Id = "crash-dumps", Group = GroupSystem, Glyph = "\uEBE8", SelectedByDefault = false,
            Name = "Crash dump files",
            Description = "Memory dumps saved when an app or Windows crashed. Only useful if you are troubleshooting a crash.",
            Locations = Existing(
                Loc(Path.Combine(Local, "CrashDumps")),
                Loc(Path.Combine(WinDir, "Minidump"), admin: true),
                Loc(WinDir, "MEMORY.DMP", recursive: false, admin: true)),
        });

        // ---------------- Browsers ----------------
        AddBrowser(list, "chrome", "Google Chrome", Chromium(Path.Combine(Local, @"Google\Chrome\User Data")));
        AddBrowser(list, "edge", "Microsoft Edge", Chromium(Path.Combine(Local, @"Microsoft\Edge\User Data")));
        AddBrowser(list, "brave", "Brave", Chromium(Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")));
        AddBrowser(list, "vivaldi", "Vivaldi", Chromium(Path.Combine(Local, @"Vivaldi\User Data")));
        AddBrowser(list, "opera", "Opera", Existing(
            Loc(Path.Combine(Local, @"Opera Software\Opera Stable\Cache")),
            Loc(Path.Combine(Roaming, @"Opera Software\Opera Stable\Code Cache")),
            Loc(Path.Combine(Roaming, @"Opera Software\Opera Stable\GPUCache")),
            Loc(Path.Combine(Local, @"Opera Software\Opera GX Stable\Cache")),
            Loc(Path.Combine(Roaming, @"Opera Software\Opera GX Stable\Code Cache")),
            Loc(Path.Combine(Roaming, @"Opera Software\Opera GX Stable\GPUCache"))));
        AddBrowser(list, "firefox", "Mozilla Firefox", Firefox());

        // ---------------- Apps ----------------
        AddApp(list, "discord", "Discord", "\uE8BD", ElectronCaches(Path.Combine(Roaming, "discord")));
        AddApp(list, "teams-classic", "Microsoft Teams (classic)", "\uE8BD", ElectronCaches(Path.Combine(Roaming, @"Microsoft\Teams")));
        AddApp(list, "slack", "Slack", "\uE8BD", ElectronCaches(Path.Combine(Roaming, "Slack")));
        AddApp(list, "vscode", "Visual Studio Code", "\uE943", Existing(
            ElectronCaches(Path.Combine(Roaming, "Code")).Concat(new[]
            {
                Loc(Path.Combine(Roaming, @"Code\CachedData")),
                Loc(Path.Combine(Roaming, @"Code\CachedExtensionVSIXs")),
            }).ToArray()));
        AddApp(list, "steam", "Steam web browser cache", "\uE7FC", Existing(Loc(Path.Combine(Local, @"Steam\htmlcache"))));
        list.Add(new()
        {
            Id = "adobe-media", Group = GroupApps, Glyph = "\uE714", SelectedByDefault = false,
            Name = "Adobe media cache",
            Description = "Audio and video preview files from Premiere Pro, After Effects and other Adobe apps.",
            Note = "Adobe apps rebuild these when you reopen a project, which can take a while.",
            Locations = Existing(
                Loc(Path.Combine(Roaming, @"Adobe\Common\Media Cache Files")),
                Loc(Path.Combine(Roaming, @"Adobe\Common\Media Cache"))),
        });

        // ---------------- Developer ----------------
        AddDev(list, "npm", "npm cache", Loc(Path.Combine(Local, "npm-cache")));
        AddDev(list, "yarn", "Yarn cache", Loc(Path.Combine(Local, @"Yarn\Cache")));
        AddDev(list, "pip", "pip cache", Loc(Path.Combine(Local, @"pip\cache")));
        AddDev(list, "nuget", "NuGet HTTP cache", Loc(Path.Combine(Local, @"NuGet\v3-cache")), Loc(Path.Combine(Local, @"NuGet\plugins-cache")));
        AddDev(list, "cargo", "Cargo download cache", Loc(Path.Combine(Profile, @".cargo\registry\cache")));
        AddDev(list, "go", "Go build cache", Loc(Path.Combine(Local, "go-build")));

        // Drop empty optional entries (apps that are not installed). Core Windows entries always show.
        return list.Where(d => d.Kind == CleanupKind.RecycleBin || d.Locations.Count > 0 || d.Group == GroupSystem).ToList();
    }

    private static CleanupLocation Loc(string path, string pattern = "*", bool recursive = true, TimeSpan? minAge = null, bool admin = false)
        => new() { Path = path, Pattern = pattern, Recursive = recursive, MinAge = minAge ?? TimeSpan.Zero, RequiresAdmin = admin };

    private static IReadOnlyList<CleanupLocation> Existing(params CleanupLocation[] locs)
        => locs.Where(l => SafetyGuard.IsSafe(l) && SafeExists(l.Path)).ToList();

    private static bool SafeExists(string path)
    {
        try { return Directory.Exists(path); } catch { return false; }
    }

    private static IEnumerable<string> SafeSubdirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); } catch { return Array.Empty<string>(); }
    }

    private static readonly string[] ChromiumProfileCaches = { "Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache" };
    private static readonly string[] ChromiumSharedCaches = { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" };

    private static IReadOnlyList<CleanupLocation> Chromium(string userData)
    {
        if (!SafeExists(userData)) return Array.Empty<CleanupLocation>();
        var locs = new List<CleanupLocation>();
        foreach (var profile in SafeSubdirs(userData))
        {
            var name = Path.GetFileName(profile);
            if (name is "Default" or "Guest Profile" or "System Profile" || name.StartsWith("Profile ", StringComparison.Ordinal))
                locs.AddRange(ChromiumProfileCaches.Select(c => Loc(Path.Combine(profile, c))));
        }
        locs.AddRange(ChromiumSharedCaches.Select(c => Loc(Path.Combine(userData, c))));
        return Existing(locs.ToArray());
    }

    private static IReadOnlyList<CleanupLocation> Firefox()
    {
        var profiles = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (!SafeExists(profiles)) return Array.Empty<CleanupLocation>();
        return Existing(SafeSubdirs(profiles)
            .SelectMany(p => new[] { Loc(Path.Combine(p, "cache2")), Loc(Path.Combine(p, "startupCache")) })
            .ToArray());
    }

    private static CleanupLocation[] ElectronCaches(string root)
        => Existing(new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" }
            .Select(c => Loc(Path.Combine(root, c))).ToArray()).ToArray();

    private static void AddBrowser(List<CleanupDefinition> list, string id, string name, IReadOnlyList<CleanupLocation> locs)
    {
        if (locs.Count == 0) return;
        list.Add(new()
        {
            Id = "browser-" + id, Group = GroupBrowsers, Glyph = "\uE774", SelectedByDefault = true,
            Name = name + " cache",
            Description = "Cached web pages, images and scripts. Your passwords, history, cookies and bookmarks are not touched.",
            Note = $"Close {name} before cleaning. Files it has open are skipped.",
            Locations = locs,
        });
    }

    private static void AddApp(List<CleanupDefinition> list, string id, string name, string glyph, IReadOnlyList<CleanupLocation> locs)
    {
        if (locs.Count == 0) return;
        list.Add(new()
        {
            Id = "app-" + id, Group = GroupApps, Glyph = glyph, SelectedByDefault = true,
            Name = name.EndsWith("cache") ? name : name + " cache",
            Description = $"Cached images, scripts and GPU data saved by {name.Replace(" web browser cache", "")}. It rebuilds them as needed.",
            Note = "Close the app before cleaning. Files it has open are skipped.",
            Locations = locs,
        });
    }

    private static void AddDev(List<CleanupDefinition> list, string id, string name, params CleanupLocation[] locs)
    {
        var existing = Existing(locs);
        if (existing.Count == 0) return;
        list.Add(new()
        {
            Id = "dev-" + id, Group = GroupDev, Glyph = "\uE943", SelectedByDefault = false,
            Name = name,
            Description = "Downloaded package cache. Packages are downloaded again the next time a project needs them.",
            Locations = existing,
        });
    }
}
