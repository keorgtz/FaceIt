using FaceIt.Web;
using FaceIt.Web.Components;
using FaceIt.Web.Data;
using FaceIt.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--migrate").ToArray());
var configuration = builder.Configuration;
var production = !builder.Environment.IsDevelopment();
var postgres = configuration.GetConnectionString("FaceIt") ?? throw new InvalidOperationException("Configura ConnectionStrings__FaceIt.");
var redis = configuration.GetConnectionString("Redis") ?? throw new InvalidOperationException("Configura ConnectionStrings__Redis.");
var keysPath = configuration["DataProtection:KeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, ".faceit-keys");
builder.Services.AddRazorComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();
builder.Services.AddDbContext<FaceItDb>(options => options.UseNpgsql(postgres));
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis));
builder.Services.AddStackExchangeRedisCache(options => { options.InstanceName = "faceit:"; options.Configuration = redis; });
builder.Services.AddDataProtection().SetApplicationName("Endevour.FaceIt.Web").PersistKeysToFileSystem(Directory.CreateDirectory(keysPath));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<FaceRecognition>();
builder.Services.AddScoped<Accounts>();
builder.Services.AddScoped<Attendance>();
builder.Services.AddScoped<AttemptLimits>();
builder.Services.AddScoped<FaceItCookieEvents>();
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = production ? "__Host-FaceIt.Session" : "FaceIt.Dev.Session";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = production ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/denegado";
    options.EventsType = typeof(FaceItCookieEvents);
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Accounts.BusinessPolicy, policy => policy.RequireRole(WebRole.BusinessAdmin.ToString(), WebRole.Employee.ToString()))
    .AddPolicy(Accounts.ManagePolicy, policy => policy.RequireRole(WebRole.BusinessAdmin.ToString()))
    .AddPolicy(Accounts.PlatformPolicy, policy => policy.RequireRole(WebRole.PlatformAdmin.ToString()));
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = production ? "__Host-FaceIt.Form" : "FaceIt.Dev.Form";
    options.Cookie.Path = "/";
    options.Cookie.SecurePolicy = production ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 1_048_576;
    options.MemoryBufferThreshold = 1_048_576;
    options.ValueLengthLimit = 1024;
    options.ValueCountLimit = 25;
});
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1_048_576);
if (configuration["Proxy:TrustedNetwork"] is { Length: > 0 } trustedNetwork)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(trustedNetwork));
    });
}

var app = builder.Build();
if (args.Contains("--migrate", StringComparer.Ordinal) || configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<FaceItDb>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<Accounts>().Bootstrap(configuration, CancellationToken.None);
    if (args.Contains("--migrate", StringComparer.Ordinal)) return;
}

app.UseForwardedHeaders();
if (production)
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}
app.Use(async (context, next) =>
{
    var response = context.Response.Headers;
    response["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; media-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    response["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
    response["X-Content-Type-Options"] = "nosniff";
    response["Referrer-Policy"] = "same-origin";
    if (!Path.HasExtension(context.Request.Path.Value) || context.Request.Path.StartsWithSegments("/api") ||
        context.Request.Path == "/sw.js" || context.Request.Path == "/manifest.webmanifest")
        response.CacheControl = "no-store";
    await next();
});
var staticTypes = new FileExtensionContentTypeProvider();
staticTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = staticTypes });
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapFaceIt();
app.MapRazorComponents<App>();
await app.RunAsync();
