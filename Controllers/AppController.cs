using FaceAttend.Models.Entities;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FaceAttend.Controllers;

[Authorize]
public abstract class AppController : Controller
{
    protected int CurrentUserId => User.UserId();
    protected int? TeacherScope => User.TeacherScope();

    protected void Success(string msg) => TempData["Success"] = msg;
    protected void Fail(string msg) => TempData["Error"] = msg;

    protected static SelectList DeptList(IEnumerable<Department> d, int? selected = null) => new(d, nameof(Department.DepartmentId), nameof(Department.Name), selected);
    protected static SelectList CourseList(IEnumerable<Course> c, int? selected = null) =>
        new(c.Select(x => new { x.CourseId, Label = $"{x.Code} - {x.Name}" }), "CourseId", "Label", selected);

    /// <summary>Runs a POST action; AppException becomes a flash error and a redirect instead of a crash page.</summary>
    protected async Task<IActionResult> TryAsync(Func<Task> action, string successMessage, Func<IActionResult> onDone, Func<IActionResult>? onError = null)
    {
        try { await action(); if (!string.IsNullOrEmpty(successMessage)) Success(successMessage); return onDone(); }
        catch (AppException ex) { Fail(ex.Message); return (onError ?? onDone)(); }
    }
}
