using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using Microsoft.Extensions.Options;

namespace FaceAttend.Services;

/// <summary>
/// Runs every few minutes: (1) closes sessions that ended + grace period ago so absentees are recorded,
/// (2) once a day deletes capture images / recognition-log rows older than the retention period
/// (keeps the Azure free tier small and respects privacy).
/// </summary>
public sealed class MaintenanceWorker(
    ISessionRepository sessions, IAttendanceRepository attendance, IBlobStorageService blobs, ISettingsService settings,
    IOptions<BlobStorageOptions> blobOpt, ILogger<MaintenanceWorker> log) : BackgroundService
{
    private DateTime _lastCleanup = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ContinueWith(_ => { });
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var grace = await settings.GetIntAsync("AutoCloseGraceMin", 30);
                var closed = await sessions.AutoCloseExpiredAsync(grace);
                if (closed > 0) log.LogInformation("Auto-closed {Count} expired session(s)", closed);

                if (DateTime.UtcNow - _lastCleanup > TimeSpan.FromHours(24) && blobOpt.Value.CaptureRetentionDays > 0)
                {
                    var days = blobOpt.Value.CaptureRetentionDays;
                    var purged = await attendance.PurgeRecognitionLogAsync(days);
                    if (await blobs.IsAvailableAsync(stoppingToken))
                    {
                        var deleted = await blobs.DeleteCapturesOlderThanAsync(DateTimeOffset.UtcNow.AddDays(-days), stoppingToken);
                        log.LogInformation("Retention: removed {Blobs} capture image(s) and {Rows} log row(s)", deleted, purged);
                    }
                    _lastCleanup = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Maintenance cycle failed; will retry"); }

            try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>Creates the first administrator and the blob containers at start-up. Failures are logged, never fatal.</summary>
public sealed class StartupInitializer(
    IUserRepository users, IPasswordHasher hasher, IBlobStorageService blobs,
    IOptions<SeedOptions> seed, ILogger<StartupInitializer> log) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        try
        {
            if (await users.CountAsync() == 0)
            {
                var s = seed.Value;
                await users.CreateAsync(s.AdminUsername, hasher.Hash(s.AdminPassword), s.AdminFullName, null, "Admin");
                log.LogWarning("Created default administrator '{User}'. Change the password after first login!", s.AdminUsername);
            }
            else if (seed.Value.ResetAdminPassword)
            {
                var admin = await users.GetByUsernameAsync(seed.Value.AdminUsername);
                if (admin is not null)
                {
                    await users.SetPasswordAsync(admin.UserId, hasher.Hash(seed.Value.AdminPassword));
                    log.LogWarning("Seed:ResetAdminPassword is ON - password of '{User}' was reset. Turn the flag off again!", admin.Username);
                }
                else log.LogWarning("Seed:ResetAdminPassword is ON but user '{User}' does not exist.", seed.Value.AdminUsername);
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Database not ready. Run /Database/01_CreateDatabase.sql and 02_StoredProcedures.sql, then restart.");
        }

        try { await blobs.EnsureContainersAsync(ct); }
        catch (Exception ex) { log.LogWarning(ex, "Blob storage not reachable. Start Azurite (or fix BlobStorage:ConnectionString)."); }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
