using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

[Authorize(Roles = "Admin")]
public class UsersController(IUserRepository users, IPasswordHasher hasher, IAuditService audit) : AppController
{
    public async Task<IActionResult> Index() => View(await users.ListAsync());

    [HttpGet] public IActionResult Create() => View("Edit", new UserForm());

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var u = await users.GetByIdAsync(id);
        if (u is null) return NotFound();
        return View(new UserForm { UserId = u.UserId, Username = u.Username, FullName = u.FullName, Email = u.Email, Role = u.Role, IsActive = u.IsActive });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(UserForm f)
    {
        if (f.UserId == 0 && string.IsNullOrWhiteSpace(f.Password)) ModelState.AddModelError(nameof(f.Password), "Password is required for new users.");
        if (f.Role is not (Roles.Admin or Roles.Teacher)) ModelState.AddModelError(nameof(f.Role), "Invalid role.");
        if (f.UserId != 0) ModelState.Remove(nameof(f.Username));        // username is immutable
        if (!ModelState.IsValid) return View(f);
        try
        {
            if (f.UserId == 0)
            {
                var id = await users.CreateAsync(f.Username.Trim(), hasher.Hash(f.Password!), f.FullName.Trim(), f.Email, f.Role);
                await audit.LogAsync("UserCreated", "User", id, f.Username);
            }
            else
            {
                if (f.UserId == CurrentUserId && (!f.IsActive || f.Role != Roles.Admin))
                    throw new AppException("You cannot deactivate or demote your own account.", ErrorKind.Rule);
                await users.UpdateAsync(f.UserId, f.FullName.Trim(), f.Email, f.Role, f.IsActive);
                if (!string.IsNullOrWhiteSpace(f.Password)) await users.SetPasswordAsync(f.UserId, hasher.Hash(f.Password));
                await audit.LogAsync("UserUpdated", "User", f.UserId, f.Username);
            }
            Success("User saved.");
            return RedirectToAction(nameof(Index));
        }
        catch (AppException ex) { ModelState.AddModelError("", ex.Message); return View(f); }
    }
}
