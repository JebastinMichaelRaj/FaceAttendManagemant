namespace FaceAttend.Configuration;

public sealed class BlobStorageOptions
{
    public const string Section = "BlobStorage";
    public string ConnectionString { get; set; } = "UseDevelopmentStorage=true";
    public string StudentFacesContainer { get; set; } = "student-faces";
    public string CapturesContainer { get; set; } = "attendance-captures";
    /// <summary>Capture images older than this are deleted by the retention worker (keeps the free tier small). 0 = keep forever.</summary>
    public int CaptureRetentionDays { get; set; } = 90;
    public int MaxImageBytes { get; set; } = 1_500_000;
}

public sealed class FaceRecognitionOptions
{
    public const string Section = "FaceRecognition";
    public int DescriptorLength { get; set; } = 128;
    public int EnrollmentSamplesMin { get; set; } = 3;
    public int EnrollmentSamplesMax { get; set; } = 8;
    public int MaxFacesPerFrame { get; set; } = 10;
    /// <summary>A new enrolment sample closer than this to ANOTHER student's template is rejected as a duplicate identity.</summary>
    public double DuplicateFaceThreshold { get; set; } = 0.45;
    public double MinDetectionScore { get; set; } = 0.7;
}

public sealed class SecurityOptions
{
    public const string Section = "Security";
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int SessionTimeoutMinutes { get; set; } = 120;
}

public sealed class SeedOptions
{
    public const string Section = "Seed";
    public string AdminUsername { get; set; } = "admin";
    public string AdminPassword { get; set; } = "Admin@12345";
    public string AdminFullName { get; set; } = "System Administrator";
    /// <summary>Emergency recovery: set to true for ONE start-up to reset the seed admin's password (and unlock it), then set it back to false.</summary>
    public bool ResetAdminPassword { get; set; }
}
