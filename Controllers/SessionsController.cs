using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

public class SessionsController(ISessionRepository sessions, ICourseRepository courses, IAccessService access, IAuditService audit) : AppController
{
    public async Task<IActionResult> Index(SessionListViewModel q)
    {
        q.From ??= DateTime.Today.AddDays(-14);
        q.To ??= DateTime.Today.AddDays(14);
        q.Courses = await courses.ListAsync(TeacherScope);
        q.Sessions = await sessions.ListAsync(q.CourseId, TeacherScope, q.From, q.To, q.Status);
        return View(q);
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? courseId)
    {
        await LoadCourses();
        return View("Edit", new SessionForm { CourseId = courseId ?? 0 });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var s = await access.GetSessionAsync(User, id);
        await LoadCourses();
        return View(new SessionForm
        {
            SessionId = s.SessionId, CourseId = s.CourseId, Title = s.Title, SessionDate = s.SessionDate,
            StartTime = s.StartTime, EndTime = s.EndTime, LateAfterMinutes = s.LateAfterMinutes
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(SessionForm f)
    {
        if (f.EndTime <= f.StartTime) ModelState.AddModelError(nameof(f.EndTime), "End time must be after the start time.");
        if (f.SessionId == 0 && f.Recurring)
        {
            if (f.RepeatUntil is null) ModelState.AddModelError(nameof(f.RepeatUntil), "Choose an end date for the weekly repeat.");
            else if (f.RepeatUntil < f.SessionDate) ModelState.AddModelError(nameof(f.RepeatUntil), "The end date must not be before the first date.");
            if (f.Days.Count == 0) ModelState.AddModelError(nameof(f.Days), "Select at least one weekday.");
        }
        if (!ModelState.IsValid) { await LoadCourses(); return View(f); }

        try
        {
            await access.GetCourseAsync(User, f.CourseId);
            if (f.SessionId == 0)
            {
                if (f.Recurring)
                {
                    var mask = f.Days.Where(d => d is >= 0 and <= 6).Aggregate(0, (m, d) => m | (1 << d));
                    var n = await sessions.CreateRecurringAsync(f.CourseId, f.Title.Trim(), f.SessionDate, f.RepeatUntil!.Value, mask, f.StartTime, f.EndTime, f.LateAfterMinutes, CurrentUserId);
                    await audit.LogAsync("SessionsGenerated", "Course", f.CourseId, $"{n} sessions");
                    Success($"{n} session(s) generated.");
                    return RedirectToAction(nameof(Index), new { courseId = f.CourseId });
                }
                var id = await sessions.CreateAsync(f.CourseId, f.Title.Trim(), f.SessionDate, f.StartTime, f.EndTime, f.LateAfterMinutes, CurrentUserId);
                await audit.LogAsync("SessionCreated", "Session", id, f.Title);
                Success("Session created.");
                return RedirectToAction(nameof(Details), new { id });
            }
            await access.GetSessionAsync(User, f.SessionId);
            await sessions.UpdateAsync(new ClassSession
            {
                SessionId = f.SessionId, Title = f.Title.Trim(), SessionDate = f.SessionDate, StartTime = f.StartTime,
                EndTime = f.EndTime, LateAfterMinutes = f.LateAfterMinutes ?? 10
            });
            Success("Session updated.");
            return RedirectToAction(nameof(Details), new { id = f.SessionId });
        }
        catch (AppException ex) { ModelState.AddModelError("", ex.Message); await LoadCourses(); return View(f); }
    }

    public async Task<IActionResult> Details(int id)
    {
        var s = await access.GetSessionAsync(User, id);
        return View(new SessionDetailsViewModel { Session = s, Roster = await sessions.GetRosterAsync(id) });
    }

    [HttpPost] public Task<IActionResult> Start(int id) => ChangeStatus(id, "Open", "Session started. Students can now check in with their face.");
    [HttpPost] public Task<IActionResult> Close(int id) => ChangeStatus(id, "Closed", "Session closed. Students without a record were marked absent.");
    [HttpPost] public Task<IActionResult> Reopen(int id) => ChangeStatus(id, "Open", "Session re-opened.");

    private async Task<IActionResult> ChangeStatus(int id, string status, string message)
    {
        await access.GetSessionAsync(User, id);
        return await TryAsync(async () =>
        {
            await sessions.SetStatusAsync(id, status);
            await audit.LogAsync("Session" + status, "Session", id);
        }, message, () => RedirectToAction(nameof(Details), new { id }));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var s = await access.GetSessionAsync(User, id);
        return await TryAsync(async () =>
        {
            await sessions.DeleteAsync(id);
            await audit.LogAsync("SessionDeleted", "Session", id, s.Title);
        }, "Session deleted.", () => RedirectToAction(nameof(Index)));
    }

    private async Task LoadCourses() => ViewBag.Courses = CourseList(await courses.ListAsync(TeacherScope, null, true));
}
