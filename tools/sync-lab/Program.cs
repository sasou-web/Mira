// mira-sync-lab <server> [--titles 12] [--include a,b] [--skip a,b] [--at 8,300,720] [--ffmpeg path] [--out file.jsonl]
// MIRA_TOKEN (a session of this server's account) and MIRA_DEVICE (that session's device id) in the environment.
// For each title (one per series), each position: the reference read by ffmpeg like the extension (8 minutes around it,
// from the first other text track of the file, and from the audio), the title's own subtitles moved by 0, +3, −2.5 s,
// and the lines of another title: what the alignment finds, every number of its verdict, and whether it is right.
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core.Subtitles;

var args0 = Environment.GetCommandLineArgs().Skip(1).ToArray();
string Option(string name, string fallback) { var i = Array.IndexOf(args0, "--" + name); return i >= 0 && i + 1 < args0.Length ? args0[i + 1] : fallback; }
string[] List(string name) => Option(name, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.ToLowerInvariant()).ToArray();
var server = args0.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))?.TrimEnd('/');
var token = Environment.GetEnvironmentVariable("MIRA_TOKEN");
if (server is null || string.IsNullOrEmpty(token)) { Console.Error.WriteLine("MIRA_TOKEN=… MIRA_DEVICE=… mira-sync-lab <server> [--titles 12] [--include a] [--skip a] [--at 8,300,720] [--ffmpeg path] [--out f.jsonl]"); return 2; }
var titles = int.Parse(Option("titles", "12"), CultureInfo.InvariantCulture);
var include = List("include"); var skip = List("skip");
var positions = Option("at", "8,300,720").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
var ffmpeg = Option("ffmpeg", new[] { @"C:\Program Files\Jellyfin\Server\ffmpeg.exe", "/usr/lib/jellyfin-ffmpeg/ffmpeg", "ffmpeg" }.First(p => p == "ffmpeg" || File.Exists(p)));
var output = Option("out", "");
if (output.Length > 0) File.WriteAllText(output, "");
var shifts = new[] { 0.0, 3.0, -2.5 };
string[] Kinds = ["track", "audio", "a-new", "a-earlier"];
string[] textCodecs = ["subrip", "srt", "ass", "ssa", "webvtt", "vtt", "mov_text", "text"];

using var http = new HttpClient { BaseAddress = new Uri(server + "/"), Timeout = TimeSpan.FromMinutes(3) };
http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization",
    $"MediaBrowser Client=\"Mira sync lab\", Device=\"lab\", DeviceId=\"{Environment.GetEnvironmentVariable("MIRA_DEVICE") ?? "mira-sync-lab"}\", Version=\"1\", Token=\"{token}\"");
var me = JsonNode.Parse(await http.GetStringAsync("Users/Me"))!;
var userId = (string)me["Id"]!;
var all = JsonNode.Parse(await http.GetStringAsync($"Users/{userId}/Items?recursive=true&includeItemTypes=Episode,Movie&fields=MediaStreams,MediaSources,Path&limit=5000"))!["Items"]!.AsArray()
    .Select(x => x!).ToList();
string Group(JsonNode item) => ((string?)item["SeriesName"] ?? (string?)item["Name"] ?? "").ToLowerInvariant();
JsonNode[] Streams(JsonNode item) => item["MediaStreams"]?.AsArray().Select(x => x!).ToArray() ?? [];
bool Text(JsonNode s) => textCodecs.Contains(((string?)s["Codec"] ?? "").ToLowerInvariant());
var random = new Random(7);
var chosen = new List<(JsonNode Item, JsonNode Subtitle)>();
var seen = new HashSet<string>();
foreach (var item in all.Select(x => (x, k: random.NextDouble())).OrderBy(p => include.Any(o => Group(p.x).Contains(o, StringComparison.Ordinal)) ? 0 : 1).ThenBy(p => p.k).Select(p => p.x))
{
    var group = Group(item);
    if (seen.Contains(group) || skip.Any(o => group.Contains(o, StringComparison.Ordinal)) || (long?)item["RunTimeTicks"] is not > 0 || item["Path"] is null) continue;
    var subtitle = Streams(item).FirstOrDefault(s => (string?)s["Type"] == "Subtitle" && Text(s) && (bool?)s["IsForced"] != true);
    if (subtitle is null) continue;
    seen.Add(group); chosen.Add((item, subtitle));
    if (chosen.Count >= titles) break;
}
Console.WriteLine($"{chosen.Count} titles; ffmpeg {ffmpeg}; positions {string.Join(", ", positions)} s");

