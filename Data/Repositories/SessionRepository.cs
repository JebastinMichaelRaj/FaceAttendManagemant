using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface ISessionRepository
{
    Task<int> CreateAsync(int courseId, string title, DateTime date, TimeSpan start, TimeSpan end, int? lateMinutes, int? createdBy);
    Task<int> CreateRecurringAsync(int courseId, string title, DateTime from, DateTime to, int daysMask, TimeSpan start, TimeSpan end, int? lateMinutes, int? createdBy);
    Task UpdateAsync(ClassSession s);
    Task<ClassSession?> GetByIdAsync(int id);
    Task<List<ClassSession>> ListAsync(int? courseId, int? teacherUserId, DateTime? from, DateTime? to, string? status);
    Task SetStatusAsync(int id, string status);
    Task<int> AutoCloseExpiredAsync(int graceMinutes);
    Task DeleteAsync(int id);
    Task<List<RosterEntry>> GetRosterAsync(int sessionId);
}

public sealed class SessionRepository(IDbHelper db) : ISessionRepository
{
    internal static ClassSession Map(SqlDataReader r) => new()
    {
        SessionId = r.I("SessionId"), CourseId = r.I("CourseId"), Title = r.S("Title"), SessionDate = r.DT("SessionDate"),
        StartTime = r.TS("StartTime"), EndTime = r.TS("EndTime"), Status = r.S("Status"), LateAfterMinutes = r.I("LateAfterMinutes"),
        CreatedBy = r.IN("CreatedBy"), CreatedAt = r.DT("CreatedAt"), ClosedAt = r.DTN("ClosedAt"),
        CourseCode = r.S("CourseCode"), CourseName = r.S("CourseName"), TeacherUserId = r.IN("TeacherUserId"),
        EnrolledCount = r.I("EnrolledCount"), PresentCount = r.I("PresentCount"), LateCount = r.I("LateCount"), AbsentCount = r.I("AbsentCount")
    };

    public async Task<int> CreateAsync(int courseId, string title, DateTime date, TimeSpan start, TimeSpan end, int? lateMinutes, int? createdBy) =>
        await db.ScalarAsync<int>("dbo.usp_Session_Create", P("CourseId", courseId), P("Title", title), P("SessionDate", date.Date),
            P("StartTime", start), P("EndTime", end), P("LateAfterMinutes", lateMinutes), P("CreatedBy", createdBy));

    public async Task<int> CreateRecurringAsync(int courseId, string title, DateTime from, DateTime to, int daysMask, TimeSpan start, TimeSpan end, int? lateMinutes, int? createdBy) =>
        await db.ScalarAsync<int>("dbo.usp_Session_CreateRecurring", P("CourseId", courseId), P("Title", title), P("StartDate", from.Date),
            P("EndDate", to.Date), P("DaysMask", daysMask), P("StartTime", start), P("EndTime", end), P("LateAfterMinutes", lateMinutes), P("CreatedBy", createdBy));

    public Task UpdateAsync(ClassSession s) => db.ExecuteAsync("dbo.usp_Session_Update", P("SessionId", s.SessionId), P("Title", s.Title),
        P("SessionDate", s.SessionDate.Date), P("StartTime", s.StartTime), P("EndTime", s.EndTime), P("LateAfterMinutes", s.LateAfterMinutes));

    public Task<ClassSession?> GetByIdAsync(int id) => db.QuerySingleAsync("dbo.usp_Session_GetById", Map, P("SessionId", id));

    public Task<List<ClassSession>> ListAsync(int? courseId, int? teacherUserId, DateTime? from, DateTime? to, string? status) =>
        db.QueryAsync("dbo.usp_Session_List", Map, P("CourseId", courseId), P("TeacherUserId", teacherUserId),
            P("From", from?.Date), P("To", to?.Date), P("Status", string.IsNullOrWhiteSpace(status) ? null : status));

    public Task SetStatusAsync(int id, string status) => db.ExecuteAsync("dbo.usp_Session_SetStatus", P("SessionId", id), P("Status", status));
    public async Task<int> AutoCloseExpiredAsync(int graceMinutes) => await db.ScalarAsync<int>("dbo.usp_Session_AutoCloseExpired", P("GraceMinutes", graceMinutes));
    public Task DeleteAsync(int id) => db.ExecuteAsync("dbo.usp_Session_Delete", P("SessionId", id));

    public Task<List<RosterEntry>> GetRosterAsync(int sessionId) => db.QueryAsync("dbo.usp_Session_Roster", r => new RosterEntry
    {
        StudentId = r.I("StudentId"), RollNumber = r.S("RollNumber"), FullName = r.S("FullName"), PhotoBlobName = r.SN("PhotoBlobName"),
        AttendanceId = r.IsDBNull(r.GetOrdinal("AttendanceId")) ? null : r.L("AttendanceId"), Status = r.SN("Status"), Method = r.SN("Method"),
        Confidence = r.DN("Confidence"), CaptureBlobName = r.SN("CaptureBlobName"), Remarks = r.SN("Remarks"),
        MarkedAt = r.DTN("MarkedAt"), FaceCount = r.I("FaceCount")
    }, P("SessionId", sessionId));
}
