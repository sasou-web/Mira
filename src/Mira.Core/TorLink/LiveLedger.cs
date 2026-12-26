using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mira.Core.TorLink;

/// <summary>
/// A download « Watch now » reads (one per torrent, whoever watches it and however many episodes of it): what the last one
/// to leave it has to put back. Kept on the PC of Jellyfin while there is something to (<see cref="LiveLedger"/>).
/// </summary>
public sealed class LiveTorrent
{
    public string Hash { get; set; } = "";
    /// <summary>Added by « Watch now »: removed with its files when everyone gave up on it.</summary>
    public bool Ours { get; set; }
    /// <summary>All of it was asked for (a download already under way): its other episodes only wait (<see cref="Held"/>); false: they are never downloaded.</summary>
    public bool Whole { get; set; }
    /// <summary>It was paused in qBittorrent and started to be watched: paused again when given up before it played.</summary>
    public bool Resumed { get; set; }
    /// <summary>TorLink has it too and waits, paused, with <see cref="Had"/> percent of it; <see cref="Fate"/> once decided: true, TorLink's copy goes; false, TorLink takes it up again.</summary>
    public bool Waiting { get; set; }
    public int Had { get; set; }
    public bool? Fate { get; set; }
    /// <summary>Its other videos put aside while an episode arrives first, with the priority each had.</summary>
    public Dictionary<int, int> Held { get; set; } = [];
    /// <summary>Files that were left out of the download, wanted now that someone watches them.</summary>
    public List<int> Raised { get; set; } = [];
    /// <summary>More of it was asked for after its first choice of files (<see cref="LiveAgent.WantAsync"/>): sorted again once they come, even when it was placed.</summary>
    public bool More { get; set; }

    /// <summary>Left by a Mira that closed or crashed meanwhile.</summary>
    [JsonIgnore] public bool Left { get; set; }
    /// <summary>Since when qBittorrent doesn't list it (starting, it lists its downloads little by little).</summary>
    [JsonIgnore] public DateTimeOffset? Missing { get; set; }
    /// <summary>Its files' priorities changed: qBittorrent forgot « first and last pieces first », asked again at the next step; when it was last asked.</summary>
    [JsonIgnore] public bool EndsLost { get; set; }
    [JsonIgnore] public DateTimeOffset EndsAsked { get; set; }
    [JsonIgnore] public bool Pending => Waiting || Resumed || Coming;
    /// <summary>Files of it are still to come, whatever qBittorrent says.</summary>
    [JsonIgnore] public bool Coming => Held.Count > 0 || Raised.Count > 0 || More;
    /// <summary>Nothing is left to put back in it.</summary>
    public void Forget() { Held.Clear(); Raised.Clear(); More = false; }
}

/// <summary>
/// The downloads « Watch now » has something to put back in, on disk (<paramref name="path"/>; null: in memory only): the
/// rest of a season held while one episode arrives, TorLink's copy paused. Without it, a Mira closed at the wrong moment
/// left the season without its other episodes, and TorLink paused for good.
/// </summary>
public sealed class LiveLedger(string? path)
{
    private string _written = "[]";
    private bool _held;

    public List<LiveTorrent> Load() => Load(TimeSpan.FromMilliseconds(500));
    private List<LiveTorrent> Load(TimeSpan patience)
    {
        try
        {
            var text = ServerFile.Read(path, patience);
            _held = false;
            if (text is null) return [];
            _written = text;
            var kept = JsonSerializer.Deserialize<List<LiveTorrent?>>(text, Json.Options) ?? [];
            return kept.OfType<LiveTorrent>().Where(x => RemoteDownloads.IsInfoHash(x.Hash)).DistinctBy(x => x.Hash)
                .Select(x => { x.Held ??= []; x.Raised ??= []; x.Left = true; return x; }).ToList();
        }
        // Another program holds it: read again at the next step (Late), never written over meanwhile.
        catch (FileHeldException) { _held = true; return []; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return []; }
    }

    /// <summary>What a file held when Mira started says, once it can be read; null when there is nothing more to read.</summary>
    public List<LiveTorrent>? Late() => _held && Load(TimeSpan.Zero) is { Count: > 0 } late ? late : null;

    /// <summary>Written only when something changed.</summary>
    public void Save(IEnumerable<LiveTorrent> torrents)
    {
        if (path is null || _held) return;
        var text = JsonSerializer.Serialize(torrents.Where(x => x.Pending).ToList(), Json.Options);
        if (text == _written) return;
        try
        {
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, overwrite: true);
            _written = text;
        }
        // Tried again at the next change, or at the next step.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
