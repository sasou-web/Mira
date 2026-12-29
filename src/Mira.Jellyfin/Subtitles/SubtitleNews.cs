using System.Collections.Concurrent;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin;

/// <summary>
/// A subtitle file added to a film someone is watching, or deleted from it, said at once to every device playing that
/// film (ogsas, 2026-12-28): Mira reads its tracks again and lists the new one, nobody leaves the film. Jellyfin reads
/// the file in less than a second, but tells its apps half a minute after the last change of the library
/// (LibraryUpdateDuration). The same message, « LibraryChanged » with the title's id, sent as soon as Jellyfin has read
/// the title again, whoever put the file there (Mira, Jellyfin's own page, a copy in the folder, automatic subtitles),
/// and only to the devices with that title on screen: a guest of the party too, never anyone else. Without this
/// extension, or an older one, Mira learns it from Jellyfin's own message.
/// </summary>
public sealed class SubtitleNews : IHostedService
{
    /// <summary>
    /// Jellyfin saves a title twice while it reads it again, the first time before its new tracks: said once, after the last.
    /// </summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);
    /// <summary>The last save of each title being told, for the ones before it to say nothing.</summary>
    private readonly ConcurrentDictionary<Guid, long> _due = new();

    private readonly ILibraryManager _library;
    private readonly ISessionManager _sessions;
    private readonly SubtitleNumbers _numbers;
    private readonly ILogger<SubtitleNews> _logger;

    public SubtitleNews(ILibraryManager library, ISessionManager sessions, SubtitleNumbers numbers, ILogger<SubtitleNews> logger)
    {
        _library = library; _sessions = sessions; _numbers = numbers; _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _library.ItemUpdated += OnItemUpdated;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _library.ItemUpdated -= OnItemUpdated;
        return Task.CompletedTask;
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        // Read again from its file (a subtitle beside it is part of that), not a poster changed or a name edited.
        if (e.Item is not Video { IsVirtualItem: false } video || !e.UpdateReason.HasFlag(ItemUpdateType.MetadataImport)) return;
        // Off Jellyfin's own thread, which is still reading the title; nothing at all while nobody watches it (a scan).
        if (Watching(video.Id).Length > 0) _ = TellAsync(video.Id, _due.AddOrUpdate(video.Id, 1, (_, before) => before + 1));
    }

    /// <summary>The devices with that title on screen, or that version of a title.</summary>
    private string[] Watching(Guid video)
    {
        var id = video.ToString("N");
        try
        {
            return [.. _sessions.Sessions
                .Where(s => s.NowPlayingItem is { } playing && (playing.Id == video || string.Equals(s.PlayState?.MediaSourceId, id, StringComparison.OrdinalIgnoreCase)))
                .Select(s => s.DeviceId).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Mira: who watches a title read again"); return []; }
    }

    private async Task TellAsync(Guid video, long turn)
    {
        await Task.Delay(Settle).ConfigureAwait(false);
        if (!_due.TryRemove(new KeyValuePair<Guid, long>(video, turn))) return;
        // The player told asks for its tracks by their numbers of now: Jellyfin has them ready under those.
        await _numbers.FollowAsync(video).ConfigureAwait(false);
        var id = video.ToString("N");
        var news = new LibraryUpdateInfo { ItemsUpdated = [id], ItemsAdded = [], ItemsRemoved = [], FoldersAddedTo = [], FoldersRemovedFrom = [], CollectionFolders = [] };
        foreach (var device in Watching(video))
        {
            try { await _sessions.SendMessageToUserDeviceSessions(device, SessionMessageType.LibraryChanged, news, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Mira: a device not told that its film's subtitles changed"); }
        }
    }
}
