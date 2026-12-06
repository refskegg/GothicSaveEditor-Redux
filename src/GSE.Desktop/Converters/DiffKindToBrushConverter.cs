using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using GSE.SaveGame.Diff;

namespace GSE.Desktop.Converters
{
    public sealed class DiffKindToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not DiffChangeKind kind)
                return Brushes.Gray;

            string key = kind switch
            {
                DiffChangeKind.Modified => "StatusModifiedBrush",
                DiffChangeKind.Added => "StatusSuccessBrush",
                DiffChangeKind.Removed => "StatusFailedBrush",
                _ => "StatusNeutralBrush"
            };

            return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class DiffKindToTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not DiffChangeKind kind)
                return string.Empty;

            string key = kind switch
            {
                DiffChangeKind.Modified => "DiffKindModified",
                DiffChangeKind.Added => "DiffKindAdded",
                DiffChangeKind.Removed => "DiffKindRemoved",
                _ => "DiffKindModified"
            };

            return Services.ResourceServices.GetString(key);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
