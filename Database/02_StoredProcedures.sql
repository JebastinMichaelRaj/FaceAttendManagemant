/* =====================================================================
   FaceAttend - 02_StoredProcedures.sql
   Every database operation used by the application is a stored
   procedure defined here (ADO.NET only - no Entity Framework, no ad-hoc SQL).
   Idempotent: uses CREATE OR ALTER.
   Error codes raised with THROW:
     50001 duplicate / conflict      50002 not found
     50003 business rule violation   50004 account locked
   ===================================================================== */
USE FaceAttendDb;
GO

/* ======================================================== USERS / AUTH */
CREATE OR ALTER PROCEDURE dbo.usp_User_Count AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT COUNT(*) FROM dbo.Users; END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_GetByUsername @Username NVARCHAR(50) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT UserId, Username, PasswordHash, FullName, Email, Role, IsActive, FailedLogins, LockoutUntil, LastLoginAt, CreatedAt
    FROM dbo.Users WHERE Username = @Username;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_GetById @UserId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT UserId, Username, PasswordHash, FullName, Email, Role, IsActive, FailedLogins, LockoutUntil, LastLoginAt, CreatedAt
    FROM dbo.Users WHERE UserId = @UserId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_List @Role NVARCHAR(20) = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT u.UserId, u.Username, u.PasswordHash, u.FullName, u.Email, u.Role, u.IsActive, u.FailedLogins, u.LockoutUntil, u.LastLoginAt, u.CreatedAt
    FROM dbo.Users u
    WHERE (@Role IS NULL OR u.Role = @Role)
    ORDER BY u.FullName;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_Create
    @Username NVARCHAR(50), @PasswordHash NVARCHAR(255), @FullName NVARCHAR(120),
    @Email NVARCHAR(150) = NULL, @Role NVARCHAR(20)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.Users WHERE Username = @Username)
        THROW 50001, 'That username is already taken.', 1;
    INSERT dbo.Users (Username, PasswordHash, FullName, Email, Role)
    VALUES (@Username, @PasswordHash, @FullName, @Email, @Role);
    SELECT CAST(SCOPE_IDENTITY() AS INT);
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_Update
    @UserId INT, @FullName NVARCHAR(120), @Email NVARCHAR(150) = NULL, @Role NVARCHAR(20), @IsActive BIT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @UserId) THROW 50002, 'User not found.', 1;
    -- never allow the last active admin to be demoted / deactivated
    IF (@Role <> N'Admin' OR @IsActive = 0)
       AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId = @UserId AND Role = N'Admin' AND IsActive = 1)
       AND (SELECT COUNT(*) FROM dbo.Users WHERE Role = N'Admin' AND IsActive = 1) <= 1
        THROW 50003, 'At least one active administrator is required.', 1;
    UPDATE dbo.Users SET FullName = @FullName, Email = @Email, Role = @Role, IsActive = @IsActive,
           FailedLogins = CASE WHEN @IsActive = 1 THEN FailedLogins ELSE 0 END
    WHERE UserId = @UserId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_User_SetPassword @UserId INT, @PasswordHash NVARCHAR(255) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    UPDATE dbo.Users SET PasswordHash = @PasswordHash, FailedLogins = 0, LockoutUntil = NULL WHERE UserId = @UserId;
    IF @@ROWCOUNT = 0 THROW 50002, 'User not found.', 1;
END
GO

/* Called after every login attempt: resets counters on success, locks on repeated failure */
CREATE OR ALTER PROCEDURE dbo.usp_User_RegisterLogin
    @UserId INT, @Success BIT, @MaxFailures INT = 5, @LockMinutes INT = 15
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @Success = 1
        UPDATE dbo.Users SET FailedLogins = 0, LockoutUntil = NULL, LastLoginAt = SYSDATETIME() WHERE UserId = @UserId;
    ELSE
        UPDATE dbo.Users
        SET FailedLogins = FailedLogins + 1,
            LockoutUntil = CASE WHEN FailedLogins + 1 >= @MaxFailures THEN DATEADD(MINUTE, @LockMinutes, SYSDATETIME()) ELSE LockoutUntil END
        WHERE UserId = @UserId;
END
GO

/* ====================================================== DEPARTMENTS */
CREATE OR ALTER PROCEDURE dbo.usp_Department_List AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT d.DepartmentId, d.Code, d.Name,
           StudentCount = (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId = d.DepartmentId AND s.IsActive = 1),
           CourseCount  = (SELECT COUNT(*) FROM dbo.Courses c  WHERE c.DepartmentId = d.DepartmentId)
    FROM dbo.Departments d ORDER BY d.Name;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Department_Upsert @DepartmentId INT = NULL, @Code NVARCHAR(20), @Name NVARCHAR(120) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.Departments WHERE Code = @Code AND (@DepartmentId IS NULL OR DepartmentId <> @DepartmentId))
        THROW 50001, 'A department with that code already exists.', 1;
    IF @DepartmentId IS NULL
    BEGIN
        INSERT dbo.Departments (Code, Name) VALUES (@Code, @Name);
        SELECT CAST(SCOPE_IDENTITY() AS INT);
    END
    ELSE
    BEGIN
        UPDATE dbo.Departments SET Code = @Code, Name = @Name WHERE DepartmentId = @DepartmentId;
        IF @@ROWCOUNT = 0 THROW 50002, 'Department not found.', 1;
        SELECT @DepartmentId;
    END
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Department_Delete @DepartmentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.Students WHERE DepartmentId = @DepartmentId)
       OR EXISTS (SELECT 1 FROM dbo.Courses WHERE DepartmentId = @DepartmentId)
        THROW 50003, 'This department still has students or courses. Reassign them first.', 1;
    DELETE dbo.Departments WHERE DepartmentId = @DepartmentId;
END
GO

