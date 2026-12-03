/* =====================================================================
   FaceAttend - 01_CreateDatabase.sql
   Creates the database, all tables, relationships, indexes and default
   settings. Safe to re-run (idempotent).
   Run this FIRST, then 02_StoredProcedures.sql, then (optional) 03_SeedSampleData.sql
   ===================================================================== */
USE master;
GO
IF DB_ID(N'FaceAttendDb') IS NULL
    CREATE DATABASE FaceAttendDb;
GO
USE FaceAttendDb;
GO

/* ---------------------------------------------------------------- Users */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users (
    UserId        INT IDENTITY(1,1)  NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    Username      NVARCHAR(50)       NOT NULL,
    PasswordHash  NVARCHAR(255)      NOT NULL,
    FullName      NVARCHAR(120)      NOT NULL,
    Email         NVARCHAR(150)      NULL,
    Role          NVARCHAR(20)       NOT NULL CONSTRAINT CK_Users_Role CHECK (Role IN (N'Admin', N'Teacher')),
    IsActive      BIT                NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
    FailedLogins  INT                NOT NULL CONSTRAINT DF_Users_Failed DEFAULT (0),
    LockoutUntil  DATETIME2(0)       NULL,
    LastLoginAt   DATETIME2(0)       NULL,
    CreatedAt     DATETIME2(0)       NOT NULL CONSTRAINT DF_Users_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT UQ_Users_Username UNIQUE (Username)
);
GO

/* ---------------------------------------------------------- Departments */
IF OBJECT_ID(N'dbo.Departments', N'U') IS NULL
CREATE TABLE dbo.Departments (
    DepartmentId  INT IDENTITY(1,1)  NOT NULL CONSTRAINT PK_Departments PRIMARY KEY,
    Code          NVARCHAR(20)       NOT NULL,
    Name          NVARCHAR(120)      NOT NULL,
    CONSTRAINT UQ_Departments_Code UNIQUE (Code)
);
GO

/* -------------------------------------------------------------- Courses */
IF OBJECT_ID(N'dbo.Courses', N'U') IS NULL
CREATE TABLE dbo.Courses (
    CourseId          INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Courses PRIMARY KEY,
    DepartmentId      INT               NULL CONSTRAINT FK_Courses_Department REFERENCES dbo.Departments(DepartmentId),
    Code              NVARCHAR(30)      NOT NULL,
    Name              NVARCHAR(150)     NOT NULL,
    Semester          NVARCHAR(30)      NULL,
    TeacherUserId     INT               NULL CONSTRAINT FK_Courses_Teacher REFERENCES dbo.Users(UserId),
    LateAfterMinutes  INT               NOT NULL CONSTRAINT DF_Courses_Late DEFAULT (10),
    IsActive          BIT               NOT NULL CONSTRAINT DF_Courses_Active DEFAULT (1),
    CreatedAt         DATETIME2(0)      NOT NULL CONSTRAINT DF_Courses_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT UQ_Courses_Code UNIQUE (Code)
);
GO

