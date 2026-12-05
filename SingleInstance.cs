using System;
using System.Threading;

namespace EasyNotebook;

/// <summary>单实例：第二次启动时通知已在运行的实例把悬浮窗叫出来。</summary>
internal static class SingleInstance
{
    private const string EventName = @"Local\EasyNotebook.ShowWidget.7f3c";

    private static EventWaitHandle? _showEvent;
    private static Thread? _listener;

    public static void Initialize(Action onShowRequested)
    {
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        }
        catch
        {
            return;
        }

        _listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (_showEvent.WaitOne())
                    {
                        onShowRequested();
                    }
                }
                catch
                {
                    return;
                }
            }
        })
        {
            IsBackground = true,
            Name = "EasyNotebook.SingleInstanceListener"
        };
        _listener.Start();
    }

    public static void SignalExisting()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(EventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch { /* ignore */ }
    }
}
