using System.Security.Claims;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;

namespace FaceAttend.Services;

public interface IAccessService
{
    Task<Course> GetCourseAsync(ClaimsPrincipal user, int courseId);
    Task<ClassSession> GetSessionAsync(ClaimsPrincipal user, int sessionId);
}

/// <summary>Teachers may only touch their own courses and sessions; admins may touch everything.</summary>
public sealed class AccessService(ICourseRepository courses, ISessionRepository sessions) : IAccessService
{
    public async Task<Course> GetCourseAsync(ClaimsPrincipal user, int courseId)
    {
        var c = await courses.GetByIdAsync(courseId) ?? throw new AppException("Course not found.", ErrorKind.NotFound);
        if (!user.IsAdmin() && c.TeacherUserId != user.UserId())
            throw new AppException("You are not the teacher of this course.", ErrorKind.Unauthorized);
        return c;
    }

    public async Task<ClassSession> GetSessionAsync(ClaimsPrincipal user, int sessionId)
    {
        var s = await sessions.GetByIdAsync(sessionId) ?? throw new AppException("Session not found.", ErrorKind.NotFound);
        if (!user.IsAdmin() && s.TeacherUserId != user.UserId())
            throw new AppException("You are not the teacher of this course.", ErrorKind.Unauthorized);
        return s;
    }
}
