using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;

namespace FaceIt.Wpf;

public static class TaskbarBranding
{
    private const string ApplicationId = "KeorSoft.Endevour.FaceIt";
    private const string DisplayName = "Endevour FaceIt";
    private const uint UpdateItem = 0x00002000;
    private const uint UnicodePath = 0x0005;
    private static readonly Uri IconUri = new("/FaceIt;component/Assets/FaceIt.ico", UriKind.Relative);
    private static readonly Guid AppUserModelProperties = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private static string? _executable;
    private static string? _iconPath;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TaskbarBranding), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    internal static void Initialize(string dataDirectory)
    {
        try
        {
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(ApplicationId));
            if (Environment.ProcessPath is not { } executable ||
                Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                return;

            _executable = executable;
            _iconPath = SaveShellIcon(dataDirectory);
            SHChangeNotify(UpdateItem, UnicodePath, executable, IntPtr.Zero);
        }
        catch (Exception error) when (error is ExternalException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Endevour FaceIt taskbar initialization: {0}", error.Message);
        }
    }

    private static string SaveShellIcon(string dataDirectory)
    {
        using var source = (System.Windows.Application.GetResourceStream(IconUri)
            ?? throw new FileNotFoundException("El icono integrado de Endevour FaceIt no está disponible.")).Stream;
        using var content = new MemoryStream();
        source.CopyTo(content);
        var bytes = content.ToArray();
        var version = Convert.ToHexString(SHA256.HashData(bytes))[..16];
        var directory = Path.Combine(dataDirectory, "Icons");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"EndevourFaceIt-{version}.ico");
        if (File.Exists(path))
            return path;

        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return path;
    }

    private static void OnEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Window window)
            return;

        window.SourceInitialized -= ApplyToWindow;
        if ((bool)args.NewValue)
            window.SourceInitialized += ApplyToWindow;
    }

    private static void ApplyToWindow(object? sender, EventArgs args)
    {
        if (sender is not Window { ShowInTaskbar: true } window || _executable is not { } executable || _iconPath is not { } icon)
            return;

        var handle = new WindowInteropHelper(window).Handle;
        try
        {
            var interfaceId = typeof(IPropertyStore).GUID;
            Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(handle, in interfaceId, out var properties));
            try
            {
                SetString(properties, 2, $"\"{executable}\""); // RelaunchCommand
                SetString(properties, 3, $"{icon},0"); // RelaunchIconResource
                SetString(properties, 4, DisplayName); // RelaunchDisplayNameResource
                SetString(properties, 5, ApplicationId); // ID
                properties.Commit();
            }
            finally
            {
                Marshal.ReleaseComObject(properties);
            }
        }
        catch (ExternalException error)
        {
            Trace.TraceWarning("Endevour FaceIt taskbar window properties: {0}", error.Message);
        }
    }

    private static void SetString(IPropertyStore properties, uint id, string value)
    {
        var key = new PropertyKey(AppUserModelProperties, id);
        var pointer = Marshal.StringToCoTaskMemUni(value);
        try
        {
            var variant = new PropertyVariant { Type = (ushort)VarEnum.VT_LPWSTR, Pointer = pointer };
            properties.SetValue(in key, in variant);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void SHChangeNotify(uint eventId, uint flags, string item, IntPtr other);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore properties);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid formatId, uint id)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint Id = id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropertyVariant value);
        void SetValue(in PropertyKey key, in PropertyVariant value);
        void Commit();
    }
}
