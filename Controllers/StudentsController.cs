using System.Text;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using FaceAttend.Models.ViewModels;
using FaceAttend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using FaceAttend.Configuration;

namespace FaceAttend.Controllers;

public class StudentsController(
    IStudentRepository students, IDepartmentRepository departments, ICourseRepository courses, IFaceRepository faces,
    IReportRepository reports, IBlobStorageService blobs, IFaceMatchingService matcher, IAuditService audit,
    IOptions<FaceRecognitionOptions> faceOpt) : AppController
{
    public async Task<IActionResult> Index(StudentListViewModel q)
    {
        q.Page = Math.Max(1, q.Page);
        q.PageSize = 20;
        q.Students = await students.ListAsync(q.Search, q.DepartmentId, q.CourseId, false, q.Page, q.PageSize);
        q.Total = q.Students.FirstOrDefault()?.TotalCount ?? 0;
        q.Departments = await departments.ListAsync();
        q.Courses = await courses.ListAsync(TeacherScope);
        return View(q);
    }

    public async Task<IActionResult> Details(int id, DateTime? from, DateTime? to)
    {
        var s = await students.GetByIdAsync(id);
        if (s is null) return NotFound();
        var f = from ?? DateTime.Today.AddDays(-90);
        var t = to ?? DateTime.Today;
        return View(new StudentDetailsViewModel
        {
            Student = s, From = f, To = t,
            Faces = await faces.ListByStudentAsync(id),
            Courses = await students.GetCoursesAsync(id),
            Report = await reports.StudentDetailAsync(id, f, t)
        });
    }

    // ------------------------------------------------------------ create / edit (admin)
    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Create() { await LoadLookups(); return View("Edit", new StudentForm()); }

    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var s = await students.GetByIdAsync(id);
        if (s is null) return NotFound();
        await LoadLookups();
        return View(new StudentForm
        {
            StudentId = s.StudentId, RollNumber = s.RollNumber, FullName = s.FullName, Email = s.Email, Phone = s.Phone,
            DepartmentId = s.DepartmentId, YearOfStudy = s.YearOfStudy, Section = s.Section, IsActive = s.IsActive
        });
    }

    [Authorize(Roles = "Admin"), HttpPost]
    public async Task<IActionResult> Edit(StudentForm f)
    {
        if (!ModelState.IsValid) { await LoadLookups(); return View(f); }
        try
        {
            var id = await students.UpsertAsync(new Student
            {
                StudentId = f.StudentId, RollNumber = f.RollNumber.Trim().ToUpperInvariant(), FullName = f.FullName.Trim(), Email = f.Email?.Trim(),
                Phone = f.Phone?.Trim(), DepartmentId = f.DepartmentId, YearOfStudy = f.YearOfStudy, Section = f.Section?.Trim(), IsActive = f.IsActive
            });
            await audit.LogAsync(f.StudentId == 0 ? "StudentCreated" : "StudentUpdated", "Student", id, f.RollNumber);
            if (!f.IsActive) matcher.InvalidateGalleries();
            Success(f.StudentId == 0 ? "Student created. Now enrol their face." : "Student updated.");
            return f.StudentId == 0 ? RedirectToAction(nameof(Enroll), new { id }) : RedirectToAction(nameof(Details), new { id });
        }
        catch (AppException ex)
        {
            ModelState.AddModelError("", ex.Message);
            await LoadLookups();
            return View(f);
        }
    }

    [Authorize(Roles = "Admin"), HttpPost]
    public Task<IActionResult> Delete(int id) => TryAsync(async () =>
    {
        var oldFaces = await faces.ListByStudentAsync(id);
        var hardDeleted = await students.DeleteAsync(id);
        foreach (var f in oldFaces) await blobs.DeleteQuietlyAsync(BlobKind.Faces, f.ImageBlobName);
        matcher.InvalidateGalleries();
        await audit.LogAsync(hardDeleted ? "StudentDeleted" : "StudentDeactivated", "Student", id);
        Success(hardDeleted ? "Student deleted." : "Student has attendance history, so the record was deactivated and the face data erased.");
    }, "", () => RedirectToAction(nameof(Index)));

    // ------------------------------------------------------------ face enrolment page
    [HttpGet]
    public async Task<IActionResult> Enroll(int id)
    {
        var s = await students.GetByIdAsync(id);
        if (s is null) return NotFound();
        var o = faceOpt.Value;
        return View(new EnrollPageViewModel
        {
            Student = s, Faces = await faces.ListByStudentAsync(id),
            MinSamples = o.EnrollmentSamplesMin, MaxSamples = o.EnrollmentSamplesMax, MinDetectionScore = o.MinDetectionScore
        });
    }

    // ------------------------------------------------------------ CSV import (admin)
    [Authorize(Roles = "Admin"), HttpGet] public IActionResult Import() => View();

    [Authorize(Roles = "Admin"), HttpPost]
    public async Task<IActionResult> Import(IFormFile? file)
    {
        if (file is null || file.Length == 0) { Fail("Choose a CSV file."); return RedirectToAction(nameof(Import)); }
        if (file.Length > 1_000_000) { Fail("The file is larger than 1 MB."); return RedirectToAction(nameof(Import)); }

        List<string[]> rows;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true)) rows = ParseCsv(await reader.ReadToEndAsync());
        if (rows.Count < 2) { Fail("The file has no data rows."); return RedirectToAction(nameof(Import)); }
        if (rows.Count > 2001) { Fail("Maximum 2000 rows per import."); return RedirectToAction(nameof(Import)); }

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
        int iRoll = Col("rollnumber", "roll", "rollno"), iName = Col("fullname", "name"), iMail = Col("email"), iPhone = Col("phone"),
            iDept = Col("department", "departmentcode", "dept"), iYear = Col("year", "yearofstudy"), iSec = Col("section");
        if (iRoll < 0 || iName < 0) { Fail("The CSV needs at least the columns RollNumber and FullName."); return RedirectToAction(nameof(Import)); }

        var depts = (await departments.ListAsync()).ToDictionary(d => d.Code, d => d.DepartmentId, StringComparer.OrdinalIgnoreCase);
        string Cell(string[] r, int i) => i >= 0 && i < r.Length ? r[i].Trim() : "";
        int ok = 0; var errors = new List<string>();
        for (var n = 1; n < rows.Count; n++)
        {
            var r = rows[n];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            try
            {
                var roll = Cell(r, iRoll); var name = Cell(r, iName);
                if (roll.Length == 0 || name.Length == 0) throw new AppException("RollNumber and FullName are required.");
                int? dept = null;
                var dcode = Cell(r, iDept);
                if (dcode.Length > 0) dept = depts.TryGetValue(dcode, out var dId) ? dId : throw new AppException($"Unknown department '{dcode}'.");
                byte? year = byte.TryParse(Cell(r, iYear), out var y) ? y : null;
                await students.UpsertAsync(new Student { RollNumber = roll.ToUpperInvariant(), FullName = name, Email = NullIfEmpty(Cell(r, iMail)),
                    Phone = NullIfEmpty(Cell(r, iPhone)), DepartmentId = dept, YearOfStudy = year, Section = NullIfEmpty(Cell(r, iSec)) });
                ok++;
            }
            catch (AppException ex) { errors.Add($"Row {n + 1}: {ex.Message}"); }
        }
        await audit.LogAsync("StudentsImported", "Student", null, $"{ok} imported, {errors.Count} failed");
        Success($"{ok} student(s) imported.");
        if (errors.Count > 0) TempData["ImportErrors"] = string.Join("\n", errors.Take(30)) + (errors.Count > 30 ? $"\n… and {errors.Count - 30} more" : "");
        return RedirectToAction(nameof(Import));
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    /// <summary>Minimal RFC-4180 CSV parser (quotes, escaped quotes, embedded commas / newlines).</summary>
    private static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var sb = new StringBuilder(); var q = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (q)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') q = false;
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(sb.ToString()); sb.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(sb.ToString()); sb.Clear(); rows.Add(row.ToArray()); row.Clear();
            }
            else sb.Append(c);
        }
        if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    private async Task LoadLookups() => ViewBag.Departments = DeptList(await departments.ListAsync());
}
