using System.Windows;
using FaceIt.Application;
using FaceIt.Domain;

namespace FaceIt.Wpf;

internal enum CredentialsPurpose { Setup, Administrator, Punch }

public partial class CredentialsWindow : Window
{
    private readonly AttendanceService _service;
    private readonly CredentialsPurpose _purpose;
    private readonly PunchKind _kind;
    private bool _busy;

    internal CredentialsWindow(AttendanceService service, CredentialsPurpose purpose, PunchKind kind = PunchKind.Entry)
    {
        _service = service;
        _purpose = purpose;
        _kind = kind;
        InitializeComponent();

        switch (purpose)
        {
            case CredentialsPurpose.Setup:
                HeadingText.Text = "Crear administrador";
                Description.Text = "Crea la primera cuenta para gestionar usuarios y configurar esta estación.";
                SubmitButton.Content = "Crear cuenta";
                NamePanel.Visibility = ConfirmationPanel.Visibility = Visibility.Visible;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                ShowInTaskbar = true;
                break;
            case CredentialsPurpose.Administrator:
                HeadingText.Text = "Administración";
                Description.Text = "Ingresa con una cuenta administradora.";
                SubmitButton.Content = "Iniciar sesión";
                break;
            case CredentialsPurpose.Punch:
                HeadingText.Text = kind == PunchKind.Entry ? "Marcar entrada" : "Marcar salida";
                Description.Text = "Identifícate para confirmar este registro.";
                SubmitButton.Content = "Confirmar con contraseña";
                FaceButton.Visibility = service.GetOptions().FaceEnabled ? Visibility.Visible : Visibility.Collapsed;
                break;
        }
        Title = HeadingText.Text;
        Loaded += (_, _) => (purpose == CredentialsPurpose.Setup ? DisplayName : Username).Focus();
        Closing += (_, args) => args.Cancel = _busy;
    }

    internal string? AdministratorName { get; private set; }
    internal AttendanceItem? Punch { get; private set; }

    private async void Submit(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        Error.Text = "";
        var username = Username.Text;
        var displayName = DisplayName.Text;
        var password = Password.Password;
        if (_purpose == CredentialsPurpose.Setup && password != Confirmation.Password)
        {
            Error.Text = "Las contraseñas deben coincidir.";
            Confirmation.Focus();
            return;
        }
        Password.Clear();
        Confirmation.Clear();
        SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                switch (_purpose)
                {
                    case CredentialsPurpose.Setup:
                        _service.SetUp(username, displayName, password);
                        break;
                    case CredentialsPurpose.Administrator:
                        AdministratorName = _service.OpenAdministration(username, password);
                        break;
                    case CredentialsPurpose.Punch:
                        Punch = _service.PunchWithPassword(username, password, _kind);
                        break;
                }
            });
            SetBusy(false);
            DialogResult = true;
        }
        catch (Exception error)
        {
            SetBusy(false);
            Error.Text = UiErrors.Message(error);
            Password.Focus();
        }
    }

    private void UseFace(object sender, RoutedEventArgs e)
    {
        Password.Clear();
        var dialog = new CameraWindow(HeadingText.Text + " con rostro", async (preview, token) =>
        {
            var result = await _service.PunchWithFaceAsync(_kind, preview, token);
            Punch = result.Punch;
        }) { Owner = this };
        if (dialog.ShowDialog() == true)
            DialogResult = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SubmitButton.IsEnabled = CancelButton.IsEnabled = FaceButton.IsEnabled = Username.IsEnabled =
            DisplayName.IsEnabled = Password.IsEnabled = Confirmation.IsEnabled = !busy;
    }
}
