using FaceAttend.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

[AllowAnonymous, IgnoreAntiforgeryToken]
public class ErrorController : Controller
{
    [Route("/Error")]
    public IActionResult Index(int? code = null)
    {
        var status = HttpContext.Items["ErrorStatus"] as int? ?? code ?? 500;
        var msg = HttpContext.Items["ErrorMessage"] as string ?? status switch
        {
            404 => "The page you are looking for does not exist.",
            403 => "You do not have permission to open this page.",
            _ => "Something went wrong."
        };
        Response.StatusCode = status;
        return View(new ErrorViewModel { Status = status, Message = msg });
    }
}
