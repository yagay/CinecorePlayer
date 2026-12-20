using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace CinecoreMac;

internal static class LibraryMediaScanner
{
    private static readonly object Gate = new();
    private static bool _running, _repeat, _forceRepeat;
    internal sealed record Snapshot(bool Running, int Checked, int Read, int Total, string? Note);
    private static volatile Snapshot _state = new(false, 0, 0, 0, null);
    internal static event Action? Changed;
    internal static bool Enabled => MacSettings.Get("libraryVideoAutoScan", OperatingSystem.IsWindows());
    internal static bool IncludeNetworkFolders => MacSettings.Get("libraryVideoScanNetwork", false);
    internal static Snapshot Status => _state;

    internal static void Start(bool force = false, bool indexChanged = false)
    {
        if (!force && !Enabled) return;
        lock (Gate)
        {
            if (_running)
            {
                if (indexChanged || force) _repeat = true;
                if (force) _forceRepeat = true;
                return;
            }
            _running = true;
        }
        Publish(new Snapshot(true, 0, 0, 0, null));
        _ = Task.Run(() => RunAsync(force));
    }

    private static async Task RunAsync(bool force)
    {
        int checkedCount = 0, read = 0, total = 0;
        string? note = null;
        try
        {
            if (MacTools.Ffprobe == null) { note = "FFprobe non disponibile"; return; }
            var paths = LibraryStore.LocalVideoPathsForMediaScan();
            total = paths.Length;
            if (total == 0) { note = "Nessun video indicizzato nella libreria locale"; return; }
            foreach (var path in paths)
            {
                if (!Enabled && !force) { note = "Scansione sospesa"; break; }
                try
                {
                    if (PlaybackQueueThumbnail.CanScan(path, IncludeNetworkFolders))
                    {
                        DateTime modified = File.GetLastWriteTimeUtc(path);
                        if (await PlaybackQueueThumbnail.GetDetailsAsync(path, modified, default, IncludeNetworkFolders).ConfigureAwait(false) != null)
                            read++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                { Console.Error.WriteLine("[library media scan] item not read: " + ex.GetType().Name); }
                checkedCount++;
                if (checkedCount % 12 == 0) Publish(new Snapshot(true, checkedCount, read, total, null));
            }
        }
        catch (Exception ex)
        {
            note = "Scansione interrotta";
            Console.Error.WriteLine("[library media scan] " + ex.GetType().Name);
        }
        finally
        {
            PlaybackQueueThumbnail.FlushMediaInfo();
            Console.Error.WriteLine($"[library media scan] inspected={checkedCount} readable={read} indexed={total}");
            Publish(new Snapshot(false, checkedCount, read, total, note));
            bool repeat, forceRepeat;
            lock (Gate)
            {
                _running = false;
                repeat = _repeat; forceRepeat = _forceRepeat;
                _repeat = _forceRepeat = false;
            }
            if (repeat) Start(force: forceRepeat);
        }
    }

    private static void Publish(Snapshot s)
    {
        _state = s;
        Dispatcher.UIThread.Post(() => Changed?.Invoke(), DispatcherPriority.Background);
    }
}
