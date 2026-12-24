using System.Collections;
using System.Reflection;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin;

/// <summary>
/// Which SyncPlay group a session is in, and which sessions are with it, as SyncPlay holds them on this server.
/// Jellyfin's API says neither, so they are read where SyncPlay keeps them: its manager's map of sessions to groups,
/// found by type, whatever its name. Nothing found there: no group.
/// </summary>
public sealed class SyncPlayGroups
{
    private static FieldInfo? _map;
    private static bool _looked, _told;
    private static readonly object Gate = new();

    private readonly ISyncPlayManager _syncPlay;
    private readonly ISessionManager _sessions;
    private readonly ILogger<SyncPlayGroups> _logger;

    public SyncPlayGroups(ISyncPlayManager syncPlay, ISessionManager sessions, ILogger<SyncPlayGroups> logger)
    {
        _syncPlay = syncPlay;
        _sessions = sessions;
        _logger = logger;
    }

    /// <summary>The groups the sessions of this account on this device are in: one at most, or none.</summary>
    public IReadOnlyList<IGroupStateContext> Of(Guid user, string device)
    {
        if (Groups() is not { } groups)
        {
            return [];
        }

        return [.. _sessions.Sessions.Where(x => x.UserId.Equals(user) && string.Equals(x.DeviceId, device, StringComparison.Ordinal))
            .Select(x => GroupOf(groups, x)).OfType<IGroupStateContext>().Distinct()];
    }

    /// <summary>Every session in this group, whatever its account.</summary>
    public IReadOnlyList<SessionInfo> Sessions(IGroupStateContext group) =>
        Groups() is { } groups ? [.. _sessions.Sessions.Where(x => ReferenceEquals(GroupOf(groups, x), group))] : [];

    private static object? GroupOf(IDictionary groups, SessionInfo session)
    {
        try
        {
            return session.Id is null ? null : groups[session.Id];
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private IDictionary? Groups()
    {
        try
        {
            return Map()?.GetValue(_syncPlay) as IDictionary;
        }
        catch (Exception error) when (error is ArgumentException or TargetException or FieldAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// SyncPlay's map of each session (by its id) to its group, found once among its manager's fields by its type:
    /// a dictionary of text to a group of Jellyfin. Null, said once in Jellyfin's log, when this Jellyfin keeps it otherwise.
    /// </summary>
    private FieldInfo? Map()
    {
        lock (Gate)
        {
            if (!_looked)
            {
                _looked = true;
                for (var type = _syncPlay.GetType(); type is not null && _map is null; type = type.BaseType)
                {
                    _map = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(field => IsSessionMap(field.FieldType));
                }
            }

            if (_map is null && !_told)
            {
                _told = true;
                _logger.LogError("Mira: SyncPlay's groups could not be read on this Jellyfin; a party's guests reach no title, and nobody sees the others' version of Mira");
            }

            return _map;
        }
    }

    private static bool IsSessionMap(Type type) =>
        typeof(IDictionary).IsAssignableFrom(type)
        && type.GetInterfaces().Append(type).Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IDictionary<,>)
            && x.GetGenericArguments()[0] == typeof(string) && typeof(IGroupStateContext).IsAssignableFrom(x.GetGenericArguments()[1]));
}
