using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using FaceIt.Application;

namespace FaceIt.Infrastructure;

public sealed class DirectShowCameraCatalog : ICameraCatalog
{
    private const int OpenCvDirectShowCameraLimit = 20;
    private static readonly Guid VideoInputDeviceCategory = new("860BB310-5D01-11D0-BD3B-00A0C911CE86");
    private static readonly Guid PropertyBagId = typeof(IPropertyBag).GUID;

    public IReadOnlyList<CameraDevice> ListDevices()
    {
        try
        {
            return Enumerate();
        }
        catch (COMException error)
        {
            Trace.TraceWarning("FaceIt camera enumeration: {0}", error);
            throw new AttendanceException("Windows no pudo listar las webcams. Revisa los permisos o actualiza la lista.");
        }
    }

    private static List<CameraDevice> Enumerate()
    {
        var system = new SystemDeviceEnumerator();
        IEnumMoniker? monikers = null;
        IBindCtx? context = null;
        try
        {
            var devices = new List<CameraDevice>();
            var enumerator = (ICreateDevEnum)(object)system;
            var result = enumerator.CreateClassEnumerator(VideoInputDeviceCategory, out monikers, 0);
            Marshal.ThrowExceptionForHR(result);
            if (result != 0 || monikers is null)
                return devices;

            Marshal.ThrowExceptionForHR(CreateBindCtx(0, out context));
            var buffer = new IMoniker[1];
            // CAP_DSHOW opens the device at this position in the same category.
            for (var index = 0; index < OpenCvDirectShowCameraLimit; index++)
            {
                result = monikers.Next(1, buffer, IntPtr.Zero);
                Marshal.ThrowExceptionForHR(result);
                if (result != 0)
                    break;
                var moniker = buffer[0];
                try
                {
                    var device = ReadDevice(moniker, context, index);
                    if (device is not null)
                        devices.Add(device);
                }
                catch (COMException error)
                {
                    Trace.TraceWarning("FaceIt camera at index {0}: {1}", index, error.Message);
                }
                finally
                {
                    Marshal.ReleaseComObject(moniker);
                }
            }
            return devices;
        }
        finally
        {
            if (context is not null)
                Marshal.ReleaseComObject(context);
            if (monikers is not null)
                Marshal.ReleaseComObject(monikers);
            Marshal.ReleaseComObject(system);
        }
    }

    private static CameraDevice? ReadDevice(IMoniker moniker, IBindCtx context, int index)
    {
        moniker.GetDisplayName(context, null, out var id);
        if (string.IsNullOrEmpty(id))
            return null;

        var propertyBagId = PropertyBagId;
        moniker.BindToStorage(context, null, ref propertyBagId, out var storage);
        try
        {
            var bag = (IPropertyBag)storage;
            if (bag.Read("FriendlyName", out var name, IntPtr.Zero) != 0 &&
                bag.Read("Description", out name, IntPtr.Zero) != 0)
                return null;
            return new CameraDevice(id, name is string text && !string.IsNullOrWhiteSpace(text)
                ? text : $"Webcam {index + 1}", index);
        }
        finally
        {
            Marshal.ReleaseComObject(storage);
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CreateBindCtx(uint reserved, out IBindCtx context);

    [ComImport, Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86")]
    private class SystemDeviceEnumerator;

    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICreateDevEnum
    {
        [PreserveSig]
        int CreateClassEnumerator(in Guid category, out IEnumMoniker? monikers, int flags);
    }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyBag
    {
        [PreserveSig]
        int Read([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Struct)] out object? value,
            IntPtr errorLog);
    }
}
