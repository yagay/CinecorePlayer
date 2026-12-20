using CinecoreMac;

internal static class MediaCacheTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "cinecore-cache-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var store = Path.Combine(root, "info-v1.json");
            var media = Path.Combine(root, "movie.mp4");
            File.WriteAllText(media, "first");
            var fingerprint = QueueMediaCache.ReadFingerprint(media)!.Value;
            var c = new QueueMediaCache(store);
            c.Put(media, fingerprint, new QueueMediaDetails(123.5, 1920, 1080));
            c.Flush();
            var afterRestart = new QueueMediaCache(store);
            if (afterRestart.Get(media, fingerprint) != new QueueMediaDetails(123.5, 1920, 1080)) throw new Exception("Persistent cache did not survive reopen");
            File.AppendAllText(media, " changed");
            File.SetLastWriteTimeUtc(media, new DateTime(fingerprint.WriteTicks, DateTimeKind.Utc));
            if (afterRestart.Get(media, QueueMediaCache.ReadFingerprint(media)!.Value) != null) throw new Exception("File size change served stale metadata");
            File.WriteAllText(store, "{invalid");
            if (new QueueMediaCache(store).Get(media, fingerprint) != null) throw new Exception("Corrupt cache not ignored");
            Console.WriteLine("Persistent media metadata, changed-file invalidation and corrupt-cache recovery passed.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
