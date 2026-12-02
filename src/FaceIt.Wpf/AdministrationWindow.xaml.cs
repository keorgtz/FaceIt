using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FaceIt.Application;
using FaceIt.Domain;

namespace FaceIt.Wpf;

public partial class AdministrationWindow : Window
{
    private readonly AttendanceService _service;
    private readonly StationLicenseService _licensing;
    private UserRow[] _people = [];
    private AttendanceCardRow[] _recentPunches = [];
    private bool _saving;

    internal AdministrationWindow(AttendanceService service, string administrator, StationLicenseService licensing)
    {
        _service = service;
        _licensing = licensing;
        InitializeComponent();
        SessionName.Text = $"Sesión de {administrator}";
        Closing += (_, args) => args.Cancel = _saving || ReportsTab.Content is AttendanceReportsView { IsBusy: true };
        FillEditor(null);
        RefreshUsers();
        ReadOptions();
        RefreshAttendance();
        TimelineTab.Content = new AttendanceTimelineView(service);
        ReportsTab.Content = new AttendanceReportsView(service);
    }

    private void RefreshUsers(int? userId = null)
    {
        _people = _service.ListUsers().Select(user => new UserRow(user)).ToArray();
        if (_people.FirstOrDefault(row => row.User.Id == userId) is { } saved && !MatchesUser(saved))
        {
            UserSearch.Clear();
            UserState.SelectedIndex = 0;
        }
        ApplyUserFilters(userId);
    }

    private void UserFiltersChanged(object sender, RoutedEventArgs e)
    {
        if (Users is not null)
            ApplyUserFilters((Users.SelectedItem as UserRow)?.User.Id);
    }

    private bool MatchesUser(UserRow row) => (UserState.SelectedIndex switch
    {
        1 => row.User.IsActive,
        2 => !row.User.IsActive,
        _ => true
    }) && (ContainsText(row.Name, UserSearch.Text) || ContainsText(row.Username, UserSearch.Text));

    private void ApplyUserFilters(int? userId)
    {
        var matches = _people.Where(MatchesUser).ToArray();
        var selected = matches.FirstOrDefault(row => row.User.Id == userId);
        var previous = Users.SelectedItem as UserRow;
        Users.SelectionChanged -= UserSelected;
        Users.ItemsSource = matches;
        Users.SelectedItem = selected;
        Users.SelectionChanged += UserSelected;
        if (!ReferenceEquals(previous, selected))
            FillEditor(selected?.User);
        UsersFeedback.Text = matches.Length == 0 ? "No hay usuarios con estos filtros." : $"{matches.Length} de {_people.Length} usuarios";
    }

    private void UserSelected(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
            FillEditor((Users.SelectedItem as UserRow)?.User);
    }

    private void NewUser(object sender, RoutedEventArgs e)
    {
        Users.SelectedItem = null;
        FillEditor(null);
        DisplayName.Focus();
    }

    private void FillEditor(UserSummary? user)
    {
        EditorTitle.Text = user is null ? "Nuevo usuario" : "Editar usuario";
        DisplayName.Text = user?.DisplayName ?? "";
        Username.Text = user?.Username ?? "";
        Password.Clear();
        PasswordLabel.Content = user is null ? "_Contraseña" : "Nueva _contraseña";
        PasswordHint.Text = user is null ? "Mínimo 2 caracteres." : "Déjala vacía para conservarla o escribe al menos 2 caracteres.";
        Administrator.IsChecked = user?.Role == UserRole.Administrator;
        Employee.IsChecked = Administrator.IsChecked != true;
        ActivePerson.IsChecked = user?.IsActive ?? true;
        FaceStatus.Text = user switch
        {
            null => "Guarda el usuario para registrar su rostro.",
            { HasFace: true } => "Rostro registrado.",
            _ => "Rostro pendiente de registro."
        };
        EnrollButton.IsEnabled = user is { IsActive: true };
        RemoveButton.IsEnabled = user is { HasFace: true };
        UserFeedback.Text = "";
    }

    private async void SavePerson(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;
        var request = new SaveUser((Users.SelectedItem as UserRow)?.User.Id,
            Username.Text, DisplayName.Text, Password.Password,
            Administrator.IsChecked == true ? UserRole.Administrator : UserRole.Employee, ActivePerson.IsChecked == true);
        Password.Clear();
        UserFeedback.Text = "";
        _saving = true;
        Tabs.IsEnabled = CloseSession.IsEnabled = false;
        try
        {
            var person = await Task.Run(() => _service.SaveUser(request));
            RefreshUsers(person.Id);
            Feedback(UserFeedback, "Usuario guardado.", true);
        }
        catch (Exception error)
        {
            Feedback(UserFeedback, UiErrors.Message(error), false);
        }
        finally
        {
            _saving = false;
            Tabs.IsEnabled = CloseSession.IsEnabled = true;
        }
    }