// Every title's subtitles, as the Windows app fetches them (Jellyfin's SRT of the track or of the file beside).
var texts = new Dictionary<string, List<SubtitleCue>>();
foreach (var (item, subtitle) in chosen)
{
    var source = (string?)item["MediaSources"]?[0]?["Id"] ?? (string)item["Id"]!;
    try { texts[(string)item["Id"]!] = SubtitleText.Parse(await http.GetStringAsync($"Videos/{item["Id"]}/{source}/Subtitles/{subtitle["Index"]}/0/Stream.srt")); }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { texts[(string)item["Id"]!] = []; }
}

var tally = new Dictionary<string, (int Right, int Total, int Accepted, int Others)>();
void Count(string kind, bool ok, bool isOther)
{
    var t = tally.GetValueOrDefault(kind);
    tally[kind] = isOther ? (t.Right, t.Total, t.Accepted + (ok ? 0 : 1), t.Others + 1) : (t.Right + (ok ? 1 : 0), t.Total + 1, t.Accepted, t.Others);
}
for (var n = 0; n < chosen.Count; n++)
{
    var (item, subtitle) = chosen[n];
    var id = (string)item["Id"]!;
    var name = item["SeriesName"] is { } series ? $"{series} S{item["ParentIndexNumber"]}E{item["IndexNumber"]}" : (string)item["Name"]!;
    var streams = Streams(item);
    var duration = TimeSpan.FromTicks((long)item["RunTimeTicks"]!);
    var cues = texts[id];
    var shownIndex = (int)subtitle["Index"]!;
    var shownExternal = (bool?)subtitle["IsExternal"] == true;
    // The track the extension aligns on: a full text track of the file, not the one shown.
    var track = streams.FirstOrDefault(s => (string?)s["Type"] == "Subtitle" && (bool?)s["IsExternal"] != true && (bool?)s["IsForced"] != true && Text(s) && !SubtitleAlign.SignsOnly((string?)s["Title"]) && (shownExternal || (int)s["Index"]! != shownIndex));
    var audio = streams.Where(s => (string?)s["Type"] == "Audio" && (bool?)s["IsExternal"] != true).OrderByDescending(s => (bool?)s["IsDefault"] == true).FirstOrDefault();
    int FileIndex(JsonNode s) => (int)s["Index"]! - streams.Count(x => (bool?)x["IsExternal"] == true && (int)x["Index"]! < (int)s["Index"]!);
    var other = texts[(string)chosen[(n + 1) % chosen.Count].Item["Id"]!];
    Console.WriteLine($"\n{name}: {subtitle["Codec"]}{(shownExternal ? " beside" : $" track {shownIndex}")}, {cues.Count} lines ({SubtitleAlign.Dialogue(cues).Count} dialogue); reference track {(track is null ? "none" : $"{track["Index"]}:{track["Codec"]}/{track["Language"]}/{track["Title"]}")}; audio {audio?["Language"]}");
    foreach (var at in positions)
    {
        if (at > duration.TotalSeconds) continue;
        var (start, length) = Window(TimeSpan.FromSeconds(at), duration);
        // The audio read once; the speech found in it with the extension's settings (« audio ») and others to compare:
        // a higher rise above the background, a background followed closer (music that swells and fades).
        SpeechDetector? heard = null;
        double heardIn = 0;
        if (audio is not null)
        {
            var clock = Stopwatch.StartNew();
            heard = await AudioAsync((string)item["Path"]!, FileIndex(audio), start, length);
            heardIn = clock.Elapsed.TotalSeconds;
        }
        foreach (var kind in Kinds)
        {
            float[]? reference, second = null; double read;
            if (kind == "track")
            {
                if (track is null) continue;
                var clock = Stopwatch.StartNew();
                reference = await TrackAsync((string)item["Path"]!, FileIndex(track), start, length);
                read = clock.Elapsed.TotalSeconds;
            }
            else
            {
                if (audio is null) continue;
                read = heardIn;
                reference = heard is null ? null : Fill(Variant(heard, kind), SubtitleAlign.Frames(length));
                second = kind == "audio" && heard is not null ? Fill(heard.Earlier(), SubtitleAlign.Frames(length)) : null;
            }
            if (reference is null) { Console.WriteLine($"  {at,5} s {kind}: nothing read ({read:F1} s)"); continue; }
            foreach (var shift in shifts)
            {
                var sent = SubtitleAlign.Dialogue(cues.Select(c => c with { Start = c.Start + TimeSpan.FromSeconds(shift), End = c.End + TimeSpan.FromSeconds(shift) }).ToList());
                var sync = SubtitleAlign.AlignEither(reference, second, sent, start, kind != "track");
                var ok = sync is { Confident: true } && Math.Abs(sync.Shift.TotalSeconds + shift) <= 0.3 && Math.Abs(sync.Ratio - 1) < 0.002;
                Count(kind, ok, false);
                Report(name, at, kind, shift, sync, ok, read);
            }
            if (other.Count > 0)
            {
                var wrong = SubtitleAlign.AlignEither(reference, second, SubtitleAlign.Dialogue(other), start, kind != "track");
                Count(kind, wrong is not { Confident: true }, true);
                Report(name, at, kind, double.NaN, wrong, wrong is not { Confident: true }, read);
            }
        }
    }
}
Console.WriteLine();
foreach (var kind in Kinds)
    if (tally.TryGetValue(kind, out var t))
        Console.WriteLine($"{kind,-8} right {t.Right} of {t.Total} ({100.0 * t.Right / Math.Max(1, t.Total):F0} %), another title's lines accepted {t.Accepted} of {t.Others}");
