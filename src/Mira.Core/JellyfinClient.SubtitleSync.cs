using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Mira.Core.Subtitles;
using Mira.Core.Tailscale;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// What Mira's extension found for « Sync automatically » (<c>Mira/subtitles/sync</c>): the lines found their place
/// (Confident), worth applying (Changes), as time × Ratio + Shift (mpv's sub-speed and sub-delay), what they were aligned
/// on (« track », « audio »), or why nothing was found (« no-lines », « no-reference », « no-speech »).
/// </summary>
public sealed record SubtitleSyncAnswer(bool Confident, bool Changes, double Shift, double Ratio, string? Kind, double Confidence, string? Reason)
{
    /// <summary>Kept on Jellyfin for every player (asked with keep: « Sync the season »).</summary>
    public bool Stored { get; init; }
}

/// <summary>Where « Sync the season » found a subtitle track of a title belongs (Jellyfin's index of it), applied by the players when it shows.</summary>
public sealed record KeptSubtitleSync(int Stream, double Shift, double Ratio)
{
    /// <summary>As an answer of « Sync automatically », for <see cref="SubtitleSyncText.Moves"/> and <see cref="SubtitleSyncText.Mpv"/>.</summary>
    public SubtitleSyncAnswer Answer => new(true, true, Shift, Ratio, null, 0, null);
    /// <summary>The same, once a subtitle file deleted moved the tracks' numbers (<see cref="BesideSubtitles.IndexNow"/>); its own goes.</summary>
    public static IReadOnlyList<KeptSubtitleSync> Renumbered(IReadOnlyList<KeptSubtitleSync> kept, IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now) =>
        [.. kept.Select(x => BesideSubtitles.IndexNow(before, now, x.Stream) is { } stream ? x with { Stream = stream } : null).OfType<KeptSubtitleSync>()];
}

/// <summary>Where the subtitles on screen come from, for « Sync automatically »: a file of this device, an address of Jellyfin, a track of the video.</summary>
public sealed partial record SubtitleSyncSource(string? File, Uri? Address, int? Track)
{
    /// <summary>
    /// A track of the video from mpv's number of it inside the file (« ff-index »), as Jellyfin's index (<see cref="Track"/>).
    /// Jellyfin numbers the files beside the video first (a .srt kept on Jellyfin), so with one there its index is one more:
    /// the file's number asked Jellyfin for another track's text, and the extension left the wrong one out (2026-12-05).
    /// Null when the source does not list that subtitle track.
    /// </summary>
    public static SubtitleSyncSource? Embedded(MediaSource? source, int fileIndex)
    {
        if (source is null || fileIndex < 0) return null;
        var index = fileIndex + source.MediaStreams.Count(s => s.IsExternal);
        return source.MediaStreams.Any(s => !s.IsExternal && s.Type == "Subtitle" && s.Index == index) ? new(null, null, index) : null;
    }

