using System.Globalization;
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
        api.MapGet("/reports/export", Export).RequireAuthorization(Accounts.ManagePolicy);
        var actions = api.MapGroup("").AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            try
            {
                await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                return await next(invocation);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { message = "La solicitud venció. Recarga la página." }); }
            catch (RedisException) { return Failure(context, "El servicio está temporalmente ocupado. Intenta de nuevo.", 503); }
            catch (WebRuleException error) { return Failure(context, error.Message, 400); }
            catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            { return Failure(context, "Ese usuario o código ya existe.", 409); }
        });
        actions.MapPost("/session/login", Login).AllowAnonymous();
        actions.MapPost("/session/password", ChangePassword).RequireAuthorization();
        actions.MapPost("/session/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/login");
        }).RequireAuthorization();
        actions.MapPost("/business/create", BusinessCreate).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/state", BusinessState).RequireAuthorization(Accounts.PlatformPolicy);
        actions.MapPost("/business/settings", Settings).RequireAuthorization(Accounts.ManagePolicy);
        actions.MapPost("/staff/save", SaveStaff).RequireAuthorization(Accounts.ManagePolicy);
        actions.MapPost("/staff/clear-face", ClearFace).RequireAuthorization(Accounts.ManagePolicy);
        actions.MapPost("/face/enroll", Enroll).RequireAuthorization(Accounts.BusinessPolicy);
        actions.MapPost("/punch", Mark).RequireAuthorization(Accounts.BusinessPolicy);
    }

    private static async Task<IResult> Login(HttpContext context, Accounts accounts, AttemptLimits limits, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var business = Accounts.Normalize(Field(form, "business"));
        var username = Accounts.Normalize(Field(form, "username"));
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!await limits.Allow("login-ip", address, 100, 60) || !await limits.Allow("login-account", $"{business}/{username}", 10, 60))
            return Failure(context, "Demasiados intentos. Espera un minuto.", 429);
        var person = await accounts.Authenticate(business, username, Field(form, "password"), ct);
        if (person is null) return Failure(context, "Revisa el negocio, usuario o contraseña.", 401);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, SessionAccount.From(person).Principal());
        return Results.Redirect(person.Role == WebRole.PlatformAdmin ? "/negocios" : "/");
    }

    private static async Task<IResult> BusinessCreate(HttpContext context, FaceItDb db, Accounts accounts, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var business = new Business { Slug = Accounts.BusinessSlug(Field(form, "slug")), Name = Accounts.Name(Field(form, "name")),
            TimeZoneId = Accounts.TimeZoneId(Field(form, "timeZone")) };
        db.Accounts.Add(accounts.CreateAccount(business, Field(form, "username"), Field(form, "administrator"), Field(form, "password"), WebRole.BusinessAdmin));
        await db.SaveChangesAsync(ct);
        return Success(context, "/negocios", "Negocio creado.");
    }

    private static async Task<IResult> ChangePassword(HttpContext context, FaceItDb db, Accounts accounts,
        AttemptLimits limits, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        if (!await limits.Allow("password", $"{actor.BusinessId}/{actor.Id}", 8, 60))
            return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
        var user = await CurrentAccount(db, actor, ct);
        if (!accounts.Verify(user, Field(form, "password")))
            throw new WebRuleException("La contraseña actual no coincide.");
        var newPassword = Field(form, "newPassword");
        if (newPassword != Field(form, "confirmation"))
            throw new WebRuleException("Las contraseñas nuevas no coinciden.");
        var hash = accounts.HashPassword(user, newPassword);
        if (await db.Accounts.Where(x => x.Id == actor.Id && x.BusinessId == actor.BusinessId && x.IsActive &&
            x.Business.IsActive && x.SessionVersion == actor.SessionVersion).ExecuteUpdateAsync(change => change
                .SetProperty(x => x.PasswordHash, hash).SetProperty(x => x.SessionVersion, x => x.SessionVersion + 1), ct) == 0)
            throw new WebRuleException("La cuenta cambió. Vuelve a iniciar sesión.");
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            (actor with { SessionVersion = actor.SessionVersion + 1 }).Principal());
        return Success(context, "/mi-cuenta", "Contraseña actualizada.");
    }

    private static async Task<IResult> BusinessState(HttpContext context, FaceItDb db, CancellationToken ct)
    {
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        var active = Field(form, "active") == "true";
        if (await db.Businesses.Where(x => x.Id == id && !x.IsPlatform)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.IsActive, active), ct) == 0)
            throw new WebRuleException("El negocio ya no está disponible.");
        return Success(context, "/negocios", active ? "Negocio habilitado." : "Negocio suspendido.");
    }

    private static async Task<IResult> Settings(HttpContext context, FaceItDb db, Attendance attendance, CancellationToken ct)
    {
        var member = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        var business = await db.Businesses.SingleAsync(x => x.Id == member.BusinessId, ct);
        business.Name = Accounts.Name(Field(form, "name"));
        business.TimeZoneId = Accounts.TimeZoneId(Field(form, "timeZone"));
        business.FaceEnabled = form.ContainsKey("faceEnabled");
        if (!double.TryParse(Field(form, "threshold"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var threshold) ||
            !double.IsFinite(threshold) || threshold is < .35 or > .85)
            throw new WebRuleException("Usa un umbral facial entre 0.35 y 0.85.");
        business.FaceThreshold = threshold;
        await db.SaveChangesAsync(ct);
        await attendance.Invalidate(member.BusinessId, ct);
        return Success(context, "/configuracion", "Configuración guardada.");
    }

    private static async Task<IResult> SaveStaff(HttpContext context, FaceItDb db, Accounts accounts, Attendance attendance, CancellationToken ct)
    {
        var member = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        var role = Field(form, "role") switch
        {
            nameof(WebRole.BusinessAdmin) => WebRole.BusinessAdmin,
            nameof(WebRole.Employee) => WebRole.Employee,
            _ => throw new WebRuleException("Selecciona un rol válido.")
        };
        int? id = Field(form, "id").Length == 0 ? null : Identifier(form, "id");
        var active = form.ContainsKey("active");
        if (id == member.Id && (!active || role != WebRole.BusinessAdmin))
            throw new WebRuleException("Tu cuenta debe seguir activa y conservar el rol de administrador.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Businesses\" WHERE \"Id\" = {member.BusinessId} FOR UPDATE", ct);
        if (!await db.Accounts.AnyAsync(x => x.Id == member.Id && x.BusinessId == member.BusinessId && x.IsActive &&
            x.Business.IsActive && x.Role == WebRole.BusinessAdmin && x.SessionVersion == member.SessionVersion, ct))
            throw new WebRuleException("Tu sesión cambió. Vuelve a iniciar sesión.");

        if (id is null)
        {
            var business = await db.Businesses.SingleAsync(x => x.Id == member.BusinessId, ct);
            var newAccount = accounts.CreateAccount(business, Field(form, "username"), Field(form, "name"), Field(form, "password"), role);
            newAccount.IsActive = active;
            db.Accounts.Add(newAccount);
        }
        else
        {
            var user = await db.Accounts.SingleOrDefaultAsync(x => x.BusinessId == member.BusinessId && x.Id == id, ct)
                ?? throw new WebRuleException("El usuario no está disponible en este negocio.");
            var newPassword = Field(form, "password");
            if (user.Role == WebRole.Employee && role == WebRole.BusinessAdmin && newPassword.Length == 0)
                throw new WebRuleException("Asigna una nueva contraseña al promover a un administrador.");
            if (user.IsActive != active || user.Role != role || newPassword.Length != 0) user.SessionVersion++;
            user.Role = role;
            user.Username = Accounts.NormalizeUsername(Field(form, "username"));
            user.DisplayName = Accounts.Name(Field(form, "name"));
            user.IsActive = active;
            if (newPassword.Length != 0) user.PasswordHash = accounts.HashPassword(user, newPassword);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await attendance.Invalidate(member.BusinessId, ct);
        return Success(context, "/personal", "Usuario guardado.");
    }

    private static async Task<IResult> ClearFace(HttpContext context, FaceItDb db, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        var form = await context.Request.ReadFormAsync(ct);
        var id = Identifier(form, "id");
        if (await db.Accounts.Where(x => x.BusinessId == actor.BusinessId && x.Id == id)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ProtectedFace, (byte[]?)null), ct) == 0)
            throw new WebRuleException("El usuario no está disponible en este negocio.");
        return Success(context, "/personal", "Registro facial eliminado.");
    }

    private static async Task<IResult> Enroll(HttpContext context, FaceItDb db, Accounts accounts, FaceRecognition recognition,
        AttemptLimits limits, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        if (!await limits.Allow("enroll", $"{actor.BusinessId}/{actor.Id}", 8, 60))
            return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
        var user = await CurrentAccount(db, actor, ct);
        var form = await context.Request.ReadFormAsync(ct);
        if (!user.Business.FaceEnabled) throw new WebRuleException("El negocio desactivó el registro facial.");
        if (!accounts.Verify(user, Field(form, "password"))) throw new WebRuleException("La contraseña no coincide.");
        var captured = await recognition.Capture(form.Files.GetFile("photo"), ct);
        var protectedFace = recognition.Protect(user, captured);
        if (await db.Accounts.Where(x => x.BusinessId == actor.BusinessId && x.Id == actor.Id && x.IsActive && x.Business.FaceEnabled &&
            x.Business.IsActive && x.SessionVersion == actor.SessionVersion)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ProtectedFace, protectedFace), ct) == 0)
            throw new WebRuleException("El registro cambió mientras capturabas el rostro. Intenta otra vez.");
        return Success(context, "/rostro", "Rostro guardado.");
    }

    private static async Task<IResult> Mark(HttpContext context, FaceItDb db, Accounts accounts, Attendance attendance,
        FaceRecognition recognition, AttemptLimits limits, CancellationToken ct)
    {
        var actor = SessionAccount.Read(context.User);
        if (!await limits.Allow("punch", $"{actor.BusinessId}/{actor.Id}", 15, 60))
            return Failure(context, "Espera un minuto antes de volver a intentar.", 429);
        var form = await context.Request.ReadFormAsync(ct);
        if (!Guid.TryParse(Field(form, "requestId"), out var request) || request == Guid.Empty)
            throw new WebRuleException("Recarga la página antes de marcar otra vez.");
        var kind = Field(form, "kind") switch
        {
            "entry" => PunchKind.Entry, "exit" => PunchKind.Exit, _ => throw new WebRuleException("Selecciona entrada o salida.")
        };
        var user = await CurrentAccount(db, actor, ct);
        var method = Field(form, "method");
        if (method == "face")
        {
            if (!user.Business.FaceEnabled || user.ProtectedFace is null)
                throw new WebRuleException("Registra tu rostro o marca con contraseña.");
            var sample = await recognition.Capture(form.Files.GetFile("photo"), ct);
            if (!recognition.Matches(user, sample, user.Business.FaceThreshold))
                throw new WebRuleException("El rostro no coincide. Intenta de nuevo o usa la contraseña.");
        }
        else if (method != "password" || !accounts.Verify(user, Field(form, "password")))
            throw new WebRuleException("La contraseña no coincide.");

        var punch = await attendance.Record(actor, kind, method == "face" ? PunchMethod.Face : PunchMethod.Password,
            request, user.ProtectedFace, ct);
        return Success(context, "/", $"{Attendance.Kind(punch.Kind)} registrada a las {Attendance.Local(punch.OccurredUtc, actor.TimeZone):HH:mm}.");
    }

    private static async Task<IResult> Export(HttpContext context, Attendance attendance, string format, DateOnly from,
        DateOnly through, int? employee, PunchKind? movement, CancellationToken ct)
    {
        var session = SessionAccount.Read(context.User);
        if ((movement is { } kind && !Enum.IsDefined(kind)) || format is not ("csv" or "pdf")) return Results.BadRequest();
        try
        {
            var rows = await attendance.Report(session.BusinessId, session.TimeZone, from, through, employee, movement, 10001, ct);
            if (rows.Length > 10000) return Results.BadRequest("Acorta el periodo para exportar hasta 10,000 registros por archivo.");
            var name = $"asistencia-{from:yyyy-MM-dd}-{through:yyyy-MM-dd}.{format}";
            return format == "csv" ? Results.File(Exports.Csv(rows, session.TimeZone), "text/csv; charset=utf-8", name)
                : Results.File(Exports.Pdf(rows, session, new(from, through, employee, movement)), "application/pdf", name);
        }
        catch (WebRuleException error) { return Results.BadRequest(error.Message); }
    }

    private static async Task<Account> CurrentAccount(FaceItDb db, SessionAccount actor, CancellationToken ct) =>
        await db.Accounts.AsNoTracking().Include(x => x.Business).SingleOrDefaultAsync(x => x.BusinessId == actor.BusinessId &&
            x.Id == actor.Id && x.IsActive && x.Business.IsActive && x.SessionVersion == actor.SessionVersion, ct)
        ?? throw new WebRuleException("Tu sesión cambió. Vuelve a iniciar sesión.");

    private static string Field(IFormCollection form, string name) => form[name].ToString();
    private static int Identifier(IFormCollection form, string key) => int.TryParse(Field(form, key), out var id) && id > 0 ? id
        : throw new WebRuleException("Selecciona un registro válido.");

    private static string ReturnPage(HttpContext context) => context.Request.Path.Value switch
    {
        "/api/v1/session/login" => "/login", "/api/v1/business/create" or "/api/v1/business/state" => "/negocios",
        "/api/v1/session/password" => "/mi-cuenta",
        "/api/v1/business/settings" => "/configuracion", "/api/v1/staff/save" or "/api/v1/staff/clear-face" => "/personal",
        "/api/v1/face/enroll" => "/rostro", _ => "/"
    };

    private static IResult Success(HttpContext context, string path, string message) => WantsJson(context)
        ? Results.Ok(new { message }) : Results.Redirect($"{path}?aviso={Uri.EscapeDataString(message)}");

    private static IResult Failure(HttpContext context, string message, int status) => WantsJson(context)
        ? Results.Json(new { message }, statusCode: status) : Results.Redirect($"{ReturnPage(context)}?error={Uri.EscapeDataString(message)}");

    private static bool WantsJson(HttpContext context) => context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}
