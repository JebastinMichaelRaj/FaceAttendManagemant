using FaceAttend.Data.Repositories;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

[Authorize(Roles = "Admin")]
public class DepartmentsController(IDepartmentRepository repo, IAuditService audit) : AppController
{
    public async Task<IActionResult> Index() => View(await repo.ListAsync());

    [HttpPost]
    public async Task<IActionResult> Save(int? id, string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) { Fail("Code and name are required."); return RedirectToAction(nameof(Index)); }
        return await TryAsync(async () =>
        {
            var saved = await repo.UpsertAsync(id, code.Trim().ToUpperInvariant(), name.Trim());
            await audit.LogAsync(id is null ? "DepartmentCreated" : "DepartmentUpdated", "Department", saved, name);
        }, "Department saved.", () => RedirectToAction(nameof(Index)));
    }

    [HttpPost]
    public Task<IActionResult> Delete(int id) => TryAsync(async () =>
    {
        await repo.DeleteAsync(id);
        await audit.LogAsync("DepartmentDeleted", "Department", id);
    }, "Department deleted.", () => RedirectToAction(nameof(Index)));
}
