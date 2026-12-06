using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace EasyNotebook.Views;

/// <summary>true → Visible，false → Collapsed；也接受非空字符串。</summary>
public sealed class TruthyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var visible = value switch
        {
            bool b => b,
            string s => !string.IsNullOrEmpty(s),
            int i => i != 0,
            null => false,
            _ => true
        };

        // parameter = "invert" 时反过来
        if (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase)) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility v && v == Visibility.Visible;
}
