using System.Globalization;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

[Authorize(Roles = "Admin")]
public class SettingsController(ISettingsService settings, IAuditService audit, Data.Repositories.IAuditRepository auditRepo) : AppController
{
    private static readonly Dictionary<string, (double Min, double Max)> Ranges = new()
    {
        ["MatchThreshold"] = (0.30, 0.80), ["AmbiguityMargin"] = (0, 0.20), ["MinAttendancePct"] = (0, 100), ["AutoCloseGraceMin"] = (0, 720)
    };

    public async Task<IActionResult> Index() => View(await settings.ListAsync());

    [HttpPost]
    public async Task<IActionResult> Save(Dictionary<string, string> values)
    {
        try
        {
            foreach (var (key, raw) in values)
            {
                var v = (raw ?? "").Trim();
                if (v.Length == 0) throw new AppException($"'{key}' cannot be empty.");
                if (Ranges.TryGetValue(key, out var r))
                {
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d < r.Min || d > r.Max)
                        throw new AppException($"'{key}' must be a number between {r.Min.ToString(CultureInfo.InvariantCulture)} and {r.Max.ToString(CultureInfo.InvariantCulture)} (use a dot as decimal separator).");
                }
                await settings.SetAsync(key, v);
            }
            await audit.LogAsync("SettingsChanged", "Settings", null, string.Join("; ", values.Select(kv => $"{kv.Key}={kv.Value}")));
            Success("Settings saved.");
        }
        catch (AppException ex) { Fail(ex.Message); }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Audit(string? q) { ViewBag.Query = q; return View(await auditRepo.ListAsync(300, q)); }
}
