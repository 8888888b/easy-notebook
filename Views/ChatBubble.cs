using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace EasyNotebook.Views;

/// <summary>对话气泡的显示模型：用户靠右、AI 靠左，配色随主题在创建时定好。</summary>
public sealed class ChatBubble : INotifyPropertyChanged
{
    private string _text = string.Empty;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
    }

    public string Author { get; init; } = string.Empty;
    public bool IsUser { get; init; }
    public HorizontalAlignment Align => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public Brush BubbleBrush { get; init; } = null!;
    public Brush TextBrush { get; init; } = null!;

    public event PropertyChangedEventHandler? PropertyChanged;
}
