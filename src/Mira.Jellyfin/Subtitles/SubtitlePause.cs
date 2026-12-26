namespace Mira.Jellyfin;

/// <summary>
/// The time « Sous-titres automatiques » asks its sources nothing: a source's downloads of the day are spent (said in the
/// settings, until when), or none of them answered (a rest, not said there: the journal has the failure). Over before
/// its time once the sources are set another way, which is just what the settings advise then (an account of one's own,
/// a key): another setting changed asks nobody again. In memory only. Free of Jellyfin, for the tests.
/// </summary>
public sealed class SubtitlePause
{
    private readonly object _gate = new();
    private DateTimeOffset _until;
    private string _sources = "";
    private bool _quota;

    /// <summary>Nothing asked before <paramref name="until"/>, as long as the sources stay those of <paramref name="settings"/>.</summary>
    public void Start(DateTimeOffset until, SubtitleSettings settings, bool quota)
    {
        lock (_gate) { _until = until; _sources = Sources(settings); _quota = quota; }
    }

    /// <summary>Whether to wait still.</summary>
    public bool Holds(DateTimeOffset now, SubtitleSettings settings)
    {
        lock (_gate) return now < _until && _sources == Sources(settings);
    }

    /// <summary>When a spent quota comes back; null when nothing waits for one.</summary>
    public DateTimeOffset? QuotaUntil(DateTimeOffset now, SubtitleSettings settings)
    {
        lock (_gate) return _quota && now < _until && _sources == Sources(settings) ? _until : null;
    }

    /// <summary>What a source is asked with: turned on or not, its key, its account.</summary>
    private static string Sources(SubtitleSettings s) => string.Join('\n', s.OpenSubtitles.Enabled, s.OpenSubtitles.ApiKey, s.OpenSubtitles.Username, s.OpenSubtitles.Password, s.OpenSubtitles.BaseUrl,
        s.SubDl.Enabled, s.SubDl.ApiKey, s.SubDl.BaseUrl, s.SubDl.FilesUrl);
}
