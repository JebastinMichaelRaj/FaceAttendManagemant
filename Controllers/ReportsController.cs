using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

public class ReportsController(
    IReportRepository reports, ICourseRepository courses, IAccessService access, ISettingsService settings, IExportService export,
    IAuditService audit) : AppController
{
    /// <summary>Course attendance register: per-student totals + daily trend.</summary>
    public async Task<IActionResult> Index(ReportFilter f)
    {
        NormaliseDates(f);
        var list = await courses.ListAsync(TeacherScope);
        f.CourseId ??= list.FirstOrDefault()?.CourseId;
        ViewBag.Min = (decimal)await settings.GetDoubleAsync("MinAttendancePct", 75);
        var vm = new ReportViewModel { Filter = f, Courses = list, Organization = await settings.GetStringAsync("OrganizationName", "FaceAttend") };
        if (f.CourseId is { } cid)
        {
            var course = await access.GetCourseAsync(User, cid);
            vm.CourseLabel = $"{course.Code} - {course.Name}";
            vm.Summary = await reports.CourseSummaryAsync(cid, f.From, f.To);
            vm.Trend = await reports.DailyTrendAsync(cid, null, f.From, f.To);
        }
        return View(vm);
    }

    /// <summary>Students below the minimum attendance percentage.</summary>
    public async Task<IActionResult> Low(ReportFilter f)
    {
        NormaliseDates(f);
        var threshold = f.Threshold ?? (decimal)await settings.GetDoubleAsync("MinAttendancePct", 75);
        if (f.CourseId is { } cid) await access.GetCourseAsync(User, cid);
        return View(new LowAttendanceViewModel
        {
            Filter = f, Threshold = threshold, Courses = await courses.ListAsync(TeacherScope),
            Rows = await reports.LowAttendanceAsync(threshold, f.From, f.To, f.CourseId, TeacherScope)
        });
    }

    /// <summary>Download a report. report = summary | detailed | low ; format = xlsx | csv</summary>
    [HttpGet]
    public async Task<IActionResult> Export(string report, string format, ReportFilter f)
    {
        NormaliseDates(f);
        if (f.CourseId is { } cid) await access.GetCourseAsync(User, cid);
        string[] headers; List<object?[]> rows; string title;

        switch (report)
        {
            case "summary":
                if (f.CourseId is not { } courseId) throw new AppException("Select a course to export its register.");
                var course = await courses.GetByIdAsync(courseId);
                title = $"Attendance register - {course?.Code} {course?.Name} ({f.From:yyyy-MM-dd} to {f.To:yyyy-MM-dd})";
                headers = ["Roll No", "Name", "Sessions", "Present", "Late", "Excused", "Absent", "Attendance %"];
                rows = (await reports.CourseSummaryAsync(courseId, f.From, f.To))
                    .Select(r => new object?[] { r.RollNumber, r.FullName, r.TotalSessions, r.Present, r.Late, r.Excused, r.Absent, r.Percentage }).ToList();
                break;
            case "low":
                var threshold = f.Threshold ?? (decimal)await settings.GetDoubleAsync("MinAttendancePct", 75);
                title = $"Students below {threshold}% attendance ({f.From:yyyy-MM-dd} to {f.To:yyyy-MM-dd})";
                headers = ["Roll No", "Name", "Course", "Sessions", "Attended", "Attendance %"];
                rows = (await reports.LowAttendanceAsync(threshold, f.From, f.To, f.CourseId, TeacherScope))
                    .Select(r => new object?[] { r.RollNumber, r.StudentName(), r.CourseCode, r.TotalSessions, r.Attended, r.Percentage }).ToList();
                break;
            case "detailed":
                title = $"Detailed attendance ({f.From:yyyy-MM-dd} to {f.To:yyyy-MM-dd})";
                headers = ["Date", "Start", "Course", "Session", "Roll No", "Name", "Status", "Method", "Confidence", "Marked at", "Remarks"];
                rows = (await reports.DetailedAsync(f.CourseId, f.StudentId, TeacherScope, f.From, f.To))
                    .Select(r => new object?[] { r.SessionDate, r.StartTime, r.CourseCode, r.SessionTitle, r.RollNumber, r.StudentName, r.Status,
                        r.Method, r.Confidence is { } c ? Math.Round(c * 100, 1) : null, r.MarkedAt, r.Remarks }).ToList();
                break;
            default: throw new AppException("Unknown report type.");
        }

        await audit.LogAsync("ReportExported", "Report", null, $"{report}.{format}");
        var stamp = $"{report}-{f.From:yyyyMMdd}-{f.To:yyyyMMdd}";
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            return File(export.ToCsv(headers, rows), "text/csv", $"attendance-{stamp}.csv");
        return File(export.ToXlsx("Attendance", title, headers, rows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"attendance-{stamp}.xlsx");
    }

    private static void NormaliseDates(ReportFilter f)
    {
        if (f.From == default) f.From = DateTime.Today.AddDays(-30);
        if (f.To == default) f.To = DateTime.Today;
        if (f.To < f.From) (f.From, f.To) = (f.To, f.From);
    }
}

internal static class ReportRowExtensions
{
    public static string StudentName(this LowAttendanceRow r) => r.FullName;
}
