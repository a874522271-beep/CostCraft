using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace CostCraft.App.Converters;

public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is decimal d)
            return d.ToString("#,##0.00", CultureInfo.InvariantCulture);
        if (value is null)
            return string.Empty;
        return "0.00";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s && decimal.TryParse(s.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
            return d;
        return 0m;
    }
}

public sealed class QuantityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is decimal d)
            return d.ToString("#,##0.####", CultureInfo.InvariantCulture);
        if (value is null)
            return string.Empty;
        return "0";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s && decimal.TryParse(s.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
            return d;
        return 0m;
    }
}

public sealed class SignedMoneyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is decimal d)
            return d.ToString("+#,##0.00;-#,##0.00;0.00", CultureInfo.InvariantCulture);
        return "0.00";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EnumDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return string.Empty;
        var type = value.GetType();
        if (!type.IsEnum) return value.ToString() ?? string.Empty;

        var name = Enum.GetName(type, value);
        if (name is null) return value.ToString() ?? string.Empty;
        var field = type.GetField(name);
        var attr = field?.GetCustomAttribute<DescriptionAttribute>();
        return attr?.Description ?? name;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class SectionHeaderBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SectionBg = new(Color.FromRgb(0xEE, 0xF2, 0xF6));
    private static readonly SolidColorBrush NormalBg = Brushes.Transparent;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? SectionBg : NormalBg;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NonCompetitiveBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush AmberBg = new(Color.FromRgb(0xFF, 0xF8, 0xE7));
    private static readonly SolidColorBrush NormalBg = Brushes.Transparent;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? AmberBg : NormalBg;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class SectionHeaderFontWeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? FontWeights.Bold : FontWeights.Normal;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PricingRowBgConverter : IValueConverter
{
    private static readonly SolidColorBrush SectionBrush = new(Color.FromRgb(0xE8, 0xEE, 0xF5));
    private static readonly SolidColorBrush BoqBrush = new(Color.FromRgb(0xEC, 0xFD, 0xF5));
    private static readonly SolidColorBrush QuotaBrush = Brushes.White;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Section" => SectionBrush,
            "Boq" => BoqBrush,
            _ => QuotaBrush
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PricingBadgeBgConverter : IValueConverter
{
    private static readonly SolidColorBrush SectionBadge = new(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly SolidColorBrush BoqBadge = new(Color.FromRgb(0x0F, 0x76, 0x6E));
    private static readonly SolidColorBrush QuotaBadge = new(Color.FromRgb(0xE2, 0xE8, 0xF0));
    private static readonly SolidColorBrush ConvertedBadge = new(Color.FromRgb(0xFE, 0xF3, 0xC7));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "部" => SectionBadge,
            "清" or "借项" => BoqBadge,
            "换" => ConvertedBadge,
            _ => QuotaBadge
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PricingBadgeFgConverter : IValueConverter
{
    private static readonly SolidColorBrush DarkText = new(Color.FromRgb(0x33, 0x41, 0x55));
    private static readonly SolidColorBrush AmberText = new(Color.FromRgb(0xB4, 0x53, 0x09));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "部" or "清" or "借项" => Brushes.White,
            "换" => AmberText,
            _ => DarkText
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PricingRowFontWeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Section" => FontWeights.Bold,
            "Boq" => FontWeights.SemiBold,
            _ => FontWeights.Normal
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class AuditStatusBgConverter : IValueConverter
{
    private static readonly SolidColorBrush ErrorBg = new(Color.FromRgb(0xFE, 0xE2, 0xE2));
    private static readonly SolidColorBrush WarnBg = new(Color.FromRgb(0xFE, 0xF3, 0xC7));
    private static readonly SolidColorBrush InfoBg = new(Color.FromRgb(0xE0, 0xF2, 0xFE));
    private static readonly SolidColorBrush IncBg = new(Color.FromRgb(0xFF, 0xED, 0xD5));
    private static readonly SolidColorBrush DecBg = new(Color.FromRgb(0xD1, 0xFA, 0xE5));
    private static readonly SolidColorBrush NormalBg = new(Color.FromRgb(0xF1, 0xF5, 0xF9));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Error" or "错误" or "核减删除" => ErrorBg,
            "Warning" or "警告" or "审增" or "新增" => WarnBg,
            "审减" => DecBg,
            "Info" or "提示" => InfoBg,
            "多出" => IncBg,
            _ => NormalBg
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class AuditStatusFgConverter : IValueConverter
{
    private static readonly SolidColorBrush ErrorFg = new(Color.FromRgb(0xB9, 0x1C, 0x1C));
    private static readonly SolidColorBrush WarnFg = new(Color.FromRgb(0xB4, 0x53, 0x09));
    private static readonly SolidColorBrush InfoFg = new(Color.FromRgb(0x03, 0x69, 0xA1));
    private static readonly SolidColorBrush DecFg = new(Color.FromRgb(0x04, 0x78, 0x57));
    private static readonly SolidColorBrush NormalFg = new(Color.FromRgb(0x47, 0x55, 0x69));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value?.ToString() switch
        {
            "Error" or "错误" or "核减删除" => ErrorFg,
            "Warning" or "警告" or "审增" or "新增" => WarnFg,
            "审减" => DecFg,
            "Info" or "提示" => InfoFg,
            _ => NormalFg
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var invert = string.Equals(parameter?.ToString(), "Invert", StringComparison.OrdinalIgnoreCase);
        var hasValue = value is not null;
        if (invert) hasValue = !hasValue;
        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (string.Equals(parameter?.ToString(), "Invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToMcpDotBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush RunningBrush = new(Color.FromRgb(0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush StoppedBrush = new(Color.FromRgb(0x94, 0xA3, 0xB8));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? RunningBrush : StoppedBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