/* ------------------------------------------------------------- Students */
IF OBJECT_ID(N'dbo.Students', N'U') IS NULL
CREATE TABLE dbo.Students (
    StudentId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Students PRIMARY KEY,
    RollNumber     NVARCHAR(30)      NOT NULL,
    FullName       NVARCHAR(120)     NOT NULL,
    Email          NVARCHAR(150)     NULL,
    Phone          NVARCHAR(30)      NULL,
    DepartmentId   INT               NULL CONSTRAINT FK_Students_Department REFERENCES dbo.Departments(DepartmentId),
    YearOfStudy    TINYINT           NULL,
    Section        NVARCHAR(10)      NULL,
    PhotoBlobName  NVARCHAR(300)     NULL,
    IsActive       BIT               NOT NULL CONSTRAINT DF_Students_Active DEFAULT (1),
    CreatedAt      DATETIME2(0)      NOT NULL CONSTRAINT DF_Students_Created DEFAULT (SYSDATETIME()),
    CONSTRAINT UQ_Students_Roll UNIQUE (RollNumber)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Students_Department' AND object_id = OBJECT_ID(N'dbo.Students'))
    CREATE INDEX IX_Students_Department ON dbo.Students (DepartmentId) WHERE DepartmentId IS NOT NULL;
GO

/* ------------------------------------------- StudentCourses (enrolment) */
IF OBJECT_ID(N'dbo.StudentCourses', N'U') IS NULL
CREATE TABLE dbo.StudentCourses (
    StudentId   INT          NOT NULL CONSTRAINT FK_SC_Student REFERENCES dbo.Students(StudentId) ON DELETE CASCADE,
    CourseId    INT          NOT NULL CONSTRAINT FK_SC_Course  REFERENCES dbo.Courses(CourseId)   ON DELETE CASCADE,
    EnrolledAt  DATETIME2(0) NOT NULL CONSTRAINT DF_SC_Enrolled DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_StudentCourses PRIMARY KEY (CourseId, StudentId)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_StudentCourses_Student' AND object_id = OBJECT_ID(N'dbo.StudentCourses'))
    CREATE INDEX IX_StudentCourses_Student ON dbo.StudentCourses (StudentId);
GO

/* ---------------------------------------------------------- FaceTemplates
   Descriptor = 128 x float32 (512 bytes) produced in the browser by face-api.js */
IF OBJECT_ID(N'dbo.FaceTemplates', N'U') IS NULL
CREATE TABLE dbo.FaceTemplates (
    FaceTemplateId  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_FaceTemplates PRIMARY KEY,
    StudentId       INT               NOT NULL CONSTRAINT FK_Face_Student REFERENCES dbo.Students(StudentId) ON DELETE CASCADE,
    Descriptor      VARBINARY(512)    NOT NULL,
    ImageBlobName   NVARCHAR(300)     NULL,
    Quality         FLOAT             NULL,
    CreatedAt       DATETIME2(0)      NOT NULL CONSTRAINT DF_Face_Created DEFAULT (SYSDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_FaceTemplates_Student' AND object_id = OBJECT_ID(N'dbo.FaceTemplates'))
    CREATE INDEX IX_FaceTemplates_Student ON dbo.FaceTemplates (StudentId);
GO

/* --------------------------------------------------------- ClassSessions */
IF OBJECT_ID(N'dbo.ClassSessions', N'U') IS NULL
CREATE TABLE dbo.ClassSessions (
    SessionId         INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ClassSessions PRIMARY KEY,
    CourseId          INT               NOT NULL CONSTRAINT FK_Sessions_Course REFERENCES dbo.Courses(CourseId) ON DELETE CASCADE,
    Title             NVARCHAR(150)     NOT NULL,
    SessionDate       DATE              NOT NULL,
    StartTime         TIME(0)           NOT NULL,
    EndTime           TIME(0)           NOT NULL,
    Status            NVARCHAR(12)      NOT NULL CONSTRAINT DF_Sessions_Status DEFAULT (N'Scheduled')
                                        CONSTRAINT CK_Sessions_Status CHECK (Status IN (N'Scheduled', N'Open', N'Closed')),
    LateAfterMinutes  INT               NOT NULL CONSTRAINT DF_Sessions_Late DEFAULT (10),
    CreatedBy         INT               NULL CONSTRAINT FK_Sessions_CreatedBy REFERENCES dbo.Users(UserId),
    CreatedAt         DATETIME2(0)      NOT NULL CONSTRAINT DF_Sessions_Created DEFAULT (SYSDATETIME()),
    ClosedAt          DATETIME2(0)      NULL,
    CONSTRAINT CK_Sessions_Time CHECK (EndTime > StartTime)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Sessions_CourseDate' AND object_id = OBJECT_ID(N'dbo.ClassSessions'))
    CREATE INDEX IX_Sessions_CourseDate ON dbo.ClassSessions (CourseId, SessionDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Sessions_Date_Status' AND object_id = OBJECT_ID(N'dbo.ClassSessions'))
    CREATE INDEX IX_Sessions_Date_Status ON dbo.ClassSessions (SessionDate, Status);
GO

/* ------------------------------------------------------------ Attendance */
IF OBJECT_ID(N'dbo.Attendance', N'U') IS NULL
CREATE TABLE dbo.Attendance (
    AttendanceId     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Attendance PRIMARY KEY,
    SessionId        INT           NOT NULL CONSTRAINT FK_Att_Session REFERENCES dbo.ClassSessions(SessionId) ON DELETE CASCADE,
    StudentId        INT           NOT NULL CONSTRAINT FK_Att_Student REFERENCES dbo.Students(StudentId),
    Status           NVARCHAR(10)  NOT NULL CONSTRAINT CK_Att_Status CHECK (Status IN (N'Present', N'Late', N'Absent', N'Excused')),
    Method           NVARCHAR(10)  NOT NULL CONSTRAINT CK_Att_Method CHECK (Method IN (N'Face', N'Manual', N'System')),
    Confidence       FLOAT         NULL,           -- 0..1 (1 = identical face)
    CaptureBlobName  NVARCHAR(300) NULL,
    Remarks          NVARCHAR(250) NULL,
    MarkedAt         DATETIME2(0)  NOT NULL CONSTRAINT DF_Att_Marked DEFAULT (SYSDATETIME()),
    MarkedBy         INT           NULL CONSTRAINT FK_Att_MarkedBy REFERENCES dbo.Users(UserId),
    CONSTRAINT UQ_Attendance_SessionStudent UNIQUE (SessionId, StudentId)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Attendance_Student' AND object_id = OBJECT_ID(N'dbo.Attendance'))
    CREATE INDEX IX_Attendance_Student ON dbo.Attendance (StudentId, SessionId);
GO

/* ------------------------------------------------------- RecognitionLog */
IF OBJECT_ID(N'dbo.RecognitionLog', N'U') IS NULL
CREATE TABLE dbo.RecognitionLog (
    LogId            BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RecognitionLog PRIMARY KEY,
    SessionId        INT           NULL CONSTRAINT FK_RLog_Session REFERENCES dbo.ClassSessions(SessionId) ON DELETE CASCADE,
    StudentId        INT           NULL CONSTRAINT FK_RLog_Student REFERENCES dbo.Students(StudentId) ON DELETE SET NULL,
    Distance         FLOAT         NULL,
    Outcome          NVARCHAR(20)  NOT NULL,   -- Matched | AlreadyMarked | Unknown | Ambiguous | NotEnrolled | SessionClosed
    CaptureBlobName  NVARCHAR(300) NULL,
    CreatedAt        DATETIME2(0)  NOT NULL CONSTRAINT DF_RLog_Created DEFAULT (SYSDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RLog_Session' AND object_id = OBJECT_ID(N'dbo.RecognitionLog'))
    CREATE INDEX IX_RLog_Session ON dbo.RecognitionLog (SessionId, LogId DESC);
GO

/* -------------------------------------------------------------- AuditLog */
IF OBJECT_ID(N'dbo.AuditLog', N'U') IS NULL
CREATE TABLE dbo.AuditLog (
    AuditId    BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
    UserId     INT           NULL,
    Username   NVARCHAR(50)  NULL,
    Action     NVARCHAR(60)  NOT NULL,
    Entity     NVARCHAR(60)  NULL,
    EntityId   NVARCHAR(40)  NULL,
    Details    NVARCHAR(500) NULL,
    CreatedAt  DATETIME2(0)  NOT NULL CONSTRAINT DF_Audit_Created DEFAULT (SYSDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Audit_Created' AND object_id = OBJECT_ID(N'dbo.AuditLog'))
    CREATE INDEX IX_Audit_Created ON dbo.AuditLog (AuditId DESC);
GO

/* -------------------------------------------------------------- Settings */
IF OBJECT_ID(N'dbo.Settings', N'U') IS NULL
CREATE TABLE dbo.Settings (
    SettingKey    NVARCHAR(60)  NOT NULL CONSTRAINT PK_Settings PRIMARY KEY,
    SettingValue  NVARCHAR(200) NOT NULL,
    Description   NVARCHAR(250) NULL
);
GO

MERGE dbo.Settings AS t
USING (VALUES
  (N'MatchThreshold',    N'0.50', N'Max Euclidean distance between face descriptors to accept a match (lower = stricter). Typical 0.45 - 0.60.'),
  (N'AmbiguityMargin',   N'0.04', N'Best match must beat the 2nd best student by at least this distance, otherwise the face is rejected as ambiguous.'),
  (N'MinAttendancePct',  N'75',   N'Minimum attendance percentage; students below it are flagged in the Low Attendance report.'),
  (N'AutoCloseGraceMin', N'30',   N'Minutes after a session end time before an Open session is closed automatically (absent students are recorded).'),
  (N'OrganizationName',  N'FaceAttend Institute', N'Name displayed on reports and the login page.')
) AS s(SettingKey, SettingValue, Description)
ON t.SettingKey = s.SettingKey
WHEN NOT MATCHED THEN INSERT (SettingKey, SettingValue, Description) VALUES (s.SettingKey, s.SettingValue, s.Description);
GO

PRINT 'FaceAttendDb schema ready.';
GO
