using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TuneOptimization.Diagnostics;
using TuneOptimization.Tweaks;

namespace TuneOptimization.Views;

internal static class Brushes2
{
    public static Brush Get(string key) => (Brush)Application.Current.FindResource(key);
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility.Collapsed;
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrWhiteSpace(value?.ToString()) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Pour les boutons radio : vrai si la valeur liée égale le paramètre ; au clic, renvoie le paramètre.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? parameter?.ToString() ?? "" : Binding.DoNothing;
}

public sealed class DiagStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        DiagStatus.Ok => Brushes2.Get("OkBrush"),
        DiagStatus.Info => Brushes2.Get("InfoBrush"),
        DiagStatus.Warning => Brushes2.Get("WarnBrush"),
        DiagStatus.Bad => Brushes2.Get("BadBrush"),
        _ => Brushes2.Get("NeutralBrush"),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class LevelToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        Level.Proven => Brushes2.Get("OkBrush"),
        Level.Marginal => Brushes2.Get("WarnBrush"),
        Level.Risky => Brushes2.Get("BadBrush"),
        _ => Brushes2.Get("MutedBrush"),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class LevelToSoftBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        Level.Proven => Brushes2.Get("OkSoftBrush"),
        Level.Marginal => Brushes2.Get("WarnSoftBrush"),
        Level.Risky => Brushes2.Get("BadSoftBrush"),
        _ => Brushes2.Get("Card2Brush"),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ScoreToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int s
        ? s >= 80 ? Brushes2.Get("OkBrush") : s >= 60 ? Brushes2.Get("WarnBrush") : Brushes2.Get("BadBrush")
        : Brushes2.Get("MutedBrush");

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>État d'une optimisation : ok / na / lock / off / pending.</summary>
public sealed class StateToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value?.ToString() switch
    {
        "ok" => Brushes2.Get("OkBrush"),
        "lock" => Brushes2.Get("WarnBrush"),
        "off" => Brushes2.Get("InfoBrush"),
        "na" => Brushes2.Get("NeutralBrush"),
        _ => Brushes2.Get("MutedBrush"),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class VerdictToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = value?.ToString() ?? "";
        if (s.StartsWith("Mieux", StringComparison.Ordinal) || s.StartsWith("Appliqué", StringComparison.Ordinal) || s.StartsWith("Déjà", StringComparison.Ordinal))
            return Brushes2.Get("OkBrush");
        if (s.StartsWith("Moins", StringComparison.Ordinal) || s.StartsWith("Échec", StringComparison.Ordinal))
            return Brushes2.Get("BadBrush");
        if (s.StartsWith("Partiel", StringComparison.Ordinal))
            return Brushes2.Get("WarnBrush");
        return Brushes2.Get("MutedBrush");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
