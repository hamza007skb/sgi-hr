using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Hrms.Mobile.Services;

/// <summary>
/// The last answer to each GET, in memory and on disk, so a screen can show what it showed last time
/// the moment it opens (even straight after a cold start) and refresh behind it, instead of a spinner
/// on every visit. Kept per server and person; wiped on signing out or in as someone else.
/// </summary>
public sealed class ApiCache
{
    private sealed record Entry(string Json, DateTime FetchedUtc);

    private readonly ConcurrentDictionary<string, Entry> _memory = new();
    /// <summary>A change was saved (leave applied, a punch…): everything fetched before it is out of date.</summary>
    private DateTime _staleBeforeUtc = DateTime.MinValue;

    private static string Folder => Path.Combine(FileSystem.CacheDirectory, "api");

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + ".json");

    /// <summary>The cached answer and how old it is; an answer from before the last saved change counts as old.</summary>
    public async Task<(string Json, TimeSpan Age)?> GetAsync(string key)
    {
        if (!_memory.TryGetValue(key, out var entry))
        {
            var file = FileFor(key);
            try
            {
                if (!File.Exists(file)) return null;
                entry = new Entry(await File.ReadAllTextAsync(file), File.GetLastWriteTimeUtc(file));
                _memory.TryAdd(key, entry);
            }
            catch (IOException) { return null; }
        }
        var age = entry.FetchedUtc < _staleBeforeUtc ? TimeSpan.MaxValue : DateTime.UtcNow - entry.FetchedUtc;
        return (entry.Json, age);
    }

    public void Put(string key, string json)
    {
        _memory[key] = new Entry(json, DateTime.UtcNow);
        // Written in the background: the disk copy only matters for the next cold start.
        _ = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(Folder);
                await File.WriteAllTextAsync(FileFor(key), json);
            }
            catch (IOException) { }
        });
    }

    public void MarkAllStale() => _staleBeforeUtc = DateTime.UtcNow;

    public void Clear()
    {
        _memory.Clear();
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); }
        catch (IOException) { }
    }
}
