using System.Text.Json;
using DreamPlayer.Core;

namespace DreamPlayer.Services;

internal static class MusicIndexer
{
    internal readonly record struct Stamp(long Size, long WriteTime, bool Indexed);
    internal readonly record struct Result(bool Success, bool Changed);

    public static Result Index(string directory, IReadOnlyList<Track> pool)
    {
        var cachePath = Path.Combine(App.CacheDir, "windows-index-v2.json");
        var previous = ReadCache(cachePath);
        var known = new HashSet<string>(pool
            .Where(t => !t.Invalid && !string.IsNullOrEmpty(t.Path))
            .Select(t => t.Path!), StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();
        var stamps = new Dictionary<string, Stamp>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint };

        try
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", options))
            {
                var path = file.FullName;
                var indexed = known.Contains(path);
                var stamp = new Stamp(file.Length, file.LastWriteTimeUtc.Ticks, indexed);
                if (previous.TryGetValue(path, out var old) && old == stamp)
                    continue;
                candidates.Add(path);
                stamps[path] = stamp;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CoreLog.Error("idx", e.Message);
            return new(false, false);
        }

        if (candidates.Count == 0)
            return new(true, false);

        var written = CoreApi.Library.AddTracks(candidates);
        if (written is null)
            return new(false, false);

        bool allWritten = written == (ulong)candidates.Count;
        HashSet<string>? indexedAfterWrite = null;
        if (!allWritten && CoreApi.Library.Tracks() is { } tracks)
            indexedAfterWrite = tracks.Where(t => !t.Invalid && t.Path is not null)
                .Select(t => t.Path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, stamp) in stamps)
        {
            if (allWritten || indexedAfterWrite is not null)
                previous[path] = stamp with { Indexed = allWritten || indexedAfterWrite!.Contains(path) };
        }
        try
        {
            Directory.CreateDirectory(App.CacheDir);
            var temp = cachePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(previous));
            File.Move(temp, cachePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CoreLog.Warn("idx", e.Message);
        }
        return new(true, written > 0);
    }

    private static Dictionary<string, Stamp> ReadCache(string cachePath)
    {
        var stamps = new Dictionary<string, Stamp>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(cachePath) &&
                JsonSerializer.Deserialize<Dictionary<string, Stamp>>(File.ReadAllText(cachePath)) is { } saved)
                foreach (var (path, stamp) in saved)
                    stamps[path] = stamp;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            CoreLog.Warn("idx", e.Message);
        }
        return stamps;
    }
}
