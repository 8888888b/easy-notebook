using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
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
        public const string Version = "2.0.0";
        public const string DisplayName = "方寸便签";
        public const string FullName = "方寸便签 EasyNotebook";
        public const string ExeName = "EasyNotebook.exe";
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

        public static string LogPath
        {
            get { return Path.Combine(Path.GetTempPath(), "EasyNotebookSetup.log"); }
        }

        public static void Log(string text)
        {
            try
            {
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + Environment.NewLine);
            }
            catch { }
        }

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

        public static string FindInstalledDir()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppRegKey))
                {
                    var v = k == null ? null : k.GetValue("InstallDir") as string;
                    if (!string.IsNullOrEmpty(v) && Directory.Exists(v))
                        return v;
                }
            }
            catch { }

            try
            {
                var self = Path.GetDirectoryName(Assembly.GetEntryAssembly().Location);
                if (!string.IsNullOrEmpty(self) && File.Exists(Path.Combine(self, ExeName)))
                    return self;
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

        // ------------------------------------------------------------------ install

        public static void RunSilentInstall(string[] args)
        {
            var opts = new InstallOptions
            {
                Dir = ArgValue(args, "--dir=") ?? DefaultInstallDir,
                DesktopShortcut = !args.Any(a => a == "--no-desktop"),
                StartMenuShortcut = !args.Any(a => a == "--no-startmenu"),
                LaunchAfter = !args.Any(a => a == "--no-launch"),
            };
            Log("silent install start dir=" + opts.Dir);
            Install(opts, null);
            Log("silent install ok");
        }

        public static void Install(InstallOptions opts, Action<ProgressInfo> report)
        {
            if (opts == null) throw new ArgumentNullException("opts");
            string dir = Path.GetFullPath(opts.Dir.Trim());
            opts.Dir = dir;

            var emit = WrapReport(report);
            emit("prepare", "正在准备安装目录…", 0, 1);
            Directory.CreateDirectory(dir);

            KillApp();

            var asm = Assembly.GetExecutingAssembly();
            byte[] uninsBytes = ReadResource(asm, "unins.exe");
            long total;
            long done = 0;

            using (var payload = asm.GetManifestResourceStream("payload.zip"))
            {
                if (payload == null) throw new InvalidOperationException("安装包不完整：缺少安装载荷。");
                using (var zip = new ZipArchive(payload, ZipArchiveMode.Read, false))
                {
                    var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                    total = entries.Sum(e => e.Length) + (uninsBytes == null ? 0 : uninsBytes.Length);
                    byte[] buffer = new byte[256 * 1024];

                    foreach (var entry in entries)
                    {
                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string target = Path.Combine(dir, rel);
                        string parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        emit("extract", "正在写入 " + entry.Name, done, total);
                        using (var input = entry.Open())
                        using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length))
                        {
                            int n;
                            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                output.Write(buffer, 0, n);
                                done += n;
                                emit("extract", "正在写入 " + entry.Name, done, total);
                            }
                        }
                        try { File.SetLastWriteTime(target, entry.LastWriteTime.DateTime); } catch { }
                    }
                }
            }

            if (uninsBytes != null)
            {
                emit("extract", "正在写入卸载程序…", done, total);
                string uninsPath = Path.Combine(dir, "unins.exe");
                File.WriteAllBytes(uninsPath, uninsBytes);
                done += uninsBytes.Length;
            }

            emit("shortcut", "正在创建快捷方式…", total, total);
            string exePath = Path.Combine(dir, ExeName);
            if (opts.DesktopShortcut)
                CreateShortcut(DesktopLnk, exePath, dir, "每日便签、联网天气与 AI 助手");
            else
                TryDelete(DesktopLnk);

            if (opts.StartMenuShortcut)
            {
                Directory.CreateDirectory(MenuFolder);
                CreateShortcut(Path.Combine(MenuFolder, DisplayName + ".lnk"), exePath, dir, "每日便签、联网天气与 AI 助手");
                CreateShortcut(Path.Combine(MenuFolder, "卸载" + DisplayName + ".lnk"), Path.Combine(dir, "unins.exe"), dir, "卸载" + DisplayName);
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

            emit("done", "安装完成", total, total);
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
                string unins = Path.Combine(dir, "unins.exe");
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

        // ------------------------------------------------------------------ uninstall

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
            dir = string.IsNullOrEmpty(dir) ? FindInstalledDir() : Path.GetFullPath(dir);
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
            KillApp();
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            TryDelete(DesktopLnk);
            TryDeleteDir(MenuFolder);
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            try { Registry.CurrentUser.DeleteSubKeyTree(ArpRegKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(AppRegKey, false); } catch { }
            i++;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);

            if (removeData)
            {
                TryDeleteDir(DataDir);
                i++;
                emit(steps[i].Key, steps[i].Value, i, steps.Count);
            }

            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                bool selfInside = !string.IsNullOrEmpty(selfExe) && IsUnder(selfExe, dir);
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
                {
                    if (selfInside && PathEquals(file, selfExe)) continue;
                    TryDelete(file);
                }
                foreach (var sub in Directory.EnumerateDirectories(dir).ToList())
                    TryDeleteDir(sub);

                // leftover empty folders inside dir
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
                                 .OrderByDescending(x => x.Length).ToList())
                        TryDeleteDir(d);
                }
                catch { }

                if (!selfInside)
                    TryDeleteDir(dir);
                else
                {
                    string exeForDelete = selfExe;
                    string dirForDelete = dir;
                    afterExit = () => ScheduleSelfDelete(exeForDelete, dirForDelete);
                }
            }

            i = steps.Count - 1;
            emit(steps[i].Key, steps[i].Value, i, steps.Count);
            return afterExit;
        }

        private static void ScheduleSelfDelete(string selfExe, string dir)
        {
            try
            {
                string args = "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + selfExe + "\" & rmdir /s /q \"" + dir + "\"";
                Log("self delete: " + args);
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = args,
                    WorkingDirectory = Path.GetTempPath(),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                var p = Process.Start(psi);
                Log("self delete started pid=" + (p == null ? 0 : p.Id));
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
                if (sc != null) Marshal.FinalReleaseComObject(sc);
                if (sh != null) Marshal.FinalReleaseComObject(sh);
            }
        }

        private static bool IsUnder(string path, string dir)
        {
            string d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string p = Path.GetFullPath(path);
            return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        private static bool PathEquals(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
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
