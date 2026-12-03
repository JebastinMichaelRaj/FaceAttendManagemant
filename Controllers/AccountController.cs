using System.Security.Claims;
using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FaceAttend.Controllers;

public class AccountController(IUserRepository users, IPasswordHasher hasher, IAuditService audit,
    ISettingsService settings, IOptions<SecurityOptions> secOpt) : AppController
{
    private static readonly string DummyHash = new PasswordHasher().Hash("not-a-real-password");   // equalises timing for unknown users
    private readonly SecurityOptions _sec = secOpt.Value;

    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Dashboard");
        ViewBag.Org = await SafeOrgAsync();
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginViewModel m)
    {
        ViewBag.Org = await SafeOrgAsync();
        if (!ModelState.IsValid) return View(m);

        var user = await users.GetByUsernameAsync(m.Username.Trim());
        if (user is null)
        {
            hasher.Verify(m.Password, DummyHash);
            ModelState.AddModelError("", "Invalid username or password.");
            return View(m);
        }

        if (user.LockoutUntil is { } until && until > DateTime.Now)
        {
            var mins = Math.Max(1, (int)Math.Ceiling((until - DateTime.Now).TotalMinutes));
            ModelState.AddModelError("", $"Account locked after too many failed attempts. Try again in {mins} minute(s).");
            return View(m);
        }

        var ok = hasher.Verify(m.Password, user.PasswordHash);
        if (!ok || !user.IsActive)
        {
            if (!ok) await users.RegisterLoginAsync(user.UserId, false, _sec.MaxFailedLogins, _sec.LockoutMinutes);
            ModelState.AddModelError("", !ok ? "Invalid username or password." : "This account is disabled. Contact an administrator.");
            return View(m);
        }

        await users.RegisterLoginAsync(user.UserId, true, _sec.MaxFailedLogins, _sec.LockoutMinutes);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("FullName", user.FullName),
            new(ClaimTypes.Role, user.Role)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = m.RememberMe, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(_sec.SessionTimeoutMinutes) });
        HttpContext.User = principal;
        await audit.LogAsync("Login", "User", user.UserId);

        return !string.IsNullOrEmpty(m.ReturnUrl) && Url.IsLocalUrl(m.ReturnUrl) ? LocalRedirect(m.ReturnUrl) : RedirectToAction("Index", "Dashboard");
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await audit.LogAsync("Logout", "User", CurrentUserId);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet] public IActionResult Profile() => View(new ChangePasswordViewModel());

    [HttpPost]
    public async Task<IActionResult> Profile(ChangePasswordViewModel m)
    {
        if (!ModelState.IsValid) return View(m);
        var user = await users.GetByIdAsync(CurrentUserId) ?? throw new AppException("User not found.", ErrorKind.NotFound);
        if (!hasher.Verify(m.CurrentPassword, user.PasswordHash))
        {
            ModelState.AddModelError(nameof(m.CurrentPassword), "Current password is incorrect.");
            return View(m);
        }
        await users.SetPasswordAsync(user.UserId, hasher.Hash(m.NewPassword));
        await audit.LogAsync("PasswordChanged", "User", user.UserId);
        Success("Password updated.");
        return RedirectToAction(nameof(Profile));
    }

    [AllowAnonymous] public IActionResult Denied() => View();

    private async Task<string> SafeOrgAsync()
    {
        try { return await settings.GetStringAsync("OrganizationName", "FaceAttend"); }
        catch { return "FaceAttend"; }   // DB may be down - the login page must still render
    }
}
