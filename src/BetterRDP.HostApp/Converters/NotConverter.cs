using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace BetterRDP.HostApp.Converters;

public sealed class NotConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is not true;
}
