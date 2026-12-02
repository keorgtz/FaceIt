using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FaceIt.Application;

namespace FaceIt.Infrastructure;

public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int Iterations = 600_000;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Derive(password, salt);
        return $"v1.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    public bool Verify(string password, string hash)
    {
        var parts = hash.Split('.');
        if (parts.Length != 3 || parts[0] != "v1")
            return false;
        Span<byte> salt = stackalloc byte[16];
        Span<byte> key = stackalloc byte[32];
        return Convert.TryFromBase64String(parts[1], salt, out var saltLength) && saltLength == salt.Length &&
            Convert.TryFromBase64String(parts[2], key, out var keyLength) && keyLength == key.Length &&
            CryptographicOperations.FixedTimeEquals(Derive(password, salt), key);
    }

    private static byte[] Derive(string password, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
}

public sealed class WindowsFaceTemplateProtector : IFaceTemplateProtector
{
    private static readonly byte[] Entropy = "FaceIt/SFace/1"u8.ToArray();
    private const int Dimensions = 128;

    public byte[] Protect(float[] embedding)
    {
        if (embedding.Length != Dimensions || embedding.Any(value => !float.IsFinite(value)))
            throw new AttendanceException("La cámara no produjo una plantilla facial válida.");

        var bytes = MemoryMarshal.AsBytes(embedding.AsSpan()).ToArray();
        try
        {
            return ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public float[]? TryUnprotect(byte[] template)
    {
        byte[] bytes;
        try
        {
            bytes = ProtectedData.Unprotect(template, Entropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return null;
        }

        try
        {
            return bytes.Length == Dimensions * sizeof(float) ? MemoryMarshal.Cast<byte, float>(bytes).ToArray() : null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
