namespace FaceAttend.Models.Entities;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Teacher = "Teacher";
}

public static class AttStatus
{
    public const string Present = "Present", Late = "Late", Absent = "Absent", Excused = "Excused";
    public static readonly string[] All = [Present, Late, Absent, Excused];
}

public class AppUser
{
    public int UserId { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string Role { get; set; } = Roles.Teacher;
    public bool IsActive { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTime? LockoutUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Department
{
    public int DepartmentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int StudentCount { get; set; }
    public int CourseCount { get; set; }
}

public class Course
{
    public int CourseId { get; set; }
    public int? DepartmentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Semester { get; set; }
    public int? TeacherUserId { get; set; }
    public int LateAfterMinutes { get; set; } = 10;
    public bool IsActive { get; set; } = true;
    public string? DepartmentName { get; set; }
    public string? TeacherName { get; set; }
    public int EnrolledCount { get; set; }
    public int SessionCount { get; set; }
}

public class Student
{
    public int StudentId { get; set; }
    public string RollNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int? DepartmentId { get; set; }
    public byte? YearOfStudy { get; set; }
    public string? Section { get; set; }
    public string? PhotoBlobName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public string? DepartmentName { get; set; }
    public int FaceCount { get; set; }
    public int TotalCount { get; set; }
}

public class FaceTemplate
{
    public int FaceTemplateId { get; set; }
    public int StudentId { get; set; }
    public string? ImageBlobName { get; set; }
    public double? Quality { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>One stored descriptor in the matching gallery.</summary>
public sealed record GalleryEntry(int StudentId, string RollNumber, string FullName, float[] Descriptor);

public class ClassSession
{
    public int SessionId { get; set; }
    public int CourseId { get; set; }
    public string Title { get; set; } = "";
    public DateTime SessionDate { get; set; } = DateTime.Today;
    public TimeSpan StartTime { get; set; }
    public TimeSpan EndTime { get; set; }
    public string Status { get; set; } = "Scheduled";
    public int LateAfterMinutes { get; set; } = 10;
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string CourseCode { get; set; } = "";
    public string CourseName { get; set; } = "";
    public int? TeacherUserId { get; set; }
    public int EnrolledCount { get; set; }
    public int PresentCount { get; set; }
    public int LateCount { get; set; }
    public int AbsentCount { get; set; }
}

public class RosterEntry
{
    public int StudentId { get; set; }
    public string RollNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? PhotoBlobName { get; set; }
    public long? AttendanceId { get; set; }
    public string? Status { get; set; }
    public string? Method { get; set; }
    public double? Confidence { get; set; }
    public string? CaptureBlobName { get; set; }
    public string? Remarks { get; set; }
    public DateTime? MarkedAt { get; set; }
    public int FaceCount { get; set; }
}

public class MarkResult
{
    public string Outcome { get; set; } = "";
    public string? Status { get; set; }
    public DateTime? MarkedAt { get; set; }
}

public class RecognitionLogEntry
{
    public long LogId { get; set; }
    public int? StudentId { get; set; }
    public string? StudentName { get; set; }
    public string? RollNumber { get; set; }
    public double? Distance { get; set; }
    public string Outcome { get; set; } = "";
    public string? CaptureBlobName { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AuditEntry
{
    public long AuditId { get; set; }
    public string? Username { get; set; }
    public string Action { get; set; } = "";
    public string? Entity { get; set; }
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SettingItem
{
    public string SettingKey { get; set; } = "";
    public string SettingValue { get; set; } = "";
    public string? Description { get; set; }
}
