using System.Net.Http;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Core;
using FaceAttend.Configuration;
using Microsoft.Extensions.Options;

namespace FaceAttend.Services;

public enum BlobKind { Faces, Captures }

public interface IBlobStorageService
{
    Task<string> UploadFaceImageAsync(int studentId, byte[] jpeg, CancellationToken ct = default);
    Task<string> UploadCaptureAsync(int sessionId, byte[] jpeg, CancellationToken ct = default);
    Task<(Stream Content, string ContentType)?> OpenReadAsync(BlobKind kind, string blobName, CancellationToken ct = default);
    Task DeleteQuietlyAsync(BlobKind kind, string? blobName);
    Task<int> DeleteCapturesOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct = default);
    Task EnsureContainersAsync(CancellationToken ct = default);
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
}

/// <summary>
/// Azure Blob Storage (or the Azurite emulator). Containers are PRIVATE; images are streamed to the browser
/// through /media after the user is authenticated. Any storage failure is converted into StorageUnavailableException.
/// </summary>
public sealed class BlobStorageService : IBlobStorageService
{
    private readonly BlobServiceClient _service;
    private readonly BlobStorageOptions _opt;
    private readonly ILogger<BlobStorageService> _log;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialised;

    public BlobStorageService(IOptions<BlobStorageOptions> options, ILogger<BlobStorageService> log)
    {
        _opt = options.Value;
        _log = log;
        var clientOptions = new BlobClientOptions
        {
            Retry = { MaxRetries = 2, Mode = RetryMode.Exponential, Delay = TimeSpan.FromMilliseconds(400), NetworkTimeout = TimeSpan.FromSeconds(10) }
        };
        _service = new BlobServiceClient(_opt.ConnectionString, clientOptions);
    }

    private BlobContainerClient Container(BlobKind kind) =>
        _service.GetBlobContainerClient(kind == BlobKind.Faces ? _opt.StudentFacesContainer : _opt.CapturesContainer);

    public async Task EnsureContainersAsync(CancellationToken ct = default)
    {
        if (_initialised) return;
        await _initGate.WaitAsync(ct);
        try
        {
            if (_initialised) return;
            await Guard(async () =>
            {
                await Container(BlobKind.Faces).CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
                await Container(BlobKind.Captures).CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
                return 0;
            });
            _initialised = true;
        }
        finally { _initGate.Release(); }
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try { await EnsureContainersAsync(ct); return true; }
        catch (AppException) { return false; }
    }

    public Task<string> UploadFaceImageAsync(int studentId, byte[] jpeg, CancellationToken ct = default) =>
        UploadAsync(BlobKind.Faces, $"students/{studentId}/{Guid.NewGuid():N}.jpg", jpeg, ct);

    public Task<string> UploadCaptureAsync(int sessionId, byte[] jpeg, CancellationToken ct = default)
    {
        var d = DateTime.UtcNow;
        return UploadAsync(BlobKind.Captures, $"{d:yyyy/MM/dd}/s{sessionId}-{Guid.NewGuid():N}.jpg", jpeg, ct);
    }

    private async Task<string> UploadAsync(BlobKind kind, string name, byte[] data, CancellationToken ct)
    {
        await EnsureContainersAsync(ct);
        await Guard(async () =>
        {
            var blob = Container(kind).GetBlobClient(name);
            await blob.UploadAsync(new BinaryData(data), new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "image/jpeg", CacheControl = "private, max-age=86400" }
            }, ct);
            return 0;
        });
        return name;
    }

    public async Task<(Stream Content, string ContentType)?> OpenReadAsync(BlobKind kind, string blobName, CancellationToken ct = default)
    {
        await EnsureContainersAsync(ct);
        try
        {
            var blob = Container(kind).GetBlobClient(blobName);
            var res = await blob.DownloadStreamingAsync(cancellationToken: ct);
            return (res.Value.Content, res.Value.Details.ContentType ?? "image/jpeg");
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { return null; }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            throw Wrap(ex);
        }
    }

    public async Task DeleteQuietlyAsync(BlobKind kind, string? blobName)
    {
        if (string.IsNullOrEmpty(blobName)) return;
        try { await Container(kind).GetBlobClient(blobName).DeleteIfExistsAsync(); }
        catch (Exception ex) { _log.LogWarning(ex, "Could not delete blob {Blob}", blobName); }
    }

    public async Task<int> DeleteCapturesOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await EnsureContainersAsync(ct);
        var deleted = 0;
        await Guard(async () =>
        {
            var container = Container(BlobKind.Captures);
            await foreach (var item in container.GetBlobsAsync(cancellationToken: ct))
            {
                if (item.Properties.CreatedOn is { } created && created < cutoff)
                {
                    await container.DeleteBlobIfExistsAsync(item.Name, cancellationToken: ct);
                    deleted++;
                }
            }
            return 0;
        });
        return deleted;
    }

    // ---------------------------------------------------------------- errors
    private static bool IsStorageFailure(Exception ex) =>
        ex is RequestFailedException or AggregateException or HttpRequestException or IOException or TaskCanceledException or TimeoutException;

    private StorageUnavailableException Wrap(Exception ex)
    {
        _log.LogError(ex, "Blob storage operation failed");
        return new StorageUnavailableException(
            "Image storage is unavailable. Start Azurite (or check the BlobStorage connection string) and try again.", ex);
    }

    private async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception ex) when (IsStorageFailure(ex)) { throw Wrap(ex); }
    }
}
