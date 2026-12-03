using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FaceAttend.Controllers;

public class AttendanceController(
    ISessionRepository sessions, IAttendanceRepository attendance, IAttendanceService service, IAccessService access,
    IOptions<FaceRecognitionOptions> faceOpt) : AppController
{
    /// <summary>Camera page: recognises faces and marks students automatically.</summary>
    [HttpGet]
    public async Task<IActionResult> Live(int id)
    {
        var s = await access.GetSessionAsync(User, id);
        if (s.Status != "Open")
        {
            Fail(s.Status == "Closed" ? "This session is closed. Re-open it to continue scanning." : "Start the session before opening the camera.");
            return RedirectToAction("Details", "Sessions", new { id });
        }
        return View(new LiveViewModel
        {
            Session = s, Roster = await sessions.GetRosterAsync(id),
            MinDetectionScore = faceOpt.Value.MinDetectionScore, MaxFaces = faceOpt.Value.MaxFacesPerFrame
        });
    }

    [HttpPost]
    public async Task<IActionResult> SetManual(int sessionId, int studentId, string status, string? remarks, string? returnTo)
    {
        var s = await access.GetSessionAsync(User, sessionId);
        return await TryAsync(() => service.SetManualAsync(s, studentId, status, remarks, CurrentUserId), "Attendance updated.", () => Back(sessionId, returnTo));
    }

    [HttpPost]
    public async Task<IActionResult> Clear(int sessionId, int studentId, string? returnTo)
    {
        var s = await access.GetSessionAsync(User, sessionId);
        return await TryAsync(() => service.ClearAsync(s, studentId), "Record removed.", () => Back(sessionId, returnTo));
    }

    [HttpPost]
    public async Task<IActionResult> MarkRemaining(int sessionId, string status)
    {
        var s = await access.GetSessionAsync(User, sessionId);
        return await TryAsync(async () => Success($"{await service.MarkRemainingAsync(s, status, CurrentUserId)} student(s) set to {status}."),
            "", () => RedirectToAction("Details", "Sessions", new { id = sessionId }));
    }

    /// <summary>Recent recognition attempts (matched / unknown faces) for a session.</summary>
    [HttpGet]
    public async Task<IActionResult> Log(int id)
    {
        var s = await access.GetSessionAsync(User, id);
        ViewBag.Session = s;
        return View(await attendance.RecentRecognitionsAsync(id, 200));
    }

    private IActionResult Back(int sessionId, string? returnTo) =>
        returnTo == "live" ? RedirectToAction(nameof(Live), new { id = sessionId }) : RedirectToAction("Details", "Sessions", new { id = sessionId });
}
