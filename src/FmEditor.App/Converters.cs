using System.Globalization;
using System.Windows;
using System.Windows.Data;
using FmEditor.Game;

namespace FmEditor.App;

/// <summary>true → Visible, false → Collapsed. Pass ConverterParameter="Invert" to flip.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool visible = value is true;
        if (parameter is "Invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A number box that also takes 5,000,000 and 5M. Text it cannot read marks the box as wrong and changes nothing.</summary>
public sealed class NumberTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        int or long => ((IFormattable)value).ToString("N0", CultureInfo.InvariantCulture),
        _ => System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (!NumberText.TryParse(value as string, out long number)) return DependencyProperty.UnsetValue;
        return targetType == typeof(int) ? (object)(int)Math.Clamp(number, int.MinValue, int.MaxValue) : number;
    }
}

/// <summary>Binds a RadioButton's IsChecked to a bool: checked when the bool equals ConverterParameter ("True"/"False").</summary>
public sealed class BoolEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b && bool.TryParse(parameter as string, out var expected) && b == expected;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && bool.TryParse(parameter as string, out var expected) ? expected : Binding.DoNothing;
}

/// <summary>Two-way: a RadioButton is checked when the bound enum equals ConverterParameter (e.g. "Clubs").</summary>
public sealed class ModeEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && string.Equals(value.ToString(), parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(targetType, name) : Binding.DoNothing;
}

/// <summary>Shows a page of the editor when it is the one named by ConverterParameter.</summary>
public sealed class OnPageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() == parameter as string ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
