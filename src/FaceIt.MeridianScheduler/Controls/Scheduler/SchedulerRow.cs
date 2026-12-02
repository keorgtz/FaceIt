using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MeridianUI.Controls.Scheduler
{
    public class SchedulerRow : Control
    {
        private static readonly Brush TodayBandBrush = CreateFrozenBrush(0xD6, 0xEB, 0xFF, 0x55);
        private static readonly Brush WeekendBandBrush = CreateFrozenBrush(0xEA, 0xF3, 0xFF, 0xFF);

        private static Brush CreateFrozenBrush(byte r, byte g, byte b, byte a)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        static SchedulerRow()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(SchedulerRow), new FrameworkPropertyMetadata(typeof(SchedulerRow)));
        }

        public static readonly DependencyProperty StartDateProperty =
            DependencyProperty.Register(nameof(StartDate), typeof(DateTime), typeof(SchedulerRow), new PropertyMetadata(DateTime.Today, OnPropertyChanged));

        public DateTime StartDate
        {
            get => (DateTime)GetValue(StartDateProperty);
            set => SetValue(StartDateProperty, value);
        }

        public static readonly DependencyProperty PixelsPerUnitProperty =
            DependencyProperty.Register(nameof(PixelsPerUnit), typeof(double), typeof(SchedulerRow), new PropertyMetadata(50.0, OnPropertyChanged));

        public double PixelsPerUnit
        {
            get => (double)GetValue(PixelsPerUnitProperty);
            set => SetValue(PixelsPerUnitProperty, value);
        }

        public static readonly DependencyProperty DaysInViewProperty =
            DependencyProperty.Register(nameof(DaysInView), typeof(int), typeof(SchedulerRow), new PropertyMetadata(7, OnPropertyChanged));

        public int DaysInView
        {
            get => (int)GetValue(DaysInViewProperty);
            set => SetValue(DaysInViewProperty, value);
        }

        public static readonly DependencyProperty GridLinesProperty =
            DependencyProperty.Register(nameof(GridLines), typeof(SchedulerGridLines), typeof(SchedulerRow), new PropertyMetadata(SchedulerGridLines.All, OnPropertyChanged));

        public SchedulerGridLines GridLines
        {
            get => (SchedulerGridLines)GetValue(GridLinesProperty);
            set => SetValue(GridLinesProperty, value);
        }

        public static readonly DependencyProperty LineThicknessProperty =
            DependencyProperty.Register(nameof(LineThickness), typeof(double), typeof(SchedulerRow), new PropertyMetadata(1.0, OnPropertyChanged));

        public double LineThickness
        {
            get => (double)GetValue(LineThicknessProperty);
            set => SetValue(LineThicknessProperty, value);
        }

        public static readonly DependencyProperty LineColorProperty =
            DependencyProperty.Register(nameof(LineColor), typeof(Brush), typeof(SchedulerRow), new PropertyMetadata(Brushes.LightGray, OnPropertyChanged));

        public Brush LineColor
        {
            get => (Brush)GetValue(LineColorProperty);
            set => SetValue(LineColorProperty, value);
        }


        private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as SchedulerRow)?.InvalidateVisual();

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            var todayBand = TryFindResource("ChipBrush") as Brush ?? TodayBandBrush;
            var weekendBand = TryFindResource("SoftBlueBrush") as Brush ?? WeekendBandBrush;

            // Draw Background Border (Bottom line)
            // Background Border is handled by ControlTemplate in Generic.xaml

            double pixelPerUnit = PixelsPerUnit;
            if (pixelPerUnit <= 0) pixelPerUnit = 50;

            // Weekend / Today bands — drawn regardless of grid line settings, mirrors SchedulerHeader
            DateTime current = StartDate.Date;
            for (int i = 0; i < DaysInView; i++)
            {
                double bandX = i * pixelPerUnit;
                bool isToday = current == DateTime.Today;
                bool isWeekend = current.DayOfWeek == DayOfWeek.Saturday || current.DayOfWeek == DayOfWeek.Sunday;

                if (isToday)
                {
                    drawingContext.DrawRectangle(todayBand, null, new Rect(bandX, 0, pixelPerUnit, ActualHeight));
                }
                else if (isWeekend)
                {
                    drawingContext.DrawRectangle(weekendBand, null, new Rect(bandX, 0, pixelPerUnit, ActualHeight));
                }

                current = current.AddDays(1);
            }

            if (GridLines != SchedulerGridLines.All && GridLines != SchedulerGridLines.Vertical)
                return;

            // Draw Vertical Grid Lines
            // Scale is dynamic, so we draw lines every pixelPerUnit up to ActualWidth
            
            var penGrid = new Pen(LineColor, LineThickness);
            penGrid.Freeze();

            // Limit drawing to the actual days in view
            double maxDrawWidth = pixelPerUnit * DaysInView;
            
            double x = pixelPerUnit; // Start after first day
            
            while (x < ActualWidth && x < maxDrawWidth + 0.1) // 0.1 tolerance
            {
                drawingContext.DrawLine(penGrid, new Point(x, 0), new Point(x, ActualHeight));
                x += pixelPerUnit;
            }
        }
    }
}
