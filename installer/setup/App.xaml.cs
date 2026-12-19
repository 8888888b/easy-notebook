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
                bool uninstall = InstallerEngine.IsUninstall(args);
                try
                {
                    if (uninstall)
                        InstallerEngine.RunSilentUninstall(args);
                    else
                        InstallerEngine.RunSilentInstall(args);
                    code = 0;
                }
                catch (Exception ex)
                {
                    InstallerEngine.Log("silent failed: " + ex);
                    code = 1;
                    // 自动更新的静默升级失败时，把旧版本重新拉起来，别让用户的应用凭空消失
                    if (!uninstall && args.Length > 0 && Array.IndexOf(args, "--update") >= 0)
                    {
                        try
                        {
                            var dir = InstallerEngine.FindInstalledDir() ?? InstallerEngine.DefaultInstallDir;
                            InstallerEngine.LaunchApp(dir);
                        }
                        catch { /* ignore */ }
                    }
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
