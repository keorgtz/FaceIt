namespace FaceIt.Application;

public enum LicenseState
{
    NotActivated,
    Active,
    ActiveOffline,
    CredentialRequired,
    Unauthorized,
    NotFound,
    Expired,
    Revoked,
    WrongInstallation,
    Rejected,
    Unavailable,
    StorageError
}

public sealed record LicenseGrant(string CompanyId, string InstallationCode, string LicenseKey,
    DateTimeOffset ExpiresUtc, string CustomerName);

public sealed record LicenseStatus(LicenseState State, LicenseGrant? Grant = null)
{
    public bool CanUseAttendance => State is LicenseState.Active or LicenseState.ActiveOffline;
}

public sealed record LocalLicense(string ApiKey, LicenseGrant? Grant, LicenseState? Denial, DateTimeOffset? LastValidationUtc);

public interface ILicenseAuthority
{
    Task<LicenseStatus> CheckAsync(string companyId, string installationCode, string apiKey, string? previousKey,
        CancellationToken token);
}

public interface ILicenseStorage
{
    LocalLicense? Read();
    void Save(LocalLicense license);
    void Clear();
}

public interface IAttendanceLicense
{
    void RequireActive();
}

public sealed class StationLicenseService : IAttendanceLicense
{
    private readonly ILicenseAuthority _authority;
    private readonly ILicenseStorage _storage;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly string? _configuredKey;
    private LocalLicense? _saved;
    private volatile LicenseStatus _status = new(LicenseState.NotActivated);

    public StationLicenseService(string installationCode, ILicenseAuthority authority, ILicenseStorage storage,
        TimeProvider clock, string? configuredKey = null)
    {
        InstallationCode = installationCode;
        _authority = authority;
        _storage = storage;
        _clock = clock;
        _configuredKey = CleanApiKey(configuredKey);
        _saved = storage.Read();
    }

    public string InstallationCode { get; }
    public string? CompanyId => _saved?.Grant?.CompanyId;
    public bool HasIntegrationCredential => IntegrationKey is not null;
    private string? IntegrationKey => CleanApiKey(_saved?.ApiKey) ?? _configuredKey;

    public LicenseStatus Status
    {
        get
        {
            var current = _status;
            return current.CanUseAttendance && current.Grant!.ExpiresUtc <= _clock.GetUtcNow()
                ? new LicenseStatus(LicenseState.Expired, current.Grant)
                : current;
        }
    }

    public void RequireActive()
    {
        if (!Status.CanUseAttendance)
            throw new AttendanceException("FaceIt requiere una licencia vigente para utilizar el reloj checador.");
    }

    public async Task<LicenseStatus> RefreshAsync(CancellationToken token = default)
    {
        await _operations.WaitAsync(token);
        try
        {
            var saved = _saved;
            if (saved?.Grant is not { } current || !MatchesInstallation(current))
                return _status = new LicenseStatus(LicenseState.NotActivated);

            var key = IntegrationKey;
            if (key is null)
                return _status = new LicenseStatus(LicenseState.CredentialRequired, current);

            var result = await _authority.CheckAsync(current.CompanyId, InstallationCode, key, current.LicenseKey, token);
            if (result.State == LicenseState.Active)
                return ApplyGrant(current.CompanyId, key, result);

            if (result.State == LicenseState.Unavailable)
            {
                var now = _clock.GetUtcNow();
                if (saved.Denial is null && current.ExpiresUtc > now && saved.LastValidationUtc is { } validated &&
                    now >= validated.AddMinutes(-2))
                    return _status = new LicenseStatus(LicenseState.ActiveOffline, current);
                var reason = saved.Denial ?? (current.ExpiresUtc <= now ? LicenseState.Expired : LicenseState.Unavailable);
                return _status = new LicenseStatus(reason, current);
            }

            return Deny(saved, result.State);
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<LicenseStatus> ActivateAsync(string companyId, string? apiKey, CancellationToken token = default)
    {
        companyId = companyId.Trim();
        if (companyId.Length is < 1 or > 120 || companyId.Any(char.IsControl))
            return new LicenseStatus(LicenseState.Rejected);

        await _operations.WaitAsync(token);
        try
        {
            var key = string.IsNullOrWhiteSpace(apiKey)
                ? IntegrationKey
                : CleanApiKey(apiKey);
            if (key is null)
                return new LicenseStatus(LicenseState.CredentialRequired);

            var previous = _saved?.Grant;
            var sameCompany = previous is not null && MatchesInstallation(previous) &&
                string.Equals(companyId, previous.CompanyId, StringComparison.OrdinalIgnoreCase);
            var result = await _authority.CheckAsync(companyId, InstallationCode, key,
                sameCompany ? previous!.LicenseKey : null, token);
            if (result.State == LicenseState.Active)
                return ApplyGrant(companyId, key, result);
            if (sameCompany && result.State is LicenseState.Revoked or LicenseState.Expired or
                LicenseState.WrongInstallation or LicenseState.NotFound)
                return Deny(_saved!, result.State);
            return result;
        }
        finally
        {
            _operations.Release();
        }
    }

    private LicenseStatus ApplyGrant(string companyId, string apiKey, LicenseStatus result)
    {
        if (result.Grant is not { } grant || !MatchesInstallation(grant) ||
            !string.Equals(grant.CompanyId, companyId, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(grant.LicenseKey))
            return _status = new LicenseStatus(LicenseState.Rejected);

        var now = _clock.GetUtcNow();
        if (grant.ExpiresUtc <= now)
            return _status = new LicenseStatus(LicenseState.Expired, grant);
        if (!SaveState(new LocalLicense(apiKey, grant, Denial: null, LastValidationUtc: now)))
            return _status = new LicenseStatus(LicenseState.StorageError);
        return _status = result;
    }

    private bool SaveState(LocalLicense state)
    {
        try
        {
            _storage.Save(state);
            _saved = state;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private LicenseStatus Deny(LocalLicense state, LicenseState reason)
    {
        _status = new LicenseStatus(reason, state.Grant);
        if (state.Denial != reason && !SaveState(state with { Denial = reason }))
        {
            _saved = state with { Denial = reason };
            _storage.Clear();
        }
        return Status;
    }

    private bool MatchesInstallation(LicenseGrant grant) =>
        string.Equals(grant.InstallationCode, InstallationCode, StringComparison.Ordinal);

    private static string? CleanApiKey(string? input)
    {
        var key = input?.Trim();
        return key is { Length: > 0 and <= 512 } && key.All(character => character is >= '!' and <= '~') ? key : null;
    }
}
