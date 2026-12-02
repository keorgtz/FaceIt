using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FaceIt.Application;
using Microsoft.Win32;

namespace FaceIt.Infrastructure;

public sealed class WindowsLicenseStorage(string directory, string installationCode) : ILicenseStorage
{
    private readonly string _path = Path.Combine(directory, "license.dat");
    private readonly byte[] _entropy = Encoding.UTF8.GetBytes("FaceIt/EndevourLicense/v1/" + installationCode);

    public LocalLicense? Read()
    {
        try
        {
            if (!File.Exists(_path))
                return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(_path), _entropy, DataProtectionScope.CurrentUser);
            try
            {
                return JsonSerializer.Deserialize<LocalLicense>(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            Trace.TraceWarning("FaceIt license storage: {0}", error.GetType().Name);
            return null;
        }
    }

    public void Save(LocalLicense license)
    {
        var temporary = Path.Combine(directory, $".license-{Guid.NewGuid():N}.tmp");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(license);
        try
        {
            var encrypted = ProtectedData.Protect(bytes, _entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, _path, overwrite: true);
        }
        catch (CryptographicException error)
        {
            throw new IOException("Windows could not protect the station license.", error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            DeleteFile(temporary);
        }
    }

    public void Clear() => DeleteFile(_path);

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("FaceIt license cleanup: {0}", error.GetType().Name);
        }
    }

    public static string GetInstallationCode()
    {
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = registry.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        if (!Guid.TryParse(key?.GetValue("MachineGuid") as string, out var machineGuid))
            throw new AttendanceException("Windows no proporcionó el identificador de este equipo. Comunícate con soporte de KeorSoft.");
        return CreateInstallationCode(machineGuid);
    }

    public static string CreateInstallationCode(Guid machineGuid)
    {
        // Use the issuer's eight-letter format with a product-specific machine identity.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"FaceIt/{machineGuid:N}"));
        return new string(hash.Take(8).Select(value => (char)('A' + value % 26)).ToArray());
    }
}
