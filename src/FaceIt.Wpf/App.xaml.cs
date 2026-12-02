using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FaceIt.Application;
using FaceIt.Domain;
using FaceIt.Infrastructure;
using MaterialDesignThemes.Wpf;

namespace FaceIt.Wpf;

public partial class App : System.Windows.Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    private HttpClient? _licenseHttp;
    private DispatcherTimer? _licenseTimer;
    private DateTimeOffset _nextLicenseCheck;
    private bool _checkingLicense;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FaceIt");
            var instanceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDirectory.ToUpperInvariant())));
            _instance = new Mutex(false, $@"Local\FaceIt-{instanceKey}");
            try
            {
                _ownsInstance = _instance.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                _ownsInstance = true;
            }
            if (!_ownsInstance)
            {
                MessageBox.Show("Endevour FaceIt ya está abierto en esta sesión.", "Endevour FaceIt", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            Directory.CreateDirectory(dataDirectory);
            Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(dataDirectory, "faceit.log")));
            Trace.AutoFlush = true;
            TaskbarBranding.Initialize(dataDirectory);

            var installationCode = WindowsLicenseStorage.GetInstallationCode();
            _licenseHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = EndevourLicenseAuthority.ApiBase,
                Timeout = TimeSpan.FromSeconds(10),
                MaxResponseContentBufferSize = 64 * 1024
            };
            var licensing = new StationLicenseService(installationCode, new EndevourLicenseAuthority(_licenseHttp),
                new WindowsLicenseStorage(dataDirectory, installationCode), TimeProvider.System,
                Environment.GetEnvironmentVariable("FACEIT_LICENSE_API_KEY"));
            var license = await licensing.RefreshAsync();
            if (!license.CanUseAttendance && !ShowRequiredLicense(licensing, license))
            {
                Shutdown();
                return;
            }
            licensing.RequireActive();

            var store = new SqliteAttendanceStore(Path.Combine(dataDirectory, "faceit.db"));
            var service = await Task.Run(() =>
            {
                store.Migrate();
                var cameras = new DirectShowCameraCatalog();
                return new AttendanceService(store, new Pbkdf2PasswordHasher(), new WindowsFaceTemplateProtector(),
                    new OpenCvFaceCamera(Path.Combine(AppContext.BaseDirectory, "Models"), cameras), cameras,
                    TimeProvider.System, licensing);
            });

            ApplyTheme(service.GetOptions().Theme);
            if (service.NeedsSetup && new CredentialsWindow(service, CredentialsPurpose.Setup).ShowDialog() != true)
            {
                Shutdown();
                return;
            }

            MainWindow = new MainWindow(service, licensing);
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
            StartLicenseChecks(licensing);
        }
        catch (AttendanceException error)
        {
            MessageBox.Show(error.Message, "Endevour FaceIt", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
        catch (Exception error)
        {
            Trace.TraceError("FaceIt startup: {0}", error);
            MessageBox.Show("Endevour FaceIt no pudo iniciar. Revisa los permisos de la carpeta de datos de Windows.",
                "Endevour FaceIt", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void StartLicenseChecks(StationLicenseService licensing)
    {
        _nextLicenseCheck = DateTimeOffset.UtcNow.AddMinutes(15);
        _licenseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _licenseTimer.Tick += async (_, _) =>
        {
            if (_checkingLicense || IsLicenseConsultationInProgress() ||
                (licensing.Status.CanUseAttendance && DateTimeOffset.UtcNow < _nextLicenseCheck))
                return;
            _checkingLicense = true;
            try
            {
                var status = licensing.Status;
                if (!LicenseBlockedWindow.Handles(status))
                    status = await licensing.RefreshAsync();
                if (Dispatcher.HasShutdownStarted || MainWindow is not { IsVisible: true } main ||
                    IsLicenseConsultationInProgress())
                    return;
                if (!status.CanUseAttendance)
                {
                    if (!LicenseBlockedWindow.Handles(status) && Windows.OfType<LicenseWindow>().Any(window => window.IsVisible))
                        return;
                    var owner = Windows.OfType<Window>().FirstOrDefault(window => window.IsVisible && window.IsActive) ?? main;
                    if (!ShowRequiredLicense(licensing, status, owner) && !licensing.Status.CanUseAttendance)
                    {
                        _licenseTimer.Stop();
                        Shutdown();
                        return;
                    }
                }
                _nextLicenseCheck = DateTimeOffset.UtcNow.AddMinutes(15);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("FaceIt license refresh: {0}", error.GetType().Name);
                _nextLicenseCheck = DateTimeOffset.UtcNow.AddMinutes(1);
            }
            finally
            {
                _checkingLicense = false;
            }
        };
        _licenseTimer.Start();
    }

    private bool IsLicenseConsultationInProgress() =>
        Windows.OfType<LicenseWindow>().Any(window => window.IsVisible && window.IsConsulting);

    private static bool ShowRequiredLicense(StationLicenseService licensing, LicenseStatus status, Window? owner = null)
    {
        Window dialog = LicenseBlockedWindow.Handles(status)
            ? new LicenseBlockedWindow(licensing, status)
            : new LicenseWindow(licensing);
        if (owner is null)
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else
        {
            dialog.Owner = owner;
            dialog.ShowInTaskbar = false;
        }
        return dialog.ShowDialog() == true && licensing.Status.CanUseAttendance;
    }

    internal static void ApplyTheme(StationTheme theme)
    {
        var palette = theme == StationTheme.Dark ? "Dark" : "Light";
        Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/FaceIt;component/Themes/{palette}.xaml", UriKind.Relative)
        };
        var helper = new PaletteHelper();
        var materialTheme = helper.GetTheme();
        materialTheme.SetBaseTheme(theme == StationTheme.Dark ? BaseTheme.Dark : BaseTheme.Light);
        materialTheme.SetPrimaryColor(((SolidColorBrush)Current.FindResource("ActionBrush")).Color);
        helper.SetTheme(materialTheme);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _licenseTimer?.Stop();
        _licenseHttp?.Dispose();
        if (_ownsInstance)
            _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
