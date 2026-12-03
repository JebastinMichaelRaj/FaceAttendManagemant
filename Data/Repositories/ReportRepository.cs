using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IReportRepository
{
    Task<DashboardData> GetDashboardAsync(int? teacherUserId);
    Task<List<StudentSummaryRow>> CourseSummaryAsync(int courseId, DateTime from, DateTime to);
    Task<List<TrendPoint>> DailyTrendAsync(int? courseId, int? teacherUserId, DateTime from, DateTime to);
    Task<List<DetailRow>> DetailedAsync(int? courseId, int? studentId, int? teacherUserId, DateTime from, DateTime to);
    Task<List<LowAttendanceRow>> LowAttendanceAsync(decimal threshold, DateTime from, DateTime to, int? courseId, int? teacherUserId);
    Task<StudentDetailReport> StudentDetailAsync(int studentId, DateTime from, DateTime to);
}

public sealed class ReportRepository(IDbHelper db) : IReportRepository
{
    private static TrendPoint MapTrend(SqlDataReader r) => new()
    {
        Date = r.DT("Date"), Present = r.I("Present"), Late = r.I("Late"), Absent = r.I("Absent"), Excused = r.I("Excused")
    };

    private static DetailRow MapDetail(SqlDataReader r) => new()
    {
        SessionDate = r.DT("SessionDate"), StartTime = r.TS("StartTime"), CourseCode = r.S("CourseCode"), CourseName = r.S("CourseName"),
        SessionTitle = r.S("SessionTitle"), RollNumber = r.S("RollNumber"), StudentName = r.S("StudentName"), Status = r.S("Status"),
        Method = r.SN("Method"), Confidence = r.DN("Confidence"), MarkedAt = r.DTN("MarkedAt"), Remarks = r.SN("Remarks")
    };

    public Task<DashboardData> GetDashboardAsync(int? teacherUserId) =>
        db.QueryMultipleAsync("dbo.usp_Report_Dashboard", async r =>
        {
            var d = new DashboardData();
            if (await r.ReadAsync())
                d.Kpis = new DashboardKpis
                {
                    TotalStudents = r.I("TotalStudents"), EnrolledFaces = r.I("EnrolledFaces"), ActiveCourses = r.I("ActiveCourses"),
                    TodaySessions = r.I("TodaySessions"), TodayPresent = r.I("TodayPresent"), TodayAbsent = r.I("TodayAbsent"),
                    Avg30Days = r.MN("Avg30Days")
                };
            await r.NextResultAsync();
            while (await r.ReadAsync()) d.Trend.Add(MapTrend(r));
            await r.NextResultAsync();
            while (await r.ReadAsync()) d.CoursePercentages.Add(new LabelValue { Label = r.S("Label"), Percentage = r.M("Percentage") });
            await r.NextResultAsync();
            while (await r.ReadAsync()) d.TodaySessions.Add(SessionRepository.Map(r));
            await r.NextResultAsync();
            while (await r.ReadAsync())
                d.Recent.Add(new RecentCheckIn
                {
                    StudentName = r.S("StudentName"), RollNumber = r.S("RollNumber"), CourseCode = r.S("CourseCode"),
                    Status = r.S("Status"), Method = r.S("Method"), MarkedAt = r.DT("MarkedAt")
                });
            return d;
        }, P("TeacherUserId", teacherUserId));

    public Task<List<StudentSummaryRow>> CourseSummaryAsync(int courseId, DateTime from, DateTime to) =>
        db.QueryAsync("dbo.usp_Report_CourseSummary", r => new StudentSummaryRow
        {
            StudentId = r.I("StudentId"), RollNumber = r.S("RollNumber"), FullName = r.S("FullName"), TotalSessions = r.I("TotalSessions"),
            Present = r.I("Present"), Late = r.I("Late"), Excused = r.I("Excused"), Absent = r.I("Absent"), Percentage = r.MN("Percentage")
        }, P("CourseId", courseId), P("From", from.Date), P("To", to.Date));

    public Task<List<TrendPoint>> DailyTrendAsync(int? courseId, int? teacherUserId, DateTime from, DateTime to) =>
        db.QueryAsync("dbo.usp_Report_DailyTrend", MapTrend, P("CourseId", courseId), P("TeacherUserId", teacherUserId), P("From", from.Date), P("To", to.Date));

    public Task<List<DetailRow>> DetailedAsync(int? courseId, int? studentId, int? teacherUserId, DateTime from, DateTime to) =>
        db.QueryAsync("dbo.usp_Report_Detailed", MapDetail, P("CourseId", courseId), P("StudentId", studentId),
            P("TeacherUserId", teacherUserId), P("From", from.Date), P("To", to.Date));

    public Task<List<LowAttendanceRow>> LowAttendanceAsync(decimal threshold, DateTime from, DateTime to, int? courseId, int? teacherUserId) =>
        db.QueryAsync("dbo.usp_Report_LowAttendance", r => new LowAttendanceRow
        {
            StudentId = r.I("StudentId"), RollNumber = r.S("RollNumber"), FullName = r.S("FullName"), CourseCode = r.S("CourseCode"),
            CourseName = r.S("CourseName"), TotalSessions = r.I("TotalSessions"), Attended = r.I("Attended"), Percentage = r.MN("Percentage")
        }, P("Threshold", threshold), P("From", from.Date), P("To", to.Date), P("CourseId", courseId), P("TeacherUserId", teacherUserId));

    public Task<StudentDetailReport> StudentDetailAsync(int studentId, DateTime from, DateTime to) =>
        db.QueryMultipleAsync("dbo.usp_Report_StudentDetail", async r =>
        {
            var rep = new StudentDetailReport();
            while (await r.ReadAsync())
                rep.Courses.Add(new CourseSummaryRow
                {
                    CourseCode = r.S("CourseCode"), CourseName = r.S("CourseName"), TotalSessions = r.I("TotalSessions"), Present = r.I("Present"),
                    Late = r.I("Late"), Excused = r.I("Excused"), Absent = r.I("Absent"), Percentage = r.MN("Percentage")
                });
            await r.NextResultAsync();
            while (await r.ReadAsync()) rep.Sessions.Add(MapDetail(r));
            return rep;
        }, P("StudentId", studentId), P("From", from.Date), P("To", to.Date));
}