/* =========================================================== COURSES */
CREATE OR ALTER PROCEDURE dbo.usp_Course_List
    @TeacherUserId INT = NULL, @DepartmentId INT = NULL, @ActiveOnly BIT = 0
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT c.CourseId, c.DepartmentId, c.Code, c.Name, c.Semester, c.TeacherUserId, c.LateAfterMinutes, c.IsActive,
           DepartmentName = d.Name, TeacherName = u.FullName,
           EnrolledCount = (SELECT COUNT(*) FROM dbo.StudentCourses sc WHERE sc.CourseId = c.CourseId),
           SessionCount  = (SELECT COUNT(*) FROM dbo.ClassSessions cs WHERE cs.CourseId = c.CourseId)
    FROM dbo.Courses c
    LEFT JOIN dbo.Departments d ON d.DepartmentId = c.DepartmentId
    LEFT JOIN dbo.Users u ON u.UserId = c.TeacherUserId
    WHERE (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
      AND (@DepartmentId  IS NULL OR c.DepartmentId  = @DepartmentId)
      AND (@ActiveOnly = 0 OR c.IsActive = 1)
    ORDER BY c.Code;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_GetById @CourseId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT c.CourseId, c.DepartmentId, c.Code, c.Name, c.Semester, c.TeacherUserId, c.LateAfterMinutes, c.IsActive,
           DepartmentName = d.Name, TeacherName = u.FullName,
           EnrolledCount = (SELECT COUNT(*) FROM dbo.StudentCourses sc WHERE sc.CourseId = c.CourseId),
           SessionCount  = (SELECT COUNT(*) FROM dbo.ClassSessions cs WHERE cs.CourseId = c.CourseId)
    FROM dbo.Courses c
    LEFT JOIN dbo.Departments d ON d.DepartmentId = c.DepartmentId
    LEFT JOIN dbo.Users u ON u.UserId = c.TeacherUserId
    WHERE c.CourseId = @CourseId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_Upsert
    @CourseId INT = NULL, @DepartmentId INT = NULL, @Code NVARCHAR(30), @Name NVARCHAR(150),
    @Semester NVARCHAR(30) = NULL, @TeacherUserId INT = NULL, @LateAfterMinutes INT = 10, @IsActive BIT = 1
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.Courses WHERE Code = @Code AND (@CourseId IS NULL OR CourseId <> @CourseId))
        THROW 50001, 'A course with that code already exists.', 1;
    IF @CourseId IS NULL
    BEGIN
        INSERT dbo.Courses (DepartmentId, Code, Name, Semester, TeacherUserId, LateAfterMinutes, IsActive)
        VALUES (@DepartmentId, @Code, @Name, @Semester, @TeacherUserId, @LateAfterMinutes, @IsActive);
        SELECT CAST(SCOPE_IDENTITY() AS INT);
    END
    ELSE
    BEGIN
        UPDATE dbo.Courses SET DepartmentId = @DepartmentId, Code = @Code, Name = @Name, Semester = @Semester,
               TeacherUserId = @TeacherUserId, LateAfterMinutes = @LateAfterMinutes, IsActive = @IsActive
        WHERE CourseId = @CourseId;
        IF @@ROWCOUNT = 0 THROW 50002, 'Course not found.', 1;
        SELECT @CourseId;
    END
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_Delete @CourseId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE CourseId = @CourseId AND Status = N'Closed')
        THROW 50003, 'This course has closed sessions with attendance history. Deactivate it instead of deleting.', 1;
    DELETE dbo.Courses WHERE CourseId = @CourseId;   -- cascades enrolments + non-closed sessions
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_GetRoster @CourseId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT s.StudentId, s.RollNumber, s.FullName, s.Email, s.Phone, s.DepartmentId, s.YearOfStudy, s.Section,
           s.PhotoBlobName, s.IsActive, s.CreatedAt,
           DepartmentName = d.Name,
           FaceCount = (SELECT COUNT(*) FROM dbo.FaceTemplates f WHERE f.StudentId = s.StudentId),
           TotalCount = COUNT(*) OVER()
    FROM dbo.StudentCourses sc
    JOIN dbo.Students s ON s.StudentId = sc.StudentId
    LEFT JOIN dbo.Departments d ON d.DepartmentId = s.DepartmentId
    WHERE sc.CourseId = @CourseId
    ORDER BY s.RollNumber;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_EnrollStudent @CourseId INT, @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.StudentCourses WHERE CourseId = @CourseId AND StudentId = @StudentId)
        INSERT dbo.StudentCourses (CourseId, StudentId) VALUES (@CourseId, @StudentId);
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Course_UnenrollStudent @CourseId INT, @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.StudentCourses WHERE CourseId = @CourseId AND StudentId = @StudentId;
END
GO

/* Bulk enrol every active student matching the filter. Returns number of new enrolments. */
CREATE OR ALTER PROCEDURE dbo.usp_Course_EnrollByFilter
    @CourseId INT, @DepartmentId INT = NULL, @YearOfStudy TINYINT = NULL, @Section NVARCHAR(10) = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    INSERT dbo.StudentCourses (CourseId, StudentId)
    SELECT @CourseId, s.StudentId
    FROM dbo.Students s
    WHERE s.IsActive = 1
      AND (@DepartmentId IS NULL OR s.DepartmentId = @DepartmentId)
      AND (@YearOfStudy  IS NULL OR s.YearOfStudy  = @YearOfStudy)
      AND (@Section      IS NULL OR s.Section      = @Section)
      AND NOT EXISTS (SELECT 1 FROM dbo.StudentCourses x WHERE x.CourseId = @CourseId AND x.StudentId = s.StudentId);
    SELECT @@ROWCOUNT;
END
GO

/* ========================================================== STUDENTS */
CREATE OR ALTER PROCEDURE dbo.usp_Student_List
    @Search NVARCHAR(100) = NULL, @DepartmentId INT = NULL, @CourseId INT = NULL,
    @ActiveOnly BIT = 0, @Page INT = 1, @PageSize INT = 25
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @Page < 1 SET @Page = 1;
    IF @PageSize < 1 SET @PageSize = 25;
    SELECT s.StudentId, s.RollNumber, s.FullName, s.Email, s.Phone, s.DepartmentId, s.YearOfStudy, s.Section,
           s.PhotoBlobName, s.IsActive, s.CreatedAt,
           DepartmentName = d.Name,
           FaceCount = (SELECT COUNT(*) FROM dbo.FaceTemplates f WHERE f.StudentId = s.StudentId),
           TotalCount = COUNT(*) OVER()
    FROM dbo.Students s
    LEFT JOIN dbo.Departments d ON d.DepartmentId = s.DepartmentId
    WHERE (@Search IS NULL OR s.FullName LIKE N'%' + @Search + N'%' OR s.RollNumber LIKE N'%' + @Search + N'%' OR s.Email LIKE N'%' + @Search + N'%')
      AND (@DepartmentId IS NULL OR s.DepartmentId = @DepartmentId)
      AND (@CourseId IS NULL OR EXISTS (SELECT 1 FROM dbo.StudentCourses sc WHERE sc.StudentId = s.StudentId AND sc.CourseId = @CourseId))
      AND (@ActiveOnly = 0 OR s.IsActive = 1)
    ORDER BY s.RollNumber
    OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Student_GetById @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT s.StudentId, s.RollNumber, s.FullName, s.Email, s.Phone, s.DepartmentId, s.YearOfStudy, s.Section,
           s.PhotoBlobName, s.IsActive, s.CreatedAt,
           DepartmentName = d.Name,
           FaceCount = (SELECT COUNT(*) FROM dbo.FaceTemplates f WHERE f.StudentId = s.StudentId),
           TotalCount = 1
    FROM dbo.Students s
    LEFT JOIN dbo.Departments d ON d.DepartmentId = s.DepartmentId
    WHERE s.StudentId = @StudentId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Student_Upsert
    @StudentId INT = NULL, @RollNumber NVARCHAR(30), @FullName NVARCHAR(120), @Email NVARCHAR(150) = NULL,
    @Phone NVARCHAR(30) = NULL, @DepartmentId INT = NULL, @YearOfStudy TINYINT = NULL, @Section NVARCHAR(10) = NULL,
    @IsActive BIT = 1
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM dbo.Students WHERE RollNumber = @RollNumber AND (@StudentId IS NULL OR StudentId <> @StudentId))
        THROW 50001, 'A student with that roll number already exists.', 1;
    IF @StudentId IS NULL
    BEGIN
        INSERT dbo.Students (RollNumber, FullName, Email, Phone, DepartmentId, YearOfStudy, Section, IsActive)
        VALUES (@RollNumber, @FullName, @Email, @Phone, @DepartmentId, @YearOfStudy, @Section, @IsActive);
        SELECT CAST(SCOPE_IDENTITY() AS INT);
    END
    ELSE
    BEGIN
        UPDATE dbo.Students SET RollNumber = @RollNumber, FullName = @FullName, Email = @Email, Phone = @Phone,
               DepartmentId = @DepartmentId, YearOfStudy = @YearOfStudy, Section = @Section, IsActive = @IsActive
        WHERE StudentId = @StudentId;
        IF @@ROWCOUNT = 0 THROW 50002, 'Student not found.', 1;
        SELECT @StudentId;
    END
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Student_SetPhoto @StudentId INT, @PhotoBlobName NVARCHAR(300) = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    UPDATE dbo.Students SET PhotoBlobName = @PhotoBlobName WHERE StudentId = @StudentId;
END
GO

