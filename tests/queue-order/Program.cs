using CinecoreMac;
var a = new[] {
    (Title: "Beta", Bytes: 5L, Date: 2025L),
    (Title: "alpha", Bytes: 20L, Date: 2024L),
    (Title: "Zeta", Bytes: 0L, Date: 0L),
    (Title: "Gamma", Bytes: 5L, Date: 2023L),
};
void Check(string mode, bool descending, string expected)
{
    var actual = string.Join(",", PlaybackQueueOrder.Sort(a, mode, descending, i => i.Title, (i, m) => m == "date" ? i.Date : i.Bytes).Select(i => i.Title));
    if (actual != expected) throw new Exception($"{mode}/{descending}: {actual} != {expected}");
}
Check("original", false,"Beta,alpha,Zeta,Gamma");
Check("original", true,"Gamma,Zeta,alpha,Beta");
Check("title",false,"alpha,Beta,Gamma,Zeta");
Check("title",true,"Zeta,Gamma,Beta,alpha");
Check("size",false,"Beta,Gamma,alpha,Zeta");
Check("size",true,"alpha,Beta,Gamma,Zeta");
Check("date",false,"Gamma,alpha,Beta,Zeta");
Check("date",true,"Beta,alpha,Gamma,Zeta");
Console.WriteLine("Playback queue sort order, tie stability and unknown-last passed.");

MediaCacheTests.Run();

if (args.Length == 3)
{
    MacTools.Ffmpeg = args[0];
    MacTools.Ffprobe = args[1];
    var stamp = File.GetLastWriteTimeUtc(args[2]);
    var details = await PlaybackQueueThumbnail.GetDetailsAsync(args[2], stamp, CancellationToken.None);
    if (details is not { Width: 320, Height: 180 } || Math.Abs(details.Duration - 4) > .1)
        throw new Exception($"Media details incorrect: {details}");
    var jpg = await PlaybackQueueThumbnail.GetAsync(args[2], stamp, details.Duration, CancellationToken.None);
    if (jpg is not { Length: > 100 } || jpg[0] != 0xff || jpg[1] != 0xd8)
        throw new Exception("Missing JPEG preview.");
    Console.WriteLine("Synthetic video: 320×180, 4 seconds, thumbnail extracted.");
}
