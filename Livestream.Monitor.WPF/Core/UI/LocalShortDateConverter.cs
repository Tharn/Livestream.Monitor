using System;
using System.Globalization;
using System.Windows.Data;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>
/// Formats a <see cref="DateTimeOffset"/> as a short date in local time, using the Windows regional format.
/// WPF bindings use en-US by default, so the converter ignores the culture it is given.
/// </summary>
[ValueConversion(typeof(DateTimeOffset), typeof(string))]
public class LocalShortDateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTimeOffset date
            ? date.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
