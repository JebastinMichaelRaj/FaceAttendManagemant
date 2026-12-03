using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FaceAttend.Controllers;

public class CoursesController(
    ICourseRepository courses, IDepartmentRepository departments, IUserRepository users, IStudentRepository students,
    IAccessService access, IFaceMatchingService matcher, IAuditService audit) : AppController
{
    public async Task<IActionResult> Index() => View(await courses.ListAsync(TeacherScope));

    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Create() { await LoadLookups(); return View("Edit", new CourseForm()); }

    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var c = await courses.GetByIdAsync(id);
        if (c is null) return NotFound();
        await LoadLookups();
        return View(new CourseForm
        {
            CourseId = c.CourseId, Code = c.Code, Name = c.Name, DepartmentId = c.DepartmentId, Semester = c.Semester,
            TeacherUserId = c.TeacherUserId, LateAfterMinutes = c.LateAfterMinutes, IsActive = c.IsActive
        });
    }

    [Authorize(Roles = "Admin"), HttpPost]
    public async Task<IActionResult> Edit(CourseForm f)
    {
        if (!ModelState.IsValid) { await LoadLookups(); return View(f); }
        try
        {
            var id = await courses.UpsertAsync(new Course
            {
                CourseId = f.CourseId, Code = f.Code.Trim().ToUpperInvariant(), Name = f.Name.Trim(), DepartmentId = f.DepartmentId,
                Semester = f.Semester?.Trim(), TeacherUserId = f.TeacherUserId, LateAfterMinutes = f.LateAfterMinutes, IsActive = f.IsActive
            });
            await audit.LogAsync(f.CourseId == 0 ? "CourseCreated" : "CourseUpdated", "Course", id, f.Code);
            Success("Course saved.");
            return RedirectToAction(nameof(Roster), new { id });
        }
        catch (AppException ex) { ModelState.AddModelError("", ex.Message); await LoadLookups(); return View(f); }
    }

    [Authorize(Roles = "Admin"), HttpPost]
    public Task<IActionResult> Delete(int id) => TryAsync(async () =>
    {
        await courses.DeleteAsync(id);
        matcher.InvalidateGalleries();
        await audit.LogAsync("CourseDeleted", "Course", id);
    }, "Course deleted.", () => RedirectToAction(nameof(Index)));

    // ------------------------------------------------------------ class list (enrolments)
    [HttpGet]
    public async Task<IActionResult> Roster(int id)
    {
        var course = await access.GetCourseAsync(User, id);
        return View(new CourseRosterViewModel { Course = course, Students = await courses.GetRosterAsync(id), Departments = await departments.ListAsync() });
    }

    /// <summary>JSON for the "add student" picker.</summary>
    [HttpGet]
    public async Task<IActionResult> Candidates(int id, string? q)
    {
        await access.GetCourseAsync(User, id);
        var list = await students.ListNotInCourseAsync(id, q);
        return Json(list.Select(s => new { s.StudentId, s.RollNumber, s.FullName, s.FaceCount }));
    }

    [HttpPost]
    public async Task<IActionResult> Enroll(int id, int studentId)
    {
        await access.GetCourseAsync(User, id);
        return await TryAsync(async () =>
        {
            await courses.EnrollAsync(id, studentId);
            matcher.InvalidateGalleries();
            await audit.LogAsync("StudentEnrolled", "Course", id, $"student {studentId}");
        }, "Student added to the course.", () => RedirectToAction(nameof(Roster), new { id }));
    }

    [HttpPost]
    public async Task<IActionResult> EnrollBulk(int id, int? departmentId, byte? year, string? section)
    {
        await access.GetCourseAsync(User, id);
        if (departmentId is null && year is null && string.IsNullOrWhiteSpace(section))
        {
            Fail("Pick at least one filter (department, year or section).");
            return RedirectToAction(nameof(Roster), new { id });
        }
        var n = await courses.EnrollByFilterAsync(id, departmentId, year, section);
        matcher.InvalidateGalleries();
        await audit.LogAsync("BulkEnrol", "Course", id, $"{n} students");
        Success($"{n} student(s) enrolled.");
        return RedirectToAction(nameof(Roster), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Unenroll(int id, int studentId)
    {
        await access.GetCourseAsync(User, id);
        return await TryAsync(async () =>
        {
            await courses.UnenrollAsync(id, studentId);
            matcher.InvalidateGalleries();
            await audit.LogAsync("StudentUnenrolled", "Course", id, $"student {studentId}");
        }, "Student removed from the course.", () => RedirectToAction(nameof(Roster), new { id }));
    }

    private async Task LoadLookups()
    {
        ViewBag.Departments = DeptList(await departments.ListAsync());
        var staff = await users.ListAsync();
        ViewBag.Teachers = new SelectList(staff.Where(u => u.IsActive).Select(u => new { u.UserId, Label = $"{u.FullName} ({u.Role})" }), "UserId", "Label");
    }
}
