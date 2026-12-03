using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IAttendanceRepository
{
    Task<MarkResult> MarkFaceAsync(int sessionId, int studentId, double confidence, string? captureBlob);
    Task SetCaptureAsync(int sessionId, int studentId, string captureBlob);
    Task SetManualAsync(int sessionId, int studentId, string status, string? remarks, int? markedBy);
    Task<int> MarkRemainingAsync(int sessionId, string status, int? markedBy);
    Task<string?> ClearAsync(int sessionId, int studentId);
    Task LogRecognitionAsync(int? sessionId, int? studentId, double? distance, string outcome, string? captureBlob);
    Task<List<RecognitionLogEntry>> RecentRecognitionsAsync(int sessionId, int top);
    Task<int> PurgeRecognitionLogAsync(int olderThanDays);
}

public sealed class AttendanceRepository(IDbHelper db) : IAttendanceRepository
{
    public async Task<MarkResult> MarkFaceAsync(int sessionId, int studentId, double confidence, string? captureBlob)
    {
        var rows = await db.QueryAsync("dbo.usp_Attendance_MarkFace",
            r => new MarkResult { Outcome = r.S("Outcome"), Status = r.SN("Status"), MarkedAt = r.DTN("MarkedAt") },
            P("SessionId", sessionId), P("StudentId", studentId), P("Confidence", confidence), P("CaptureBlobName", captureBlob));
        return rows.FirstOrDefault() ?? new MarkResult { Outcome = "Error" };
    }

    public Task SetCaptureAsync(int sessionId, int studentId, string captureBlob) =>
        db.ExecuteAsync("dbo.usp_Attendance_SetCapture", P("SessionId", sessionId), P("StudentId", studentId), P("CaptureBlobName", captureBlob));

    public Task SetManualAsync(int sessionId, int studentId, string status, string? remarks, int? markedBy) =>
        db.ExecuteAsync("dbo.usp_Attendance_SetManual", P("SessionId", sessionId), P("StudentId", studentId), P("Status", status),
            P("Remarks", remarks), P("MarkedBy", markedBy));

    public async Task<int> MarkRemainingAsync(int sessionId, string status, int? markedBy) =>
        await db.ScalarAsync<int>("dbo.usp_Attendance_MarkRemaining", P("SessionId", sessionId), P("Status", status), P("MarkedBy", markedBy));

    public async Task<string?> ClearAsync(int sessionId, int studentId)
    {
        var blobs = await db.QueryAsync("dbo.usp_Attendance_Clear", r => r.SN("CaptureBlobName"), P("SessionId", sessionId), P("StudentId", studentId));
        return blobs.FirstOrDefault();
    }

    public Task LogRecognitionAsync(int? sessionId, int? studentId, double? distance, string outcome, string? captureBlob) =>
        db.ExecuteAsync("dbo.usp_Recognition_Log", P("SessionId", sessionId), P("StudentId", studentId), P("Distance", distance),
            P("Outcome", outcome), P("CaptureBlobName", captureBlob));

    public Task<List<RecognitionLogEntry>> RecentRecognitionsAsync(int sessionId, int top) =>
        db.QueryAsync("dbo.usp_Recognition_Recent", r => new RecognitionLogEntry
        {
            LogId = r.L("LogId"), StudentId = r.IN("StudentId"), StudentName = r.SN("StudentName"), RollNumber = r.SN("RollNumber"),
            Distance = r.DN("Distance"), Outcome = r.S("Outcome"), CaptureBlobName = r.SN("CaptureBlobName"), CreatedAt = r.DT("CreatedAt")
        }, P("SessionId", sessionId), P("Top", top));

    public async Task<int> PurgeRecognitionLogAsync(int olderThanDays) =>
        await db.ScalarAsync<int>("dbo.usp_Recognition_Purge", P("OlderThanDays", olderThanDays));
}