    /// <summary>
    /// Jellyfin's index of the track: the video's own, or a file of Jellyfin read from its address
    /// (« …/Subtitles/3/0/Stream.srt »); null for a file of this device.
    /// </summary>
    public int? Index => Track ?? (Address is { } address && AddressIndex().Match(address.AbsolutePath) is { Success: true } found
        && int.TryParse(found.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : null);
    [System.Text.RegularExpressions.GeneratedRegex(@"/Subtitles/(\d{1,4})/", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex AddressIndex();
}

public sealed partial class JellyfinClient
{
    /// <summary>
    /// The subtitles on screen aligned by Mira's extension on a stretch of the video around <paramref name="at"/>; null
    /// when this server's extension cannot (none, or older than 0.9.20). Their text: read from the device's file, from
    /// Jellyfin's address, or Jellyfin's SRT of the video's own track. Throws <see cref="HttpRequestException"/> when the
    /// server or Jellyfin cannot answer.
    /// </summary>
    /// <summary>How long « Sync automatically » waits for the extension's answer (the iPhone's PlayerSession waits as long).</summary>
    public static readonly TimeSpan SyncLimit = TimeSpan.FromMinutes(2);

    /// <param name="keep">« Sync the season »: kept on Jellyfin for every player when sure (a track of Jellyfin, an account that may manage subtitles).</param>
    public async Task<SubtitleSyncAnswer?> SyncSubtitlesAsync(string itemId, string? sourceId, TimeSpan at, SubtitleSyncSource source, string? language, CancellationToken ct = default, bool keep = false)
    {
        // The extension reads up to 8 minutes of the video with ffmpeg: 40 s on a laptop's Jellyfin with its films on a
        // USB drive (the Dell, 2026-12-06), beyond this client's 12 s. As long as the iPhone waits (2 minutes). Jellyfin's
        // SRT of a track inside the video waits as long: never read before, Jellyfin extracts it from the file first, 31 s
        // for one episode on the Dell's USB drive, about 2 minutes with several at once (2026-12-19, « Sync the season »).
        using var http = new HttpClient(_handler ?? TailnetNetwork.Default.Handler, disposeHandler: false) { BaseAddress = _http.BaseAddress, Timeout = SyncLimit };
        foreach (var header in _http.DefaultRequestHeaders) http.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        string text;
        if (source.File is { } file) text = SubtitleText.Decode(await File.ReadAllBytesAsync(file, ct), language);
        else
        {
            var address = source.Address ?? (source.Track is { } index && sourceId is not null
                ? new Uri(_http.BaseAddress!, $"Videos/{Uri.EscapeDataString(itemId)}/{Uri.EscapeDataString(sourceId)}/Subtitles/{index}/0/Stream.srt") : null);
            if (address is null || !SameServer(address)) return new SubtitleSyncAnswer(false, false, 0, 1, null, 0, "no-lines");
            using var response = await http.GetAsync(address, ct);
            await CheckAsync(response);
            text = SubtitleText.Decode(await response.Content.ReadAsByteArrayAsync(ct), language);
        }
        var body = new { itemId, at = Math.Round(at.TotalSeconds, 3), subtitles = text, stream = source.File is null && source.Address is null ? source.Track : null, keep = keep ? true : (bool?)null };
        using var sync = await http.PostAsJsonAsync("Mira/subtitles/sync", body, ct);
        if (sync.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return null;
        // Kept for everyone: refused to an account that may not manage subtitles (not a session refused).
        if (keep && sync.StatusCode == HttpStatusCode.Forbidden) throw new HttpRequestException(SubtitleSyncText.Refused, null, HttpStatusCode.Forbidden);
        await CheckAsync(sync);
        return await sync.Content.ReadFromJsonAsync<SubtitleSyncAnswer>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
    }

    /// <summary>
    /// What « Sync the season » kept on Jellyfin for these titles: each one's subtitle tracks with where they belong (empty
    /// for a title with none); null when this server's extension cannot (none, or older than 0.9.30).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>?> KeptSubtitleSyncAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default)
    {
        var kept = new Dictionary<string, IReadOnlyList<KeptSubtitleSync>>(StringComparer.OrdinalIgnoreCase);
        // In batches: an address stays short.
        foreach (var batch in itemIds.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(60))
        {
            using var response = await _http.GetAsync($"Mira/subtitles/sync/kept?ids={string.Join(',', batch.Select(Uri.EscapeDataString))}", ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return null;
            await CheckAsync(response);
            var found = await response.Content.ReadFromJsonAsync<Dictionary<string, List<KeptSubtitleSync>>>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct) ?? [];
            foreach (var id in batch) kept[id] = found.FirstOrDefault(x => string.Equals(x.Key, id, StringComparison.OrdinalIgnoreCase)).Value ?? [];
        }
        return kept;
    }

    /// <summary>An address on this Jellyfin (scheme, host, port, under its base): the only kind the account's token goes to.</summary>
    private bool SameServer(Uri address) =>
        _http.BaseAddress is { } server && Uri.Compare(address, server, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
        && address.AbsolutePath.StartsWith(server.AbsolutePath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The words of « Sync automatically » in the player, shared by Windows and Mac (the iPhone has its own copy).</summary>
public static class SubtitleSyncText
{
    public static string Name => L("Synchroniser automatiquement", "Sync automatically");
    public static string Listening => L("Écoute des dialogues…", "Listening to the dialogue…");
    public static string Undo => L("Annuler", "Undo");
    public static string Undone => L("Sous-titres remis où ils étaient.", "Subtitles back where they were.");
    public static string Refused => L("Ton compte ne peut pas gérer les sous-titres sur ce Jellyfin.", "Your account can’t manage subtitles on this Jellyfin.");
    public static string NeedsExtension => L("Mets à jour l’extension Mira de Jellyfin pour synchroniser les sous-titres.", "Update Mira’s extension on Jellyfin to sync subtitles.");

    /// <summary>
    /// What the answer means on screen, and whether it moved the subtitles (then « Undo » goes with it). The answer is where
    /// the lines belong in the file; <paramref name="delay"/> and <paramref name="speed"/> are where the player has them now
    /// (Delay already used): said from there (Dell, 2026-12-09: at +2.0 s, « moved 1.2 s earlier » for a move of 3.2 s, and
    /// again at −1.2 s instead of « already match »).
    /// </summary>
    public static (string Text, bool Moved) Said(SubtitleSyncAnswer answer, double delay = 0, double speed = 1)
    {
        if (answer.Confident && !Moves(answer, delay, speed)) return (L("Les sous-titres suivent déjà les dialogues.", "Subtitles already match the dialogue."), false);
        if (answer.Confident) return (Moved(answer, delay, speed), true);
        return answer.Reason switch
        {
            "no-reference" => (L("Jellyfin n’a pas pu lire le son de cette vidéo. Rien n’a changé.", "Jellyfin couldn’t read this video’s sound. Nothing changed."), false),
            "no-lines" => (L("Ces sous-titres n’ont pas de lignes à caler. Rien n’a changé.", "These subtitles have no lines to match. Nothing changed."), false),
            _ => (L("Impossible de caler ces sous-titres sur les dialogues. Rien n’a changé.", "Couldn’t match these subtitles to the dialogue. Nothing changed."), false),
        };
    }

    /// <summary>Worth applying in the player: a tenth of a second or more from where they are, or another speed.</summary>
    public static bool Moves(SubtitleSyncAnswer answer, double delay = 0, double speed = 1) => answer.Confident && (Math.Abs(answer.Shift - delay) >= 0.1 || Math.Abs(answer.Ratio - speed) > 1e-6);

    /// <summary>« Subtitles moved 1.4 s later », « … and stretched to fit » for another speed.</summary>
    public static string Moved(SubtitleSyncAnswer answer, double delay = 0, double speed = 1)
    {
        var shift = answer.Shift - delay;
        var seconds = Math.Abs(shift).ToString("0.0", Culture);
        var stretched = Math.Abs(answer.Ratio - speed) > 1e-6;
        if (Math.Abs(shift) < 0.05) return L("Sous-titres ajustés à la vitesse de la vidéo.", "Subtitles stretched to the video’s speed.");
        var moved = shift > 0 ? L($"Sous-titres décalés de {seconds} s plus tard", $"Subtitles moved {seconds} s later") : L($"Sous-titres décalés de {seconds} s plus tôt", $"Subtitles moved {seconds} s earlier");
        return moved + (stretched ? L(", et ajustés à la vitesse de la vidéo.", " and stretched to fit.") : ".");
    }

    /// <summary>Subtitles drawn as pictures (mpv's codec names, Jellyfin's too): no lines to read, nothing to sync.</summary>
    public static bool IsPicture(string? codec) => codec?.ToLowerInvariant() is "hdmv_pgs_subtitle" or "pgs" or "pgssub" or "dvd_subtitle" or "dvdsub" or "dvb_subtitle" or "dvbsub" or "vobsub" or "xsub" or "dvb_teletext";

    /// <summary>mpv's values for the answer: sub-delay and sub-speed, as invariant text.</summary>
    public static (string Delay, string Speed) Mpv(SubtitleSyncAnswer answer) =>
        (Math.Round(answer.Shift, 3).ToString(CultureInfo.InvariantCulture), answer.Ratio.ToString("0.########", CultureInfo.InvariantCulture));
}
