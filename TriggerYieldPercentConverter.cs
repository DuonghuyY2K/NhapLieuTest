using System;
using System.Globalization;
using System.Windows.Data;

public class TriggerYieldPercentConverter : IValueConverter
{
    // Model (float 15.5) -> View ("15.5%")
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value == null) return "";
        return $"{value:0.##}%";
    }

    // View ("15.5%") -> Model (float 15.5)
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var str = value?.ToString().Replace("%", "").Trim();
        if (float.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out float f))
            return f;
        return 0f;
    }
}