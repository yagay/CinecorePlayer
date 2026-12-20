namespace CinecoreMac;

internal static class MacTools
{
    public static string? Ffmpeg { get; set; }
    public static string? Ffprobe { get; set; }
}

internal static class MacStorage
{
    public static bool IsSlowMount(string path) => false;
}

internal static class PlatformPaths
{
    public static string CinecoreCaches { get; } = Path.Combine(Path.GetTempPath(), "cinecore-queue-test-" + Guid.NewGuid().ToString("N"));
}
