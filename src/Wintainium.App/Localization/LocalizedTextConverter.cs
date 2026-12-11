using System.Globalization;
using System.Windows.Data;

namespace Wintainium.App.Localization;

/// <summary>
/// Shows a bound text in Russian while the underlying value stays as the code uses it
/// (a status such as "up to date" keeps driving the colour triggers).
/// </summary>
public sealed class LocalizedTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? Localizer.T(text) : value ?? "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value ?? "";
}
