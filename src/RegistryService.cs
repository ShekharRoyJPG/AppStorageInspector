using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace AppStorageInspector
{
    public static class RegistryService
    {
        private static readonly HashSet<string> GenericWrappers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "msiexec.exe", "msiexec", "rundll32.exe", "rundll32", "cmd.exe", "cmd",
            "powershell.exe", "powershell", "pwsh.exe", "wscript.exe", "cscript.exe",
            "explorer.exe", "regsvr32.exe"
        };

        private static readonly HashSet<string> ProtectedHkcuSoftwareKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Classes", "Policies", "Clients", "RegisteredApplications",
            "ODBC", "AppDataLow", "Wow6432Node", "Windows", "Sysinternals",
            "Google", "Mozilla", "Adobe", "NVIDIA Corporation", "Valve",
            "Intel", "AMD", "Realtek", "ASUS", "7-Zip", "WinRAR", "Chromium"
        };

        public static string BackupDirectory
        {
            get
            {
                try
                {
                    string asmDir = Path.GetDirectoryName(typeof(RegistryService).Assembly.Location);
                    if (!string.IsNullOrWhiteSpace(asmDir) && asmDir.IndexOf("\\obj", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return Path.Combine(asmDir, "backups");
                    }
                    if (!string.IsNullOrWhiteSpace(asmDir))
                    {
                        return Path.Combine(Directory.GetParent(asmDir).FullName, "backups");
                    }
                }
                catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppStorageInspector", "backups");
            }
        }

        public static List<RegistryLeftoverItem> ScanLeftovers(IProgress<string> progress, CancellationToken ct)
        {
            var results = new List<RegistryLeftoverItem>();
            var activeAppNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (progress != null) progress.Report("Scanning Registry Uninstall entries...");
            ScanUninstallKeys(results, activeAppNames, ct);

            if (progress != null) progress.Report("Scanning Registry Startup (Run) entries...");
            ScanStartupKeys(results, ct);

            if (progress != null) progress.Report("Scanning HKCU\\Software for orphaned keys...");
            ScanOrphanedHkcuSoftware(results, activeAppNames, ct);

            return results;
        }

        private static void ScanUninstallKeys(List<RegistryLeftoverItem> results, HashSet<string> activeAppNames, CancellationToken ct)
        {
            var roots = new Tuple<RegistryHive, RegistryView, string, string>[]
            {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var r in roots)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(r.Item1, r.Item2))
                    using (RegistryKey uninst = baseKey.OpenSubKey(r.Item3))
                    {
                        if (uninst == null) continue;
                        foreach (string subName in uninst.GetSubKeyNames())
                        {
                            if (ct.IsCancellationRequested) break;
                            try
                            {
                                using (RegistryKey sk = uninst.OpenSubKey(subName))
                                {
                                    if (sk == null) continue;
                                    string displayName = (sk.GetValue("DisplayName") as string ?? "").Trim();
                                    if (!string.IsNullOrEmpty(displayName)) activeAppNames.Add(displayName);
                                    activeAppNames.Add(subName);

                                    object sysComp = sk.GetValue("SystemComponent");
                                    if (sysComp != null && sysComp.ToString() == "1") continue;
                                    object winInst = sk.GetValue("WindowsInstaller");
                                    if (winInst != null && winInst.ToString() == "1") continue;
                                    if (sk.GetValue("ParentKeyName") != null || sk.GetValue("ReleaseType") != null) continue;
                                    if (string.IsNullOrWhiteSpace(displayName)) continue;

                                    string fullPath = r.Item4 + "\\" + subName;
                                    if (!seenKeys.Add(fullPath)) continue;

                                    string installLoc = ExpandAndCleanDir(sk.GetValue("InstallLocation") as string);
                                    string uninstCmd = sk.GetValue("UninstallString") as string;
                                    string quietCmd = sk.GetValue("QuietUninstallString") as string;
                                    string displayIcon = sk.GetValue("DisplayIcon") as string;

                                    string uninstExe = ExtractExePath(uninstCmd);
                                    string quietExe = ExtractExePath(quietCmd);
                                    string iconExe = ExtractExePath(displayIcon);

                                    bool hasConcreteTarget = false;
                                    bool anyExists = false;
                                    var missingTargets = new List<string>();

                                    if (!string.IsNullOrEmpty(installLoc) && Path.IsPathRooted(installLoc))
                                    {
                                        hasConcreteTarget = true;
                                        if (Directory.Exists(installLoc)) anyExists = true;
                                        else missingTargets.Add(installLoc);
                                    }

                                    if (!string.IsNullOrEmpty(uninstExe) && !IsGenericWrapper(uninstExe) && Path.IsPathRooted(uninstExe))
                                    {
                                        hasConcreteTarget = true;
                                        if (File.Exists(uninstExe)) anyExists = true;
                                        else missingTargets.Add(uninstExe);
                                    }

                                    if (!string.IsNullOrEmpty(quietExe) && !IsGenericWrapper(quietExe) && Path.IsPathRooted(quietExe))
                                    {
                                        hasConcreteTarget = true;
                                        if (File.Exists(quietExe)) anyExists = true;
                                        else missingTargets.Add(quietExe);
                                    }

                                    if (!string.IsNullOrEmpty(iconExe) && !IsGenericWrapper(iconExe) && Path.IsPathRooted(iconExe))
                                    {
                                        hasConcreteTarget = true;
                                        if (File.Exists(iconExe)) anyExists = true;
                                        else missingTargets.Add(iconExe);
                                    }

                                    if (hasConcreteTarget && !anyExists && missingTargets.Count > 0)
                                    {
                                        results.Add(new RegistryLeftoverItem
                                        {
                                            IsSelected = true,
                                            Category = "Broken Uninstall",
                                            Name = displayName,
                                            RegistryPath = fullPath,
                                            SubKeyPath = r.Item3 + "\\" + subName,
                                            Hive = r.Item1,
                                            View = r.Item2,
                                            IsValue = false,
                                            SafetyLevel = "Safe",
                                            Reason = "Missing on disk: " + missingTargets[0]
                                        });
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanStartupKeys(List<RegistryLeftoverItem> results, CancellationToken ct)
        {
            var roots = new Tuple<RegistryHive, RegistryView, string, string>[]
            {
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run")
            };

            foreach (var r in roots)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(r.Item1, r.Item2))
                    using (RegistryKey runKey = baseKey.OpenSubKey(r.Item3))
                    {
                        if (runKey == null) continue;
                        foreach (string valName in runKey.GetValueNames())
                        {
                            if (ct.IsCancellationRequested) break;
                            if (string.IsNullOrWhiteSpace(valName)) continue;
                            try
                            {
                                string cmd = runKey.GetValue(valName) as string;
                                string exe = ExtractExePath(cmd);
                                if (string.IsNullOrEmpty(exe) || IsGenericWrapper(exe)) continue;
                                if (!Path.IsPathRooted(exe)) continue;
                                if (!File.Exists(exe))
                                {
                                    results.Add(new RegistryLeftoverItem
                                    {
                                        IsSelected = true,
                                        Category = "Broken Startup",
                                        Name = valName,
                                        RegistryPath = r.Item4,
                                        ValueName = valName,
                                        SubKeyPath = r.Item3,
                                        Hive = r.Item1,
                                        View = r.Item2,
                                        IsValue = true,
                                        SafetyLevel = "Safe",
                                        Reason = "Startup target missing: " + exe
                                    });
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanOrphanedHkcuSoftware(List<RegistryLeftoverItem> results, HashSet<string> activeAppNames, CancellationToken ct)
        {
            var existingFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] probeRoots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            };

            foreach (string root in probeRoots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(root))
                    {
                        existingFolderNames.Add(Path.GetFileName(d));
                    }
                }
                catch { }
            }

            try
            {
                using (RegistryKey hkcuSoft = Registry.CurrentUser.OpenSubKey("Software"))
                {
                    if (hkcuSoft == null) return;
                    foreach (string subName in hkcuSoft.GetSubKeyNames())
                    {
                        if (ct.IsCancellationRequested) break;
                        if (ProtectedHkcuSoftwareKeys.Contains(subName)) continue;

                        bool matchesFolder = existingFolderNames.Any(f =>
                            f.Equals(subName, StringComparison.OrdinalIgnoreCase) ||
                            (subName.Length >= 4 && f.IndexOf(subName, StringComparison.OrdinalIgnoreCase) >= 0));
                        if (matchesFolder) continue;

                        bool matchesReg = activeAppNames.Any(a =>
                            a.Equals(subName, StringComparison.OrdinalIgnoreCase) ||
                            (subName.Length >= 4 && a.IndexOf(subName, StringComparison.OrdinalIgnoreCase) >= 0));
                        if (matchesReg) continue;

                        results.Add(new RegistryLeftoverItem
                        {
                            IsSelected = false,
                            Category = "Orphaned HKCU Key",
                            Name = subName,
                            RegistryPath = @"HKCU\Software\" + subName,
                            SubKeyPath = @"Software\" + subName,
                            Hive = RegistryHive.CurrentUser,
                            View = RegistryView.Default,
                            IsValue = false,
                            SafetyLevel = "Review",
                            Reason = "No matching app folder or Uninstall entry found"
                        });
                    }
                }
            }
            catch { }
        }

        private static bool IsGenericWrapper(string exePath)
        {
            string file = Path.GetFileName(exePath);
            return GenericWrappers.Contains(file);
        }

        private static string ExpandAndCleanDir(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = Environment.ExpandEnvironmentVariables(raw.Trim()).Trim('"').Trim();
            return s;
        }

        private static string ExtractExePath(string rawCommand)
        {
            if (string.IsNullOrWhiteSpace(rawCommand)) return string.Empty;
            string s = Environment.ExpandEnvironmentVariables(rawCommand.Trim());

            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) s = s.Substring(1, q - 1);
                else s = s.Trim('"');
            }
            else
            {
                string lower = s.ToLowerInvariant();
                string[] exts = new string[] { ".exe", ".bat", ".cmd", ".msi", ".lnk" };
                int cut = -1;
                foreach (string ext in exts)
                {
                    int idx = lower.IndexOf(ext, StringComparison.Ordinal);
                    if (idx > 0)
                    {
                        int end = idx + ext.Length;
                        if (end == s.Length || s[end] == ' ' || s[end] == ',' || s[end] == '"')
                        {
                            cut = end;
                            break;
                        }
                    }
                }
                if (cut > 0) s = s.Substring(0, cut);
            }

            // Strip icon index like C:\app\icon.exe,0
            int comma = s.LastIndexOf(',');
            if (comma > 0 && comma > s.LastIndexOf('\\'))
            {
                string tail = s.Substring(comma + 1).Trim();
                int dummy;
                if (int.TryParse(tail, out dummy) || tail.StartsWith("-"))
                    s = s.Substring(0, comma);
            }

            return s.Trim().Trim('"');
        }

        public static bool BackupItems(List<RegistryLeftoverItem> items, out string backupFilePath, out string error)
        {
            backupFilePath = null;
            error = null;
            if (items == null || items.Count == 0)
            {
                error = "No items selected to back up.";
                return false;
            }

            try
            {
                Directory.CreateDirectory(BackupDirectory);
                string fileName = string.Format("registry_backup_{0:yyyyMMdd_HHmmss}.reg", DateTime.Now);
                backupFilePath = Path.Combine(BackupDirectory, fileName);

                var uniqueKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (RegistryLeftoverItem it in items)
                {
                    if (!string.IsNullOrWhiteSpace(it.RegistryPath))
                        uniqueKeys.Add(it.RegistryPath);
                }

                var combined = new StringBuilder();
                combined.AppendLine("Windows Registry Editor Version 5.00");
                combined.AppendLine();

                int exportedCount = 0;
                foreach (string regKey in uniqueKeys)
                {
                    string tmpFile = Path.Combine(BackupDirectory, "tmp_" + Guid.NewGuid().ToString("N") + ".reg");
                    try
                    {
                        var psi = new ProcessStartInfo("reg.exe", string.Format("export \"{0}\" \"{1}\" /y /reg:64", regKey, tmpFile));
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        psi.RedirectStandardError = true;
                        psi.RedirectStandardOutput = true;

                        using (Process p = Process.Start(psi))
                        {
                            p.WaitForExit(10000);
                            if (p.ExitCode != 0 || !File.Exists(tmpFile))
                            {
                                string errOut = p.StandardError.ReadToEnd();
                                error = string.Format("Failed to back up '{0}': {1}", regKey, errOut.Trim());
                                return false;
                            }
                        }

                        string content = File.ReadAllText(tmpFile, Encoding.Unicode);
                        int headerIdx = content.IndexOf("Windows Registry Editor Version 5.00", StringComparison.OrdinalIgnoreCase);
                        if (headerIdx >= 0)
                        {
                            int nl = content.IndexOf('\n', headerIdx);
                            if (nl >= 0) content = content.Substring(nl + 1);
                        }
                        combined.AppendLine("; Source: " + regKey);
                        combined.AppendLine(content.TrimStart('\r', '\n'));
                        exportedCount++;
                    }
                    finally
                    {
                        try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
                    }
                }

                if (exportedCount == 0)
                {
                    error = "No registry keys were exported.";
                    return false;
                }

                File.WriteAllText(backupFilePath, combined.ToString(), Encoding.Unicode);
                return File.Exists(backupFilePath) && new FileInfo(backupFilePath).Length > 0;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void DeleteItemsWithBackup(List<RegistryLeftoverItem> items, out string backupFilePath, out int deletedCount, out int failedCount, out string summary)
        {
            deletedCount = 0;
            failedCount = 0;
            backupFilePath = null;

            string backupErr;
            if (!BackupItems(items, out backupFilePath, out backupErr))
            {
                summary = "Aborted — backup failed before deletion: " + backupErr;
                failedCount = items != null ? items.Count : 0;
                return;
            }

            foreach (RegistryLeftoverItem item in items)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(item.Hive, item.View))
                    {
                        if (item.IsValue)
                        {
                            using (RegistryKey key = baseKey.OpenSubKey(item.SubKeyPath, true))
                            {
                                if (key != null)
                                {
                                    key.DeleteValue(item.ValueName, false);
                                    deletedCount++;
                                }
                                else
                                {
                                    failedCount++;
                                }
                            }
                        }
                        else
                        {
                            baseKey.DeleteSubKeyTree(item.SubKeyPath, false);
                            deletedCount++;
                        }
                    }
                }
                catch
                {
                    failedCount++;
                }
            }

            summary = string.Format("Removed {0} registry item(s) ({1} failed). Backup saved to: {2}",
                deletedCount, failedCount, backupFilePath);
        }
    }
}
