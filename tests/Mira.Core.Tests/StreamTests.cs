using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using static TestSupport;

/// <summary>
/// « Qualité » and the stream of a title on Windows and Mac: the bitrate (as Mira web's), mpv's device profile, the file
/// as it is or Jellyfin's conversion with its tracks, and a stream that stops before its end.
/// </summary>
internal static class StreamTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Qualité : débit demandé et « à la maison », comme Mira web (tests/fixtures/bitrate.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "bitrate.json")));
            var now = new DateTimeOffset(2026, 10, 27, 20, 0, 0, TimeSpan.Zero);
            foreach (var row in fixture.RootElement.GetProperty("known").EnumerateArray())
            {
                var choice = row[0].ValueKind == JsonValueKind.Number ? row[0].GetRawText() : row[0].GetString();
                ConnectionMeasure? measure = row[2].ValueKind == JsonValueKind.Null ? null : new(now.AddMinutes(-row[2][0].GetDouble()), row[2][1].GetDouble());
                var known = StreamQuality.KnownBitrate(choice, row[1].GetBoolean(), measure, now, row[3].GetInt64());
                long? expected = row[4].ValueKind == JsonValueKind.Null ? null : row[4].GetInt64();
                Assert(known == expected, $"{row.GetRawText()}: {known}");
            }
            foreach (var row in fixture.RootElement.GetProperty("home").EnumerateArray())
                Assert(StreamQuality.AtHome($"http://{row[0].GetString()}:8096/") == row[1].GetBoolean(), $"{row[0]}: {!row[1].GetBoolean()}");
            Assert(StreamQuality.Known("12345") == StreamQuality.Auto && StreamQuality.Known(null) == StreamQuality.Auto && StreamQuality.Known("max") == "max", "Unknown choices are « Automatique »");
            Assert(new PlayerSettings().Quality == StreamQuality.Auto && StreamQuality.Label("1500000") == "1,5 Mb/s" && StreamQuality.Choices.Count == 7, "Default, names");
            return Task.CompletedTask;
        });
        await Test("Image : niveaux de mpv, « Cinéma » par défaut, niveau en dessous quand le PC perd des images, « Standard » quand l’image court devant le son", () =>
        {
            Assert(new PlayerSettings().Picture == PictureQuality.Cinema && PictureQuality.Known("x") == PictureQuality.Cinema && PictureQuality.Known(null) == PictureQuality.Cinema, "« Cinéma » by default and for an unknown choice");
            Assert(PictureQuality.Lower(PictureQuality.Best) == PictureQuality.Cinema && PictureQuality.Lower(PictureQuality.Cinema) == PictureQuality.Standard && PictureQuality.Lower(PictureQuality.Standard) is null, "Each level has the one below");
            var standard = PictureQuality.Options(PictureQuality.Standard); var cinema = PictureQuality.Options(PictureQuality.Cinema).ToDictionary(x => x.Name, x => x.Value); var best = PictureQuality.Options(PictureQuality.Best).ToDictionary(x => x.Name, x => x.Value);
            Assert(standard.All(x => x.Value is null), "« Standard » is mpv's own: every option back to its default");
            Assert(cinema["video-sync"] == "display-resample" && cinema["interpolation"] == "yes" && cinema["tscale"] == "oversample" && cinema["deband"] == "yes" && cinema["scale"] is null, "« Cinéma »: frames timed to the screen, interpolation, deband, mpv's scaling");
            Assert(best["scale"] == "ewa_lanczossharp" && best["video-sync"] == "display-resample" && best["deband"] == "yes", "« Maximale »: « Cinéma » and the high-quality profile");
            Assert(standard.Select(x => x.Name).SequenceEqual(cinema.Keys) && cinema.Keys.SequenceEqual(best.Keys), "Every level names every option, so going down puts each one back");
            var mac = PictureQuality.Options(PictureQuality.Best, displaySync: false, deband: false).ToDictionary(x => x.Name, x => x.Value);
            Assert(mac["video-sync"] is null && mac["interpolation"] is null && mac["tscale"] is null && mac["deband"] is null && mac["scale"] == "ewa_lanczossharp" && mac.Keys.SequenceEqual(best.Keys),
                "Mac (render API, the screen's refresh unknown; deband off since the grey picture): no display timing, interpolation nor deband, the rest of the level");
            Assert(PictureQuality.MacChoices.Select(x => x.Key).SequenceEqual(PictureQuality.Choices.Select(x => x.Key)) && PictureQuality.MacChoices.Select(x => x.Label).SequenceEqual(PictureQuality.Choices.Select(x => x.Label)), "Same levels and names on Mac");
            var watch = new PictureWatch(); var t = new DateTimeOffset(2026, 10, 28, 20, 0, 0, TimeSpan.Zero);
            bool Feed(double seconds, long drops, bool steady = true) => watch.Struggling(t.AddSeconds(seconds), drops, steady);
            Assert(!Feed(0, 0, steady: false) && !Feed(1, 40) && !Feed(2.9, 80), "Drops in the seconds after a pause, seek or resize do not count");
            Assert(!Feed(3, 100) && !Feed(8, 105) && !Feed(13, 111), "A few drops over 10 s are not stutter");
            Assert(Feed(14, 120), "12 drops within 10 s of steady playback: the PC cannot keep up");
            Assert(!Feed(15, 200) && !Feed(18, 220), "Then it starts over, after settling");
            Assert(!Feed(19, 0) && !Feed(25, 11), "A new file starts mpv's counter again");
            Assert(!Feed(26, 30, steady: false) && !Feed(30, 30) && !Feed(40, 41) && !Feed(52, 52), "Not steady resets; drops spread out stay under the limit");
            var clock = new PictureClock();
            bool Tick(double seconds, double position, double? avsync = 0, bool steady = true) => clock.Off(t.AddSeconds(seconds), position, avsync, steady);
            Assert(!Tick(100, 0, steady: false) && Enumerable.Range(3, 20).All(i => !Tick(100 + i, i * 1.005, 0.02)), "The film's own pace, mpv resampling by under 1 %: kept");
            clock.Reset(t.AddSeconds(200));
            Assert(!Tick(203, 0) && !Tick(205, 2.2) && Tick(209, 7.2), "The picture 20 % faster than the clock over 6 s (a 240 Hz screen misread, 2026-12-05): off");
            clock.Reset(t.AddSeconds(300));
            Assert(!Tick(303, 0) && !Tick(306, 2) && !Tick(309, 4.5) && !Tick(312, 6), "Slower than the clock is a stall, not this");
            clock.Reset(t.AddSeconds(400));
            Assert(Enumerable.Range(3, 4).All(i => !Tick(400 + i, i - 3, 0.6)) && Tick(407, 4, -0.7), "Picture and sound half a second apart five checks in a row: off");
            clock.Reset(t.AddSeconds(500));
            Assert(Enumerable.Range(3, 10).All(i => !Tick(500 + i, i - 3, i % 4 == 0 ? 0.1 : 0.8)) && Enumerable.Range(13, 10).All(i => !Tick(500 + i, i - 3, null)), "A gap broken by a check in step, or no sound at all: kept");
            Assert(!Tick(523, 20, steady: false) && !Tick(524, 60) && !Tick(525, 61), "A seek or a pause starts over, after settling");
            // Windows looked ten times a second (2026-12-06): five checks were half a second apart, and « Standard » was saved for good.
            clock.Reset(t.AddSeconds(600));
            Assert(Enumerable.Range(30, 35).All(i => !Tick(600 + i / 10.0, i / 10.0 - 3, 0.6)), "Picture and sound apart for 3.4 s, looked at ten times a second: kept");
            Assert(Enumerable.Range(65, 5).All(i => !Tick(600 + i / 10.0, i / 10.0 - 3, 0.6)) && Tick(607, 4, 0.6), "Apart for 4 s whatever the number of looks: off");
            Assert(PictureWatch.Look == TimeSpan.FromSeconds(1) && PictureClock.ApartFor == TimeSpan.FromSeconds(4), "The players look once a second; four seconds apart is five looks");
            return Task.CompletedTask;
        });
        await Test("Couleurs : SDR, HDR10, HLG, Dolby Vision et ce qui arrive à l’écran (⋮ → Informations)", () =>
        {
            Func<string, string?> Mpv(params (string Name, string Value)[] values) => name => values.FirstOrDefault(x => x.Name == name).Value;
            Assert(PictureColours.Source(Mpv()) is null && PictureColours.Line(null, true) == "—", "Nothing before mpv decodes a frame");
            var sdr = Mpv(("video-params/gamma", "bt.1886"), ("video-params/primaries", "bt.709"), ("video-params/colormatrix", "bt.709"), ("video-target-params/gamma", "srgb"));
            Assert(PictureColours.Source(sdr) == "SDR" && PictureColours.HdrOut(sdr) == false && PictureColours.Line("SDR", false) == "SDR", "An SDR film on an SDR screen: SDR alone");
            // The values mpv gave for tools/player-check.ps1's HDR10 clip (libx265, MaxCLL 1000, mastering 1000 cd/m²).
            var hdr10 = Mpv(("video-params/gamma", "pq"), ("video-params/primaries", "bt.2020"), ("video-params/colormatrix", "bt.2020-ncl"), ("video-params/max-cll", "1000"), ("video-params/max-luma", "1000.000000"));
            Assert(PictureColours.Source(hdr10) == "HDR10 · 1000 nits" && PictureColours.HdrOut(hdr10) is null, $"HDR10 and its brightest pixel: {PictureColours.Source(hdr10)}");
            Assert(PictureColours.Line("HDR10", true) == "HDR10 · envoyé en HDR à l’écran" && PictureColours.Line("HDR10", false).StartsWith("HDR10 · converti en SDR", StringComparison.Ordinal) && PictureColours.Line("SDR", true) == "SDR · écran en HDR",
                "HDR sent as it is with Windows' HDR on, tone-mapped otherwise; an SDR film on an HDR screen said too");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "pq"), ("video-params/max-luma", "4000"))) == "HDR10 · 4000 nits", "Without MaxCLL, the mastering display's peak");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "pq"), ("video-params/scene-max-r", "812.5"))) == "HDR10+", "HDR10+: per-scene metadata");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "hlg"), ("video-params/max-luma", "1000"))) == "HLG", "HLG: no peak of its own (mpv infers 1000)");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "pq"), ("video-params/colormatrix", "dolbyvision"), ("current-tracks/video/dolby-vision-profile", "5"))) == "Dolby Vision profil 5", "Dolby Vision profile 5");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "pq"), ("video-params/colormatrix", "bt.2020-ncl"), ("current-tracks/video/dolby-vision-profile", "8"), ("video-params/max-cll", "1200"))) == "Dolby Vision profil 8 · 1200 nits", "Dolby Vision profile 8 (HDR10 base)");
            Assert(PictureColours.Source(Mpv(("video-params/gamma", "pq"), ("video-params/colormatrix", "dolbyvision"))) == "Dolby Vision", "Dolby Vision without the container's profile");
            Assert(PictureColours.MacLine("HDR10", "écran non géré") == "HDR10 → SDR (limite du rendu) · écran non géré" && PictureColours.MacLine("Dolby Vision profil 8 · 1000 nits", "écran large gamme (P3)") == "Dolby Vision profil 8 · 1000 nits → SDR (limite du rendu) · écran large gamme (P3)" && PictureColours.MacLine("SDR", "écran large gamme (P3)") == "SDR · écran large gamme (P3)" && PictureColours.MacLine(null, "écran non géré") == "écran non géré",
                "Mac: always SDR (Avalonia's OpenGL view), then the screen");
            return Task.CompletedTask;
        });
        await Test("Sortie audio : sortie choisie seulement si branchée, canaux et passthrough pour mpv, son de test par haut-parleur", () =>
        {
            var settings = new PlayerSettings();
            Assert(settings.AudioDevice == AudioOutput.Default && settings.AudioChannels == AudioOutput.AutoChannels && settings.AudioPassthrough == AudioOutput.Off, "Windows' output, its channels, no passthrough by default");
            Assert(AudioOutput.Options(settings).All(x => x.Value is null), "Defaults are mpv's own: each option back to its default");
            const string list = """[{"name":"auto","description":"Autoselect device"},{"name":"wasapi/{0.0.0.00000000}.{a1}","description":"Haut-parleurs (Realtek(R) Audio)"},{"name":"wasapi/{0.0.0.00000000}.{b2}","description":"  "},{"name":"wasapi/{0.0.0.00000000}.{a1}","description":"double"},{"name":"openal/Speakers","description":"OpenAL"}]""";
            var devices = AudioOutput.Devices(list, "wasapi");
            Assert(devices.Count == 2 && devices[0].Label == "Haut-parleurs (Realtek(R) Audio)" && devices[1].Label == "{0.0.0.00000000}.{b2}", "Windows' devices, named by Windows, else by their id; auto, duplicates and other outputs left out");
            Assert(AudioOutput.Devices("not json", "wasapi").Count == 0 && AudioOutput.Devices(null, "wasapi").Count == 0 && AudioOutput.Devices("""{"a":1}""", "wasapi").Count == 0, "An unreadable list: no device");
            Assert(AudioOutput.Device("wasapi/{0.0.0.00000000}.{a1}", devices) == "wasapi/{0.0.0.00000000}.{a1}" && AudioOutput.Device("wasapi/gone", devices) == AudioOutput.Default && AudioOutput.Device("", devices) == AudioOutput.Default, "The device chosen while plugged in, else Windows' default");
            Assert(!AudioOutput.Chosen(null) && !AudioOutput.Chosen("") && !AudioOutput.Chosen(AudioOutput.Default) && AudioOutput.Chosen("wasapi/gone") && AudioOutput.Device(null, devices) == AudioOutput.Default,
                "Windows' default: the player starts without listing the devices (2026-12-06)");
            settings.AudioChannels = "5.1,stereo"; settings.AudioPassthrough = AudioOutput.Optical;
            var options = AudioOutput.Options(settings).ToDictionary(x => x.Name, x => x.Value);
            Assert(options["audio-channels"] == "5.1,stereo" && options["audio-spdif"] == "ac3,dts", "5.1 at most; an optical cable carries Dolby Digital and DTS only");
            Assert(AudioOutput.Codecs(AudioOutput.Hdmi) == "ac3,eac3,dts-hd,truehd" && AudioOutput.Codecs("x") is null && AudioOutput.KnownChannels("9.1") == AudioOutput.AutoChannels, "HDMI: TrueHD and DTS-HD too; unknown choices are the defaults");
            foreach (var (channels, count, mask) in new[] { (AudioOutput.AutoChannels, 2, 0x3), ("stereo", 2, 0x3), ("5.1,stereo", 6, 0x3F), ("7.1,5.1,stereo", 8, 0x63F) })
            {
                var (wav, speakers) = AudioOutput.TestSound(channels);
                var step = (int)(AudioOutput.TestRate * AudioOutput.TestStep.TotalSeconds);
                Assert(speakers.Count == count && System.Text.Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && BitConverter.ToInt32(wav, 4) == wav.Length - 8 && BitConverter.ToUInt16(wav, 20) == 0xFFFE && BitConverter.ToUInt16(wav, 22) == count && BitConverter.ToInt32(wav, 24) == AudioOutput.TestRate && BitConverter.ToInt32(wav, 40) == mask && BitConverter.ToInt32(wav, 64) == wav.Length - 68 && wav.Length - 68 == step * count * count * 2,
                    $"{channels}: a WAV of {count} speakers with their layout, one step each");
                short Sample(int frame, int channel) => BitConverter.ToInt16(wav, 68 + (frame * count + channel) * 2);
                int Loudest(int frame) => Enumerable.Range(0, count).OrderByDescending(c => Math.Abs((int)Sample(frame, c))).First();
                Assert(Enumerable.Range(0, count).All(c => Loudest(c * step + 9013) == c && Enumerable.Range(0, count).Where(o => o != c).All(o => Sample(c * step + 9013, o) == 0)), $"{channels}: each speaker alone, in turn");
                Assert(Sample(0, 0) == 0 && Enumerable.Range(0, count * step).Max(f => Math.Abs((int)Sample(f, f / step))) < short.MaxValue / 2, $"{channels}: starts from silence, never loud");
            }
            Assert(AudioOutput.TestSound("stereo").Speakers.SequenceEqual(["gauche", "droite"]) && AudioOutput.TestSound("5.1,stereo").Speakers[3] == "caisson de basses", "Speakers named in the order heard");
            Assert(AudioOutput.Shown("Ampli", "spdif-ac3", "stereo") == "Ampli · vers l’ampli, sans décodage" && AudioOutput.Shown("Casque", "floatp", "stereo") == "Casque · stéréo"
                && AudioOutput.Shown("TV", "s16", "5.1") == "TV · 5.1" && AudioOutput.Shown("Par défaut du Mac", null, null) == "Par défaut du Mac", "Informations: the device, then undecoded or its channels");
            return Task.CompletedTask;
        });
        await Test("Qualité : profil de mpv, demande à PlaybackInfo, adresses sans jeton", () =>
        {
            var body = ServerStreams.Request("user-1", 6_000_000, 90, null, null, null);
            var profile = body["DeviceProfile"]!;
            Assert(body["MaxStreamingBitrate"]!.GetValue<long>() == 6_000_000 && profile["MaxStreamingBitrate"]!.GetValue<long>() == 6_000_000, "The bitrate, twice");
            Assert(body["StartTimeTicks"]!.GetValue<long>() == 900_000_000 && body["SubtitleStreamIndex"]!.GetValue<int>() == -1 && body["AudioStreamIndex"] is null && body["MediaSourceId"] is null, "Start, no picture subtitles burned by default");
            Assert(profile["DirectPlayProfiles"]!.AsArray().Count == 2 && profile["DirectPlayProfiles"]![0]!["Container"] is null, "Every file as it is");
            var conversion = profile["TranscodingProfiles"]![0]!;
            Assert(conversion["Protocol"]!.GetValue<string>() == "hls" && conversion["Container"]!.GetValue<string>() == "ts" && conversion["VideoCodec"]!.GetValue<string>() == "h264", "HLS in TS, H.264");
            var subtitles = profile["SubtitleProfiles"]!.AsArray().Select(x => (x!["Format"]!.GetValue<string>(), x["Method"]!.GetValue<string>())).ToList();
            Assert(subtitles.Contains(("ass", "Embed")) && subtitles.Contains(("ass", "External")) && subtitles.Contains(("pgssub", "Encode")) && !subtitles.Contains(("ass", "Encode")), "Text beside, pictures burned");
            var asked = ServerStreams.Request("user-1", 3_000_000, 0, 2, 3, "source-1");
            Assert(asked["AudioStreamIndex"]!.GetValue<int>() == 2 && asked["SubtitleStreamIndex"]!.GetValue<int>() == 3 && asked["MediaSourceId"]!.GetValue<string>() == "source-1", "Tracks asked");
            Assert(ServerStreams.WithoutKey("/videos/a/master.m3u8?DeviceId=d&ApiKey=secret&api_key=other&TranscodeReasons=ContainerBitrateExceedsLimit") == "/videos/a/master.m3u8?DeviceId=d&TranscodeReasons=ContainerBitrateExceedsLimit", "No token");
            Assert(ServerStreams.WithoutKey("/x?ApiKey=secret") == "/x" && ServerStreams.WithoutKey("/x") == "/x", "Only the token");
            Assert(string.Join("+", ServerStreams.Reasons("/v?TranscodeReasons=ContainerBitrateExceedsLimit%2CAudioCodecNotSupported")) == "ContainerBitrateExceedsLimit+AudioCodecNotSupported" && ServerStreams.Reasons(null).Count == 0, "Reasons");
            return Task.CompletedTask;
        });
        await Test("Qualité : fichier tel quel à la maison, conversion loin, débit mesuré une fois, pistes de la série (Jellyfin simulé)", async () =>
        {
            // Jellyfin's default picture subtitles, drawn in until the file is named (-1: none).
            var requests = new List<JsonNode>(); var measures = 0; var jellyfinDraws = -1;
            var handler = new Handler(async request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/Playback/BitrateTest", StringComparison.Ordinal)) { measures++; return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4_000_000]) }; }
                if (!path.EndsWith("/PlaybackInfo", StringComparison.Ordinal) || request.Method != HttpMethod.Post) return new HttpResponseMessage(HttpStatusCode.NotFound);
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!; requests.Add(body);
                // As Jellyfin 12.1: the tracks asked are read only for the file named (MediaSourceId), its own default ones before.
                var named = body["MediaSourceId"]?.GetValue<string>() == "source-1";
                var bitrate = body["MaxStreamingBitrate"]!.GetValue<long>(); var audio = named ? body["AudioStreamIndex"]?.GetValue<int>() ?? 1 : 1; var burn = named ? body["SubtitleStreamIndex"]!.GetValue<int>() : jellyfinDraws;
                var direct = bitrate >= 25_000_000;
                return JsonResponse(Answer(direct, direct ? null : $"/videos/item-1/master.m3u8?DeviceId=device&MediaSourceId=source-1&VideoCodec=h264&AudioStreamIndex={audio}" + (burn >= 0 ? $"&SubtitleStreamIndex={burn}" : "") + "&SubtitleMethod=Encode&PlaySessionId=session-2&ApiKey=secret&TranscodeReasons=ContainerBitrateExceedsLimit"));
            });
            var item = new MediaItem { Id = "item-1", Name = "Film", Type = "Movie" };
            Task<bool> Here(string path) => Task.FromResult(path == "/media/film.mkv");

            using (var home = new JellyfinClient(new("http://127.0.0.1:8096/", "user-1", "Alice", "secret", "device"), handler))
            {
                var file = await ServerStreams.OpenAsync(home, new ConnectionSpeed(), StreamQuality.Auto, item, new(0), "jpn,fre,eng", Here);
                Assert(!file.Converted && file.Location == "/media/film.mkv" && file.Authorization is null && file.PlayMethod == "DirectPlay" && measures == 0, $"At home, this computer's file: {file.Location}");
                var stream = await ServerStreams.OpenAsync(home, new ConnectionSpeed(), StreamQuality.Max, item, new(0), "jpn,fre,eng", _ => Task.FromResult(false));
                Assert(!stream.Converted && stream.Location == "http://127.0.0.1:8096/Videos/item-1/stream?static=true&mediaSourceId=source-1" && stream.Authorization!.Contains("Token=\"secret\"", StringComparison.Ordinal), $"The file as it is from Jellyfin: {stream.Location}");
            }
            using var away = new JellyfinClient(new("http://jellyfin.example.com/jellyfin/", "user-1", "Alice", "secret", "device"), handler);
            requests.Clear();
            var converted = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(42), "jpn,eng,fre", Here);
            Assert(converted.Converted && converted.PlayMethod == "Transcode" && converted.Bitrate == 3_000_000 && converted.Audio == 1 && converted.Burned is null && measures == 0, "Converted under the bitrate chosen, nothing measured");
            Assert(converted.Location.StartsWith("http://jellyfin.example.com/jellyfin/videos/item-1/master.m3u8?", StringComparison.Ordinal) && !converted.Location.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) && converted.Authorization is not null, $"On the server, under its path, without the token: {converted.Location}");
            Assert(converted.PlaySessionId == "session-2" && string.Join(",", converted.Reasons) == "ContainerBitrateExceedsLimit" && requests.Count == 1 && requests[0]["StartTimeTicks"]!.GetValue<long>() == 420_000_000, "One request, its session and reasons");

            // « Automatique » away from home: measured once for both titles, the file as it is when the line holds it.
            var speed = new ConnectionSpeed(); requests.Clear();
            var fast = await ServerStreams.OpenAsync(away, speed, StreamQuality.Auto, item with { MediaSources = [new() { Id = "source-1", Bitrate = 10_000_000 }] }, new(0), "jpn,fre,eng", Here);
            var again = await ServerStreams.OpenAsync(away, speed, StreamQuality.Auto, item with { MediaSources = [new() { Id = "source-1", Bitrate = 10_000_000 }] }, new(0), "jpn,fre,eng", Here);
            Assert(measures == 1 && speed.Last is { Speed: > 15_000_000 } && !fast.Converted && !again.Converted && requests[0]["MaxStreamingBitrate"]!.GetValue<long>() == StreamQuality.FullBitrate, $"Measured once ({measures}), full quality: {requests[0]["MaxStreamingBitrate"]}");

            // A conversion carries the series' audio, and its picture subtitles drawn in; the languages otherwise.
            requests.Clear();
            var memory = new TrackMemory("fre", null, true, "fre", null, false);
            var remembered = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0, Memory: memory), "jpn,eng", Here);
            Assert(remembered.Audio == 2 && remembered.Burned == 3 && requests.Count == 2 && requests[1]["AudioStreamIndex"]!.GetValue<int>() == 2 && requests[1]["SubtitleStreamIndex"]!.GetValue<int>() == 3, $"Asked again with the series' tracks: {remembered.Audio}, {remembered.Burned}, {requests.Count} requests");
            requests.Clear();
            var english = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0), "jpn,eng,fre", Here);
            Assert(english.Audio == 1 && english.Burned is null && requests.Count == 1, "The settings' first language there: Jellyfin's choice already");
            requests.Clear();
            var chosen = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0, Audio: 2, Burn: -1, Memory: memory), "jpn,eng", Here);
            Assert(chosen.Audio == 2 && chosen.Burned is null && requests.Count == 2 && requests[1]["MediaSourceId"]!.GetValue<string>() == "source-1" && requests[1]["AudioStreamIndex"]!.GetValue<int>() == 2 && requests[1]["SubtitleStreamIndex"]!.GetValue<int>() == -1,
                "Tracks chosen in the player win over the memory, asked again for the file named");

            // A file whose default subtitles are pictures: Jellyfin draws them in while the file is not named, whatever is
            // asked (12.1). Said in the menu, and taken off or changed when asked: the menu said none, and they stayed.
            jellyfinDraws = 3; requests.Clear();
            var film = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0), "jpn,eng,fre", Here);
            Assert(film.Audio == 1 && film.Burned == 3 && requests.Count == 1, $"A film: Jellyfin's own picture subtitles, said in the menu ({film.Burned}, {requests.Count} requests)");
            requests.Clear();
            var off = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0, Burn: -1), "jpn,eng,fre", Here);
            Assert(off.Burned is null && requests.Count == 2 && requests[1]["MediaSourceId"]!.GetValue<string>() == "source-1" && requests[1]["SubtitleStreamIndex"]!.GetValue<int>() == -1,
                $"Turned off: asked again for the file named, none drawn ({off.Burned}, {requests.Count} requests)");
            requests.Clear();
            var quiet = new TrackMemory("eng", null, false, null, null, false);
            var episode = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0, Memory: quiet), "jpn,eng", Here);
            Assert(episode.Audio == 1 && episode.Burned is null && requests.Count == 2, $"A series that turned subtitles off: none drawn ({episode.Burned}, {requests.Count} requests)");
            Assert(ServerStreams.Drawn("/v/master.m3u8?AudioStreamIndex=2&SubtitleMethod=Encode") is null && ServerStreams.Drawn("/v?SubtitleStreamIndex=3&SubtitleMethod=Encode") == 3
                && ServerStreams.Drawn("/v?SubtitleStreamIndex=4&SubtitleMethod=Hls") is null && ServerStreams.Drawn(null) is null, "Drawn in: Encode with an index only");
        });
        await Test("Qualité : un film en plusieurs versions joue son propre fichier, celui dont Jellyfin compte la progression (Jellyfin 10.9 et 10.10 répondent la plus large d’abord)", async () =>
        {
            var asked = new List<string?>();
            var handler = new Handler(async request =>
            {
                if (!request.RequestUri!.AbsolutePath.EndsWith("/PlaybackInfo", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
                var only = body["MediaSourceId"]?.GetValue<string>(); asked.Add(only);
                var direct = body["MaxStreamingBitrate"]!.GetValue<long>() >= 50_000_000;
                // As Jellyfin 10.9.11 and 10.10.7 answer for « Deux Montages (2014) »: the wider « Version longue » before the
                // title's own « Cinema », whose length, progress and « watched » Jellyfin keeps (12.1 answers the title's own first).
                (string Id, object Source) Version(string id, string file, long bitrate) => (id, new
                {
                    Id = id, Protocol = "File", Path = file, Bitrate = bitrate, SupportsDirectPlay = direct, DefaultAudioStreamIndex = 1, MediaStreams = Streams,
                    TranscodingUrl = direct ? null : $"/videos/film/master.m3u8?DeviceId=device&MediaSourceId={id}&PlaySessionId=session-3&TranscodeReasons=ContainerBitrateExceedsLimit",
                });
                var versions = new[] { Version("long", "/media/Deux Montages (2014) - Version longue.mkv", 40_000_000), Version("film", "/media/Deux Montages (2014) - Cinema.mkv", 30_000_000) };
                return JsonResponse(new { PlaySessionId = "session-3", MediaSources = versions.Where(x => only is null || x.Id == only).Select(x => x.Source).ToArray() });
            });
            var item = new MediaItem { Id = "film", Name = "Deux Montages", Type = "Movie" };
            using var home = new JellyfinClient(new("http://127.0.0.1:8096/", "user-1", "Alice", "secret", "device"), handler);
            var file = await ServerStreams.OpenAsync(home, new ConnectionSpeed(), StreamQuality.Max, item, new(0), "eng", _ => Task.FromResult(false));
            Assert(file.Source.Id == "film" && file.Location == "http://127.0.0.1:8096/Videos/film/stream?static=true&mediaSourceId=film", $"The title's own file, as it is: {file.Source.Id}, {file.Location}");
            using var away = new JellyfinClient(new("http://jellyfin.example.com/", "user-1", "Alice", "secret", "device"), handler);
            asked.Clear();
            var converted = await ServerStreams.OpenAsync(away, new ConnectionSpeed(), "3000000", item, new(0), "eng", _ => Task.FromResult(false));
            Assert(converted.Converted && converted.Source.Id == "film" && converted.Location.Contains("MediaSourceId=film", StringComparison.Ordinal) && asked.Skip(1).All(x => x == "film"),
                $"Its conversion, asked again for it alone: {converted.Location}, {string.Join(",", asked.Select(x => x ?? "-"))}");
            var described = item with { MediaSources = [new() { Id = "long", Bitrate = 40_000_000 }, new() { Id = "film", Bitrate = 30_000_000, Path = "/media/Deux Montages (2014) - Cinema.mkv" }] };
            Assert(described.OwnSource?.Path == "/media/Deux Montages (2014) - Cinema.mkv" && MediaSource.Own(described.MediaSources, "FILM")?.Id == "film" && MediaSource.Own([], "film") is null,
                "The title's page and its copy describe that file too");
        });
        await Test("Qualité : des sous-titres en images posés à côté du film (.sup) ne le font pas convertir en entier", async () =>
        {
            // As Jellyfin 10.9.11, 10.11.11 and 12.1 answer (2026-12-26): until the file is named, it draws the file beside the
            // film into a conversion, whatever is asked; the file named, the film as it is. 10.9 does not serve a .sup.
            var asked = new List<(string? Source, int Burned)>(); var serves = true; var bitrateFits = true;
            var handler = new Handler(async request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/Stream.pgssub", StringComparison.Ordinal))
                    return new HttpResponseMessage(serves && request.RequestUri.AbsolutePath == "/Videos/film/film/Subtitles/0/0/Stream.pgssub" ? HttpStatusCode.OK : HttpStatusCode.BadRequest);
                if (!request.RequestUri.AbsolutePath.EndsWith("/PlaybackInfo", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
                var named = body["MediaSourceId"]?.GetValue<string>(); var burned = body["SubtitleStreamIndex"]!.GetValue<int>(); asked.Add((named, burned));
                var draws = named is null ? 0 : burned; var direct = draws < 0 && bitrateFits;
                return JsonResponse(new
                {
                    PlaySessionId = "session-4",
                    MediaSources = new[] { new
                    {
                        Id = "film", Protocol = "File", Path = "/media/Film.mkv", Bitrate = 8_000_000, SupportsDirectPlay = direct, DefaultAudioStreamIndex = 2,
                        MediaStreams = new object[]
                        {
                            new { Index = 0, Type = "Subtitle", Codec = "PGSSUB", Language = "eng", IsExternal = true, IsTextSubtitleStream = false, DeliveryMethod = "Encode", Path = "/media/Film.en.sup" },
                            new { Index = 1, Type = "Video", Codec = "h264" }, new { Index = 2, Type = "Audio", Codec = "aac", Language = "eng" },
                        },
                        TranscodingUrl = direct ? null : "/videos/film/master.m3u8?MediaSourceId=film&AudioStreamIndex=2" + (draws >= 0 ? $"&SubtitleStreamIndex={draws}&SubtitleMethod=Encode" : "") + "&TranscodeReasons=SubtitleCodecNotSupported",
                    } },
                });
            });
            var item = new MediaItem { Id = "film", Name = "Film", Type = "Movie" };
            using var client = new JellyfinClient(new("http://192.168.1.42:8096/", "user-1", "Alice", "secret", "device"), handler);
            Task<ServerStream> Open(StreamWish wish) { asked.Clear(); return ServerStreams.OpenAsync(client, new ConnectionSpeed(), StreamQuality.Max, item, wish, "eng", _ => Task.FromResult(false)); }
            string Said(ServerStream x) => $"converted {x.Converted}, drawn {x.Burned}, asked {string.Join(" ", asked)}";
            var film = await Open(new(0));
            Assert(!film.Converted && film.Burned is null && asked.SequenceEqual([(null, -1), ("film", -1)]), "The film as it is: " + Said(film));
            Assert(ServerStreams.Beside(film.Source, converted: false).Single() is { Stream.Index: 0, Path: "/Videos/film/film/Subtitles/0/0/Stream.pgssub" }, "Its subtitles beside it, for the menu");
            var memory = new TrackMemory("eng", null, true, "eng", null, false);
            var again = await Open(new(0, Memory: memory));
            Assert(!again.Converted, "The same with the series' own choice: " + Said(again));
            // Its bitrate does not fit: a conversion anyway, with the subtitles drawn in.
            bitrateFits = false; var narrow = await Open(new(0));
            Assert(narrow.Converted && narrow.Burned == 0 && ServerStreams.Beside(narrow.Source, converted: true).Any() is false, "Converted for another reason: drawn in as before: " + Said(narrow));
            // Jellyfin 10.9 and 10.10: drawn in, rather than lost.
            bitrateFits = true; serves = false; var old = await Open(new(0));
            Assert(old.Converted && old.Burned == 0, "Not served: drawn in as before: " + Said(old));
            var none = await Open(new(0, Burn: -1));
            Assert(!none.Converted && none.Burned is null, "Turned off: the film as it is: " + Said(none));
        });
        await Test("Qualité : sous-titres d’une conversion (à côté, sans jeton, sur ce serveur) et choix de départ", () =>
        {
            var source = Source();
            var beside = ServerStreams.Beside(source, converted: true).ToList();
            Assert(beside.Count == 1 && beside[0].Stream.Index == 4 && beside[0].Path == "/Videos/item-1/source-1/Subtitles/4/0/Stream.subrip", $"Text tracks of this server only, no token: {string.Join(", ", beside.Select(x => x.Path))}");
            Assert(!ServerStreams.Beside(source, converted: false).Any(), "The file as it is: its external files only");
            // An account without the right to convert, from 30 s: Jellyfin cuts the file's subtitle at that start (12.1).
            var external = source with { MediaStreams = [.. source.MediaStreams, new MediaStream { Index = 6, Type = "Subtitle", Codec = "subrip", IsExternal = true, IsTextSubtitleStream = true, DeliveryMethod = "External", DeliveryUrl = "/Videos/item-1/source-1/Subtitles/6/300000000/Stream.subrip?ApiKey=secret" }] };
            var own = ServerStreams.Beside(external, converted: false).Single();
            Assert(own.Path == "/Videos/item-1/source-1/Subtitles/6/0/Stream.subrip", $"The file as it is: its subtitle from its own start, {own.Path}");
            Assert(ServerStreams.Picture(source.MediaStreams[3]) && !ServerStreams.Picture(source.MediaStreams[4]), "PGS is a picture");
            var tracks = MpvLists.Tracks(ServerStreams.TrackList(source));
            Assert(tracks.Count(t => t.Type == "audio") == 2 && tracks.Count(t => t.Type == "sub") == 3 && tracks[1].Id == "2" && tracks[1].Label.Contains("Français", StringComparison.Ordinal), $"The menu's tracks: {string.Join(", ", tracks.Select(t => t.Id + " " + t.Label))}");
            Assert(ServerStreams.SubtitleFor(source, 1, "fre,eng") is null, "English audio: neither the French forced ones nor the English ones");
            var full = source with { MediaStreams = [.. source.MediaStreams, new MediaStream { Index = 6, Type = "Subtitle", Codec = "subrip", Language = "fre", IsTextSubtitleStream = true, DeliveryMethod = "External" }] };
            Assert(ServerStreams.SubtitleFor(full, 1, "fre,eng") == 6, "English audio: the full French subtitles");
            Assert(ServerStreams.SubtitleFor(source, 2, "fre,eng") == 4 && ServerStreams.SubtitleFor(source, 2, "eng,fre") == 5, "French audio: forced French ones only, or for a Mira in English the English ones");
            Assert(ServerStreams.SubtitleFor(source with { MediaStreams = [.. source.MediaStreams.Where(s => s.Index != 4)] }, 2, "fre") is null, "French audio, no forced ones: none");
            Assert(ServerStreams.AudioFor(source, null, "fre,eng") == 2 && ServerStreams.AudioFor(source, null, "jpn") == 1, "Audio by the languages, else Jellyfin's default");
            return Task.CompletedTask;
        });
        await Test("Sous-titres au départ : rien dans sa propre langue sauf les forcés, sinon la première langue réglée qui en a de complets, conversion et mpv (tests/fixtures/subtitle-start.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "subtitle-start.json")))!;
            var cases = fixture["cases"]!.AsArray();
            Assert(cases.Count > 10, "The shared cases");
            // Those with titles apart: « Signs & Songs », which files do not mark as forced, is not a full track.
            var titled = fixture["titled"]!.AsArray();
            Assert(titled.Count > 5, "The shared cases with titles");
            foreach (var row in cases.Concat(titled))
            {
                var (name, order, audio) = (row!["name"]!.GetValue<string>(), row["order"]!.GetValue<string>(), row["audio"]?.GetValue<string>());
                var subtitles = row["subtitles"]!.AsArray().Select((x, i) => new StartSubtitles.Track((10 + i).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    x!["lang"]?.GetValue<string>(), x["forced"]?.GetValue<bool>() == true, x["default"]?.GetValue<bool>() == true, x["title"]?.GetValue<string>())).ToList();
                var expected = row["expected"];
                var (decided, id) = StartSubtitles.Choose(subtitles, audio, order);
                var player = expected?.GetValueKind() == JsonValueKind.String;
                var wanted = expected?.GetValueKind() == JsonValueKind.Number ? (10 + expected.GetValue<int>()).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                Assert(decided == !player && id == wanted, $"{name}: {decided} {id}");
                // The same file in a conversion (Jellyfin's indexes), and in mpv (its track-list, text files beside it).
                var source = new MediaSource
                {
                    Id = "source-1",
                    MediaStreams = [new MediaStream { Index = 1, Type = "Audio", Language = audio }, .. subtitles.Select(t => new MediaStream { Index = int.Parse(t.Id, System.Globalization.CultureInfo.InvariantCulture), Type = "Subtitle", Codec = "subrip", Language = t.Language, Title = t.Title, IsForced = t.Forced, IsDefault = t.Default, IsTextSubtitleStream = true })],
                };
                Assert(ServerStreams.SubtitleFor(source, 1, order)?.ToString(System.Globalization.CultureInfo.InvariantCulture) == wanted, $"{name}, converted: {ServerStreams.SubtitleFor(source, 1, order)}");
                var list = new JsonArray(new JsonObject { ["id"] = 1, ["type"] = "audio", ["lang"] = audio, ["selected"] = true });
                foreach (var t in subtitles) list.Add(new JsonObject { ["id"] = int.Parse(t.Id, System.Globalization.CultureInfo.InvariantCulture), ["type"] = "sub", ["lang"] = t.Language, ["title"] = t.Title, ["default"] = t.Default, ["external"] = true, ["external-filename"] = $"http://jellyfin.example/Videos/item-1/source-1/Subtitles/{t.Id}/0/Stream.srt" });
                var forcedFiles = subtitles.Where(t => t.Forced).Select(t => $"http://jellyfin.example/Videos/item-1/source-1/Subtitles/{t.Id}/0/Stream.srt").ToList();
                var sid = StartSubtitles.ForMpv(list.ToJsonString(), order, forcedFiles);
                Assert(sid == (player ? null : wanted ?? "no"), $"{name}, mpv: {sid ?? "mpv's own choice"}");
            }
            Assert(StartSubtitles.ForMpv("not json", "eng") is null && StartSubtitles.ForMpv(null, "eng") is null, "mpv's list unread: mpv's own choice");
            Assert(StartSubtitles.ForMpv("""[{"id":1,"type":"audio","lang":"eng","selected":true},{"id":1,"type":"sub","lang":"eng","forced":true},{"id":2,"type":"sub","lang":"eng"}]""", "eng,fre") == "1",
                "A forced track mpv knows itself (its file's flag)");
            return Task.CompletedTask;
        });
        await Test("Qualité : pistes d’une conversion dans le menu (une piste audio, texte à côté, images incrustées)", () =>
        {
            var stream = new ServerStream(Source(), "session-2", "http://jellyfin.example/videos/item-1/master.m3u8", "auth", true, 1, null, 3_000_000, ["ContainerBitrateExceedsLimit"]);
            var tracks = new ConvertedTracks(stream);
            Assert(string.Join(",", tracks.Audio.Select(t => t.Id)) == "1,2" && string.Join(",", tracks.Subtitles.Select(t => t.Id)) == "3,4,5", "The source's tracks, by Jellyfin's index");
            Assert(tracks.IsPicture(3) && !tracks.IsPicture(4) && tracks.Path(4) == "/Videos/item-1/source-1/Subtitles/4/0/Stream.subrip" && tracks.Path(3) is null && tracks.Path(5) is null, "Pictures drawn in, text beside (this server only)");
            Assert(tracks.StartText(null, "fre,eng") is null && new ConvertedTracks(stream with { Audio = 2 }).StartText(null, "fre,eng") == 4 && tracks.MpvId(4) is null, "Starts with the settings' languages");
            tracks.Added(4, "1");
            Assert(tracks.MpvId(4) == "1" && tracks.Shown("1") == 4 && tracks.Shown("no") is null && !tracks.ShowsOther("1") && tracks.ShowsOther("2") && !tracks.ShowsOther("no"), "mpv's id, and a file of the person's");
            // Two asked for one after the other and arrived together: each its own, whatever mpv shows.
            string english = "http://jellyfin.example/Videos/item-1/source-1/Subtitles/5/0/Stream.subrip", french = "http://jellyfin.example/Videos/item-1/source-1/Subtitles/4/0/Stream.subrip";
            var list = $$"""[{"id":1,"type":"video","selected":true},{"id":1,"type":"audio"},{"id":1,"type":"sub","external":true,"external-filename":"{{english}}"},{"id":2,"type":"sub","external":true,"external-filename":"{{french}}","selected":true}]""";
            Assert(ConvertedTracks.IdOf(list, english) == "1" && ConvertedTracks.IdOf(list, french) == "2", "Each text track by the address it was asked at");
            Assert(ConvertedTracks.IdOf(list, french + "x") is null && ConvertedTracks.IdOf(null, french) is null && ConvertedTracks.IdOf("{", french) is null, "No such track, no list");
            // A subtitle file kept on Jellyfin meanwhile: listed first, it moves every number. The menu follows, what mpv
            // shows stays under its new number, and the new file can be fetched too.
            MediaStream[] since = [new() { Index = 0, Type = "Subtitle", Codec = "subrip", Language = "spa", IsExternal = true, IsTextSubtitleStream = true, Path = "/media/Film.es.srt" },
                .. stream.Source.MediaStreams.Select(s => s with { Index = s.Index + 1, DeliveryUrl = null, DeliveryMethod = null })];
            var moved = new ConvertedTracks(stream with { Burned = 3 }).Renumbered("item-1", since); var also = tracks.Renumbered("item-1", since);
            Assert(string.Join(",", also.Audio.Select(t => t.Id)) == "2,3" && string.Join(",", also.Subtitles.Select(t => t.Id)) == "0,4,5,6" && also.Stream.Audio == 2 && moved.Stream.Burned == 4 && moved.Shown("no") == 4, "Every track under its number of now");
            Assert(also.Path(5) == "/Videos/item-1/source-1/Subtitles/5/0/Stream.subrip" && also.Path(0) == "/Videos/item-1/source-1/Subtitles/0/0/Stream.srt" && also.Path(6) is null && also.IsPicture(4), $"Fetched at the address of now: {also.Path(5)} {also.Path(0)} {also.Path(6)}");
            Assert(also.MpvId(5) == "1" && also.MpvId(4) is null && also.Shown("1") == 5, "What mpv has, under its new number");
            // A pause Jellyfin ends its conversion in: lost only when its address names tracks by numbers they no longer have.
            var (longPause, back) = (ConvertedTracks.LongestPause, also.Renumbered("item-1", stream.Source.MediaStreams));
            Assert(!tracks.LostAfter(longPause * 10) && also.LostAfter(longPause) && !also.LostAfter(longPause - TimeSpan.FromSeconds(1)) && moved.LostAfter(longPause) && longPause < TimeSpan.FromSeconds(60), "A long pause after a file was added");
            Assert(!back.LostAfter(longPause * 10) && also.Renumbered("item-1", since).LostAfter(longPause) && !new ConvertedTracks(also.Stream).LostAfter(longPause * 10), "The file gone again, or the conversion opened again: its numbers are right");
            var memory = tracks.Remember("1");
            Assert(memory is { Audio: "eng", Subtitles: true, Subtitle: "fre", Forced: true } && tracks.Remember("2") is null && tracks.Remember("no") is { Subtitles: false }, $"Kept for the series: {memory}");
            Assert(tracks.StartText(memory, "eng") == 4 && tracks.StartText(memory! with { Subtitles = false }, "fre") is null, "The series' text subtitles, or none");
            Assert(tracks.StartText(new TrackMemory("eng", null, true, "fre", null, false), "fre") is null, "The series' pictures, not drawn in: none rather than other ones");
            var burned = new ConvertedTracks(stream with { Burned = 3 });
            Assert(burned.Shown("no") == 3 && burned.StartText(null, "fre") is null && burned.Remember("no") is { Subtitles: true, Subtitle: "fre", Forced: false }, "Pictures drawn in: shown, kept, no text over them");
            // « C » back on: the pictures drawn in before (they had come back as text that does not exist), a text track,
            // never another title's track nor one that cannot show.
            Assert(tracks.Back(3) == 3 && tracks.Back(4) == 4 && tracks.Back(null) == 4 && tracks.Back(99) == 4 && tracks.Back(5) == 4, $"C back on: {tracks.Back(3)} {tracks.Back(null)} {tracks.Back(99)} {tracks.Back(5)}");
            var pictures = new ConvertedTracks(stream with { Source = stream.Source with { MediaStreams = [.. stream.Source.MediaStreams.Where(s => s.Index != 4)] } });
            Assert(pictures.Back(null) == 3 && pictures.Back(99) == 3 && new ConvertedTracks(stream with { Source = stream.Source with { MediaStreams = [.. stream.Source.MediaStreams.Where(s => s.Type != "Subtitle")] } }).Back(null) is null, "Only pictures: drawn in; none: none");
            Assert(StreamQuality.Describe(stream) == "Converti par Jellyfin · jusqu’à 3 Mb/s · débit au-dessus de la qualité choisie" && StreamQuality.Describe(stream with { Converted = false }) == "Fichier tel quel", StreamQuality.Describe(stream));
            return Task.CompletedTask;
        });
        await Test("Qualité : le fichier de sous-titres affiché revient avec la qualité d'origine, gardé sur Jellyfin ou non (Dell, 2026-12-27)", () =>
        {
            MediaStream[] streams = [.. Source().MediaStreams, new() { Index = 9, Type = "Subtitle", Codec = "subrip", Language = "eng", IsExternal = true, IsTextSubtitleStream = true, Path = "/media/Film.mine.srt" }];
            var stream = new ServerStream(Source() with { MediaStreams = [.. streams] }, "session-2", "http://jellyfin.example/videos/item-1/master.m3u8", "auth", true, 2, null, 3_000_000, []);
            // Back on the file itself: its English track first, then the files beside it.
            string List(string file) => $$"""[{"id":1,"type":"audio","lang":"eng"},{"id":2,"type":"audio","lang":"fre"},{"id":1,"type":"sub","lang":"eng"},{"id":2,"type":"sub","external":true,"external-filename":"{{file}}"}]""";
            var tracks = new ConvertedTracks(stream); tracks.Added(4, "1");
            // Loaded from this PC, in no list of Jellyfin's: the audio stays the one chosen, and the file shows again.
            var mine = new BesideSubtitles(); mine.Loaded("2", @"D:\Subs\mine.srt");
            var shown = mine.Shown("2", tracks); var memory = tracks.Playing("2");
            Assert(memory is { Audio: "fre", Subtitles: true, Subtitle: null } && tracks.Remember("2") is null, $"The audio playing, nothing kept for the series: {memory}");
            mine.Opened(List("D:/Subs/mine.srt"), []);
            Assert(SeriesTracks.Choose(List("D:/Subs/mine.srt"), memory!) == ("2", null) && mine.Again(List("D:/Subs/mine.srt"), shown, null) == "2", "This PC's file");
            // Kept on Jellyfin: one of the conversion's tracks, found again by its path, never the first of its language.
            var kept = new BesideSubtitles(); tracks.Added(9, "3"); shown = kept.Shown("3", tracks);
            Assert(shown.Path == "/media/Film.mine.srt", $"Its path on the server: {shown}");
            const string address = "http://jellyfin.example/Videos/item-1/source-1/Subtitles/9/0/Stream.srt";
            kept.Opened(List(address), [(address, streams[^1])]);
            Assert(kept.Again(List(address), shown, null) == "2", "Jellyfin's file");
            // A track of the video, pictures drawn in or none: as before.
            Assert(kept.Shown("1", tracks) is { Path: null, File: null } && tracks.Beside("no") is null && new ConvertedTracks(stream with { Burned = 9 }).Beside("no") is null && tracks.Playing("no") is { Audio: "fre", Subtitles: false }, "The others");
            return Task.CompletedTask;
        });
        await Test("Coupure : un flux arrêté avant la fin est attendu puis rouvert une fois, jamais « vu »", () =>
        {
            Assert(StreamRecovery.CutShort(27.4, 40) && !StreamRecovery.CutShort(39.2, 40) && !StreamRecovery.CutShort(10, 0), "Before 90 % of the title: a cut");
            Assert(StreamRecovery.FileCut(eof: true, stream: false, live: false, steady: true, 18, 60) && !StreamRecovery.FileCut(true, false, false, true, 59.8, 60) && !StreamRecovery.FileCut(true, false, false, true, 18, 0)
                && !StreamRecovery.FileCut(true, stream: true, false, true, 18, 60) && !StreamRecovery.FileCut(true, false, live: true, true, 18, 60) && !StreamRecovery.FileCut(eof: false, false, false, true, 18, 60), "A file read here that ends at 30 %: not its end");
            Assert(!StreamRecovery.FileCut(true, false, false, steady: false, 18, 60), "Right after a seek (or paused), the time read may be the old one: the end is real");
            Assert(StreamRecovery.FileCutText.Length > 0, "The text of a file cut short");
            var recovery = new StreamRecovery();
            Assert(recovery.Step(serverUp: false) == RecoveryStep.Wait && recovery.Step(serverUp: true) == RecoveryStep.Reopen, "Silent: waited for; answering: reopened");
            recovery.Reopening(600);
            Assert(recovery.Step(true) == RecoveryStep.Fail && recovery.Step(false) == RecoveryStep.Wait, "Stopped again at once: cannot play (unless Jellyfin went silent)");
            recovery.Played(620);
            Assert(recovery.Step(true) == RecoveryStep.Fail, "20 s: not yet");
            recovery.Played(631);
            Assert(recovery.Step(true) == RecoveryStep.Reopen, "Past 30 s: the next cut is reopened again");
            recovery.Reopening(700); recovery.Reset();
            Assert(recovery.Step(true) == RecoveryStep.Reopen, "Another try starts over");
            // Jellyfin 10.10 and 10.11 restarted: their ping answers 9 s before the rest, which says 503. Never a refusal, and
            // the ones before it are forgotten; a title taken away (404) still gives up after three.
            Exception starting = new HttpRequestException("starting", null, HttpStatusCode.ServiceUnavailable), gone = new HttpRequestException("gone", null, HttpStatusCode.NotFound);
            var refused = 0;
            for (var i = 0; i < 5; i++) refused = StreamRecovery.Refusals(refused, up: true, starting);
            Assert(refused == 0 && StreamRecovery.Starting(starting) && !StreamRecovery.Starting(gone), $"Jellyfin starting counted as {refused} refusals");
            refused = StreamRecovery.Refusals(StreamRecovery.Refusals(refused, true, gone), up: false, gone);
            Assert(refused == 1 && StreamRecovery.Refusals(refused, true, starting) == 0 && StreamRecovery.Refusals(StreamRecovery.Refusals(refused, true, gone), true, gone) == StreamRecovery.RefusedLimit, "A title taken away: three refusals");
            Assert(!StreamRecovery.Stuck(TimeSpan.FromSeconds(14), moved: true) && StreamRecovery.Stuck(TimeSpan.FromSeconds(15), moved: true), "Played, then 15 s without data: stuck");
            Assert(!StreamRecovery.Stuck(TimeSpan.FromSeconds(30), moved: false) && StreamRecovery.Stuck(TimeSpan.FromSeconds(45), moved: false), "Opened or moved: 45 s");
            var session = new PlaybackSession();
            session.Begin(new MediaItem { Id = "item-1", Name = "Film" }, Source(), "session-1", 10, "Transcode");
            session.Failure = "cut"; session.Reported = true;
            session.Reopened(Source(), "session-2", "DirectPlay");
            var report = session.Report(80, false);
            Assert(report.PlaySessionId == "session-2" && report.PlayMethod == "DirectPlay" && session.Reported && session.Failure is null && session.Position == 10, "Reopened: the same playback, under its new session");
            return Task.CompletedTask;
        });
    }

    private static object Answer(bool direct, string? url) => new
    {
        PlaySessionId = "session-2",
        MediaSources = new[] { new { Id = "source-1", Protocol = "File", Path = "/media/film.mkv", Bitrate = 25_000_000, SupportsDirectPlay = direct, TranscodingUrl = url, DefaultAudioStreamIndex = 1, MediaStreams = Streams } },
    };
    private static readonly object[] Streams =
    [
        new { Index = 0, Type = "Video", Codec = "hevc" },
        new { Index = 1, Type = "Audio", Codec = "eac3", Language = "eng", Channels = 6 },
        new { Index = 2, Type = "Audio", Codec = "ac3", Language = "fre", Channels = 6 },
        new { Index = 3, Type = "Subtitle", Codec = "PGSSUB", Language = "fre", IsTextSubtitleStream = false, DeliveryMethod = "Encode" },
        new { Index = 4, Type = "Subtitle", Codec = "subrip", Language = "fre", IsTextSubtitleStream = true, IsForced = true, DeliveryMethod = "External", DeliveryUrl = "/Videos/item-1/source-1/Subtitles/4/0/Stream.subrip?ApiKey=secret" },
        new { Index = 5, Type = "Subtitle", Codec = "subrip", Language = "eng", IsTextSubtitleStream = true, DeliveryMethod = "External", DeliveryUrl = "http://elsewhere.example/x.srt" },
    ];
    private static MediaSource Source() => JsonSerializer.Deserialize<MediaSource>(JsonSerializer.Serialize(new { Id = "source-1", DefaultAudioStreamIndex = 1, MediaStreams = Streams }), Json.Options)!;
}
