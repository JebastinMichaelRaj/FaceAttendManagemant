using FaceAttend.Models.Entities;
using Microsoft.Data.SqlClient;
using static FaceAttend.Data.DbHelper;

namespace FaceAttend.Data.Repositories;

public interface IFaceRepository
{
    Task<int> AddAsync(int studentId, float[] descriptor, string? imageBlobName, double? quality);
    Task<List<FaceTemplate>> ListByStudentAsync(int studentId);
    Task<List<FaceTemplate>> DeleteAsync(int faceTemplateId);
    Task<List<FaceTemplate>> DeleteAllForStudentAsync(int studentId);
    Task<List<GalleryEntry>> GetGalleryForCourseAsync(int courseId);
    Task<List<GalleryEntry>> GetGalleryAllAsync();
}

public sealed class FaceRepository(IDbHelper db) : IFaceRepository
{
    private static FaceTemplate MapTemplate(SqlDataReader r) => new()
    {
        FaceTemplateId = r.I("FaceTemplateId"), StudentId = r.I("StudentId"), ImageBlobName = r.SN("ImageBlobName"),
        Quality = r.DN("Quality"), CreatedAt = r.DT("CreatedAt")
    };
    private static GalleryEntry MapGallery(SqlDataReader r) =>
        new(r.I("StudentId"), r.S("RollNumber"), r.S("FullName"), FromBytes(r.Bin("Descriptor")));

    public static byte[] ToBytes(float[] d)
    {
        var bytes = new byte[d.Length * sizeof(float)];
        Buffer.BlockCopy(d, 0, bytes, 0, bytes.Length);
        return bytes;
    }
    public static float[] FromBytes(byte[] b)
    {
        var d = new float[b.Length / sizeof(float)];
        Buffer.BlockCopy(b, 0, d, 0, d.Length * sizeof(float));
        return d;
    }

    public async Task<int> AddAsync(int studentId, float[] descriptor, string? imageBlobName, double? quality) =>
        await db.ScalarAsync<int>("dbo.usp_Face_Add", P("StudentId", studentId), Binary("Descriptor", ToBytes(descriptor)),
            P("ImageBlobName", imageBlobName), P("Quality", quality));
    public Task<List<FaceTemplate>> ListByStudentAsync(int studentId) => db.QueryAsync("dbo.usp_Face_ListByStudent", MapTemplate, P("StudentId", studentId));
    public Task<List<FaceTemplate>> DeleteAsync(int id) => db.QueryAsync("dbo.usp_Face_Delete", MapTemplate, P("FaceTemplateId", id));
    public Task<List<FaceTemplate>> DeleteAllForStudentAsync(int studentId) => db.QueryAsync("dbo.usp_Face_DeleteAllForStudent", MapTemplate, P("StudentId", studentId));
    public Task<List<GalleryEntry>> GetGalleryForCourseAsync(int courseId) => db.QueryAsync("dbo.usp_Face_GetGalleryForCourse", MapGallery, P("CourseId", courseId));
    public Task<List<GalleryEntry>> GetGalleryAllAsync() => db.QueryAsync("dbo.usp_Face_GetGalleryAll", MapGallery);
}
