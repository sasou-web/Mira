using System.Buffers.Binary;
using System.IO;
using System.Text;
using Mira.Core.TorLink;
using Mira.Jellyfin.LivePlay;
using static TestSupport;

/// <summary>
/// A video still arriving, sent to Apple's player (src/Mira.Jellyfin/LivePlay): its keyframes read from its own index, where
/// it is cut, what is copied or converted, ffmpeg's arguments, its fMP4 cut into fragments, its subtitles and playlists.
/// The conversion itself is tried on real Jellyfins (tools/extension/live.mjs).
/// </summary>
internal static class LivePlayTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;

        await Test("Lire en téléchargeant (iPhone) : les images clés d'un MKV, lues dans son index à la fin du fichier", () =>
        {
            var file = Matroska([0, 2000, 9500, 16000], cues: true);
            var found = LiveKeyframes.Read(All(file), file.Length)!;
            Assert(found.Select(x => x.Time).SequenceEqual([0, 2, 9.5, 16]), string.Join(" ", found));
            Assert(found.All(x => x.Position > 0) && found[1].Position - found[0].Position == 100, "Where each is in the file");
            // Its end hasn't arrived; no index at all; not a video.
            Assert(LiveKeyframes.Read((offset, count) => offset + count > file.Length - 20 ? null : All(file)(offset, count), file.Length) is null, "Index not here yet");
            Assert(LiveKeyframes.Read(All(Matroska([0, 2000], cues: false)), 1 << 20) is null && LiveKeyframes.Read(All(new byte[4096]), 4096) is null, "No index");
            // Bytes changed anywhere never throw: the video is converted instead.
            var random = new Random(7);
            for (var i = 0; i < 2000; i++)
            {
                var broken = (byte[])file.Clone();
                for (var j = 0; j < 4; j++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
                _ = LiveKeyframes.Read(All(broken), broken.Length);
            }
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : les images clés d'un MP4, son index devant ou à la fin", () =>
        {
            foreach (var front in new[] { true, false })
            {
                var file = Mp4(front);
                var found = LiveKeyframes.Read(All(file), file.Length)!;
                // 25 images a second (a clock of 12 800), a keyframe every 100: pictures shown two images after they are decoded, which the edit list takes away.
                Assert(found.Select(x => Math.Round(x.Time, 3)).SequenceEqual([0, 4, 8]), $"{front}: {string.Join(" ", found)}");
                var random = new Random(3);
                for (var i = 0; i < 2000; i++)
                {
                    var broken = (byte[])file.Clone();
                    for (var j = 0; j < 4; j++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
                    _ = LiveKeyframes.Read(All(broken), broken.Length);
                }
            }
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant : où commence ce qu'un lecteur lit à la fin d'une vidéo, d'après la vidéo elle-même", () =>
        {
            static LiveIndex.Reader Until(byte[] file, long arrived) => (offset, count) => offset < 0 || offset >= arrived ? null : All(file)(offset, count);
            byte[] ending = Mp4(front: false), leading = Mp4(front: true);
            var moov = 12 + 8 + 5000;
            Assert(LiveIndex.Start(Until(ending, ending.Length), ending.Length) == moov, "The index of an MP4, after its pictures");
            Assert(LiveIndex.Start(Until(ending, 2000), ending.Length) == moov, "Known before it arrives: the pictures say where they stop");
            Assert(LiveIndex.Start(Until(leading, 2000), leading.Length) == leading.Length, "In front: nothing read at the end");
            var mkv = Matroska([0, 2000, 9500, 16000], cues: true);
            var cues = mkv.AsSpan().LastIndexOf<byte>([0x1C, 0x53, 0xBB, 0x6B]);
            Assert(LiveIndex.Start(Until(mkv, mkv.Length - cues), mkv.Length) == cues, $"The index of an MKV, from its table of contents: {LiveIndex.Start(Until(mkv, cues), mkv.Length)}, not {cues}");
            var bare = Matroska([0, 2000], cues: false);
            Assert(LiveIndex.Start(Until(bare, bare.Length), bare.Length) == bare.Length, "An MKV without one");
            Assert(LiveIndex.Start(Until(mkv, 0), mkv.Length) is null && LiveIndex.Start(Until(new byte[4096], 4096), 4096) is null, "Not here yet, or another format");
            var random = new Random(11);
            foreach (var file in new[] { ending, leading, mkv })
                for (var i = 0; i < 2000; i++)
                {
                    var broken = (byte[])file.Clone();
                    for (var j = 0; j < 4; j++) broken[random.Next(Math.Min(400, broken.Length))] = (byte)random.Next(256);
                    Assert(LiveIndex.Start(Until(broken, broken.Length), broken.Length) is null or >= 0, "Bytes changed anywhere never throw");
                }
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant : ce que dure une vidéo, d'après son propre début", () =>
        {
            static TimeSpan? Length(byte[] file, long? arrived = null) => LiveIndex.Length((offset, count) => offset < 0 || offset >= (arrived ?? file.Length) ? null : All(file)(offset, count), file.Length);
            byte[] Clock(params int[] words) => [.. Box("ftyp", "isom"u8.ToArray()), .. Box("moov", [.. Box("free", new byte[40]), .. Box("mvhd", Words(words)), .. Box("trak", new byte[20])]), .. Box("mdat", new byte[3000])];
            Assert(Length(Clock(0, 0, 0, 1000, 734_000, 0)) == TimeSpan.FromSeconds(734), "An MP4");
            Assert(Length(Clock(0x01000000, 0, 0, 0, 0, 600, 0, 60_000, 0)) == TimeSpan.FromSeconds(100), "Its 64-bit clock");
            Assert(Length([.. Box("ftyp", "isom"u8.ToArray()), .. Box("mdat", new byte[3000]), .. Box("moov", Box("mvhd", Words(0, 0, 0, 1000, 5000, 0)))]) == TimeSpan.FromSeconds(5), "Its index at the end");
            byte[] Info(params byte[][] fields) => [.. Element(0x1A45DFA3, new byte[20]), .. Element(0x18538067, [.. Element(0x114D9B74), .. Element(0x1549A966, [.. fields.SelectMany(x => x)]), .. Element(0x1F43B675, new byte[900])])];
            byte[] single = new byte[4], whole = new byte[8];
            BinaryPrimitives.WriteSingleBigEndian(single, 90_000f); BinaryPrimitives.WriteDoubleBigEndian(whole, 734_167.5);
            Assert(Length(Info(Number(0x2AD7B1, 1_000_000), Element(0x4489, single))) == TimeSpan.FromSeconds(90), "An MKV");
            Assert(Length(Info(Element(0x4489, whole))) is { TotalSeconds: > 734.1 and < 734.2 }, "Without its scale: milliseconds");
            Assert(Length(Matroska([0, 2000], cues: true)) is null && Length(Clock(0, 0, 0, 0, 734_000, 0)) is null && Length(Clock(0, 0, 0, 1000, 0, 0)) is null && Length(new byte[4096]) is null, "One that doesn't say");
            Assert(Length(Clock(0, 0, 0, 1000, 734_000, 0), 30) is null, "Not here yet");
            // A broken file whose header says a hundred thousand empty fields: let go, not read to its end each second.
            var endless = Info([.. Enumerable.Repeat(Element(0xEC, []), 100_000)]);
            var reads = 0;
            LiveIndex.Reader counted = (offset, count) => { reads++; return All(endless)(offset, count); };
            Assert(LiveIndex.Length(counted, endless.Length) is null && reads < 5000, $"{reads} reads");
            endless = [.. Element(0x1A45DFA3, new byte[20]), .. Element(0x18538067, [.. Element(0x114D9B74, [.. Enumerable.Repeat(Element(0x4DBB, [.. Element(0xEC, []), .. Element(0xEC, [])]), 50_000).SelectMany(x => x)]), .. Element(0x1F43B675, new byte[900])])];
            reads = 0;
            Assert(LiveIndex.Start(counted, endless.Length) is null && reads < 5000, $"{reads} reads of its table of contents");
            var random = new Random(12);
            foreach (var file in new[] { Clock(0, 0, 0, 1000, 734_000, 0), Info(Element(0x4489, whole)) })
                for (var i = 0; i < 2000; i++)
                {
                    var broken = (byte[])file.Clone();
                    for (var j = 0; j < 4; j++) broken[random.Next(Math.Min(200, broken.Length))] = (byte)random.Next(256);
                    Assert(Length(broken) is null or { TotalSeconds: > 0 and < 200_000 }, "Bytes changed anywhere never throw");
                }
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : coupé sur ses images clés, ou toutes les 6 s s'il faut le convertir", () =>
        {
            LiveKeyframe[] keys = [new(0, 100), new(2, 200), new(6.5, 300), new(9, 400), new(20, 500), new(29.8, 600)];
            Assert(LiveKeyframes.Cuts(keys, 30) && LivePlaylists.Cut(30, keys).SequenceEqual([0, 6.5, 20]), string.Join(" ", LivePlaylists.Cut(30, keys)));
            Assert(!LiveKeyframes.Cuts(keys, 90) && !LiveKeyframes.Cuts([new(0, 0), new(40, 0)], 60) && !LiveKeyframes.Cuts([new(5, 0)], 10) && !LiveKeyframes.Cuts(null, 10), "An index that skips some isn't cut on");
            Assert(LivePlaylists.Cut(30.5, null).SequenceEqual([0, 6, 12, 18, 24]) && LivePlaylists.Cut(3, null).SequenceEqual([0]), string.Join(" ", LivePlaylists.Cut(30.5, null)));
            // A sound that goes on after the picture: no segment where nothing starts one; a length that can't be right, let go.
            Assert(LivePlaylists.Cut(54.5, null, 45).SequenceEqual([0, 6, 12, 18, 24, 30, 36, 42]) && LivePlaylists.Media(LivePlaylists.Cut(54.5, null, 45), 54.5, null, "").Contains("#EXTINF:12.500000,\n7.m4s\n"), string.Join(" ", LivePlaylists.Cut(54.5, null, 45)));
            Assert(LivePlaylists.Cut(7200, null, 600).Length == 1200 && LivePlaylists.Cut(30.5, null, 31).Length == 5 && LivePlaylists.Cut(30, keys, 10).SequenceEqual([0, 6.5, 20]), "A length left from another file");
            // Each cut is an argument of ffmpeg: a day of video still fits Windows' command line.
            Assert(string.Join(',', LivePlaylists.Cut(86_400, null)).Length < 20_000, "A long command line");
            double[] starts = [0, 6.5, 20];
            Assert(LivePlaylists.At(starts, 0) == 0 && LivePlaylists.At(starts, 6.49) == 1 && LivePlaylists.At(starts, 6.4) == 0 && LivePlaylists.At(starts, 19.9) == 1 && LivePlaylists.At(starts, 500) == 2 && LivePlaylists.At(starts, -1) == 0, "Where a time falls");
            var list = LivePlaylists.Media(starts, 30, null, "?ApiKey=k");
            Assert(list.Contains("#EXT-X-TARGETDURATION:14\n") && list.Contains("#EXT-X-MAP:URI=\"init.mp4?ApiKey=k\"") && list.Contains("#EXTINF:13.500000,\n1.m4s?ApiKey=k\n") && list.EndsWith("2.m4s?ApiKey=k\n#EXT-X-ENDLIST\n"), list);
            Assert(LivePlaylists.Media(starts, 30, 4, "").Contains("sub4_2.vtt\n") && !LivePlaylists.Media(starts, 30, 4, "").Contains("init"), "Subtitles");
            // Where the app starts, said to Apple's player: it doesn't ask the start of the film first.
            Assert(!list.Contains("EXT-X-START") && LivePlaylists.Media(starts, 30, null, "", 12.5).Contains("#EXT-X-START:TIME-OFFSET=12.500,PRECISE=YES\n") && !LivePlaylists.Media(starts, 30, null, "", 30).Contains("EXT-X-START"), "Where it starts");
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : jusqu'où le film se lit, d'après les octets arrivés", () =>
        {
            LiveKeyframe[] keys = [new(0, 100), new(10, 1100), new(20, 5100)];
            double At(long edge) => LiveKeyframes.Arrived(keys, 30, 10_000, edge);
            Assert(At(0) == 0 && At(600) == 5 && At(1100) == 10 && At(3100) == 15 && At(6000) == 20 && At(10_000) == 30, $"{At(600)} {At(3100)} {At(6000)}");
            Assert(LiveKeyframes.Arrived([new(0, 0), new(10, 0)], 30, 10_000, 5000) == 15 && LiveKeyframes.Arrived(null, 30, 10_000, 1000) == 3, "In proportion without places");
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : copié quand l'iPhone le lit, converti sinon", () =>
        {
            var phone = new LiveDevice(Hdr: true, HevcLevel: 156);
            LivePlan Plan(LiveMedia media, LiveAskedStream? asked = null, bool cuts = true) => LivePlan.Make(media, asked ?? new(phone), cuts)!;
            var film = Film();
            var plan = Plan(film);
            Assert(plan is { CopiesVideo: true, CopiesAudio: true, Codecs: "hvc1.2.4.L150.B0,ec-3", Range: "PQ", Width: 3840 } && plan.Subtitles.Select(x => x.Index).SequenceEqual([4]), plan.ToString());
            // The English DTS chosen: converted; everything else untouched.
            Assert(Plan(film, new(phone, Audio: 2)) is { CopiesVideo: true, CopiesAudio: false, Channels: 6, Audio.Index: 2, Codecs: "hvc1.2.4.L150.B0,mp4a.40.2" }, "DTS to AAC 5.1");
            // Its picture subtitle: drawn, so converted, to 1080p at most, in SDR.
            Assert(Plan(film, new(phone, Subtitle: 5)) is { CopiesVideo: false, Burned.Index: 5, Width: 1920, Height: 1080, Range: "SDR", Codecs: "avc1.640029,ec-3" }, Plan(film, new(phone, Subtitle: 5)).ToString());
            Assert(Plan(film, new(phone, Subtitle: 4)) is { CopiesVideo: true, Burned: null }, "A text one goes beside");
            Assert(Plan(film, new(phone with { Hdr = false })) is { CopiesVideo: false, Range: "SDR" } && !Plan(film, new(phone with { Hevc = false })).CopiesVideo && !Plan(film, new(phone with { HevcLevel = 123 })).CopiesVideo, "What it doesn't decode");
            Assert(!Plan(film, cuts: false).CopiesVideo, "No index to cut on");
            // A connection of 3 Mb/s; everything converted, the last try.
            Assert(Plan(film, new(phone, Bitrate: 3_000_000)) is { CopiesVideo: false, Height: 720, VideoBitrate: 2_616_000 }, Plan(film, new(phone, Bitrate: 3_000_000)).ToString());
            Assert(Plan(film, new(phone, Stage: 2)) is { CopiesVideo: false, CopiesAudio: false, Channels: 2 } && Plan(film, new(phone, Stage: 1)) is { CopiesVideo: false, CopiesAudio: true }, "Stages");
            LiveTrack Video(string codec, string profile, int level, string pixels = "yuv420p", double fps = 24, bool interlaced = false, int dolby = 0) => new(0, "Video", codec, profile, level, pixels, 1920, 1080, fps, interlaced, DolbyVision: dolby);
            LivePlan Only(LiveTrack video, LiveDevice? device = null) => Plan(film with { Tracks = [video] }, new(device ?? phone));
            Assert(Only(Video("h264", "High", 41)) is { CopiesVideo: true, Codecs: "avc1.640029", Audio: null } && !Only(Video("h264", "High 10", 41, "yuv420p10le")).CopiesVideo && !Only(Video("h264", "High", 41, interlaced: true)).CopiesVideo
                && !Only(Video("hevc", "Main", 150, fps: 120)).CopiesVideo && !Only(Video("vp9", "Profile 0", 0)).CopiesVideo, "Other videos");
            Assert(!Only(Video("av1", "Main", 8)).CopiesVideo && Only(Video("av1", "Main", 8), phone with { Av1 = true }) is { CopiesVideo: true, Codecs: "av01.0.08M.08" }, "AV1");
            Assert(Only(Video("hevc", "Main 10", 150, "yuv420p10le", dolby: 5)) is { Range: "PQ", Codecs: "dvh1.05.03" }, "Dolby Vision 5");
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : ce qui est demandé à ffmpeg", () =>
        {
            var film = Film();
            var phone = new LiveDevice(Hdr: true, HevcLevel: 156);
            string Line(LiveAskedStream asked, int first, LiveTools? tools = null, Dictionary<int, string>? subtitles = null) =>
                string.Join(' ', LiveCommand.Convert("http://x/feed", LivePlan.Make(film, asked, true)!, tools ?? new("libx264", "tonemapx"), [0, 6.5, 13], first, subtitles ?? []));
            var copy = Line(new(phone), 1, subtitles: new() { [4] = "/t/4.vtt" });
            Assert(copy.Contains("-ss 6.5 -noaccurate_seek -i http://x/feed") && copy.Contains("-map 0:0 -map 0:1 -c:v copy -tag:v hvc1 -c:a copy -copyts -start_at_zero") && copy.Contains("-f mp4") && copy.Contains("pipe:1 -map 0:4 -c:s webvtt") && copy.EndsWith("-f webvtt -y /t/4.vtt"), copy);
            Assert(!Line(new(phone), 0).Contains("-ss"), "From the start");
            var drawn = Line(new(phone, Subtitle: 5), 1);
            Assert(drawn.Contains("-ss 6.5 -i") && drawn.Contains("[0:0]scale=1920:1080,tonemapx=") && drawn.Contains("[0:5]scale,") && drawn.Contains("-map [o] -map 0:1 -c:v libx264") && drawn.Contains("-force_key_frames 6.5,13 "), drawn);
            var hardware = Line(new(phone with { Hdr = false }), 0, new("h264_qsv", null));
            Assert(hardware.Contains("-vf scale=1920:1080,format=yuv420p -c:v h264_qsv") && hardware.Contains("-forced_idr 1") && hardware.Contains("-force_key_frames 0,6.5,13") && hardware.Contains("-b:v "), hardware);
            // A graphics card that gives nothing: the processor in its place, but never in the middle of a film (Dell, 2026-12-27).
            var card = new LiveTools("h264_qsv", "tonemapx", true);
            Assert(card.Instead(false, false) == new LiveTools("libx264", "tonemapx", true) && card.Instead(false, true) is null && card.Instead(true, false) is null && new LiveTools().Instead(false, false) is null, "Another encoder");
            // A picture with a hole: at a fixed rate from where the conversion starts, the same clock either way.
            var steady = Line(new(phone with { Hdr = false }), 1, new("libx264", null, true));
            Assert(steady.Contains("-vf scale=1920:1080,fps=23.976024:start_time=6.5,format=yuv420p -c:v libx264") && steady.Contains("-video_track_timescale 120000") && hardware.Contains("-video_track_timescale 120000")
                && !hardware.Contains("fps=") && !copy.Contains("timescale"), steady);
            Assert(film.Video! with { Base = 24, Fps = 18.8 } is { Steady: 24 } && film.Video! with { Base = 1000, Fps = 29.9 } is { Steady: 29.9 } && film.Video! with { Base = 0, Fps = 0 } is { Steady: 25 } && film.Video! with { Base = 0.1, Fps = 0.1 } is { Steady: 10 }, "The rate");
            var start = LiveCommand.Start("ffprobe", LiveCommand.Probe("http://x/feed"));
            Assert(start.StandardOutputEncoding is System.Text.UTF8Encoding && start.StandardErrorEncoding is System.Text.UTF8Encoding && start.ArgumentList.Contains("http://x/feed") && start is { RedirectStandardOutput: true, UseShellExecute: false }, "UTF-8, whatever the console's page");
            // Disc Dolby Vision: its HDR10 picture alone.
            var disc = film with { Tracks = [film.Tracks[0] with { DolbyVision = 7 }] };
            Assert(string.Join(' ', LiveCommand.Convert("x", LivePlan.Make(disc, new(phone), true)!, new(), [0], 0, new Dictionary<int, string>())).Contains("-tag:v hvc1 -bsf:v filter_units=remove_types=62-63"), "Profile 7");
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : ce que ffprobe dit d'un fichier", () =>
        {
            var media = LiveMedia.Parse("""
                {"streams":[{"index":0,"codec_name":"hevc","profile":"Main 10","codec_type":"video","width":3840,"height":1608,"pix_fmt":"yuv420p10le","level":153,"color_transfer":"smpte2084","field_order":"progressive","avg_frame_rate":"24000/1001","r_frame_rate":"24000/1001","disposition":{"default":1,"forced":0,"attached_pic":0},"side_data_list":[{"side_data_type":"DOVI configuration record","dv_profile":8}]},
                {"index":1,"codec_name":"eac3","codec_type":"audio","channels":6,"disposition":{"default":1,"forced":0},"tags":{"language":"jpn"}},
                {"index":2,"codec_name":"hdmv_pgs_subtitle","codec_type":"subtitle","disposition":{"default":0,"forced":1},"tags":{"LANGUAGE":"fre","title":" Forced "}},
                {"index":3,"codec_name":"ttf","codec_type":"attachment","disposition":{}},
                {"index":4,"codec_name":"png","codec_type":"video","width":600,"height":900,"disposition":{"attached_pic":1}}],
                "chapters":[{"id":0,"start_time":"90.090000","tags":{"title":"Opening"}}],
                "format":{"format_name":"matroska,webm","start_time":"0.000000","duration":"7200.5","size":"1"}}
                """, 18_000_000_000)!;
            Assert(media.Tracks.Count == 3 && media is { Duration: 7200.5, Bitrate: > 19_000_000 and < 20_000_000 } && media.Chapters is [{ Start: 90.09, Name: "Opening" }], media.ToString());
            Assert(media.Video is { Range: "PQ", DolbyVision: 8, Level: 153, Fps: > 23.97 and < 23.98, Interlaced: false } && media.Tracks[1] is { Language: "jpn", Channels: 6, Default: true }, "Video and audio");
            Assert(media.Tracks[2] is { Picture: true, Text: false, Forced: true, Language: "fre", Title: "Forced" }, media.Tracks[2].ToString());
            // Where the picture ends, as an MP4 says it, then as mkvmerge or MakeMKV do; not said, or not a time: unknown.
            double Ends(string said, string start = "0.023") => LiveMedia.Parse($$$"""{"streams":[{"index":0,"codec_name":"h264","codec_type":"video","width":640,"height":360,"r_frame_rate":"24/1",{{{said}}}}],"format":{"start_time":"{{{start}}}","duration":"54.5"}}""", 1)!.Video!.End;
            Assert(Math.Abs(Ends("\"start_time\":\"0.023\",\"duration\":\"45.0\"") - 45) < 0.001 && Math.Abs(Ends("\"tags\":{\"DURATION\":\"01:00:45.120000000\"}", "0") - 3645.12) < 0.001 && Math.Abs(Ends("\"tags\":{\"DURATION-eng\":\"00:00:45.000000000\"}", "0") - 45) < 0.001
                && Ends("\"tags\":{\"DURATION\":\"soon\"}") == 0 && Ends("\"tags\":{}") == 0 && media.Video is { End: 0, Base: > 23.97 and < 23.98 }, "Where the picture ends");
            Assert(LiveMedia.Parse("", 1) is null && LiveMedia.Parse("{}", 1) is null && LiveMedia.Parse("{\"streams\":[],\"format\":{\"duration\":\"10\"}}", 1) is null && LiveMedia.Parse("[1]", 1) is null, "Not a video");
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : le fMP4 de ffmpeg coupé en fragments, chacun à son heure", async () =>
        {
            byte[] start = [.. Box("ftyp", "isom"u8.ToArray()), .. Box("moov", FragmentedTrack(1, 1000, 80))];
            byte[] stream = [.. start, .. Fragment(1, 80, 80, [40, 40, 40], 5), .. Box("free", new byte[9]), .. Fragment(1, 6080, 80, [40, 40], 700_000), .. Box("mfra", new byte[30])];
            var opened = new List<LiveFragment>();
            var written = new List<string>();
            var parts = new List<MemoryStream?>();
            byte[]? first = null;
            await LiveFragments.ReadAsync(new Slow(stream), bytes => { first = bytes.ToArray(); return ValueTask.CompletedTask; },
                fragment => { opened.Add(fragment); parts.Add(opened.Count == 1 ? new() : null); return ValueTask.FromResult<Stream?>(parts[^1]); },
                fragment => { written.Add($"{fragment.Start:0.###}"); return ValueTask.CompletedTask; }, default);
            Assert(first!.SequenceEqual(start), "Its first part");
            // Decoded at 0.08 s, shown 0.08 s later, minus the 0.08 s of the edit list.
            Assert(opened.Count == 2 && Math.Abs(opened[0].Start - 0.08) < 1e-9 && Math.Abs(opened[0].End - 0.2) < 1e-9 && Math.Abs(opened[1].Start - 6.08) < 1e-9 && written.Count == 2, string.Join(" ", opened));
            Assert(parts[0]!.ToArray().SequenceEqual(Fragment(1, 80, 80, [40, 40, 40], 5)), "The fragment as it came");
            // Cut short anywhere (ffmpeg stopped): what is whole is given, nothing thrown.
            for (var length = 0; length < start.Length + 200; length += 7)
                await LiveFragments.ReadAsync(new Slow(stream[..length]), _ => ValueTask.CompletedTask, _ => ValueTask.FromResult<Stream?>(null), _ => ValueTask.CompletedTask, default);
        });

        await Test("Lire en téléchargeant (iPhone) : les lignes des sous-titres, dans chaque morceau où elles se montrent", () =>
        {
            var cues = new LiveCues();
            cues.Add("WEBVTT\n\n00:05.000 --> 00:07.500\nTwo segments\n\n01:00:01.250 --> 01:00:02.000 line:10%\nLater\non two lines\n\n00:20.000 --> 00:2");
            Assert(cues.Count == 2, $"{cues.Count}: the last one isn't finished");
            Assert(cues.Segment(0, 6) == "WEBVTT\n\n00:00:05.000 --> 00:00:07.500\nTwo segments\n\n" && cues.Segment(6, 12).Contains("Two segments") && cues.Segment(12, 20) == "WEBVTT\n\n", cues.Segment(0, 6));
            Assert(cues.Segment(3600, 3606).Contains("01:00:01.250 --> 01:00:02.000\nLater\non two lines\n"), cues.Segment(3600, 3606));
            // Read again as it grows, or by another conversion after a seek: each line once.
            cues.Add("WEBVTT\n\n00:05.000 --> 00:07.500\nTwo segments\n\n00:20.000 --> 00:21.000\nNow whole\n\n");
            Assert(cues.Count == 3 && cues.Segment(18, 24).Contains("Now whole"), $"{cues.Count}");
            // The last line of a film has no empty line after it; read between two of its own, it is completed.
            cues.Add("WEBVTT\n\n00:30.000 --> 00:31.000\nThe last\n");
            cues.Add("WEBVTT\n\n00:30.000 --> 00:31.000\nThe last\none\n");
            Assert(cues.Count == 4 && cues.Segment(30, 36) == "WEBVTT\n\n00:00:30.000 --> 00:00:31.000\nThe last\none\n\n", cues.Segment(30, 36));
            return Task.CompletedTask;
        });

        await Test("Lire en téléchargeant (iPhone) : la liste donnée au lecteur, ses sous-titres aux noms de l'app", () =>
        {
            var film = Film();
            var two = film with { Tracks = [.. film.Tracks, new(6, "Subtitle", "ass", Language: "en\"g", Title: "Signs", Forced: true), new(7, "Subtitle", "subrip", Title: "Signs")] };
            var text = LivePlaylists.Master(LivePlan.Make(two, new(new(Hdr: true, HevcLevel: 156)), true)!, new Dictionary<int, string> { [4] = "Français" }, "?ApiKey=k");
            Assert(text.Contains("NAME=\"Français\",DEFAULT=NO,AUTOSELECT=NO,FORCED=NO,LANGUAGE=\"fre\",URI=\"sub4.m3u8?ApiKey=k\""), text);
            Assert(text.Contains("NAME=\"Signs\",DEFAULT=NO,AUTOSELECT=YES,FORCED=YES,URI=\"sub6.m3u8") && text.Contains("NAME=\"Signs 2\""), text);
            Assert(text.Contains("CODECS=\"hvc1.2.4.L150.B0,ec-3\",RESOLUTION=3840x2160,FRAME-RATE=23.976,VIDEO-RANGE=PQ,SUBTITLES=\"subs\"\nmain.m3u8?ApiKey=k\n"), text);
            return Task.CompletedTask;
        });
    }

    /// <summary>A 4K HDR film of two hours at 40 Mb/s: E-AC-3 and DTS, a text subtitle and a disc's.</summary>
    private static LiveMedia Film() => new("matroska,webm", 7200, 0, 36_000_000_000,
    [
        new(0, "Video", "hevc", "Main 10", 150, "yuv420p10le", 3840, 2160, 24000 / 1001.0, false, "smpte2084"),
        new(1, "Audio", "eac3", Channels: 6, Language: "jpn", Default: true), new(2, "Audio", "dts", Channels: 8, Language: "eng"),
        new(4, "Subtitle", "subrip", Language: "fre"), new(5, "Subtitle", "hdmv_pgs_subtitle", Language: "eng"),
    ], []);

    private static LiveKeyframes.Reader All(byte[] file) => (offset, count) => offset < 0 || offset >= file.Length ? null : file[(int)offset..(int)Math.Min(file.Length, offset + count)];

    /// <summary>A stream that gives a few bytes at a time, as a pipe does.</summary>
    private sealed class Slow(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(buffer.Length, 4099)], cancellationToken);
    }

    // ───────── An MKV: its header, a cluster of 100 bytes per keyframe, its index at the end

    private static byte[] Element(uint id, params byte[] body)
    {
        var name = BitConverter.GetBytes(id).Reverse().SkipWhile(x => x == 0).ToArray();
        var size = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(size, body.Length);
        size[0] = 1;
        return [.. name, .. size, .. body];
    }

    private static byte[] Number(uint id, long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return Element(id, bytes);
    }

    private static byte[] Matroska(int[] keys, bool cues)
    {
        byte[] Head(long at) => [.. Element(0x114D9B74, cues ? Element(0x4DBB, [.. Element(0x53AB, 0x1C, 0x53, 0xBB, 0x6B), .. Number(0x53AC, at)]) : []),
            .. Element(0x1549A966, Number(0x2AD7B1, 1_000_000)),
            .. Element(0x1654AE6B, [.. Element(0xAE, [.. Number(0xD7, 2), .. Number(0x83, 2)]), .. Element(0xAE, [.. Number(0xD7, 1), .. Number(0x83, 1)])])];
        var clusters = Head(0).Length;
        var index = Element(0x1C53BB6B, keys.SelectMany((key, i) => Element(0xBB, [.. Number(0xB3, key), .. Element(0xB7, [.. Number(0xF7, 1), .. Number(0xF1, clusters + i * 100)])])).ToArray());
        byte[] body = [.. Head(clusters + keys.Length * 100), .. keys.SelectMany(_ => Element(0x1F43B675, new byte[88])), .. cues ? index : []];
        return [.. Element(0x1A45DFA3, new byte[20]), .. Element(0x18538067, body)];
    }

    // ───────── An MP4

    /// <summary>An MP4 that says how long it lasts, and nothing to see in it.</summary>
    internal static byte[] Lasting(int seconds) => [.. Box("ftyp", "isom"u8.ToArray()), .. Box("mdat", new byte[300]), .. Box("moov", Box("mvhd", Words(0, 0, 0, 1000, seconds * 1000, 0)))];

    private static byte[] Box(string type, params byte[] body)
    {
        var box = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(box, box.Length);
        Encoding.Latin1.GetBytes(type, box.AsSpan(4));
        body.CopyTo(box, 8);
        return box;
    }

    private static byte[] Words(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static byte[] Handler(string kind) => Box("hdlr", [.. Words(0, 0), .. Encoding.Latin1.GetBytes(kind), .. new byte[13]]);

    private static byte[] Mp4(bool front)
    {
        // An audio track first; the video: 250 images of 512 (12 800 a second), each shown 1 024 later, keyframes 1, 101 and 201.
        var audio = Box("trak", Box("mdia", Handler("soun")));
        var video = Box("trak", [.. Box("edts", Box("elst", Words(0, 1, 10_000, 1024, 0x10000))), .. Box("mdia", [.. Box("mdhd", Words(0, 0, 0, 12_800, 128_000, 0)), .. Handler("vide"),
            .. Box("minf", Box("stbl", [.. Box("stts", Words(0, 2, 100, 512, 150, 512)), .. Box("ctts", Words(0, 1, 250, 1024)), .. Box("stss", Words(0, 3, 1, 101, 201))]))])]);
        var moov = Box("moov", [.. audio, .. video]);
        return front ? [.. Box("ftyp", "isom"u8.ToArray()), .. moov, .. Box("mdat", new byte[5000])] : [.. Box("ftyp", "isom"u8.ToArray()), .. Box("mdat", new byte[5000]), .. moov];
    }

    private static byte[] FragmentedTrack(int track, int scale, int before) =>
        [.. Box("trak", [.. Box("tkhd", Words(0, 0, 0, track, 0, 0, 0)), .. Box("edts", Box("elst", Words(0, 1, 0, before, 0x10000))), .. Box("mdia", [.. Box("mdhd", Words(0, 0, 0, scale, 0, 0)), .. Handler("vide")])]),
            .. Box("mvex", Box("trex", Words(0, track, 1, 0, 0, 0)))];

    private static byte[] Fragment(int track, int at, int shift, int[] durations, int size) =>
        [.. Box("moof", [.. Box("mfhd", Words(0, 1)), .. Box("traf", [.. Box("tfhd", Words(0x020000, track)), .. Box("tfdt", Words(0x01000000, 0, at)),
            .. Box("trun", [.. Words(0x000900, durations.Length), .. durations.SelectMany(x => Words(x, shift))])])]), .. Box("mdat", new byte[size])];
}
