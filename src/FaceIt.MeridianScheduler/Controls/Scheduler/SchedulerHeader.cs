using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerHeader : FrameworkElement
    {
        // SHE Blue palette (literal — this library ships its own defaults, mirrored from SHEndevour's ColorPalette.xaml)
        private static readonly Brush DayNameBrush = CreateFrozenBrush(0x6B, 0x72, 0x80);
        private static readonly Brush DayNumberBrush = CreateFrozenBrush(0x1A, 0x1A, 0x2E);
        private static readonly Brush MonthLabelBrush = CreateFrozenBrush(0x37, 0x41, 0x51);
        private static readonly Brush TodayAccentBrush = CreateFrozenBrush(0x1E, 0x90, 0xFF);
        private static readonly Brush TodayBandBrush = CreateFrozenBrush(0xD6, 0xEB, 0xFF);
        private static readonly Brush WeekendBandBrush = CreateFrozenBrush(0xEA, 0xF3, 0xFF);
        private static readonly Pen MonthSeparatorPen = CreateFrozenPen(0xD1, 0xD5, 0xDB, 1.0);

        private static Brush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static Pen CreateFrozenPen(byte r, byte g, byte b, double thickness)
        {
            var pen = new Pen(CreateFrozenBrush(r, g, b), thickness);
            pen.Freeze();
            return pen;
        }

        public static readonly DependencyProperty StartDateProperty =
            DependencyProperty.Register(nameof(StartDate), typeof(DateTime), typeof(SchedulerHeader), new PropertyMetadata(DateTime.Today, OnDateChanged));

        public DateTime StartDate
        {
            get => (DateTime)GetValue(StartDateProperty);
            set => SetValue(StartDateProperty, value);
        }

        public static readonly DependencyProperty ViewTypeProperty =
            DependencyProperty.Register(nameof(ViewType), typeof(SchedulerViewType), typeof(SchedulerHeader), new PropertyMetadata(SchedulerViewType.Fortnight, OnViewTypeChanged));

        public SchedulerViewType ViewType
        {
            get => (SchedulerViewType)GetValue(ViewTypeProperty);
            set => SetValue(ViewTypeProperty, value);
        }

        public static readonly DependencyProperty PixelsPerUnitProperty =
            DependencyProperty.Register(nameof(PixelsPerUnit), typeof(double), typeof(SchedulerHeader), new PropertyMetadata(50.0, OnDateChanged));

        public double PixelsPerUnit
        {
            get => (double)GetValue(PixelsPerUnitProperty);
            set => SetValue(PixelsPerUnitProperty, value);
        }

        public static readonly DependencyProperty GridLinesProperty =
            DependencyProperty.Register(nameof(GridLines), typeof(SchedulerGridLines), typeof(SchedulerHeader), new PropertyMetadata(SchedulerGridLines.All, OnViewTypeChanged));

        public SchedulerGridLines GridLines
        {
            get => (SchedulerGridLines)GetValue(GridLinesProperty);
            set => SetValue(GridLinesProperty, value);
        }

        private static void OnDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as SchedulerHeader)?.InvalidateVisual();
        private static void OnViewTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var header = (SchedulerHeader)d;
            header.InvalidateMeasure();
            header.InvalidateVisual();
        }

        protected override Size MeasureOverride(Size constraint)
        {
            double pixelPerUnit = PixelsPerUnit > 0 ? PixelsPerUnit : 50;
            int days = GetDaysToDraw(constraint.Width);
            double width = days * pixelPerUnit;
            double height = double.IsInfinity(constraint.Height) ? 50 : constraint.Height;
            return new Size(width, height);
        }

        private int GetDaysToDraw(double availableWidth)
        {
            DateTime start = StartDate;
            switch (ViewType)
            {
                case SchedulerViewType.Week: return 7;
                case SchedulerViewType.Fortnight: return 14;
                case SchedulerViewType.FifteenDays: return 15;
                case SchedulerViewType.Month: return DateTime.DaysInMonth(start.Year, start.Month);
                case SchedulerViewType.Year: return 365;
                default: 
                    // Fallback to fill available space
                    double pixelPerUnit = PixelsPerUnit > 0 ? PixelsPerUnit : 50;
                    if (double.IsInfinity(availableWidth)) availableWidth = 800; // default assumption
                    return Math.Max(30, (int)(availableWidth / pixelPerUnit) + 5);
            }
        }

        public static readonly DependencyProperty LineThicknessProperty =
            DependencyProperty.Register(nameof(LineThickness), typeof(double), typeof(SchedulerHeader), new PropertyMetadata(1.0, OnPropertyChanged));

        public double LineThickness
        {
            get => (double)GetValue(LineThicknessProperty);
            set => SetValue(LineThicknessProperty, value);
        }

        public static readonly DependencyProperty LineColorProperty =
            DependencyProperty.Register(nameof(LineColor), typeof(Brush), typeof(SchedulerHeader), new PropertyMetadata(Brushes.LightGray, OnPropertyChanged));

        public Brush LineColor
        {
            get => (Brush)GetValue(LineColorProperty);
            set => SetValue(LineColorProperty, value);
        }

        private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as SchedulerHeader)?.InvalidateVisual();

        protected override void OnRender(DrawingContext drawingContext)
        {
            // No Background draw needed, parent handles it
            
            double pixelPerUnit = PixelsPerUnit > 0 ? PixelsPerUnit : 50;
            int daysToDraw = GetDaysToDraw(ActualWidth);

            var typeFace = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var typeFaceBold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var culture = System.Windows.Markup.XmlLanguage.GetLanguage(this.Language.IetfLanguageTag).GetSpecificCulture();
            var dpi = VisualTreeHelper.GetDpi(this);

            double x = 0;
            double height = ActualHeight;

            // Adjust dayRowHeight to be at least 35 or 60% of height to fit Name + Number
            double dayRowHeight = Math.Max(35, height * 0.6);
            if (dayRowHeight > height) dayRowHeight = height; // functionality safety

            double monthRowHeight = Math.Max(0, height - dayRowHeight);

            // Pens
            var penLine = new Pen(LineColor, LineThickness);
            penLine.Freeze();
            var penMonth = TryFindResource("LineBrush") is Brush monthLine ? new Pen(monthLine, 1) : MonthSeparatorPen;
            var penBorder = new Pen(LineColor, LineThickness);
            penBorder.Freeze();
            var dayName = TryFindResource("MutedBrush") as Brush ?? DayNameBrush;
            var dayNumber = TryFindResource("TextBrush") as Brush ?? DayNumberBrush;
            var monthLabel = TryFindResource("TextBrush") as Brush ?? MonthLabelBrush;
            var todayAccent = TryFindResource("LinkBrush") as Brush ?? TodayAccentBrush;
            var todayBand = TryFindResource("SelectionBrush") as Brush ?? TodayBandBrush;
            var weekendBand = TryFindResource("SoftBlueBrush") as Brush ?? WeekendBandBrush;

            bool showVertical = GridLines == SchedulerGridLines.All || GridLines == SchedulerGridLines.Vertical;
            bool showHorizontal = GridLines == SchedulerGridLines.All || GridLines == SchedulerGridLines.Horizontal;

            if (showHorizontal)
            {
                drawingContext.DrawLine(penBorder, new Point(0, height), new Point(ActualWidth, height)); // Bottom border
            }

            // --- Pre-calculate Global Day Name Format ---
            // 0 = Full, 1 = Short, 2 = Initial
            int globalDayNameFormat = 0; 
            
            // Measure widest day name to enforce consistency
            double maxFullWidth = 0;
            double maxShortWidth = 0;
            
            // Check all 7 days to find the "worst case" width
            // We use an arbitrary start date (Monday) and iterate 7 days
            DateTime sampleDate = new DateTime(2024, 1, 1); // Monday
            for (int d = 0; d < 7; d++)
            {
                 string f = sampleDate.ToString("dddd", culture);
                 string s = sampleDate.ToString("ddd", culture);
                 
                 var ftFull = new FormattedText(f, culture, FlowDirection.LeftToRight, typeFace, 11, Brushes.Gray, dpi.PixelsPerDip);
                 if (ftFull.Width > maxFullWidth) maxFullWidth = ftFull.Width;

                 var ftShort = new FormattedText(s, culture, FlowDirection.LeftToRight, typeFace, 11, Brushes.Gray, dpi.PixelsPerDip);
                 if (ftShort.Width > maxShortWidth) maxShortWidth = ftShort.Width;
                 
                 sampleDate = sampleDate.AddDays(1);
            }

            // Determine format based on max width vs available space (minus padding)
            if (maxFullWidth > pixelPerUnit - 4)
            {
                globalDayNameFormat = 1; // Fallback to Short
                if (maxShortWidth > pixelPerUnit - 4)
                {
                    globalDayNameFormat = 2; // Fallback to Initial
                }
            }

            DateTime current = StartDate;
            DateTime? currentMonth = null;
            double monthStartX = 0;

            for (int i = 0; i < daysToDraw; i++)
            {
                bool isToday = current.Date == DateTime.Today;
                bool isWeekend = current.DayOfWeek == DayOfWeek.Saturday || current.DayOfWeek == DayOfWeek.Sunday;

                // --- Weekend / Today background bands (drawn before lines and text) ---
                if (isToday)
                {
                    drawingContext.DrawRectangle(todayBand, null, new Rect(x, 0, pixelPerUnit, height));
                }
                else if (isWeekend)
                {
                    drawingContext.DrawRectangle(weekendBand, null, new Rect(x, monthRowHeight, pixelPerUnit, dayRowHeight));
                }

                // Draw Day Line
                if (showVertical)
                {
                    drawingContext.DrawLine(penLine, new Point(x, monthRowHeight), new Point(x, height));
                }

                // --- Day Name Logic ---
                string dayDisplayText = string.Empty;
                switch (globalDayNameFormat)
                {
                    case 0: // Full
                        dayDisplayText = current.ToString("dddd", culture);
                        break;
                    case 1: // Short
                        dayDisplayText = current.ToString("ddd", culture);
                        break;
                    case 2: // Initial
                        var full = current.ToString("dddd", culture);
                        if (full.Length > 0) dayDisplayText = full.Substring(0, 1).ToUpper(culture);
                        break;
                }

                // Capitalize first letter (common for Spanish if not Initial)
                if (dayDisplayText.Length > 1) 
                    dayDisplayText = char.ToUpper(dayDisplayText[0], culture) + dayDisplayText.Substring(1);
                else if (globalDayNameFormat != 2) // if it's short but 1 char (rare), still upper
                    dayDisplayText = dayDisplayText.ToUpper(culture);

                // Prepare Day Name Text (muted, smaller; accent color if today)
                var nameText = new FormattedText(dayDisplayText, culture, FlowDirection.LeftToRight, typeFace, 11,
                    isToday ? todayAccent : dayName, dpi.PixelsPerDip);

                // Draw Name
                double yName = monthRowHeight + 2;

                // Manual Centering: x + (CellWidth - TextWidth) / 2
                drawingContext.DrawText(nameText, new Point(x + (pixelPerUnit - nameText.Width) / 2, yName));

                // --- Day Number Logic (bold + accent color if today) ---
                var dayTextStr = current.Day.ToString();
                var dayText = new FormattedText(dayTextStr, culture, FlowDirection.LeftToRight,
                    isToday ? typeFaceBold : typeFace, 12,
                    isToday ? todayAccent : dayNumber, dpi.PixelsPerDip);

                // Draw Number below Name
                double yNumber = yName + nameText.Height; // + 0 spacing
                drawingContext.DrawText(dayText, new Point(x + (pixelPerUnit - dayText.Width) / 2, yNumber));

                // Check Month
                if (currentMonth == null || current.Month != currentMonth.Value.Month)
                {
                    if (currentMonth.HasValue && showVertical)
                    {
                        // Close previous month (Draw line)
                        drawingContext.DrawLine(penMonth, new Point(x, 0), new Point(x, monthRowHeight)); 
                    }
                    
                    // Determine available width for this month segment
                    int daysInMonth = DateTime.DaysInMonth(current.Year, current.Month);
                    int remainingDaysInMonth = daysInMonth - current.Day + 1;
                    int remainingDaysInView = daysToDraw - i;
                    int visibleDays = Math.Min(remainingDaysInMonth, remainingDaysInView);
                    double availableWidth = visibleDays * pixelPerUnit;

                    // Header Dynamic Text Logic
                    string[] formats = { "MMMM yyyy", "MMM yyyy", "MMM yy" };
                    FormattedText bestFormattedText = null;

                    foreach (var fmt in formats)
                    {
                        var raw = current.ToString(fmt, culture);
                        if (culture.TwoLetterISOLanguageName == "es" && raw.Length > 0)
                            raw = char.ToUpper(raw[0]) + raw.Substring(1);

                        var ft = new FormattedText(raw, culture, FlowDirection.LeftToRight, typeFace, 14, monthLabel, dpi.PixelsPerDip);
                        bestFormattedText = ft; // Keep current as candidate/fallback

                        if (ft.Width < availableWidth - 10) break; // 5px padding each side means avail-10
                    }

                    // Draw with Clip to ensure no spill
                    if (bestFormattedText != null) 
                    {
                        drawingContext.PushClip(new RectangleGeometry(new Rect(x, 0, availableWidth, monthRowHeight)));
                        drawingContext.DrawText(bestFormattedText, new Point(x + 5, (monthRowHeight - bestFormattedText.Height) / 2));
                        drawingContext.Pop();
                    }
                    
                    if (showVertical)
                    {
                        drawingContext.DrawLine(penMonth, new Point(x, 0), new Point(x, monthRowHeight));
                    }

                    currentMonth = current;
                    monthStartX = x;
                }

                x += pixelPerUnit;
                current = current.AddDays(1);
            }
            
            // Final line
            if (showVertical)
            {
                drawingContext.DrawLine(penLine, new Point(x, monthRowHeight), new Point(x, height));
                drawingContext.DrawLine(penMonth, new Point(x, 0), new Point(x, monthRowHeight));
            }
        }
    }
}
