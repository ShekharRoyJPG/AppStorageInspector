using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AppStorageInspector
{
    public static class CleanerService
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        private const uint SHERB_NOCONFIRMATION = 0x00000001;
        private const uint SHERB_NOPROGRESSUI = 0x00000002;
        private const uint SHERB_NOSOUND = 0x00000004;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        private static bool SendToRecycleBinSilent(string path)
        {
            try
            {
                var op = new SHFILEOPSTRUCT
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    pFrom = path + "\0\0",
                    pTo = null,
                    fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT),
                    fAnyOperationsAborted = false,
                    hNameMappings = IntPtr.Zero,
                    lpszProgressTitle = null
                };
                int hr = SHFileOperation(ref op);
                return hr == 0 && !op.fAnyOperationsAborted && !File.Exists(path) && !Directory.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsFileLocked(string filePath)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return false;
                }
            }
            catch
            {
                return true;
            }
        }

        private static readonly HashSet<string> ProtectedPaths = BuildProtectedPaths();

        private static HashSet<string> BuildProtectedPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string sys86 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            string[] list = new string[]
            {
                win, sys, sys86,
                Path.Combine(win, "WinSxS"),
                Path.Combine(win, "SystemApps"),
                Path.Combine(win, "assembly"),
                Path.Combine(win, "Microsoft.NET"),
                Path.Combine(win, "Installer"),
                Path.Combine(win, "servicing"),
                pf, pf86, pd, user,
                Path.GetDirectoryName(user),
                Path.Combine(pf, "WindowsApps"),
                Path.Combine(pf, "Common Files"),
                Path.Combine(pf86, "Common Files"),
                local, roaming,
                Path.Combine(user, "AppData"),
                Path.Combine(user, "AppData", "LocalLow"),
                Path.Combine(local, "assembly"),
                Path.Combine(local, "Programs"),
                Path.Combine(local, "Packages"),
                Path.Combine(local, "Microsoft"),
                Path.Combine(local, "Google"),
                Path.Combine(local, "Windows Master Store"),
                Path.Combine(local, "PC Manager Store"),
                Path.Combine(user, "AppData", "LocalLow", "Intel"),
                Path.Combine(roaming, "Microsoft"),
                Path.Combine(pd, "Microsoft"),
                Path.Combine(pd, "Package Cache"),
                Path.Combine(pd, "USOShared"),
                Path.Combine(pd, "Windows Master Store"),
                Path.Combine(pd, "Intel"),
                Path.Combine(pd, "ASUS"),
                Path.Combine(pd, "NVIDIA"),
                Path.Combine(pd, "NVIDIA Corporation"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Path.Combine(user, "Downloads"),
                Path.Combine(user, "OneDrive")
            };

            foreach (string p in list)
            {
                if (!string.IsNullOrWhiteSpace(p))
                {
                    set.Add(NormalizePath(p));
                }
            }
            return set;
        }

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                string full = Path.GetFullPath(path.Trim());
                if (full.Length > 3) full = full.TrimEnd('\\', '/');
                return full;
            }
            catch
            {
                return path.Trim().TrimEnd('\\', '/');
            }
        }

        public static bool IsProtectedPath(string path)
        {
            string norm = NormalizePath(path);
            if (string.IsNullOrEmpty(norm)) return true;
            if (norm.Length <= 3) return true; // Drive root like C:\

            if (ProtectedPaths.Contains(norm)) return true;

            string win = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            string sys = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.System));
            string winsxs = NormalizePath(Path.Combine(win, "WinSxS"));
            string assemblyDir = NormalizePath(Path.Combine(win, "assembly"));
            string netDir = NormalizePath(Path.Combine(win, "Microsoft.NET"));
            string winInst = NormalizePath(Path.Combine(win, "Installer"));
            string winApps = NormalizePath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"));

            if (norm.StartsWith(sys + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (norm.StartsWith(winsxs + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (norm.StartsWith(assemblyDir + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (norm.StartsWith(netDir + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (norm.StartsWith(winInst + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (norm.StartsWith(winApps + "\\", StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        public static bool IsImportantDataPath(string path, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(path)) return false;
            string norm = NormalizePath(path).ToLowerInvariant();

            if (norm.Contains("\\appdata\\local\\packages\\"))
            {
                reason = "Windows Store / UWP app data & settings. Uninstall the app from Windows Settings instead.";
                return true;
            }
            if (norm.Contains("\\appdata\\roaming\\"))
            {
                reason = "AppData\\Roaming often stores app settings, logins, license keys, and game saves.";
                return true;
            }
            if (norm.Contains("\\appdata\\locallow\\"))
            {
                reason = "AppData\\LocalLow stores sandboxed app settings and game save files.";
                return true;
            }
            if (norm.Contains("\\programdata\\intel") || norm.Contains("\\programdata\\amd") ||
                norm.Contains("\\programdata\\realtek") || norm.Contains("\\programdata\\asus"))
            {
                reason = "Hardware driver / system service data. Deleting it can break audio, graphics, or Wi-Fi utilities.";
                return true;
            }
            if (norm.Contains("\\programdata\\nvidia") && !norm.EndsWith("\\ota-artifacts"))
            {
                reason = "NVIDIA driver & AI model (NGX) data. Only 'ota-artifacts' or 'DXCache/GLCache' are safe to clean.";
                return true;
            }
            return false;
        }

        public static long QueryRecycleBinBytes()
        {
            try
            {
                SHQUERYRBINFO info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                int hr = SHQueryRecycleBin(null, ref info);
                if (hr == 0 && info.i64Size > 0) return info.i64Size;
            }
            catch { }
            return 0;
        }

        public static CleanResult EmptyRecycleBin()
        {
            var res = new CleanResult();
            long before = QueryRecycleBinBytes();
            try
            {
                int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                long after = QueryRecycleBinBytes();
                res.BytesFreed = Math.Max(0L, before - after);
                res.Message = hr == 0 ? "Recycle Bin emptied." : string.Format("Recycle Bin returned code 0x{0:X}", hr);
            }
            catch (Exception ex)
            {
                res.Message = ex.Message;
            }
            return res;
        }

        public static CleanResult DeleteTarget(string path, bool clearContentsOnly, bool permanent)
        {
            var result = new CleanResult();
            if (string.IsNullOrWhiteSpace(path))
            {
                result.Message = "Empty path.";
                return result;
            }

            string norm = NormalizePath(path);
            if (IsProtectedPath(norm))
            {
                result.Message = "Blocked: critical system or user root folder (" + norm + ").";
                return result;
            }

            if (File.Exists(norm))
            {
                DeleteSingleFile(norm, permanent, result);
                result.Message = string.Format("Freed {0} ({1} removed, {2} in-use/skipped)",
                    SizeFormatter.FormatBytes(result.BytesFreed), result.FilesDeleted, result.FilesSkipped);
                return result;
            }

            if (!Directory.Exists(norm))
            {
                result.Message = "Path no longer exists.";
                return result;
            }

            if (clearContentsOnly)
            {
                DeleteDirectoryContents(norm, permanent, result);
            }
            else
            {
                DeleteDirectoryTree(norm, permanent, result);
            }

            result.Message = string.Format("Freed {0} ({1} files removed, {2} locked/skipped)",
                SizeFormatter.FormatBytes(result.BytesFreed), result.FilesDeleted, result.FilesSkipped);
            return result;
        }

        private static void DeleteSingleFile(string filePath, bool permanent, CleanResult result)
        {
            long len = 0;
            try
            {
                var fi = new FileInfo(filePath);
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) return;
                if (IsFileLocked(filePath))
                {
                    result.FilesSkipped++;
                    return;
                }
                len = fi.Length;
                if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    fi.Attributes = FileAttributes.Normal;
                }

                if (permanent)
                {
                    File.Delete(filePath);
                    result.BytesFreed += len;
                    result.FilesDeleted++;
                }
                else
                {
                    if (SendToRecycleBinSilent(filePath))
                    {
                        result.BytesFreed += len;
                        result.FilesDeleted++;
                    }
                    else
                    {
                        result.FilesSkipped++;
                    }
                }
            }
            catch
            {
                result.FilesSkipped++;
            }
        }

        private static void DeleteDirectoryTree(string dirPath, bool permanent, CleanResult result)
        {
            if (!permanent)
            {
                long sizeEstimate = 0;
                int countEstimate = 0;
                ScannerService.QuickMeasure(dirPath, out sizeEstimate, out countEstimate);
                try
                {
                    var di = new DirectoryInfo(dirPath);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) return;
                    if (SendToRecycleBinSilent(dirPath))
                    {
                        result.BytesFreed += sizeEstimate;
                        result.FilesDeleted += countEstimate;
                        return;
                    }
                }
                catch { }
            }

            DeleteDirectoryContents(dirPath, permanent, result);
            try
            {
                if (Directory.Exists(dirPath) &&
                    Directory.GetFiles(dirPath).Length == 0 &&
                    Directory.GetDirectories(dirPath).Length == 0)
                {
                    Directory.Delete(dirPath, false);
                }
            }
            catch { }
        }

        private static void DeleteDirectoryContents(string dirPath, bool permanent, CleanResult result)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(dirPath))
                {
                    DeleteSingleFile(file, permanent, result);
                }
            }
            catch { }

            try
            {
                foreach (string sub in Directory.EnumerateDirectories(dirPath))
                {
                    try
                    {
                        var di = new DirectoryInfo(sub);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        DeleteDirectoryTree(sub, permanent, result);
                    }
                    catch
                    {
                        result.FilesSkipped++;
                    }
                }
            }
            catch { }
        }

        public static void OpenInExplorer(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (File.Exists(path))
                {
                    Process.Start("explorer.exe", string.Format("/select,\"{0}\"", path));
                }
                else if (Directory.Exists(path))
                {
                    Process.Start("explorer.exe", string.Format("\"{0}\"", path));
                }
            }
            catch { }
        }

        public static bool LaunchUninstaller(string uninstallString, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(uninstallString))
            {
                error = "No uninstall command available.";
                return false;
            }

            try
            {
                string cmd = uninstallString.Trim();
                string exe;
                string args = "";

                if (cmd.StartsWith("\""))
                {
                    int endQuote = cmd.IndexOf('"', 1);
                    if (endQuote > 1)
                    {
                        exe = cmd.Substring(1, endQuote - 1);
                        args = cmd.Substring(endQuote + 1).Trim();
                    }
                    else
                    {
                        exe = cmd.Trim('"');
                    }
                }
                else
                {
                    int space = cmd.IndexOf(' ');
                    if (space > 0 && !File.Exists(cmd))
                    {
                        exe = cmd.Substring(0, space);
                        args = cmd.Substring(space + 1).Trim();
                    }
                    else
                    {
                        exe = cmd;
                    }
                }

                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