return 0;

void Report(string name, double at, string kind, double shift, SubtitleSync? s, bool ok, double read)
{
    var lift = s is null ? 0 : s.Fit / Math.Max(1e-9, s.Chance);
    var gain = s is null || s.Chance >= 1 ? 0 : (s.Fit - s.Chance) / (1 - s.Chance);
    var made = double.IsNaN(shift) ? "other" : shift.ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture);
    Console.WriteLine(s is null ? $"  {at,5} s {kind,-8} {made,5}: nothing to align" :
        $"  {at,5} s {kind,-8} {made,5}: {(s.Confident ? "SURE" : "unsure"),-6} shift {s.Shift.TotalSeconds,6:F2} ratio {s.Ratio:F5} z {s.Confidence,5:F2} fit {s.Fit:F2} chance {s.Chance:F2} lift {lift:F2} gain {gain:F2} halves {s.Halves,2} gap {s.Gap.TotalSeconds:F2} {(ok ? "RIGHT" : "WRONG")} (read {read:F1} s)");
    if (output.Length > 0)
        File.AppendAllText(output, JsonSerializer.Serialize(new { name, at, kind, made = double.IsNaN(shift) ? (double?)null : shift, sure = s?.Confident, shift = s?.Shift.TotalSeconds, ratio = s?.Ratio, z = s?.Confidence, fit = s?.Fit, chance = s?.Chance, lift, gain, halves = s?.Halves, gap = s?.Gap.TotalSeconds, ok, read }) + "\n");
}

