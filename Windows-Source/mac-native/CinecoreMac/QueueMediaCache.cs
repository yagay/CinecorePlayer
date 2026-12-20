using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CinecoreMac;

internal sealed record QueueMediaDetails(double Duration, int Width, int Height);
internal readonly record struct QueueFileFingerprint(long WriteTicks, long Length);

internal sealed class QueueMediaCache
{
    private sealed record Entry(QueueFileFingerprint Stamp, QueueMediaDetails Details, long LastSeen);
    private const int Limit = 16000;
    private readonly string _file;
    private readonly object _gate = new();
    private Dictionary<string, Entry>? _entries;
    private int _dirty;

    internal QueueMediaCache(string file) => _file = file;

    internal static QueueFileFingerprint? ReadFingerprint(string path)
    {
        try
        {
            var f = new FileInfo(path);
            return f.Exists ? new QueueFileFingerprint(f.LastWriteTimeUtc.Ticks, f.Length) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    }

    private Dictionary<string, Entry> Entries
    {
        get
        {
            if (_entries != null) return _entries;
            _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var file = new FileInfo(_file);
                if (file.Exists && file.Length <= 16 * 1024 * 1024 &&
                    JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_file)) is { } restored)
                    foreach (var (path, entry) in restored.OrderByDescending(p => p.Value?.LastSeen ?? 0).Take(Limit))
                        if (entry?.Details is { } d && Valid(d)) _entries[path] = entry;
            }
            catch (JsonException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return _entries;
        }
    }

    private static bool Valid(QueueMediaDetails d) => double.IsFinite(d.Duration) && (d.Duration > 0 || (d.Width > 0 && d.Height > 0));

    internal QueueMediaDetails? Get(string path, QueueFileFingerprint stamp)
    {
        lock (_gate)
            return Entries.TryGetValue(path, out var entry) && entry.Stamp == stamp ? entry.Details : null;
    }

    internal void Put(string path, QueueFileFingerprint stamp, QueueMediaDetails details)
    {
        if (!Valid(details)) return;
        lock (_gate)
        {
            Entries[path] = new Entry(stamp, details, DateTime.UtcNow.Ticks);
            _dirty++;
            if (_dirty >= 8) FlushLocked();
        }
    }

    internal void Flush()
    {
        lock (_gate) FlushLocked();
    }

    private void FlushLocked()
    {
        if (_dirty == 0 || _entries == null) return;
        string stage = _file + "." + Environment.ProcessId + ".tmp";
        try
        {
            if (_entries.Count > Limit)
                foreach (var path in _entries.OrderByDescending(p => p.Value.LastSeen).Skip(Limit).Select(p => p.Key).ToArray())
                    _entries.Remove(path);
            var parent = Path.GetDirectoryName(_file);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            using (var output = File.Create(stage)) JsonSerializer.Serialize(output, _entries);
            File.Move(stage, _file, overwrite: true);
            _dirty = 0;
        }
        catch (IOException) { try { File.Delete(stage); } catch { } }
        catch (UnauthorizedAccessException) { try { File.Delete(stage); } catch { } }
    }
}
