using System.Collections.Concurrent;
using FaceAttend.Configuration;
using FaceAttend.Data.Repositories;
using FaceAttend.Models.Entities;
using Microsoft.Extensions.Options;

namespace FaceAttend.Services;

public enum MatchKind { Matched, Unknown, Ambiguous }

public sealed record MatchResult(MatchKind Kind, GalleryEntry? Student, double Distance, double SecondDistance);

public interface IFaceMatchingService
{
    /// <summary>Compares a descriptor to a gallery (all templates of all students) and decides who it is.</summary>
    MatchResult Match(float[] probe, IReadOnlyList<GalleryEntry> gallery, double threshold, double margin);
    /// <summary>Throws AppException when the descriptor is malformed (wrong length, NaN, all zeros).</summary>
    void Validate(float[] descriptor);
    Task<IReadOnlyList<GalleryEntry>> GetCourseGalleryAsync(int courseId);
    Task<IReadOnlyList<GalleryEntry>> GetFullGalleryAsync();
    void InvalidateGalleries();
}

/// <summary>
/// Server-side 1:N matching. The browser (face-api.js) turns a face into a 128-dimension descriptor; here we
/// compute the Euclidean distance to every stored descriptor. The best distinct student wins if the distance is
/// under the threshold AND clearly better than the runner-up (ambiguity margin).
/// Galleries are cached in memory per course and flushed whenever faces or enrolments change.
/// </summary>
public sealed class FaceMatchingService : IFaceMatchingService
{
    private readonly IFaceRepository _faces;
    private readonly FaceRecognitionOptions _opt;
    private readonly ConcurrentDictionary<int, Lazy<Task<IReadOnlyList<GalleryEntry>>>> _courseCache = new();
    private readonly object _lock = new();
    private Lazy<Task<IReadOnlyList<GalleryEntry>>> _full;

    public FaceMatchingService(IFaceRepository faces, IOptions<FaceRecognitionOptions> options)
    {
        _faces = faces;
        _opt = options.Value;
        _full = NewFull();
    }

    private Lazy<Task<IReadOnlyList<GalleryEntry>>> NewFull() =>
        new(async () => (IReadOnlyList<GalleryEntry>)await _faces.GetGalleryAllAsync(), LazyThreadSafetyMode.ExecutionAndPublication);

    public void Validate(float[] d)
    {
        if (d.Length != _opt.DescriptorLength)
            throw new AppException($"Invalid face descriptor (expected {_opt.DescriptorLength} values, got {d.Length}).");
        var sum = 0.0;
        foreach (var v in d)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new AppException("Invalid face descriptor (non-numeric values).");
            sum += v * v;
        }
        if (sum < 1e-6) throw new AppException("Invalid face descriptor (empty).");
    }

    public static double Distance(float[] a, float[] b)
    {
        var s = 0.0;
        for (var i = 0; i < a.Length; i++) { var x = a[i] - b[i]; s += x * x; }
        return Math.Sqrt(s);
    }

    public MatchResult Match(float[] probe, IReadOnlyList<GalleryEntry> gallery, double threshold, double margin)
    {
        // best distance per student (a student may own several templates)
        var best = new Dictionary<int, (double Dist, GalleryEntry Entry)>();
        foreach (var g in gallery)
        {
            if (g.Descriptor.Length != probe.Length) continue;
            var d = Distance(probe, g.Descriptor);
            if (!best.TryGetValue(g.StudentId, out var cur) || d < cur.Dist) best[g.StudentId] = (d, g);
        }
        if (best.Count == 0) return new MatchResult(MatchKind.Unknown, null, double.MaxValue, double.MaxValue);

        var ordered = best.Values.OrderBy(v => v.Dist).ToList();
        var first = ordered[0];
        var second = ordered.Count > 1 ? ordered[1].Dist : double.MaxValue;

        if (first.Dist > threshold) return new MatchResult(MatchKind.Unknown, null, first.Dist, second);
        if (second - first.Dist < margin) return new MatchResult(MatchKind.Ambiguous, first.Entry, first.Dist, second);
        return new MatchResult(MatchKind.Matched, first.Entry, first.Dist, second);
    }

    public Task<IReadOnlyList<GalleryEntry>> GetCourseGalleryAsync(int courseId) =>
        _courseCache.GetOrAdd(courseId, id => new Lazy<Task<IReadOnlyList<GalleryEntry>>>(async () =>
        {
            try { return (IReadOnlyList<GalleryEntry>)await _faces.GetGalleryForCourseAsync(id); }
            catch { _courseCache.TryRemove(id, out _); throw; }   // never cache a failure
        })).Value;

    public async Task<IReadOnlyList<GalleryEntry>> GetFullGalleryAsync()
    {
        Lazy<Task<IReadOnlyList<GalleryEntry>>> current;
        lock (_lock) current = _full;
        try { return await current.Value; }
        catch
        {
            lock (_lock) { if (ReferenceEquals(_full, current)) _full = NewFull(); }
            throw;
        }
    }

    public void InvalidateGalleries()
    {
        _courseCache.Clear();
        lock (_lock) _full = NewFull();
    }
}
