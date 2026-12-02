using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaceIt.Application;

namespace FaceIt.Infrastructure;

public sealed class EndevourLicenseAuthority(HttpClient http) : ILicenseAuthority
{
    public static Uri ApiBase { get; } = new("https://api.endevour.mx/");

    public async Task<LicenseStatus> CheckAsync(string companyId, string installationCode, string apiKey,
        string? previousKey, CancellationToken token)
    {
        try
        {
            using var response = await PostAsync("api/licencia/obtener",
                new { empresaId = companyId, codigoInstalacion = installationCode }, apiKey, token);
            if (response.StatusCode == HttpStatusCode.NotFound && !string.IsNullOrEmpty(previousKey))
            {
                var known = await ValidateAsync(previousKey, installationCode, companyId, apiKey, token);
                return new LicenseStatus(known.Status is LicenseState.Revoked or LicenseState.Expired or LicenseState.WrongInstallation
                    ? known.Status : LicenseState.NotFound);
            }
            if (!response.IsSuccessStatusCode)
                return new LicenseStatus(ReadFailure(response.StatusCode));

            var license = await response.Content.ReadFromJsonAsync<LicenseDto>(cancellationToken: token);
            if (license is null || !Equal(license.EmpresaId, companyId))
                return new LicenseStatus(LicenseState.Rejected);
            if (!EqualCode(license.CodigoInstalacion, installationCode))
                return new LicenseStatus(LicenseState.WrongInstallation);
            if (string.IsNullOrWhiteSpace(license.ClaveLicencia) ||
                string.IsNullOrWhiteSpace(license.ClaveInstalacion) || license.FechaLicencia == default)
                return new LicenseStatus(LicenseState.Rejected);

            var validated = await ValidateAsync(license.ClaveLicencia, installationCode, companyId, apiKey, token);
            if (validated.Status != LicenseState.Active)
                return new LicenseStatus(validated.Status);

            var expiresUtc = ToUtc(license.FechaLicencia);
            if (validated.Expiry is { } validatedExpiry && validatedExpiry < expiresUtc)
                expiresUtc = validatedExpiry;
            var customer = new[] { license.NombreComercial, license.RazonSocial, license.NombreCliente }
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? companyId;
            return new LicenseStatus(LicenseState.Active,
                new LicenseGrant(companyId, installationCode, license.ClaveLicencia, expiresUtc, customer));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new LicenseStatus(LicenseState.Unavailable);
        }
        catch (HttpRequestException)
        {
            return new LicenseStatus(LicenseState.Unavailable);
        }
        catch (IOException)
        {
            return new LicenseStatus(LicenseState.Unavailable);
        }
        catch (JsonException)
        {
            return new LicenseStatus(LicenseState.Rejected);
        }
        catch (NotSupportedException)
        {
            return new LicenseStatus(LicenseState.Rejected);
        }
    }

    private async Task<(LicenseState Status, DateTimeOffset? Expiry)> ValidateAsync(string licenseKey,
        string installationCode, string companyId, string apiKey, CancellationToken token)
    {
        using var response = await PostAsync("api/licencia/validar",
            new { claveLicencia = licenseKey, codigoInstalacion = installationCode }, apiKey, token);
        if (!response.IsSuccessStatusCode)
            return (ReadFailure(response.StatusCode), null);

        var validation = await response.Content.ReadFromJsonAsync<ValidationDto>(cancellationToken: token);
        switch (validation?.Estado?.Trim().ToLowerInvariant())
        {
            case "revocada": return (LicenseState.Revoked, null);
            case "expirada": return (LicenseState.Expired, null);
            case "hardwareinvalido": return (LicenseState.WrongInstallation, null);
            case "invalida_noencontrada": return (LicenseState.NotFound, null);
            case "valida" when validation.EsValida:
                if ((!string.IsNullOrEmpty(validation.EmpresaId) && !Equal(validation.EmpresaId, companyId)) ||
                    (!string.IsNullOrEmpty(validation.ClaveLicencia) && !EqualCode(validation.ClaveLicencia, licenseKey)))
                    return (LicenseState.Rejected, null);
                if (!string.IsNullOrEmpty(validation.CodigoInstalacion) && !EqualCode(validation.CodigoInstalacion, installationCode))
                    return (LicenseState.WrongInstallation, null);
                return (LicenseState.Active, validation.FechaLicencia is { } expiry ? ToUtc(expiry) : null);
            default:
                return (LicenseState.Rejected, null);
        }
    }

    private async Task<HttpResponseMessage> PostAsync(string endpoint, object payload, string apiKey, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-Api-Key", apiKey);
        return await http.SendAsync(request, token);
    }

    private static LicenseState ReadFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LicenseState.Unauthorized,
        HttpStatusCode.NotFound => LicenseState.NotFound,
        HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests => LicenseState.Unavailable,
        _ when (int)status >= 500 => LicenseState.Unavailable,
        _ => LicenseState.Rejected
    };

    private static bool Equal(string? first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    private static bool EqualCode(string? first, string second) => string.Equals(first, second, StringComparison.Ordinal);
    private static DateTimeOffset ToUtc(DateTime value) => new(value.Kind == DateTimeKind.Local
        ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed record LicenseDto(string? EmpresaId, string? CodigoInstalacion, string? ClaveInstalacion,
        string? ClaveLicencia, DateTime FechaLicencia, string? NombreComercial, string? RazonSocial, string? NombreCliente);

    private sealed record ValidationDto(bool EsValida, string? Estado, string? EmpresaId, string? CodigoInstalacion,
        string? ClaveLicencia, DateTime? FechaLicencia);
}
