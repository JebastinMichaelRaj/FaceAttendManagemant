using System.ComponentModel.DataAnnotations;
using FaceAttend.Models.Entities;

namespace FaceAttend.Models.ViewModels;

public class LoginViewModel
{
    [Required(ErrorMessage = "Enter your username")] public string Username { get; set; } = "";
    [Required(ErrorMessage = "Enter your password"), DataType(DataType.Password)] public string Password { get; set; } = "";
    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

public class ChangePasswordViewModel
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")] public string CurrentPassword { get; set; } = "";
    [Required, StringLength(100, MinimumLength = 8, ErrorMessage = "At least 8 characters"), DataType(DataType.Password), Display(Name = "New password")]
    public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match"), Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = "";
}

public class UserForm
{
    public int UserId { get; set; }
    [Required, StringLength(50, MinimumLength = 3), RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "Letters, digits, . _ - only")]
    public string Username { get; set; } = "";
    [Required, StringLength(120), Display(Name = "Full name")] public string FullName { get; set; } = "";
    [EmailAddress, StringLength(150)] public string? Email { get; set; }
    [Required] public string Role { get; set; } = Roles.Teacher;
    [Display(Name = "Active")] public bool IsActive { get; set; } = true;
    [DataType(DataType.Password), StringLength(100, MinimumLength = 8, ErrorMessage = "At least 8 characters")] public string? Password { get; set; }
}

public class StudentForm
{
    public int StudentId { get; set; }
    [Required, StringLength(30), Display(Name = "Roll number")] public string RollNumber { get; set; } = "";
    [Required, StringLength(120), Display(Name = "Full name")] public string FullName { get; set; } = "";
    [EmailAddress, StringLength(150)] public string? Email { get; set; }
    [StringLength(30)] public string? Phone { get; set; }
    [Display(Name = "Department")] public int? DepartmentId { get; set; }
    [Range(1, 10), Display(Name = "Year")] public byte? YearOfStudy { get; set; }
    [StringLength(10)] public string? Section { get; set; }
    [Display(Name = "Active")] public bool IsActive { get; set; } = true;
}

public class StudentListViewModel
{
    public List<Student> Students { get; set; } = [];
    public string? Search { get; set; }
    public int? DepartmentId { get; set; }
    public int? CourseId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public List<Department> Departments { get; set; } = [];
    public List<Course> Courses { get; set; } = [];
}

public class StudentDetailsViewModel
{
    public Student Student { get; set; } = new();
    public List<FaceTemplate> Faces { get; set; } = [];
    public List<Course> Courses { get; set; } = [];
    public StudentDetailReport Report { get; set; } = new();
    public DateTime From { get; set; }
    public DateTime To { get; set; }
}

public class CourseForm
{
    public int CourseId { get; set; }
    [Required, StringLength(30)] public string Code { get; set; } = "";
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [Display(Name = "Department")] public int? DepartmentId { get; set; }
    [StringLength(30)] public string? Semester { get; set; }
    [Display(Name = "Teacher")] public int? TeacherUserId { get; set; }
    [Range(0, 120), Display(Name = "Late after (minutes)")] public int LateAfterMinutes { get; set; } = 10;
    [Display(Name = "Active")] public bool IsActive { get; set; } = true;
}

public class CourseRosterViewModel
{
    public Course Course { get; set; } = new();
    public List<Student> Students { get; set; } = [];
    public List<Department> Departments { get; set; } = [];
}

public class SessionForm
{
    public int SessionId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a course"), Display(Name = "Course")] public int CourseId { get; set; }
    [Required, StringLength(150)] public string Title { get; set; } = "";
    [Required, DataType(DataType.Date), Display(Name = "Date")] public DateTime SessionDate { get; set; } = DateTime.Today;
    [Required, Display(Name = "Start")] public TimeSpan StartTime { get; set; } = new(9, 0, 0);
    [Required, Display(Name = "End")] public TimeSpan EndTime { get; set; } = new(10, 0, 0);
    [Range(0, 120), Display(Name = "Late after (min)")] public int? LateAfterMinutes { get; set; }
    // weekly timetable generator
    public bool Recurring { get; set; }
    [DataType(DataType.Date), Display(Name = "Repeat until")] public DateTime? RepeatUntil { get; set; }
    public List<int> Days { get; set; } = [];
}

public class SessionListViewModel
{
    public List<ClassSession> Sessions { get; set; } = [];
    public List<Course> Courses { get; set; } = [];
    public int? CourseId { get; set; }
    public string? Status { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public class SessionDetailsViewModel
{
    public ClassSession Session { get; set; } = new();
    public List<RosterEntry> Roster { get; set; } = [];
}

public class LiveViewModel
{
    public ClassSession Session { get; set; } = new();
    public List<RosterEntry> Roster { get; set; } = [];
    public double MinDetectionScore { get; set; }
    public int MaxFaces { get; set; }
}

public class ReportFilter
{
    public int? CourseId { get; set; }
    public int? StudentId { get; set; }
    [DataType(DataType.Date)] public DateTime From { get; set; } = DateTime.Today.AddDays(-30);
    [DataType(DataType.Date)] public DateTime To { get; set; } = DateTime.Today;
    public decimal? Threshold { get; set; }
}

public class ReportViewModel
{
    public ReportFilter Filter { get; set; } = new();
    public List<Course> Courses { get; set; } = [];
    public List<StudentSummaryRow> Summary { get; set; } = [];
    public List<TrendPoint> Trend { get; set; } = [];
    public string? CourseLabel { get; set; }
    public string Organization { get; set; } = "";
}

public class LowAttendanceViewModel
{
    public ReportFilter Filter { get; set; } = new();
    public List<Course> Courses { get; set; } = [];
    public List<LowAttendanceRow> Rows { get; set; } = [];
    public decimal Threshold { get; set; }
}

public class EnrollPageViewModel
{
    public Student Student { get; set; } = new();
    public List<FaceTemplate> Faces { get; set; } = [];
    public int MinSamples { get; set; }
    public int MaxSamples { get; set; }
    public double MinDetectionScore { get; set; }
}

public class ErrorViewModel
{
    public int Status { get; set; } = 500;
    public string Message { get; set; } = "";
}
