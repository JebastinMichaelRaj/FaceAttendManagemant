using FaceAttend.Data.Repositories;

namespace FaceAttend.Services;

public interface IAuditService
{
    Task LogAsync(string action, string? entity = null, object? entityId = null, string? details = null);
}

/// <summary>Writes the audit trail. Never throws - an audit failure must not break the user's operation.</summary>
public sealed class AuditService(IAuditRepository repo, IHttpContextAccessor http, ILogger<AuditService> log) : IAuditService
{
    public async Task LogAsync(string action, string? entity = null, object? entityId = null, string? details = null)
    {
        try
        {
            var user = http.HttpContext?.User;
            var id = user?.Identity?.IsAuthenticated == true ? user.UserId() : (int?)null;
            await repo.AddAsync(id == 0 ? null : id, user?.Username(), action, entity, entityId?.ToString(), details);
        }
        catch (Exception ex) { log.LogWarning(ex, "Audit write failed for {Action}", action); }
    }
}
