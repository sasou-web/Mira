using System.Net;
using Mira.Core;

namespace Mira.Mac.Checks;

/// <summary>
/// Mira's extension as this Jellyfin has it (<c>SelfCheck.Extension.cs</c>): the repository it is updated from, the version
/// served, the one waiting for a restart. Its « Update Plugins » task and its restart do what Jellyfin 12's do.
/// </summary>
public sealed partial class MockJellyfin
{
    /// <summary>Mira's repository in Jellyfin; null: none, as on a Jellyfin that never had it.</summary>
    public string? ExtensionRepository { get; private set; }
    public Version? ExtensionServed { get; private set; }
    public Version? ExtensionWaiting { get; private set; }
    /// <summary>What was changed or run for it, « POST System/Restart », and each look at the repositories.</summary>
    public List<string> ExtensionCalls { get; } = [];
    private DateTimeOffset _pluginsUpdated = DateTimeOffset.UtcNow.AddHours(-9);

    /// <summary>From here Jellyfin serves the extension <paramref name="served"/>, whose repository only offers that version; not any more with null.</summary>
    public void StartExtension(Version? served)
    {
        lock (ExtensionCalls) { ExtensionServed = served; ExtensionWaiting = null; ExtensionRepository = served is null ? null : MiraWeb.RepositoryFor(served); ExtensionCalls.Clear(); }
    }

    private async Task<HttpResponseMessage?> ExtensionAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        if (ExtensionRepository is null) return null;
        object Task() => new { Name = "Update Plugins", Key = "PluginUpdates", Id = "update-plugins", State = "Idle", LastExecutionResult = new { EndTimeUtc = _pluginsUpdated, Status = "Completed" } };
        if (path is "Repositories" || request.Method == HttpMethod.Post && path is "ScheduledTasks/Running/update-plugins" or "System/Restart") lock (ExtensionCalls) ExtensionCalls.Add($"{request.Method} {path}");
        switch (path)
        {
            case "Repositories" when request.Method == HttpMethod.Get:
                return Json(new object[] { new { Name = "Jellyfin Stable", Url = "https://repo.jellyfin.org/files/plugin/manifest.json", Enabled = true }, new { Name = "Mira", Url = ExtensionRepository, Enabled = true } });
            case "Repositories":
                using (var saved = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                    ExtensionRepository = saved.RootElement.EnumerateArray().Select(x => x.GetProperty("Url").GetString()).Single(MiraWeb.IsRepository);
                return new(HttpStatusCode.NoContent);
            case "Plugins":
                object Plugin(Version version, string status) => new { Name = "Mira", Version = version + ".0", Id = MiraWeb.PluginId.ToString("N"), Status = status };
                return Json(ExtensionWaiting is { } next ? new[] { Plugin(ExtensionServed!, "Superseded"), Plugin(next, "Restart") } : [Plugin(ExtensionServed!, "Active")]);
            case "ScheduledTasks": return Json(new[] { Task() });
            case "ScheduledTasks/Running/update-plugins":
                if (MiraWeb.PinnedVersion(ExtensionRepository) is { } offered && offered > ExtensionServed) ExtensionWaiting = offered;
                _pluginsUpdated = DateTimeOffset.UtcNow; return new(HttpStatusCode.NoContent);
            case "System/Restart": (ExtensionServed, ExtensionWaiting) = (ExtensionWaiting ?? ExtensionServed, null); return new(HttpStatusCode.NoContent);
            default: return null;
        }
    }
}
