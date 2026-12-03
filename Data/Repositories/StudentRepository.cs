using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IStudentRepository
{
    Task<List<Student>> ListAsync(string? search, int? departmentId, int? courseId, bool activeOnly, int page, int pageSize);
    Task<Student?> GetByIdAsync(int id);
    Task<int> UpsertAsync(Student s);
    Task SetPhotoAsync(int studentId, string? blobName);
    /// <summary>true = hard deleted, false = deactivated (had attendance history).</summary>
    Task<bool> DeleteAsync(int id);
    Task<List<Course>> GetCoursesAsync(int studentId);
    Task<List<Student>> ListNotInCourseAsync(int courseId, string? search);
}

public sealed class StudentRepository(IDbHelper db) : IStudentRepository
{
    internal static Student Map(SqlDataReader r) => new()
    {
        StudentId = r.I("StudentId"), RollNumber = r.S("RollNumber"), FullName = r.S("FullName"), Email = r.SN("Email"),
        Phone = r.SN("Phone"), DepartmentId = r.IN("DepartmentId"), YearOfStudy = (byte?)r.IN("YearOfStudy"), Section = r.SN("Section"),
        PhotoBlobName = r.SN("PhotoBlobName"), IsActive = r.B("IsActive"), CreatedAt = r.DT("CreatedAt"),
        DepartmentName = r.SN("DepartmentName"), FaceCount = r.I("FaceCount"), TotalCount = r.I("TotalCount")
    };

    public Task<List<Student>> ListAsync(string? search, int? departmentId, int? courseId, bool activeOnly, int page, int pageSize) =>
        db.QueryAsync("dbo.usp_Student_List", Map, P("Search", string.IsNullOrWhiteSpace(search) ? null : search.Trim()),
            P("DepartmentId", departmentId), P("CourseId", courseId), P("ActiveOnly", activeOnly), P("Page", page), P("PageSize", pageSize));
    public Task<Student?> GetByIdAsync(int id) => db.QuerySingleAsync("dbo.usp_Student_GetById", Map, P("StudentId", id));
    public async Task<int> UpsertAsync(Student s) => await db.ScalarAsync<int>("dbo.usp_Student_Upsert",
        P("StudentId", s.StudentId == 0 ? null : s.StudentId), P("RollNumber", s.RollNumber), P("FullName", s.FullName), P("Email", s.Email),
        P("Phone", s.Phone), P("DepartmentId", s.DepartmentId), P("YearOfStudy", s.YearOfStudy), P("Section", s.Section), P("IsActive", s.IsActive));
    public Task SetPhotoAsync(int studentId, string? blobName) => db.ExecuteAsync("dbo.usp_Student_SetPhoto", P("StudentId", studentId), P("PhotoBlobName", blobName));
    public async Task<bool> DeleteAsync(int id) => await db.ScalarAsync<bool>("dbo.usp_Student_Delete", P("StudentId", id));
    public Task<List<Course>> GetCoursesAsync(int studentId) => db.QueryAsync("dbo.usp_Student_GetCourses", CourseRepository.Map, P("StudentId", studentId));
    public Task<List<Student>> ListNotInCourseAsync(int courseId, string? search) =>
        db.QueryAsync("dbo.usp_Student_ListNotInCourse", Map, P("CourseId", courseId), P("Search", string.IsNullOrWhiteSpace(search) ? null : search.Trim()));
}
