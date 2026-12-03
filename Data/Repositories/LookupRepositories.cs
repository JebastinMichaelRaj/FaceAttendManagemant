using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IDepartmentRepository
{
    Task<List<Department>> ListAsync();
    Task<int> UpsertAsync(int? id, string code, string name);
    Task DeleteAsync(int id);
}

public sealed class DepartmentRepository(IDbHelper db) : IDepartmentRepository
{
    public Task<List<Department>> ListAsync() => db.QueryAsync("dbo.usp_Department_List", r => new Department
    {
        DepartmentId = r.I("DepartmentId"), Code = r.S("Code"), Name = r.S("Name"),
        StudentCount = r.I("StudentCount"), CourseCount = r.I("CourseCount")
    });
    public async Task<int> UpsertAsync(int? id, string code, string name) =>
        await db.ScalarAsync<int>("dbo.usp_Department_Upsert", P("DepartmentId", id), P("Code", code), P("Name", name));
    public Task DeleteAsync(int id) => db.ExecuteAsync("dbo.usp_Department_Delete", P("DepartmentId", id));
}

public interface ISettingRepository
{
    Task<List<SettingItem>> ListAsync();
    Task SetAsync(string key, string value);
}

public sealed class SettingRepository(IDbHelper db) : ISettingRepository
{
    public Task<List<SettingItem>> ListAsync() => db.QueryAsync("dbo.usp_Setting_List",
        r => new SettingItem { SettingKey = r.S("SettingKey"), SettingValue = r.S("SettingValue"), Description = r.SN("Description") });
    public Task SetAsync(string key, string value) => db.ExecuteAsync("dbo.usp_Setting_Set", P("SettingKey", key), P("SettingValue", value));
}

public interface IAuditRepository
{
    Task AddAsync(int? userId, string? username, string action, string? entity, string? entityId, string? details);
    Task<List<AuditEntry>> ListAsync(int top, string? search);
}

public sealed class AuditRepository(IDbHelper db) : IAuditRepository
{
    public Task AddAsync(int? userId, string? username, string action, string? entity, string? entityId, string? details) =>
        db.ExecuteAsync("dbo.usp_Audit_Add", P("UserId", userId), P("Username", username), P("Action", action),
            P("Entity", entity), P("EntityId", entityId), P("Details", details is { Length: > 500 } ? details[..500] : details));

    public Task<List<AuditEntry>> ListAsync(int top, string? search) => db.QueryAsync("dbo.usp_Audit_List", r => new AuditEntry
    {
        AuditId = r.L("AuditId"), Username = r.SN("Username"), Action = r.S("Action"), Entity = r.SN("Entity"),
        EntityId = r.SN("EntityId"), Details = r.SN("Details"), CreatedAt = r.DT("CreatedAt")
    }, P("Top", top), P("Search", string.IsNullOrWhiteSpace(search) ? null : search));
}
