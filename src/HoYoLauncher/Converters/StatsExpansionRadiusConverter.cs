using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace HoYoLauncherModsWinUI.Converters;

public sealed class StatsExpansionRadiusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool hasImage = value is bool b && b;
        return hasImage ? new CornerRadius(0, 0, 14, 14) : new CornerRadius(14);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
