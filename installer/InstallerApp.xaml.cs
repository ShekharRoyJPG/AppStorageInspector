using System;
using System.Windows;

namespace AppStorageInspectorSetup
{
    public partial class InstallerApp : Application
    {
        public static string[] StartupArgs = new string[0];

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupArgs = e.Args ?? new string[0];
            base.OnStartup(e);
        }
    }
}
