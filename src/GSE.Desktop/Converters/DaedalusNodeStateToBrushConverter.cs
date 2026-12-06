using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using GSE.Daedalus.Graph;

namespace GSE.Desktop.Converters
{
    public sealed class DaedalusNodeKindToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not DaedalusNodeKind kind)
                return Brushes.Gray;

            return kind switch
            {
                DaedalusNodeKind.Quest => Application.Current?.TryFindResource("StatusRunningBrush") as Brush ?? Brushes.DodgerBlue,
                DaedalusNodeKind.Dialog => Application.Current?.TryFindResource("StatusModifiedBrush") as Brush ?? Brushes.Orange,
                DaedalusNodeKind.Npc => Application.Current?.TryFindResource("StatusSuccessBrush") as Brush ?? Brushes.MediumSeaGreen,
                DaedalusNodeKind.LogTopic => new SolidColorBrush(Color.FromRgb(168, 85, 247)),
                DaedalusNodeKind.Item => new SolidColorBrush(Color.FromRgb(20, 184, 166)),
                _ => Application.Current?.TryFindResource("StatusNeutralBrush") as Brush ?? Brushes.Gray
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
