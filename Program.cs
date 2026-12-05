using System;
using System.Threading;
using EasyNotebook.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EasyNotebook;

public static class Program
{
    public const string MutexName = "EasyNotebook.SingleInstance.7f3c";

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("AppDomain", e.ExceptionObject as Exception);

        try
        {
            // 单实例：已有实例则通知它显示卡片，本进程直接退出
            using var mutex = new Mutex(true, MutexName, out bool isNew);
            if (!isNew)
            {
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
