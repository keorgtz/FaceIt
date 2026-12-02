using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using FaceIt.Application;

namespace FaceIt.Wpf;

public partial class LicenseBlockedWindow : Window
{
    private readonly StationLicenseService _licensing;
    private readonly string? _companyId;
    private readonly string? _apiKey;
    private CancellationTokenSource? _request;
    private bool _closed;

    internal LicenseBlockedWindow(StationLicenseService licensing, LicenseStatus status, string? companyId = null,
        string? apiKey = null)
    {
        _licensing = licensing;
        _companyId = companyId ?? status.Grant?.CompanyId ?? licensing.CompanyId;
        _apiKey = apiKey;
        InitializeComponent();
        InstallationCode.Text = licensing.InstallationCode;
        ShowReason(status.State);
        Closed += (_, _) =>
        {
            _closed = true;
            _request?.Cancel();
        };
    }

    internal static bool Handles(LicenseStatus status) => status.State is LicenseState.Expired or LicenseState.Revoked;

    private async void Retry(object sender, RoutedEventArgs e)
    {
        if (_request is not null)
            return;
        if (string.IsNullOrWhiteSpace(_companyId))
        {
            SetRetryInfo("Soporte técnico necesita configurar el identificador de tu empresa.", "ErrorBrush");
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        RetryButton.IsEnabled = false;
        SetRetryInfo("Consultando licencia…", "MutedBrush");
        try
        {
            var status = await _licensing.ActivateAsync(_companyId, _apiKey, request.Token);
            if (_closed)
                return;
            if (status.CanUseAttendance)
            {
                DialogResult = true;
                return;
            }

            if (Handles(status))
                ShowReason(status.State);
            SetRetryInfo(RetryMessage(status), "ErrorBrush");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning("FaceIt license retry: {0}", error.GetType().Name);
            if (!_closed)
                SetRetryInfo("No se pudo completar la consulta. Vuelve a intentarlo.", "ErrorBrush");
        }
        finally
        {
            _request = null;
            if (!_closed)
                RetryButton.IsEnabled = true;
        }
    }

    private void ShowReason(LicenseState state)
    {
        var revoked = state == LicenseState.Revoked;
        Title = HeadingText.Text = revoked ? "Licencia revocada" : "Licencia vencida";
        ReasonText.Text = revoked
            ? "La licencia de Endevour FaceIt fue revocada y el reloj checador está bloqueado."
            : "La licencia de Endevour FaceIt venció y el reloj checador está bloqueado.";
    }

    private static string RetryMessage(LicenseStatus status) => status.State switch
    {
        LicenseState.Expired or LicenseState.Revoked or LicenseState.NotFound => "La licencia aún no está activa.",
        LicenseState.CredentialRequired or LicenseState.Unauthorized => "Soporte técnico necesita revisar la configuración de la licencia.",
        _ => LicenseWindow.MessageFor(status)
    };

    private void SetRetryInfo(string text, string brush)
    {
        RetryInfo.SetResourceReference(TextBlock.ForegroundProperty, brush);
        RetryInfo.Text = text;
    }
}
