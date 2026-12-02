using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using FaceIt.Application;
using FaceIt.Domain;

namespace FaceIt.Wpf;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-MX");
    private readonly AttendanceService _service;
    private readonly StationLicenseService _licensing;
    private readonly DispatcherTimer _ticker = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    public MainWindow(AttendanceService service, StationLicenseService licensing)
    {
        _service = service;
        _licensing = licensing;
        InitializeComponent();
        _ticker.Tick += (_, _) => UpdateClock();
        _statusTimer.Tick += (_, _) => ResetStatus();
        ApplyOptions();
        UpdateClock();
        _ticker.Start();
        Closed += (_, _) =>
        {
            _ticker.Stop();
            _statusTimer.Stop();
        };
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockHours.Text = now.ToString("HH:mm", Spanish);
        ClockSeconds.Text = now.ToString(":ss", Spanish);
        ClockDate.Text = now.ToString("dddd, d 'de' MMMM 'de' yyyy", Spanish);
    }

    private void ApplyOptions()
    {
        var options = _service.GetOptions();
        StationName.Text = options.StationName;
        Methods.Text = options.FaceEnabled
            ? "Identifícate con contraseña o con la webcam."
            : "Identifícate con tu usuario y contraseña.";
        ResetStatus();
    }

    private void ResetStatus()
    {
        _statusTimer.Stop();
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "MutedBrush");
        Status.Text = "Estación lista para recibir registros.";
    }

    private void MarkEntry(object sender, RoutedEventArgs e) => Mark(PunchKind.Entry);
    private void MarkExit(object sender, RoutedEventArgs e) => Mark(PunchKind.Exit);
    private void OpenAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void Mark(PunchKind kind)
    {
        if (!VerifyLicense())
            return;
        ResetStatus();
        var dialog = new CredentialsWindow(_service, CredentialsPurpose.Punch, kind) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Punch is not { } punch)
            return;

        var action = punch.Kind == PunchKind.Entry ? "Entrada registrada" : "Salida registrada";
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessBrush");
        Status.Text = $"{action} · {punch.DisplayName} · {punch.OccurredUtc.ToLocalTime():HH:mm:ss}";
        _statusTimer.Start();
    }

    private void OpenAdministration(object sender, RoutedEventArgs e)
    {
        if (!VerifyLicense())
            return;
        ResetStatus();
        var login = new CredentialsWindow(_service, CredentialsPurpose.Administrator) { Owner = this };
        if (login.ShowDialog() != true)
            return;

        try
        {
            new AdministrationWindow(_service, login.AdministratorName!, _licensing) { Owner = this }.ShowDialog();
        }
        finally
        {
            _service.CloseAdministration();
            if (VerifyLicense())
                ApplyOptions();
        }
    }

    private bool VerifyLicense()
    {
        if (_licensing.Status.CanUseAttendance)
            return true;
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "ErrorBrush");
        Status.Text = LicenseWindow.MessageFor(_licensing.Status);
        return false;
    }
}