/* Hard-deletes a student with no attendance history (returns 1); otherwise deactivates (returns 0). */
CREATE OR ALTER PROCEDURE dbo.usp_Student_Delete @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.Students WHERE StudentId = @StudentId) THROW 50002, 'Student not found.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Attendance WHERE StudentId = @StudentId)
    BEGIN
        UPDATE dbo.Students SET IsActive = 0 WHERE StudentId = @StudentId;
        DELETE dbo.FaceTemplates WHERE StudentId = @StudentId;   -- biometric data is removed on deactivation
        SELECT CAST(0 AS BIT);
    END
    ELSE
    BEGIN
        DELETE dbo.Students WHERE StudentId = @StudentId;        -- cascades enrolments + templates
        SELECT CAST(1 AS BIT);
    END
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Student_GetCourses @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT c.CourseId, c.DepartmentId, c.Code, c.Name, c.Semester, c.TeacherUserId, c.LateAfterMinutes, c.IsActive,
           DepartmentName = d.Name, TeacherName = u.FullName, EnrolledCount = 0, SessionCount = 0
    FROM dbo.StudentCourses sc
    JOIN dbo.Courses c ON c.CourseId = sc.CourseId
    LEFT JOIN dbo.Departments d ON d.DepartmentId = c.DepartmentId
    LEFT JOIN dbo.Users u ON u.UserId = c.TeacherUserId
    WHERE sc.StudentId = @StudentId
    ORDER BY c.Code;
END
GO

/* Students not yet enrolled in a course (for the "add student" picker) */
CREATE OR ALTER PROCEDURE dbo.usp_Student_ListNotInCourse @CourseId INT, @Search NVARCHAR(100) = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT TOP (50) s.StudentId, s.RollNumber, s.FullName, s.Email, s.Phone, s.DepartmentId, s.YearOfStudy, s.Section,
           s.PhotoBlobName, s.IsActive, s.CreatedAt, DepartmentName = d.Name,
           FaceCount = (SELECT COUNT(*) FROM dbo.FaceTemplates f WHERE f.StudentId = s.StudentId),
           TotalCount = 0
    FROM dbo.Students s
    LEFT JOIN dbo.Departments d ON d.DepartmentId = s.DepartmentId
    WHERE s.IsActive = 1
      AND NOT EXISTS (SELECT 1 FROM dbo.StudentCourses sc WHERE sc.StudentId = s.StudentId AND sc.CourseId = @CourseId)
      AND (@Search IS NULL OR s.FullName LIKE N'%' + @Search + N'%' OR s.RollNumber LIKE N'%' + @Search + N'%')
    ORDER BY s.RollNumber;
END
GO

/* ==================================================== FACE TEMPLATES */
CREATE OR ALTER PROCEDURE dbo.usp_Face_Add
    @StudentId INT, @Descriptor VARBINARY(512), @ImageBlobName NVARCHAR(300) = NULL, @Quality FLOAT = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.Students WHERE StudentId = @StudentId AND IsActive = 1)
        THROW 50002, 'Student not found or inactive.', 1;
    INSERT dbo.FaceTemplates (StudentId, Descriptor, ImageBlobName, Quality)
    VALUES (@StudentId, @Descriptor, @ImageBlobName, @Quality);
    SELECT CAST(SCOPE_IDENTITY() AS INT);
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Face_ListByStudent @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT FaceTemplateId, StudentId, ImageBlobName, Quality, CreatedAt
    FROM dbo.FaceTemplates WHERE StudentId = @StudentId ORDER BY FaceTemplateId;
END
GO

/* Returns the removed rows' blob names so the app can delete the images too */
CREATE OR ALTER PROCEDURE dbo.usp_Face_Delete @FaceTemplateId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.FaceTemplates OUTPUT deleted.FaceTemplateId, deleted.StudentId, deleted.ImageBlobName, deleted.Quality, deleted.CreatedAt
    WHERE FaceTemplateId = @FaceTemplateId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Face_DeleteAllForStudent @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.FaceTemplates OUTPUT deleted.FaceTemplateId, deleted.StudentId, deleted.ImageBlobName, deleted.Quality, deleted.CreatedAt
    WHERE StudentId = @StudentId;
END
GO

/* Gallery = descriptors of all active students enrolled in the course of a session */
CREATE OR ALTER PROCEDURE dbo.usp_Face_GetGalleryForCourse @CourseId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT f.StudentId, s.RollNumber, s.FullName, f.Descriptor
    FROM dbo.FaceTemplates f
    JOIN dbo.Students s ON s.StudentId = f.StudentId AND s.IsActive = 1
    JOIN dbo.StudentCourses sc ON sc.StudentId = s.StudentId AND sc.CourseId = @CourseId;
END
GO

/* Whole institution (used to reject duplicate enrolments of the same face) */
CREATE OR ALTER PROCEDURE dbo.usp_Face_GetGalleryAll AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT f.StudentId, s.RollNumber, s.FullName, f.Descriptor
    FROM dbo.FaceTemplates f
    JOIN dbo.Students s ON s.StudentId = f.StudentId AND s.IsActive = 1;
