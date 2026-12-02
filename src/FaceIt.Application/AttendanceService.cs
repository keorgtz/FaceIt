using FaceIt.Domain;

namespace FaceIt.Application;

public sealed class AttendanceService(IAttendanceStore store, IPasswordHasher passwords,
    IFaceTemplateProtector templates, IFaceCamera camera, ICameraCatalog cameras, TimeProvider clock,
    IAttendanceLicense license)
{
    private const double MinimumMatchMargin = 0.08;
    private const int MaxFailures = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, (int Count, DateTimeOffset Since)> _failures = new();
    private readonly object _passwordGate = new();
    private readonly string _dummyHash = passwords.Hash(Convert.ToHexString(Guid.NewGuid().ToByteArray()));
    private int? _administratorId;

    public bool NeedsSetup
    {
        get
        {
            license.RequireActive();
            return !store.HasAdministrator();
        }
    }

    public StationOptions GetOptions()
    {
        license.RequireActive();
        return store.GetOptions();
    }

    public void SetUp(string username, string displayName, string password)
    {
        license.RequireActive();
        store.CreateFirstAdministrator(new User
        {
            Username = ValidateUsername(username),
            DisplayName = ValidateDisplayName(displayName),
            PasswordHash = passwords.Hash(ValidatePassword(password)),
            Role = UserRole.Administrator
        });
    }

    public string OpenAdministration(string username, string password)
    {
        var user = Authenticate(username, password, administratorOnly: true);
        _administratorId = user.Id;
        return user.DisplayName;
    }

    public void CloseAdministration() => _administratorId = null;

    public IReadOnlyList<UserSummary> ListUsers()
    {
        RequireAdministrator();
        return store.ListUsers();
    }

    public UserSummary SaveUser(SaveUser request)
    {
        var administrator = RequireAdministrator();
        if (!Enum.IsDefined(request.Role))
            throw new AttendanceException("Selecciona un rol válido.");
        if (request.Id == administrator.Id && (!request.IsActive || request.Role != UserRole.Administrator))
            throw new AttendanceException("La cuenta con sesión abierta debe seguir siendo administradora y estar activa.");

        var normalized = request with
        {
            Username = ValidateUsername(request.Username),
            DisplayName = ValidateDisplayName(request.DisplayName)
        };
        var hash = request.Id is null || request.Password.Length > 0
            ? passwords.Hash(ValidatePassword(request.Password))
            : null;
        return store.SaveUser(normalized, hash);
    }

    public IReadOnlyList<AttendanceItem> ListRecentPunches()
    {
        RequireAdministrator();
        return store.ListRecentPunches();
    }

    public AttendanceReport GetAttendanceReport(AttendanceFilter filters)
    {
        RequireAdministrator();
        if (filters.From is { } start && filters.Through is { } end && start > end)
            throw new AttendanceException("La fecha inicial debe ser anterior o igual a la fecha final.");
        if (filters.Kind is { } kind && !Enum.IsDefined(kind))
            throw new AttendanceException("Selecciona un tipo de movimiento válido.");

        string? selectedUser = null;
        if (filters.UserId is { } userId)
        {
            var user = store.FindUser(userId) ?? throw new AttendanceException("El usuario seleccionado no está disponible.");
            selectedUser = $"{user.DisplayName} ({user.Username})";
        }

        var zone = clock.LocalTimeZone;
        DateTime? fromUtc = filters.From is { } from ? StartOfDayUtc(from, zone) : null;
        DateTime? beforeUtc = filters.Through is { } through && through < DateOnly.MaxValue
            ? StartOfDayUtc(through.AddDays(1), zone)
            : null;
        var entries = store.ListAttendance(fromUtc, beforeUtc, filters.UserId, filters.Kind);
        return new AttendanceReport(filters, selectedUser, store.GetOptions().StationName, zone, clock.GetLocalNow(), entries);
    }

    private static DateTime StartOfDayUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        return zone.IsAmbiguousTime(local)
            ? new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime
            : TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    public IReadOnlyList<AttendanceTimelineDay> GetAttendanceTimeline(int userId, DateOnly start, int days) =>
        GetEmployeeTimelines(userId, start, days).Single().Days;

    public IReadOnlyList<EmployeeAttendanceTimeline> GetEmployeeTimelines(int? userId, DateOnly start, int days)
    {
        RequireAdministrator();
        if (days is < 1 or > 31 || start.DayNumber > DateOnly.MaxValue.DayNumber - days)
            throw new AttendanceException("Selecciona un periodo válido de hasta 31 días.");
        var users = store.ListUsers().Where(user => userId is null || user.Id == userId).ToArray();
        if (userId is not null && users.Length == 0)
            throw new AttendanceException("El usuario seleccionado no está disponible.");

        var zone = clock.LocalTimeZone;
        var boundaries = Enumerable.Range(0, days + 1).Select(i => StartOfDayUtc(start.AddDays(i), zone)).ToArray();
        var punches = store.ListTimelinePunches(userId, boundaries[0], boundaries[^1]).ToLookup(punch => punch.UserId);
        var now = clock.GetUtcNow().UtcDateTime;
        return users.Select(user => new EmployeeAttendanceTimeline(user,
            AttendanceTimeline.Build(start, boundaries, punches[user.Id], zone, now))).ToArray();
    }

    public void SaveOptions(StationOptions options)
    {
        RequireAdministrator();
        store.SaveOptions(ValidateOptions(options));
    }

    public IReadOnlyList<CameraDevice> ListCameras()
    {
        RequireAdministrator();
        return cameras.ListDevices();
    }

    private static StationOptions ValidateOptions(StationOptions options)
    {
        var stationName = options.StationName.Trim();
        if (stationName.Length is < 1 or > 60 || stationName.Any(char.IsControl))
            throw new AttendanceException("Ingresa un nombre de estación de 1 a 60 caracteres.");
        if (options.CameraIndex is < 0 or > 15 || options.GpuIndex is < 0 or > 15)
            throw new AttendanceException("El índice de cámara y el de GPU deben estar entre 0 y 15.");
        if ((options.CameraDeviceId is null) != (options.CameraDeviceName is null) ||
            options.CameraDeviceId is { Length: 0 or > 4096 } || options.CameraDeviceName is { Length: 0 or > 256 })
            throw new AttendanceException("Selecciona una webcam válida.");
        if (!double.IsFinite(options.MinimumSimilarity) || options.MinimumSimilarity is < 0.35 or > 0.85)
            throw new AttendanceException("La similitud mínima debe estar entre 35 % y 85 %.");
        if (!Enum.IsDefined(options.Processor) || !Enum.IsDefined(options.Theme))
            throw new AttendanceException("Selecciona un procesador y una apariencia válidos.");
        return options with { StationName = stationName };
    }

    public async Task<string> EnrollFaceAsync(int userId, IProgress<CameraFrame> preview, CancellationToken token)
    {
        RequireAdministrator();
        var settings = RequireFaceEnabled();
        if (store.FindUser(userId) is not { IsActive: true })
            throw new AttendanceException("Selecciona un usuario activo para registrar el rostro.");

        var capture = await camera.CaptureAsync(settings, preview, token);
        token.ThrowIfCancellationRequested();
        RequireAdministrator();
        var protectedFace = templates.Protect(capture.Embedding);
        store.SaveFace(userId, protectedFace);
        return capture.ProcessorLabel;
    }

    public void RemoveFace(int userId)
    {
        RequireAdministrator();
        store.SaveFace(userId, null);
    }

    public AttendanceItem PunchWithPassword(string username, string password, PunchKind kind)
    {
        var user = Authenticate(username, password, administratorOnly: false);
        license.RequireActive();
        return store.AddPunch(user.Id, kind, PunchMethod.Password, clock.GetUtcNow().UtcDateTime);
    }

    public async Task<(AttendanceItem Punch, string Processor)> PunchWithFaceAsync(PunchKind kind,
        IProgress<CameraFrame> preview, CancellationToken token)
    {
        var settings = RequireFaceEnabled();
        var candidates = store.ListFaceCandidates();
        if (candidates.Count == 0)
            throw new AttendanceException("Todavía no hay rostros registrados para usuarios activos.");

        var capture = await camera.CaptureAsync(settings, preview, token);
        token.ThrowIfCancellationRequested();
        var matches = candidates.Select(candidate => (Candidate: candidate,
                Similarity: FaceSimilarity(capture.Embedding, templates.TryUnprotect(candidate.ProtectedFace))))
            .OrderByDescending(match => match.Similarity).Take(2).ToArray();

        if (matches[0].Similarity < settings.MinimumSimilarity ||
            (matches.Length == 2 && matches[0].Similarity - matches[1].Similarity < MinimumMatchMargin))
            throw new AttendanceException("No se pudo identificar el rostro con suficiente certeza. Prueba con tu contraseña.");

        var best = matches[0].Candidate;
        license.RequireActive();
        var punch = store.AddPunch(best.UserId, kind, PunchMethod.Face, clock.GetUtcNow().UtcDateTime, best.ProtectedFace);
        return (punch, capture.ProcessorLabel);
    }

    public async Task<string> TestCameraAsync(StationOptions options, IProgress<CameraFrame> preview, CancellationToken token)
    {
        RequireAdministrator();
        var settings = ValidateOptions(options);
        if (!settings.FaceEnabled)
            throw new AttendanceException("Habilita el reconocimiento facial para probar la webcam.");
        return (await camera.CaptureAsync(settings, preview, token)).ProcessorLabel;
    }

    private User Authenticate(string username, string password, bool administratorOnly)
    {
        license.RequireActive();
        const string invalid = "El usuario o la contraseña son incorrectos.";
        var normalized = NormalizeUsername(username);
        if (normalized.Length is < 2 or > 32 || password.Length is < 2 or > 128)
            throw new AttendanceException(invalid);

        lock (_passwordGate)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in _failures.Where(entry => now - entry.Value.Since >= FailureWindow).ToArray())
                _failures.Remove(expired.Key);

            _failures.TryGetValue(normalized, out var attempts);
            if (attempts.Count >= MaxFailures)
                throw new AttendanceException("Demasiados intentos. Espera un minuto para volver a intentar.");

            var user = store.FindUser(normalized);
            var passwordMatches = passwords.Verify(password, user?.PasswordHash ?? _dummyHash);
            if (!passwordMatches || user is not { IsActive: true } ||
                (administratorOnly && user.Role != UserRole.Administrator))
            {
                if (user is not null)
                    _failures[normalized] = (attempts.Count + 1, attempts.Count == 0 ? now : attempts.Since);
                throw new AttendanceException(invalid);
            }

            _failures.Remove(normalized);
            return user;
        }
    }

    private User RequireAdministrator()
    {
        license.RequireActive();
        if (_administratorId is int id && store.FindUser(id) is { IsActive: true, Role: UserRole.Administrator } user)
            return user;
        throw new AttendanceException("Inicia sesión como administrador para continuar.");
    }

    private StationOptions RequireFaceEnabled()
    {
        license.RequireActive();
        var settings = store.GetOptions();
        if (!settings.FaceEnabled)
            throw new AttendanceException("El reconocimiento facial está desactivado en esta estación.");
        return settings;
    }

    private static double FaceSimilarity(float[] probe, float[]? reference)
    {
        if (reference is null || reference.Length != probe.Length)
            return double.NegativeInfinity;
        double similarity = 0;
        for (var index = 0; index < probe.Length; index++)
            similarity += probe[index] * reference[index];
        return double.IsFinite(similarity) ? similarity : double.NegativeInfinity;
    }

    private static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();

    private static string ValidateUsername(string username)
    {
        var value = NormalizeUsername(username);
        if (value.Length is < 2 or > 32 || value.Any(character =>
            !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')))
            throw new AttendanceException("Usa de 2 a 32 caracteres para el usuario. Se permiten letras sin acento, números, punto, guion y guion bajo.");
        return value;
    }

    private static string ValidateDisplayName(string displayName)
    {
        var value = displayName.Trim();
        if (value.Length is < 2 or > 80 || value.Any(char.IsControl))
            throw new AttendanceException("Ingresa un nombre de 2 a 80 caracteres.");
        return value;
    }

    private static string ValidatePassword(string password)
    {
        if (password.Length is < 2 or > 128 || string.IsNullOrWhiteSpace(password))
            throw new AttendanceException("Usa una contraseña de 2 a 128 caracteres.");
        return password;
    }
}
