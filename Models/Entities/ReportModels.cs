namespace FaceAttend.Models.Entities;

public class DashboardKpis
{
    public int TotalStudents { get; set; }
    public int EnrolledFaces { get; set; }
    public int ActiveCourses { get; set; }
    public int TodaySessions { get; set; }
    public int TodayPresent { get; set; }
    public int TodayAbsent { get; set; }
    public decimal? Avg30Days { get; set; }
}

public class TrendPoint
{
    public DateTime Date { get; set; }
    public int Present { get; set; }
    public int Late { get; set; }
    public int Absent { get; set; }
    public int Excused { get; set; }
}

public class LabelValue
{
    public string Label { get; set; } = "";
    public decimal Percentage { get; set; }
}

public class RecentCheckIn
{
    public string StudentName { get; set; } = "";
    public string RollNumber { get; set; } = "";
    public string CourseCode { get; set; } = "";
    public string Status { get; set; } = "";
    public string Method { get; set; } = "";
    public DateTime MarkedAt { get; set; }
}

public class DashboardData
{
    public DashboardKpis Kpis { get; set; } = new();
    public List<TrendPoint> Trend { get; set; } = [];
    public List<LabelValue> CoursePercentages { get; set; } = [];
    public List<ClassSession> TodaySessions { get; set; } = [];
    public List<RecentCheckIn> Recent { get; set; } = [];
}

public class StudentSummaryRow
{
    public int StudentId { get; set; }
    public string RollNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    public int TotalSessions { get; set; }
    public int Present { get; set; }
    public int Late { get; set; }
    public int Excused { get; set; }
    public int Absent { get; set; }
    public decimal? Percentage { get; set; }
}

public class LowAttendanceRow
{
    public int StudentId { get; set; }
    public string RollNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    public string CourseCode { get; set; } = "";
    public string CourseName { get; set; } = "";
    public int TotalSessions { get; set; }
    public int Attended { get; set; }
    public decimal? Percentage { get; set; }
}

public class DetailRow
{
    public DateTime SessionDate { get; set; }
    public TimeSpan StartTime { get; set; }
    public string CourseCode { get; set; } = "";
    public string CourseName { get; set; } = "";
    public string SessionTitle { get; set; } = "";
    public string RollNumber { get; set; } = "";
    public string StudentName { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Method { get; set; }
    public double? Confidence { get; set; }
    public DateTime? MarkedAt { get; set; }
    public string? Remarks { get; set; }
}

public class CourseSummaryRow
{
    public string CourseCode { get; set; } = "";
    public string CourseName { get; set; } = "";
    public int TotalSessions { get; set; }
    public int Present { get; set; }
    public int Late { get; set; }
    public int Excused { get; set; }
    public int Absent { get; set; }
    public decimal? Percentage { get; set; }
}

public class StudentDetailReport
{
    public List<CourseSummaryRow> Courses { get; set; } = [];
    public List<DetailRow> Sessions { get; set; } = [];
}