END
GO

/* ===================================================== CLASS SESSIONS */
CREATE OR ALTER PROCEDURE dbo.usp_Session_Create
    @CourseId INT, @Title NVARCHAR(150), @SessionDate DATE, @StartTime TIME(0), @EndTime TIME(0),
    @LateAfterMinutes INT = NULL, @CreatedBy INT = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @EndTime <= @StartTime THROW 50003, 'End time must be after start time.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.Courses WHERE CourseId = @CourseId) THROW 50002, 'Course not found.', 1;
    IF EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE CourseId = @CourseId AND SessionDate = @SessionDate
               AND @StartTime < EndTime AND @EndTime > StartTime)
        THROW 50001, 'This course already has a session overlapping that time.', 1;
    IF @LateAfterMinutes IS NULL SELECT @LateAfterMinutes = LateAfterMinutes FROM dbo.Courses WHERE CourseId = @CourseId;
    INSERT dbo.ClassSessions (CourseId, Title, SessionDate, StartTime, EndTime, LateAfterMinutes, CreatedBy)
    VALUES (@CourseId, @Title, @SessionDate, @StartTime, @EndTime, @LateAfterMinutes, @CreatedBy);
    SELECT CAST(SCOPE_IDENTITY() AS INT);
END
GO

/* Weekly timetable generator. @DaysMask bit 0 = Monday ... bit 6 = Sunday. Returns the number created. */
CREATE OR ALTER PROCEDURE dbo.usp_Session_CreateRecurring
    @CourseId INT, @Title NVARCHAR(150), @StartDate DATE, @EndDate DATE, @DaysMask INT,
    @StartTime TIME(0), @EndTime TIME(0), @LateAfterMinutes INT = NULL, @CreatedBy INT = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @EndTime <= @StartTime THROW 50003, 'End time must be after start time.', 1;
    IF @EndDate < @StartDate THROW 50003, 'End date must not be before start date.', 1;
    IF DATEDIFF(DAY, @StartDate, @EndDate) > 400 THROW 50003, 'Range too large (max 400 days).', 1;
    IF @DaysMask IS NULL OR @DaysMask = 0 THROW 50003, 'Select at least one weekday.', 1;
    IF @LateAfterMinutes IS NULL SELECT @LateAfterMinutes = LateAfterMinutes FROM dbo.Courses WHERE CourseId = @CourseId;

    DECLARE @d DATE = @StartDate, @n INT = 0, @idx INT;
    WHILE @d <= @EndDate
    BEGIN
        SET @idx = DATEDIFF(DAY, '19000101', @d) % 7;     -- 1900-01-01 was a Monday => 0 = Mon
        IF (@DaysMask & POWER(2, @idx)) <> 0
           AND NOT EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE CourseId = @CourseId AND SessionDate = @d
                           AND @StartTime < EndTime AND @EndTime > StartTime)
        BEGIN
            INSERT dbo.ClassSessions (CourseId, Title, SessionDate, StartTime, EndTime, LateAfterMinutes, CreatedBy)
            VALUES (@CourseId, @Title, @d, @StartTime, @EndTime, @LateAfterMinutes, @CreatedBy);
            SET @n += 1;
        END
        SET @d = DATEADD(DAY, 1, @d);
    END
    SELECT @n;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Session_Update
    @SessionId INT, @Title NVARCHAR(150), @SessionDate DATE, @StartTime TIME(0), @EndTime TIME(0), @LateAfterMinutes INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @EndTime <= @StartTime THROW 50003, 'End time must be after start time.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE SessionId = @SessionId) THROW 50002, 'Session not found.', 1;
    IF EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE SessionId = @SessionId AND Status = N'Closed')
        THROW 50003, 'A closed session cannot be edited. Re-open it first.', 1;
    UPDATE dbo.ClassSessions SET Title = @Title, SessionDate = @SessionDate, StartTime = @StartTime,
           EndTime = @EndTime, LateAfterMinutes = @LateAfterMinutes
    WHERE SessionId = @SessionId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Session_GetById @SessionId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT cs.SessionId, cs.CourseId, cs.Title, cs.SessionDate, StartTime = CAST(cs.StartTime AS TIME(0)), EndTime = CAST(cs.EndTime AS TIME(0)),
           cs.Status, cs.LateAfterMinutes, cs.CreatedBy, cs.CreatedAt, cs.ClosedAt,
           CourseCode = c.Code, CourseName = c.Name, c.TeacherUserId,
           EnrolledCount = (SELECT COUNT(*) FROM dbo.StudentCourses sc WHERE sc.CourseId = cs.CourseId),
           PresentCount  = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status IN (N'Present', N'Late')),
           LateCount     = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Late'),
           AbsentCount   = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Absent')
    FROM dbo.ClassSessions cs JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    WHERE cs.SessionId = @SessionId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Session_List
    @CourseId INT = NULL, @TeacherUserId INT = NULL, @From DATE = NULL, @To DATE = NULL, @Status NVARCHAR(12) = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT cs.SessionId, cs.CourseId, cs.Title, cs.SessionDate, StartTime = CAST(cs.StartTime AS TIME(0)), EndTime = CAST(cs.EndTime AS TIME(0)),
           cs.Status, cs.LateAfterMinutes, cs.CreatedBy, cs.CreatedAt, cs.ClosedAt,
           CourseCode = c.Code, CourseName = c.Name, c.TeacherUserId,
           EnrolledCount = (SELECT COUNT(*) FROM dbo.StudentCourses sc WHERE sc.CourseId = cs.CourseId),
           PresentCount  = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status IN (N'Present', N'Late')),
           LateCount     = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Late'),
           AbsentCount   = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Absent')
    FROM dbo.ClassSessions cs JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    WHERE (@CourseId IS NULL OR cs.CourseId = @CourseId)
      AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
      AND (@From IS NULL OR cs.SessionDate >= @From)
      AND (@To   IS NULL OR cs.SessionDate <= @To)
      AND (@Status IS NULL OR cs.Status = @Status)
    ORDER BY cs.SessionDate DESC, cs.StartTime DESC;
END
GO

