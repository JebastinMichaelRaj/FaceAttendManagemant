using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.ViewModels;
using Microsoft.Extensions.Options;

namespace FaceAttend.Services;

public interface IEnrollmentService
{
    Task<int> EnrollAsync(int studentId, EnrollRequest request, CancellationToken ct = default);
    Task DeleteTemplateAsync(int studentId, int faceTemplateId);
    Task DeleteAllAsync(int studentId);
}

public sealed class EnrollmentService(
    IStudentRepository students, IFaceRepository faces, IFaceMatchingService matcher, IBlobStorageService blobs,
    IAuditService audit, IOptions<FaceRecognitionOptions> faceOpt, IOptions<BlobStorageOptions> blobOpt,
    ILogger<EnrollmentService> log) : IEnrollmentService
{
    private readonly FaceRecognitionOptions _f = faceOpt.Value;

    public async Task<int> EnrollAsync(int studentId, EnrollRequest req, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId) ?? throw new AppException("Student not found.", ErrorKind.NotFound);
        if (!student.IsActive) throw new AppException("This student is inactive.", ErrorKind.Rule);

        if (req.Samples.Count < _f.EnrollmentSamplesMin)
            throw new AppException($"Capture at least {_f.EnrollmentSamplesMin} face samples (got {req.Samples.Count}).");
        if (req.Samples.Count > _f.EnrollmentSamplesMax)
            throw new AppException($"Too many samples (max {_f.EnrollmentSamplesMax}).");

        foreach (var s in req.Samples)
        {
            matcher.Validate(s.Descriptor);
            if (s.Score is { } sc && sc < _f.MinDetectionScore)
                throw new AppException("One of the samples has a low-quality face detection. Retake with better lighting.");
        }

        // all samples must be the same person
        var first = req.Samples[0].Descriptor;
        foreach (var s in req.Samples.Skip(1))
            if (FaceMatchingService.Distance(first, s.Descriptor) > 0.7)
                throw new AppException("The captured samples look like different people. Make sure only the student is in front of the camera.");

        // the same face must not be registered under another student
        var gallery = await matcher.GetFullGalleryAsync();
        foreach (var g in gallery.Where(g => g.StudentId != studentId))
            foreach (var s in req.Samples)
                if (FaceMatchingService.Distance(s.Descriptor, g.Descriptor) < _f.DuplicateFaceThreshold)
                    throw new AppException($"This face is already enrolled for {g.FullName} ({g.RollNumber}).", ErrorKind.Conflict);

        // store images first - if storage is down we fail before touching the database
        var maxBytes = blobOpt.Value.MaxImageBytes;
        var uploaded = new List<string?>();
        try
        {
            foreach (var s in req.Samples)
            {
                if (string.IsNullOrEmpty(s.Image)) { uploaded.Add(null); continue; }
                var jpeg = ImageUtil.DecodeJpegDataUrl(s.Image, maxBytes);
                uploaded.Add(await blobs.UploadFaceImageAsync(studentId, jpeg, ct));
            }
        }
        catch
        {
            foreach (var b in uploaded) await blobs.DeleteQuietlyAsync(BlobKind.Faces, b);
            throw;
        }

        try
        {
            var old = req.Replace ? await faces.ListByStudentAsync(studentId) : new List<Models.Entities.FaceTemplate>();
            for (var i = 0; i < req.Samples.Count; i++)
                await faces.AddAsync(studentId, req.Samples[i].Descriptor, uploaded[i], req.Samples[i].Score);

            if (req.Replace)
                foreach (var o in old)
                {
                    foreach (var d in await faces.DeleteAsync(o.FaceTemplateId))
                        await blobs.DeleteQuietlyAsync(BlobKind.Faces, d.ImageBlobName);
                }

            var firstImage = uploaded.FirstOrDefault(u => u is not null);
            if (firstImage is not null && (req.Replace || string.IsNullOrEmpty(student.PhotoBlobName)))
                await students.SetPhotoAsync(studentId, firstImage);
        }
        catch
        {
            // database failed: do not leave orphaned images behind
            foreach (var b in uploaded) await blobs.DeleteQuietlyAsync(BlobKind.Faces, b);
            throw;
        }
        finally { matcher.InvalidateGalleries(); }

        await audit.LogAsync("FaceEnrolled", "Student", studentId, $"{req.Samples.Count} samples, replace={req.Replace}");
        log.LogInformation("Enrolled {Count} face samples for student {StudentId}", req.Samples.Count, studentId);
        return req.Samples.Count;
    }

    public async Task DeleteTemplateAsync(int studentId, int faceTemplateId)
    {
        var mine = await faces.ListByStudentAsync(studentId);
        if (mine.All(f => f.FaceTemplateId != faceTemplateId))
            throw new AppException("Face sample not found for this student.", ErrorKind.NotFound);
        var deleted = await faces.DeleteAsync(faceTemplateId);
        foreach (var d in deleted)
            await blobs.DeleteQuietlyAsync(BlobKind.Faces, d.ImageBlobName);
        matcher.InvalidateGalleries();
        await audit.LogAsync("FaceTemplateDeleted", "Student", studentId, $"template {faceTemplateId}");
    }

    public async Task DeleteAllAsync(int studentId)
    {
        var deleted = await faces.DeleteAllForStudentAsync(studentId);
        foreach (var d in deleted) await blobs.DeleteQuietlyAsync(BlobKind.Faces, d.ImageBlobName);
        await students.SetPhotoAsync(studentId, null);
        matcher.InvalidateGalleries();
        await audit.LogAsync("FaceDataErased", "Student", studentId, $"{deleted.Count} templates removed");
    }
}
