using System.Globalization;
using FaceAttend.Data.Repositories;

namespace FaceAttend.Services;

public interface ISettingsService
{
    Task<double> GetDoubleAsync(string key, double fallback);
    Task<int> GetIntAsync(string key, int fallback);
    Task<string> GetStringAsync(string key, string fallback);
    Task SetAsync(string key, string value);
    Task<List<Models.Entities.SettingItem>> ListAsync();
}

/// <summary>Reads the Settings table (stored procedures) with a 30-second cache.</summary>
public sealed class SettingsService(ISettingRepository repo) : ISettingsService
{
    private Dictionary<string, string>? _cache;
    private DateTime _loadedAt;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private async Task<Dictionary<string, string>> LoadAsync()
    {
        if (_cache is not null && DateTime.UtcNow - _loadedAt < TimeSpan.FromSeconds(30)) return _cache;
        await _gate.WaitAsync();
        try
        {
            if (_cache is not null && DateTime.UtcNow - _loadedAt < TimeSpan.FromSeconds(30)) return _cache;
            var items = await repo.ListAsync();
            _cache = items.ToDictionary(i => i.SettingKey, i => i.SettingValue, StringComparer.OrdinalIgnoreCase);
            _loadedAt = DateTime.UtcNow;
            return _cache;
        }
        finally { _gate.Release(); }
    }

    public async Task<string> GetStringAsync(string key, string fallback) =>
        (await LoadAsync()).TryGetValue(key, out var v) ? v : fallback;

    public async Task<double> GetDoubleAsync(string key, double fallback) =>
        double.TryParse(await GetStringAsync(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

    public async Task<int> GetIntAsync(string key, int fallback) =>
        int.TryParse(await GetStringAsync(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : fallback;

    public async Task SetAsync(string key, string value)
    {
        await repo.SetAsync(key, value);
        _cache = null;
    }

    public Task<List<Models.Entities.SettingItem>> ListAsync() => repo.ListAsync();
}