/* Changes status. Closing finalises the register: every enrolled student without a record becomes Absent. */
CREATE OR ALTER PROCEDURE dbo.usp_Session_SetStatus @SessionId INT, @Status NVARCHAR(12) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @Status NOT IN (N'Scheduled', N'Open', N'Closed') THROW 50003, 'Invalid status.', 1;
    DECLARE @CourseId INT, @Current NVARCHAR(12);
    SELECT @CourseId = CourseId, @Current = Status FROM dbo.ClassSessions WHERE SessionId = @SessionId;
    IF @CourseId IS NULL THROW 50002, 'Session not found.', 1;

    BEGIN TRAN;
    IF @Status = N'Closed'
    BEGIN
        INSERT dbo.Attendance (SessionId, StudentId, Status, Method, Remarks)
        SELECT @SessionId, sc.StudentId, N'Absent', N'System', N'Auto-marked absent on close'
        FROM dbo.StudentCourses sc
        JOIN dbo.Students s ON s.StudentId = sc.StudentId AND s.IsActive = 1
        WHERE sc.CourseId = @CourseId
          AND NOT EXISTS (SELECT 1 FROM dbo.Attendance a WHERE a.SessionId = @SessionId AND a.StudentId = sc.StudentId);
        UPDATE dbo.ClassSessions SET Status = N'Closed', ClosedAt = SYSDATETIME() WHERE SessionId = @SessionId;
    END
    ELSE
    BEGIN
        -- re-opening removes the auto-generated absences so students can still check in
        IF @Current = N'Closed'
            DELETE dbo.Attendance WHERE SessionId = @SessionId AND Method = N'System' AND Status = N'Absent';
        UPDATE dbo.ClassSessions SET Status = @Status, ClosedAt = NULL WHERE SessionId = @SessionId;
    END
    COMMIT;
END
GO

/* Used by the background worker: closes Open sessions whose end time + grace has passed. Returns count. */
CREATE OR ALTER PROCEDURE dbo.usp_Session_AutoCloseExpired @GraceMinutes INT = 30 AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @ids TABLE (SessionId INT PRIMARY KEY);
    INSERT @ids
    SELECT SessionId FROM dbo.ClassSessions
    WHERE Status = N'Open'
      AND DATEADD(MINUTE, @GraceMinutes, DATEADD(SECOND, DATEDIFF(SECOND, CAST('00:00:00' AS TIME(0)), EndTime), CAST(SessionDate AS DATETIME2(0)))) < SYSDATETIME();

    DECLARE @id INT;
    DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT SessionId FROM @ids;
    OPEN c; FETCH NEXT FROM c INTO @id;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC dbo.usp_Session_SetStatus @SessionId = @id, @Status = N'Closed';
        FETCH NEXT FROM c INTO @id;
    END
    CLOSE c; DEALLOCATE c;
    SELECT COUNT(*) FROM @ids;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Session_Delete @SessionId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.ClassSessions WHERE SessionId = @SessionId;   -- cascades attendance + recognition log
    IF @@ROWCOUNT = 0 THROW 50002, 'Session not found.', 1;
END
GO

/* Register for a session: every enrolled student with the current status (NULL = not marked yet) */
CREATE OR ALTER PROCEDURE dbo.usp_Session_Roster @SessionId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT s.StudentId, s.RollNumber, s.FullName, s.PhotoBlobName,
           AttendanceId = a.AttendanceId, Status = a.Status, Method = a.Method, Confidence = a.Confidence,
           CaptureBlobName = a.CaptureBlobName, Remarks = a.Remarks, MarkedAt = a.MarkedAt,
           FaceCount = (SELECT COUNT(*) FROM dbo.FaceTemplates f WHERE f.StudentId = s.StudentId)
    FROM dbo.ClassSessions cs
    JOIN dbo.StudentCourses sc ON sc.CourseId = cs.CourseId
    JOIN dbo.Students s ON s.StudentId = sc.StudentId
    LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = s.StudentId
    WHERE cs.SessionId = @SessionId AND (s.IsActive = 1 OR a.AttendanceId IS NOT NULL)
    ORDER BY s.RollNumber;
END
GO

/* ====================================================== ATTENDANCE */
/* Face-based check-in. Result columns: Outcome, Status, MarkedAt
   Outcome: Marked | AlreadyMarked | NotEnrolled | SessionClosed | SessionNotOpen */
CREATE OR ALTER PROCEDURE dbo.usp_Attendance_MarkFace
    @SessionId INT, @StudentId INT, @Confidence FLOAT, @CaptureBlobName NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @CourseId INT, @SessionStatus NVARCHAR(12), @Late INT, @StartAt DATETIME2(0), @Now DATETIME2(0) = SYSDATETIME();
    SELECT @CourseId = CourseId, @SessionStatus = Status, @Late = LateAfterMinutes,
           @StartAt = DATEADD(SECOND, DATEDIFF(SECOND, CAST('00:00:00' AS TIME(0)), StartTime), CAST(SessionDate AS DATETIME2(0)))
    FROM dbo.ClassSessions WHERE SessionId = @SessionId;
    IF @CourseId IS NULL THROW 50002, 'Session not found.', 1;

    IF @SessionStatus = N'Closed'
    BEGIN SELECT Outcome = N'SessionClosed', Status = CAST(NULL AS NVARCHAR(10)), MarkedAt = CAST(NULL AS DATETIME2(0)); RETURN; END
    IF @SessionStatus <> N'Open'
    BEGIN SELECT Outcome = N'SessionNotOpen', Status = CAST(NULL AS NVARCHAR(10)), MarkedAt = CAST(NULL AS DATETIME2(0)); RETURN; END
    IF NOT EXISTS (SELECT 1 FROM dbo.StudentCourses WHERE CourseId = @CourseId AND StudentId = @StudentId)
    BEGIN SELECT Outcome = N'NotEnrolled', Status = CAST(NULL AS NVARCHAR(10)), MarkedAt = CAST(NULL AS DATETIME2(0)); RETURN; END

    DECLARE @NewStatus NVARCHAR(10) = CASE WHEN @Now > DATEADD(MINUTE, @Late, @StartAt) THEN N'Late' ELSE N'Present' END;

    BEGIN TRAN;
    DECLARE @ExistingStatus NVARCHAR(10), @ExistingAt DATETIME2(0);
    SELECT @ExistingStatus = Status, @ExistingAt = MarkedAt
    FROM dbo.Attendance WITH (UPDLOCK, HOLDLOCK) WHERE SessionId = @SessionId AND StudentId = @StudentId;

    IF @ExistingStatus IN (N'Present', N'Late', N'Excused')
    BEGIN
        COMMIT;
        SELECT Outcome = N'AlreadyMarked', Status = @ExistingStatus, MarkedAt = @ExistingAt;
        RETURN;
    END

    IF @ExistingStatus IS NULL
        INSERT dbo.Attendance (SessionId, StudentId, Status, Method, Confidence, CaptureBlobName, MarkedAt)
        VALUES (@SessionId, @StudentId, @NewStatus, N'Face', @Confidence, @CaptureBlobName, @Now);
    ELSE  -- existing Absent row (e.g. teacher set absent) -> upgrade
        UPDATE dbo.Attendance SET Status = @NewStatus, Method = N'Face', Confidence = @Confidence,
               CaptureBlobName = @CaptureBlobName, MarkedAt = @Now, MarkedBy = NULL, Remarks = NULL
        WHERE SessionId = @SessionId AND StudentId = @StudentId;
    COMMIT;
    SELECT Outcome = N'Marked', Status = @NewStatus, MarkedAt = @Now;
