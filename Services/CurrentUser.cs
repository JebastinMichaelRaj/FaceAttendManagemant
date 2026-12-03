using System.Security.Claims;
using FaceAttend.Models.Entities;

namespace FaceAttend.Services;

public static class ClaimsExtensions
{
    public static int UserId(this ClaimsPrincipal p) => int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    public static string Username(this ClaimsPrincipal p) => p.FindFirstValue(ClaimTypes.Name) ?? "";
    public static string FullName(this ClaimsPrincipal p) => p.FindFirstValue("FullName") ?? p.Username();
    public static bool IsAdmin(this ClaimsPrincipal p) => p.IsInRole(Roles.Admin);
    /// <summary>null for admins (see everything); the user's id for teachers (see only their own courses).</summary>
    public static int? TeacherScope(this ClaimsPrincipal p) => p.IsAdmin() ? null : p.UserId();
}
