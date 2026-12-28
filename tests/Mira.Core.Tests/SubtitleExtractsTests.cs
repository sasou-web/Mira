using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Mira.Jellyfin;

/// <summary>The texts Jellyfin keeps out of a video, back under their tracks' numbers (the extension's SubtitleExtracts), on files.</summary>
internal static class SubtitleExtractsTests
{
    private static readonly DateTime Video = new(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc), Now = new(2026, 12, 28, 22, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Title = new("a1b2c3d4-0000-4000-8000-000000000001");
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    /// <summary>« 4 srt, 5 ass »: a video's tracks, or its kept texts.</summary>
    private static List<(int Number, string Kind)> Files(string said) => [.. said.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(x => (int.Parse(x.Split(' ')[0]), "." + x.Split(' ')[1]))];
    private static List<ExtractedTrack> Tracks(string said) => [.. Files(said.Replace("*", "")).Zip(said.Split(", ", StringSplitOptions.RemoveEmptyEntries)).Select(x => new ExtractedTrack(x.First.Number, x.First.Kind, x.Second.EndsWith('*')))];

    public static async Task RunAsync(TestRun run)
    {
        await run.Test("Sous-titres gardés par Jellyfin : de combien leurs numéros sont en retard, ou rien de certain", () =>
        {
            foreach (var (name, tracks, kept, expected) in new (string, string, string, int?)[]
            {
                ("nothing moved", "3 srt, 4 ass, 5 srt", "3 srt, 4 ass, 5 srt", 0),
                ("nothing kept", "3 srt", "", 0),
                ("a file added", "4 srt, 5 ass, 6 srt", "3 srt, 4 ass, 5 srt", 1),
                ("two files gone", "2 srt, 3 srt", "4 srt, 5 srt", -2),
                ("one track", "4 srt", "3 srt", 1),
                ("tracks not side by side", "4 srt, 7 srt", "3 srt, 6 srt", 1),
                ("read again after a file came: two numberings", "4 srt, 5 srt, 6 srt", "3 srt, 4 srt, 5 srt, 6 srt", null),
                ("back to the first numbers, those of the second still there", "3 srt, 4 srt", "3 srt, 4 srt, 5 srt", null),
                ("one of them missing: which one?", "4 srt, 5 srt, 6 srt", "4 srt, 5 srt", null),
                ("other kinds: another video", "4 srt, 5 srt", "3 srt, 4 ass", null),
                ("PGS pictures move with the text", "4 srt, 5 sup", "3 srt, 4 sup", 1),
                ("a version of Jellyfin that leaves the pictures there", "4 srt, 5 sup, 6 mks", "3 srt", 1),
                ("each its own way: nothing certain", "4 srt, 5 sup", "3 srt, 5 sup", null),
                (".mks beside the video, left there by Jellyfin 10.10", "0 srt*, 4 srt, 5 srt", "4 srt, 5 srt", 0),
                (".mks beside the video, taken out by Jellyfin 12", "0 srt*, 4 srt, 5 srt", "0 srt, 4 srt, 5 srt", 0),
                ("a video without subtitles any more", "", "3 srt", null)
            })
                Assert(SubtitleExtracts.Behind(Tracks(tracks), Files(kept)) == expected, $"{name}: {SubtitleExtracts.Behind(Tracks(tracks), Files(kept))?.ToString() ?? "not certain"}");
            // A track asked for while Jellyfin still reads the video, another file coming (or going) before the answer.
            List<(int, string?)> Numbered(string said) => [.. said.Split(' ').Select((x, i) => (i + 1, x == "in" ? null : x))];
            foreach (var (before, now, asked, expected) in new (string, string, int, int?)[]
            {
                ("spa in in in", "spa in in in", 3, 3), ("spa in in in", "ita spa in in in", 3, 4), ("spa in in in", "ita spa in in in", 1, 2), ("spa in in in", "in in in", 4, 3),
                ("spa in in in", "in in in", 1, null), ("in in", "in", 2, null), ("in in", "spa in in", 7, 7)
            })
                Assert(SubtitleExtracts.NumberNow(Numbered(before), Numbered(now), asked) == expected, $"{before} then {now}, {asked} asked: {SubtitleExtracts.NumberNow(Numbered(before), Numbered(now), asked)}");
            // The file beside the video never waits for the video's own texts.
            List<(int, string?)> beside = [(0, "/m/Film.spa.srt"), (1, "/m/Film.MKS"), (2, null)];
            Assert(SubtitleExtracts.AsItIs(beside, 0) && !SubtitleExtracts.AsItIs(beside, 1) && !SubtitleExtracts.AsItIs(beside, 2) && !SubtitleExtracts.AsItIs(beside, 7), "Only a subtitle file beside the video is given at once");
            return Task.CompletedTask;
        });
        await run.Test("Sous-titres gardés par Jellyfin : ils suivent leur piste, ou partent quand ce n’est pas certain, dans les deux rangements", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "mira-extracts-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var hashed in new[] { false, true })
                {
                    var folder = Path.Combine(root, hashed ? "10.10" : "12"); const string video = "/media/Film (2020)/Film (2020).mkv";
                    var extracts = hashed ? SubtitleExtracts.ByHash(folder, video, Video, 40) : SubtitleExtracts.ByTitle(folder, Title);
                    void Keep(DateTime when, params string[] texts)
                    {
                        if (Directory.Exists(folder)) Directory.Delete(folder, true);
                        foreach (var text in texts)
                            foreach (var ending in hashed ? new[] { "" } : ["", ".meta"])
                            {
                                var path = PathOf(int.Parse(text.Split(' ')[0]), "." + text.Split(' ')[1] + ending); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                                File.WriteAllText(path, text.Split(' ')[2] + ending); File.SetLastWriteTimeUtc(path, when);
                            }
                    }
                    string PathOf(int number, string ending) => hashed ? Hashed(folder, number, ending) : Path.Combine(folder, "a1", Title.ToString(), number + ending);
                    string Read(int number, string ending) => File.Exists(PathOf(number, ending)) ? File.ReadAllText(PathOf(number, ending)) : "none";
                    int Count() => Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length : 0;
                    var each = hashed ? 1 : 2; var way = hashed ? "10.10: " : "12: ";
                    Assert(extracts.Follow(Tracks("3 srt"), Video, Now) == SubtitleExtracts.Done.Empty, way + "Nothing kept yet");

                    Keep(Now.AddDays(-1), "3 srt french", "4 srt english", "5 ass german");
                    Assert(extracts.Follow(Tracks("3 srt, 4 srt, 5 ass"), Video, Now) == SubtitleExtracts.Done.Nothing && Read(4, ".srt") == "english", way + "Left alone while the numbers are right");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt, 6 ass"), Video, Now) == SubtitleExtracts.Done.Moved && (Read(3, ".srt"), Read(4, ".srt"), Read(5, ".srt"), Read(6, ".ass")) == ("none", "french", "english", "german") && Count() == 3 * each, way + "A file added");
                    Assert(hashed || Read(6, ".ass.meta") == "german.meta", way + "What Jellyfin 12 notes of each goes with it");
                    Assert(extracts.Follow(Tracks("2 srt, 3 srt, 4 ass"), Video, Now) == SubtitleExtracts.Done.Moved && (Read(2, ".srt"), Read(3, ".srt"), Read(4, ".ass")) == ("french", "english", "german") && Count() == 3 * each, way + "Two gone");

                    // Already wrong before this: read again by Jellyfin, never kept.
                    Keep(Now.AddDays(-1), "3 srt french", "4 srt english", "5 srt german", "6 srt german");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt, 6 srt"), Video, Now) == SubtitleExtracts.Done.Deleted && Count() == 0, way + "Two numberings side by side");
                    // Still coming out of the video: waited for, never deleted under ffmpeg's hands, even two numberings side by side.
                    Keep(Now.AddSeconds(-3), "3 srt french", "4 srt english", "5 srt german");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Busy && Count() == 3 * each, way + "Written a moment ago, whatever they are");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt, 6 srt"), Video, Now) == SubtitleExtracts.Done.Busy && Read(3, ".srt") == "french", way + "Written a moment ago");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt, 6 srt"), Video, Now.AddSeconds(8)) == SubtitleExtracts.Done.Moved && Read(4, ".srt") == "french" && Read(6, ".srt") == "german", way + "Once written");
                    Keep(Video.AddDays(-1), "3 srt french", "4 srt english");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Deleted && Count() == 0, way + "Those of the video before this one");

                    // Being read: nothing moves, not even the others; done the next time.
                    Keep(Now.AddDays(-1), "3 srt french", "4 srt english");
                    using (new FileStream(PathOf(3, ".srt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                        Assert(extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Busy && Read(4, ".srt") == "english" && Count() == 2 * each, way + "Being read");
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Moved && Read(5, ".srt") == "english", way + "Once read");
                    // Linux lets a file move under ffmpeg's hands, which writes nothing for minutes: seen in /proc.
                    if (!OperatingSystem.IsLinux()) continue;
                    Keep(Now.AddDays(-1), "3 srt french", "4 srt english");
                    using (var ffmpeg = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "exec 3>>\"$0\"; echo open; read done", PathOf(4, ".srt")]) { RedirectStandardInput = true, RedirectStandardOutput = true })!)
                    {
                        Assert(ffmpeg.StandardOutput.ReadLine() == "open" && extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Busy && Read(3, ".srt") == "french", way + "Still written by another program");
                        ffmpeg.StandardInput.Close(); ffmpeg.WaitForExit();
                    }
                    Assert(extracts.Follow(Tracks("4 srt, 5 srt"), Video, Now) == SubtitleExtracts.Done.Moved && Read(4, ".srt") == "french", way + "Once that program ended");
                }
                // Jellyfin 10.10.7's own name for track 3 of this video (its SubtitleEncoder.GetSubtitleCachePath).
                Assert(Path.GetFileName(Hashed("", 3, ".srt")) == "ebf27add-7907-c9b6-b4ca-63bfa443b32a.srt", "The name Jellyfin 10.10 gives: " + Hashed("", 3, ".srt"));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            return Task.CompletedTask;
        });
    }
    private static string Hashed(string folder, int number, string ending)
    {
        var name = new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.Unicode.GetBytes($"/media/Film (2020)/Film (2020).mkv_{number}_{Video.Ticks}"))).ToString();
        return Path.Combine(folder, name[..1], name + ending);
    }
}