END
GO

/* Attach / replace the capture image of a face-marked record (uploaded after the mark succeeded) */
CREATE OR ALTER PROCEDURE dbo.usp_Attendance_SetCapture @SessionId INT, @StudentId INT, @CaptureBlobName NVARCHAR(300) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    UPDATE dbo.Attendance SET CaptureBlobName = @CaptureBlobName
    WHERE SessionId = @SessionId AND StudentId = @StudentId AND Method = N'Face';
END
GO

/* Manual create/override of a record by a teacher/admin */
CREATE OR ALTER PROCEDURE dbo.usp_Attendance_SetManual
    @SessionId INT, @StudentId INT, @Status NVARCHAR(10), @Remarks NVARCHAR(250) = NULL, @MarkedBy INT = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @Status NOT IN (N'Present', N'Late', N'Absent', N'Excused') THROW 50003, 'Invalid attendance status.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.ClassSessions cs JOIN dbo.StudentCourses sc ON sc.CourseId = cs.CourseId
                   WHERE cs.SessionId = @SessionId AND sc.StudentId = @StudentId)
        THROW 50003, 'The student is not enrolled in this session''s course.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Attendance WHERE SessionId = @SessionId AND StudentId = @StudentId)
        UPDATE dbo.Attendance SET Status = @Status, Method = N'Manual', Remarks = @Remarks, MarkedBy = @MarkedBy, MarkedAt = SYSDATETIME()
        WHERE SessionId = @SessionId AND StudentId = @StudentId;
    ELSE
        INSERT dbo.Attendance (SessionId, StudentId, Status, Method, Remarks, MarkedBy)
        VALUES (@SessionId, @StudentId, @Status, N'Manual', @Remarks, @MarkedBy);
END
GO

/* Set the same status for every enrolled student that has no record yet */
CREATE OR ALTER PROCEDURE dbo.usp_Attendance_MarkRemaining @SessionId INT, @Status NVARCHAR(10), @MarkedBy INT = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @Status NOT IN (N'Present', N'Late', N'Absent', N'Excused') THROW 50003, 'Invalid attendance status.', 1;
    INSERT dbo.Attendance (SessionId, StudentId, Status, Method, Remarks, MarkedBy)
    SELECT cs.SessionId, sc.StudentId, @Status, N'Manual', N'Bulk update', @MarkedBy
    FROM dbo.ClassSessions cs
    JOIN dbo.StudentCourses sc ON sc.CourseId = cs.CourseId
    JOIN dbo.Students s ON s.StudentId = sc.StudentId AND s.IsActive = 1
    WHERE cs.SessionId = @SessionId
      AND NOT EXISTS (SELECT 1 FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.StudentId = sc.StudentId);
    SELECT @@ROWCOUNT;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Attendance_Clear @SessionId INT, @StudentId INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.Attendance OUTPUT deleted.CaptureBlobName WHERE SessionId = @SessionId AND StudentId = @StudentId;
END
GO

/* ================================================ RECOGNITION LOG */
CREATE OR ALTER PROCEDURE dbo.usp_Recognition_Log
    @SessionId INT = NULL, @StudentId INT = NULL, @Distance FLOAT = NULL, @Outcome NVARCHAR(20), @CaptureBlobName NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    INSERT dbo.RecognitionLog (SessionId, StudentId, Distance, Outcome, CaptureBlobName)
    VALUES (@SessionId, @StudentId, @Distance, @Outcome, @CaptureBlobName);
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Recognition_Recent @SessionId INT, @Top INT = 20 AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT TOP (@Top) l.LogId, l.SessionId, l.StudentId, StudentName = s.FullName, s.RollNumber, l.Distance, l.Outcome, l.CaptureBlobName, l.CreatedAt
    FROM dbo.RecognitionLog l LEFT JOIN dbo.Students s ON s.StudentId = l.StudentId
    WHERE l.SessionId = @SessionId ORDER BY l.LogId DESC;
END
GO

/* Housekeeping: drop recognition log entries older than N days and report blob names that can be purged */
CREATE OR ALTER PROCEDURE dbo.usp_Recognition_Purge @OlderThanDays INT AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DELETE dbo.RecognitionLog WHERE CreatedAt < DATEADD(DAY, -@OlderThanDays, SYSDATETIME());
    SELECT @@ROWCOUNT;
END
GO

/* ============================================================ SETTINGS */
CREATE OR ALTER PROCEDURE dbo.usp_Setting_List AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT SettingKey, SettingValue, Description FROM dbo.Settings ORDER BY SettingKey; END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Setting_Set @SettingKey NVARCHAR(60), @SettingValue NVARCHAR(200) AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    UPDATE dbo.Settings SET SettingValue = @SettingValue WHERE SettingKey = @SettingKey;
    IF @@ROWCOUNT = 0 THROW 50002, 'Unknown setting.', 1;
END
GO

/* ================================================================ AUDIT */
CREATE OR ALTER PROCEDURE dbo.usp_Audit_Add
    @UserId INT = NULL, @Username NVARCHAR(50) = NULL, @Action NVARCHAR(60), @Entity NVARCHAR(60) = NULL,
    @EntityId NVARCHAR(40) = NULL, @Details NVARCHAR(500) = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    INSERT dbo.AuditLog (UserId, Username, Action, Entity, EntityId, Details)
    VALUES (@UserId, @Username, @Action, @Entity, @EntityId, @Details);
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_Audit_List @Top INT = 200, @Search NVARCHAR(100) = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT TOP (@Top) AuditId, UserId, Username, Action, Entity, EntityId, Details, CreatedAt
    FROM dbo.AuditLog
    WHERE @Search IS NULL OR Action LIKE N'%' + @Search + N'%' OR Username LIKE N'%' + @Search + N'%'
          OR Entity LIKE N'%' + @Search + N'%' OR Details LIKE N'%' + @Search + N'%'
    ORDER BY AuditId DESC;
END
GO

/* ============================================================ REPORTS */
/* Dashboard: 5 result sets
   1 KPIs  2 14-day trend  3 course attendance %  4 today's sessions  5 recent check-ins */
