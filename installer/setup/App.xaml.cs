using System;
using System.Windows;

namespace EasyNotebookSetup
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var args = e.Args ?? new string[0];

            if (InstallerEngine.IsSilent(args))
            {
                int code;
                try
                {
                    if (InstallerEngine.IsUninstall(args))
                        InstallerEngine.RunSilentUninstall(args);
                    else
                        InstallerEngine.RunSilentInstall(args);
                    code = 0;
                }
                catch (Exception ex)
                {
                    InstallerEngine.Log("silent failed: " + ex);
                    code = 1;
                }
                Shutdown(code);
                return;
            }

            var window = new MainWindow(args);
            MainWindow = window;
            window.Show();
        }
    }
}
