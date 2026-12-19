using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EasyNotebookSetup
{
    public partial class MainWindow : Window
    {
        private readonly bool _uninstallMode;
        private bool _busy;
        private string _targetDir;
        private Action _afterExit;

        public MainWindow(string[] args)
        {
            InitializeComponent();
            _uninstallMode = InstallerEngine.IsUninstall(args);
            Closed += (s, e) => { if (_afterExit != null) { var a = _afterExit; _afterExit = null; a(); } };
            if (_uninstallMode) ShowUninstallConfirm();
            else ShowWelcome();
        }

        // ------------------------------------------------------------ navigation

        private void ShowPage(FrameworkElement page)
        {
            WelcomePage.Visibility = page == WelcomePage ? Visibility.Visible : Visibility.Collapsed;
            ProgressPage.Visibility = page == ProgressPage ? Visibility.Visible : Visibility.Collapsed;
            DonePage.Visibility = page == DonePage ? Visibility.Visible : Visibility.Collapsed;
            UninstallPage.Visibility = page == UninstallPage ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowWelcome()
        {
            ShowPage(WelcomePage);
            PathBox.Text = InstallerEngine.DefaultInstallDir;
            ErrorText.Visibility = Visibility.Collapsed;
            DesktopChk.IsChecked = true;
            StartMenuChk.IsChecked = true;
            LaunchChk.IsChecked = true;
            UpdateSpaceHint();
        }

        private void ShowUninstallConfirm()
        {
            ShowPage(UninstallPage);
            _targetDir = InstallerEngine.FindInstalledDir();
            ErrorText2.Visibility = Visibility.Collapsed;
            if (string.IsNullOrEmpty(_targetDir))
            {
                UninstallPath.Text = "未找到安装目录（可能已卸载）";
                UninstallWhere.Text = "没有找到已安装的方寸便签";
                UninstallBtn.IsEnabled = false;
                ErrorText2.Text = "注册表中没有找到安装记录，无法执行卸载。";
                ErrorText2.Visibility = Visibility.Visible;
            }
            else
            {
                UninstallWhere.Text = "当前安装位置";
                UninstallPath.Text = _targetDir;
                RemoveDataChk.IsChecked = false;
            }
        }

        private void ShowProgress(string eyebrow, string title, string detail, string tip, bool uninstall)
        {
            ProgressEyebrow.Text = eyebrow;
            ProgressTitle.Text = title;
            ProgressDetail.Text = detail;
            ProgressTip.Text = tip;
            Bar.Value = 0;
            ProgressPercent.Text = "0%";
            ProgressBytes.Text = uninstall ? "即将开始…" : "0 MB / 0 MB";
            SetAccent(uninstall);
            ShowPage(ProgressPage);
            _busy = true;
        }

        private void SetAccent(bool danger)
        {
            ProgressEyebrow.Foreground = (Brush)FindResource(danger ? "Danger" : "Accent");
        }

        private void ShowDone(string title, string detail, string path, bool allowLaunch, string hint)
        {
            DoneTitle.Text = title;
            DoneDetail.Text = detail;
            DonePath.Text = path ?? "";
            DonePath.Visibility = string.IsNullOrEmpty(path) ? Visibility.Collapsed : Visibility.Visible;
            LaunchBtn.Visibility = allowLaunch ? Visibility.Visible : Visibility.Collapsed;
            FinishBtn.Content = "完成";
            DoneHint.Text = hint;
            ShowPage(DonePage);
            _busy = false;
        }

        // ------------------------------------------------------------ window chrome

        private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_busy || e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            Close();
        }

        // ------------------------------------------------------------ install flow

        private void OnBrowseClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var owner = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            string initial = PathBox.Text;
            try { initial = Directory.Exists(initial) ? initial : Path.GetDirectoryName(initial); } catch { initial = null; }
            string picked = FolderPicker.Pick(owner, "选择安装位置", initial);
            if (!string.IsNullOrEmpty(picked)) PathBox.Text = picked;
        }

        private void UpdateSpaceHint()
        {
            try
            {
                double needMb = Math.Max(1, Math.Ceiling(GetPayloadSize() / 1048576.0));
                string text = "需要约 " + needMb.ToString("0") + " MB 空间";
                string dir = PathBox.Text.Trim();
                string root = null;
                try
                {
                    if (!string.IsNullOrEmpty(dir)) root = Path.GetPathRoot(Path.GetFullPath(dir));
                }
                catch { root = null; }
                if (string.IsNullOrEmpty(root)) root = Path.GetPathRoot(InstallerEngine.DefaultInstallDir);
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                    text += "，" + root.TrimEnd('\\') + " 当前可用 " + (drive.AvailableFreeSpace / 1073741824.0).ToString("0.0") + " GB。";
                SpaceHint.Text = text;
            }
            catch
            {
                SpaceHint.Text = "安装需要约 190 MB 可用空间。";
            }
        }

        private static double _payloadSize = -1;

        private static double GetPayloadSize()
        {
            if (_payloadSize >= 0) return _payloadSize;
            try
            {
                using (var s = typeof(InstallerEngine).Assembly.GetManifestResourceStream("payload.zip"))
                using (var zip = new System.IO.Compression.ZipArchive(s, System.IO.Compression.ZipArchiveMode.Read, false))
                {
                    double sum = 0;
                    foreach (var e in zip.Entries) if (!string.IsNullOrEmpty(e.Name)) sum += e.Length;
                    _payloadSize = sum;
                }
            }
            catch { _payloadSize = 190 * 1048576; }
            return _payloadSize;
        }

        private static string NormalizeDir(string input)
        {
            string dir = (input ?? "").Trim().Trim('"');
            if (dir.Length == 0) return null;
            string full = Path.GetFullPath(dir);
            string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmed.Length == 0 || Path.GetPathRoot(full).TrimEnd('\\') == trimmed) return null;
            return trimmed;
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            ErrorText.Visibility = Visibility.Collapsed;
            string dir;
            try { dir = NormalizeDir(PathBox.Text); }
            catch (Exception) { dir = null; }
            if (dir == null)
            {
                ShowError("请选择一个有效的安装文件夹，不能直接安装到磁盘根目录。");
                return;
            }

            if (InstallerEngine.IsAppRunning())
            {
                var r = MessageBox.Show(this,
                    "检测到方寸便签正在运行。安装前需要先退出，是否关闭它并继续安装？",
                    "方寸便签 安装程序", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r != MessageBoxResult.OK) return;
            }

            var opts = new InstallOptions
            {
                Dir = dir,
                DesktopShortcut = DesktopChk.IsChecked == true,
                StartMenuShortcut = StartMenuChk.IsChecked == true,
                LaunchAfter = LaunchChk.IsChecked == true,
            };

            ShowProgress("正在安装  ·  INSTALLING", "正在写入文件", "正在准备安装目录…",
                "请保持窗口开启直到安装完成。安装完成后可在 Windows「设置 → 应用」中卸载方寸便签。", false);

            InstallerEngine.Log("install start dir=" + dir);
            Task.Run(() =>
            {
                Exception error = null;
                try { InstallerEngine.Install(opts, p => Dispatcher.BeginInvoke((Action)(() => ApplyProgress(p)))); }
                catch (Exception ex) { error = ex; }
                Dispatcher.BeginInvoke((Action)(() => OnInstallFinished(opts, error)));
            });
        }

        private void ApplyProgress(ProgressInfo p)
        {
            if (ProgressPage.Visibility != Visibility.Visible) return;
            switch (p.Phase)
            {
                case "prepare":
                    ProgressTitle.Text = "正在准备安装";
                    break;
                case "extract":
                    ProgressTitle.Text = "正在写入文件";
                    break;
                case "shortcut":
                    ProgressTitle.Text = "正在创建快捷方式";
                    break;
                case "registry":
                    ProgressTitle.Text = "正在写入卸载信息";
                    break;
                case "done":
                    ProgressTitle.Text = "正在完成";
                    break;
            }
            if (!string.IsNullOrEmpty(p.Message)) ProgressDetail.Text = p.Message;
            Bar.Value = p.Percent;
            ProgressPercent.Text = ((int)Math.Round(p.Percent)) + "%";
            if (_uninstallMode)
            {
                int step = (int)Math.Min(p.Total, p.Done + 1);
                ProgressBytes.Text = "第 " + step + " / " + (int)p.Total + " 步";
            }
            else
            {
                ProgressBytes.Text = (p.Done / 1048576.0).ToString("0.0") + " MB / " + (p.Total / 1048576.0).ToString("0.0") + " MB";
            }
            if (p.Phase == "done")
            {
                ProgressPercent.Text = "100%";
                Bar.Value = 100;
            }
        }

        private void OnInstallFinished(InstallOptions opts, Exception error)
        {
            if (error != null)
            {
                InstallerEngine.Log("install failed: " + error);
                _busy = false;
                ShowPage(WelcomePage);
                UpdateSpaceHint();
                ShowError("安装失败：" + error.Message + "（详情见 " + InstallerEngine.LogPath + "）");
                return;
            }

            InstallerEngine.Log("install ok dir=" + opts.Dir);
            _targetDir = opts.Dir;
            string detail = "方寸便签 " + InstallerEngine.Version + " 已安装完成，可以从桌面或开始菜单随时启动。";
            if (opts.LaunchAfter)
            {
                if (LaunchApp(opts.Dir))
                {
                    detail = "方寸便签 " + InstallerEngine.Version + " 已安装完成，并已为你启动。";
                }
            }
            ShowDone("安装完成", detail, opts.Dir, true, "感谢选择方寸便签");
        }

        private bool LaunchApp(string dir)
        {
            try
            {
                string exe = Path.Combine(dir, InstallerEngine.ExeName);
                if (!File.Exists(exe)) return false;
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                InstallerEngine.Log("launch failed: " + ex.Message);
                return false;
            }
        }

        private void OnLaunchClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_targetDir)) return;
            LaunchApp(_targetDir);
            Close();
        }

        // ------------------------------------------------------------ uninstall flow

        private void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy || string.IsNullOrEmpty(_targetDir)) return;
            if (InstallerEngine.IsAppRunning())
            {
                var r = MessageBox.Show(this,
                    "检测到方寸便签正在运行。卸载前需要先退出，是否关闭它并继续？",
                    "卸载方寸便签", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r != MessageBoxResult.OK) return;
            }

            bool removeData = RemoveDataChk.IsChecked == true;
            string dir = _targetDir;
            ShowProgress("正在卸载  ·  UNINSTALLING", "正在移除方寸便签", "正在关闭方寸便签…",
                "请保持窗口开启直到卸载完成。程序文件删除后，卸载程序会在窗口关闭时自动清理自身。", true);

            InstallerEngine.Log("uninstall start dir=" + dir + " removeData=" + removeData);
            Task.Run(() =>
            {
                Exception error = null;
                Action afterExit = null;
                try { afterExit = InstallerEngine.Uninstall(dir, removeData, p => Dispatcher.BeginInvoke((Action)(() => ApplyProgress(p)))); }
                catch (Exception ex) { error = ex; }
                Dispatcher.BeginInvoke((Action)(() => OnUninstallFinished(dir, removeData, afterExit, error)));
            });
        }

        private void OnUninstallFinished(string dir, bool removeData, Action afterExit, Exception error)
        {
            if (error != null)
            {
                InstallerEngine.Log("uninstall failed: " + error);
                _busy = false;
                ShowPage(UninstallPage);
                ErrorText2.Text = "卸载失败：" + error.Message;
                ErrorText2.Visibility = Visibility.Visible;
                return;
            }
            _afterExit = afterExit;
            _targetDir = dir;
            InstallerEngine.Log("uninstall ok dir=" + dir);
            string detail = removeData
                ? "方寸便签已从本机移除，便签、待办与设置数据也已一并删除。"
                : "方寸便签已从本机移除，便签与设置数据保留在 %APPDATA%\\EasyNotebook。";
            ShowDone("卸载完成", detail, dir, false, "感谢使用，期待再次相见");
        }
    }
}
