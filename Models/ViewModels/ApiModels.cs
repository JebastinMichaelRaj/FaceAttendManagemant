namespace FaceAttend.Models.ViewModels;

public sealed class FaceSample
{
    /// <summary>128 floats from face-api.js</summary>
    public float[] Descriptor { get; set; } = [];
    /// <summary>data:image/jpeg;base64,... cropped/resized by the browser</summary>
    public string? Image { get; set; }
    /// <summary>Detector confidence 0..1</summary>
    public double? Score { get; set; }
}

public sealed class EnrollRequest
{
    public List<FaceSample> Samples { get; set; } = [];
    /// <summary>true = delete the student's existing templates after the new ones are stored</summary>
    public bool Replace { get; set; }
}

public sealed class RecognizeRequest
{
    public int SessionId { get; set; }
    public List<float[]> Descriptors { get; set; } = [];
    /// <summary>Whole camera frame as data URL (stored in Blob Storage as evidence for newly marked students)</summary>
    public string? Frame { get; set; }
}

public sealed class FaceResult
{
    public int Index { get; set; }
    /// <summary>Marked | AlreadyMarked | Unknown | Ambiguous | NotEnrolled | SessionClosed | Invalid</summary>
    public string Outcome { get; set; } = "";
    public int? StudentId { get; set; }
    public string? Name { get; set; }
    public string? RollNumber { get; set; }
    public string? Status { get; set; }
    public double? Confidence { get; set; }
    public string? Message { get; set; }
}

public sealed class RecognizeResponse
{
    public List<FaceResult> Faces { get; set; } = [];
    public bool CaptureStored { get; set; } = true;
    public string? Warning { get; set; }
    public int PresentCount { get; set; }
    public int EnrolledCount { get; set; }
}

public sealed class ApiError
{
    public string Error { get; set; } = "";
    public string Kind { get; set; } = "";
}
