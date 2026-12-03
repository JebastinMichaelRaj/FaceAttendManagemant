# FaceAttend — AI-Based Student Attendance System

An intelligent attendance management system that uses **face recognition** to mark attendance automatically, removes manual roll-calls, and produces attendance reports.

**Stack:** ASP.NET Core 8 (MVC, C#) · SQL Server · **ADO.NET + stored procedures only (no Entity Framework)** · Azure Blob Storage (free tier, Azurite emulator for local development) · face-api.js (free, browser-side detection) with server-side matching in C#.

> **Heads-up:** the code was written without access to a .NET SDK, so it has not been compiled on the author's side. The SQL, JavaScript and project structure were syntax-checked, and every C# file was reviewed by hand, but you may still hit a typo or two on the first `dotnet build`. Section [Troubleshooting](#10-troubleshooting) lists the likeliest ones.

---

## Table of contents
1. [How it works](#1-how-it-works)
2. [Architecture](#2-architecture)
3. [Face recognition design (and why this approach)](#3-face-recognition-design)
4. [Database design](#4-database-design)
5. [Features](#5-features)
6. [Project structure](#6-project-structure)
7. [Setup from scratch](#7-setup-from-scratch)
8. [Configuration reference](#8-configuration-reference)
9. [Using the system (quick tour)](#9-using-the-system)
10. [Troubleshooting](#10-troubleshooting)
11. [Security & privacy notes](#11-security--privacy-notes)
12. [Limitations & ideas for extension](#12-limitations--ideas)

---

## 1. How it works

1. **Admin** creates departments, courses, teachers and students (or imports students from CSV) and enrols students in courses.
2. **Face enrolment** – on a student's page, the camera captures 3–8 samples from different angles. The browser converts each face to a 128-number *descriptor*; descriptors go to SQL Server, the cropped sample images go to Blob Storage.
3. **Sessions** – a teacher creates a class session (single or weekly timetable), then presses **Start**.
4. **Live scan** – the teacher opens the camera page. Students look at the webcam (one by one or in a group). Each detected face is sent to the server, which matches it against the descriptors of the students **enrolled in that course**. A match marks the student **Present** (or **Late** after the grace period) and stores the camera frame as evidence.
5. **Close** – closing a session (manually or automatically after the end time + grace) marks everyone without a record **Absent**.
6. **Reports** – per-course registers, daily trends, low-attendance lists, per-student history; export to **Excel / CSV**, or print to PDF.

---

## 2. Architecture

```
 Browser (HTML/Bootstrap 5, face-api.js)                ASP.NET Core 8 MVC                       Storage
 ┌───────────────────────────────────┐      ┌─────────────────────────────────────────┐   ┌──────────────────────┐
 │ camera → detect faces → 128-d      │ JSON │ Controllers (MVC + /api/face)           │   │ SQL Server           │
 │ descriptors  (no identity decision)│─────▶│    │                                    │   │  tables + stored     │
 │ draws boxes, shows who was marked  │◀─────│ Services  (matching, enrolment,         │──▶│  procedures          │
 └───────────────────────────────────┘      │   attendance rules, export, audit)      │   └──────────────────────┘
                                             │    │                                    │   ┌──────────────────────┐
                                             │ Repositories (ADO.NET, one per aggregate)│──▶│ Azure Blob Storage / │
                                             │    │                                    │   │ Azurite (private     │
                                             │ DbHelper  (SqlConnection/SqlCommand,     │   │ containers)          │
                                             │            CommandType.StoredProcedure) │   └──────────────────────┘
                                             └─────────────────────────────────────────┘
```

Layers (all inside the single `FaceAttend` web project, separated by folder/namespace):

| Layer | Folder | Responsibility |
|---|---|---|
| Presentation | `Controllers/`, `Views/`, `wwwroot/` | MVC pages, JSON endpoints, camera UI |
| Application services | `Services/` | Face matching, enrolment rules, attendance rules, Blob access, export, background jobs, settings cache, audit |
| Data access | `Data/`, `Data/Repositories/` | `DbHelper` (the only class that touches ADO.NET) + one repository per aggregate; **each method = one stored procedure** |
| Domain / models | `Models/` | Entities, view models, API DTOs |
| Cross-cutting | `Middleware/`, `Configuration/` | Global exception handling, typed options bound from `appsettings.json` |
| Database | `Database/` | `01_CreateDatabase.sql`, `02_StoredProcedures.sql`, `03_SeedSampleData.sql` |

**Resilience.** `DbHelper` retries only the *opening* of connections on transient errors (never a write). SQL errors raised by `THROW 5000x` become friendly `AppException`s; unreachable DB / missing objects become a clear 503 message. `BlobStorageService` wraps every storage failure in `StorageUnavailableException`. If the **capture image** cannot be stored, the attendance is **still saved** and the teacher sees a warning. If the **enrolment images** cannot be stored, enrolment fails *before* touching the database (no half-enrolled students). A global middleware turns anything else into a safe error page / JSON `{error, kind}`.

---

## 3. Face recognition design

**Chosen approach: browser-side detection + descriptor extraction with [`@vladmandic/face-api`](https://github.com/vladmandic/face-api) (a maintained fork of face-api.js, TensorFlow.js), and server-side 1:N matching in C#.**

Why:

* **Free & dependency-light.** No paid cloud API (Azure Face identification needs approval and is not free), no native libraries to compile (dlib-based .NET wrappers such as FaceRecognitionDotNet need native binaries, CMake and per-OS builds). The only "install" is a script tag.
* **Works with any webcam in any modern browser** and fits an ASP.NET Core app naturally: the browser does the heavy neural-network work on the user's GPU/CPU; the server only does cheap vector maths.
* **Privacy-friendly.** Only a 128-number template (plus the images you choose to keep) leaves the browser; nothing is sent to a third party.
* **The server stays authoritative.** The browser never decides *who* someone is. It only produces descriptors; the C# `FaceMatchingService` compares them with the stored ones, applies the threshold and writes attendance. A tampered client cannot mark someone present without sending a descriptor that is genuinely close to that student's stored template.

How matching works (`Services/FaceMatchingService.cs`):

1. Models: Tiny Face Detector → 68-point landmarks → ResNet face recognition net → 128-d descriptor.
2. Gallery = all templates of students enrolled in the session's course (cached in memory per course; flushed whenever faces or enrolments change).
3. For the probe descriptor, compute the Euclidean distance to every template; keep each student's *best* distance.
4. **Matched** if `best ≤ MatchThreshold` (default **0.50**) **and** `second_best − best ≥ AmbiguityMargin` (default **0.04**). Otherwise *Unknown* / *Ambiguous* (never guesses between two look-alikes).
5. Confidence shown in the UI is `1 − distance`.

Extra safeguards: a face must appear in **two consecutive detections** before it is sent; faces already handled are remembered client-side so the server is not hit every second; enrolment rejects (a) low-quality detections, (b) sample sets that look like different people, and (c) a face that already belongs to **another** student (duplicate-identity check, threshold `DuplicateFaceThreshold`).

Both thresholds are editable at runtime in **Settings** (no redeploy).

**Face recognition dependencies:** none to install on the server. The browser loads `face-api.js` and the three model files (~6 MB total, cached by the browser) from the jsDelivr CDN. For offline use, see `wwwroot/models/README.txt`.

---

## 4. Database design

Database **`FaceAttendDb`** (SQL Server 2016+, scripts use `CREATE OR ALTER`, so SQL Server 2016 SP1 or newer).

```
Departments 1───* Courses *───1 Users (teacher)
     1                │
     *                │ *
  Students *──────* StudentCourses (enrolment)
     │ 1                         
     *                           
 FaceTemplates                   Courses 1───* ClassSessions 1───* Attendance *───1 Students
 (128-float descriptor,                              │ 1
  image blob name)                                   * 
                                                RecognitionLog (matched / unknown attempts)
 Users 1───* AuditLog        Settings (key/value)
```

| Table | Purpose / notable columns |
|---|---|
| `Users` | Admins & teachers. PBKDF2 `PasswordHash`, `Role` (Admin/Teacher), lockout columns (`FailedLogins`, `LockoutUntil`) |
| `Departments` | `Code` (unique), `Name` |
| `Courses` | `Code` (unique), `DepartmentId`, `TeacherUserId`, `LateAfterMinutes`, `IsActive` |
| `Students` | `RollNumber` (unique), contact info, `DepartmentId`, `YearOfStudy`, `Section`, `PhotoBlobName`, `IsActive` |
| `StudentCourses` | Enrolment (PK `CourseId, StudentId`, cascade deletes) |
| `FaceTemplates` | `Descriptor VARBINARY(512)` (128 × float32), `ImageBlobName`, `Quality`. A student has several rows (angles) |
| `ClassSessions` | One class meeting: date, start/end time, `Status` (Scheduled → Open → Closed), per-session `LateAfterMinutes` |
| `Attendance` | `UNIQUE (SessionId, StudentId)`; `Status` (Present/Late/Absent/Excused), `Method` (Face/Manual/System), `Confidence`, `CaptureBlobName`, `Remarks`, `MarkedBy` |
| `RecognitionLog` | Every matched / unknown / ambiguous attempt per session (throttled), for troubleshooting threshold tuning |
| `AuditLog` | Who did what (logins, edits, exports, face enrolment/erasure …) |
| `Settings` | `MatchThreshold`, `AmbiguityMargin`, `MinAttendancePct`, `AutoCloseGraceMin`, `OrganizationName` |

**Stored procedures** (all in `02_StoredProcedures.sql`; the app executes *nothing else*):

* **Users/auth:** `usp_User_Count`, `_GetByUsername`, `_GetById`, `_List`, `_Create`, `_Update`, `_SetPassword`, `_RegisterLogin`
* **Reference data:** `usp_Department_List/_Upsert/_Delete`, `usp_Course_List/_GetById/_Upsert/_Delete/_GetRoster/_EnrollStudent/_UnenrollStudent/_EnrollByFilter`
* **Students:** `usp_Student_List/_GetById/_Upsert/_SetPhoto/_Delete/_GetCourses/_ListNotInCourse`
* **Faces:** `usp_Face_Add/_ListByStudent/_Delete/_DeleteAllForStudent/_GetGalleryForCourse/_GetGalleryAll`
* **Sessions:** `usp_Session_Create/_CreateRecurring/_Update/_GetById/_List/_SetStatus/_AutoCloseExpired/_Delete/_Roster`
* **Attendance:** `usp_Attendance_MarkFace/_SetCapture/_SetManual/_MarkRemaining/_Clear`, `usp_Recognition_Log/_Recent/_Purge`
* **Reports:** `usp_Report_Dashboard` (5 result sets), `_CourseSummary`, `_DailyTrend`, `_Detailed`, `_LowAttendance`, `_StudentDetail` (2 result sets)
* **System:** `usp_Setting_List/_Set`, `usp_Audit_Add/_List`

Business rules enforced **in the database** (error numbers `50001–50004` raised with `THROW`): unique codes/roll numbers, overlapping-session detection, "last active admin cannot be removed", closed sessions cannot be edited, enrolment check on manual marks, atomic mark with `UPDLOCK, HOLDLOCK` so two simultaneous scans can never create duplicates, `SET XACT_ABORT ON` everywhere.

Attendance percentage = `(Present + Late) / (Closed sessions − Excused)`. Reports only count **Closed** sessions.

---

## 5. Features

**Automated attendance**
* Live webcam scan: detects and recognises **multiple faces per frame** (default max 10), marks Present/Late automatically, beeps and shows a live feed + live class list.
* Late detection from session start + grace minutes (per course, overridable per session).
* Evidence image per face-marked student (private Blob Storage), shown in the register.
* Duplicate/rescan protection (idempotent marking), ambiguity & unknown-face handling, throttled recognition log.
* Session lifecycle: Scheduled → Open → Closed (re-open possible); closing auto-marks absentees; **auto-close** worker closes forgotten sessions.
* Manual override by teacher/admin (Present / Late / Absent / Excused + remarks), "mark all remaining as …", clear a record.

**Face management**
* Guided multi-sample enrolment with quality gating (single face, size, detection score), optional auto-capture.
* Duplicate-identity detection, replace/add samples, delete one sample or **erase all face data** (right-to-erasure).

**Academic management**
* Students (CRUD, search, filters, paging, **CSV bulk import**), departments, courses, teacher assignment.
* Class lists: add/remove students, **bulk enrol by department/year/section**.
* Sessions: single or **weekly timetable generator** (pick weekdays + end date; overlaps are skipped).

**Reports & analytics**
* Dashboard: KPIs, 14-day stacked trend, course attendance %, today's sessions, recent check-ins (Chart.js).
* Course register (per-student totals & % bars), daily trend, **low-attendance report** (threshold configurable), per-student history.
* **Export to Excel (.xlsx) and CSV** (summary, detailed per-session, low attendance); print-friendly layout for PDF.

**Administration & security**
* Roles: **Admin** (everything) and **Teacher** (only their own courses/sessions/reports).
* Cookie authentication, PBKDF2-SHA256 (210k iterations), account lockout, CSRF protection on all POST/DELETE (also the JSON API), security headers, private blob containers streamed through an authenticated `/media` endpoint.
* Audit log, runtime settings, health endpoint (`/health`) shown in the sidebar, retention worker (old captures/logs auto-deleted to stay inside the free tier).

**UI** — Bootstrap 5.3 + Bootstrap Icons + Chart.js, custom indigo/violet theme, sidebar shell, dark mode toggle, responsive (phone/tablet/desktop), toasts, skeleton-free fast pages, print styles.

---

## 6. Project structure

```
FaceAttend/
├── FaceAttend.csproj            net8.0; NuGet: Microsoft.Data.SqlClient, Azure.Storage.Blobs, ClosedXML
├── Program.cs                   DI, auth, antiforgery, pipeline, /health
├── appsettings.json             connection string, Blob settings, face options, security, seed admin
├── appsettings.Development.json
├── Properties/launchSettings.json
├── Configuration/AppOptions.cs  typed options (BlobStorage, FaceRecognition, Security, Seed)
├── Data/
│   ├── DbHelper.cs              ADO.NET core: stored procedures only, error translation, connection retry
│   ├── ReaderExtensions.cs
│   └── Repositories/            User, Lookup (Department/Setting/Audit), Course, Student, Face, Session, Attendance, Report
├── Models/
│   ├── Entities/                Entities.cs, ReportModels.cs
│   ├── ViewModels/              ViewModels.cs (forms/pages), ApiModels.cs (JSON DTOs)
│   └── Ui.cs                    Razor helpers: avatar, status badge, percent bar
├── Services/                    AppException, PasswordHasher, SettingsService, AuditService, AccessService,
│                                BlobStorageService, FaceMatchingService, EnrollmentService, AttendanceService,
│                                ExportService, BackgroundWorkers (maintenance + startup seeding), ImageUtil, CurrentUser
├── Middleware/ExceptionHandlingMiddleware.cs
├── Controllers/                 Account, Dashboard, Students, Courses, Departments, Sessions, Attendance,
│                                Reports, Users, Settings, Media, Error, FaceApi (/api/face/*)
├── Views/                       Shared/_Layout + one folder per controller
├── wwwroot/
│   ├── css/site.css             theme
│   ├── js/site.js               shared helpers (fetch+CSRF, toasts, theme, health badge)
│   ├── js/face.js               camera + face-api wrapper
│   ├── js/enroll.js             guided enrolment
│   ├── js/live.js               live recognition loop
│   └── models/README.txt        optional offline model hosting
└── Database/
    ├── 01_CreateDatabase.sql    database, tables, constraints, indexes, default settings
    ├── 02_StoredProcedures.sql  every stored procedure used by the app
    └── 03_SeedSampleData.sql    optional demo departments/courses/students/session
```

---

## 7. Setup from scratch

### 7.1 Prerequisites

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | **8.0** or newer | <https://dotnet.microsoft.com/download> — check with `dotnet --version` |
| SQL Server | 2016 SP1+ | **Express / LocalDB / Developer** all work (free). Docker alternative below |
| SSMS or Azure Data Studio | any | to run the SQL scripts (or use `sqlcmd`) |
| Azurite (Blob emulator) | latest | via **npm** (Node 18+), **Docker**, or the **VS Code Azurite extension** |
| A modern browser with a webcam | Chrome / Edge / Firefox / Safari | camera needs **HTTPS or `localhost`** |

SQL Server in Docker (if you don't have it):
```bash
docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='Your_strong_Passw0rd' -p 1433:1433 --name sql -d mcr.microsoft.com/mssql/server:2022-latest
```

### 7.2 Create the database

Run the three scripts **in order** (SSMS: open → Execute; or `sqlcmd`):

```bash
# Windows / integrated security, default instance
sqlcmd -S localhost -E -i Database/01_CreateDatabase.sql
sqlcmd -S localhost -E -i Database/02_StoredProcedures.sql
sqlcmd -S localhost -E -i Database/03_SeedSampleData.sql     # optional demo data

# SQL Express:        -S .\SQLEXPRESS -E
# LocalDB:            -S "(localdb)\MSSQLLocalDB" -E
# SQL login / Docker: -S localhost,1433 -U sa -P "Your_strong_Passw0rd" -C
```

`01` creates `FaceAttendDb` (if missing), all tables, relationships, indexes and default settings. `02` creates/updates all stored procedures. Both are **re-runnable**. `03` is optional sample data (3 departments, 3 courses, 7 students, one open session today — students have no faces until you enrol them).

> You do **not** create users in SQL. The first administrator is created automatically when the app starts and finds an empty `Users` table (see `Seed` in `appsettings.json`; default `admin` / `Admin@12345` — **change it immediately** under *profile → Change password*).

### 7.3 Configure the connection string

Edit `appsettings.json` → `ConnectionStrings:DefaultConnection`:

```jsonc
// Windows auth, local default instance (default)
"Server=localhost;Database=FaceAttendDb;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15"
// SQL Express
"Server=.\\SQLEXPRESS;Database=FaceAttendDb;Trusted_Connection=True;TrustServerCertificate=True"
// LocalDB
"Server=(localdb)\\MSSQLLocalDB;Database=FaceAttendDb;Trusted_Connection=True;TrustServerCertificate=True"
// SQL authentication / Docker
"Server=localhost,1433;Database=FaceAttendDb;User Id=sa;Password=Your_strong_Passw0rd;TrustServerCertificate=True"
```

Keep real passwords out of source control: use `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<value>"` (a `UserSecretsId` is already in the project) or environment variables (`ConnectionStrings__DefaultConnection`).

### 7.4 Blob storage — Azurite (local, free) or Azure (free tier)

**A) Azurite emulator (recommended for development; nothing to pay or sign up for).** Start it *before* the app:

```bash
# Option 1: npm
npm install -g azurite
azurite --silent --location ./azurite --blobHost 127.0.0.1 --skipApiVersionCheck

# Option 2: Docker
docker run -d --name azurite -p 10000:10000 mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck

# Option 3: VS Code → install the "Azurite" extension → command palette: "Azurite: Start Blob Service"
```

The default `appsettings.json` already points at it: `"BlobStorage:ConnectionString": "UseDevelopmentStorage=true"`. The app creates the two **private** containers (`student-faces`, `attendance-captures`) on startup.

**B) Real Azure Storage account (free tier).**
1. Create an Azure free account, then a **Storage account** (Standard, **LRS**, **Hot** tier, *"Block blob"* usage only). The Azure free account includes a monthly allowance of Blob storage (at the time of writing 5 GB LRS hot block blob for the first 12 months — confirm the current terms on the Azure free services page).
2. Storage account → *Security + networking → Access keys* → copy a **connection string**.
3. `dotnet user-secrets set "BlobStorage:ConnectionString" "<connection string>"`
4. Leave container names as they are, or rename them in `appsettings.json`. Keep **public access disabled** (the app never needs it).

**Staying inside the free tier:** the browser sends ~15–40 KB JPEGs (256 px face crops for enrolment; ≤640 px frames as attendance evidence, only when someone is *newly* marked). `CaptureRetentionDays` (default 90) makes the background worker delete older evidence images daily; set it to `0` to keep everything.

### 7.5 Face-recognition dependencies

Nothing to install on the server. The pages `Students/Enroll` and `Attendance/Live` load `face-api.js` and the models from the jsDelivr CDN, so the **browser needs internet** the first time (then caches). For an offline classroom, follow `wwwroot/models/README.txt`.

### 7.6 Build and run

```bash
cd FaceAttend
dotnet restore
dotnet build
dotnet dev-certs https --trust        # once, enables https://localhost for the camera
dotnet run --launch-profile https
```

Open **https://localhost:7080** (or `http://localhost:5080`), sign in with `admin` / `Admin@12345`.

Check the sidebar status chip (bottom-left) or open `/health`: it should say **"Database & storage online"**.

> **Camera over a network:** browsers only allow `getUserMedia` on `https://` or `localhost`. To use the camera from another machine/phone, serve the app over HTTPS with a certificate that device trusts.

### 7.7 First-time walkthrough

1. **Departments → New** (skip if you loaded sample data).
2. **Users → New user** → create a *Teacher*.
3. **Courses → New course** → assign the teacher, set "late after" minutes.
4. **Students → Add student** (or **Import CSV**), then on the course page **add students / bulk enrol**.
5. **Students → Face** → *Start camera* → capture 3–8 samples → **Save enrolment**.
6. **Sessions → New session** (tick *Repeat weekly* for a timetable) → **Start** → **Scan faces**.
7. **Reports** → pick a course and dates → export Excel/CSV.

---

## 8. Configuration reference

`appsettings.json`:

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | local SQL Server | SQL Server connection string |
| `BlobStorage:ConnectionString` | `UseDevelopmentStorage=true` | Azurite or Azure Storage connection string |
| `BlobStorage:StudentFacesContainer` / `CapturesContainer` | `student-faces` / `attendance-captures` | container names (lower-case) |
| `BlobStorage:CaptureRetentionDays` | `90` | delete evidence images/log rows older than this (0 = never) |
| `BlobStorage:MaxImageBytes` | `1500000` | server-side size limit per image |
| `FaceRecognition:EnrollmentSamplesMin/Max` | `3` / `8` | samples required / allowed per enrolment |
| `FaceRecognition:MaxFacesPerFrame` | `10` | faces processed per camera frame |
| `FaceRecognition:DuplicateFaceThreshold` | `0.45` | enrolment rejected if another student's face is this close |
| `FaceRecognition:MinDetectionScore` | `0.7` | minimum detector confidence (client + server) |
| `Security:MaxFailedLogins` / `LockoutMinutes` | `5` / `15` | account lockout |
| `Security:SessionTimeoutMinutes` | `120` | sliding login timeout |
| `Seed:*` | `admin` / `Admin@12345` | first administrator (only used when `Users` is empty); `ResetAdminPassword` = emergency password reset for one start-up |

Runtime settings (UI → *Settings & Audit*, stored in table `Settings`): `MatchThreshold` (0.50), `AmbiguityMargin` (0.04), `MinAttendancePct` (75), `AutoCloseGraceMin` (30), `OrganizationName`.

---

## 9. Using the system

* **Teacher day-to-day:** *Dashboard → Scan now* → students face the camera → feed turns green per student → *Register* to fix exceptions manually → **Close** the session.
* **Tuning accuracy:** if real students show as *Unknown*, enrol 5–6 samples with varied angles/lighting, or raise `MatchThreshold` slightly (0.55). If look-alikes get confused, lower it (0.45) or raise `AmbiguityMargin`. The *Recognition log* (session menu) shows the distances.
* **Time zone:** times are recorded with the SQL Server's local clock (`SYSDATETIME()`), so keep the web and database servers in the same time zone.

---

## 10. Troubleshooting

| Symptom | Fix |
|---|---|
| Banner "database objects are missing" | Run `01` and `02` scripts against `FaceAttendDb` |
| "Database is currently unreachable" | Check the connection string, that SQL Server is running and TCP/IP is enabled (SQL Express), firewall |
| Sidebar says storage unreachable / "Image storage is unavailable" | Start Azurite (`azurite --skipApiVersionCheck`) or fix `BlobStorage:ConnectionString`. Marking attendance still works; images won't be stored |
| Azurite error "API version … not supported" | Start Azurite with `--skipApiVersionCheck` or update Azurite |
| Camera overlay: "permission denied" | Allow the camera in the address bar; use `https://` or `localhost` |
| Camera overlay: "face library could not be downloaded" | The browser has no internet / CDN blocked → host the files locally (`wwwroot/models/README.txt`) |
| `Invalid face descriptor` errors | Clear the browser cache; make sure the model files are intact |
| Login locked | Wait the lockout period or, as DBA: `UPDATE dbo.Users SET FailedLogins=0, LockoutUntil=NULL WHERE Username='admin'` |
| Forgot admin password | Another admin can reset it under *Users → Edit*. If nobody can log in: set `Seed:ResetAdminPassword` to `true` (and `Seed:AdminPassword` to the new password) for one start-up, run the app, then set it back to `false` |
| `dotnet build` errors | The project could not be compiled by its author's tooling; fix the reported line (usually a missing `using` or a typo) — the code is conventional C# 12 with primary constructors, so make sure you are on **.NET 8 SDK** |
| NuGet restore fails | Check access to `nuget.org` / corporate proxy |

---

## 11. Security & privacy notes

* Face templates and images are **biometric data**. Get consent, restrict database/Blob access, set a retention policy (`CaptureRetentionDays`) and use *Erase face data* when a student leaves (deactivating a student with history also erases their templates automatically). Check your local law (GDPR, DPDP, BIPA, …).
* Blob containers are private; images are served only to signed-in users through `/media/...`.
* Passwords: PBKDF2-HMAC-SHA256, 210 000 iterations, random salt; account lockout; generic login errors; open-redirect protection.
* All state-changing requests need an anti-forgery token (forms and the JSON API via the `RequestVerificationToken` header). Output is HTML-encoded by Razor; CSV/Excel exports neutralise formula injection.
* Production: serve over HTTPS, set `ASPNETCORE_ENVIRONMENT=Production`, change the seed admin password, keep secrets out of `appsettings.json`.

---

## 12. Limitations & ideas

* **No liveness / anti-spoofing.** A printed photo or a phone screen could fool a webcam-only system. Mitigations: a teacher supervises the scan, evidence images are stored, manual review is easy. A natural extension is blink/head-turn challenges in `live.js` or a depth/IR camera.
* Recognition accuracy depends on lighting and camera quality; very large classes work best with the camera at the door and one student at a time.
* Single-instance in-memory gallery cache: if you scale out to several servers, add a shared cache or a version stamp checked per request.
* Ideas: parent e-mail/SMS alerts for low attendance, QR fallback, timetable import, leave-request workflow, multi-campus tenancy, REST API for mobile apps.


<img width="3200" height="2610" alt="FaceAttend-dashboard (1)" src="https://github.com/user-attachments/assets/2d31b6c1-82a1-4149-b32c-e209e2d99601" />

