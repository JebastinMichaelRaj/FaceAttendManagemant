using FaceAttend.Data.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

public class DashboardController(IReportRepository reports) : AppController
{
    public async Task<IActionResult> Index() => View(await reports.GetDashboardAsync(TeacherScope));
}
