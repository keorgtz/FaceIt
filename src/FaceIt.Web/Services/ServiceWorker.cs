using System.Security.Cryptography;

namespace FaceIt.Web.Services;

internal static class ServiceWorker
{
    public static string BuildScript()
    {
        var assembly = typeof(ServiceWorker).Assembly;
        var assetManifest = Path.Combine(AppContext.BaseDirectory, $"{assembly.GetName().Name}.staticwebassets.endpoints.json");
        using var manifest = File.OpenRead(assetManifest);
        var revision = $"{assembly.ManifestModule.ModuleVersionId:N}-{Convert.ToHexStringLower(SHA256.HashData(manifest))}";
        using var worker = new StreamReader(assembly.GetManifestResourceStream("FaceIt.Web.ServiceWorker.js")!);
        return $"const faceItRelease = '{revision}';\n{worker.ReadToEnd()}";
    }
}
