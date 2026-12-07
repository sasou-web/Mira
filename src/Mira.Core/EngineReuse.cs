namespace Mira.Core;

/// <summary>
/// The next title in the engine that played the one before (smoothness lot 7, 2026-12-07): mpv's « loadfile … replace »,
/// as a stream opened again already does, instead of an engine ended and another one made (mpv_terminate_destroy waits
/// for its threads, then mpv_create opens a video output and the sound again, behind a black screen). Only when the
/// engine kept is the one a new engine would be: made with the same
/// library, window, picture level and options (<see cref="Signature"/>), its title loaded and playing, outside a group and
/// « Watch now », by an mpv that numbers its files (<see cref="MpvClient.KnowsFiles"/>). <see cref="Refusal"/> says why
/// not; null: kept. What a title leaves on the engine is put back by <see cref="MpvClient.ResetForNextTitle"/>.
/// </summary>
public static class EngineReuse
{
    /// <summary>
    /// The single switch, never a setting: false, every title gets a new engine as before 2026-12-07. The checks turn it
    /// off for a moment to prove that path still plays.
    /// </summary>
    public static bool On { get; set; } = true;

    /// <summary>
    /// What an engine is made with: every option set before mpv starts or once per engine from the settings. The library
    /// (and so mpv's version), the window it draws in, the picture level of this playback (set before mpv starts; a
    /// level lowered while it played makes another signature), hardware decoding, the audio and subtitle languages, the
    /// subtitles' look, the audio output (device, channels, passthrough), night sound, and what else the app sets before
    /// mpv starts (<paramref name="Extra"/>, with the diagnosis options of MIRA_MPV_OPTIONS). A setting changed while a
    /// title plays changes the signature wanted: the next title gets a new engine. The options Mira sets on every new
    /// engine once it started are set again on a kept one (audio delay, mute, audio output).
    /// </summary>
    public sealed record Signature(string Library, long Window, string Picture, bool HardwareDecoding, string AudioLanguage, string SubtitleLanguage,
        string Subtitles, string Audio, bool NightSound, string Extra)
    {
        public static Signature Of(string library, long window, string picture, PlayerSettings settings, string? extra = null) => new(
            library, window, PictureQuality.Known(picture), settings.HardwareDecoding, settings.AudioLanguage, settings.SubtitleLanguage,
            Join(SubtitleStyle.Options(settings)), Join(AudioOutput.Options(settings)) + ";device=" + settings.AudioDevice, settings.NightSound,
            (extra ?? "") + ";" + (Environment.GetEnvironmentVariable("MIRA_MPV_OPTIONS") ?? ""));
        private static string Join(IEnumerable<(string Name, string? Value)> options) => string.Join(";", options.Select(o => o.Name + "=" + o.Value));
        /// <summary>The names of what differs from <paramref name="other"/>, for the log of a check.</summary>
        public string Differences(Signature other)
        {
            var names = new List<string>();
            if (Library != other.Library) names.Add("library");
            if (Window != other.Window) names.Add("window");
            if (Picture != other.Picture) names.Add("picture");
            if (HardwareDecoding != other.HardwareDecoding) names.Add("hardware decoding");
            if (AudioLanguage != other.AudioLanguage || SubtitleLanguage != other.SubtitleLanguage) names.Add("languages");
            if (Subtitles != other.Subtitles) names.Add("subtitles' look");
            if (Audio != other.Audio) names.Add("audio output");
            if (NightSound != other.NightSound) names.Add("night sound");
            if (Extra != other.Extra) names.Add("other options");
            return string.Join(", ", names);
        }
    }

    /// <summary>Where the player is when another title is asked for.</summary>
    /// <param name="Playing">An engine whose title is loaded and playing: the player is up.</param>
    /// <param name="Started">mpv showed that title's first frame (an end before it is a failure, judged on its own).</param>
    /// <param name="Settled">Nothing under way on that title: no stream being opened again, no recovery, sleep or wake,
    /// no movement of the player between two places, no error screen.</param>
    /// <param name="KnowsFiles">The engine tells one file's events from the next one's (<see cref="MpvClient.KnowsFiles"/>).</param>
    /// <param name="Group">The title playing or the one asked for is a group's (SyncPlay): its start order and seeks
    /// stay those of a new engine.</param>
    /// <param name="Live">« Watch now » playing or asked for: its own reopening when a piece is late.</param>
    /// <param name="Made">The engine's signature, as it was made; null when there is none.</param>
    /// <param name="Wanted">The signature a new engine would have for the title asked for.</param>
    public readonly record struct Moment(bool Playing, bool Started, bool Settled, bool KnowsFiles, bool Group, bool Live, Signature? Made, Signature Wanted);

    /// <summary>Why the title asked for gets a new engine; null when it goes into the one playing.</summary>
    public static string? Refusal(Moment moment) =>
        !On ? "switched off"
        : !moment.Playing || moment.Made is null ? "no title playing"
        : !moment.Started ? "the title before never showed a frame"
        : !moment.Settled ? "the title before is being opened again or moved"
        : moment.Group ? "watching together"
        : moment.Live ? "Watch now"
        : !moment.KnowsFiles ? "this mpv does not number its files"
        : moment.Made != moment.Wanted ? "made otherwise: " + moment.Made.Differences(moment.Wanted)
        : null;
}
