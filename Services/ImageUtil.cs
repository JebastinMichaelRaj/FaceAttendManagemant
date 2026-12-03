namespace FaceAttend.Services;

public static class ImageUtil
{
    /// <summary>Decodes a "data:image/jpeg;base64,..." URL and verifies it is really a JPEG within the size limit.</summary>
    public static byte[] DecodeJpegDataUrl(string dataUrl, int maxBytes)
    {
        var comma = dataUrl.IndexOf(',');
        if (!dataUrl.StartsWith("data:image/jpeg", StringComparison.OrdinalIgnoreCase) || comma < 0)
            throw new AppException("Images must be JPEG data URLs.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]); }
        catch (FormatException) { throw new AppException("The image data is corrupted."); }
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) throw new AppException("The image is not a valid JPEG.");
        if (bytes.Length > maxBytes) throw new AppException($"The image is too large (max {maxBytes / 1024} KB).");
        return bytes;
    }
}