CREATE OR ALTER PROCEDURE dbo.usp_Report_Dashboard @TeacherUserId INT = NULL AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @Today DATE = CAST(SYSDATETIME() AS DATE);

    SELECT
      TotalStudents   = (SELECT COUNT(*) FROM dbo.Students WHERE IsActive = 1
                         AND (@TeacherUserId IS NULL OR EXISTS (SELECT 1 FROM dbo.StudentCourses sc JOIN dbo.Courses c ON c.CourseId = sc.CourseId
                                                                 WHERE sc.StudentId = Students.StudentId AND c.TeacherUserId = @TeacherUserId))),
      EnrolledFaces   = (SELECT COUNT(DISTINCT f.StudentId) FROM dbo.FaceTemplates f JOIN dbo.Students s ON s.StudentId = f.StudentId AND s.IsActive = 1
                         WHERE (@TeacherUserId IS NULL OR EXISTS (SELECT 1 FROM dbo.StudentCourses sc JOIN dbo.Courses c ON c.CourseId = sc.CourseId
                                                                   WHERE sc.StudentId = s.StudentId AND c.TeacherUserId = @TeacherUserId))),
      ActiveCourses   = (SELECT COUNT(*) FROM dbo.Courses WHERE IsActive = 1 AND (@TeacherUserId IS NULL OR TeacherUserId = @TeacherUserId)),
      TodaySessions   = (SELECT COUNT(*) FROM dbo.ClassSessions cs JOIN dbo.Courses c ON c.CourseId = cs.CourseId
                         WHERE cs.SessionDate = @Today AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)),
      TodayPresent    = (SELECT COUNT(*) FROM dbo.Attendance a JOIN dbo.ClassSessions cs ON cs.SessionId = a.SessionId JOIN dbo.Courses c ON c.CourseId = cs.CourseId
                         WHERE cs.SessionDate = @Today AND a.Status IN (N'Present', N'Late') AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)),
      TodayAbsent     = (SELECT COUNT(*) FROM dbo.Attendance a JOIN dbo.ClassSessions cs ON cs.SessionId = a.SessionId JOIN dbo.Courses c ON c.CourseId = cs.CourseId
                         WHERE cs.SessionDate = @Today AND a.Status = N'Absent' AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)),
      Avg30Days       = (SELECT CAST(100.0 * SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END)
                                     / NULLIF(SUM(CASE WHEN a.Status <> N'Excused' THEN 1 ELSE 0 END), 0) AS DECIMAL(5,2))
                         FROM dbo.Attendance a JOIN dbo.ClassSessions cs ON cs.SessionId = a.SessionId AND cs.Status = N'Closed'
                         JOIN dbo.Courses c ON c.CourseId = cs.CourseId
                         WHERE cs.SessionDate >= DATEADD(DAY, -30, @Today) AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId));

    -- 14 day trend (closed sessions)
    SELECT cs.SessionDate AS [Date],
           Present = SUM(CASE WHEN a.Status = N'Present' THEN 1 ELSE 0 END),
           Late    = SUM(CASE WHEN a.Status = N'Late'    THEN 1 ELSE 0 END),
           Absent  = SUM(CASE WHEN a.Status = N'Absent'  THEN 1 ELSE 0 END),
           Excused = SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END)
    FROM dbo.ClassSessions cs JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    JOIN dbo.Attendance a ON a.SessionId = cs.SessionId
    WHERE cs.SessionDate BETWEEN DATEADD(DAY, -13, @Today) AND @Today AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
    GROUP BY cs.SessionDate ORDER BY cs.SessionDate;

    -- per-course attendance % over the last 30 days
    SELECT TOP (8) c.Code AS Label,
           Percentage = CAST(100.0 * SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END)
                              / NULLIF(SUM(CASE WHEN a.Status <> N'Excused' THEN 1 ELSE 0 END), 0) AS DECIMAL(5,2))
    FROM dbo.Courses c
    JOIN dbo.ClassSessions cs ON cs.CourseId = c.CourseId AND cs.Status = N'Closed' AND cs.SessionDate >= DATEADD(DAY, -30, @Today)
    JOIN dbo.Attendance a ON a.SessionId = cs.SessionId
    WHERE (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
    GROUP BY c.Code ORDER BY Percentage DESC;

    -- today's sessions
    SELECT cs.SessionId, cs.CourseId, cs.Title, cs.SessionDate, StartTime = CAST(cs.StartTime AS TIME(0)), EndTime = CAST(cs.EndTime AS TIME(0)),
           cs.Status, cs.LateAfterMinutes, cs.CreatedBy, cs.CreatedAt, cs.ClosedAt,
           CourseCode = c.Code, CourseName = c.Name, c.TeacherUserId,
           EnrolledCount = (SELECT COUNT(*) FROM dbo.StudentCourses sc WHERE sc.CourseId = cs.CourseId),
           PresentCount  = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status IN (N'Present', N'Late')),
           LateCount     = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Late'),
           AbsentCount   = (SELECT COUNT(*) FROM dbo.Attendance a WHERE a.SessionId = cs.SessionId AND a.Status = N'Absent')
    FROM dbo.ClassSessions cs JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    WHERE cs.SessionDate = @Today AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
    ORDER BY cs.StartTime;

    -- recent check-ins
    SELECT TOP (8) StudentName = s.FullName, s.RollNumber, CourseCode = c.Code, a.Status, a.Method, a.MarkedAt
    FROM dbo.Attendance a
    JOIN dbo.Students s ON s.StudentId = a.StudentId
    JOIN dbo.ClassSessions cs ON cs.SessionId = a.SessionId
    JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    WHERE a.Status IN (N'Present', N'Late') AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
    ORDER BY a.MarkedAt DESC;
END
GO

/* Per-student summary inside one course (closed sessions in the date range) */
CREATE OR ALTER PROCEDURE dbo.usp_Report_CourseSummary @CourseId INT, @From DATE, @To DATE AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT s.StudentId, s.RollNumber, s.FullName,
           TotalSessions = COUNT(cs.SessionId),
           Present = SUM(CASE WHEN a.Status = N'Present' THEN 1 ELSE 0 END),
           Late    = SUM(CASE WHEN a.Status = N'Late'    THEN 1 ELSE 0 END),
           Excused = SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END),
           Absent  = SUM(CASE WHEN cs.SessionId IS NOT NULL AND (a.Status = N'Absent' OR a.AttendanceId IS NULL) THEN 1 ELSE 0 END),
           Percentage = CAST(100.0 * SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END)
                             / NULLIF(COUNT(cs.SessionId) - SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END), 0) AS DECIMAL(5,2))
    FROM dbo.StudentCourses sc
    JOIN dbo.Students s ON s.StudentId = sc.StudentId
    LEFT JOIN dbo.ClassSessions cs ON cs.CourseId = sc.CourseId AND cs.Status = N'Closed' AND cs.SessionDate BETWEEN @From AND @To
    LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = s.StudentId
    WHERE sc.CourseId = @CourseId
    GROUP BY s.StudentId, s.RollNumber, s.FullName
    ORDER BY s.RollNumber;
