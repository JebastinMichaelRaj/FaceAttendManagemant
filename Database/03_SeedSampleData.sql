/* FaceAttend - 03_SeedSampleData.sql  (OPTIONAL demo data; safe to re-run)
   Users are NOT seeded here: the app creates the first admin on startup
   (see "Seed" in appsettings.json). Students have no faces yet - enrol them in the UI. */
USE FaceAttendDb;
GO
SET NOCOUNT ON;

MERGE dbo.Departments AS t USING (VALUES
  (N'CSE', N'Computer Science & Engineering'), (N'ECE', N'Electronics & Communication'), (N'MBA', N'Business Administration')
) AS s(Code, Name) ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (Code, Name) VALUES (s.Code, s.Name);

DECLARE @cse INT = (SELECT DepartmentId FROM dbo.Departments WHERE Code = N'CSE');
DECLARE @ece INT = (SELECT DepartmentId FROM dbo.Departments WHERE Code = N'ECE');

MERGE dbo.Courses AS t USING (VALUES
  (@cse, N'CS301', N'Database Management Systems', N'Sem 5'),
  (@cse, N'CS302', N'Operating Systems',            N'Sem 5'),
  (@ece, N'EC201', N'Digital Signal Processing',    N'Sem 3')
) AS s(DepartmentId, Code, Name, Semester) ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (DepartmentId, Code, Name, Semester) VALUES (s.DepartmentId, s.Code, s.Name, s.Semester);

MERGE dbo.Students AS t USING (VALUES
  (N'CSE2301', N'Aarav Sharma',   N'aarav@example.edu',  @cse, 3, N'A'),
  (N'CSE2302', N'Diya Patel',     N'diya@example.edu',   @cse, 3, N'A'),
  (N'CSE2303', N'Rohan Mehta',    N'rohan@example.edu',  @cse, 3, N'A'),
  (N'CSE2304', N'Sneha Iyer',     N'sneha@example.edu',  @cse, 3, N'B'),
  (N'CSE2305', N'Kabir Singh',    N'kabir@example.edu',  @cse, 3, N'B'),
  (N'ECE2301', N'Meera Nair',     N'meera@example.edu',  @ece, 2, N'A'),
  (N'ECE2302', N'Arjun Reddy',    N'arjun@example.edu',  @ece, 2, N'A')
) AS s(RollNumber, FullName, Email, DepartmentId, YearOfStudy, Section) ON t.RollNumber = s.RollNumber
WHEN NOT MATCHED THEN INSERT (RollNumber, FullName, Email, DepartmentId, YearOfStudy, Section)
     VALUES (s.RollNumber, s.FullName, s.Email, s.DepartmentId, s.YearOfStudy, s.Section);

INSERT dbo.StudentCourses (CourseId, StudentId)
SELECT c.CourseId, s.StudentId
FROM dbo.Courses c JOIN dbo.Students s ON s.DepartmentId = c.DepartmentId
WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentCourses x WHERE x.CourseId = c.CourseId AND x.StudentId = s.StudentId);

-- one session today for CS301 (09:00-23:30 so it is usable for demos); created only if none exists today
DECLARE @cs301 INT = (SELECT CourseId FROM dbo.Courses WHERE Code = N'CS301');
IF NOT EXISTS (SELECT 1 FROM dbo.ClassSessions WHERE CourseId = @cs301 AND SessionDate = CAST(SYSDATETIME() AS DATE))
    INSERT dbo.ClassSessions (CourseId, Title, SessionDate, StartTime, EndTime, Status, LateAfterMinutes)
    VALUES (@cs301, N'Demo: Normalisation & Joins', CAST(SYSDATETIME() AS DATE), '09:00', '23:30', N'Open', 10);

PRINT 'Sample data loaded.';
GO
