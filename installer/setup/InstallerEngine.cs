using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace EasyNotebookSetup
{
    public class InstallOptions
    {
        public string Dir;
        public bool DesktopShortcut = true;
        public bool StartMenuShortcut = true;
        public bool LaunchAfter = true;
        public bool RemoveData = false;
        public bool UpdateMode = false;
        public int WaitPid = 0;
        /// <summary>开机自动启动：true 开启、false 关闭、null 表示沿用现状（静默升级默认）。</summary>
        public bool? AutoStart = null;
        /// <summary>安装时顺手清理旧版本更新缓存与遗留临时文件。</summary>
        public bool CleanCache = true;
    }

    public class ProgressInfo
    {
        public string Phase;
        public string Message;
        public long Done;
        public long Total;
        public double Percent { get { return Total > 0 ? Math.Min(100.0, Done * 100.0 / Total) : 0; } }
    }

    public static class InstallerEngine
    {
        /// <summary>版本号来自程序集（由 build_setup.py 通过 -p:SetupVersion 注入），不再手写常量。</summary>
        public static readonly string Version = ReadVersion();

        public const string DisplayName = "方寸便签";
        public const string FullName = "方寸便签 EasyNotebook";
        public const string ExeName = "EasyNotebook.exe";
        public const string UninsName = "unins.exe";
        public const string Publisher = "方寸便签";
        public const string RepoUrl = "https://github.com/8888888b/easy-notebook";
        public const string AppRegKey = @"Software\EasyNotebook";
        public const string ArpRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EasyNotebook";

        public static string LocalProgramsDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"); }
        }

        public static string DefaultInstallDir
        {
            get { return Path.Combine(LocalProgramsDir, "EasyNotebook"); }
        }

        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyNotebook"); }
        }

        public static string DesktopDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); }
        }

        public static string ProgramsDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.Programs); }
        }

        private static string MenuFolder { get { return Path.Combine(ProgramsDir, DisplayName); } }
        private static string DesktopLnk { get { return Path.Combine(DesktopDir, DisplayName + ".lnk"); } }
        private static string StartMenuLnk { get { return Path.Combine(MenuFolder, DisplayName + ".lnk"); } }
        private static string UninstallLnk { get { return Path.Combine(MenuFolder, "卸载" + DisplayName + ".lnk"); } }

        public static bool HasDesktopShortcut { get { return File.Exists(DesktopLnk); } }
        public static bool HasStartMenuShortcut { get { return File.Exists(StartMenuLnk) || File.Exists(UninstallLnk); } }

        public static string LogPath
        {
            get { return Path.Combine(Path.GetTempPath(), "EasyNotebookSetup.log"); }
        }

        private static string ReadVersion()
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null) return string.Format("{0}.{1}.{2}", v.Major, v.Minor, Math.Max(0, v.Build));
            }
            catch { }
            return "0.0.0";
        }

        public static void Log(string text)
        {
            try
            {
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + Environment.NewLine);
            }
            catch { }
        }

        // ------------------------------------------------------------------ 参数

        public static bool IsSilent(string[] args)
        {
            return args.Any(a => a == "--silent" || a == "-s" || a.Equals("/S", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsUninstall(string[] args)
        {
            if (args.Any(a => a == "--uninstall" || a == "/uninstall" || a == "-uninstall"))
                return true;
            try
            {
                var name = Path.GetFileNameWithoutExtension(Assembly.GetEntryAssembly().Location) ?? "";
                return name.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        public static string ArgValue(string[] args, string prefix)
        {
            foreach (var a in args)
            {
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return a.Substring(prefix.Length).Trim().Trim('"');
            }
            return null;
        }

        public static int ArgInt(string[] args, string prefix, int fallback)
        {
            int value;
            return int.TryParse(ArgValue(args, prefix), out value) ? value : fallback;
        }

        // ------------------------------------------------------------------ 路径与状态

        public static string GetRegistryInstallDir()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppRegKey))
                {
                    var v = k == null ? null : k.GetValue("InstallDir") as string;
                    if (!string.IsNullOrWhiteSpace(v)) return v;
                }
            }
            catch { }
            return null;
        }

        public static string GetInstalledVersion()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppRegKey))
                {
                    return k == null ? null : k.GetValue("Version") as string;
                }
            }
            catch { return null; }
        }

        public static string FindInstalledDir()
        {
            var reg = GetRegistryInstallDir();
            if (!string.IsNullOrEmpty(reg) && Directory.Exists(reg) && File.Exists(Path.Combine(reg, ExeName)))
                return Path.GetFullPath(reg).TrimEnd(Path.DirectorySeparatorChar);

            try
            {
                var self = Path.GetDirectoryName(Assembly.GetEntryAssembly().Location);
                if (!string.IsNullOrEmpty(self) && File.Exists(Path.Combine(self, ExeName)))
                    return Path.GetFullPath(self).TrimEnd(Path.DirectorySeparatorChar);
            }
            catch { }

            var def = DefaultInstallDir;
            if (File.Exists(Path.Combine(def, ExeName)))
                return def;
            return null;
        }

        public static bool IsAppRunning()
        {
            return Process.GetProcessesByName("EasyNotebook").Length > 0;
        }

        public static void KillApp()
        {
            foreach (var p in Process.GetProcessesByName("EasyNotebook"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(4000);
                }
                catch { }
            }
            Thread.Sleep(350);
        }

        public static void WaitForProcessExit(int pid, int timeoutMs)
        {
            if (pid <= 0) return;
            try
            {
                var p = Process.GetProcessById(pid);
                if (!p.WaitForExit(timeoutMs))
                {
                    Log("wait pid " + pid + " timeout, will terminate");
                }
                else
                {
                    Log("pid " + pid + " exited");
                }
            }
            catch (ArgumentException)
            {
                // 进程已经不存在，最好不过
            }
            catch (Exception ex)
            {
                Log("wait pid failed: " + ex.Message);
            }
            Thread.Sleep(250);
        }

        private static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try
            {
                return string.Equals(
                    Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool IsUnder(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            try
            {
                var d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var p = Path.GetFullPath(path);
                return p.StartsWith(d, StringComparison.OrdinalIgnoreCase) || string.Equals(p.TrimEnd(Path.DirectorySeparatorChar), d.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool IsDriveRoot(string full)
        {
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return false;
            return string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> ForbiddenDirs()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.System);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            yield return LocalProgramsDir;
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyNotebook");
            yield return DataDir;
        }

        /// <summary>
        /// 校验并规范化安装目录。返回 null 表示可用，否则返回给用户看的错误说明。
        /// </summary>
        public static string ValidateInstallDir(string input, out string normalized)
        {
            normalized = null;
            var raw = (input ?? string.Empty).Trim().Trim('"').Trim();
            if (raw.Length == 0) return "请选择安装位置。";

            string full;
            try { full = Path.GetFullPath(raw); }
            catch { return "安装路径格式不正确，请重新选择。"; }
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length < 3) return "不能直接安装到磁盘根目录，请选择一个文件夹。";
            if (IsDriveRoot(full)) return "不能直接安装到磁盘根目录，请选择一个文件夹。";

            try
            {
                var root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root) || !new DriveInfo(root).IsReady)
                    return "找不到磁盘 " + root + "，请换一个位置。";
            }
            catch { return "找不到目标磁盘，请换一个位置。"; }

            foreach (var bad in ForbiddenDirs())
            {
                if (string.IsNullOrEmpty(bad)) continue;
                if (SamePath(full, bad))
                    return "不能安装到系统或用户目录本身（" + bad + "），请在其下新建一个子文件夹。";
            }

            // 系统目录与程序目录下面一律不允许，避免权限问题或误装
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (IsUnder(full, windowsDir) || IsUnder(full, pf) || IsUnder(full, pf86) || IsUnder(full, programData))
                return "不能安装到系统目录（Windows / Program Files / ProgramData）里，请换一个位置。";
            if (SamePath(full, DataDir) || IsUnder(full, DataDir))
                return "不能安装到便签数据目录里，请换一个位置。";

            if (Directory.Exists(full))
            {
                bool looksLikeOurs = File.Exists(Path.Combine(full, ExeName)) || File.Exists(Path.Combine(full, UninsName));
                if (!looksLikeOurs)
                {
                    bool hasEntries;
                    try { hasEntries = Directory.EnumerateFileSystemEntries(full).Any(); }
                    catch { return "无法读取该文件夹，请换一个位置。"; }
                    if (hasEntries) return "这个文件夹里已经有其他文件，请换一个空文件夹或新建子文件夹。";
                }
            }

            normalized = full;
            return null;
        }

        /// <summary>卸载时只允许删除明确属于本程序的目录，避免误删用户目录。</summary>
        private static bool IsSafeUninstallDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            string full;
            try { full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return false; }
            if (full.Length < 3 || IsDriveRoot(full)) return false;

            foreach (var bad in ForbiddenDirs())
            {
                if (string.IsNullOrEmpty(bad)) continue;
                if (SamePath(full, bad)) return false;
            }

            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (IsUnder(full, windowsDir) || IsUnder(full, pf) || IsUnder(full, pf86) || IsUnder(full, programData)) return false;
            if (SamePath(full, DataDir) || IsUnder(full, DataDir)) return false;

            if (!Directory.Exists(full)) return false;
            // 目录里必须有我们的程序，或者是注册表记录的安装目录
            bool hasOurs = File.Exists(Path.Combine(full, ExeName)) || File.Exists(Path.Combine(full, UninsName));
            var reg = GetRegistryInstallDir();
            return hasOurs || SamePath(full, reg);
        }

        private static bool IsOwnedInstallDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            if (File.Exists(Path.Combine(dir, ExeName)) || File.Exists(Path.Combine(dir, UninsName))) return true;
            return SamePath(dir, GetRegistryInstallDir());
        }

        // ------------------------------------------------------------------ 载荷大小

        private static long _payloadBytes = -1;

        private static long ReadPayloadBytes()
        {
            try
            {
                foreach (var a in Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
                {
                    var meta = (AssemblyMetadataAttribute)a;
                    if (meta.Key == "PayloadBytes")
                    {
                        long value;
                        if (long.TryParse(meta.Value, out value) && value > 0) return value;
                    }
                }
            }
            catch { }
            return 0;
        }

        private static string ReadPayloadSha256()
        {
            try
            {
                foreach (var a in Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
                {
                    var meta = (AssemblyMetadataAttribute)a;
                    if (meta.Key == "PayloadSha256" && !string.IsNullOrWhiteSpace(meta.Value)) return meta.Value.Trim().ToLowerInvariant();
                }
            }
            catch { }
            return null;
        }

        /// <summary>载荷 SHA-256（由 build_setup.py 注入；开发构建可能为空，为空时跳过校验）。</summary>
        public static string PayloadSha256 { get { return ReadPayloadSha256(); } }

        /// <summary>载荷解压后的总字节数（含卸载器）；数值由 build_setup.py 以程序集元数据注入。</summary>
        public static long PayloadSizeBytes
        {
            get
            {
                if (_payloadBytes >= 0) return _payloadBytes;
                long sum = ReadPayloadBytes();
                if (sum <= 0) sum = 140L * 1048576;
                _payloadBytes = sum;
                return sum;
            }
        }

        /// <summary>检查目标磁盘剩余空间，返回 null 表示够用。</summary>
        public static string CheckFreeSpace(string dir)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(dir));
                if (string.IsNullOrEmpty(root)) return null;
                var drive = new DriveInfo(root);
                if (!drive.IsReady) return "找不到目标磁盘 " + root + "。";
                long need = (long)(PayloadSizeBytes * 1.1) + 16L * 1048576;
                if (drive.AvailableFreeSpace < need)
                {
                    return string.Format("{0} 只剩 {1:0.0} GB，安装需要约 {2:0} MB 空间，请清理磁盘或换一个位置。",
                        root.TrimEnd('\\'), drive.AvailableFreeSpace / 1073741824.0, need / 1048576.0);
                }
            }
            catch { /* 空间检查失败不阻塞安装 */ }
            return null;
        }

        // ------------------------------------------------------------------ 安装

        public static void RunSilentInstall(string[] args)
        {
            bool update = args.Any(a => a == "--update");
            string askedDir = ArgValue(args, "--dir=");
            string installed = FindInstalledDir();
            string dir = askedDir ?? installed ?? DefaultInstallDir;

            bool desktop;
            bool startMenu;
            if (update && installed != null)
            {
                // 升级时沿用用户当前的快捷方式偏好，不擅自把取消过的又装回来
                desktop = HasDesktopShortcut;
                startMenu = HasStartMenuShortcut;
            }
            else
            {
                desktop = !args.Any(a => a == "--no-desktop");
                startMenu = !args.Any(a => a == "--no-startmenu");
            }

            bool? autoStart = null;
            if (args.Any(a => a == "--autostart")) autoStart = true;
            else if (args.Any(a => a == "--no-autostart")) autoStart = false;

            var opts = new InstallOptions
            {
                Dir = dir,
                DesktopShortcut = desktop,
                StartMenuShortcut = startMenu,
                LaunchAfter = !args.Any(a => a == "--no-launch"),
                UpdateMode = update,
                WaitPid = ArgInt(args, "--wait-pid=", 0),
                AutoStart = autoStart,
                CleanCache = !args.Any(a => a == "--no-clean-cache"),
            };

            Log("silent install start dir=" + opts.Dir + " update=" + update + " waitPid=" + opts.WaitPid + " autoStart=" + (autoStart.HasValue ? autoStart.Value.ToString() : "keep") + " cleanCache=" + opts.CleanCache);
            Install(opts, null);
            Log("silent install ok dir=" + opts.Dir);

            if (opts.LaunchAfter)
            {
                if (!LaunchApp(opts.Dir)) Log("silent install: launch failed");
            }
        }

        public static bool LaunchApp(string dir)
        {
            try
            {
                string exe = Path.Combine(dir, ExeName);
                if (!File.Exists(exe)) return false;
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                Log("launch failed: " + ex.Message);
                return false;
            }
        }

        public static void Install(InstallOptions opts, Action<ProgressInfo> report)
        {
            if (opts == null) throw new ArgumentNullException("opts");
            string dir;
            string invalid = ValidateInstallDir(opts.Dir, out dir);
            if (invalid != null) throw new InvalidOperationException(invalid);
            opts.Dir = dir;

            var emit = WrapReport(report);
            emit("prepare", "正在准备安装目录…", 0, 1);

            // 更新模式：等旧进程自己退出（最多 30 秒），别在用户还没保存完时直接杀掉
            if (opts.WaitPid > 0)
            {
                emit("prepare", "正在等待方寸便签退出…", 0, 1);
                WaitForProcessExit(opts.WaitPid, 30000);
            }

            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法创建安装目录：" + ex.Message);
            }
            ProbeWritable(dir);

            string spaceError = CheckFreeSpace(dir);
            if (spaceError != null) throw new InvalidOperationException(spaceError);

            if (IsAppRunning())
            {
                emit("prepare", "正在关闭正在运行的方寸便签…", 0, 1);
                KillApp();
            }

            var asm = Assembly.GetExecutingAssembly();
            byte[] uninsBytes = ReadResource(asm, UninsName);
            long total = PayloadSizeBytes + (uninsBytes == null ? 0 : uninsBytes.Length);
            long done = 0;
            var payloadNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 文件清单里就是这一版会装进去的全部文件（清单由 build_setup.py 从发布目录生成）
            foreach (var listed in ReadFileList()) payloadNames.Add(listed);
            // 先记下上一版 unins.exe 里的文件清单，装完只清理清单里「这一版已经没有了」的文件，
            // 用户自己放进安装目录的东西不会被误删
            var previousFiles = ReadInstalledFileList(dir);

            if (!ExtractPayloadTarXz(asm, dir, emit, total, out done))
                throw new InvalidOperationException("安装文件解压失败：目标目录可能被占用、磁盘空间不足，或系统缺少 tar.exe。");

            if (uninsBytes != null)
            {
                emit("extract", "正在写入卸载程序…", done, total);
                string uninsPath = Path.Combine(dir, UninsName);
                File.WriteAllBytes(uninsPath, uninsBytes);
                done += uninsBytes.Length;
            }
            payloadNames.Add(UninsName);

            // 升级 / 重装时清理旧版本多出来的文件（旧 DLL、旧语言资源等），避免残留冲突
            emit("cleanup", "正在清理旧版本文件…", total, total);
            string oldDir = GetRegistryInstallDir();
            CleanStaleFiles(dir, payloadNames, previousFiles);

            emit("shortcut", "正在创建快捷方式…", total, total);
            string exePath = Path.Combine(dir, ExeName);
            if (opts.DesktopShortcut)
                CreateShortcut(DesktopLnk, exePath, dir, "每日便签、联网天气与 AI 助手");
            else
                TryDelete(DesktopLnk);

            if (opts.StartMenuShortcut)
            {
                Directory.CreateDirectory(MenuFolder);
                CreateShortcut(StartMenuLnk, exePath, dir, "每日便签、联网天气与 AI 助手");
                CreateShortcut(UninstallLnk, Path.Combine(dir, UninsName), dir, "卸载" + DisplayName);
            }
            else
            {
                TryDeleteDir(MenuFolder);
            }

            emit("registry", "正在写入卸载信息…", total, total);
            long sizeKb = 1;
            try { sizeKb = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024; }
            catch { }
            WriteRegistry(dir, sizeKb);

            // 高级选项：清理旧版本留下的更新缓存与临时文件（静默更新时跳过，安装包本身可能就在缓存目录里）
            if (opts.CleanCache && !opts.UpdateMode)
            {
                emit("cleanup", "正在清理旧版本缓存…", total, total);
                CleanOldCaches(dir);
            }

            // 高级选项：开机自动启动（写 Run 键并同步 settings.json，应用启动时不会把它又关掉）
            try
            {
                ApplyAutoStart(opts.AutoStart, dir, oldDir);
            }
            catch (Exception ex) { Log("apply autostart failed: " + ex.Message); }

            // 换了安装目录的升级：把旧目录也清掉，别留下两份程序
            if (!string.IsNullOrEmpty(oldDir) && !SamePath(oldDir, dir) && IsOwnedInstallDir(oldDir))
            {
                try
                {
                    Log("remove old install dir " + oldDir);
                    TryDeleteDir(oldDir);
                }
                catch (Exception ex) { Log("remove old dir failed: " + ex.Message); }
            }

            emit("done", "安装完成", total, total);
        }

        /// <summary>
        /// 把内嵌的 tar.xz 载荷写到临时文件，再交给 Windows 自带的 tar.exe 解压到安装目录。
        /// xz 的压缩率比传统 zip（deflate）高约三成；安装过程按耗时估算进度并在结束时校验关键文件。
        /// </summary>
        private static bool ExtractPayloadTarXz(Assembly asm, string dir, Action<string, string, long, long> emit, long total, out long done)
        {
            done = 0;
            long payloadTotal = Math.Max(1, PayloadSizeBytes);
            string payloadTemp = Path.Combine(Path.GetTempPath(), "EasyNotebook-payload-" + Guid.NewGuid().ToString("N") + ".tar.xz");
            try
            {
                string expectedSha = ReadPayloadSha256();
                emit("verify", "正在校验安装包完整性…", 0, total);
                using (var payload = asm.GetManifestResourceStream("payload.tar.xz"))
                {
                    if (payload == null) { Log("extract: missing payload.tar.xz"); return false; }
                    using (var sha = SHA256.Create())
                    using (var fs = new FileStream(payloadTemp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    {
                        byte[] buffer = new byte[1 << 20];
                        int read;
                        while ((read = payload.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            sha.TransformBlock(buffer, 0, read, buffer, 0);
                            fs.Write(buffer, 0, read);
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                        if (!string.IsNullOrEmpty(expectedSha))
                        {
                            if (actual != expectedSha)
                            {
                                Log("extract: payload hash mismatch expected=" + expectedSha + " actual=" + actual);
                                throw new InvalidOperationException("安装包校验失败：文件可能没有下载完整或已被修改，请重新下载安装包。");
                            }
                            Log("payload sha256 ok " + actual);
                        }
                    }
                }

                string tarExe = Path.Combine(Environment.SystemDirectory, "tar.exe");
                if (!File.Exists(tarExe))
                {
                    Log("extract: tar.exe not found at " + tarExe);
                    return false;
                }

                emit("extract", "正在解压安装文件…", 0, total);
                var psi = new ProcessStartInfo
                {
                    FileName = tarExe,
                    Arguments = "-xf \"" + payloadTemp + "\" -C \"" + dir + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                };
                string errText = "";
                using (var proc = new Process { StartInfo = psi })
                {
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errText += e.Data + "\n"; };
                    proc.OutputDataReceived += (s, e) => { };
                    if (!proc.Start()) return false;
                    proc.BeginErrorReadLine();
                    proc.BeginOutputReadLine();
                    var sw = Stopwatch.StartNew();
                    while (!proc.WaitForExit(120))
                    {
                        // tar 本身不报告进度：按已用时间估算，最多走到 92%，剩下的留给收尾
                        double ratio = Math.Min(0.92, sw.Elapsed.TotalSeconds / 10.0);
                        long estimate = (long)(payloadTotal * ratio);
                        if (estimate > done)
                        {
                            done = estimate;
                            emit("extract", "正在解压安装文件…", done, total);
                        }
                        if (sw.Elapsed.TotalSeconds > 300)
                        {
                            try { proc.Kill(); } catch { }
                            Log("extract: tar timed out");
                            return false;
                        }
                    }
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                    {
                        Log("extract: tar exit " + proc.ExitCode + " " + errText.Trim());
                        return false;
                    }
                }

                string probe = Path.Combine(dir, ExeName);
                if (!File.Exists(probe))
                {
                    Log("extract: contents incomplete, " + ExeName + " missing");
                    return false;
                }

                done = payloadTotal;
                emit("extract", "正在完成安装…", done, total);
                return true;
            }
            catch (InvalidOperationException)
            {
                // 校验失败要让用户看到具体原因，不能被下面的通用提示盖掉
                throw;
            }
            catch (Exception ex)
            {
                Log("extract failed: " + ex);
                return false;
            }
            finally
            {
                try { if (File.Exists(payloadTemp)) File.Delete(payloadTemp); } catch { }
            }
        }

        private static void ProbeWritable(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("没有写入权限：" + dir + "。请换一个位置，或以管理员身份运行。\n" + ex.Message);
            }
        }

        private static readonly string[] RemnantExtensions =
        {
            ".dll", ".exe", ".pri", ".xbf", ".winmd", ".mui", ".pdb", ".cat", ".manifest"
        };

        private static void CleanStaleFiles(string dir, HashSet<string> keep, List<string> previousFiles)
        {
            try
            {
                if (previousFiles != null && previousFiles.Count > 0)
                {
                    // 有上一版的文件清单：精确清理，清单外的文件（用户自己放的）一律不动
                    foreach (var rel in previousFiles)
                    {
                        if (keep.Contains(rel)) continue;
                        string target = Path.Combine(dir, rel);
                        if (!IsUnder(target, dir)) continue;
                        TryDelete(target);
                    }
                }
                else
                {
                    // 旧版本（2.0.0 及以前）的卸载器里没有清单：只清理看起来是程序残留的扩展名
                    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
                    {
                        string rel = file.Substring(dir.Length).TrimStart(Path.DirectorySeparatorChar);
                        if (keep.Contains(rel)) continue;
                        string ext = Path.GetExtension(file);
                        if (Array.IndexOf(RemnantExtensions, ext == null ? "" : ext.ToLowerInvariant()) < 0) continue;
                        TryDelete(file);
                    }
                }

                foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
                             .OrderByDescending(d => d.Length).ToList())
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub, false);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log("cleanup stale failed: " + ex.Message); }
        }

        /// <summary>从已安装的 unins.exe 资源里读上一版的文件清单；读不到返回 null。</summary>
        private static List<string> ReadInstalledFileList(string dir)
        {
            try
            {
                string unins = Path.Combine(dir, UninsName);
                if (!File.Exists(unins)) return null;
                var bytes = File.ReadAllBytes(unins);
                var asm = Assembly.ReflectionOnlyLoad(bytes);
                using (var s = asm.GetManifestResourceStream("files.txt"))
                {
                    if (s == null) return null;
                    var list = ParseFileList(s);
                    Log("previous file list: " + list.Count + " entries");
                    return list.Count > 0 ? list : null;
                }
            }
            catch (Exception ex)
            {
                Log("read previous file list failed: " + ex.Message);
                return null;
            }
        }

        private static void WriteRegistry(string dir, long sizeKb)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(AppRegKey))
            {
                k.SetValue("InstallDir", dir);
                k.SetValue("Version", Version);
            }

            using (var a = Registry.CurrentUser.CreateSubKey(ArpRegKey))
            {
                string unins = Path.Combine(dir, UninsName);
                a.SetValue("DisplayName", DisplayName);
                a.SetValue("DisplayVersion", Version);
                a.SetValue("Publisher", Publisher);
                a.SetValue("InstallLocation", dir);
                a.SetValue("DisplayIcon", Path.Combine(dir, ExeName) + ",0");
                a.SetValue("UninstallString", "\"" + unins + "\"");
                a.SetValue("QuietUninstallString", "\"" + unins + "\" /S");
                a.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                a.SetValue("Comments", "每日便签、联网天气、待办与 AI 助手");
                a.SetValue("URLInfoAbout", RepoUrl);
                a.SetValue("EstimatedSize", (int)Math.Max(1, sizeKb), RegistryValueKind.DWord);
                a.SetValue("NoModify", 1, RegistryValueKind.DWord);
                a.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // ------------------------------------------------------------------ 卸载

        public static void RunSilentUninstall(string[] args)
        {
            string dir = ArgValue(args, "--dir=") ?? FindInstalledDir();
            bool removeData = args.Any(a => a == "--remove-data");
            Log("silent uninstall start dir=" + dir + " removeData=" + removeData);
            var afterExit = Uninstall(dir, removeData, null);
            if (afterExit != null) afterExit();
            Log("silent uninstall ok");
        }

        /// <summary>移除程序、快捷方式与注册表；返回进程退出后需要执行的自删除动作（可能为 null）。</summary>
        public static Action Uninstall(string dir, bool removeData, Action<ProgressInfo> report)
        {
            Action afterExit = null;
            var emit = WrapReport(report);
            dir = string.IsNullOrEmpty(dir) ? FindInstalledDir() : Path.GetFullPath(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string selfExe = Assembly.GetEntryAssembly().Location;

            var steps = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("准备", "正在准备卸载…"),
                new KeyValuePair<string, string>("process", "正在关闭方寸便签…"),
                new KeyValuePair<string, string>("shortcut", "正在移除快捷方式…"),
                new KeyValuePair<string, string>("registry", "正在移除注册表信息…"),
            };
            if (removeData) steps.Add(new KeyValuePair<string, string>("data", "正在删除便签与设置数据…"));
            steps.Add(new KeyValuePair<string, string>("files", "正在删除程序文件…"));
            steps.Add(new KeyValuePair<string, string>("done", "卸载完成"));

            int i = 0;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            bool safeDir = IsSafeUninstallDir(dir);
            if (!safeDir && !string.IsNullOrEmpty(dir))
            {
                Log("uninstall: unsafe or missing dir, will skip files: " + dir);
            }

            KillApp();
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            TryDelete(DesktopLnk);
            TryDeleteDir(MenuFolder);
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            try { Registry.CurrentUser.DeleteSubKeyTree(ArpRegKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(AppRegKey, false); } catch { }
            RemoveStartupEntry(dir);
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            if (removeData)
            {
                if (IsSafeDataDir(DataDir)) TryDeleteDir(DataDir);
                else Log("uninstall: skip data dir (safety): " + DataDir);
                i++;
                emit(steps[i].Key, steps[i].Value, i, steps.Count);
            }

            if (safeDir && Directory.Exists(dir))
            {
                bool selfInside = !string.IsNullOrEmpty(selfExe) && IsUnder(selfExe, dir);
                var known = ReadFileList();
                if (known.Count > 0)
                {
                    // 只删安装包清单里的文件 + unins.exe，目录里用户自己放的东西原样保留
                    foreach (var rel in known)
                    {
                        string target = Path.Combine(dir, rel);
                        if (selfInside && SamePath(target, selfExe)) continue;
                        TryDelete(target);
                    }
                    if (!selfInside)
                    {
                        // 独立卸载器（比如 setup.exe --uninstall）也把自己的名字列入清理
                        TryDelete(Path.Combine(dir, UninsName));
                    }
                    foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
                                 .OrderByDescending(d => d.Length).ToList())
                    {
                        try
                        {
                            if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub, false);
                        }
                        catch { }
                    }
                }
                else
                {
                    // 旧版卸载器没有清单：只清理程序目录（必须有 EasyNotebook.exe / unins.exe），否则不动
                    if (!selfInside)
                    {
                        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
                            TryDelete(file);
                        foreach (var sub in Directory.EnumerateDirectories(dir).ToList())
                            TryDeleteDir(sub);
                    }
                }

                if (selfInside)
                {
                    string exeForDelete = selfExe;
                    string dirForDelete = dir;
                    afterExit = () => ScheduleSelfDelete(exeForDelete, dirForDelete);
                }
                else
                {
                    try
                    {
                        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                            Directory.Delete(dir, false);
                    }
                    catch (Exception ex) { Log("delete dir failed " + dir + ": " + ex.Message); }
                }
            }

            // 顺手清掉自动更新下载缓存（%LOCALAPPDATA%\EasyNotebook\Updates），别在磁盘上留一个几十 MB 的安装包
            RemoveUpdateCache();

            i = steps.Count - 1;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);
            return afterExit;
        }

        /// <summary>当前用户是否已有开机启动项（安装向导用来回填「开机自动启动」的勾选状态）。</summary>
        public static bool HasStartupEntry()
        {
            return !string.IsNullOrEmpty(ReadStartupTarget());
        }

        private static string ReadStartupTarget()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    var v = k == null ? null : k.GetValue("EasyNotebook") as string;
                    return string.IsNullOrWhiteSpace(v) ? null : v.Trim().Trim('"');
                }
            }
            catch { return null; }
        }

        private static void WriteStartupEntry(string exe)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (k != null) k.SetValue("EasyNotebook", "\"" + exe + "\"");
            }
        }

        private static void RemoveStartupValue()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k != null) k.DeleteValue("EasyNotebook", false);
                }
            }
            catch (Exception ex) { Log("remove startup value failed: " + ex.Message); }
        }

        /// <summary>
        /// 开机自动启动：true 开启、false 关闭、null 沿用（升级时只把指向旧目录的路径改到新目录）。
        /// 同时更新 settings.json 里的 LaunchAtStartup，避免应用启动时按旧设置把启动项又删掉。
        /// </summary>
        private static void ApplyAutoStart(bool? choice, string dir, string oldDir)
        {
            string targetExe = Path.Combine(dir, ExeName);
            string current = ReadStartupTarget();
            if (choice == true)
            {
                WriteStartupEntry(targetExe);
                PatchSettingsLaunchAtStartup(true);
                Log("autostart enabled -> " + targetExe);
            }
            else if (choice == false)
            {
                RemoveStartupValue();
                PatchSettingsLaunchAtStartup(false);
                Log("autostart disabled");
            }
            else if (!string.IsNullOrEmpty(current) && !SamePath(current, targetExe))
            {
                WriteStartupEntry(targetExe);
                Log("autostart path updated -> " + targetExe);
            }
        }

        /// <summary>只改 settings.json 里的 LaunchAtStartup，其余字段原样保留；不是合法 JSON 时不动它。</summary>
        private static void PatchSettingsLaunchAtStartup(bool on)
        {
            try
            {
                string file = Path.Combine(DataDir, "settings.json");
                if (File.Exists(file))
                {
                    string text = File.ReadAllText(file);
                    string pattern = "(\"LaunchAtStartup\"\\s*:\\s*)(true|false)";
                    if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase))
                    {
                        text = Regex.Replace(text, pattern,
                            m => m.Groups[1].Value + (on ? "true" : "false"), RegexOptions.IgnoreCase);
                    }
                    else
                    {
                        int brace = text.IndexOf('{');
                        if (brace < 0) return;
                        string insert = "\r\n  \"LaunchAtStartup\": " + (on ? "true" : "false") + ",";
                        text = text.Insert(brace + 1, insert);
                    }
                    File.WriteAllText(file, text, new UTF8Encoding(false));
                    Log("settings LaunchAtStartup -> " + on);
                }
                else if (on)
                {
                    // 全新安装且勾了开机自启：写一份最小设置；FirstRunDone=false 保证首次打开仍会显示主窗口
                    Directory.CreateDirectory(DataDir);
                    string text = "{\r\n  \"LaunchAtStartup\": true,\r\n  \"FirstRunDone\": false\r\n}\r\n";
                    File.WriteAllText(file, text, new UTF8Encoding(false));
                    Log("settings created with LaunchAtStartup=true");
                }
            }
            catch (Exception ex) { Log("patch settings failed: " + ex.Message); }
        }

        /// <summary>清理旧版本留下的更新缓存（%LOCALAPPDATA%\EasyNotebook\Updates）与临时载荷文件。</summary>
        private static void CleanOldCaches(string dir)
        {
            try { RemoveUpdateCache(); } catch { }
            try
            {
                string temp = Path.GetTempPath();
                foreach (var f in Directory.EnumerateFiles(temp, "EasyNotebook-payload-*.tar.xz")) TryDelete(f);
                TryDelete(Path.Combine(temp, "EasyNotebook-update.cmd"));
                Log("old caches cleaned");
            }
            catch (Exception ex) { Log("clean old caches failed: " + ex.Message); }
        }

        private static bool IsSafeDataDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var normalized = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            var expected = Path.GetFullPath(Path.Combine(appData, "EasyNotebook")).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>卸载时去掉「开机启动」项，但只删指向本安装目录的那一条。</summary>
        private static void RemoveStartupEntry(string dir)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    var value = k.GetValue("EasyNotebook") as string;
                    if (string.IsNullOrWhiteSpace(value)) return;
                    var target = value.Trim().Trim('"');
                    if (string.IsNullOrEmpty(dir) || IsUnder(target, dir))
                    {
                        k.DeleteValue("EasyNotebook", false);
                        Log("removed startup entry: " + value);
                    }
                }
            }
            catch (Exception ex) { Log("remove startup entry failed: " + ex.Message); }
        }

        /// <summary>清理自动更新缓存目录 %LOCALAPPDATA%\EasyNotebook\Updates（以及空掉的父目录）。</summary>
        private static void RemoveUpdateCache()
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var parent = Path.GetFullPath(Path.Combine(local, "EasyNotebook")).TrimEnd(Path.DirectorySeparatorChar);
                var updates = Path.GetFullPath(Path.Combine(parent, "Updates"));
                if (!string.Equals(Path.GetDirectoryName(updates), parent, StringComparison.OrdinalIgnoreCase)) return;
                if (Directory.Exists(updates))
                {
                    Log("remove update cache " + updates);
                    TryDeleteDir(updates);
                }
                if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                    Directory.Delete(parent, false);
            }
            catch (Exception ex) { Log("remove update cache failed: " + ex.Message); }
        }

        /// <summary>安装包里的文件清单（由 build_setup.py 生成并嵌入），没有时返回空表。</summary>
        private static List<string> ReadFileList()
        {
            var list = new List<string>();
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("files.txt"))
                {
                    if (s != null) list = ParseFileList(s);
                }
            }
            catch (Exception ex) { Log("read file list failed: " + ex.Message); }
            return list;
        }

        private static List<string> ParseFileList(Stream stream)
        {
            var list = new List<string>();
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var rel = (line ?? string.Empty).Trim();
                    if (rel.Length == 0 || rel.StartsWith("#")) continue;
                    if (rel.Contains("..") || Path.IsPathRooted(rel)) continue;
                    list.Add(rel.Replace('/', Path.DirectorySeparatorChar));
                }
            }
            return list;
        }

        /// <summary>
        /// 自删除：写一个临时脚本，等本进程退出后删除 unins.exe；
        /// 只有目录已经空了才用非递归 rmdir 删掉它，用户放在目录里的其他文件不会被连带删除。
        /// </summary>
        private static void ScheduleSelfDelete(string selfExe, string dir)
        {
            try
            {
                string script = Path.Combine(Path.GetTempPath(), "EasyNotebook-uninst-" + Guid.NewGuid().ToString("N") + ".cmd");
                var lines = new[]
                {
                    "@echo off",
                    "setlocal",
                    "ping -n 3 127.0.0.1 >nul",
                    "set tries=0",
                    ":retry",
                    "del /f /q \"" + selfExe + "\" >nul 2>nul",
                    "if not exist \"" + selfExe + "\" goto removed",
                    "set /a tries+=1",
                    "if %tries% GEQ 20 goto cleanup",
                    "ping -n 2 127.0.0.1 >nul",
                    "goto retry",
                    ":removed",
                    "rmdir \"" + dir + "\" >nul 2>nul",
                    ":cleanup",
                    "del /f /q \"%~f0\" >nul 2>nul"
                };
                File.WriteAllLines(script, lines, new UTF8Encoding(false));

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c \"\"" + script + "\"\"",
                    WorkingDirectory = Path.GetTempPath(),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                var p = Process.Start(psi);
                Log("self delete script started pid=" + (p == null ? 0 : p.Id) + " script=" + script);
            }
            catch (Exception ex) { Log("schedule self delete failed: " + ex); }
        }

        // ------------------------------------------------------------------ helpers

        private static Action<string, string, long, long> WrapReport(Action<ProgressInfo> report)
        {
            var sw = Stopwatch.StartNew();
            long lastTick = -1000;
            int lastPercent = -1;
            return (phase, msg, done, total) =>
            {
                if (report == null) return;
                bool boundary = phase != "extract" || done >= total;
                double pct = total > 0 ? done * 100.0 / total : 0;
                if (!boundary && sw.ElapsedMilliseconds - lastTick < 70 && (int)pct == lastPercent) return;
                lastTick = sw.ElapsedMilliseconds;
                lastPercent = (int)pct;
                report(new ProgressInfo { Phase = phase, Message = msg, Done = done, Total = total });
            };
        }

        private static byte[] ReadResource(Assembly asm, string name)
        {
            using (var s = asm.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string target, string workDir, string description)
        {
            string parent = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            object sh = null, sc = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                sh = Activator.CreateInstance(t);
                sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            finally
            {
                if (sc != null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
                if (sh != null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh);
            }
        }

        public static void TryDelete(string file)
        {
            try { if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } }
            catch (Exception ex) { Log("delete file failed " + file + ": " + ex.Message); }
        }

        public static void TryDeleteDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(dir, true);
            }
            catch (Exception ex) { Log("delete dir failed " + dir + ": " + ex.Message); }
        }
    }
}
