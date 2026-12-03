using FaceAttend.Configuration;
using FaceAttend.Data;
using FaceAttend.Data.Repositories;
using FaceAttend.Middleware;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// ---------------------------------------------------------------- configuration (appsettings.json)
builder.Services.Configure<BlobStorageOptions>(cfg.GetSection(BlobStorageOptions.Section));
builder.Services.Configure<FaceRecognitionOptions>(cfg.GetSection(FaceRecognitionOptions.Section));
builder.Services.Configure<SecurityOptions>(cfg.GetSection(SecurityOptions.Section));
builder.Services.Configure<SeedOptions>(cfg.GetSection(SeedOptions.Section));
var security = cfg.GetSection(SecurityOptions.Section).Get<SecurityOptions>() ?? new SecurityOptions();

// ---------------------------------------------------------------- MVC + antiforgery
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()))
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNameCaseInsensitive = true);
builder.Services.AddAntiforgery(o => { o.HeaderName = "RequestVerificationToken"; o.Cookie.Name = "FaceAttend.Csrf"; });
builder.Services.AddHttpContextAccessor();

// ---------------------------------------------------------------- authentication / authorisation
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "FaceAttend.Auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/Denied";
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromMinutes(security.SessionTimeoutMinutes);
        // API callers get 401/403 JSON instead of an HTML redirect
        o.Events.OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 401; return Task.CompletedTask; }
            ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask;
        };
        o.Events.OnRedirectToAccessDenied = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 403; return Task.CompletedTask; }
            ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization(o =>
    o.AddPolicy("AdminOnly", p => p.RequireRole("Admin")));

// ---------------------------------------------------------------- data layer (ADO.NET + stored procedures)
builder.Services.AddSingleton<IDbHelper, DbHelper>();
builder.Services.AddSingleton<IUserRepository, UserRepository>();
builder.Services.AddSingleton<IDepartmentRepository, DepartmentRepository>();
builder.Services.AddSingleton<ISettingRepository, SettingRepository>();
builder.Services.AddSingleton<IAuditRepository, AuditRepository>();
builder.Services.AddSingleton<ICourseRepository, CourseRepository>();
builder.Services.AddSingleton<IStudentRepository, StudentRepository>();
builder.Services.AddSingleton<IFaceRepository, FaceRepository>();
builder.Services.AddSingleton<ISessionRepository, SessionRepository>();
builder.Services.AddSingleton<IAttendanceRepository, AttendanceRepository>();
builder.Services.AddSingleton<IReportRepository, ReportRepository>();

// ---------------------------------------------------------------- services
builder.Services.AddSingleton<IPasswordHasher, PasswordHasher>();
builder.Services.AddSingleton<ISettingsService, SettingsService>();
builder.Services.AddSingleton<IBlobStorageService, BlobStorageService>();
builder.Services.AddSingleton<IFaceMatchingService, FaceMatchingService>();
builder.Services.AddSingleton<IExportService, ExportService>();
builder.Services.AddSingleton<IAccessService, AccessService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IEnrollmentService, EnrollmentService>();
builder.Services.AddScoped<IAttendanceService, AttendanceService>();
builder.Services.AddHostedService<StartupInitializer>();
builder.Services.AddHostedService<MaintenanceWorker>();

var app = builder.Build();

// ---------------------------------------------------------------- pipeline
app.UseMiddleware<ExceptionHandlingMiddleware>();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "SAMEORIGIN";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// anonymous diagnostics: is the DB reachable? is blob storage reachable?
app.MapGet("/health", async (IUserRepository users, IBlobStorageService blobs) =>
{
    bool db, storage;
    try { await users.CountAsync(); db = true; } catch { db = false; }
    storage = await blobs.IsAvailableAsync();
    var body = new { database = db ? "ok" : "unreachable", blobStorage = storage ? "ok" : "unreachable" };
    return db && storage ? Results.Ok(body) : Results.Json(body, statusCode: 503);
}).AllowAnonymous();

app.MapControllerRoute(name: "default", pattern: "{controller=Dashboard}/{action=Index}/{id?}");

app.Run();
