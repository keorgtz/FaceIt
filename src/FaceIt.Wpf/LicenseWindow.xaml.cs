using System.Diagnostics;
using System.Windows;
using FaceIt.Application;

namespace FaceIt.Wpf;

public partial class LicenseWindow : Window
{
    private readonly StationLicenseService _licensing;
    private bool _busy;

    internal bool IsConsulting => _busy;
    internal bool ClosedFromBlockedDialog { get; private set; }

    internal LicenseWindow(StationLicenseService licensing)
    {
        _licensing = licensing;
        InitializeComponent();
        InstallationCode.Text = licensing.InstallationCode;
        CompanyId.Text = licensing.CompanyId ?? "";
        Credentials.IsExpanded = !licensing.HasIntegrationCredential || licensing.Status.State == LicenseState.Unauthorized;
        ShowStatus(licensing.Status);
        Loaded += (_, _) => CompanyId.Focus();
        Closing += (_, args) => args.Cancel = _busy;
    }

    internal static string MessageFor(LicenseStatus status) => status.State switch
    {
        LicenseState.Active => $"Licencia activa · {status.Grant!.CustomerName}\nVence el {status.Grant.ExpiresUtc.ToLocalTime():dd/MM/yyyy HH:mm}.",
        LicenseState.ActiveOffline => $"Licencia vigente guardada · {status.Grant!.CustomerName}\nVence el {status.Grant.ExpiresUtc.ToLocalTime():dd/MM/yyyy HH:mm}.",
        LicenseState.CredentialRequired => "Ingresa la clave de integración del licenciador web.",
        LicenseState.Unauthorized => "El licenciador rechazó la credencial de integración. Revisa la clave de API.",
        LicenseState.NotFound => "No hay una licencia activa para esta empresa y este código de instalación.",
        LicenseState.Expired => "La licencia de Endevour FaceIt venció. Comunícate con soporte técnico de KeorSoft.",
        LicenseState.Revoked => "La licencia de Endevour FaceIt fue revocada. Comunícate con soporte técnico de KeorSoft.",
        LicenseState.WrongInstallation => "La licencia corresponde a otro equipo o producto. Comparte el código de instalación con soporte técnico.",
        LicenseState.Rejected => "No se pudo confirmar la licencia. Revisa el identificador de empresa o comunícate con soporte técnico.",
        LicenseState.Unavailable => "No se pudo conectar con el licenciador. Revisa la conexión y vuelve a consultar.",
        LicenseState.StorageError => "Windows no pudo guardar la licencia. Revisa los permisos de la carpeta de FaceIt.",
        _ => "Activa una licencia para usar el reloj checador."
    };

    private async void Activate(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        _busy = true;
        ActivateButton.IsEnabled = CloseButton.IsEnabled = CompanyId.IsEnabled = Credentials.IsEnabled = false;
        LicenseInfo.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
        LicenseInfo.Text = "Consultando el licenciador…";
        var company = CompanyId.Text;
        var key = IntegrationKey.Password;
        IntegrationKey.Clear();
        try
        {
            var result = await _licensing.ActivateAsync(company, key);
            if (LicenseBlockedWindow.Handles(result))
            {
                var recovery = new LicenseBlockedWindow(_licensing, result, company, key) { Owner = this, ShowInTaskbar = false };
                var recovered = recovery.ShowDialog() == true;
                ClosedFromBlockedDialog = !recovered;
                _busy = false;
                DialogResult = recovered;
                return;
            }
            ShowStatus(result);
            if (result.State is LicenseState.Unauthorized or LicenseState.CredentialRequired)
                Credentials.IsExpanded = true;
            if (result.CanUseAttendance)
            {
                _busy = false;
                DialogResult = true;
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning("FaceIt license activation: {0}", error.GetType().Name);
            ShowStatus(new LicenseStatus(LicenseState.Unavailable));
        }
        finally
        {
            _busy = false;
            ActivateButton.IsEnabled = CloseButton.IsEnabled = CompanyId.IsEnabled = Credentials.IsEnabled = true;
        }
    }

    private void ShowStatus(LicenseStatus status)
    {
        LicenseInfo.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            status.CanUseAttendance ? "SuccessBrush" : "TextBrush");
        LicenseInfo.Text = MessageFor(status);
    }

    private void CopyCode(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_licensing.InstallationCode);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            InstallationCode.Focus();
            InstallationCode.SelectAll();
        }
    }
}
