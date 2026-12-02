using System.Globalization;
using System.Security.Claims;
using FaceIt.Domain;
using FaceIt.Web.Data;
using FaceIt.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;

namespace FaceIt.Web;

public static class Endpoints
{
    public static void MapFaceIt(this WebApplication app)
    {
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/health/ready", async (FaceItDb db, IServiceProvider services, CancellationToken ct) =>
        {
            try
            {
                if (!await db.Database.CanConnectAsync(ct)) return Results.StatusCode(503);
                await services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
                return Results.Ok(new { status = "ok" });
            }
            catch (RedisException) { return Results.StatusCode(503); }
        });
        var api = app.MapGroup("/api/v1");
        api.MapGet("/version", () => new { version = typeof(Endpoints).Assembly.GetName().Version!.ToString(3) });
        api.MapGet("/reports/export", Export).RequireAuthorization(Accounts.AdminPolicy);
        var actions = api.MapGroup("").AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            try
            {
                await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                if (int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var actorId))
                    context.RequestServices.GetRequiredService<FaceItDb>().AuditUserId = actorId;
                return await next(invocation);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { message = "La solicitud venció. Recarga la página." }); }
            catch (RedisException) { return Failure(context, "El servicio está temporalmente ocupado. Intenta de nuevo.", 503); }
            catch (WebRuleException error) { return Failure(context, error.Message, 400); }
            catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
            {
                var message = postgres.ConstraintName == "IX_Businesses_EnrollmentNameKey"
                    ? "Ese nombre único de vinculación ya está en uso." : "Ese usuario o NegocioId ya existe.";
                return Failure(context, message, 409);
            }
        });
        actions.MapPost("/session/platform/login", PlatformLogin).AllowAnonymous();
        actions.MapPost("/session/station/link", LinkStation).AllowAnonymous();
        actions.MapPost("/session/unlock", Unlock).RequireAuthorization(StationSession.Policy);
        actions.MapPost("/session/password", ChangePassword).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/session/lock", (Delegate)Lock).RequireAuthorization(Accounts.ManagePolicy);
        actions.MapPost("/session/logout", (Delegate)Logout).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/business/create", BusinessCreate).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/license", BusinessLicense).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/enrollment", BusinessEnrollmentUpdate).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/state", BusinessState).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/settings", Settings).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/staff/save", SaveStaff).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/staff/clear-face", ClearFace).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/face/enroll", Enroll).RequireAuthorization(Accounts.AdminPolicy);
        actions.MapPost("/punch", Mark).RequireAuthorization(StationSession.Policy);
    }

    private static async Task<IResult> PlatformLogin(HttpContext context, Accounts accounts, AttemptLimits limits, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var username = Accounts.Normalize(Field(form, "username"));
        if (!await AllowLogin(context, limits, Accounts.PlatformSlug, username))
            return Failure(context, "Demasiados intentos. Espera un minuto.", 429);
        var person = await accounts.Authenticate(Accounts.PlatformSlug, username, Field(form, "password"), ct);
        if (person is not { Role: WebRole.PlatformAdmin, Business.IsPlatform: true } || !accounts.CanUse(person.Business))
            return Failure(context, "Revisa el usuario y la contraseña del Administrador Total.", 401);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, SessionAccount.From(person).Principal());
        return Results.Redirect("/negocios");
    }

    private static async Task<IResult> LinkStation(HttpContext context, BusinessEnrollment enrollment, Accounts accounts,
        AttemptLimits limits, CancellationToken ct)
    {
        if ((await context.AuthenticateAsync(StationSession.Scheme)).Succeeded)
            return Failure(context, "Este dispositivo ya está vinculado. Un gerente puede desvincularlo desde su panel.", 409);
        var form = await context.Request.ReadFormAsync(ct);
        var id = Accounts.Normalize(Field(form, "businessId"));
        if (!await AllowLogin(context, limits, "station", id))
            return Failure(context, "Demasiados intentos. Espera un minuto.", 429);
        var business = await enrollment.Authenticate(id, Field(form, "businessName").Trim(), Field(form, "businessPassword"), ct);
        if (business is null)
            return Failure(context, "Revisa el nombre del negocio, NegocioId y NegocioPass.", 401);
        if (!accounts.CanUse(business))
            return Failure(context, "El negocio no tiene una licencia vigente o está suspendido. Comunícate con soporte.", 403);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(StationSession.Scheme, StationSession.Start(business).Principal(), new() { IsPersistent = true });
        return Results.Redirect("/");
    }

    private static async Task<IResult> Unlock(HttpContext context, FaceItDb db, Accounts accounts, AttemptLimits limits,
        TimeProvider clock, CancellationToken ct)
    {
        var station = StationSession.Read(context.User);
        var business = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == station.BusinessId, ct);
        var form = await context.Request.ReadFormAsync(ct);
        var username = Accounts.Normalize(Field(form, "username"));
        if (!await AllowLogin(context, limits, business.Slug, username))
            return Failure(context, "Demasiados intentos. Espera un minuto.", 429);
        var person = await accounts.Authenticate(business.Slug, username, Field(form, "password"), ct);
        if (person?.Role != WebRole.Manager || !accounts.CanUse(person.Business))
            return Failure(context, "Revisa el usuario y la contraseña de un gerente de este negocio.", 401);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, SessionAccount.From(person, station.Device).Principal(),
            new() { ExpiresUtc = clock.GetUtcNow().AddMinutes(15) });
        return Results.Redirect("/personal");
    }

    private static async Task<bool> AllowLogin(HttpContext context, AttemptLimits limits, string business, string username) =>
        await limits.Allow("login-ip", context.Connection.RemoteIpAddress?.ToString() ?? "unknown", 100, 60) &&
        await limits.Allow("login-account", $"{business}/{username}", 10, 60);

    private static async Task<IResult> Lock(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Redirect("/");
    }

    private static async Task<IResult> Logout(HttpContext context)
    {
        if (context.User.IsInRole(nameof(WebRole.Manager)))
            await context.SignOutAsync(StationSession.Scheme);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Redirect("/login");
    }

    private static async Task<IResult> BusinessCreate(HttpContext context, FaceItDb db, Accounts accounts,
        BusinessEnrollment enrollment, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var business = new Business { Slug = BusinessEnrollment.NewId(), Name = Accounts.Name(Field(form, "name")),
            TimeZoneId = Accounts.TimeZoneId(Field(form, "timeZone")), LicensedThrough = LicenseDate(form) };
        enrollment.Configure(business, business.Name, Field(form, "businessPassword"));
        db.Businesses.Add(business);
        var managerName = Field(form, "administrator");
        var username = Field(form, "username");
        var password = Field(form, "password");
        if (managerName.Length != 0 || username.Length != 0 || password.Length != 0)
            db.Accounts.Add(accounts.CreateAccount(business, username, managerName, password, WebRole.Manager));
        await enrollment.SaveNewBusiness(business, ct);
        return Success(context, "/negocios", $"Negocio creado. NegocioId {BusinessEnrollment.DisplayId(business.Slug)}.");
    }

    private static async Task<IResult> BusinessEnrollmentUpdate(HttpContext context, FaceItDb db,
        BusinessEnrollment enrollment, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Businesses\" WHERE \"Id\" = {id} FOR UPDATE", ct);
        var business = await db.Businesses.SingleOrDefaultAsync(x => x.Id == id && !x.IsPlatform, ct)
            ?? throw new WebRuleException("El negocio ya no está disponible.");
        enrollment.Configure(business, Field(form, "businessName"), Field(form, "businessPassword"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Success(context, "/negocios", "Credenciales de vinculación guardadas.");
    }

    private static async Task<IResult> BusinessLicense(HttpContext context, FaceItDb db, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        DateOnly? through = LicenseDate(form);
        if (await db.UpdateAuditedAsync(db.Businesses.Where(x => x.Id == id && !x.IsPlatform),
            change => change.SetProperty(x => x.LicensedThrough, through), ct) == 0)
            throw new WebRuleException("El negocio ya no está disponible.");
        return Success(context, "/negocios", "Vigencia actualizada.");
    }

    private static DateOnly LicenseDate(IFormCollection form) =>
        DateOnly.TryParseExact(Field(form, "licensedThrough"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new WebRuleException("Selecciona una fecha de vigencia válida.");

    private static async Task<IResult> ChangePassword(HttpContext context, FaceItDb db, Accounts accounts,
        AttemptLimits limits, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        if (!await limits.Allow("password", $"{actor.BusinessId}/{actor.Id}", 8, 60))
            return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
        var user = await accounts.SessionMember(actor.Id, actor.BusinessId, actor.SessionVersion, ct)
            ?? throw new WebRuleException("Tu sesión cambió. Vuelve a iniciar sesión.");
        if (!accounts.Verify(user, Field(form, "password")))
            throw new WebRuleException("La contraseña actual no coincide.");
        var newPassword = Field(form, "newPassword");
        if (newPassword != Field(form, "confirmation"))
            throw new WebRuleException("Las contraseñas nuevas no coinciden.");
        var hash = accounts.HashPassword(user, newPassword);
        if (await db.UpdateAuditedAsync(db.Accounts.Where(x => x.Id == actor.Id && x.BusinessId == actor.BusinessId && x.IsActive &&
            x.Business.IsActive && x.SessionVersion == actor.SessionVersion), change => change
                .SetProperty(x => x.PasswordHash, hash).SetProperty(x => x.SessionVersion, x => x.SessionVersion + 1), ct) == 0)
            throw new WebRuleException("La cuenta cambió. Vuelve a iniciar sesión.");
        var ticket = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            (actor with { SessionVersion = actor.SessionVersion + 1 }).Principal(), ticket.Properties);
        return Success(context, "/mi-cuenta", "Contraseña actualizada.");
    }

    private static async Task<IResult> BusinessState(HttpContext context, FaceItDb db, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        var active = Field(form, "active") == "true";
        if (await db.UpdateAuditedAsync(db.Businesses.Where(x => x.Id == id && !x.IsPlatform),
            change => change.SetProperty(x => x.IsActive, active), ct) == 0)
            throw new WebRuleException("El negocio ya no está disponible.");
        return Success(context, "/negocios", active ? "Negocio habilitado." : "Negocio suspendido.");
    }

    private static async Task<IResult> Settings(HttpContext context, FaceItDb db, Attendance attendance, CancellationToken ct)
    {
        var member = SessionAccount.Read(context.User);
        if (BusinessPanel.ResolveId(context, member) is not { } businessId)
            return Failure(context, "Selecciona un negocio válido.", StatusCodes.Status403Forbidden);
        var business = await db.Businesses.SingleOrDefaultAsync(x => x.Id == businessId && !x.IsPlatform, ct);
        if (business is null)
            return Failure(context, "El negocio ya no está disponible.", StatusCodes.Status404NotFound);

        var form = await context.Request.ReadFormAsync(ct);
        business.Name = Accounts.Name(Field(form, "name"));
        business.TimeZoneId = Accounts.TimeZoneId(Field(form, "timeZone"));
        business.FaceEnabled = form.ContainsKey("faceEnabled");
        if (!double.TryParse(Field(form, "threshold"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var threshold) ||
            !double.IsFinite(threshold) || threshold is < .35 or > .85)
            throw new WebRuleException("Usa un umbral facial entre 0.35 y 0.85.");
        business.FaceThreshold = threshold;
        await db.SaveChangesAsync(ct);
        await attendance.Invalidate(businessId, ct);
        return Success(context, PanelPage(context, "/configuracion"), "Configuración guardada.");
    }

    private static async Task<IResult> SaveStaff(HttpContext context, FaceItDb db, Accounts accounts, Attendance attendance, CancellationToken ct)
    {
        var member = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        var businessId = StaffBusiness(context, member);
        var role = Field(form, "role") switch
        {
            nameof(WebRole.Manager) or "BusinessAdmin" => WebRole.Manager,
            nameof(WebRole.Employee) => WebRole.Employee,
            _ => throw new WebRuleException("Selecciona un rol válido.")
        };
        int? id = Field(form, "id").Length == 0 ? null : Identifier(form, "id");
        var active = form.ContainsKey("active");
        if (id == member.Id && (!active || role != WebRole.Manager))
            throw new WebRuleException("Tu cuenta debe seguir activa y conservar el rol de gerente.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Businesses\" WHERE \"Id\" = {businessId} FOR UPDATE", ct);
        var business = await db.Businesses.SingleOrDefaultAsync(x => x.Id == businessId && !x.IsPlatform, ct)
            ?? throw new WebRuleException("El negocio ya no está disponible.");
        if (member.Role == WebRole.Manager && (!accounts.CanUse(business) ||
            await accounts.SessionMember(member.Id, member.BusinessId, member.SessionVersion, ct) is not { Role: WebRole.Manager }))
            throw new WebRuleException("Tu sesión cambió. Vuelve a iniciar sesión.");

        if (id is null)
        {
            var newAccount = accounts.CreateAccount(business, Field(form, "username"), Field(form, "name"), Field(form, "password"), role);
            newAccount.IsActive = active;
            db.Accounts.Add(newAccount);
        }
        else
        {
            var user = await db.Accounts.SingleOrDefaultAsync(x => x.BusinessId == businessId && x.Id == id, ct)
                ?? throw new WebRuleException("El usuario no está disponible en este negocio.");
            var newPassword = Field(form, "password");
            if (user.IsActive != active || user.Role != role || newPassword.Length != 0) user.SessionVersion++;
            user.Role = role;
            user.Username = Accounts.NormalizeUsername(Field(form, "username"));
            user.DisplayName = Accounts.Name(Field(form, "name"));
            user.IsActive = active;
            if (newPassword.Length != 0) user.PasswordHash = accounts.HashPassword(user, newPassword);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await attendance.Invalidate(businessId, ct);
        return Success(context, StaffPage(businessId, member), "Usuario guardado.");
    }

    private static async Task<IResult> ClearFace(HttpContext context, FaceItDb db, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        var businessId = StaffBusiness(context, actor);
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        if (await db.UpdateAuditedAsync(db.Accounts.Where(x => x.BusinessId == businessId && x.Id == id && !x.Business.IsPlatform),
            change => change.SetProperty(x => x.ProtectedFace, (byte[]?)null), ct) == 0)
            throw new WebRuleException("El usuario no está disponible en este negocio.");
        return Success(context, StaffPage(businessId, actor), "Registro facial eliminado.");
    }

    private static async Task<IResult> Enroll(HttpContext context, FaceItDb db, Accounts accounts, FaceRecognition recognition,
        AttemptLimits limits, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        var businessId = StaffBusiness(context, actor);
        if (!await limits.Allow("enroll", $"{actor.BusinessId}/{actor.Id}", 90, 60))
            return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        var user = await db.Accounts.AsNoTracking().Include(x => x.Business).SingleOrDefaultAsync(x =>
            x.Id == id && x.BusinessId == businessId && x.IsActive && !x.Business.IsPlatform, ct)
            ?? throw new WebRuleException("El usuario no está disponible en este negocio.");
        if (!user.Business.FaceEnabled) throw new WebRuleException("El negocio desactivó el registro facial.");

        float[] captured;
        try { captured = await recognition.Capture(form.Files.GetFile("photo"), ct); }
        catch (FaceFrameException error) { return PendingFace(context, error.Message); }

        if ((await accounts.SessionMember(actor.Id, actor.BusinessId, actor.SessionVersion, ct))?.Role != actor.Role)
            return Failure(context, "Tu sesión cambió. Vuelve a iniciar sesión.", 401);

        var protectedFace = recognition.Protect(user, captured);
        if (await db.UpdateAuditedAsync(db.Accounts.Where(x => x.BusinessId == businessId && x.Id == id && x.IsActive &&
            x.Business.FaceEnabled && x.SessionVersion == user.SessionVersion),
            change => change.SetProperty(x => x.ProtectedFace, protectedFace), ct) == 0)
            throw new WebRuleException("El registro cambió mientras capturabas el rostro. Intenta otra vez.");
        return Success(context, StaffPage(businessId, actor), "Rostro guardado.");
    }

    private static async Task<IResult> Mark(HttpContext context, FaceItDb db, Accounts accounts, Attendance attendance,
        FaceRecognition recognition, AttemptLimits limits, CancellationToken ct)
    {
        var station = StationSession.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        if (!Guid.TryParse(Field(form, "requestId"), out var request) || request == Guid.Empty)
            throw new WebRuleException("Recarga la página antes de marcar otra vez.");
        var kind = Field(form, "kind") switch
        {
            "entry" => PunchKind.Entry, "exit" => PunchKind.Exit, _ => throw new WebRuleException("Selecciona entrada o salida.")
        };
        var business = await db.Businesses.AsNoTracking().SingleAsync(x => x.Id == station.BusinessId, ct);
        if (!accounts.CanUse(business))
            return Failure(context, "El negocio no tiene una licencia vigente o está suspendido.", 403);
        Account user;
        var method = Field(form, "method");
        if (method == "face")
        {
            if (!business.FaceEnabled) throw new WebRuleException("El reconocimiento facial está desactivado.");
            if (!await limits.Allow("face-station", station.Device, 90, 60))
                return Failure(context, "Espera un momento o marca con contraseña.", 429);
            var candidates = await db.Accounts.AsNoTracking().Where(x =>
                x.BusinessId == station.BusinessId && x.IsActive && x.ProtectedFace != null).ToArrayAsync(ct);
            if (candidates.Length == 0) throw new WebRuleException("Todavía no hay rostros registrados.");
            float[] sample;
            try { sample = await recognition.Capture(form.Files.GetFile("photo"), ct); }
            catch (FaceFrameException error) { return PendingFace(context, error.Message); }
            var match = recognition.Identify(candidates, sample, business.FaceThreshold);
            if (match is null) return PendingFace(context, "Buscando un rostro registrado. Mira de frente a la cámara.");
            user = match;
            user.Business = business;
        }
        else
        {
            if (method != "password") throw new WebRuleException("Selecciona un método de identificación.");
            var username = Accounts.Normalize(Field(form, "username"));
            if (username.Length > 32 ||
                !await limits.Allow("punch-station", station.Device, 60, 60) ||
                !await limits.Allow("punch-account", $"{business.Id}/{username}", 5, 60))
                return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
            user = await accounts.Authenticate(business.Slug, username, Field(form, "password"), ct)
                ?? throw new WebRuleException("El usuario o la contraseña no coinciden.");
        }
        var actor = SessionAccount.From(user);
        var punch = await attendance.Record(station, actor, kind, method == "face" ? PunchMethod.Face : PunchMethod.Password,
            request, user.ProtectedFace, ct);
        return Success(context, "/", $"{user.DisplayName} · {Attendance.Kind(punch.Kind)} registrada a las {Attendance.Local(punch.OccurredUtc, business.TimeZoneId):HH:mm}.");
    }

    private static IResult PendingFace(HttpContext context, string message) => WantsJson(context)
        ? Results.Json(new { message }, statusCode: StatusCodes.Status202Accepted) : Failure(context, message, 400);

    private static async Task<IResult> Export(HttpContext context, FaceItDb db, Attendance attendance, string format, DateOnly from,
        DateOnly through, int? employee, PunchKind? movement, CancellationToken ct)
    {
        var session = SessionAccount.Read(context.User);
        if ((movement is { } kind && !Enum.IsDefined(kind)) || format is not ("csv" or "pdf")) return Results.BadRequest();
        if (BusinessPanel.ResolveId(context, session) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var business = await BusinessPanel.Find(db, context, session);
        if (business is null) return Results.NotFound();
        try
        {
            var rows = await attendance.Report(business.Id, business.TimeZoneId, from, through, employee, movement, 10001, ct);
            if (rows.Length > 10000) return Results.BadRequest("Acorta el periodo para exportar hasta 10,000 registros por archivo.");
            var name = $"asistencia-{from:yyyy-MM-dd}-{through:yyyy-MM-dd}.{format}";
            return format == "csv" ? Results.File(Exports.Csv(rows, business.TimeZoneId), "text/csv; charset=utf-8", name)
                : Results.File(Exports.Pdf(rows, business, new(from, through, employee, movement)), "application/pdf", name);
        }
        catch (WebRuleException error) { return Results.BadRequest(error.Message); }
    }

    private static int StaffBusiness(HttpContext context, SessionAccount actor) =>
        BusinessPanel.ResolveId(context, actor) ?? throw new WebRuleException("Selecciona un negocio válido.");

    private static string StaffPage(int businessId, SessionAccount actor) =>
        BusinessPanel.Link("/personal", actor.Role == WebRole.PlatformAdmin ? businessId : null);

    private static string PanelPage(HttpContext context, string path)
    {
        var actor = SessionAccount.Read(context.User);
        var businessId = BusinessPanel.PlatformId(context, actor);
        return actor.Role == WebRole.PlatformAdmin && businessId is null ? "/negocios" : BusinessPanel.Link(path, businessId);
    }

    private static string Field(IFormCollection form, string name) => form[name].ToString();
    private static int Identifier(IFormCollection form, string key) => int.TryParse(Field(form, key), out var id) && id > 0 ? id
        : throw new WebRuleException("Selecciona un registro válido.");

    private static string ReturnPage(HttpContext context) => context.Request.Path.Value switch
    {
        "/api/v1/session/platform/login" => "/administrador", "/api/v1/session/station/link" => "/vincular",
        "/api/v1/session/unlock" => "/desbloquear",
        "/api/v1/business/create" or "/api/v1/business/state" or "/api/v1/business/license" or "/api/v1/business/enrollment" => "/negocios",
        "/api/v1/session/password" => "/mi-cuenta",
        "/api/v1/business/settings" => PanelPage(context, "/configuracion"),
        "/api/v1/staff/save" or "/api/v1/staff/clear-face" or "/api/v1/face/enroll" => PanelPage(context, "/personal"),
        _ => "/"
    };

    private static IResult Success(HttpContext context, string path, string message) => WantsJson(context)
        ? Results.Ok(new { message, path }) : Results.Redirect(WithMessage(path, "aviso", message));

    private static IResult Failure(HttpContext context, string message, int status) => WantsJson(context)
        ? Results.Json(new { message }, statusCode: status) : Results.Redirect(WithMessage(ReturnPage(context), "error", message));

    private static string WithMessage(string path, string key, string message) =>
        path + (path.Contains('?') ? "&" : "?") + key + "=" + Uri.EscapeDataString(message);

    private static bool WantsJson(HttpContext context) => context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}
