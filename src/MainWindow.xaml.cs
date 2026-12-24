using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace AppStorageInspector
{
    public partial class MainWindow : Window
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;

        private List<AppEntry> _allApps = new List<AppEntry>();
        private ObservableCollection<JunkItem> _junkItems = new ObservableCollection<JunkItem>();
        private ObservableCollection<RegistryLeftoverItem> _regItems = new ObservableCollection<RegistryLeftoverItem>();
        private List<LargeFileItem> _largeFiles = new List<LargeFileItem>();
        private List<FileChangeItem> _fileChanges = new List<FileChangeItem>();
        private List<ChangeHistorySession> _changeHistory = new List<ChangeHistorySession>();
        private bool _suppressHistorySelection = false;
        private CancellationTokenSource _cts;
        private bool _isBusy = false;

        public MainWindow()
        {
            InitializeComponent();
            if (IsRunningAsAdmin())
            {
                this.Title = "App Storage Inspector & Cleaner — by Shekhar (Administrator)";
                BadgeAdmin.Visibility = Visibility.Visible;
            }
            this.SourceInitialized += OnWindowSourceInitialized;
            RefreshDrives();
            UpdateBaselineInfo();
            UpdateIgnoredCountUI();
            LoadChangeHistoryUI(true);
            this.Loaded += MainWindow_Loaded;
        }

        private void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                // Win32 COLORREF is 0x00BBGGRR: #0B0E14 -> 0x00140E0B
                int captionColor = 0x00140E0B;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));

                // Subtle border #232B3E -> 0x003E2B23
                int borderColor = 0x003E2B23;
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
            }
            catch { }
        }

        private static bool IsRunningAsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            BtnScanAll_Click(null, null);
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            RadioButton rb = sender as RadioButton;
            if (rb == null || rb.Tag == null) return;
            int idx;
            if (int.TryParse(rb.Tag.ToString(), out idx))
            {
                SwitchToTab(idx);
            }
        }

        private void SwitchToTab(int idx)
        {
            MainTabs.SelectedIndex = idx;
            if (idx == 0) { TxtPageTitle.Text = "Apps & File Locations"; NavApps.IsChecked = true; }
            else if (idx == 1) { TxtPageTitle.Text = "Junk & Safe Cleanup"; NavJunk.IsChecked = true; }
            else if (idx == 2) { TxtPageTitle.Text = "Drives & Large Files"; NavDrives.IsChecked = true; }
            else if (idx == 3) { TxtPageTitle.Text = "Registry Leftovers & Backup"; NavRegistry.IsChecked = true; }
            else if (idx == 4) { TxtPageTitle.Text = "Storage Changes (Added & Deleted)"; NavChanges.IsChecked = true; }
        }

        private void KpiApps_Click(object sender, MouseButtonEventArgs e)
        {
            SwitchToTab(0);
            CmbAppFilter.SelectedIndex = 0;
        }

        private void KpiJunk_Click(object sender, MouseButtonEventArgs e)
        {
            SwitchToTab(1);
        }

        private void KpiRuntimes_Click(object sender, MouseButtonEventArgs e)
        {
            SwitchToTab(0);
            CmbAppFilter.SelectedIndex = 2;
        }

        private void KpiRegistry_Click(object sender, MouseButtonEventArgs e)
        {
            SwitchToTab(3);
        }

        private void RefreshDrives()
        {
            List<DriveSummary> drives = ScannerService.GetDriveSummaries();
            LstDrives.ItemsSource = drives;
            LstSidebarDrives.ItemsSource = drives;

            string prev = CmbLargeDrive.SelectedItem as string;
            CmbLargeDrive.Items.Clear();
            var parts = new List<string>();
            foreach (DriveSummary d in drives)
            {
                CmbLargeDrive.Items.Add(d.Name);
                parts.Add(string.Format("{0} {1} free / {2}",
                    d.Name.TrimEnd('\\'),
                    SizeFormatter.FormatBytes(d.FreeBytes),
                    SizeFormatter.FormatBytes(d.TotalBytes)));
            }
            TxtHeaderDrives.Text = "Drives:  " + string.Join("   |   ", parts);

            if (!string.IsNullOrEmpty(prev) && CmbLargeDrive.Items.Contains(prev))
                CmbLargeDrive.SelectedItem = prev;
            else if (CmbLargeDrive.Items.Count > 0)
                CmbLargeDrive.SelectedIndex = 0;

            string prevChangeDrive = CmbChangeDrive.SelectedItem as string;
            CmbChangeDrive.Items.Clear();
            CmbChangeDrive.Items.Add("All Drives");
            foreach (DriveSummary d in drives)
            {
                CmbChangeDrive.Items.Add(d.Name);
            }
            if (!string.IsNullOrEmpty(prevChangeDrive) && CmbChangeDrive.Items.Contains(prevChangeDrive))
                CmbChangeDrive.SelectedItem = prevChangeDrive;
            else
                CmbChangeDrive.SelectedIndex = 0;
        }

        private void UpdateKpiCards()
        {
            long appBytes = _allApps.Sum(a => a.TotalBytes);
            int runtimes = _allApps.Count(a => a.Status == "Shared Runtime");
            long runtimeBytes = _allApps.Where(a => a.Status == "Shared Runtime").Sum(a => a.TotalBytes);
            long safeJunkBytes = _junkItems.Where(j => j.SafetyLevel == "Safe").Sum(j => j.SizeBytes);

            KpiAppsValue.Text = _allApps.Count.ToString();
            KpiAppsSub.Text = SizeFormatter.FormatBytes(appBytes) + " mapped";
            NavBadgeApps.Text = _allApps.Count.ToString();

            KpiJunkValue.Text = SizeFormatter.FormatBytes(safeJunkBytes);
            KpiJunkSub.Text = string.Format("{0} items ready", _junkItems.Count);
            NavBadgeJunk.Text = SizeFormatter.FormatBytes(safeJunkBytes);

            KpiRuntimesValue.Text = runtimes.ToString();
            KpiRuntimesSub.Text = SizeFormatter.FormatBytes(runtimeBytes) + " protected";

            KpiRegValue.Text = _regItems.Count.ToString();
            int safeReg = _regItems.Count(r => r.SafetyLevel == "Safe");
            KpiRegSub.Text = string.Format("{0} broken, {1} review", safeReg, _regItems.Count - safeReg);
            NavBadgeReg.Text = _regItems.Count.ToString();
        }

        private void SetBusy(bool busy, string statusText)
        {
            _isBusy = busy;
            BtnScanAll.IsEnabled = !busy;
            BtnScanJunk.IsEnabled = !busy;
            BtnCleanJunk.IsEnabled = !busy;
            BtnScanLargeFiles.IsEnabled = !busy;
            BtnScanRegistry.IsEnabled = !busy;
            BtnBackupRegOnly.IsEnabled = !busy;
            BtnCleanRegistry.IsEnabled = !busy;
            BtnScanChanges.IsEnabled = !busy;
            BtnSaveBaseline.IsEnabled = !busy;
            BtnExportChangesCsv.IsEnabled = !busy;
            BtnClearChangeHistory.IsEnabled = !busy;
            BtnClearIgnoredFolders.IsEnabled = !busy;
            BtnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            ProgBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrEmpty(statusText)) TxtStatus.Text = statusText;
        }

        private async void BtnScanAll_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _cts = new CancellationTokenSource();
            SetBusy(true, "Starting full computer app, cache, and registry scan...");

            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });
            try
            {
                List<AppEntry> apps = await Task.Run(() => ScannerService.ScanAllApps(progress, _cts.Token));
                _allApps = apps;
                ApplyAppFilter();

                List<JunkItem> junk = await Task.Run(() => ScannerService.ScanJunkItems(progress, _cts.Token));
                _junkItems = new ObservableCollection<JunkItem>(junk);
                LstJunk.ItemsSource = _junkItems;
                UpdateJunkSelectedTotal();

                List<RegistryLeftoverItem> regLeftovers = await Task.Run(() => RegistryService.ScanLeftovers(progress, _cts.Token));
                _regItems = new ObservableCollection<RegistryLeftoverItem>(regLeftovers);
                LstRegistry.ItemsSource = _regItems;
                TxtRegEmptyHint.Visibility = _regItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateRegSelectedCount();

                RefreshDrives();
                UpdateKpiCards();

                long totalAppBytes = _allApps.Sum(a => a.TotalBytes);
                long totalJunkBytes = _junkItems.Sum(j => j.SizeBytes);
                TxtStatus.Text = string.Format("Scan complete: {0} apps ({1} mapped), {2} cleanable caches, and {3} registry leftovers found.",
                    _allApps.Count, SizeFormatter.FormatBytes(totalAppBytes), SizeFormatter.FormatBytes(totalJunkBytes), _regItems.Count);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Scan error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_cts != null)
            {
                _cts.Cancel();
                TxtStatus.Text = "Stopping scan...";
            }
        }

        private void TxtAppSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            TxtSearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtAppSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyAppFilter();
        }

        private void CmbAppFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyAppFilter();
        }

        private void ApplyAppFilter()
        {
            if (_allApps == null) return;
            string q = (TxtAppSearch.Text ?? "").Trim().ToLowerInvariant();
            int mode = CmbAppFilter.SelectedIndex;

            IEnumerable<AppEntry> filtered = _allApps;
            if (mode == 1) filtered = filtered.Where(a => a.Status == "Installed");
            else if (mode == 2) filtered = filtered.Where(a => a.Status == "Shared Runtime");
            else if (mode == 3) filtered = filtered.Where(a => a.Status == "Leftover / Data Only");
            else if (mode == 4) filtered = filtered.Where(a => a.Status == "Store / UWP");
            else if (mode == 5) filtered = filtered.Where(a => a.Locations.Any(l => l.IsCacheOrUpdater));

            if (!string.IsNullOrEmpty(q))
            {
                filtered = filtered.Where(a =>
                    (a.Name != null && a.Name.ToLowerInvariant().Contains(q)) ||
                    (a.Publisher != null && a.Publisher.ToLowerInvariant().Contains(q)) ||
                    a.Locations.Any(l => l.Path != null && l.Path.ToLowerInvariant().Contains(q)));
            }

            List<AppEntry> list = filtered.ToList();
            LstApps.ItemsSource = list;
            TxtAppsEmptyHint.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (list.Count == 0)
            {
                TxtAppsEmptyHint.Text = _isBusy
                    ? "Scanning your computer for apps and folders..."
                    : "No matching apps found. Try clearing the search filter or click 'Scan Computer'.";
            }
            long sum = list.Sum(a => a.TotalBytes);
            TxtAppSummary.Text = string.Format("{0} apps shown  ({1})", list.Count, SizeFormatter.FormatBytes(sum));

            if (list.Count > 0 && LstApps.SelectedItem == null)
            {
                LstApps.SelectedIndex = 0;
            }
        }

        private void LstApps_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AppEntry app = LstApps.SelectedItem as AppEntry;
            if (app == null)
            {
                TxtSelectedAppName.Text = "Select an application on the left";
                TxtSelectedAppMeta.Text = "";
                TxtSelectedAppSize.Text = "";
                BtnUninstallApp.Visibility = Visibility.Collapsed;
                LstLocations.ItemsSource = null;
                LstSubfolders.ItemsSource = null;
                return;
            }

            TxtSelectedAppName.Text = app.Name;
            string pub = string.IsNullOrWhiteSpace(app.Publisher) ? "Unknown publisher" : app.Publisher;
            string ver = string.IsNullOrWhiteSpace(app.Version) ? "" : ("  |  v" + app.Version);
            TxtSelectedAppMeta.Text = string.Format("{0}  |  {1}{2}", app.Status, pub, ver);
            TxtSelectedAppSize.Text = app.TotalFormatted;
            BtnUninstallApp.Visibility = app.HasUninstall ? Visibility.Visible : Visibility.Collapsed;

            LstLocations.ItemsSource = app.Locations;
            LstSubfolders.ItemsSource = null;
            if (app.Locations.Count > 0)
            {
                LstLocations.SelectedIndex = 0;
            }
        }

        private async void LstLocations_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AppLocation loc = LstLocations.SelectedItem as AppLocation;
            if (loc == null)
            {
                LstSubfolders.ItemsSource = null;
                TxtSubfolderHeader.Text = "TOP SUBFOLDERS & FILES IN SELECTED LOCATION";
                return;
            }

            TxtSubfolderHeader.Text = "LOADING SUBFOLDERS FOR: " + loc.Path;
            string path = loc.Path;
            List<SubfolderItem> children = await Task.Run(() => ScannerService.GetTopChildren(path, 40));

            AppLocation current = LstLocations.SelectedItem as AppLocation;
            if (current != null && current.Path == path)
            {
                LstSubfolders.ItemsSource = children;
                TxtSubfolderHeader.Text = string.Format("TOP SUBFOLDERS & FILES ({0} items) — {1}", children.Count, path);
            }
        }

        private void BtnOpenPath_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn != null && btn.Tag is string)
            {
                CleanerService.OpenInExplorer((string)btn.Tag);
            }
        }

        private void BtnCopyPath_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn != null && btn.Tag is string)
            {
                Clipboard.SetText((string)btn.Tag);
                TxtStatus.Text = "Copied to clipboard: " + (string)btn.Tag;
            }
        }

        private void BtnUninstallApp_Click(object sender, RoutedEventArgs e)
        {
            AppEntry app = LstApps.SelectedItem as AppEntry;
            if (app == null || !app.HasUninstall) return;

            MessageBoxResult confirm = MessageBox.Show(
                string.Format("Launch the official uninstaller for '{0}'?\n\nCommand: {1}", app.Name, app.UninstallString),
                "Run Uninstaller",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            string err;
            if (!CleanerService.LaunchUninstaller(app.UninstallString, out err))
            {
                MessageBox.Show("Could not start uninstaller:\n" + err, "Uninstall Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnDeleteLocation_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            AppLocation loc = btn != null ? btn.Tag as AppLocation : null;
            AppEntry app = LstApps.SelectedItem as AppEntry;
            if (loc == null || app == null) return;

            if (CleanerService.IsProtectedPath(loc.Path))
            {
                MessageBox.Show("This path is protected and cannot be deleted:\n" + loc.Path, "Protected Path", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string warning = "";
            string importantReason;
            if (app.Status == "Shared Runtime" && !loc.IsCacheOrUpdater)
            {
                warning = "\n\nCAUTION — SHARED RUNTIME / SYSTEM DATA: Other apps or Windows drivers may depend on '" + app.Name + "'. Deleting its files can break those apps. Use 'Junk & Safe Clean' for caches only.";
            }
            else if (IsActiveBrowserProfileOrExtensionsPath(loc.Path))
            {
                warning = "\n\nCAUTION — ACTIVE BROWSER DATA: This folder contains active in-use browser extensions, bookmarks, or logins. Manage/remove extensions inside the browser instead.";
            }
            else if (!loc.IsCacheOrUpdater && CleanerService.IsImportantDataPath(loc.Path, out importantReason))
            {
                warning = "\n\nCAUTION — IMPORTANT DATA: " + importantReason;
            }
            else if (loc.IsCriticalInstall)
            {
                warning = "\n\nWARNING: This is an installed program folder. Prefer 'Run Uninstaller' unless the app is already uninstalled.";
            }

            bool hasCaution = !string.IsNullOrEmpty(warning);
            MessageBoxResult r = MessageBox.Show(
                string.Format("Send this folder to the Recycle Bin?\n\nApp: {0}\nCategory: {1}\nPath: {2}\nSize: {3}{4}",
                    app.Name, loc.Category, loc.Path, loc.SizeFormatted, warning),
                "Confirm Delete to Recycle Bin",
                MessageBoxButton.YesNo,
                hasCaution ? MessageBoxImage.Warning : MessageBoxImage.Question,
                hasCaution ? MessageBoxResult.No : MessageBoxResult.Yes);

            if (r != MessageBoxResult.Yes) return;

            SetBusy(true, "Deleting " + loc.Path + "...");
            try
            {
                CleanResult res = await Task.Run(() => CleanerService.DeleteTarget(loc.Path, false, false));

                long newSize = 0;
                int fc = 0;
                int dc = 0;
                await Task.Run(() => ScannerService.MeasureDirectory(loc.Path, CancellationToken.None, out newSize, out fc, out dc));

                if (newSize == 0 && !System.IO.Directory.Exists(loc.Path))
                {
                    app.Locations.Remove(loc);
                }
                else
                {
                    loc.SizeBytes = newSize;
                    loc.FileCount = fc;
                    loc.SubfolderCount = dc;
                }

                app.RecalculateTotal();
                TxtSelectedAppSize.Text = app.TotalFormatted;
                RefreshDrives();
                ApplyAppFilter();
                UpdateKpiCards();
                TxtStatus.Text = res.Message;
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Delete error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private static bool IsActiveBrowserProfileOrExtensionsPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string p = path.ToLowerInvariant();
            bool isBrowser = p.Contains("\\google\\chrome") || p.Contains("\\microsoft\\edge") || p.Contains("\\bravesoftware");
            if (!isBrowser) return false;
            return p.EndsWith("\\extensions") ||
                   p.Contains("\\extensions\\") ||
                   p.EndsWith("\\local extension settings") ||
                   p.EndsWith("\\default") ||
                   p.EndsWith("\\user data");
        }

        private async void BtnDeleteSubfolder_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            SubfolderItem sub = btn != null ? btn.Tag as SubfolderItem : null;
            AppLocation loc = LstLocations.SelectedItem as AppLocation;
            AppEntry app = LstApps.SelectedItem as AppEntry;
            if (sub == null) return;

            if (CleanerService.IsProtectedPath(sub.Path))
            {
                MessageBox.Show("This path is protected and cannot be deleted.", "Protected Path", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string extraWarn = "";
            string importantSubReason;
            if (app != null && app.Status == "Shared Runtime" && (loc == null || !loc.IsCacheOrUpdater))
            {
                extraWarn = "\n\nCAUTION — SHARED RUNTIME / SYSTEM DATA: Other apps or Windows drivers may depend on '" + app.Name + "'.";
            }
            else if (IsActiveBrowserProfileOrExtensionsPath(sub.Path))
            {
                extraWarn = "\n\nCAUTION — ACTIVE BROWSER EXTENSIONS/PROFILE: Removing this will delete active in-use browser extensions or profile data. Remove extensions inside your browser instead.";
            }
            else if (CleanerService.IsImportantDataPath(sub.Path, out importantSubReason))
            {
                extraWarn = "\n\nCAUTION — IMPORTANT DATA: " + importantSubReason;
            }

            bool hasWarn = !string.IsNullOrEmpty(extraWarn);
            MessageBoxResult r = MessageBox.Show(
                string.Format("Send this item to the Recycle Bin?\n\nPath: {0}\nSize: {1}{2}", sub.Path, sub.SizeFormatted, extraWarn),
                "Confirm Delete",
                MessageBoxButton.YesNo,
                hasWarn ? MessageBoxImage.Warning : MessageBoxImage.Question,
                hasWarn ? MessageBoxResult.No : MessageBoxResult.Yes);

            if (r != MessageBoxResult.Yes) return;

            SetBusy(true, "Deleting " + sub.Name + "...");
            try
            {
                CleanResult res = await Task.Run(() => CleanerService.DeleteTarget(sub.Path, false, false));

                if (loc != null)
                {
                    long newSize = 0;
                    int fc = 0;
                    int dc = 0;
                    await Task.Run(() => ScannerService.MeasureDirectory(loc.Path, CancellationToken.None, out newSize, out fc, out dc));
                    loc.SizeBytes = newSize;
                    loc.FileCount = fc;
                    loc.SubfolderCount = dc;
                    List<SubfolderItem> children = await Task.Run(() => ScannerService.GetTopChildren(loc.Path, 40));
                    LstSubfolders.ItemsSource = children;
                }
                if (app != null)
                {
                    app.RecalculateTotal();
                    TxtSelectedAppSize.Text = app.TotalFormatted;
                }

                RefreshDrives();
                UpdateKpiCards();
                TxtStatus.Text = res.Message;
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Delete error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private async void BtnScanJunk_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _cts = new CancellationTokenSource();
            SetBusy(true, "Scanning temp, browser, GPU, and updater caches...");

            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });
            try
            {
                List<JunkItem> junk = await Task.Run(() => ScannerService.ScanJunkItems(progress, _cts.Token));
                _junkItems = new ObservableCollection<JunkItem>(junk);
                LstJunk.ItemsSource = _junkItems;
                UpdateJunkSelectedTotal();
                UpdateKpiCards();

                long total = _junkItems.Sum(j => j.SizeBytes);
                TxtStatus.Text = string.Format("Found {0} cleanup items totaling {1}.", _junkItems.Count, SizeFormatter.FormatBytes(total));
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Junk scan error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void JunkCheckbox_Click(object sender, RoutedEventArgs e)
        {
            UpdateJunkSelectedTotal();
        }

        private void BtnSelectSafeJunk_Click(object sender, RoutedEventArgs e)
        {
            foreach (JunkItem j in _junkItems) j.IsSelected = (j.SafetyLevel == "Safe");
            UpdateJunkSelectedTotal();
        }

        private void BtnSelectAllJunk_Click(object sender, RoutedEventArgs e)
        {
            foreach (JunkItem j in _junkItems) j.IsSelected = true;
            UpdateJunkSelectedTotal();
        }

        private void BtnClearJunkSelection_Click(object sender, RoutedEventArgs e)
        {
            foreach (JunkItem j in _junkItems) j.IsSelected = false;
            UpdateJunkSelectedTotal();
        }

        private void UpdateJunkSelectedTotal()
        {
            long sum = _junkItems.Where(j => j.IsSelected).Sum(j => j.SizeBytes);
            TxtJunkSelectedSize.Text = "Selected: " + SizeFormatter.FormatBytes(sum);
        }

        private async void BtnCleanJunk_Click(object sender, RoutedEventArgs e)
        {
            List<JunkItem> selected = _junkItems.Where(j => j.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one cleanup item first.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool permanent = ChkPermanentJunk.IsChecked == true;
            long totalEst = selected.Sum(s => s.SizeBytes);

            MessageBoxResult confirm = MessageBox.Show(
                string.Format("Clean {0} selected items (~{1})?\n\nMode: {2}\nLocked files currently in use by running apps will be skipped safely.",
                    selected.Count,
                    SizeFormatter.FormatBytes(totalEst),
                    permanent ? "PERMANENT DELETE" : "Send to Recycle Bin"),
                "Confirm Cleanup",
                MessageBoxButton.YesNo,
                permanent ? MessageBoxImage.Warning : MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            SetBusy(true, "Cleaning selected junk & caches...");
            long totalFreed = 0;
            int totalDeleted = 0;
            int totalSkipped = 0;

            await Task.Run(() =>
            {
                foreach (JunkItem item in selected)
                {
                    CleanResult res = item.IsRecycleBin
                        ? CleanerService.EmptyRecycleBin()
                        : CleanerService.DeleteTarget(item.Path, item.ClearContentsOnly, permanent);

                    totalFreed += res.BytesFreed;
                    totalDeleted += res.FilesDeleted;
                    totalSkipped += res.FilesSkipped;
                }
            });

            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });
            List<JunkItem> refreshed = await Task.Run(() => ScannerService.ScanJunkItems(progress, CancellationToken.None));
            _junkItems = new ObservableCollection<JunkItem>(refreshed);
            LstJunk.ItemsSource = _junkItems;
            UpdateJunkSelectedTotal();
            RefreshDrives();
            UpdateKpiCards();

            string summary = string.Format("Cleanup finished: Freed {0} ({1} files removed, {2} locked/skipped).",
                SizeFormatter.FormatBytes(totalFreed), totalDeleted, totalSkipped);
            SetBusy(false, summary);
            MessageBox.Show(summary, "Cleanup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void BtnScanLargeFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string drive = CmbLargeDrive.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(drive)) return;

            ComboBoxItem selItem = CmbMinSize.SelectedItem as ComboBoxItem;
            long minMb = 100;
            if (selItem != null && selItem.Tag != null) long.TryParse(selItem.Tag.ToString(), out minMb);
            long minBytes = minMb * 1024L * 1024L;

            _cts = new CancellationTokenSource();
            SetBusy(true, "Scanning " + drive + " for large files...");
            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });

            try
            {
                _largeFiles = await Task.Run(() => ScannerService.ScanLargeFiles(drive, minBytes, progress, _cts.Token));
                LstLargeFiles.ItemsSource = _largeFiles;

                long sum = _largeFiles.Sum(f => f.SizeBytes);
                TxtLargeFileSummary.Text = string.Format("Top {0} files >= {1} MB  ({2})",
                    _largeFiles.Count, minMb, SizeFormatter.FormatBytes(sum));
                TxtStatus.Text = "Large file scan complete on " + drive;
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Large file scan error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private async void BtnDeleteLargeFile_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            LargeFileItem item = btn != null ? btn.Tag as LargeFileItem : null;
            if (item == null) return;

            if (CleanerService.IsProtectedPath(item.FullPath))
            {
                MessageBox.Show("This file is in a protected Windows path and cannot be deleted.", "Protected File", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MessageBoxResult confirm = MessageBox.Show(
                string.Format("Send this file to the Recycle Bin?\n\n{0}\nSize: {1}", item.FullPath, item.SizeFormatted),
                "Confirm Delete",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            SetBusy(true, "Recycling " + item.Name + "...");
            CleanResult res = await Task.Run(() => CleanerService.DeleteTarget(item.FullPath, false, false));

            if (!System.IO.File.Exists(item.FullPath))
            {
                _largeFiles.Remove(item);
                LstLargeFiles.ItemsSource = null;
                LstLargeFiles.ItemsSource = _largeFiles;
            }

            RefreshDrives();
            SetBusy(false, res.Message);
        }

        private async void BtnScanRegistry_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _cts = new CancellationTokenSource();
            SetBusy(true, "Scanning Windows Registry for broken Uninstall, Startup, and leftover keys...");

            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });
            try
            {
                List<RegistryLeftoverItem> found = await Task.Run(() => RegistryService.ScanLeftovers(progress, _cts.Token));
                _regItems = new ObservableCollection<RegistryLeftoverItem>(found);
                LstRegistry.ItemsSource = _regItems;
                TxtRegEmptyHint.Visibility = _regItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateRegSelectedCount();
                UpdateKpiCards();

                TxtStatus.Text = string.Format("Registry scan complete: {0} leftover/broken items found.", _regItems.Count);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Registry scan error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void RegCheckbox_Click(object sender, RoutedEventArgs e)
        {
            UpdateRegSelectedCount();
        }

        private void BtnSelectSafeReg_Click(object sender, RoutedEventArgs e)
        {
            foreach (RegistryLeftoverItem r in _regItems) r.IsSelected = (r.SafetyLevel == "Safe");
            UpdateRegSelectedCount();
        }

        private void BtnSelectAllReg_Click(object sender, RoutedEventArgs e)
        {
            foreach (RegistryLeftoverItem r in _regItems) r.IsSelected = true;
            UpdateRegSelectedCount();
        }

        private void BtnClearRegSelection_Click(object sender, RoutedEventArgs e)
        {
            foreach (RegistryLeftoverItem r in _regItems) r.IsSelected = false;
            UpdateRegSelectedCount();
        }

        private void UpdateRegSelectedCount()
        {
            int count = _regItems.Count(r => r.IsSelected);
            TxtRegSelectedCount.Text = string.Format("Selected: {0} item{1}", count, count == 1 ? "" : "s");
        }

        private void BtnOpenRegBackups_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(RegistryService.BackupDirectory);
                CleanerService.OpenInExplorer(RegistryService.BackupDirectory);
            }
            catch { }
        }

        private async void BtnBackupRegOnly_Click(object sender, RoutedEventArgs e)
        {
            List<RegistryLeftoverItem> selected = _regItems.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one registry item to back up.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true, "Exporting .reg backup...");
            string backupPath = null;
            string err = null;
            bool ok = await Task.Run(() => RegistryService.BackupItems(selected, out backupPath, out err));

            if (ok)
            {
                SetBusy(false, "Backup saved: " + backupPath);
                MessageBox.Show("Registry backup exported successfully:\n\n" + backupPath + "\n\nDouble-click this .reg file anytime to restore.",
                    "Backup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                SetBusy(false, "Backup failed: " + err);
                MessageBox.Show("Backup failed:\n" + err, "Backup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnCleanRegistry_Click(object sender, RoutedEventArgs e)
        {
            List<RegistryLeftoverItem> selected = _regItems.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one registry item first.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult confirm = MessageBox.Show(
                string.Format("Back up and remove {0} selected registry item(s)?\n\nA .reg backup file will be exported automatically to:\n{1}\n\nIf backup fails, nothing will be deleted.",
                    selected.Count, RegistryService.BackupDirectory),
                "Confirm Registry Backup & Cleanup",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            SetBusy(true, "Backing up and cleaning selected registry items...");
            string backupPath = null;
            int deleted = 0;
            int failed = 0;
            string summary = "";

            await Task.Run(() =>
            {
                RegistryService.DeleteItemsWithBackup(selected, out backupPath, out deleted, out failed, out summary);
            });

            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });
            List<RegistryLeftoverItem> refreshed = await Task.Run(() => RegistryService.ScanLeftovers(progress, CancellationToken.None));
            _regItems = new ObservableCollection<RegistryLeftoverItem>(refreshed);
            LstRegistry.ItemsSource = _regItems;
            TxtRegEmptyHint.Visibility = _regItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateRegSelectedCount();
            UpdateKpiCards();

            SetBusy(false, summary);
            MessageBox.Show(summary + "\n\nYou can double-click the backup .reg file anytime to restore.",
                "Registry Cleanup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void UpdateBaselineInfo()
        {
            SnapshotMetadata meta = StorageSnapshotService.GetBaselineMetadata();
            if (meta.Exists)
            {
                TxtBaselineInfo.Text = string.Format("Baseline: {0:yyyy-MM-dd HH:mm}  ({1:N0} files indexed)",
                    meta.CreatedAt, meta.FileCount);
            }
            else
            {
                TxtBaselineInfo.Text = "No baseline saved yet. Click 'Scan Changes' to create your first snapshot across all drives.";
            }
        }

        private void LoadChangeHistoryUI(bool selectLatest)
        {
            _changeHistory = StorageSnapshotService.LoadHistory();
            _suppressHistorySelection = true;
            CmbChangeSession.Items.Clear();

            if (_changeHistory.Count == 0)
            {
                CmbChangeSession.Items.Add("No recorded change history yet");
                CmbChangeSession.SelectedIndex = 0;
                TxtHistoryCountInfo.Text = "0 scans recorded";
                _suppressHistorySelection = false;
                return;
            }

            int totalItems = _changeHistory.Sum(s => s.Items != null ? s.Items.Count : 0);
            CmbChangeSession.Items.Add(string.Format("All Recorded History ({0} scans, {1:N0} changes)", _changeHistory.Count, totalItems));
            foreach (ChangeHistorySession s in _changeHistory)
            {
                CmbChangeSession.Items.Add(s.DisplayLabel);
            }

            TxtHistoryCountInfo.Text = string.Format("{0} scan{1} in history", _changeHistory.Count, _changeHistory.Count == 1 ? "" : "s");
            CmbChangeSession.SelectedIndex = selectLatest ? 1 : 0;
            _suppressHistorySelection = false;

            ShowSelectedHistorySession();
        }

        private void UpdateIgnoredCountUI()
        {
            List<string> ignored = StorageSnapshotService.LoadIgnoredFolders();
            BtnClearIgnoredFolders.Content = string.Format("Ignored ({0})", ignored.Count);
        }

        private void ShowSelectedHistorySession()
        {
            if (_changeHistory == null || _changeHistory.Count == 0)
            {
                _fileChanges = new List<FileChangeItem>();
                TxtAddedSummary.Text = "+0 Added (0 B)";
                TxtDeletedSummary.Text = "-0 Deleted (0 B)";
                TxtModifiedSummary.Text = "~0 Modified";
                NavBadgeChanges.Text = "0";
                ApplyChangesFilter();
                return;
            }

            int idx = CmbChangeSession.SelectedIndex;
            if (idx <= 0)
            {
                var all = new List<FileChangeItem>();
                int addCnt = 0, delCnt = 0, modCnt = 0;
                long addBytes = 0, delBytes = 0;
                foreach (ChangeHistorySession s in _changeHistory)
                {
                    addCnt += s.AddedCount;
                    delCnt += s.DeletedCount;
                    modCnt += s.ModifiedCount;
                    addBytes += s.AddedBytes;
                    delBytes += s.DeletedBytes;
                    if (s.Items != null) all.AddRange(s.Items);
                }
                _fileChanges = all;
                TxtAddedSummary.Text = string.Format("+{0:N0} Added ({1})", addCnt, SizeFormatter.FormatBytes(addBytes));
                TxtDeletedSummary.Text = string.Format("-{0:N0} Deleted ({1})", delCnt, SizeFormatter.FormatBytes(delBytes));
                TxtModifiedSummary.Text = string.Format("~{0:N0} Modified", modCnt);
                NavBadgeChanges.Text = (addCnt + delCnt + modCnt).ToString();
            }
            else if (idx - 1 < _changeHistory.Count)
            {
                ChangeHistorySession s = _changeHistory[idx - 1];
                _fileChanges = s.Items ?? new List<FileChangeItem>();
                TxtAddedSummary.Text = string.Format("+{0:N0} Added ({1})", s.AddedCount, SizeFormatter.FormatBytes(s.AddedBytes));
                TxtDeletedSummary.Text = string.Format("-{0:N0} Deleted ({1})", s.DeletedCount, SizeFormatter.FormatBytes(s.DeletedBytes));
                TxtModifiedSummary.Text = string.Format("~{0:N0} Modified", s.ModifiedCount);
                NavBadgeChanges.Text = (s.AddedCount + s.DeletedCount + s.ModifiedCount).ToString();
            }

            ApplyChangesFilter();
        }

        private void CmbChangeSession_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _suppressHistorySelection) return;
            ShowSelectedHistorySession();
        }

        private async void BtnScanChanges_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _cts = new CancellationTokenSource();
            bool advanceBaseline = ChkAutoAdvanceBaseline.IsChecked == true;
            SetBusy(true, "Scanning all drives and comparing with previous snapshot...");
            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });

            try
            {
                StorageDiffResult res = await Task.Run(() => StorageSnapshotService.ScanAndCompare(advanceBaseline, progress, _cts.Token));

                if (_cts.IsCancellationRequested)
                {
                    TxtStatus.Text = "Storage change scan cancelled.";
                    return;
                }

                if (res.BaselineCreated)
                {
                    _fileChanges = new List<FileChangeItem>();
                    LstFileChanges.ItemsSource = null;
                    TxtAddedSummary.Text = "+0 Added (0 B)";
                    TxtDeletedSummary.Text = "-0 Deleted (0 B)";
                    TxtModifiedSummary.Text = "~0 Modified";
                    NavBadgeChanges.Text = "0";
                    UpdateBaselineInfo();
                    TxtChangesEmptyHint.Text = string.Format(
                        "Initial baseline saved ({0:N0} files across all drives).\nClick 'Scan Changes' again later to see added, deleted, or modified files.",
                        res.CurrentFileCount);
                    TxtChangesEmptyHint.Visibility = Visibility.Visible;
                    TxtStatus.Text = string.Format("Initial baseline saved ({0:N0} files indexed).", res.CurrentFileCount);
                    return;
                }

                UpdateBaselineInfo();
                if (res.AddedCount > 0 || res.DeletedCount > 0 || res.ModifiedCount > 0)
                {
                    LoadChangeHistoryUI(true);
                }
                else
                {
                    _fileChanges = new List<FileChangeItem>();
                    TxtAddedSummary.Text = "+0 Added (0 B)";
                    TxtDeletedSummary.Text = "-0 Deleted (0 B)";
                    TxtModifiedSummary.Text = "~0 Modified";
                    NavBadgeChanges.Text = "0";
                    ApplyChangesFilter();
                }

                TxtBaselineInfo.Text = string.Format(
                    "Compared {0:yyyy-MM-dd HH:mm} -> {1:yyyy-MM-dd HH:mm} ({2:N0} -> {3:N0} files)",
                    res.PreviousScanTime, res.CurrentScanTime, res.PreviousFileCount, res.CurrentFileCount);

                TxtStatus.Text = string.Format(
                    "Storage changes scan complete: {0:N0} added ({1}), {2:N0} deleted ({3}), {4:N0} modified.",
                    res.AddedCount, SizeFormatter.FormatBytes(res.AddedBytes),
                    res.DeletedCount, SizeFormatter.FormatBytes(res.DeletedBytes),
                    res.ModifiedCount);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Storage change scan error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void BtnExportChangesCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_fileChanges == null || _fileChanges.Count == 0)
            {
                MessageBox.Show("No file changes are currently loaded to export.", "Nothing to Export", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                FileName = string.Format("storage_changes_{0:yyyyMMdd_HHmmss}.csv", DateTime.Now)
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    StorageSnapshotService.ExportCsv(_fileChanges, dlg.FileName);
                    TxtStatus.Text = "Exported change history to " + dlg.FileName;
                    MessageBox.Show("Exported " + _fileChanges.Count + " change record(s) to:\n" + dlg.FileName,
                        "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Export failed:\n" + ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnClearChangeHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_changeHistory == null || _changeHistory.Count == 0)
            {
                MessageBox.Show("Change history is already empty.", "History", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult r = MessageBox.Show(
                "Clear all recorded storage change history?\n\nYour current baseline snapshot will be kept.",
                "Clear Change History",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (r != MessageBoxResult.Yes) return;

            StorageSnapshotService.ClearHistory();
            LoadChangeHistoryUI(false);
            TxtStatus.Text = "Storage change history cleared.";
        }

        private async void BtnSaveBaseline_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _cts = new CancellationTokenSource();
            SetBusy(true, "Indexing all drives to save new baseline snapshot...");
            var progress = new Progress<string>(msg => { TxtStatus.Text = msg; });

            try
            {
                SnapshotMetadata meta = await Task.Run(() => StorageSnapshotService.SaveNewBaseline(progress, _cts.Token));
                if (_cts.IsCancellationRequested)
                {
                    TxtStatus.Text = "Baseline update cancelled.";
                    return;
                }

                _fileChanges = new List<FileChangeItem>();
                LstFileChanges.ItemsSource = null;
                TxtAddedSummary.Text = "+0 Added (0 B)";
                TxtDeletedSummary.Text = "-0 Deleted (0 B)";
                NavBadgeChanges.Text = "0";
                UpdateBaselineInfo();
                TxtChangesEmptyHint.Text = string.Format(
                    "New baseline saved ({0:N0} files at {1:yyyy-MM-dd HH:mm}).\nClick 'Scan Changes' later to see added or deleted files.",
                    meta.FileCount, meta.CreatedAt);
                TxtChangesEmptyHint.Visibility = Visibility.Visible;
                TxtStatus.Text = string.Format("New baseline saved ({0:N0} files indexed).", meta.FileCount);
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Baseline save error: " + ex.Message;
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void TxtChangeSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            TxtChangeSearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtChangeSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyChangesFilter();
        }

        private void CmbChangeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyChangesFilter();
        }

        private void ApplyChangesFilter()
        {
            if (_fileChanges == null) return;
            List<string> ignored = StorageSnapshotService.LoadIgnoredFolders();
            IEnumerable<FileChangeItem> filtered = _fileChanges.Where(c => !StorageSnapshotService.IsUserIgnoredPath(c.FullPath, ignored));

            int mode = CmbChangeFilter.SelectedIndex;
            if (mode == 1) filtered = filtered.Where(c => c.ChangeType == "Added");
            else if (mode == 2) filtered = filtered.Where(c => c.ChangeType == "Deleted");
            else if (mode == 3) filtered = filtered.Where(c => c.ChangeType == "Modified");

            string drive = CmbChangeDrive.SelectedItem as string;
            if (!string.IsNullOrEmpty(drive) && drive != "All Drives")
            {
                filtered = filtered.Where(c => string.Equals(c.Drive, drive, StringComparison.OrdinalIgnoreCase));
            }

            string q = (TxtChangeSearch.Text ?? "").Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(q))
            {
                filtered = filtered.Where(c =>
                    (c.Name != null && c.Name.ToLowerInvariant().Contains(q)) ||
                    (c.FullPath != null && c.FullPath.ToLowerInvariant().Contains(q)));
            }

            List<FileChangeItem> shown = filtered.Take(2000).ToList();
            LstFileChanges.ItemsSource = shown;
            if (shown.Count == 0)
            {
                TxtChangesEmptyHint.Text = _fileChanges.Count == 0
                    ? "No added or deleted files detected since the previous scan."
                    : "No matching file changes for the current filter.";
                TxtChangesEmptyHint.Visibility = Visibility.Visible;
            }
            else
            {
                TxtChangesEmptyHint.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnIgnoreChangeFolder_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            FileChangeItem item = btn != null ? btn.Tag as FileChangeItem : null;
            if (item == null || string.IsNullOrWhiteSpace(item.Directory)) return;

            MessageBoxResult r = MessageBox.Show(
                string.Format("Ignore all future changes inside this folder?\n\n{0}", item.Directory),
                "Ignore Folder",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (r != MessageBoxResult.Yes) return;

            StorageSnapshotService.AddIgnoredFolder(item.Directory);
            UpdateIgnoredCountUI();
            ApplyChangesFilter();
            TxtStatus.Text = "Ignored folder: " + item.Directory;
        }

        private void BtnClearIgnoredFolders_Click(object sender, RoutedEventArgs e)
        {
            List<string> ignored = StorageSnapshotService.LoadIgnoredFolders();
            if (ignored.Count == 0)
            {
                MessageBox.Show("No custom ignored folders are saved.", "Ignored Folders", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string preview = string.Join("\n", ignored.Take(10));
            if (ignored.Count > 10) preview += "\n...and " + (ignored.Count - 10) + " more";

            MessageBoxResult r = MessageBox.Show(
                string.Format("Clear all {0} custom ignored folder(s)?\n\n{1}", ignored.Count, preview),
                "Clear Ignored Folders",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (r != MessageBoxResult.Yes) return;

            StorageSnapshotService.ClearIgnoredFolders();
            UpdateIgnoredCountUI();
            ApplyChangesFilter();
            TxtStatus.Text = "Cleared custom ignored folders.";
        }

        private void BtnOpenChangeFolder_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            FileChangeItem item = btn != null ? btn.Tag as FileChangeItem : null;
            if (item == null) return;

            if (System.IO.File.Exists(item.FullPath))
            {
                CleanerService.OpenInExplorer(item.FullPath);
            }
            else if (!string.IsNullOrWhiteSpace(item.Directory) && System.IO.Directory.Exists(item.Directory))
            {
                CleanerService.OpenInExplorer(item.Directory);
            }
            else
            {
                MessageBox.Show("Neither the file nor its parent folder exists on disk anymore:\n" + item.FullPath,
                    "Folder Not Found", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
