using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FaceIt.Application;
using MeridianUI.Controls.Scheduler;

namespace FaceIt.Wpf;

public partial class AttendanceTimelineView : UserControl
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-MX");
    private readonly AttendanceService _service;
    private bool _loadingUsers;
    private int _request;

    internal AttendanceTimelineView(AttendanceService service)
    {
        _service = service;
        InitializeComponent();
        AnchorDate.SelectedDate = DateTime.Today;
        Loaded += LoadUsers;
        Unloaded += (_, _) => _request++;
    }

    private async void LoadUsers(object sender, RoutedEventArgs e)
    {
        _loadingUsers = true;
        try
        {
            var selectedId = (EmployeePicker.SelectedItem as EmployeeOption)?.User?.Id;
            var all = new EmployeeOption(null);
            var people = _service.ListUsers().Select(user => new EmployeeOption(user)).Prepend(all).ToArray();
            EmployeePicker.ItemsSource = people;
            EmployeePicker.SelectedItem = people.FirstOrDefault(option => option.User?.Id == selectedId) ?? all;
        }
        catch (Exception error)
        {
            ShowStatus(UiErrors.Message(error), "ErrorBrush");
            return;
        }
        finally
        {
            _loadingUsers = false;
        }
        await ReadTimeline();
    }

    private async void PeriodChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_loadingUsers)
            await ReadTimeline();
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await ReadTimeline();
    private void Previous(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next(object sender, RoutedEventArgs e) => Navigate(1);

    private async void Today(object sender, RoutedEventArgs e)
    {
        if (AnchorDate.SelectedDate == DateTime.Today)
            await ReadTimeline();
        else
            AnchorDate.SelectedDate = DateTime.Today;
    }

    private void Navigate(int direction)
    {
        var date = DateOnly.FromDateTime(AnchorDate.SelectedDate ?? DateTime.Today);
        try
        {
            var next = Month.IsChecked == true ? date.AddMonths(direction)
                : date.AddDays((Fortnight.IsChecked == true ? 15 : 7) * direction);
            AnchorDate.SelectedDate = next.ToDateTime(TimeOnly.MinValue);
        }
        catch (ArgumentOutOfRangeException)
        {
            ShowStatus("Selecciona una fecha dentro del calendario.", "ErrorBrush");
        }
    }

    private void InvalidDate(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        _request++;
        ShowStatus("Ingresa una fecha válida.", "ErrorBrush");
    }

    private (DateOnly Start, int Days) GetPeriod(DateTime date)
    {
        var day = DateOnly.FromDateTime(date);
        if (Month.IsChecked == true)
            return (new DateOnly(day.Year, day.Month, 1), DateTime.DaysInMonth(day.Year, day.Month));
        if (Fortnight.IsChecked == true)
            return (day, 15);
        var daysSinceMonday = ((int)day.DayOfWeek + 6) % 7;
        return (day.AddDays(-daysSinceMonday), 7);
    }

    private async Task ReadTimeline()
    {
        var request = ++_request;
        DayDetails.ItemsSource = null;
        WorkScheduler.Visibility = Visibility.Collapsed;
        if (EmployeePicker.SelectedItem is not EmployeeOption employee || AnchorDate.SelectedDate is not { } date)
        {
            ShowStatus("Selecciona una fecha para consultar la jornada.");
            return;
        }

        var (start, count) = GetPeriod(date);
        ShowStatus("Consultando jornada…");
        try
        {
            var timelines = await Task.Run(() => _service.GetEmployeeTimelines(employee.User?.Id, start, count));
            if (request != _request)
                return;

            var details = timelines.SelectMany(timeline => timeline.Days
                .Where(day => day.Segments.Count > 0 || day.UnmatchedExits.Count > 0)
                .Select(day => new TimelineDayRow(timeline.Employee, day)))
                .OrderBy(row => row.Day.Date).ToArray();
            ShowSchedule(timelines, start, count, details);
            DayDetails.ItemsSource = details;
            var total = TimeSpan.FromTicks(details.Sum(row => row.Day.Worked.Ticks));
            var hasOpen = details.Any(row => row.Day.Segments.Any(segment => segment.Exit is null));
            var summary = details.Length > 0 ? $"Total cerrado {FormatDuration(total)}" : "Sin registros en este periodo";
            if (employee.User is null)
                summary = $"{timelines.Count} {(timelines.Count == 1 ? "persona" : "personas")} · {summary}";
            if (hasOpen)
                summary += " · Salida pendiente en amarillo";
            ShowStatus($"{start.ToString("dd MMM yyyy", Spanish)} – {start.AddDays(count - 1).ToString("dd MMM yyyy", Spanish)} · {summary}");
        }
        catch (Exception error)
        {
            if (request == _request)
                ShowStatus(UiErrors.Message(error), "ErrorBrush");
        }
    }

    private void ShowSchedule(IReadOnlyList<EmployeeAttendanceTimeline> timelines, DateOnly start, int count, TimelineDayRow[] details)
    {
        WorkScheduler.Categories = timelines.Select(timeline => new SchedulerCategory
        {
            Id = timeline.Employee.Id.ToString(CultureInfo.InvariantCulture),
            Name = timeline.Employee.DisplayName,
            Subtitle = timeline.Employee.Username + (timeline.Employee.IsActive ? "" : " · Inactivo")
        }).ToArray();
        WorkScheduler.StartDate = start.ToDateTime(TimeOnly.MinValue);
        WorkScheduler.ViewType = count switch
        {
            7 => SchedulerViewType.Week,
            15 => SchedulerViewType.FifteenDays,
            _ => SchedulerViewType.Month
        };
        string ColorOf(string resourceKey) => ((SolidColorBrush)FindResource(resourceKey)).Color.ToString();
        var completedBackground = ColorOf("SelectionBrush");
        var completedAccent = ColorOf("AccentBrush");
        var completedForeground = ColorOf("TextBrush");
        var pendingBackground = ColorOf("PendingBrush");

        WorkScheduler.Items = details.SelectMany(row => row.Day.Segments.Select(segment =>
        {
            var midnight = row.Day.Date.ToDateTime(TimeOnly.MinValue);
            var pending = segment.Exit is null;
            return new SimpleSchedulerItem
            {
                CategoryId = row.Employee.Id.ToString(CultureInfo.InvariantCulture),
                StartDate = midnight.AddMinutes(segment.StartMinute),
                EndDate = midnight.AddMinutes(segment.EndMinute),
                Title = pending ? "Sin salida" : FormatDuration(segment.Duration),
                Subtitle = DescribeSegment(segment),
                Description = $"{row.EmployeeLabel}\nEntrada {segment.Entry:dd/MM/yyyy HH:mm:ss zzz} · " +
                    (segment.Exit is { } exit ? $"Salida {exit:dd/MM/yyyy HH:mm:ss zzz}" : "Sin salida"),
                BackgroundColor = pending ? pendingBackground : completedBackground,
                AccentColor = pending ? pendingBackground : completedAccent,
                ForegroundColor = pending ? Colors.Black.ToString() : completedForeground,
                SubtitleColor = pending ? Colors.Black.ToString() : completedForeground,
                Tag = row
            };
        })).ToArray();
        WorkScheduler.Visibility = Visibility.Visible;
        WorkScheduler.ScrollToStart();
    }

    private void ShowShift(object? sender, SchedulerItemEventArgs e)
    {
        if (e.Item is SimpleSchedulerItem { Tag: TimelineDayRow row })
        {
            DayDetails.SelectedItem = row;
            DayDetails.ScrollIntoView(row);
        }
    }

    private void ShowStatus(string message, string brush = "MutedBrush")
    {
        TimelineStatus.SetResourceReference(TextBlock.ForegroundProperty, brush);
        TimelineStatus.Text = message;
    }

    private static string FormatDuration(TimeSpan duration) => duration switch
    {
        { Ticks: 0 } => "0 h 00 min",
        { TotalMinutes: < 1 } => "< 1 min",
        _ => $"{(int)duration.TotalHours} h {duration.Minutes:00} min"
    };

    private sealed record EmployeeOption(UserSummary? User)
    {
        public string Label => User is { } user
            ? $"{user.DisplayName} ({user.Username}){(user.IsActive ? "" : " · Inactivo")}"
            : "Todos los empleados";
    }

    private static string DescribeSegment(AttendanceTimelineSegment segment)
    {
        var entry = segment.EntersOnDay ? $"Entrada {segment.Entry:HH:mm}" : $"Desde {segment.Entry:dd/MM HH:mm}";
        var exit = segment.Exit is { } end
            ? $"Salida {(segment.ExitsOnDay ? end.ToString("HH:mm", Spanish) : end.ToString("dd/MM HH:mm", Spanish))}"
            : "Sin salida";
        return $"{entry} · {exit}";
    }

    private sealed record TimelineDayRow(UserSummary Employee, AttendanceTimelineDay Day)
    {
        public string Label => Day.Date.ToString("ddd, dd MMM", Spanish);
        public string EmployeeLabel => $"{Employee.DisplayName} ({Employee.Username})";
        public string Total => Day.Segments.Count == 0 ? "—" : FormatDuration(Day.Worked);
        public string[] Labels { get; } = Day.Segments.Select(DescribeSegment)
            .Concat(Day.UnmatchedExits.Select(exit => $"Salida {exit:HH:mm} · Sin entrada")).ToArray();
    }
}
