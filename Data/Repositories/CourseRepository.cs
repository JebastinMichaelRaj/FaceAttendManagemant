using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface ICourseRepository
{
    Task<List<Course>> ListAsync(int? teacherUserId = null, int? departmentId = null, bool activeOnly = false);
    Task<Course?> GetByIdAsync(int id);
    Task<int> UpsertAsync(Course c);
    Task DeleteAsync(int id);
    Task<List<Student>> GetRosterAsync(int courseId);
    Task EnrollAsync(int courseId, int studentId);
    Task UnenrollAsync(int courseId, int studentId);
    Task<int> EnrollByFilterAsync(int courseId, int? departmentId, byte? year, string? section);
}

public sealed class CourseRepository(IDbHelper db) : ICourseRepository
{
    internal static Course Map(SqlDataReader r) => new()
    {
        CourseId = r.I("CourseId"), DepartmentId = r.IN("DepartmentId"), Code = r.S("Code"), Name = r.S("Name"),
        Semester = r.SN("Semester"), TeacherUserId = r.IN("TeacherUserId"), LateAfterMinutes = r.I("LateAfterMinutes"),
        IsActive = r.B("IsActive"), DepartmentName = r.SN("DepartmentName"), TeacherName = r.SN("TeacherName"),
        EnrolledCount = r.I("EnrolledCount"), SessionCount = r.I("SessionCount")
    };

    public Task<List<Course>> ListAsync(int? teacherUserId = null, int? departmentId = null, bool activeOnly = false) =>
        db.QueryAsync("dbo.usp_Course_List", Map, P("TeacherUserId", teacherUserId), P("DepartmentId", departmentId), P("ActiveOnly", activeOnly));
    public Task<Course?> GetByIdAsync(int id) => db.QuerySingleAsync("dbo.usp_Course_GetById", Map, P("CourseId", id));
    public async Task<int> UpsertAsync(Course c) => await db.ScalarAsync<int>("dbo.usp_Course_Upsert",
        P("CourseId", c.CourseId == 0 ? null : c.CourseId), P("DepartmentId", c.DepartmentId), P("Code", c.Code), P("Name", c.Name),
        P("Semester", c.Semester), P("TeacherUserId", c.TeacherUserId), P("LateAfterMinutes", c.LateAfterMinutes), P("IsActive", c.IsActive));
    public Task DeleteAsync(int id) => db.ExecuteAsync("dbo.usp_Course_Delete", P("CourseId", id));
    public Task<List<Student>> GetRosterAsync(int courseId) => db.QueryAsync("dbo.usp_Course_GetRoster", StudentRepository.Map, P("CourseId", courseId));
    public Task EnrollAsync(int courseId, int studentId) => db.ExecuteAsync("dbo.usp_Course_EnrollStudent", P("CourseId", courseId), P("StudentId", studentId));
    public Task UnenrollAsync(int courseId, int studentId) => db.ExecuteAsync("dbo.usp_Course_UnenrollStudent", P("CourseId", courseId), P("StudentId", studentId));
    public async Task<int> EnrollByFilterAsync(int courseId, int? departmentId, byte? year, string? section) =>
        await db.ScalarAsync<int>("dbo.usp_Course_EnrollByFilter", P("CourseId", courseId), P("DepartmentId", departmentId),
            P("YearOfStudy", year), P("Section", string.IsNullOrWhiteSpace(section) ? null : section));
}
