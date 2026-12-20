using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace CinecoreMac;

internal static class PlaybackQueueThumbnail
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> CacheOrder = new();
    private static readonly QueueMediaCache MediaInfoCache = new(Path.Combine(PlatformPaths.CinecoreCaches, "queue-media-info-v1.json"));
    private static readonly Dictionary<string, QueueMediaDetails> DetailsCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> DetailsOrder = new();

    private static bool IsMediaFile(string? path, bool allowSlowStorage) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        && !path.Contains("://", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal)
        && (allowSlowStorage || !path.StartsWith(@"\\", StringComparison.Ordinal))
        && !string.Equals(Path.GetExtension(path), ".iso", StringComparison.OrdinalIgnoreCase);
    private static string CacheKey(string path, DateTime modified) => path + "|" + modified.Ticks;

    public static QueueMediaDetails? CachedDetails(string? path, DateTime modified)
    {
        if (path == null) return null;
        lock (DetailsCache) return DetailsCache.GetValueOrDefault(CacheKey(path, modified));
    }

    internal static void FlushMediaInfo() => MediaInfoCache.Flush();

    private static void CacheForView(string path, DateTime modified, QueueMediaDetails details)
    {
        string key = CacheKey(path, modified);
        lock (DetailsCache)
        {
            if (DetailsCache.TryAdd(key, details)) DetailsOrder.Enqueue(key);
            else DetailsCache[key] = details;
            while (DetailsOrder.Count > 16000) DetailsCache.Remove(DetailsOrder.Dequeue());
        }
    }

    internal static bool CanScan(string? path, bool allowSlowStorage = false) => IsMediaFile(path, allowSlowStorage) && (allowSlowStorage || !MacStorage.IsSlowMount(path));

    public static async Task<QueueMediaDetails?> GetDetailsAsync(string? path, DateTime modified, CancellationToken cancel, bool allowSlowStorage = false)
    {
        if (!IsMediaFile(path, allowSlowStorage) || path == null) return null;
        await Task.Delay(1, cancel).ConfigureAwait(false);
        await Gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if ((MacStorage.IsSlowMount(path) && !allowSlowStorage) || QueueMediaCache.ReadFingerprint(path) is not { } stamp) return null;
            if (MediaInfoCache.Get(path, stamp) is { } hit)
            {
                CacheForView(path, modified, hit);
                return hit;
            }
            lock (DetailsCache) DetailsCache.Remove(CacheKey(path, modified));
            if (MacTools.Ffprobe is not { } exe) return null;
            await Task.Delay(160, cancel).ConfigureAwait(false);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-v", "quiet", "-protocol_whitelist", "file,pipe", "-select_streams", "V:0",
                "-show_entries", "format=duration:stream=width,height", "-of", "json", "-i", path }) psi.ArgumentList.Add(arg);
            cancel.ThrowIfCancellationRequested();
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            try { if (OperatingSystem.IsWindows()) proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                string json = await proc.StandardOutput.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
                await proc.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                if (proc.ExitCode != 0 || json.Length == 0) return null;
                using var info = JsonDocument.Parse(json);
                var value = info.RootElement;
                double duration = 0;
                if (value.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var d))
                    double.TryParse(d.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
                int w = 0, h = 0;
                if (value.TryGetProperty("streams", out var vs) && vs.ValueKind == JsonValueKind.Array && vs.GetArrayLength() > 0)
                {
                    var stream = vs[0];
                    if (stream.TryGetProperty("width", out var vw)) vw.TryGetInt32(out w);
                    if (stream.TryGetProperty("height", out var vh)) vh.TryGetInt32(out h);
                }
                if (QueueMediaCache.ReadFingerprint(path) != stamp || !double.IsFinite(duration) ||
                    (duration <= 0 && (w <= 0 || h <= 0))) return null;
                var details = new QueueMediaDetails(duration, w, h);
                MediaInfoCache.Put(path, stamp, details);
                CacheForView(path, modified, details);
                return details;
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                return null;
            }
        }
        finally { Gate.Release(); }
    }

    public static async Task<byte[]?> GetAsync(string? path, DateTime modified, double duration, CancellationToken cancel, bool allowSlowStorage = false)
    {
        if (!IsMediaFile(path, allowSlowStorage) || path == null || MacTools.Ffmpeg is not { } exe) return null;
        await Task.Delay(180, cancel).ConfigureAwait(false);
        await Gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            bool slow = MacStorage.IsSlowMount(path);
            if ((slow && !allowSlowStorage) || QueueMediaCache.ReadFingerprint(path) is not { } stamp) return null;
            string key = path + "|" + stamp.WriteTicks + "|" + stamp.Length;
            int timeoutSeconds = slow ? 10 : 5;
            if (Cache.TryGetValue(key, out var image)) return image;
            double at = duration > 0 ? Math.Min(45, Math.Max(0, duration * .12)) : 2;
            byte[]? bytes = await Extract(exe, path, at, timeoutSeconds, cancel).ConfigureAwait(false);
            if (bytes == null && at > 0 && !cancel.IsCancellationRequested)
                bytes = await Extract(exe, path, 0, timeoutSeconds, cancel).ConfigureAwait(false);
            if (bytes is not null)
            {
                Cache[key] = bytes;
                CacheOrder.Enqueue(key);
                while (CacheOrder.Count > 96) Cache.Remove(CacheOrder.Dequeue());
            }
            return bytes;
        }
        finally { Gate.Release(); }
    }

    private static async Task<byte[]?> Extract(string exe, string path, double at, int timeoutSeconds, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string arg in new[]
        {
            "-v", "quiet", "-nostdin", "-threads", "1", "-filter_threads", "1", "-protocol_whitelist", "file,pipe",
            "-ss", at.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", path,
            "-map", "0:V:0", "-frames:v", "1", "-an", "-sn", "-vf",
            "scale=144:82:force_original_aspect_ratio=decrease,pad=144:82:(ow-iw)/2:(oh-ih)/2",
            "-c:v", "mjpeg", "-threads", "1", "-f", "image2pipe", "pipe:1"
        }) psi.ArgumentList.Add(arg);
        cancel.ThrowIfCancellationRequested();
        using var proc = Process.Start(psi);
        if (proc == null) return null;
        try { if (OperatingSystem.IsWindows()) proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            using var bytes = new MemoryStream();
            await proc.StandardOutput.BaseStream.CopyToAsync(bytes, deadline.Token).ConfigureAwait(false);
            await proc.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            return proc.ExitCode == 0 && bytes.Length is > 0 and < 128_000 ? bytes.ToArray() : null;
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(); } catch { }
            return null;
        }
    }
}
