using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace AppStorageInspectorSetup
{
    public partial class InstallerWindow : Window
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_CAPTION_COLOR = 35;

        private bool _isUninstallMode = false;
        private bool _allUsersAuto = false;

        public InstallerWindow()
        {
            InitializeComponent();
            this.SourceInitialized += OnSourceInitialized;
            ParseArgs();
            if (!_isUninstallMode)
            {
                UpdateInstallPath();
            }
            this.Loaded += OnWindowLoaded;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                int caption = 0x00140E0B;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            }
            catch { }
        }

        private void ParseArgs()
        {
            foreach (string arg in InstallerApp.StartupArgs)
            {
                if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    _isUninstallMode = true;
                }
                else if (arg.Equals("--auto-allusers", StringComparison.OrdinalIgnoreCase))
                {
                    _allUsersAuto = true;
                }
            }

            if (_isUninstallMode)
            {
                TxtTitle.Text = "Uninstall App Storage Inspector";
                TxtSubtitle.Text = "Remove application, shortcuts, and registry registration";
                PanelOptions.Visibility = Visibility.Collapsed;
                PanelProgress.Visibility = Visibility.Visible;
                TxtProgressHeading.Text = "Ready to Uninstall";
                TxtProgressDetail.Text = "Click 'Uninstall' to remove App Storage Inspector & Cleaner from your computer.";
                ProgInstall.Value = 0;
                BtnInstall.Content = "Uninstall";
            }
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (_allUsersAuto && !_isUninstallMode && IsAdmin())
            {
                RadAllUsers.IsChecked = true;
                UpdateInstallPath();
                await RunInstallAsync();
            }
        }

        private static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private void Scope_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) UpdateInstallPath();
        }

        private void UpdateInstallPath()
        {
            if (RadAllUsers.IsChecked == true)
            {
                TxtInstallDir.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "App Storage Inspector");
            }
            else
            {
                TxtInstallDir.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "App Storage Inspector");
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private async void BtnInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_isUninstallMode)
            {
                await RunUninstallAsync();
                return;
            }

            bool allUsers = RadAllUsers.IsChecked == true;
            if (allUsers && !IsAdmin())
            {
                try
                {
                    var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--auto-allusers");
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    this.Close();
                    return;
                }
                catch
                {
                    MessageBox.Show("Administrator permission was declined. You can switch to 'Install for Me Only' instead.",
                        "Elevation Required", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }

            await RunInstallAsync();
        }

        private async Task RunInstallAsync()
        {
            string targetDir = TxtInstallDir.Text.Trim();
            bool allUsers = RadAllUsers.IsChecked == true;
            bool createDesktop = ChkDesktop.IsChecked == true;
            bool createStart = ChkStartMenu.IsChecked == true;
            bool launchAfter = ChkLaunchAfter.IsChecked == true;

            PanelOptions.Visibility = Visibility.Collapsed;
            PanelProgress.Visibility = Visibility.Visible;
            BtnInstall.IsEnabled = false;
            BtnCancel.IsEnabled = false;

            try
            {
                ProgInstall.Value = 25;
                TxtProgressDetail.Text = "Creating folder " + targetDir + "...";

                string exePath = Path.Combine(targetDir, "AppStorageInspector.exe");
                string uninstPath = Path.Combine(targetDir, "Uninstall.exe");

                await Task.Run(() =>
                {
                    Directory.CreateDirectory(targetDir);

                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppStorageInspector.exe"))
                    {
                        if (s == null) throw new Exception("Embedded application payload not found.");
                        using (FileStream fs = File.Create(exePath))
                        {
                            s.CopyTo(fs);
                        }
                    }

                    string selfExe = Assembly.GetExecutingAssembly().Location;
                    if (!selfExe.Equals(uninstPath, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(selfExe, uninstPath, true);
                    }
                });

                ProgInstall.Value = 65;
                TxtProgressDetail.Text = "Creating shortcuts and registering in Windows Apps...";

                await Task.Run(() =>
                {
                    if (createDesktop)
                    {
                        string desk = allUsers
                            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
                            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        CreateShortcut(Path.Combine(desk, "App Storage Inspector.lnk"), exePath, targetDir);
                    }

                    if (createStart)
                    {
                        string start = allUsers
                            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
                            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                        CreateShortcut(Path.Combine(start, "App Storage Inspector.lnk"), exePath, targetDir);
                    }

                    RegistryKey root = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
                    using (RegistryKey key = root.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AppStorageInspector"))
                    {
                        if (key != null)
                        {
                            key.SetValue("DisplayName", "App Storage Inspector & Cleaner");
                            key.SetValue("Publisher", "Shekhar");
                            key.SetValue("DisplayVersion", "1.0.0");
                            key.SetValue("DisplayIcon", exePath + ",0");
                            key.SetValue("InstallLocation", targetDir);
                            key.SetValue("UninstallString", string.Format("\"{0}\" --uninstall", uninstPath));
                            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                            long kb = new FileInfo(exePath).Length / 1024;
                            key.SetValue("EstimatedSize", (int)Math.Max(150, kb), RegistryValueKind.DWord);
                        }
                    }
                });

                ProgInstall.Value = 100;
                TxtProgressHeading.Text = "Installation Complete!";
                TxtProgressDetail.Text = "Installed to:\n" + targetDir;

                if (launchAfter)
                {
                    try
                    {
                        var psi = new ProcessStartInfo(exePath);
                        psi.UseShellExecute = true;
                        Process.Start(psi);
                    }
                    catch { }
                }

                MessageBox.Show("App Storage Inspector & Cleaner has been installed successfully!", "Setup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Installation failed:\n\n" + ex.Message, "Setup Error", MessageBoxButton.OK, MessageBoxImage.Error);
                PanelProgress.Visibility = Visibility.Collapsed;
                PanelOptions.Visibility = Visibility.Visible;
                BtnInstall.IsEnabled = true;
                BtnCancel.IsEnabled = true;
            }
        }

        private async Task RunUninstallAsync()
        {
            string selfExe = Assembly.GetExecutingAssembly().Location;
            string installDir = Path.GetDirectoryName(selfExe);
            bool needsAdmin = installDir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase);

            if (needsAdmin && !IsAdmin())
            {
                try
                {
                    var psi = new ProcessStartInfo(selfExe, "--uninstall");
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    this.Close();
                    return;
                }
                catch
                {
                    MessageBox.Show("Administrator permission is required to uninstall from Program Files.", "Uninstall", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            BtnInstall.IsEnabled = false;
            BtnCancel.IsEnabled = false;
            ProgInstall.Value = 35;
            TxtProgressHeading.Text = "Uninstalling...";
            TxtProgressDetail.Text = "Removing shortcuts and Windows registry entry...";

            try
            {
                await Task.Run(() =>
                {
                    string[] shortcuts = new string[]
                    {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "App Storage Inspector.lnk"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "App Storage Inspector.lnk"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "App Storage Inspector.lnk"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "App Storage Inspector.lnk")
                    };
                    foreach (string s in shortcuts)
                    {
                        try { if (File.Exists(s)) File.Delete(s); } catch { }
                    }

                    try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AppStorageInspector", false); } catch { }
                    try { Registry.CurrentUser.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AppStorageInspector", false); } catch { }

                    string mainExe = Path.Combine(installDir, "AppStorageInspector.exe");
                    try { if (File.Exists(mainExe)) File.Delete(mainExe); } catch { }
                });

                ProgInstall.Value = 100;
                TxtProgressHeading.Text = "Uninstalled";
                TxtProgressDetail.Text = "App Storage Inspector & Cleaner has been removed.";

                MessageBox.Show("App Storage Inspector & Cleaner was uninstalled.", "Uninstall Complete", MessageBoxButton.OK, MessageBoxImage.Information);

                // Schedule cleanup of running Uninstall.exe and folder after user dismisses dialog and process exits
                var psiClean = new ProcessStartInfo("cmd.exe",
                    string.Format("/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{0}\"", installDir));
                psiClean.CreateNoWindow = true;
                psiClean.UseShellExecute = false;
                Process.Start(psiClean);

                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Uninstall error:\n" + ex.Message, "Uninstall Error", MessageBoxButton.OK, MessageBoxImage.Error);
                BtnInstall.IsEnabled = true;
                BtnCancel.IsEnabled = true;
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workingDir)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = targetPath;
                shortcut.WorkingDirectory = workingDir;
                shortcut.IconLocation = targetPath + ",0";
                shortcut.Description = "App Storage Inspector & Cleaner by Shekhar";
                shortcut.Save();
            }
            catch { }
        }
    }
}
