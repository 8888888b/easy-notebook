using System;
using System.Threading;
using EasyNotebook.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EasyNotebook;

public static class Program
{
    public const string MutexName = "EasyNotebook.SingleInstance.7f3c";

    private static Mutex? _primary;

    /// <summary>
    /// 重启前主动放锁。否则新进程启动时看到锁仍被本进程占用，会当作「第二实例」
    /// 直接退出，结果旧进程也退出了 —— 应用就这么凭空消失。
    /// </summary>
    public static void ReleasePrimary()
    {
        try
        {
            _primary?.ReleaseMutex();
        }
        catch { /* 未持有则忽略 */ }

        try
        {
            _primary?.Dispose();
        }
        catch { /* ignore */ }

        _primary = null;
    }

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("AppDomain", e.ExceptionObject as Exception);

        try
        {
            // 单实例：已有实例则通知它显示卡片，本进程直接退出
            _primary = new Mutex(true, MutexName, out bool isNew);
            if (!isNew)
            {
                _primary.Dispose();
                _primary = null;
                SingleInstance.SignalExisting();
                return;
            }

            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                try
                {
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    _ = new App();
                }
                catch (Exception ex)
                {
                    Log.Error("Application.Start", ex);
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error("Main", ex);
        }
    }
}
