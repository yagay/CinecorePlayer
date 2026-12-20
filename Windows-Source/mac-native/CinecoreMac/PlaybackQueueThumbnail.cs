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
    internal sealed record Details(double Duration, int Width, int Height);
    private static readonly Dictionary<string, Details> DetailsCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> DetailsOrder = new();

    private static bool IsLocalVideo(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\", StringComparison.Ordinal) && !string.Equals(Path.GetExtension(path), ".iso", StringComparison.OrdinalIgnoreCase);
    private static string CacheKey(string path, DateTime modified) => path + "|" + modified.Ticks;

    public static Details? CachedDetails(string? path, DateTime modified)
    {
        if (path == null) return null;
        lock (DetailsCache) return DetailsCache.GetValueOrDefault(CacheKey(path, modified));
    }

    public static async Task<Details?> GetDetailsAsync(string? path, DateTime modified, CancellationToken cancel)
    {
        if (!IsLocalVideo(path) || path == null || MacTools.Ffprobe is not { } exe) return null;
        if (CachedDetails(path, modified) is { } available) return available;
        await Task.Delay(150, cancel).ConfigureAwait(false);
        await Gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (CachedDetails(path, modified) is { } hit) return hit;
            if (MacStorage.IsSlowMount(path) || !File.Exists(path)) return null;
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
                var details = new Details(duration, w, h);
                var key = CacheKey(path, modified);
                lock (DetailsCache)
                {
                    DetailsCache[key] = details;
                    DetailsOrder.Enqueue(key);
                    while (DetailsOrder.Count > 512) DetailsCache.Remove(DetailsOrder.Dequeue());
                }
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

    public static async Task<byte[]?> GetAsync(string? path, DateTime modified, double duration, CancellationToken cancel)
    {
        if (!IsLocalVideo(path) || path == null || MacTools.Ffmpeg is not { } exe) return null;
        await Task.Delay(180, cancel).ConfigureAwait(false);
        await Gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (MacStorage.IsSlowMount(path) || !File.Exists(path)) return null;
            string key = CacheKey(path, modified);
            if (Cache.TryGetValue(key, out var image)) return image;
            double at = duration > 0 ? Math.Min(45, Math.Max(0, duration * .12)) : 2;
            byte[]? bytes = await Extract(exe, path, at, cancel).ConfigureAwait(false);
            if (bytes == null && at > 0 && !cancel.IsCancellationRequested)
                bytes = await Extract(exe, path, 0, cancel).ConfigureAwait(false);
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

    private static async Task<byte[]?> Extract(string exe, string path, double at, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string arg in new[]
        {
            "-v", "quiet", "-nostdin", "-threads", "1", "-filter_threads", "1", "-protocol_whitelist", "file,pipe",
            "-ss", at.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", path,
            "-map", "0:v:0", "-frames:v", "1", "-an", "-sn", "-vf",
            "scale=144:82:force_original_aspect_ratio=decrease,pad=144:82:(ow-iw)/2:(oh-ih)/2",
            "-c:v", "mjpeg", "-threads", "1", "-f", "image2pipe", "pipe:1"
        }) psi.ArgumentList.Add(arg);
        cancel.ThrowIfCancellationRequested();
        using var proc = Process.Start(psi);
        if (proc == null) return null;
        try { if (OperatingSystem.IsWindows()) proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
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
