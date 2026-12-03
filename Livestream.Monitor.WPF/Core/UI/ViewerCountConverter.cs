using System;
using System.Globalization;
using System.Windows.Data;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>
/// Formats a viewer count with digit grouping from the Windows regional format, for example "12,345 viewers".
/// WPF bindings use en-US by default, so the converter ignores the culture it is given.
/// </summary>
[ValueConversion(typeof(long), typeof(string))]
public class ViewerCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is long viewers
            ? viewers.ToString("N0", CultureInfo.CurrentCulture) + (viewers == 1 ? " viewer" : " viewers")
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
