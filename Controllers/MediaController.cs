using FaceAttend.Services;
using Microsoft.AspNetCore.Mvc;

namespace FaceAttend.Controllers;

/// <summary>Streams private blobs to logged-in users. Containers are never public.</summary>
[Route("media")]
public class MediaController(IBlobStorageService blobs) : AppController
{
    [HttpGet("{kind}/{**blob}")]
    public async Task<IActionResult> Get(string kind, string blob, CancellationToken ct)
    {
        var k = kind switch { "faces" => BlobKind.Faces, "captures" => BlobKind.Captures, _ => (BlobKind?)null };
        if (k is null || string.IsNullOrWhiteSpace(blob) || blob.Contains("..")) return NotFound();
        try
        {
            var res = await blobs.OpenReadAsync(k.Value, blob, ct);
            if (res is null) return NotFound();
            Response.Headers.CacheControl = "private, max-age=86400";
            return File(res.Value.Content, res.Value.ContentType);
        }
        catch (StorageUnavailableException) { return StatusCode(503); }
    }
}
