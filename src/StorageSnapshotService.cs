using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace AppStorageInspector
{
    public static class StorageSnapshotService
    {
        private const uint SnapshotMagicV2 = 0x41534932; // "ASI2" (includes file LastWriteTimeUtc)
        private const uint SnapshotMagicV1 = 0x41534931; // "ASI1"
        private const uint HistoryMagicV2 = 0x41534832;  // "ASH2" (includes ModifiedCount & PreviousSizeBytes)
        private const uint HistoryMagicV1 = 0x41534831;  // "ASH1"
        private const long MinModifiedDeltaBytes = 1048576L; // 1 MB threshold for Modified files

        public struct FileMeta
        {
            public long SizeBytes;
            public long LastWriteUtcTicks;
        }

        private static string DataDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AppStorageInspector");
            }
        }

        public static string SnapshotFilePath
        {
            get { return Path.Combine(DataDirectory, "drive_snapshot.dat"); }
        }

        public static string HistoryFilePath
        {
            get { return Path.Combine(DataDirectory, "change_history.dat"); }
        }

        public static string IgnoredFoldersFilePath
        {
            get { return Path.Combine(DataDirectory, "ignored_folders.txt"); }
        }

        public static List<string> LoadIgnoredFolders()
        {
            var list = new List<string>();
            try
            {
                if (!File.Exists(IgnoredFoldersFilePath)) return list;
                foreach (string line in File.ReadAllLines(IgnoredFoldersFilePath, Encoding.UTF8))
                {
                    string norm = CleanerService.NormalizePath(line);
                    if (!string.IsNullOrWhiteSpace(norm) && !list.Contains(norm, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(norm);
                    }
                }
            }
            catch { }
            return list;
        }

        public static void AddIgnoredFolder(string folderPath)
        {
            string norm = CleanerService.NormalizePath(folderPath);
            if (string.IsNullOrWhiteSpace(norm)) return;
            List<string> existing = LoadIgnoredFolders();
            if (existing.Contains(norm, StringComparer.OrdinalIgnoreCase)) return;
            existing.Add(norm);
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllLines(IgnoredFoldersFilePath, existing.ToArray(), Encoding.UTF8);
        }

        public static void ClearIgnoredFolders()
        {
            try
            {
                if (File.Exists(IgnoredFoldersFilePath)) File.Delete(IgnoredFoldersFilePath);
            }
            catch { }
        }

        public static bool IsUserIgnoredPath(string fullPath, List<string> ignored)
        {
            if (ignored == null || ignored.Count == 0 || string.IsNullOrWhiteSpace(fullPath)) return false;
            string norm = CleanerService.NormalizePath(fullPath);
            for (int i = 0; i < ignored.Count; i++)
            {
                string ig = ignored[i];
                if (norm.Equals(ig, StringComparison.OrdinalIgnoreCase) ||
                    norm.StartsWith(ig + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static SnapshotMetadata GetBaselineMetadata()
        {
            var meta = new SnapshotMetadata { Exists = false };
            string path = SnapshotFilePath;
            if (!File.Exists(path)) return meta;

            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (BinaryReader br = new BinaryReader(gz, Encoding.UTF8))
                {
                    uint magic = br.ReadUInt32();
                    if (magic != SnapshotMagicV2 && magic != SnapshotMagicV1) return meta;
                    long ticks = br.ReadInt64();
                    int count = br.ReadInt32();
                    meta.Exists = true;
                    meta.CreatedAt = new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
                    meta.FileCount = count;
                }
            }
            catch { }

            return meta;
        }

        private static readonly HashSet<string> SkipDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Temp", "Tmp", "Cache", "Cache2", "Code Cache", "GPUCache",
            "DawnWebGPUCache", "DawnGraphiteCache", "GraphiteDawnCache",
            "GrShaderCache", "ShaderCache", "CacheStorage",
            "D3DSCache", "DXCache", "GLCache", "Prefetch", "CrashDumps",
            "component_crx_cache", "extensions_crx_cache", "Extensions",
            "Local Extension Settings", "npm-cache", "blob_storage",
            "Session Storage", "Sessions", "WebStorage", "INetCache", "WebCache",
            "IndexedDB", "Safe Browsing", "Local Storage", "Sync Data",
            "Service Worker", "Crashpad", "BrowserMetrics", "OptimizationGuide",
            "Subresource Filter", "SegmentationPlatform", "AutofillStates"
        };

        private static readonly string[] SkipPathFragments = new string[]
        {
            "\\appdata\\local\\temp\\",
            "\\appdata\\local\\microsoft\\windows\\explorer\\",
            "\\appdata\\local\\microsoft\\windows\\notifications\\",
            "\\windows\\temp\\",
            "\\windows\\prefetch\\",
            "\\windows\\logs\\",
            "\\windows\\system32\\winevt\\logs\\",
            "\\windows\\serviceprofiles\\",
            "\\windows\\softwaredistribution\\download\\",
            "\\microsoft\\windows\\wer\\",
            "\\microsoft\\windows\\inetcache\\",
            "\\microsoft\\windows\\webcache\\",
            "\\programdata\\microsoft\\windows defender\\",
            "\\programdata\\microsoft\\search\\data\\",
            "\\pip\\cache\\",
            "\\uv\\cache\\",
            "\\service worker\\",
            "\\indexeddb\\",
            "\\safe browsing\\",
            "\\user data\\safe browsing\\",
            "\\user data\\default\\local storage\\",
            "\\user data\\default\\sync data\\"
        };

        private static readonly HashSet<string> SkipFileExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".tmp", ".temp", ".etl", ".log", ".crdownload", ".part", ".partial",
            ".lock", ".lck", ".wal", ".shm", ".db-journal", ".sqlite-journal",
            ".cache", ".pf"
        };

        private static bool IsNoisyDirectory(string dirName, string fullPath)
        {
            if (!string.IsNullOrEmpty(dirName) && SkipDirNames.Contains(dirName)) return true;
            if (string.IsNullOrEmpty(fullPath)) return false;
            string lower = fullPath.ToLowerInvariant() + "\\";
            for (int i = 0; i < SkipPathFragments.Length; i++)
            {
                if (lower.Contains(SkipPathFragments[i])) return true;
            }
            return false;
        }

        private static bool IsNoisyFile(string fileName, string fullPath)
        {
            if (!string.IsNullOrEmpty(fileName))
            {
                if (fileName.StartsWith("~$", StringComparison.Ordinal)) return true;
                string ext = Path.GetExtension(fileName);
                if (!string.IsNullOrEmpty(ext) && SkipFileExtensions.Contains(ext)) return true;
            }

            if (string.IsNullOrEmpty(fullPath)) return false;
            string lower = fullPath.ToLowerInvariant();
            for (int i = 0; i < SkipPathFragments.Length; i++)
            {
                if (lower.Contains(SkipPathFragments[i])) return true;
            }

            string[] parts = lower.Split('\\');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (SkipDirNames.Contains(parts[i])) return true;
            }
            return false;
        }

        public static Dictionary<string, FileMeta> ScanAllDrives(IProgress<string> progress, CancellationToken ct)
        {
            var files = new Dictionary<string, FileMeta>(StringComparer.OrdinalIgnoreCase);
            List<string> userIgnored = LoadIgnoredFolders();
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string winsxs = CleanerService.NormalizePath(Path.Combine(winDir, "WinSxS"));

            List<DriveSummary> drives = ScannerService.GetDriveSummaries();
            int totalDrives = drives.Count;

            for (int i = 0; i < totalDrives; i++)
            {
                if (ct.IsCancellationRequested) break;
                string root = drives[i].Name;
                string sysVolInfo = CleanerService.NormalizePath(Path.Combine(root, "System Volume Information"));
                string recycleBin = CleanerService.NormalizePath(Path.Combine(root, "$Recycle.Bin"));

                var stack = new Stack<string>();
                stack.Push(root);
                int dirsVisited = 0;

                while (stack.Count > 0)
                {
                    if (ct.IsCancellationRequested) break;
                    string current = stack.Pop();
                    dirsVisited++;

                    if (progress != null && dirsVisited % 300 == 0)
                    {
                        progress.Report(string.Format(
                            "Indexing drive {0} ({1}/{2}) — {3:N0} files scanned...",
                            root, i + 1, totalDrives, files.Count));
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
                                if (IsNoisyFile(fi.Name, fi.FullName)) continue;
                                files[fi.FullName] = new FileMeta
                                {
                                    SizeBytes = fi.Length,
                                    LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks
                                };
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
                                string norm = CleanerService.NormalizePath(di.FullName);
                                if (norm.Equals(winsxs, StringComparison.OrdinalIgnoreCase) ||
                                    norm.Equals(sysVolInfo, StringComparison.OrdinalIgnoreCase) ||
                                    norm.Equals(recycleBin, StringComparison.OrdinalIgnoreCase) ||
                                    IsNoisyDirectory(di.Name, norm) ||
                                    IsUserIgnoredPath(norm, userIgnored))
                                {
                                    continue;
                                }
                                stack.Push(d);
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }

            return files;
        }

        public static void SaveSnapshot(Dictionary<string, FileMeta> files, DateTime utcNow)
        {
            string path = SnapshotFilePath;
            Directory.CreateDirectory(DataDirectory);

            string tmp = path + ".tmp";
            using (FileStream fs = File.Create(tmp))
            using (GZipStream gz = new GZipStream(fs, CompressionLevel.Fastest))
            using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8))
            {
                bw.Write(SnapshotMagicV2);
                bw.Write(utcNow.Ticks);
                bw.Write(files.Count);
                foreach (KeyValuePair<string, FileMeta> kv in files)
                {
                    bw.Write(kv.Key);
                    bw.Write(kv.Value.SizeBytes);
                    bw.Write(kv.Value.LastWriteUtcTicks);
                }
            }

            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static Dictionary<string, FileMeta> LoadSnapshot(out DateTime localTime)
        {
            localTime = DateTime.MinValue;
            var map = new Dictionary<string, FileMeta>(StringComparer.OrdinalIgnoreCase);
            string path = SnapshotFilePath;
            if (!File.Exists(path)) return map;

            using (FileStream fs = File.OpenRead(path))
            using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
            using (BinaryReader br = new BinaryReader(gz, Encoding.UTF8))
            {
                uint magic = br.ReadUInt32();
                if (magic != SnapshotMagicV2 && magic != SnapshotMagicV1)
                    throw new InvalidDataException("Invalid snapshot file header.");

                long ticks = br.ReadInt64();
                localTime = new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
                int count = br.ReadInt32();
                map = new Dictionary<string, FileMeta>(count, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < count; i++)
                {
                    string filePath = br.ReadString();
                    long size = br.ReadInt64();
                    long modTicks = magic == SnapshotMagicV2 ? br.ReadInt64() : 0L;
                    map[filePath] = new FileMeta { SizeBytes = size, LastWriteUtcTicks = modTicks };
                }
            }

            return map;
        }

        public static StorageDiffResult ScanAndCompare(bool advanceBaseline, IProgress<string> progress, CancellationToken ct)
        {
            bool hasBaseline = File.Exists(SnapshotFilePath);
            DateTime nowUtc = DateTime.UtcNow;
            DateTime nowLocal = nowUtc.ToLocalTime();

            Dictionary<string, FileMeta> current = ScanAllDrives(progress, ct);
            if (ct.IsCancellationRequested)
            {
                return new StorageDiffResult { Changes = new List<FileChangeItem>() };
            }

            if (!hasBaseline)
            {
                if (progress != null) progress.Report("Saving initial drive baseline snapshot...");
                SaveSnapshot(current, nowUtc);
                return new StorageDiffResult
                {
                    BaselineCreated = true,
                    PreviousScanTime = nowLocal,
                    CurrentScanTime = nowLocal,
                    PreviousFileCount = current.Count,
                    CurrentFileCount = current.Count,
                    Changes = new List<FileChangeItem>()
                };
            }

            if (progress != null) progress.Report("Comparing current files against previous snapshot...");
            DateTime prevTime;
            Dictionary<string, FileMeta> previous = LoadSnapshot(out prevTime);
            List<string> userIgnored = LoadIgnoredFolders();

            var changes = new List<FileChangeItem>();
            int addedCount = 0;
            int deletedCount = 0;
            int modifiedCount = 0;
            long addedBytes = 0;
            long deletedBytes = 0;

            foreach (KeyValuePair<string, FileMeta> kv in current)
            {
                if (ct.IsCancellationRequested) break;
                FileMeta prevMeta;
                if (!previous.TryGetValue(kv.Key, out prevMeta))
                {
                    addedCount++;
                    addedBytes += kv.Value.SizeBytes;
                    changes.Add(CreateChangeItem("Added", kv.Key, kv.Value, 0, nowLocal));
                }
                else if (Math.Abs(kv.Value.SizeBytes - prevMeta.SizeBytes) >= MinModifiedDeltaBytes)
                {
                    modifiedCount++;
                    changes.Add(CreateChangeItem("Modified", kv.Key, kv.Value, prevMeta.SizeBytes, nowLocal));
                }
            }

            foreach (KeyValuePair<string, FileMeta> kv in previous)
            {
                if (ct.IsCancellationRequested) break;
                if (IsNoisyFile(Path.GetFileName(kv.Key), kv.Key)) continue;
                if (IsUserIgnoredPath(kv.Key, userIgnored)) continue;
                if (!current.ContainsKey(kv.Key))
                {
                    deletedCount++;
                    deletedBytes += kv.Value.SizeBytes;
                    changes.Add(CreateChangeItem("Deleted", kv.Key, kv.Value, 0, nowLocal));
                }
            }

            List<FileChangeItem> sortedChanges = changes.OrderByDescending(c => c.SizeBytes).ToList();

            if (!ct.IsCancellationRequested && (addedCount > 0 || deletedCount > 0 || modifiedCount > 0))
            {
                if (progress != null) progress.Report("Recording changes to history...");
                var session = new ChangeHistorySession
                {
                    ScanTime = nowLocal,
                    PreviousScanTime = prevTime,
                    AddedCount = addedCount,
                    DeletedCount = deletedCount,
                    ModifiedCount = modifiedCount,
                    AddedBytes = addedBytes,
                    DeletedBytes = deletedBytes,
                    Items = sortedChanges
                };
                AppendHistorySession(session);
            }

            if (!ct.IsCancellationRequested && advanceBaseline)
            {
                if (progress != null) progress.Report("Updating baseline snapshot for next scan...");
                SaveSnapshot(current, nowUtc);
            }

            return new StorageDiffResult
            {
                BaselineCreated = false,
                PreviousScanTime = prevTime,
                CurrentScanTime = nowLocal,
                PreviousFileCount = previous.Count,
                CurrentFileCount = current.Count,
                AddedCount = addedCount,
                DeletedCount = deletedCount,
                ModifiedCount = modifiedCount,
                AddedBytes = addedBytes,
                DeletedBytes = deletedBytes,
                Changes = sortedChanges
            };
        }

        public static SnapshotMetadata SaveNewBaseline(IProgress<string> progress, CancellationToken ct)
        {
            DateTime nowUtc = DateTime.UtcNow;
            Dictionary<string, FileMeta> current = ScanAllDrives(progress, ct);
            if (!ct.IsCancellationRequested)
            {
                if (progress != null) progress.Report("Saving new baseline snapshot...");
                SaveSnapshot(current, nowUtc);
                return new SnapshotMetadata
                {
                    Exists = true,
                    CreatedAt = nowUtc.ToLocalTime(),
                    FileCount = current.Count
                };
            }
            return GetBaselineMetadata();
        }

        public static List<ChangeHistorySession> LoadHistory()
        {
            var sessions = new List<ChangeHistorySession>();
            string path = HistoryFilePath;
            if (!File.Exists(path)) return sessions;

            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (BinaryReader br = new BinaryReader(gz, Encoding.UTF8))
                {
                    uint magic = br.ReadUInt32();
                    if (magic != HistoryMagicV2 && magic != HistoryMagicV1) return sessions;

                    int sessionCount = br.ReadInt32();
                    for (int s = 0; s < sessionCount; s++)
                    {
                        DateTime scanTime = new DateTime(br.ReadInt64(), DateTimeKind.Local);
                        DateTime prevTime = new DateTime(br.ReadInt64(), DateTimeKind.Local);
                        int addedCount = br.ReadInt32();
                        int deletedCount = br.ReadInt32();
                        int modifiedCount = magic == HistoryMagicV2 ? br.ReadInt32() : 0;
                        long addedBytes = br.ReadInt64();
                        long deletedBytes = br.ReadInt64();
                        int itemCount = br.ReadInt32();

                        var items = new List<FileChangeItem>(itemCount);
                        for (int i = 0; i < itemCount; i++)
                        {
                            string changeType = br.ReadString();
                            string fullPath = br.ReadString();
                            long size = br.ReadInt64();
                            long prevSize = magic == HistoryMagicV2 ? br.ReadInt64() : 0L;
                            long modTicks = br.ReadInt64();
                            DateTime modTime = modTicks > 0 ? new DateTime(modTicks, DateTimeKind.Utc).ToLocalTime() : DateTime.MinValue;

                            string drive = "";
                            string dir = "";
                            string name = fullPath;
                            try
                            {
                                drive = Path.GetPathRoot(fullPath) ?? "";
                                dir = Path.GetDirectoryName(fullPath) ?? "";
                                name = Path.GetFileName(fullPath);
                                if (string.IsNullOrEmpty(name)) name = fullPath;
                            }
                            catch { }

                            items.Add(new FileChangeItem
                            {
                                ChangeType = changeType,
                                Drive = drive,
                                Name = name,
                                Directory = dir,
                                FullPath = fullPath,
                                SizeBytes = size,
                                PreviousSizeBytes = prevSize,
                                DetectedAt = scanTime,
                                FileLastModified = modTime
                            });
                        }

                        sessions.Add(new ChangeHistorySession
                        {
                            ScanTime = scanTime,
                            PreviousScanTime = prevTime,
                            AddedCount = addedCount,
                            DeletedCount = deletedCount,
                            ModifiedCount = modifiedCount,
                            AddedBytes = addedBytes,
                            DeletedBytes = deletedBytes,
                            Items = items
                        });
                    }
                }
            }
            catch { }

            return sessions;
        }

        private static void AppendHistorySession(ChangeHistorySession newSession)
        {
            List<ChangeHistorySession> sessions = LoadHistory();
            sessions.Insert(0, newSession); // Most recent first

            // Keep at most 100 scan sessions to keep history fast
            if (sessions.Count > 100)
            {
                sessions = sessions.Take(100).ToList();
            }

            SaveHistory(sessions);
        }

        private static void SaveHistory(List<ChangeHistorySession> sessions)
        {
            string path = HistoryFilePath;
            Directory.CreateDirectory(DataDirectory);
            string tmp = path + ".tmp";

            using (FileStream fs = File.Create(tmp))
            using (GZipStream gz = new GZipStream(fs, CompressionLevel.Fastest))
            using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8))
            {
                bw.Write(HistoryMagicV2);
                bw.Write(sessions.Count);
                foreach (ChangeHistorySession s in sessions)
                {
                    bw.Write(s.ScanTime.Ticks);
                    bw.Write(s.PreviousScanTime.Ticks);
                    bw.Write(s.AddedCount);
                    bw.Write(s.DeletedCount);
                    bw.Write(s.ModifiedCount);
                    bw.Write(s.AddedBytes);
                    bw.Write(s.DeletedBytes);
                    bw.Write(s.Items.Count);

                    foreach (FileChangeItem item in s.Items)
                    {
                        bw.Write(item.ChangeType ?? "Added");
                        bw.Write(item.FullPath ?? "");
                        bw.Write(item.SizeBytes);
                        bw.Write(item.PreviousSizeBytes);
                        long utcTicks = item.FileLastModified == DateTime.MinValue ? 0L : item.FileLastModified.ToUniversalTime().Ticks;
                        bw.Write(utcTicks);
                    }
                }
            }

            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static void ClearHistory()
        {
            try
            {
                if (File.Exists(HistoryFilePath)) File.Delete(HistoryFilePath);
            }
            catch { }
        }

        public static string ExportCsv(IEnumerable<FileChangeItem> items, string targetPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("ChangeType,DetectedAt,FileLastModified,Drive,FileName,SizeBytes,SizeFormatted,Directory,FullPath");
            foreach (FileChangeItem it in items)
            {
                sb.AppendFormat("{0},{1},{2},{3},{4},{5},{6},{7},{8}",
                    CsvEscape(it.ChangeType),
                    CsvEscape(it.DetectedAtFormatted),
                    CsvEscape(it.FileModifiedFormatted),
                    CsvEscape(it.Drive),
                    CsvEscape(it.Name),
                    it.SizeBytes,
                    CsvEscape(it.SizeFormatted),
                    CsvEscape(it.Directory),
                    CsvEscape(it.FullPath));
                sb.AppendLine();
            }
            File.WriteAllText(targetPath, sb.ToString(), Encoding.UTF8);
            return targetPath;
        }

        private static string CsvEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        private static FileChangeItem CreateChangeItem(string changeType, string fullPath, FileMeta meta, long prevSizeBytes, DateTime detectedAtLocal)
        {
            string drive = "";
            string dir = "";
            string name = fullPath;
            try
            {
                drive = Path.GetPathRoot(fullPath) ?? "";
                dir = Path.GetDirectoryName(fullPath) ?? "";
                name = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(name)) name = fullPath;
            }
            catch { }

            DateTime modLocal = meta.LastWriteUtcTicks > 0
                ? new DateTime(meta.LastWriteUtcTicks, DateTimeKind.Utc).ToLocalTime()
                : DateTime.MinValue;

            return new FileChangeItem
            {
                ChangeType = changeType,
                Drive = drive,
                Name = name,
                Directory = dir,
                FullPath = fullPath,
                SizeBytes = meta.SizeBytes,
                PreviousSizeBytes = prevSizeBytes,
                DetectedAt = detectedAtLocal,
                FileLastModified = modLocal
            };
        }
    }
}
