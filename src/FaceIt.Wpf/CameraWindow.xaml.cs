using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FaceIt.Application;

namespace FaceIt.Wpf;

public partial class CameraWindow : Window
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Func<IProgress<CameraFrame>, CancellationToken, Task> _capture;
    private bool _running;

    internal CameraWindow(string title, Func<IProgress<CameraFrame>, CancellationToken, Task> capture)
    {
        _capture = capture;
        InitializeComponent();
        Title = ScreenTitle.Text = title;
        ContentRendered += StartCapture;
        Closing += (_, args) =>
        {
            if (!_running)
                return;
            args.Cancel = true;
            Stop();
        };
        Closed += (_, _) => _cancellation.Dispose();
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            Close();
        };
    }

    private async void StartCapture(object? sender, EventArgs e)
    {
        ContentRendered -= StartCapture;
        _running = true;
        var preview = new Progress<CameraFrame>(UpdatePreview);
        try
        {
            await _capture(preview, _cancellation.Token);
            _running = false;
            DialogResult = true;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
            _running = false;
            DialogResult = false;
        }
        catch (Exception error)
        {
            _running = false;
            if (_cancellation.IsCancellationRequested)
            {
                DialogResult = false;
                return;
            }
            PreviewImage.Source = null;
            Placeholder.Visibility = Visibility.Visible;
            Instruction.Text = "";
            Error.Text = UiErrors.Message(error);
            CloseButton.IsEnabled = true;
            CloseButton.Content = "Cerrar";
            CloseButton.Focus();
        }
    }

    private void UpdatePreview(CameraFrame frame)
    {
        if (!_running || _cancellation.IsCancellationRequested)
            return;
        using var stream = new MemoryStream(frame.Preview);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        PreviewImage.Source = image;
        Placeholder.Visibility = Visibility.Collapsed;
        Instruction.Text = frame.Instruction;
    }

    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private void Stop()
    {
        _cancellation.Cancel();
        PreviewImage.Source = null;
        Instruction.Text = "Cerrando la webcam…";
        CloseButton.IsEnabled = false;
    }
}

internal static class UiErrors
{
    public static string Message(Exception error)
    {
        if (error is AttendanceException)
            return error.Message;
        Trace.TraceError("FaceIt: {0}", error);
        return "No se pudo completar la operación. Vuelve a intentarlo.";
    }
}
