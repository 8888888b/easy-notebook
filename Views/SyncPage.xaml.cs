using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using EasyNotebook.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace EasyNotebook.Views;

/// <summary>同步与迁移页：选同步文件夹、立即 / 自动同步、导入 Markdown、整体导出。</summary>
public sealed partial class SyncPage : UserControl
{
    private SyncService? _sync;
    private SettingsService? _settings;
    private bool _suppress;
    private bool _busy;

    public event Action<string, string>? Notified;

    public SyncPage()
    {
        InitializeComponent();
    }

    public void Init(SyncService sync, SettingsService settings)
    {
        _sync = sync;
        _settings = settings;
        _sync.Synced += OnSynced;
    }

    public void Show()
    {
        Refresh();
    }

    private void Refresh()
    {
        if (_sync == null || _settings == null) return;
        _suppress = true;
        var s = _settings.Current;
        var folder = (s.SyncFolder ?? string.Empty).Trim();
        SyncFolderText.Text = folder.Length == 0 ? "还没有选择文件夹。" : folder;
        SyncLastText.Text = string.IsNullOrWhiteSpace(s.SyncLastTime)
            ? (folder.Length == 0 ? "选好之后点「立即同步」开始第一次同步。" : "还没有同步过，点「立即同步」开始。")
            : $"上次同步：{s.SyncLastTime}";
        SyncAutoSwitch.IsOn = s.SyncEnabled;
        _suppress = false;
        if (_sync.IsRunning) SyncStatusText.Text = "正在同步…";
    }

    private void OnSynced(object? sender, SyncResult result)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_busy) return;
            SyncStatusText.Text = result.Ok
                ? $"{result.Message}（{result.At:HH:mm}）"
                : result.Message;
            if (_settings != null)
            {
                var s = _settings.Current;
                SyncLastText.Text = string.IsNullOrWhiteSpace(s.SyncLastTime) ? SyncLastText.Text : $"上次同步：{s.SyncLastTime}";
            }
        });
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            var hwnd = App.Current.Main?.Hwnd ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return null;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            Log.Error("sync pick folder", ex);
            return null;
        }
    }

    private async void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _sync == null) return;
        var path = await PickFolderAsync();
        if (string.IsNullOrWhiteSpace(path)) return;
        _settings.Update(s => s.SyncFolder = path);
        Refresh();
        SyncStatusText.Text = "已选择同步文件夹，正在做第一次同步…";
        await RunSyncAsync();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var folder = _settings?.Current.SyncFolder;
        if (string.IsNullOrWhiteSpace(folder)) { SyncStatusText.Text = "还没有选择同步文件夹。"; return; }
        try
        {
            if (!Directory.Exists(folder)) { SyncStatusText.Text = "文件夹不存在：" + folder; return; }
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { SyncStatusText.Text = "打不开文件夹：" + ex.Message; }
    }

    private void OnClearFolder(object sender, RoutedEventArgs e)
    {
        if (_settings == null) return;
        _settings.Update(s =>
        {
            s.SyncFolder = string.Empty;
            s.SyncEnabled = false;
        });
        Refresh();
        SyncStatusText.Text = "已清除同步文件夹；同步盘里已有的文件不会被删除。";
    }

    private void OnAutoToggled(object sender, RoutedEventArgs e)
    {
        if (_suppress || _settings == null) return;
        var on = SyncAutoSwitch.IsOn;
        _settings.Update(s => s.SyncEnabled = on);
        if (on && string.IsNullOrWhiteSpace(_settings.Current.SyncFolder))
        {
            SyncStatusText.Text = "自动同步已打开，但还没有选择同步文件夹。";
        }
        else if (on)
        {
            SyncStatusText.Text = "自动同步已打开：保存便签、待办或习惯后会自动同步。";
        }
    }

    private async void OnSyncNow(object sender, RoutedEventArgs e) => await RunSyncAsync();

    private async Task RunSyncAsync()
    {
        if (_sync == null || _busy) return;
        _busy = true;
        SyncNowButton.IsEnabled = false;
        SyncStatusText.Text = "正在同步…";
        try
        {
            var result = await Task.Run(() => _sync.SyncNow(true));
            SyncStatusText.Text = result.Ok ? $"{result.Message}（{result.At:HH:mm}）" : result.Message;
            if (!result.Ok) Notified?.Invoke("同步没有完成", result.Message);
        }
        catch (Exception ex)
        {
            Log.Error("sync run", ex);
            SyncStatusText.Text = "同步失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
            SyncNowButton.IsEnabled = true;
            Refresh();
        }
    }

    private void OnOpenConflicts(object sender, RoutedEventArgs e)
    {
        if (_sync == null) return;
        try
        {
            Directory.CreateDirectory(_sync.ConflictFolder);
            var count = _sync.ConflictCount;
            if (count == 0)
            {
                SyncStatusText.Text = "还没有冲突副本：两边同时改了同一天的内容时，远处版本会存到这里。";
            }
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_sync.ConflictFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { SyncStatusText.Text = "打不开冲突文件夹：" + ex.Message; }
    }

    private async void OnImportFolder(object sender, RoutedEventArgs e)
    {
        if (_sync == null || _busy) return;
        var path = await PickFolderAsync();
        if (string.IsNullOrWhiteSpace(path)) return;
        _busy = true;
        TransferResultText.Text = "正在导入…";
        try
        {
            var result = await Task.Run(() => _sync.ImportMarkdownFolder(path));
            TransferResultText.Text = result.Message + "\n" + path;
            Notified?.Invoke("Markdown 导入完成", result.Message);
            if (_settings != null) _settings.Update(s => { });
        }
        catch (Exception ex)
        {
            Log.Error("import md", ex);
            TransferResultText.Text = "导入失败：" + ex.Message;
        }
        finally { _busy = false; }
    }

    private async void OnExportFolder(object sender, RoutedEventArgs e)
    {
        if (_sync == null || _busy) return;
        var path = await PickFolderAsync();
        if (string.IsNullOrWhiteSpace(path)) return;
        _busy = true;
        TransferResultText.Text = "正在导出…";
        try
        {
            var count = await Task.Run(() => _sync.ExportAllToFolder(path));
            TransferResultText.Text = $"已导出 {count} 个数据文件到：\n{path}（新建了「方寸便签导出-日期-时间」子文件夹）";
            Notified?.Invoke("已导出全部数据", $"{count} 个文件");
        }
        catch (Exception ex)
        {
            Log.Error("export all folder", ex);
            TransferResultText.Text = "导出失败：" + ex.Message;
        }
        finally { _busy = false; }
    }
}
