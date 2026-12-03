using System.Collections.Concurrent;
using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using Microsoft.Extensions.Options;

namespace FaceAttend.Services;

public interface IAttendanceService
{
    Task<RecognizeResponse> RecognizeAsync(ClassSession session, RecognizeRequest request, CancellationToken ct = default);
    Task SetManualAsync(ClassSession session, int studentId, string status, string? remarks, int userId);
    Task ClearAsync(ClassSession session, int studentId);
    Task<int> MarkRemainingAsync(ClassSession session, string status, int userId);
}

public sealed class AttendanceService(
    IAttendanceRepository attendance, ISessionRepository sessions, IFaceMatchingService matcher, ISettingsService settings,
    IBlobStorageService blobs, IAuditService audit, IOptions<FaceRecognitionOptions> faceOpt, IOptions<BlobStorageOptions> blobOpt,
    ILogger<AttendanceService> log) : IAttendanceService
{
    private readonly FaceRecognitionOptions _f = faceOpt.Value;
    // throttles "Unknown face" log rows (a stranger standing in front of the camera must not flood the table)
    private static readonly ConcurrentDictionary<int, DateTime> LastUnknownLog = new();

    public async Task<RecognizeResponse> RecognizeAsync(ClassSession session, RecognizeRequest req, CancellationToken ct = default)
    {
        if (session.Status != "Open")
            throw new AppException(session.Status == "Closed" ? "This session is closed." : "Start the session first (status must be Open).", ErrorKind.Rule);
        if (req.Descriptors.Count == 0) return new RecognizeResponse { EnrolledCount = session.EnrolledCount, PresentCount = session.PresentCount };
        if (req.Descriptors.Count > _f.MaxFacesPerFrame)
            throw new AppException($"Too many faces in one frame (max {_f.MaxFacesPerFrame}).");

        var gallery = await matcher.GetCourseGalleryAsync(session.CourseId);
        if (gallery.Count == 0)
            throw new AppException("No student of this course has an enrolled face yet. Enrol faces first.", ErrorKind.Rule);

        var threshold = await settings.GetDoubleAsync("MatchThreshold", 0.5);
        var margin = await settings.GetDoubleAsync("AmbiguityMargin", 0.04);

        var response = new RecognizeResponse();
        var newlyMarked = new List<int>();
        var seenInFrame = new HashSet<int>();

        for (var i = 0; i < req.Descriptors.Count; i++)
        {
            var fr = new FaceResult { Index = i };
            response.Faces.Add(fr);
            try { matcher.Validate(req.Descriptors[i]); }
            catch (AppException ex) { fr.Outcome = "Invalid"; fr.Message = ex.Message; continue; }

            var m = matcher.Match(req.Descriptors[i], gallery, threshold, margin);
            switch (m.Kind)
            {
                case MatchKind.Unknown:
                    fr.Outcome = "Unknown"; fr.Message = "Face not recognised.";
                    await LogThrottledUnknownAsync(session.SessionId, m.Distance);
                    continue;
                case MatchKind.Ambiguous:
                    fr.Outcome = "Ambiguous"; fr.Message = "Could not tell the student apart reliably. Look straight at the camera.";
                    await LogThrottledUnknownAsync(session.SessionId, m.Distance, "Ambiguous");
                    continue;
            }

            var st = m.Student!;
            fr.StudentId = st.StudentId; fr.Name = st.FullName; fr.RollNumber = st.RollNumber;
            fr.Confidence = Math.Round(Math.Clamp(1 - m.Distance, 0, 1), 3);

            if (!seenInFrame.Add(st.StudentId)) { fr.Outcome = "AlreadyMarked"; continue; }   // same student twice in one frame

            var result = await attendance.MarkFaceAsync(session.SessionId, st.StudentId, fr.Confidence.Value, null);
            fr.Outcome = result.Outcome; fr.Status = result.Status;
            switch (result.Outcome)
            {
                case "Marked":
                    newlyMarked.Add(st.StudentId);
                    fr.Message = result.Status == "Late" ? "Marked LATE" : "Marked present";
                    await SafeLogAsync(session.SessionId, st.StudentId, m.Distance, "Matched", null);
                    break;
                case "AlreadyMarked": fr.Message = $"Already marked {result.Status?.ToLowerInvariant()}"; break;
                case "SessionClosed": fr.Message = "Session is closed."; break;
                default: fr.Message = result.Outcome; break;
            }
        }

        // evidence image: uploaded once per frame, only when someone was newly marked. A storage outage never blocks attendance.
        if (newlyMarked.Count > 0 && !string.IsNullOrEmpty(req.Frame))
        {
            try
            {
                var jpeg = ImageUtil.DecodeJpegDataUrl(req.Frame, blobOpt.Value.MaxImageBytes);
                var name = await blobs.UploadCaptureAsync(session.SessionId, jpeg, ct);
                foreach (var id in newlyMarked) await attendance.SetCaptureAsync(session.SessionId, id, name);
            }
            catch (AppException ex)
            {
                response.CaptureStored = false;
                response.Warning = ex is StorageUnavailableException
                    ? "Attendance was saved, but the capture image could not be stored (storage unavailable)."
                    : "Attendance was saved, but the capture image was rejected: " + ex.Message;
                log.LogWarning(ex, "Capture image not stored for session {SessionId}", session.SessionId);
            }
        }

        var fresh = await sessions.GetByIdAsync(session.SessionId);
        response.PresentCount = fresh?.PresentCount ?? session.PresentCount;
        response.EnrolledCount = fresh?.EnrolledCount ?? session.EnrolledCount;
        return response;
    }

    private async Task LogThrottledUnknownAsync(int sessionId, double distance, string outcome = "Unknown")
    {
        var now = DateTime.UtcNow;
        if (LastUnknownLog.TryGetValue(sessionId, out var last) && now - last < TimeSpan.FromSeconds(10)) return;
        LastUnknownLog[sessionId] = now;
        await SafeLogAsync(sessionId, null, distance, outcome, null);
    }

    private async Task SafeLogAsync(int sessionId, int? studentId, double distance, string outcome, string? blob)
    {
        try { await attendance.LogRecognitionAsync(sessionId, studentId, distance >= double.MaxValue ? null : distance, outcome, blob); }
        catch (Exception ex) { log.LogWarning(ex, "Could not write recognition log"); }
    }

    public async Task SetManualAsync(ClassSession session, int studentId, string status, string? remarks, int userId)
    {
        if (!AttStatus.All.Contains(status)) throw new AppException("Invalid status.");
        await attendance.SetManualAsync(session.SessionId, studentId, status, string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(), userId);
        await audit.LogAsync("AttendanceManual", "Session", session.SessionId, $"student {studentId} -> {status}");
    }

    public async Task ClearAsync(ClassSession session, int studentId)
    {
        var blob = await attendance.ClearAsync(session.SessionId, studentId);
        await blobs.DeleteQuietlyAsync(BlobKind.Captures, blob);
        await audit.LogAsync("AttendanceCleared", "Session", session.SessionId, $"student {studentId}");
    }

    public async Task<int> MarkRemainingAsync(ClassSession session, string status, int userId)
    {
        if (!AttStatus.All.Contains(status)) throw new AppException("Invalid status.");
        var n = await attendance.MarkRemainingAsync(session.SessionId, status, userId);
        await audit.LogAsync("AttendanceBulk", "Session", session.SessionId, $"{n} students -> {status}");
        return n;
    }
}
