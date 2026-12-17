namespace SpaceManage.Core;

/// <summary>
/// The list of things SpaceManage knows how to clean. Every entry is a cache, temp or log location
/// that Windows or the owning app recreates on its own. Personal files are never included.
/// </summary>
public static class CleanupCatalog
{
    public static readonly string GroupSystem = Platform.IsWindows ? "Windows" : Platform.IsMac ? "macOS" : "System";
    public const string GroupBrowsers = "Web browsers";
    public const string GroupApps = "Apps";
    public const string GroupDev = "Developer caches";

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string LocalLow => Path.Combine(Profile, @"AppData\LocalLow");
    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    public static IReadOnlyList<CleanupDefinition> Build() => Platform.IsWindows ? BuildWindows() : BuildUnix();

    private static IReadOnlyList<CleanupDefinition> BuildWindows()
    {
        var list = new List<CleanupDefinition>();

        // ---------------- Windows ----------------
        list.Add(new()
        {
            Id = "user-temp", Group = GroupSystem, Glyph = "IconDocument", SelectedByDefault = true,
            Name = "Temporary files",
            Description = "Files apps left in your Temp folder. Only files untouched for 24 hours are removed.",
            Locations = Existing(Loc(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), minAge: OneDay)),
        });
        list.Add(new()
        {
            Id = "windows-temp", Group = GroupSystem, Glyph = "IconDocument", SelectedByDefault = true,
            Name = "Windows temporary files",
            Description = "Temporary files created by Windows and installers. Only files untouched for 24 hours are removed.",
            Locations = Existing(Loc(Path.Combine(WinDir, "Temp"), minAge: OneDay, admin: true)),
        });
        list.Add(new()
        {
            Id = "recycle-bin", Group = GroupSystem, Glyph = "IconDelete", SelectedByDefault = false,
            Kind = CleanupKind.RecycleBin,
            Name = Platform.TrashName,
            Description = "Files you already deleted. Emptying it means they can no longer be restored.",
            Note = "Not selected by default, so you can check it for anything you still want first.",
        });
        list.Add(new()
        {
            Id = "thumbnails", Group = GroupSystem, Glyph = "IconImage", SelectedByDefault = true,
            Name = "Thumbnail cache",
            Description = "Picture and video previews File Explorer has saved. They are rebuilt when you browse folders.",
            Note = "Explorer keeps some of these open, so a few may be skipped.",
            Locations = Existing(
                Loc(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db", recursive: false),
                Loc(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "iconcache_*.db", recursive: false)),
        });
        list.Add(new()
        {
            Id = "windows-update", Group = GroupSystem, Glyph = "IconArrowSync", SelectedByDefault = true,
            Name = "Windows Update downloads",
            Description = "Update packages Windows already downloaded. Windows downloads them again if it still needs them.",
            Note = "Files that an update is using right now are skipped.",
            Locations = Existing(Loc(Path.Combine(WinDir, @"SoftwareDistribution\Download"), minAge: OneDay, admin: true)),
        });
        list.Add(new()
        {
            Id = "delivery-optimization", Group = GroupSystem, Glyph = "IconArrowDownload", SelectedByDefault = true,
            Name = "Delivery Optimization files",
            Description = "Update pieces Windows keeps to share with other PCs. Safe to remove.",
            Locations = Existing(Loc(Path.Combine(WinDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"), admin: true)),
        });
        list.Add(new()
        {
            Id = "inetcache", Group = GroupSystem, Glyph = "IconGlobe", SelectedByDefault = true,
            Name = "Windows internet cache",
            Description = "Web content cached by Windows components and older apps (INetCache).",
            Locations = Existing(Loc(Path.Combine(Local, @"Microsoft\Windows\INetCache"))),
        });
        list.Add(new()
        {
            Id = "shader-cache", Group = GroupSystem, Glyph = "IconGames", SelectedByDefault = false,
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
            Id = "error-reports", Group = GroupSystem, Glyph = "IconWarning", SelectedByDefault = true,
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
            Id = "crash-dumps", Group = GroupSystem, Glyph = "IconBug", SelectedByDefault = false,
            Name = "Crash dump files",
            Description = "Memory dumps saved when an app or Windows crashed. Only useful if you are troubleshooting a crash.",
            Locations = Existing(
                Loc(Path.Combine(Local, "CrashDumps")),
                Loc(Path.Combine(WinDir, "Minidump"), admin: true),
                Loc(WinDir, "MEMORY.DMP", recursive: false, admin: true),
                Loc(Path.Combine(Local, @"Overwolf\CrashDumps"))),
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
        AddApp(list, "discord", "Discord", "IconChat", ElectronCaches(Path.Combine(Roaming, "discord")));
        AddApp(list, "teams-classic", "Microsoft Teams (classic)", "IconChat", ElectronCaches(Path.Combine(Roaming, @"Microsoft\Teams")));
        AddApp(list, "slack", "Slack", "IconChat", ElectronCaches(Path.Combine(Roaming, "Slack")));
        AddApp(list, "vscode", "Visual Studio Code", "IconCode", Existing(
            ElectronCaches(Path.Combine(Roaming, "Code")).Concat(new[]
            {
                Loc(Path.Combine(Roaming, @"Code\CachedData")),
                Loc(Path.Combine(Roaming, @"Code\CachedExtensionVSIXs")),
            }).ToArray()));
        AddApp(list, "steam", "Steam web browser cache", "IconGames", Existing(Loc(Path.Combine(Local, @"Steam\htmlcache"))));
        list.Add(new()
        {
            Id = "adobe-media", Group = GroupApps, Glyph = "IconVideo", SelectedByDefault = false,
            Name = "Adobe media cache",
            Description = "Audio and video preview files from Premiere Pro, After Effects and other Adobe apps.",
            Note = "Adobe apps rebuild these when you reopen a project, which can take a while.",
            Locations = Existing(
                Loc(Path.Combine(Roaming, @"Adobe\Common\Media Cache Files")),
                Loc(Path.Combine(Roaming, @"Adobe\Common\Media Cache"))),
        });

        AddApp(list, new CleanupDefinition
        {
            Id = "app-nvidia-old-drivers", Group = GroupApps, Glyph = "IconArrowDownload", SelectedByDefault = true,
            Name = "Old NVIDIA driver installers",
            Description = "Driver installers the NVIDIA app downloaded for earlier updates, plus their unpacked copies. The newest one is kept.",
            Note = "Each old driver takes 3 to 4 GB. You can still download any driver again from NVIDIA.",
            Locations = NvidiaOldDrivers(),
        });
        AddApp(list, new CleanupDefinition
        {
            Id = "app-nvidia-legacy-downloader", Group = GroupApps, Glyph = "IconArrowDownload", SelectedByDefault = true,
            Name = "NVIDIA GeForce Experience downloads",
            Description = "Driver downloads left behind by GeForce Experience, which the NVIDIA app replaced.",
            Locations = NvidiaLegacyDownloads(),
        });
        AddApp(list, new CleanupDefinition
        {
            Id = "app-ubisoft-patches", Group = GroupApps, Glyph = "IconArrowSync", SelectedByDefault = true,
            Name = "Old Ubisoft Connect updates",
            Description = "Launcher update packages Ubisoft Connect keeps after installing them. The newest one is kept.",
            Locations = KeepNewestNumbered(Path.Combine(ProgramData, @"Ubisoft\Ubisoft Game Launcher\patch")),
        });
        AddApp(list, new CleanupDefinition
        {
            Id = "app-oculus-staging", Group = GroupApps, Glyph = "IconGames", SelectedByDefault = false,
            Name = "Meta Quest Link install leftovers",
            Description = "Half-finished game downloads and updates the Meta Quest Link app (Oculus) left in its Staging folder.",
            Note = "Not selected by default. Only files untouched for 7 days are removed, so a download in progress is left alone.",
            Locations = Existing(Loc(Path.Combine(ProgramFiles, @"Oculus\Software\Staging"), minAge: TimeSpan.FromDays(7), admin: true)),
        });
        AddApp(list, new CleanupDefinition
        {
            Id = "app-bonelab-mod-temp", Group = GroupApps, Glyph = "IconGames", SelectedByDefault = false,
            Name = "BONELAB mod download leftovers",
            Description = "Temporary and staging folders BONELAB uses while it downloads mods. Installed mods and saves are not touched.",
            Note = "Not selected by default. Close BONELAB first. Only files untouched for 24 hours are removed.",
            Locations = Existing(
                Loc(Path.Combine(LocalLow, @"Stress Level Zero\BONELAB\ModsTemp"), minAge: OneDay),
                Loc(Path.Combine(LocalLow, @"Stress Level Zero\BONELAB\ModsStaging"), minAge: OneDay)),
        });

        // ---------------- Developer ----------------
        AddDev(list, "npm", "npm cache", Loc(Path.Combine(Local, "npm-cache")));
        AddDev(list, "uv", "uv cache (Python)", Loc(Path.Combine(Local, @"uv\cache")));
        AddDev(list, "yarn", "Yarn cache", Loc(Path.Combine(Local, @"Yarn\Cache")));
        AddDev(list, "pip", "pip cache", Loc(Path.Combine(Local, @"pip\cache")));
        AddDev(list, "nuget", "NuGet HTTP cache", Loc(Path.Combine(Local, @"NuGet\v3-cache")), Loc(Path.Combine(Local, @"NuGet\plugins-cache")));
        AddDev(list, "cargo", "Cargo download cache", Loc(Path.Combine(Profile, @".cargo\registry\cache")));
        AddDev(list, "go", "Go build cache", Loc(Path.Combine(Local, "go-build")));

        // Drop empty optional entries (apps that are not installed). Core Windows entries always show.
        return list.Where(d => d.Kind == CleanupKind.RecycleBin || d.Locations.Count > 0 || d.Group == GroupSystem).ToList();
    }


    // =====================================================================================
    // macOS (and Linux, which shares the same layout ideas: ~/.cache instead of ~/Library/Caches)
    // =====================================================================================
    private static IReadOnlyList<CleanupDefinition> BuildUnix()
    {
        var list = new List<CleanupDefinition>();
        bool mac = Platform.IsMac;
        string home = Profile;
        string lib = Path.Combine(home, "Library");
        string caches = mac ? Path.Combine(lib, "Caches") : Path.Combine(home, ".cache");
        string support = mac ? Path.Combine(lib, "Application Support") : Path.Combine(home, ".config");

        // Folders inside the caches folder that get their own row, so nothing is counted twice.
        var browserCaches = new Dictionary<string, string[]>
        {
            ["chrome"] = mac ? new[] { "Google/Chrome" } : new[] { "google-chrome" },
            ["edge"] = mac ? new[] { "Microsoft Edge" } : new[] { "microsoft-edge" },
            ["brave"] = mac ? new[] { "BraveSoftware/Brave-Browser" } : new[] { "BraveSoftware/Brave-Browser" },
            ["vivaldi"] = mac ? new[] { "Vivaldi" } : new[] { "vivaldi" },
            ["opera"] = mac ? new[] { "com.operasoftware.Opera", "com.operasoftware.OperaGX" } : new[] { "opera" },
            ["firefox"] = mac ? new[] { "Firefox" } : new[] { "mozilla" },
        };
        var devCaches = new Dictionary<string, string>
        {
            ["homebrew"] = "Homebrew", ["yarn"] = "Yarn", ["pip"] = "pip", ["cocoapods"] = "CocoaPods",
            ["go"] = mac ? "go-build" : "go-build",
        };
        var excluded = browserCaches.Values.SelectMany(v => v).Concat(devCaches.Values)
            .Select(sub => Path.Combine(caches, sub)).ToList();

        // ---------------- System ----------------
        list.Add(new()
        {
            Id = "user-caches", Group = GroupSystem, Glyph = "IconBroom", SelectedByDefault = true,
            Name = "App cache files",
            Description = "Files apps keep to load faster. Apps rebuild them as needed. Only files untouched for 24 hours are removed.",
            Note = mac ? "Some caches are protected by macOS and are skipped." : null,
            Locations = Existing(Loc(caches, minAge: OneDay, excludes: excluded)),
        });
        list.Add(new()
        {
            Id = "logs", Group = GroupSystem, Glyph = "IconDocumentText", SelectedByDefault = true,
            Name = mac ? "Log files and crash reports" : "Log files",
            Description = "Diagnostic logs written by apps and the system for your account. Only logs older than 24 hours are removed.",
            Locations = mac ? Existing(Loc(Path.Combine(lib, "Logs"), minAge: OneDay))
                            : Existing(Loc(Path.Combine(home, ".local", "state"), "*.log", minAge: OneDay)),
        });
        list.Add(new()
        {
            Id = "trash", Group = GroupSystem, Glyph = "IconDelete", SelectedByDefault = false,
            Name = "Trash",
            Description = "Files you already deleted. Emptying it means they can no longer be restored.",
            Note = mac ? "Not selected by default. If it shows \"No access\", give SpaceManage Full Disk Access in System Settings > Privacy & Security."
                       : "Not selected by default, so you can check it for anything you still want first.",
            Locations = mac ? Existing(Loc(Platform.UnixTrashFolder))
                            : Existing(Loc(Path.Combine(Platform.UnixTrashFolder, "files")), Loc(Path.Combine(Platform.UnixTrashFolder, "info"))),
        });

        // ---------------- Browsers ----------------
        AddBrowser(list, "chrome", "Google Chrome", Existing(SubLocs(caches, browserCaches["chrome"])
            .Concat(Chromium(Path.Combine(support, mac ? "Google/Chrome" : "google-chrome"))).ToArray()));
        AddBrowser(list, "edge", "Microsoft Edge", Existing(SubLocs(caches, browserCaches["edge"])
            .Concat(Chromium(Path.Combine(support, mac ? "Microsoft Edge" : "microsoft-edge"))).ToArray()));
        AddBrowser(list, "brave", "Brave", Existing(SubLocs(caches, browserCaches["brave"])
            .Concat(Chromium(Path.Combine(support, "BraveSoftware/Brave-Browser"))).ToArray()));
        AddBrowser(list, "vivaldi", "Vivaldi", Existing(SubLocs(caches, browserCaches["vivaldi"])
            .Concat(Chromium(Path.Combine(support, mac ? "Vivaldi" : "vivaldi"))).ToArray()));
        AddBrowser(list, "opera", "Opera", Existing(SubLocs(caches, browserCaches["opera"])
            .Concat(ElectronCaches(Path.Combine(support, mac ? "com.operasoftware.Opera" : "opera"))).ToArray()));
        AddBrowser(list, "firefox", "Mozilla Firefox", Existing(SubLocs(caches, browserCaches["firefox"]).ToArray()));

        // ---------------- Apps ----------------
        AddApp(list, "discord", "Discord", "IconChat", ElectronCaches(Path.Combine(support, "discord")));
        AddApp(list, "slack", "Slack", "IconChat", ElectronCaches(Path.Combine(support, "Slack")));
        AddApp(list, "vscode", "Visual Studio Code", "IconCode", Existing(
            ElectronCaches(Path.Combine(support, "Code")).Concat(new[]
            {
                Loc(Path.Combine(support, "Code", "CachedData")),
                Loc(Path.Combine(support, "Code", "CachedExtensionVSIXs")),
            }).ToArray()));

        // ---------------- Developer ----------------
        if (mac)
        {
            list.Add(new()
            {
                Id = "dev-xcode-derived", Group = GroupDev, Glyph = "IconCode", SelectedByDefault = false,
                Name = "Xcode build data (DerivedData)",
                Description = "Intermediate build files. Xcode rebuilds them the next time you build a project.",
                Locations = Existing(Loc(Path.Combine(lib, "Developer/Xcode/DerivedData"))),
            });
            list.Add(new()
            {
                Id = "dev-xcode-devicesupport", Group = GroupDev, Glyph = "IconCode", SelectedByDefault = false,
                Name = "Xcode device support files",
                Description = "Debug symbols for iPhone and iPad versions you connected before. Xcode downloads them again when needed.",
                Locations = Existing(Loc(Path.Combine(lib, "Developer/Xcode/iOS DeviceSupport"))),
            });
            list.Add(new()
            {
                Id = "dev-simulator-caches", Group = GroupDev, Glyph = "IconCode", SelectedByDefault = false,
                Name = "iOS Simulator caches",
                Description = "Cached data from the iOS Simulator. Simulators and their apps are not removed.",
                Locations = Existing(Loc(Path.Combine(lib, "Developer/CoreSimulator/Caches"))),
            });
            list.RemoveAll(d => d.Group == GroupDev && d.Locations.Count == 0);
        }
        AddDev(list, "homebrew", "Homebrew download cache", Loc(Path.Combine(caches, devCaches["homebrew"])));
        AddDev(list, "npm", "npm cache", Loc(Path.Combine(home, ".npm", "_cacache")));
        AddDev(list, "yarn", "Yarn cache", Loc(Path.Combine(caches, devCaches["yarn"])));
        AddDev(list, "pip", "pip cache", Loc(Path.Combine(caches, devCaches["pip"])));
        AddDev(list, "cocoapods", "CocoaPods cache", Loc(Path.Combine(caches, devCaches["cocoapods"])));
        AddDev(list, "nuget", "NuGet HTTP cache", Loc(Path.Combine(home, ".local", "share", "NuGet", "v3-cache")), Loc(Path.Combine(home, ".local", "share", "NuGet", "http-cache")));
        AddDev(list, "cargo", "Cargo download cache", Loc(Path.Combine(home, ".cargo", "registry", "cache")));
        AddDev(list, "go", "Go build cache", Loc(Path.Combine(caches, devCaches["go"])));

        return list.Where(d => d.Locations.Count > 0 || d.Group == GroupSystem).ToList();
    }

    private static IEnumerable<CleanupLocation> SubLocs(string root, IEnumerable<string> subs)
        => subs.Select(s => Loc(Path.Combine(root, s)));

    private static CleanupLocation Loc(string path, string pattern = "*", bool recursive = true, TimeSpan? minAge = null, bool admin = false,
        IReadOnlyList<string>? excludes = null)
        => new() { Path = path, Pattern = pattern, Recursive = recursive, MinAge = minAge ?? TimeSpan.Zero, RequiresAdmin = admin,
                   Excludes = excludes ?? Array.Empty<string>() };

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
            Id = "browser-" + id, Group = GroupBrowsers, Glyph = "IconGlobe", SelectedByDefault = true,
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

    private static void AddApp(List<CleanupDefinition> list, CleanupDefinition def)
    {
        if (def.Locations.Count > 0) list.Add(def);
    }

    /// <summary>
    /// The NVIDIA app keeps every driver installer it downloads (one folder per driver, named by a hash, plus an
    /// unpacked copy under post-processing). Returns every driver folder except the newest version.
    /// </summary>
    private static IReadOnlyList<CleanupLocation> NvidiaOldDrivers()
    {
        var grd = Path.Combine(ProgramData, @"NVIDIA Corporation\NVIDIA app\UpdateFramework\ota-artifacts\grd");
        if (!SafeExists(grd)) return Array.Empty<CleanupLocation>();
        var drivers = new List<(string Hash, Version Version)>();
        foreach (var dir in SafeSubdirs(grd))
        {
            var hash = Path.GetFileName(dir);
            if (!IsHexId(hash)) continue;
            Version? best = null;
            try
            {
                foreach (var exe in Directory.EnumerateFiles(dir, "*.exe"))
                {
                    var name = Path.GetFileName(exe);
                    var dash = name.IndexOf('-');
                    if (dash > 0 && Version.TryParse(name[..dash], out var v) && (best is null || v > best)) best = v;
                }
            }
            catch { }
            if (best is not null) drivers.Add((hash, best));
        }
        // Without at least two recognised drivers there is nothing we can be sure is old.
        if (drivers.Count < 2) return Array.Empty<CleanupLocation>();
        var keep = drivers.OrderByDescending(d => d.Version).First().Hash;
        var locs = new List<CleanupLocation>();
        foreach (var (hash, _) in drivers.Where(d => d.Hash != keep))
        {
            locs.Add(Loc(Path.Combine(grd, hash), admin: true));
            locs.Add(Loc(Path.Combine(grd, "post-processing", hash), admin: true));
        }
        return Existing(locs.ToArray());
    }

    /// <summary>Hash-named download folders left by GeForce Experience (not its config or "latest" folders).</summary>
    private static IReadOnlyList<CleanupLocation> NvidiaLegacyDownloads()
    {
        var root = Path.Combine(ProgramData, @"NVIDIA Corporation\Downloader");
        if (!SafeExists(root)) return Array.Empty<CleanupLocation>();
        return Existing(SafeSubdirs(root)
            .Where(d => { var n = Path.GetFileName(d); return IsHexId(n.EndsWith("_extracted") ? n[..^"_extracted".Length] : n); })
            .Select(d => Loc(d, minAge: TimeSpan.FromDays(7), admin: true))
            .ToArray());
    }

    /// <summary>Every numbered sub-folder except the highest number (e.g. launcher patch folders).</summary>
    private static IReadOnlyList<CleanupLocation> KeepNewestNumbered(string root)
    {
        if (!SafeExists(root)) return Array.Empty<CleanupLocation>();
        var numbered = SafeSubdirs(root)
            .Select(d => (Dir: d, Ok: long.TryParse(Path.GetFileName(d), out var n), N: n))
            .Where(x => x.Ok).OrderByDescending(x => x.N).ToList();
        return Existing(numbered.Skip(1).Select(x => Loc(x.Dir)).ToArray());
    }

    private static bool IsHexId(string name)
        => name.Length == 32 && name.All(Uri.IsHexDigit);

    private static void AddDev(List<CleanupDefinition> list, string id, string name, params CleanupLocation[] locs)
    {
        var existing = Existing(locs);
        if (existing.Count == 0) return;
        list.Add(new()
        {
            Id = "dev-" + id, Group = GroupDev, Glyph = "IconCode", SelectedByDefault = false,
            Name = name,
            Description = "Downloaded package cache. Packages are downloaded again the next time a project needs them.",
            Locations = existing,
        });
    }
}
