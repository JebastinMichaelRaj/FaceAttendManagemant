using FaceAttend.Data.Repositories;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

/// <summary>JSON endpoints used by the camera pages. Errors are returned as {error, kind} by the exception middleware.</summary>
[ApiController, Route("api/face")]
public class FaceApiController(
    IEnrollmentService enrollment, IAttendanceService attendance, IAccessService access, ISessionRepository sessions) : AppController
{
    /// <summary>Enrol 3-8 face samples (descriptor + cropped JPEG) for a student.</summary>
    [HttpPost("enroll/{studentId:int}")]
    [RequestSizeLimit(12_000_000)]
    public async Task<IActionResult> Enroll(int studentId, [FromBody] EnrollRequest request, CancellationToken ct)
    {
        var n = await enrollment.EnrollAsync(studentId, request, ct);
        return Ok(new { saved = n });
    }

    [HttpDelete("{studentId:int}/template/{faceTemplateId:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteTemplate(int studentId, int faceTemplateId)
    {
        await enrollment.DeleteTemplateAsync(studentId, faceTemplateId);
        return NoContent();
    }

    [HttpDelete("{studentId:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteAll(int studentId)
    {
        await enrollment.DeleteAllAsync(studentId);
        return NoContent();
    }

    /// <summary>One camera frame: face descriptors in, per-face result (and attendance marks) out.</summary>
    [HttpPost("recognize")]
    [RequestSizeLimit(4_000_000)]
    public async Task<ActionResult<RecognizeResponse>> Recognize([FromBody] RecognizeRequest request, CancellationToken ct)
    {
        var session = await access.GetSessionAsync(User, request.SessionId);
        return Ok(await attendance.RecognizeAsync(session, request, ct));
    }

    /// <summary>Live register for the kiosk page.</summary>
    [HttpGet("session/{sessionId:int}/roster")]
    public async Task<IActionResult> Roster(int sessionId)
    {
        var s = await access.GetSessionAsync(User, sessionId);
        var roster = await sessions.GetRosterAsync(sessionId);
        return Ok(new
        {
            status = s.Status,
            present = roster.Count(r => r.Status is "Present" or "Late"),
            total = roster.Count,
            students = roster.Select(r => new
            {
                r.StudentId, r.RollNumber, r.FullName, r.Status, r.Method, r.FaceCount,
                markedAt = r.MarkedAt?.ToString("HH:mm:ss"), photo = r.PhotoBlobName
            })
        });
    }
}
