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
        private const string WelcomeDescText = "选好安装位置，点击「立即安装」即可完成，全程无需联网。安装只写入当前用户目录，不需要管理员权限。";

        private readonly bool _uninstallMode;
        private bool _busy;
        private bool _loadingPath;
        private string _targetDir;
        private Action _afterExit;
        private string _installedDir;

        public MainWindow(string[] args)
        {
            InitializeComponent();
            _uninstallMode = InstallerEngine.IsUninstall(args);
            BrandVersion.Text = "EasyNotebook · " + InstallerEngine.Version;
            ProgressFooter.Text = "方寸便签 安装程序 · " + InstallerEngine.Version;
            PathBox.TextChanged += (_, _) =>
            {
                if (!_loadingPath) ValidatePath(true);
            };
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

        private void ShowWelcome(string preferredDir = null)
        {
            ShowPage(WelcomePage);
            WelcomePage.IsEnabled = true;
            ErrorText.Visibility = Visibility.Collapsed;

            _installedDir = InstallerEngine.FindInstalledDir();
            var installedVersion = InstallerEngine.GetInstalledVersion();
            bool upgrading = !string.IsNullOrEmpty(_installedDir) && File.Exists(Path.Combine(_installedDir, InstallerEngine.ExeName));

            string target = preferredDir;
            if (string.IsNullOrEmpty(target))
                target = upgrading ? _installedDir : InstallerEngine.DefaultInstallDir;

            _loadingPath = true;
            PathBox.Text = target;
            _loadingPath = false;

            if (upgrading)
            {
                WelcomeEyebrow.Text = "升级 / 修复  ·  UPGRADE";
                WelcomeTitle.Text = "升级方寸便签";
                var cur = string.IsNullOrEmpty(installedVersion) ? "旧版本" : "v" + installedVersion;
                if (string.Equals(installedVersion, InstallerEngine.Version, StringComparison.OrdinalIgnoreCase))
                {
                    WelcomeDesc.Text = $"本机已安装 {cur}，将重新写入程序文件进行修复；便签、待办与设置不会受影响。";
                    InstallBtn.Content = "重新安装";
                }
                else
                {
                    WelcomeDesc.Text = $"本机已安装 {cur}，将升级到 v{InstallerEngine.Version}；便签、待办与设置都会保留。";
                    InstallBtn.Content = "立即升级";
                }

                // 沿用当前的快捷方式偏好，不擅自把取消过的又装回来
                DesktopChk.IsChecked = InstallerEngine.HasDesktopShortcut;
                StartMenuChk.IsChecked = InstallerEngine.HasStartMenuShortcut;
            }
            else
            {
                WelcomeEyebrow.Text = "安装向导  ·  SETUP";
                WelcomeTitle.Text = "准备安装方寸便签";
                WelcomeDesc.Text = WelcomeDescText;
                InstallBtn.Content = "立即安装";
                DesktopChk.IsChecked = true;
                StartMenuChk.IsChecked = true;
            }

            LaunchChk.IsChecked = true;
            // 高级选项：升级时沿用当前是否已开启开机自启；临时文件清理默认勾选
            AutoStartChk.IsChecked = InstallerEngine.HasStartupEntry();
            CleanCacheChk.IsChecked = true;
            AdvancedPanel.Visibility = Visibility.Collapsed;
            AdvancedToggle.Content = "高级选项 ▾";
            ValidatePath(false);
        }

        private void OnAdvancedToggleClick(object sender, RoutedEventArgs e)
        {
            bool show = AdvancedPanel.Visibility != Visibility.Visible;
            AdvancedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            AdvancedToggle.Content = show ? "高级选项 ▴" : "高级选项 ▾";
        }

        private void OnViewLogClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (File.Exists(InstallerEngine.LogPath))
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", "\"" + InstallerEngine.LogPath + "\"") { UseShellExecute = true });
                }
                else
                {
                    MessageBox.Show(this, "还没有生成安装日志。", "方寸便签 安装程序", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch { /* 打不开日志不影响使用 */ }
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
                var version = InstallerEngine.GetInstalledVersion();
                UninstallWhere.Text = string.IsNullOrEmpty(version) ? "当前安装位置" : "当前安装位置 · 已安装 v" + version;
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
            WelcomePage.IsEnabled = false;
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

        private void ValidatePath(bool showError)
        {
            string normalized;
            string error = InstallerEngine.ValidateInstallDir(PathBox.Text, out normalized);
            if (error == null)
            {
                string spaceError = InstallerEngine.CheckFreeSpace(normalized);
                if (spaceError != null) error = spaceError;
            }

            if (error != null)
            {
                InstallBtn.IsEnabled = false;
                SpaceHint.Text = "请输入或选择一个可用的安装文件夹。";
                if (showError) ShowError(error);
                else ErrorText.Visibility = Visibility.Collapsed;
                return;
            }

            ErrorText.Visibility = Visibility.Collapsed;
            InstallBtn.IsEnabled = !_busy;
            SpaceHint.Text = BuildSpaceHint(normalized);
        }

        private static string BuildSpaceHint(string dir)
        {
            double needMb = Math.Max(1, Math.Ceiling(InstallerEngine.PayloadSizeBytes / 1048576.0));
            string text = "需要约 " + needMb.ToString("0") + " MB 空间";
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(dir));
                if (!string.IsNullOrEmpty(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        text += "，" + root.TrimEnd('\\') + " 当前可用 " + (drive.AvailableFreeSpace / 1073741824.0).ToString("0.0") + " GB。";
                }
            }
            catch { /* ignore */ }
            return text;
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
            string invalid = InstallerEngine.ValidateInstallDir(PathBox.Text, out dir);
            if (invalid != null)
            {
                ShowError(invalid);
                return;
            }

            string spaceError = InstallerEngine.CheckFreeSpace(dir);
            if (spaceError != null)
            {
                ShowError(spaceError);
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
                AutoStart = AutoStartChk.IsChecked == true,
                CleanCache = CleanCacheChk.IsChecked == true,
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
                case "verify":
                    ProgressTitle.Text = "正在校验安装包";
                    break;
                case "extract":
                    ProgressTitle.Text = "正在写入文件";
                    break;
                case "cleanup":
                    ProgressTitle.Text = "正在清理旧版本文件";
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
                ShowWelcome(opts.Dir);
                ShowError("安装失败：" + error.Message + (error.Message.Contains(InstallerEngine.LogPath) ? "" : "（详情见 " + InstallerEngine.LogPath + "）"));
                return;
            }

            InstallerEngine.Log("install ok dir=" + opts.Dir);
            _targetDir = opts.Dir;
            string detail = "方寸便签 " + InstallerEngine.Version + " 已安装完成，可以从桌面或开始菜单随时启动。";
            string extra = opts.AutoStart == true ? " 已设置为开机自动启动。" : "";
            if (opts.LaunchAfter)
            {
                if (LaunchApp(opts.Dir))
                {
                    detail = "方寸便签 " + InstallerEngine.Version + " 已安装完成，并已为你启动。" + extra;
                }
            }
            else
            {
                detail += extra;
            }
            ShowDone("安装完成", detail, opts.Dir, true, "感谢选择方寸便签");
        }

        private bool LaunchApp(string dir)
        {
            if (InstallerEngine.LaunchApp(dir)) return true;
            InstallerEngine.Log("launch failed for " + dir);
            return false;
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