    private void EnrollFace(object sender, RoutedEventArgs e)
    {
        if (Users.SelectedItem is not UserRow { User: { IsActive: true } user })
            return;
        if (!_service.GetOptions().FaceEnabled)
        {
            Feedback(UserFeedback, "Habilita el reconocimiento facial en Configuración.", false);
            return;
        }

        var action = user.HasFace ? "Reemplazar el rostro" : "Registrar rostro";
        if (MessageBox.Show(this, $"Confirma que {user.DisplayName} está frente a la webcam y acepta el registro.",
                action, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        var processor = "";
        var dialog = new CameraWindow(action, async (preview, token) =>
            processor = await _service.EnrollFaceAsync(user.Id, preview, token)) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        RefreshUsers(user.Id);
        Feedback(UserFeedback, $"Rostro guardado · {processor}", true);
    }

    private void RemoveFace(object sender, RoutedEventArgs e)
    {
        if (Users.SelectedItem is not UserRow { User: { HasFace: true } user })
            return;
        if (MessageBox.Show(this, $"¿Quieres quitar el rostro registrado de {user.DisplayName}?", "Quitar rostro",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            _service.RemoveFace(user.Id);
            RefreshUsers(user.Id);
            Feedback(UserFeedback, "Rostro eliminado.", true);
        }
        catch (Exception error)
        {
            Feedback(UserFeedback, UiErrors.Message(error), false);
        }
    }

    private void ReadOptions()
    {
        var settings = _service.GetOptions();
        StationName.Text = settings.StationName;
        EnableFace.IsChecked = settings.FaceEnabled;
        PopulateCameras(settings.CameraDeviceId is null
            ? DefaultCamera(settings.CameraIndex)
            : new CameraChoice(settings.CameraDeviceName!, settings.CameraDeviceId, settings.CameraDeviceName, 0));
        GpuIndex.Text = settings.GpuIndex.ToString(CultureInfo.InvariantCulture);
        Similarity.Value = settings.MinimumSimilarity * 100;
        Gpu.IsChecked = settings.Processor == FaceProcessor.Gpu;
        Cpu.IsChecked = Gpu.IsChecked != true;
        DarkTheme.IsChecked = settings.Theme == StationTheme.Dark;
        LightTheme.IsChecked = DarkTheme.IsChecked != true;
    }

    private void SaveOptions(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ReadOptionsForm();
            _service.SaveOptions(settings);
            App.ApplyTheme(settings.Theme);
            ReadOptions();
            Feedback(OptionsFeedback, "Configuración guardada.", true);
        }
        catch (Exception error)
        {
            Feedback(OptionsFeedback, UiErrors.Message(error), false);
        }
    }

    private void TestCamera(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ReadOptionsForm();
            var processor = "";
            var dialog = new CameraWindow("Probar webcam", async (preview, token) =>
                processor = await _service.TestCameraAsync(settings, preview, token)) { Owner = this };
            if (dialog.ShowDialog() == true)
                Feedback(OptionsFeedback, $"Captura correcta · {processor}", true);
        }
        catch (Exception error)
        {
            Feedback(OptionsFeedback, UiErrors.Message(error), false);
        }
    }

    private StationOptions ReadOptionsForm()
    {
        if (!int.TryParse(GpuIndex.Text, out var gpuIndex))
            throw new AttendanceException("Ingresa un índice de GPU entre 0 y 15.");
        var camera = CameraPicker.SelectedItem as CameraChoice ?? DefaultCamera(0);
        return new StationOptions(StationName.Text, EnableFace.IsChecked == true, camera.LegacyIndex,
            Similarity.Value / 100, Gpu.IsChecked == true ? FaceProcessor.Gpu : FaceProcessor.Cpu, gpuIndex,
            DarkTheme.IsChecked == true ? StationTheme.Dark : StationTheme.Light, camera.DeviceId, camera.DeviceName);
    }

    private void RefreshCameras(object sender, RoutedEventArgs e) =>
        PopulateCameras(CameraPicker.SelectedItem as CameraChoice ?? DefaultCamera(0));

    private void PopulateCameras(CameraChoice selected)
    {
        var choices = new List<CameraChoice> { DefaultCamera(0) };
        try
        {
            var devices = _service.ListCameras();
            foreach (var group in devices.GroupBy(device => device.Name, StringComparer.OrdinalIgnoreCase))
            {
                var duplicates = group.Count() > 1;
                var number = 1;
                foreach (var device in group)
                {
                    var label = duplicates ? $"{device.Name} ({number++})" : device.Name;
                    choices.Add(new CameraChoice(label, device.Id, device.Name, 0));
                }
            }
            CameraListHint.Text = devices.Count == 0 ? "Windows no detectó webcams. Conecta una y actualiza la lista." : "";
        }
        catch (Exception error)
        {
            CameraListHint.Text = UiErrors.Message(error);
        }
        CameraListHint.Visibility = CameraListHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var current = choices.FirstOrDefault(choice => choice.LegacyIndex == selected.LegacyIndex &&
            StringComparer.OrdinalIgnoreCase.Equals(choice.DeviceId, selected.DeviceId));
        if (current is null)
        {
            current = selected.DeviceId is null ? selected : selected with { Label = $"{selected.DeviceName} (no disponible)" };
            choices.Add(current);
        }
        CameraPicker.ItemsSource = choices;
        CameraPicker.SelectedItem = current;
    }

    private static CameraChoice DefaultCamera(int index) => new(
        index == 0 ? "Automática (primera webcam)" : $"Configuración anterior (posición {index + 1})", null, null, index);

    private void ReloadAttendance(object sender, RoutedEventArgs e) => RefreshAttendance();

    private void RefreshAttendance()
    {
        try
        {
            var usernames = _people.ToDictionary(row => row.User.Id, row => row.Username);
            _recentPunches = _service.ListRecentPunches().Select(punch => new AttendanceCardRow(punch.DisplayName,
                usernames.GetValueOrDefault(punch.UserId), DateTime.SpecifyKind(punch.OccurredUtc, DateTimeKind.Utc).ToLocalTime(),
                punch.Kind, punch.Method)).ToArray();
            ApplyAttendanceFilters();
        }
        catch (Exception error)
        {
            Feedback(AttendanceFeedback, UiErrors.Message(error), false);
        }
    }

    private void AttendanceFiltersChanged(object sender, RoutedEventArgs e)
    {
        if (Attendance is not null)
            ApplyAttendanceFilters();
    }

    private void ApplyAttendanceFilters()
    {
        PunchKind? movement = AttendanceMovement.SelectedIndex switch { 1 => PunchKind.Entry, 2 => PunchKind.Exit, _ => null };
        var rows = _recentPunches.Where(row => (movement is null || row.Kind == movement) &&
            (ContainsText(row.DisplayName, AttendanceSearch.Text) || ContainsText(row.Username ?? "", AttendanceSearch.Text))).ToArray();
        Attendance.ItemsSource = rows;
        AttendanceFeedback.Text = rows.Length == 0 ? "No hay registros recientes con estos filtros."
            : $"{rows.Length} de {_recentPunches.Length} registros recientes";
        AttendanceFeedback.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
    }

    private static bool ContainsText(string value, string search) => CultureInfo.GetCultureInfo("es-MX").CompareInfo
        .IndexOf(value, search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void CloseAdministration(object sender, RoutedEventArgs e) => Close();

    private void OpenLicense(object sender, RoutedEventArgs e)
    {
        var dialog = new LicenseWindow(_licensing) { Owner = this, ShowInTaskbar = false };
        dialog.ShowDialog();
        if (!_licensing.Status.CanUseAttendance)
        {
            if (dialog.ClosedFromBlockedDialog)
                System.Windows.Application.Current.Shutdown();
            else
                Close();
        }
    }

    private static void Feedback(TextBlock target, string message, bool success)
    {
        target.SetResourceReference(TextBlock.ForegroundProperty, success ? "SuccessBrush" : "ErrorBrush");
        target.Text = message;
    }

    private sealed record UserRow(UserSummary User)
    {
        public string Name => User.DisplayName;
        public string Username => User.Username;
        public string Role => User.Role == UserRole.Administrator ? "Administrador" : "Empleado";
        public string State => User.IsActive ? "Activo" : "Inactivo";
        public string Summary => $"{Name}, {Username}, {Role}, {State}";
    }

    private sealed record CameraChoice(string Label, string? DeviceId, string? DeviceName, int LegacyIndex);
}
