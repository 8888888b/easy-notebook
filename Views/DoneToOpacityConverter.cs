using System;
using Microsoft.UI.Xaml.Data;

namespace EasyNotebook.Views;

/// <summary>已完成待办统一降到 42% 不透明度，视觉上和未完成区分开。</summary>
public sealed class DoneToOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? 0.42 : 1.0;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
