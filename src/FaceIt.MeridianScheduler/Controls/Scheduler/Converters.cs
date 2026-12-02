using System.Globalization;
using System.Windows.Data;

namespace MeridianUI.Controls.Scheduler
{
    public class SubtractConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && double.TryParse(parameter?.ToString(), out double p))
            {
                return d - p;
            }
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class HeightToVisibilityConverter : IValueConverter
    {
        public double Threshold { get; set; } = 40.0;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double h)
            {
                double threshold = Threshold;
                if (parameter != null && double.TryParse(parameter.ToString(), out double p))
                {
                    threshold = p;
                }
                
                return h >= threshold ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            }
            return System.Windows.Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class HeightToFontSizeConverter : IValueConverter, IMultiValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double h && double.TryParse(parameter?.ToString(), out double referenceSize))
            {
                // Logic: 
                // Scale linearly based on item height.
                // Assume 'referenceSize' (e.g. 12 or 10) is the desired size for a standard RowHeight of 40.0.
                // Ratio = referenceSize / 40.0.
                
                double ratio = referenceSize / 40.0;
                double ideal = h * ratio;
                
                // Ensure a reasonable minimum for readability
                if (ideal < 6) return 6.0;
                
                return ideal;
            }
            return 12.0;
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            // values[0] = ActualHeight
            // values[1] = MinItemTitleSize
            
            if (values.Length >= 2 && values[0] is double h && values[1] is double minTitleSize)
            {
                double referenceSize = 12.0;
                if (parameter != null) double.TryParse(parameter.ToString(), out referenceSize);

                double ratio = referenceSize / 40.0;
                double ideal = h * ratio;

                double defaultMin = 6.0;
                double activeMin = minTitleSize > 0 ? minTitleSize : defaultMin;

                return Math.Max(ideal, activeMin);
            }
            return 12.0;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class FontSizeSelectorConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            // values[0] = CategoryFontSize (specific)
            // values[1] = Control.FontSize (inherited/fallback)
            
            if (values.Length >= 2)
            {
                if (values[0] is double specific && specific > 0)
                {
                    return specific;
                }
                if (values[1] is double fallback)
                {
                    return fallback;
                }
            }
            return 12.0;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class GridLinesToThicknessMultiConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length >= 2 && values[0] is SchedulerGridLines gridLines && values[1] is double thickness)
            {
                string param = parameter as string ?? string.Empty;

                bool showVertical = gridLines == SchedulerGridLines.All || gridLines == SchedulerGridLines.Vertical;
                bool showHorizontal = gridLines == SchedulerGridLines.All || gridLines == SchedulerGridLines.Horizontal;

                if (param == "Bottom")
                {
                    // For SchedulerRow container border (separates rows)
                    return showHorizontal ? new System.Windows.Thickness(0, 0, 0, thickness) : new System.Windows.Thickness(0);
                }
                else if (param == "Right+Bottom")
                {
                    // For Category Item border
                    // Right = Vertical separator
                    // Bottom = Horizontal separator
                    double right = showVertical ? thickness : 0;
                    double bottom = showHorizontal ? thickness : 0;
                    return new System.Windows.Thickness(0, 0, right, bottom);
                }
                else if (param == "TopLeft")
                {
                   // For Top-Left corner border.
                   // Usually has Right(vertical) and Bottom(header line = horizontal)
                   double right = showVertical ? thickness : 0;
                   double bottom = showHorizontal ? thickness : 0;
                   return new System.Windows.Thickness(0, 0, right, bottom);
                }
            }
            return new System.Windows.Thickness(0);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return string.IsNullOrWhiteSpace(value as string) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class DoubleToFontWeightConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d)
            {
                int weight = (int)Math.Clamp(d, 1, 999);
                return System.Windows.FontWeight.FromOpenTypeWeight(weight);
            }
            return System.Windows.FontWeights.Normal;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    // static helper for XAML access
    public static class Converters
    {
        public static SubtractConverter SubtractConverter = new SubtractConverter();
        public static HeightToVisibilityConverter HeightToVisibilityConverter = new HeightToVisibilityConverter();
        public static HeightToFontSizeConverter HeightToFontSizeConverter = new HeightToFontSizeConverter();
        public static FontSizeSelectorConverter FontSizeSelectorConverter = new FontSizeSelectorConverter();
        public static GridLinesToThicknessMultiConverter GridLinesToThicknessMultiConverter = new GridLinesToThicknessMultiConverter();
        public static DoubleToFontWeightConverter DoubleToFontWeightConverter = new DoubleToFontWeightConverter();
        public static StringToVisibilityConverter StringToVisibilityConverter = new StringToVisibilityConverter();
    }
}
