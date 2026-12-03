using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IUserRepository
{
    Task<int> CountAsync();
    Task<AppUser?> GetByUsernameAsync(string username);
    Task<AppUser?> GetByIdAsync(int id);
    Task<List<AppUser>> ListAsync(string? role = null);
    Task<int> CreateAsync(string username, string passwordHash, string fullName, string? email, string role);
    Task UpdateAsync(int id, string fullName, string? email, string role, bool isActive);
    Task SetPasswordAsync(int id, string passwordHash);
    Task RegisterLoginAsync(int id, bool success, int maxFailures, int lockMinutes);
}

public sealed class UserRepository(IDbHelper db) : IUserRepository
{
    private static AppUser Map(SqlDataReader r) => new()
    {
        UserId = r.I("UserId"), Username = r.S("Username"), PasswordHash = r.S("PasswordHash"), FullName = r.S("FullName"),
        Email = r.SN("Email"), Role = r.S("Role"), IsActive = r.B("IsActive"), FailedLogins = r.I("FailedLogins"),
        LockoutUntil = r.DTN("LockoutUntil"), LastLoginAt = r.DTN("LastLoginAt"), CreatedAt = r.DT("CreatedAt")
    };

    public async Task<int> CountAsync() => await db.ScalarAsync<int>("dbo.usp_User_Count");
    public Task<AppUser?> GetByUsernameAsync(string username) => db.QuerySingleAsync("dbo.usp_User_GetByUsername", Map, P("Username", username));
    public Task<AppUser?> GetByIdAsync(int id) => db.QuerySingleAsync("dbo.usp_User_GetById", Map, P("UserId", id));
    public Task<List<AppUser>> ListAsync(string? role = null) => db.QueryAsync("dbo.usp_User_List", Map, P("Role", role));
    public async Task<int> CreateAsync(string username, string passwordHash, string fullName, string? email, string role) =>
        await db.ScalarAsync<int>("dbo.usp_User_Create", P("Username", username), P("PasswordHash", passwordHash),
            P("FullName", fullName), P("Email", email), P("Role", role));
    public Task UpdateAsync(int id, string fullName, string? email, string role, bool isActive) =>
        db.ExecuteAsync("dbo.usp_User_Update", P("UserId", id), P("FullName", fullName), P("Email", email), P("Role", role), P("IsActive", isActive));
    public Task SetPasswordAsync(int id, string passwordHash) =>
        db.ExecuteAsync("dbo.usp_User_SetPassword", P("UserId", id), P("PasswordHash", passwordHash));
    public Task RegisterLoginAsync(int id, bool success, int maxFailures, int lockMinutes) =>
        db.ExecuteAsync("dbo.usp_User_RegisterLogin", P("UserId", id), P("Success", success), P("MaxFailures", maxFailures), P("LockMinutes", lockMinutes));
}
