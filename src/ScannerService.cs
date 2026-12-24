using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace AppStorageInspector
{
    public class RegAppInfo
    {
        public string DisplayName;
        public string Publisher;
        public string Version;
        public string InstallLocation;
        public string UninstallString;
        public long EstimatedBytes;
    }

    public static class ScannerService
    {
        private static readonly HashSet<string> SkipRootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Common Files", "WindowsPowerShell", "Internet Explorer", "Windows Defender",
            "Windows Mail", "Windows Media Player", "Windows NT", "Windows Photo Viewer",
            "Windows Portable Devices", "Windows Security", "MSBuild", "Reference Assemblies",
            "ModifiableWindowsApps", "WindowsApps", "Uninstall Information",
            "Temp", "Packages", "Microsoft", "Publishers", "ConnectedDevicesPlatform",
            "PlaceholderTileLogoFolder", "PeerDistRepub", "VirtualStore", "Diagnostics",
            "D3DSCache", "Comms", "Programs", "Application Data", "History", "Temporary Internet Files"
        };

        private static readonly Dictionary<string, string> FolderAliases = BuildAliases();

        private static Dictionary<string, string> BuildAliases()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Group related vendor/cache folders under clear app names
            map["code"] = "Microsoft Visual Studio Code";
            map["microsoft vs code"] = "Microsoft Visual Studio Code";
            map[".vscode"] = "Microsoft Visual Studio Code";

            map["antigravity"] = "Antigravity";
            map["antigravity-updater"] = "Antigravity";
            map["agy"] = "Antigravity";
            map[".gemini"] = "Antigravity";

            map["chrome dev"] = "Google Chrome Dev";
            map["chrome"] = "Google Chrome";
            map["google"] = "Google";

            map["edge"] = "Microsoft Edge";
            map["edgecore"] = "Microsoft Edge";
            map["edgewebview"] = "Microsoft Edge WebView2 Runtime";
            map["edgeupdate"] = "Microsoft Edge";

            map["nvidia"] = "NVIDIA";
            map["nvidia corporation"] = "NVIDIA";

            map["topaz labs llc"] = "Topaz Labs";
            map["blackmagic design"] = "Blackmagic Design / DaVinci Resolve";

            map["pcsuite"] = "PC Suite";
            map["pcsuite-updater"] = "PC Suite";

            map["gmm"] = "Gloss Mod Manager";
            map["gmm-updater"] = "Gloss Mod Manager";
            map["gloss mod manager"] = "Gloss Mod Manager";

            map["opensky"] = "Opensky";
            map["opensky-updater"] = "Opensky";

            map["steam"] = "Steam";
            map["ollama"] = "Ollama";
            map["ollama app.exe"] = "Ollama";
            map[".ollama"] = "Ollama";

            map["adobe"] = "Adobe";
            map["com.adobe.dunamis"] = "Adobe";

            map["python"] = "Python";
            map["pip"] = "Python (pip cache)";
            map["uv"] = "uv (Python)";
            map["npm-cache"] = "Node.js npm Cache";
            map["npm"] = "Node.js";
            map["nodejs"] = "Node.js";
            map[".nuget"] = ".NET / NuGet";
            map[".gradle"] = "Gradle";
            map[".m2"] = "Maven";
            map[".cargo"] = "Rust / Cargo";
            map[".codex"] = "Codex CLI";
            return map;
        }

        public static bool IsSharedRuntimeApp(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return false;
            string n = appName.Trim().ToLowerInvariant();
            if (n.Contains("cache")) return false;

            string[] sharedKeywords = new string[]
            {
                "python", "webview2", "edgewebview", "nvidia", "visual c++",
                "redistributable", ".net", "dotnet", "directx", "vulkan",
                "git", "node.js", "nodejs", "java", "jdk", "jre",
                "rust", "cargo", "nuget", "openal", "physx",
                "intel", "amd", "realtek", "asus", "armoury",
                "assembly", "windows master", "pc manager", "onedrive"
            };

            foreach (string kw in sharedKeywords)
            {
                if (n.Contains(kw)) return true;
            }
            return false;
        }

        public static void QuickMeasure(string root, out long totalBytes, out int fileCount)
        {
            totalBytes = 0;
            fileCount = 0;
            int dirCount;
            MeasureDirectory(root, CancellationToken.None, out totalBytes, out fileCount, out dirCount);
        }

        public static void MeasureDirectory(string root, CancellationToken ct, out long totalBytes, out int fileCount, out int dirCount)
        {
            totalBytes = 0;
            fileCount = 0;
            dirCount = 0;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

            var stack = new Stack<string>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                string current = stack.Pop();

                try
                {
                    foreach (string f in Directory.EnumerateFiles(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var fi = new FileInfo(f);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            totalBytes += fi.Length;
                            fileCount++;
                        }
                        catch { }
                    }

                    foreach (string d in Directory.EnumerateDirectories(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var di = new DirectoryInfo(d);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            dirCount++;
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        public static List<SubfolderItem> GetTopChildren(string dirPath, int maxItems)
        {
            var items = new List<SubfolderItem>();
            if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return items;

            try
            {
                foreach (string d in Directory.EnumerateDirectories(dirPath))
                {
                    try
                    {
                        var di = new DirectoryInfo(d);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        long sz;
                        int fc;
                        int dc;
                        MeasureDirectory(d, CancellationToken.None, out sz, out fc, out dc);
                        items.Add(new SubfolderItem
                        {
                            Name = di.Name,
                            Path = di.FullName,
                            SizeBytes = sz,
                            IsFile = false
                        });
                    }
                    catch { }
                }

                foreach (string f in Directory.EnumerateFiles(dirPath))
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        items.Add(new SubfolderItem
                        {
                            Name = fi.Name,
                            Path = fi.FullName,
                            SizeBytes = fi.Length,
                            IsFile = true
                        });
                    }
                    catch { }
                }
            }
            catch { }

            return items.OrderByDescending(x => x.SizeBytes).Take(maxItems).ToList();
        }

        private static string NormalizeKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            s = Regex.Replace(s, @"\s*\((x64|x86|64-bit|32-bit|user)\)", "");
            s = Regex.Replace(s, @"\b(v?\d+(\.\d+)+)\b", "");
            s = s.Replace("-updater", "").Replace("_updater", "");
            s = Regex.Replace(s, @"[^a-z0-9]+", " ").Trim();
            return s;
        }

        private static string CleanUwpName(string packageFolderName)
        {
            int idx = packageFolderName.IndexOf('_');
            string prefix = idx > 0 ? packageFolderName.Substring(0, idx) : packageFolderName;
            // Strip publisher prefix like B9ECED6F.ArmouryCrate -> ArmouryCrate
            if (prefix.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
                return prefix;
            int dot = prefix.IndexOf('.');
            if (dot > 0 && dot < 12)
            {
                string head = prefix.Substring(0, dot);
                bool hasDigit = head.Any(char.IsDigit);
                if (hasDigit) return prefix.Substring(dot + 1);
            }
            return prefix;
        }

        private static List<RegAppInfo> ReadInstalledRegistryApps()
        {
            var list = new List<RegAppInfo>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Tuple<RegistryHive, RegistryView, string>[] roots = new Tuple<RegistryHive, RegistryView, string>[]
            {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var r in roots)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(r.Item1, r.Item2))
                    using (RegistryKey uninst = baseKey.OpenSubKey(r.Item3))
                    {
                        if (uninst == null) continue;
                        foreach (string subName in uninst.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey sk = uninst.OpenSubKey(subName))
                                {
                                    if (sk == null) continue;
                                    object sysComp = sk.GetValue("SystemComponent");
                                    if (sysComp != null && sysComp.ToString() == "1") continue;

                                    string displayName = sk.GetValue("DisplayName") as string;
                                    if (string.IsNullOrWhiteSpace(displayName)) continue;
                                    if (!seenNames.Add(displayName.Trim())) continue;

                                    string installLoc = sk.GetValue("InstallLocation") as string;
                                    if (!string.IsNullOrWhiteSpace(installLoc))
                                        installLoc = CleanerService.NormalizePath(installLoc);

                                    long estBytes = 0;
                                    object estObj = sk.GetValue("EstimatedSize");
                                    if (estObj != null)
                                    {
                                        long kb;
                                        if (long.TryParse(estObj.ToString(), out kb)) estBytes = kb * 1024L;
                                    }

                                    list.Add(new RegAppInfo
                                    {
                                        DisplayName = displayName.Trim(),
                                        Publisher = (sk.GetValue("Publisher") as string ?? "").Trim(),
                                        Version = (sk.GetValue("DisplayVersion") as string ?? "").Trim(),
                                        InstallLocation = installLoc,
                                        UninstallString = (sk.GetValue("UninstallString") as string ?? "").Trim(),
                                        EstimatedBytes = estBytes
                                    });
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            return list;
        }

        private class CandidateFolder
        {
            public string Name;
            public string Path;
            public string Category;
            public bool IsCacheOrUpdater;
            public bool IsInstallDir;
            public bool IsUwp;
        }

        public static List<AppEntry> ScanAllApps(IProgress<string> progress, CancellationToken ct)
        {
            if (progress != null) progress.Report("Reading installed applications from Windows Registry...");
            List<RegAppInfo> regApps = ReadInstalledRegistryApps();

            var candidates = new List<CandidateFolder>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string, string, bool, bool> addRootSubdirs = (root, category, isInstall, isCache) =>
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(root))
                    {
                        try
                        {
                            var di = new DirectoryInfo(d);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (SkipRootNames.Contains(di.Name)) continue;

                            string norm = CleanerService.NormalizePath(di.FullName);
                            if (!seenPaths.Add(norm)) continue;

                            bool updater = isCache || di.Name.EndsWith("-updater", StringComparison.OrdinalIgnoreCase) ||
                                           di.Name.Equals("Package Cache", StringComparison.OrdinalIgnoreCase);

                            candidates.Add(new CandidateFolder
                            {
                                Name = di.Name,
                                Path = norm,
                                Category = updater ? "Updater / Cache" : category,
                                IsCacheOrUpdater = updater,
                                IsInstallDir = isInstall,
                                IsUwp = false
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            };

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string localLow = Path.Combine(user, "AppData", "LocalLow");

            addRootSubdirs(pf, "Install (Program Files)", true, false);
            addRootSubdirs(pf86, "Install (Program Files x86)", true, false);
            addRootSubdirs(Path.Combine(local, "Programs"), "Install (User Programs)", true, false);
            addRootSubdirs(local, "User Data (Local)", false, false);
            addRootSubdirs(roaming, "User Data (Roaming)", false, false);
            addRootSubdirs(localLow, "User Data (LocalLow)", false, false);
            addRootSubdirs(pd, "Shared (ProgramData)", false, false);

            // Special sub-apps inside Program Files (x86)\Microsoft (Edge, EdgeCore, EdgeWebView)
            string ms86 = Path.Combine(pf86, "Microsoft");
            if (Directory.Exists(ms86)) addRootSubdirs(ms86, "Install (Microsoft)", true, false);

            // Google Chrome Dev / Chrome inside Local\Google
            string localGoogle = Path.Combine(local, "Google");
            if (Directory.Exists(localGoogle)) addRootSubdirs(localGoogle, "User Data (Local)", false, false);

            // UWP / Store Packages
            string packagesDir = Path.Combine(local, "Packages");
            if (Directory.Exists(packagesDir))
            {
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(packagesDir))
                    {
                        var di = new DirectoryInfo(d);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        string norm = CleanerService.NormalizePath(di.FullName);
                        if (!seenPaths.Add(norm)) continue;
                        candidates.Add(new CandidateFolder
                        {
                            Name = CleanUwpName(di.Name),
                            Path = norm,
                            Category = "Store / UWP",
                            IsCacheOrUpdater = false,
                            IsInstallDir = false,
                            IsUwp = true
                        });
                    }
                }
                catch { }
            }

            // User profile dot-folders (.vscode, .gemini, .gradle, .nuget, etc.)
            if (Directory.Exists(user))
            {
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(user))
                    {
                        var di = new DirectoryInfo(d);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (!di.Name.StartsWith(".") && !di.Name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase)) continue;
                        string norm = CleanerService.NormalizePath(di.FullName);
                        if (!seenPaths.Add(norm)) continue;
                        candidates.Add(new CandidateFolder
                        {
                            Name = di.Name,
                            Path = norm,
                            Category = "User Profile",
                            IsCacheOrUpdater = di.Name.Equals(".gradle", StringComparison.OrdinalIgnoreCase) ||
                                               di.Name.Equals(".nuget", StringComparison.OrdinalIgnoreCase),
                            IsInstallDir = false,
                            IsUwp = false
                        });
                    }
                }
                catch { }
            }

            // Also ensure any Registry InstallLocation outside standard dirs is included (if not a root)
            foreach (RegAppInfo reg in regApps)
            {
                if (string.IsNullOrWhiteSpace(reg.InstallLocation)) continue;
                if (CleanerService.IsProtectedPath(reg.InstallLocation)) continue;
                if (!Directory.Exists(reg.InstallLocation)) continue;
                string norm = CleanerService.NormalizePath(reg.InstallLocation);
                if (seenPaths.Any(p => norm.Equals(p, StringComparison.OrdinalIgnoreCase) || norm.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)))
                    continue;
                seenPaths.Add(norm);
                candidates.Add(new CandidateFolder
                {
                    Name = reg.DisplayName,
                    Path = norm,
                    Category = "Install (Custom Path)",
                    IsCacheOrUpdater = false,
                    IsInstallDir = true,
                    IsUwp = false
                });
            }

            // Measure all candidate folders in parallel
            var measured = new ConcurrentBag<Tuple<CandidateFolder, long, int, int>>();
            int total = candidates.Count;
            int done = 0;

            var opts = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct };
            try
            {
                Parallel.ForEach(candidates, opts, cand =>
                {
                    if (ct.IsCancellationRequested) return;
                    long bytes;
                    int files;
                    int dirs;
                    MeasureDirectory(cand.Path, ct, out bytes, out files, out dirs);
                    measured.Add(Tuple.Create(cand, bytes, files, dirs));

                    int cur = Interlocked.Increment(ref done);
                    if (progress != null && (cur % 10 == 0 || cur == total))
                    {
                        progress.Report(string.Format("Scanning app folders... ({0}/{1})", cur, total));
                    }
                });
            }
            catch (OperationCanceledException) { }

            if (progress != null) progress.Report("Grouping app locations...");

            // Group candidates into AppEntry records
            var appMap = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in measured)
            {
                CandidateFolder cand = item.Item1;
                long bytes = item.Item2;
                int files = item.Item3;
                int dirs = item.Item4;

                // Skip empty 0-byte folders unless it's an install dir
                if (bytes < 1024 && !cand.IsInstallDir) continue;

                string canonicalName = ResolveCanonicalName(cand.Name, cand.Path, regApps);
                RegAppInfo matchedReg = FindMatchingRegApp(canonicalName, cand.Path, regApps);

                string groupKey = matchedReg != null
                    ? "reg:" + NormalizeKey(matchedReg.DisplayName)
                    : "name:" + NormalizeKey(canonicalName);

                // Merge explicit aliases even if a registry entry exists
                string aliasTarget;
                if (FolderAliases.TryGetValue(cand.Name, out aliasTarget))
                {
                    groupKey = "alias:" + aliasTarget.ToLowerInvariant();
                    canonicalName = aliasTarget;
                }

                AppEntry entry;
                if (!appMap.TryGetValue(groupKey, out entry))
                {
                    string appDisplayName = matchedReg != null && !FolderAliases.ContainsKey(cand.Name) ? matchedReg.DisplayName : canonicalName;
                    string status;
                    if (IsSharedRuntimeApp(appDisplayName)) status = "Shared Runtime";
                    else if (cand.IsUwp) status = "Store / UWP";
                    else if (matchedReg != null || cand.IsInstallDir) status = "Installed";
                    else status = "Leftover / Data Only";

                    entry = new AppEntry
                    {
                        Key = groupKey,
                        Name = appDisplayName,
                        Publisher = matchedReg != null ? matchedReg.Publisher : "",
                        Version = matchedReg != null ? matchedReg.Version : "",
                        UninstallString = matchedReg != null ? matchedReg.UninstallString : "",
                        Status = status
                    };
                    appMap[groupKey] = entry;
                }
                else
                {
                    // Upgrade status if an install folder or registry entry was found among its locations
                    if (matchedReg != null)
                    {
                        if (string.IsNullOrEmpty(entry.Publisher)) entry.Publisher = matchedReg.Publisher;
                        if (string.IsNullOrEmpty(entry.Version)) entry.Version = matchedReg.Version;
                        if (string.IsNullOrEmpty(entry.UninstallString)) entry.UninstallString = matchedReg.UninstallString;
                        if (entry.Status == "Leftover / Data Only")
                        {
                            entry.Status = IsSharedRuntimeApp(entry.Name) ? "Shared Runtime" : "Installed";
                        }
                    }
                    else if (cand.IsInstallDir && entry.Status == "Leftover / Data Only")
                    {
                        entry.Status = IsSharedRuntimeApp(entry.Name) ? "Shared Runtime" : "Installed";
                    }
                }

                entry.Locations.Add(new AppLocation
                {
                    Category = cand.Category,
                    Path = cand.Path,
                    SizeBytes = bytes,
                    FileCount = files,
                    SubfolderCount = dirs,
                    IsCacheOrUpdater = cand.IsCacheOrUpdater,
                    IsCriticalInstall = cand.IsInstallDir
                });
            }

            List<AppEntry> result = appMap.Values.ToList();
            long maxBytes = 1;
            foreach (AppEntry app in result)
            {
                // Sort locations by size desc
                var sortedLocs = app.Locations.OrderByDescending(l => l.SizeBytes).ToList();
                app.Locations.Clear();
                foreach (AppLocation l in sortedLocs) app.Locations.Add(l);
                app.RecalculateTotal();
                if (app.TotalBytes > maxBytes) maxBytes = app.TotalBytes;
            }

            foreach (AppEntry app in result)
            {
                app.BarWidthPercent = Math.Max(2.0, Math.Round((double)app.TotalBytes * 100.0 / (double)maxBytes, 1));
            }

            return result.OrderByDescending(a => a.TotalBytes).ToList();
        }

        private static string ResolveCanonicalName(string folderName, string folderPath, List<RegAppInfo> regApps)
        {
            string alias;
            if (FolderAliases.TryGetValue(folderName, out alias)) return alias;

            RegAppInfo reg = FindMatchingRegApp(folderName, folderPath, regApps);
            if (reg != null) return reg.DisplayName;

            return folderName;
        }

        private static RegAppInfo FindMatchingRegApp(string folderName, string folderPath, List<RegAppInfo> regApps)
        {
            // 1. Exact or prefix match on InstallLocation
            foreach (RegAppInfo r in regApps)
            {
                if (string.IsNullOrWhiteSpace(r.InstallLocation)) continue;
                if (folderPath.Equals(r.InstallLocation, StringComparison.OrdinalIgnoreCase) ||
                    r.InstallLocation.StartsWith(folderPath + "\\", StringComparison.OrdinalIgnoreCase) ||
                    folderPath.StartsWith(r.InstallLocation + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return r;
                }
            }

            // 2. Normalized name match
            string normFolder = NormalizeKey(folderName);
            if (normFolder.Length < 3) return null;

            foreach (RegAppInfo r in regApps)
            {
                string normReg = NormalizeKey(r.DisplayName);
                if (normReg == normFolder) return r;
            }

            foreach (RegAppInfo r in regApps)
            {
                string normReg = NormalizeKey(r.DisplayName);
                if (normReg.Length >= 5 && normFolder.Length >= 5 &&
                    IsWordBoundaryMatch(normReg, normFolder))
                {
                    return r;
                }
            }

            return null;
        }

        private static bool IsWordBoundaryMatch(string a, string b)
        {
            string longer = a.Length >= b.Length ? a : b;
            string shorter = a.Length >= b.Length ? b : a;
            if (longer == shorter) return true;
            return longer.StartsWith(shorter + " ", StringComparison.Ordinal) ||
                   longer.EndsWith(" " + shorter, StringComparison.Ordinal) ||
                   longer.Contains(" " + shorter + " ");
        }

        public static List<JunkItem> ScanJunkItems(IProgress<string> progress, CancellationToken ct)
        {
            var items = new List<JunkItem>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            var candidates = new List<JunkItem>();

            Action<string, string, string, string, string, bool> addCandidate = (cat, name, path, desc, safety, contentsOnly) =>
            {
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
                candidates.Add(new JunkItem
                {
                    Category = cat,
                    Name = name,
                    Path = path,
                    Description = desc,
                    SafetyLevel = safety,
                    ClearContentsOnly = contentsOnly,
                    IsSelected = (safety == "Safe")
                });
            };

            // Temp & Logs
            addCandidate("Temp Files", "User Temp Folder", Path.GetTempPath(), "Temporary files & failed installer leftovers", "Safe", true);
            addCandidate("Temp Files", "Windows Temp", Path.Combine(win, "Temp"), "System temporary files (some may require Admin)", "Safe", true);
            addCandidate("Windows", "Windows Setup Logs (Panther)", Path.Combine(win, "Panther"), "Old Windows setup/upgrade logs", "Safe", true);
            addCandidate("Windows", "Windows Update Downloads", Path.Combine(win, "SoftwareDistribution", "Download"), "Cached Windows Update installer packages", "Safe", true);
            addCandidate("Windows", "Windows Logs", Path.Combine(win, "Logs"), "Diagnostic and CBS log files", "Safe", true);
            addCandidate("Crash Reports", "User Crash Dumps", Path.Combine(local, "CrashDumps"), "Application crash dump files", "Safe", true);
            addCandidate("Crash Reports", "Windows Error Reports", Path.Combine(pd, "Microsoft", "Windows", "WER"), "Queued/archived crash reports", "Safe", true);

            // Dynamic *-updater folders in AppData\Local
            if (Directory.Exists(local))
            {
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(local, "*-updater"))
                    {
                        var di = new DirectoryInfo(d);
                        addCandidate("App Updaters", di.Name, di.FullName, "Downloaded app update installer cache", "Safe", true);
                    }
                }
                catch { }
            }

            // Browser Caches (Caches only — never bookmarks/history/passwords)
            string[] chromeVariants = new string[]
            {
                Path.Combine(local, "Google", "Chrome", "User Data"),
                Path.Combine(local, "Google", "Chrome Dev", "User Data"),
                Path.Combine(local, "Google", "Chrome Beta", "User Data"),
                Path.Combine(local, "Microsoft", "Edge", "User Data"),
                Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")
            };

            foreach (string ud in chromeVariants)
            {
                if (!Directory.Exists(ud)) continue;
                string browserName = ud.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 ? "Edge" :
                                     ud.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0 ? "Brave" :
                                     ud.IndexOf("Chrome Dev", StringComparison.OrdinalIgnoreCase) >= 0 ? "Chrome Dev" : "Chrome";

                string def = Path.Combine(ud, "Default");
                addCandidate("Browser Cache", browserName + " Cache", Path.Combine(def, "Cache"), "Web page cache (rebuilt automatically)", "Safe", true);
                addCandidate("Browser Cache", browserName + " Code Cache", Path.Combine(def, "Code Cache"), "Compiled JS/WASM cache", "Safe", true);
                addCandidate("Browser Cache", browserName + " GPU Cache", Path.Combine(def, "GPUCache"), "Browser GPU shader cache", "Safe", true);
                addCandidate("Browser Cache", browserName + " DawnWebGPU Cache", Path.Combine(def, "DawnWebGPUCache"), "WebGPU shader cache", "Safe", true);
                addCandidate("Browser Cache", browserName + " Service Worker Cache", Path.Combine(def, "Service Worker", "CacheStorage"), "Offline website cache storage", "Safe", true);
                addCandidate("Browser Cache", browserName + " CRX Component Cache", Path.Combine(ud, "component_crx_cache"), "Cached browser component packages (off by default — browser may re-download)", "Review", true);
                addCandidate("Browser Cache", browserName + " Extension CRX Cache", Path.Combine(ud, "extensions_crx_cache"), "Cached extension installer packages (off by default — active extensions stay safe)", "Review", true);
            }

            // GPU Caches
            addCandidate("GPU Cache", "NVIDIA DX Shader Cache", Path.Combine(local, "NVIDIA", "DXCache"), "DirectX compiled shader cache", "Safe", true);
            addCandidate("GPU Cache", "NVIDIA OpenGL Cache", Path.Combine(local, "NVIDIA", "GLCache"), "OpenGL compiled shader cache", "Safe", true);
            addCandidate("GPU Cache", "NVIDIA App OTA Artifacts", Path.Combine(pd, "NVIDIA Corporation", "NVIDIA App", "UpdateFramework", "ota-artifacts"), "Downloaded NVIDIA driver/app update packages", "Safe", true);
            addCandidate("GPU Cache", "AMD DX Shader Cache", Path.Combine(local, "AMD", "DxCache"), "DirectX compiled shader cache", "Safe", true);

            // Developer Package Caches (Review)
            addCandidate("Dev Cache", "npm Cache", Path.Combine(local, "npm-cache"), "Node.js npm package download cache", "Safe", true);
            addCandidate("Dev Cache", "pip Cache", Path.Combine(local, "pip", "Cache"), "Python pip wheel download cache", "Safe", true);
            addCandidate("Dev Cache", "uv Cache", Path.Combine(local, "uv", "cache"), "Python uv package cache", "Safe", true);
            addCandidate("Dev Cache", "NuGet Packages", Path.Combine(user, ".nuget", "packages"), "Cached .NET NuGet packages (re-downloaded on build)", "Review", true);
            addCandidate("Dev Cache", "Gradle Caches", Path.Combine(user, ".gradle", "caches"), "Cached Java/Android build dependencies", "Review", true);

            int idx = 0;
            foreach (JunkItem c in candidates)
            {
                if (ct.IsCancellationRequested) break;
                idx++;
                if (progress != null) progress.Report(string.Format("Checking cleanup targets... ({0}/{1})", idx, candidates.Count));
                long bytes;
                int fc;
                int dc;
                MeasureDirectory(c.Path, ct, out bytes, out fc, out dc);
                if (bytes >= 1024)
                {
                    c.SizeBytes = bytes;
                    items.Add(c);
                }
            }

            long rbBytes = CleanerService.QueryRecycleBinBytes();
            if (rbBytes > 0)
            {
                items.Add(new JunkItem
                {
                    Category = "Recycle Bin",
                    Name = "Windows Recycle Bin",
                    Path = "Recycle Bin",
                    Description = "Deleted files still waiting in Recycle Bin",
                    SafetyLevel = "Safe",
                    IsRecycleBin = true,
                    IsSelected = true,
                    SizeBytes = rbBytes
                });
            }

            return items.OrderByDescending(x => x.SizeBytes).ToList();
        }

        public static List<DriveSummary> GetDriveSummaries()
        {
            var list = new List<DriveSummary>();
            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                try
                {
                    if (!di.IsReady || di.DriveType != DriveType.Fixed) continue;
                    list.Add(new DriveSummary
                    {
                        Name = di.Name,
                        VolumeLabel = di.VolumeLabel,
                        TotalBytes = di.TotalSize,
                        FreeBytes = di.AvailableFreeSpace
                    });
                }
                catch { }
            }
            return list;
        }

        public static List<LargeFileItem> ScanLargeFiles(string rootPath, long minBytes, IProgress<string> progress, CancellationToken ct)
        {
            var found = new List<LargeFileItem>();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath)) return found;

            string winsxs = CleanerService.NormalizePath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS"));
            var stack = new Stack<string>();
            stack.Push(rootPath);
            int dirsVisited = 0;

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                string current = stack.Pop();
                dirsVisited++;
                if (progress != null && dirsVisited % 250 == 0)
                {
                    progress.Report(string.Format("Scanning {0} ({1} folders checked, {2} large files found)...", rootPath, dirsVisited, found.Count));
                }

                try
                {
                    foreach (string f in Directory.EnumerateFiles(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var fi = new FileInfo(f);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (fi.Length >= minBytes)
                            {
                                found.Add(new LargeFileItem
                                {
                                    Name = fi.Name,
                                    Directory = fi.DirectoryName,
                                    FullPath = fi.FullName,
                                    SizeBytes = fi.Length,
                                    LastModified = fi.LastWriteTime
                                });
                            }
                        }
                        catch { }
                    }

                    foreach (string d in Directory.EnumerateDirectories(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var di = new DirectoryInfo(d);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (CleanerService.NormalizePath(di.FullName).Equals(winsxs, StringComparison.OrdinalIgnoreCase)) continue;
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return found.OrderByDescending(x => x.SizeBytes).Take(300).ToList();
        }
    }
}
