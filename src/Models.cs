using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace AppStorageInspector
{
    public class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }

    public static class SizeFormatter
    {
        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double kb = 1024.0;
            double mb = kb * 1024.0;
            double gb = mb * 1024.0;
            double tb = gb * 1024.0;

            if (bytes >= tb) return string.Format("{0:0.00} TB", bytes / tb);
            if (bytes >= gb) return string.Format("{0:0.00} GB", bytes / gb);
            if (bytes >= mb) return string.Format("{0:0.0} MB", bytes / mb);
            if (bytes >= kb) return string.Format("{0:0.0} KB", bytes / kb);
            return string.Format("{0} B", bytes);
        }
    }

    public class AppLocation : ObservableObject
    {
        private long _sizeBytes;
        private int _fileCount;
        private int _subfolderCount;

        public string Category { get; set; }
        public string Path { get; set; }
        public bool IsCacheOrUpdater { get; set; }
        public bool IsCriticalInstall { get; set; }

        public long SizeBytes
        {
            get { return _sizeBytes; }
            set
            {
                _sizeBytes = value;
                OnPropertyChanged("SizeBytes");
                OnPropertyChanged("SizeFormatted");
            }
        }

        public int FileCount
        {
            get { return _fileCount; }
            set { _fileCount = value; OnPropertyChanged("FileCount"); }
        }

        public int SubfolderCount
        {
            get { return _subfolderCount; }
            set { _subfolderCount = value; OnPropertyChanged("SubfolderCount"); }
        }

        public string SizeFormatted
        {
            get { return SizeFormatter.FormatBytes(_sizeBytes); }
        }

        public string CategoryBadgeColor
        {
            get
            {
                if (IsCacheOrUpdater) return "#F59E0B";
                if (Category != null && Category.IndexOf("Install", StringComparison.OrdinalIgnoreCase) >= 0) return "#3B82F6";
                if (Category != null && Category.IndexOf("Roaming", StringComparison.OrdinalIgnoreCase) >= 0) return "#8B5CF6";
                if (Category != null && Category.IndexOf("ProgramData", StringComparison.OrdinalIgnoreCase) >= 0) return "#06B6D4";
                return "#10B981";
            }
        }
    }

    public class SubfolderItem
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public long SizeBytes { get; set; }
        public bool IsFile { get; set; }

        public string KindIcon
        {
            get { return IsFile ? "FILE" : "DIR"; }
        }

        public string SizeFormatted
        {
            get { return SizeFormatter.FormatBytes(SizeBytes); }
        }
    }

    public class AppEntry : ObservableObject
    {
        private long _totalBytes;
        private double _barWidthPercent;

        public AppEntry()
        {
            Locations = new ObservableCollection<AppLocation>();
        }

        public string Key { get; set; }
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string Status { get; set; }
        public string UninstallString { get; set; }
        public ObservableCollection<AppLocation> Locations { get; set; }

        public long TotalBytes
        {
            get { return _totalBytes; }
            set
            {
                _totalBytes = value;
                OnPropertyChanged("TotalBytes");
                OnPropertyChanged("TotalFormatted");
            }
        }

        public double BarWidthPercent
        {
            get { return _barWidthPercent; }
            set { _barWidthPercent = value; OnPropertyChanged("BarWidthPercent"); }
        }

        public string TotalFormatted
        {
            get { return SizeFormatter.FormatBytes(_totalBytes); }
        }

        public int LocationCount
        {
            get { return Locations.Count; }
        }

        public string LocationSummary
        {
            get
            {
                return string.Format("{0} location{1}", Locations.Count, Locations.Count == 1 ? "" : "s");
            }
        }

        public bool HasUninstall
        {
            get { return !string.IsNullOrWhiteSpace(UninstallString); }
        }

        public string StatusColor
        {
            get
            {
                if (Status == "Shared Runtime") return "#EC4899";
                if (Status == "Installed") return "#10B981";
                if (Status == "Store / UWP") return "#3B82F6";
                if (Status == "Leftover / Data Only") return "#F59E0B";
                return "#94A3B8";
            }
        }

        public void RecalculateTotal()
        {
            long sum = 0;
            foreach (AppLocation loc in Locations)
            {
                sum += loc.SizeBytes;
            }
            TotalBytes = sum;
            OnPropertyChanged("LocationCount");
            OnPropertyChanged("LocationSummary");
        }
    }

    public class JunkItem : ObservableObject
    {
        private bool _isSelected;
        private long _sizeBytes;

        public bool IsSelected
        {
            get { return _isSelected; }
            set { _isSelected = value; OnPropertyChanged("IsSelected"); }
        }

        public string Category { get; set; }
        public string Name { get; set; }
        public string Path { get; set; }
        public string Description { get; set; }
        public string SafetyLevel { get; set; }
        public bool ClearContentsOnly { get; set; }
        public bool IsRecycleBin { get; set; }

        public long SizeBytes
        {
            get { return _sizeBytes; }
            set
            {
                _sizeBytes = value;
                OnPropertyChanged("SizeBytes");
                OnPropertyChanged("SizeFormatted");
            }
        }

        public string SizeFormatted
        {
            get { return SizeFormatter.FormatBytes(_sizeBytes); }
        }

        public string SafetyColor
        {
            get
            {
                return SafetyLevel == "Safe" ? "#10B981" : "#F59E0B";
            }
        }
    }

    public class DriveSummary
    {
        public string Name { get; set; }
        public string VolumeLabel { get; set; }
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }

        public long UsedBytes
        {
            get { return Math.Max(0, TotalBytes - FreeBytes); }
        }

        public double UsedPercent
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                return Math.Round((double)UsedBytes * 100.0 / (double)TotalBytes, 1);
            }
        }

        public string HeaderText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(VolumeLabel)) return Name;
                return string.Format("{0} ({1})", Name, VolumeLabel);
            }
        }

        public string UsageText
        {
            get
            {
                return string.Format("{0} used / {1} free  ({2} total, {3:0.0}%)",
                    SizeFormatter.FormatBytes(UsedBytes),
                    SizeFormatter.FormatBytes(FreeBytes),
                    SizeFormatter.FormatBytes(TotalBytes),
                    UsedPercent);
            }
        }
    }

    public class LargeFileItem
    {
        public string Name { get; set; }
        public string Directory { get; set; }
        public string FullPath { get; set; }
        public long SizeBytes { get; set; }
        public DateTime LastModified { get; set; }

        public string SizeFormatted
        {
            get { return SizeFormatter.FormatBytes(SizeBytes); }
        }

        public string DateFormatted
        {
            get { return LastModified.ToString("yyyy-MM-dd"); }
        }
    }

    public class CleanResult
    {
        public long BytesFreed { get; set; }
        public int FilesDeleted { get; set; }
        public int FilesSkipped { get; set; }
        public string Message { get; set; }
    }

    public class RegistryLeftoverItem : ObservableObject
    {
        private bool _isSelected;

        public bool IsSelected
        {
            get { return _isSelected; }
            set { _isSelected = value; OnPropertyChanged("IsSelected"); }
        }

        public string Category { get; set; }
        public string Name { get; set; }
        public string RegistryPath { get; set; }
        public string ValueName { get; set; }
        public bool IsValue { get; set; }
        public string SubKeyPath { get; set; }
        public Microsoft.Win32.RegistryHive Hive { get; set; }
        public Microsoft.Win32.RegistryView View { get; set; }
        public string Reason { get; set; }
        public string SafetyLevel { get; set; }

        public string FullDisplayPath
        {
            get
            {
                if (IsValue && !string.IsNullOrEmpty(ValueName))
                    return string.Format("{0}  [{1}]", RegistryPath, ValueName);
                return RegistryPath;
            }
        }

        public string SafetyColor
        {
            get { return SafetyLevel == "Safe" ? "#10B981" : "#F59E0B"; }
        }
    }

    public class FileChangeItem
    {
        public string ChangeType { get; set; } // "Added", "Deleted", or "Modified"
        public string Drive { get; set; }
        public string Name { get; set; }
        public string Directory { get; set; }
        public string FullPath { get; set; }
        public long SizeBytes { get; set; }
        public long PreviousSizeBytes { get; set; }
        public DateTime DetectedAt { get; set; }
        public DateTime FileLastModified { get; set; }

        public string SizeFormatted
        {
            get
            {
                if (ChangeType == "Modified")
                {
                    long delta = SizeBytes - PreviousSizeBytes;
                    string sign = delta >= 0 ? "+" : "-";
                    return string.Format("{0} ({1}{2})",
                        SizeFormatter.FormatBytes(SizeBytes),
                        sign,
                        SizeFormatter.FormatBytes(Math.Abs(delta)));
                }
                return SizeFormatter.FormatBytes(SizeBytes);
            }
        }

        public string DetectedAtFormatted
        {
            get { return DetectedAt == DateTime.MinValue ? "—" : DetectedAt.ToString("yyyy-MM-dd HH:mm:ss"); }
        }

        public string FileModifiedFormatted
        {
            get { return FileLastModified == DateTime.MinValue ? "—" : FileLastModified.ToString("yyyy-MM-dd HH:mm"); }
        }

        public string BadgeText
        {
            get
            {
                if (ChangeType == "Added") return "ADDED";
                if (ChangeType == "Modified") return "MODIFIED";
                return "DELETED";
            }
        }

        public string BadgeColor
        {
            get
            {
                if (ChangeType == "Added") return "#34D399";
                if (ChangeType == "Modified") return "#FBBF24";
                return "#F87171";
            }
        }

        public string BadgeBackground
        {
            get
            {
                if (ChangeType == "Added") return "#064E3B";
                if (ChangeType == "Modified") return "#451A03";
                return "#450A0A";
            }
        }
    }

    public class ChangeHistorySession
    {
        public DateTime ScanTime { get; set; }
        public DateTime PreviousScanTime { get; set; }
        public int AddedCount { get; set; }
        public int DeletedCount { get; set; }
        public int ModifiedCount { get; set; }
        public long AddedBytes { get; set; }
        public long DeletedBytes { get; set; }
        public List<FileChangeItem> Items { get; set; }

        public string DisplayLabel
        {
            get
            {
                return string.Format("{0:yyyy-MM-dd HH:mm:ss}   (+{1:N0} / -{2:N0} / ~{3:N0})",
                    ScanTime, AddedCount, DeletedCount, ModifiedCount);
            }
        }
    }

    public class SnapshotMetadata
    {
        public bool Exists { get; set; }
        public DateTime CreatedAt { get; set; }
        public int FileCount { get; set; }
    }

    public class StorageDiffResult
    {
        public bool BaselineCreated { get; set; }
        public DateTime PreviousScanTime { get; set; }
        public DateTime CurrentScanTime { get; set; }
        public int PreviousFileCount { get; set; }
        public int CurrentFileCount { get; set; }
        public int AddedCount { get; set; }
        public int DeletedCount { get; set; }
        public int ModifiedCount { get; set; }
        public long AddedBytes { get; set; }
        public long DeletedBytes { get; set; }
        public List<FileChangeItem> Changes { get; set; }
    }
}