// The extension's own choices (SubtitleWindows.Window, SubtitleReference), copied: 8 minutes, 60 % of it before the player.
static (TimeSpan Start, TimeSpan Length) Window(TimeSpan at, TimeSpan duration)
{
    var stretch = TimeSpan.FromMinutes(8);
    if (duration <= stretch) return (TimeSpan.Zero, duration);
    var start = at - stretch * 0.6;
    if (start < TimeSpan.Zero) start = TimeSpan.Zero;
    if (start + stretch > duration) start = duration - stretch;
    return (start, stretch);
}

static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

async Task<float[]?> TrackAsync(string path, int stream, TimeSpan start, TimeSpan length)
{
    string[] read = start > TimeSpan.Zero ? ["-ss", Seconds(start), "-copyts", "-i", path, "-map", $"0:{stream}", "-to", Seconds(start + length)] : ["-i", path, "-map", $"0:{stream}", "-t", Seconds(length)];
    using var memory = new MemoryStream();
    if (!await RunAsync([.. read, "-f", "srt", "pipe:1"], s => s.CopyToAsync(memory))) return null;
    var cues = SubtitleAlign.Dialogue(SubtitleText.Parse(System.Text.Encoding.UTF8.GetString(memory.ToArray())));
    return cues.Count >= (start > TimeSpan.Zero ? 10 : 20) ? SubtitleAlign.Lines(cues, SubtitleAlign.Frames(length), start: start) : null;
}

// The extension's settings: a rise of 0.6 (5 dB) over the lowest energy within 2.5 s on each side.
// « audio »: as the extension does (the new settings, then the earlier ones: AlignEither); the others alone.
static float[] Variant(SpeechDetector d, string kind) => kind == "a-earlier" ? d.Earlier() : d.Speech();

static float[] Fill(float[] speech, int frames) => speech.Length == frames ? speech : speech.Concat(Enumerable.Repeat(0f, Math.Max(0, frames - speech.Length))).Take(frames).ToArray();

async Task<SpeechDetector?> AudioAsync(string path, int stream, TimeSpan start, TimeSpan length)
{
    string[] stretch = start > TimeSpan.Zero ? ["-ss", Seconds(start), "-t", Seconds(length)] : ["-t", Seconds(length)];
    var detector = new SpeechDetector();
    var ok = await RunAsync([.. stretch, "-i", path, "-map", $"0:{stream}", "-vn", "-ac", "1", "-ar", SpeechDetector.Rate.ToString(CultureInfo.InvariantCulture),
        "-af", "highpass=f=200,lowpass=f=3000", "-f", "s16le", "pipe:1"], async s =>
    {
        var buffer = new byte[1 << 16]; var carry = 0; int n;
        while ((n = await s.ReadAsync(buffer.AsMemory(carry))) > 0)
        {
            var all = carry + n; var even = all & ~1;
            detector.Add(buffer.AsSpan(0, even));
            carry = all - even; if (carry > 0) buffer[0] = buffer[even];
        }
    });
    return ok && detector.Frames >= SubtitleAlign.Frames(length) / 2 ? detector : null;
}

async Task<bool> RunAsync(string[] arguments, Func<Stream, Task> read)
{
    var info = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    foreach (var a in new[] { "-nostdin", "-hide_banner", "-v", "error" }.Concat(arguments)) info.ArgumentList.Add(a);
    using var process = Process.Start(info)!;
    try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { }
    var errors = process.StandardError.ReadToEndAsync();
    await read(process.StandardOutput.BaseStream);
    await process.WaitForExitAsync();
    var said = await errors;
    if (process.ExitCode != 0) Console.WriteLine($"    ffmpeg {process.ExitCode}: {said.Trim().Split('\n').LastOrDefault()}");
    return process.ExitCode == 0;
}