END
GO

/* Daily trend for one course (or all courses) */
CREATE OR ALTER PROCEDURE dbo.usp_Report_DailyTrend @CourseId INT = NULL, @TeacherUserId INT = NULL, @From DATE, @To DATE AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT cs.SessionDate AS [Date],
           Present = SUM(CASE WHEN a.Status = N'Present' THEN 1 ELSE 0 END),
           Late    = SUM(CASE WHEN a.Status = N'Late'    THEN 1 ELSE 0 END),
           Absent  = SUM(CASE WHEN a.Status = N'Absent'  THEN 1 ELSE 0 END),
           Excused = SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END)
    FROM dbo.ClassSessions cs
    JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    JOIN dbo.Attendance a ON a.SessionId = cs.SessionId
    WHERE cs.Status = N'Closed' AND cs.SessionDate BETWEEN @From AND @To
      AND (@CourseId IS NULL OR cs.CourseId = @CourseId)
      AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
    GROUP BY cs.SessionDate ORDER BY cs.SessionDate;
END
GO

/* Full detail rows (used for CSV / Excel export and the detailed report) */
CREATE OR ALTER PROCEDURE dbo.usp_Report_Detailed
    @CourseId INT = NULL, @StudentId INT = NULL, @TeacherUserId INT = NULL, @From DATE, @To DATE
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT cs.SessionDate, StartTime = CAST(cs.StartTime AS TIME(0)), CourseCode = c.Code, CourseName = c.Name, SessionTitle = cs.Title,
           s.RollNumber, StudentName = s.FullName,
           Status = ISNULL(a.Status, CASE WHEN cs.Status = N'Closed' THEN N'Absent' ELSE N'Pending' END),
           Method = a.Method, Confidence = a.Confidence, MarkedAt = a.MarkedAt, Remarks = a.Remarks
    FROM dbo.ClassSessions cs
    JOIN dbo.Courses c ON c.CourseId = cs.CourseId
    JOIN dbo.StudentCourses sc ON sc.CourseId = cs.CourseId
    JOIN dbo.Students s ON s.StudentId = sc.StudentId
    LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = s.StudentId
    WHERE cs.SessionDate BETWEEN @From AND @To
      AND (@CourseId IS NULL OR cs.CourseId = @CourseId)
      AND (@StudentId IS NULL OR s.StudentId = @StudentId)
      AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
      AND cs.Status IN (N'Open', N'Closed')
    ORDER BY cs.SessionDate, cs.StartTime, c.Code, s.RollNumber;
END
GO

/* Students under the required percentage (per course) */
CREATE OR ALTER PROCEDURE dbo.usp_Report_LowAttendance
    @Threshold DECIMAL(5,2), @From DATE, @To DATE, @CourseId INT = NULL, @TeacherUserId INT = NULL
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT * FROM (
        SELECT s.StudentId, s.RollNumber, s.FullName, CourseCode = c.Code, CourseName = c.Name,
               TotalSessions = COUNT(cs.SessionId),
               Attended = SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END),
               Percentage = CAST(100.0 * SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END)
                                 / NULLIF(COUNT(cs.SessionId) - SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END), 0) AS DECIMAL(5,2))
        FROM dbo.Courses c
        JOIN dbo.StudentCourses sc ON sc.CourseId = c.CourseId
        JOIN dbo.Students s ON s.StudentId = sc.StudentId AND s.IsActive = 1
        JOIN dbo.ClassSessions cs ON cs.CourseId = c.CourseId AND cs.Status = N'Closed' AND cs.SessionDate BETWEEN @From AND @To
        LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = s.StudentId
        WHERE (@CourseId IS NULL OR c.CourseId = @CourseId) AND (@TeacherUserId IS NULL OR c.TeacherUserId = @TeacherUserId)
        GROUP BY s.StudentId, s.RollNumber, s.FullName, c.Code, c.Name
    ) x
    WHERE x.Percentage IS NOT NULL AND x.Percentage < @Threshold
    ORDER BY x.Percentage, x.RollNumber;
END
GO

/* Student profile report: 1) per-course summary  2) per-session rows */
CREATE OR ALTER PROCEDURE dbo.usp_Report_StudentDetail @StudentId INT, @From DATE, @To DATE AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    SELECT CourseCode = c.Code, CourseName = c.Name,
           TotalSessions = COUNT(cs.SessionId),
           Present = SUM(CASE WHEN a.Status = N'Present' THEN 1 ELSE 0 END),
           Late    = SUM(CASE WHEN a.Status = N'Late'    THEN 1 ELSE 0 END),
           Excused = SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END),
           Absent  = SUM(CASE WHEN cs.SessionId IS NOT NULL AND (a.Status = N'Absent' OR a.AttendanceId IS NULL) THEN 1 ELSE 0 END),
           Percentage = CAST(100.0 * SUM(CASE WHEN a.Status IN (N'Present', N'Late') THEN 1 ELSE 0 END)
                             / NULLIF(COUNT(cs.SessionId) - SUM(CASE WHEN a.Status = N'Excused' THEN 1 ELSE 0 END), 0) AS DECIMAL(5,2))
    FROM dbo.StudentCourses sc
    JOIN dbo.Courses c ON c.CourseId = sc.CourseId
    LEFT JOIN dbo.ClassSessions cs ON cs.CourseId = c.CourseId AND cs.Status = N'Closed' AND cs.SessionDate BETWEEN @From AND @To
    LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = sc.StudentId
    WHERE sc.StudentId = @StudentId
    GROUP BY c.Code, c.Name ORDER BY c.Code;

    SELECT cs.SessionDate, StartTime = CAST(cs.StartTime AS TIME(0)), CourseCode = c.Code, CourseName = c.Name, SessionTitle = cs.Title,
           RollNumber = s.RollNumber, StudentName = s.FullName,
           Status = ISNULL(a.Status, N'Absent'), Method = a.Method, Confidence = a.Confidence, MarkedAt = a.MarkedAt, Remarks = a.Remarks
    FROM dbo.StudentCourses sc
    JOIN dbo.Students s ON s.StudentId = sc.StudentId
    JOIN dbo.Courses c ON c.CourseId = sc.CourseId
    JOIN dbo.ClassSessions cs ON cs.CourseId = c.CourseId AND cs.Status = N'Closed' AND cs.SessionDate BETWEEN @From AND @To
    LEFT JOIN dbo.Attendance a ON a.SessionId = cs.SessionId AND a.StudentId = s.StudentId
    WHERE sc.StudentId = @StudentId
    ORDER BY cs.SessionDate DESC, cs.StartTime DESC;
END
GO

PRINT 'Stored procedures created.';
GO
