using System;
using System.IO;

namespace EasyNotebook.Native;

/// <summary>系统托盘图标（Shell_NotifyIcon，v4 行为）。</summary>
public sealed class TrayIcon : IDisposable
{
    private const int IconId = 1;
    private const int CallbackMessage = NativeMethods.WM_APP + 101;

    private static readonly uint TaskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

    private readonly IntPtr _hwnd;
    private readonly string _tooltip;
    private readonly string _iconPath;
    private IntPtr _hicon = IntPtr.Zero;
    private bool _added;

    public event EventHandler? LeftClick;
    public event EventHandler? RightClick;

    public TrayIcon(IntPtr hwnd, string iconPath, string tooltip)
    {
        _hwnd = hwnd;
        _iconPath = iconPath;
        _tooltip = tooltip;
    }

    public void Show()
    {
        if (_added) return;

        if (_hicon == IntPtr.Zero && File.Exists(_iconPath))
        {
            _hicon = NativeMethods.LoadImage(IntPtr.Zero, _iconPath, NativeMethods.IMAGE_ICON, 0, 0,
                NativeMethods.LR_LOADFROMFILE | NativeMethods.LR_DEFAULTSIZE);
        }

        var data = CreateData(NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _hicon;
        data.szTip = _tooltip.Length > 120 ? _tooltip[..120] : _tooltip;

        if (!NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data))
        {
            return;
        }

        var version = CreateData(0);
        version.uVersion = 4;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_SETVERSION, ref version);
        _added = true;
    }

    public void Remove()
    {
        if (!_added) return;
        var data = CreateData(0);
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref data);
        _added = false;
    }

    public void SetTooltip(string text)
    {
        if (!_added) return;
        var data = CreateData(NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP);
        data.szTip = text.Length > 120 ? text[..120] : text;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
    }

    /// <summary>系统气泡通知：主窗口没开时也能把到期提醒 / 同步结果告诉用户。</summary>
    public void ShowBalloon(string title, string text)
    {
        if (!_added) return;
        try
        {
            var data = CreateData(NativeMethods.NIF_INFO);
            data.szInfoTitle = (title ?? string.Empty).Length > 60 ? title![..60] : (title ?? string.Empty);
            data.szInfo = (text ?? string.Empty).Length > 240 ? text![..240] : (text ?? string.Empty);
            data.dwInfoFlags = NativeMethods.NIIF_INFO | NativeMethods.NIIF_RESPECT_QUIET_TIME;
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
        }
        catch { /* 气泡失败不影响功能 */ }
    }

    private NativeMethods.NOTIFYICONDATAW CreateData(int flags) => new()
    {
        cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = IconId,
        uFlags = flags,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    /// <summary>返回 true 表示消息已被托盘处理。</summary>
    public bool HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == TaskbarCreatedMessage)
        {
            _added = false;
            Show();
            return true;
        }

        if (msg != CallbackMessage) return false;

        int evt = (int)(lParam.ToInt64() & 0xFFFF);
        switch (evt)
        {
            case NativeMethods.NIN_SELECT:
            case NativeMethods.WM_LBUTTONUP:
                LeftClick?.Invoke(this, EventArgs.Empty);
                return true;
            case NativeMethods.NIN_KEYSELECT:
            case NativeMethods.WM_CONTEXTMENU:
            case NativeMethods.WM_RBUTTONUP:
                RightClick?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    public void Dispose()
    {
        Remove();
        if (_hicon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hicon);
            _hicon = IntPtr.Zero;
        }
    }
}
