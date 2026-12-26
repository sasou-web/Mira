using System.Collections.Specialized;
using System.Net;
using System.Text.Json;

namespace Mira.Mac.Checks;

/// <summary>What the pages' check changes on Jellyfin (SelfCheck.Pages.cs): a saga held as a collection, a device come into the home, answers cut.</summary>
public sealed partial class MockJellyfin
{
    /// <summary>A collection Jellyfin made of a saga (it has an id of TMDB: grouped on its own), its films by id; none until the check says so.</summary>
    public sealed class SagaBox
    {
        public const string Id = "saga-1";
        public string Name { get; set; } = "Trilogie du large";
        public List<string> Titles { get; } = ["movie-1", "movie-2", "movie-3"];
    }
    public SagaBox? Saga { get; set; }
    /// <summary>The libraries' names, or the friends of the extension, not answered.</summary>
    public bool ViewsDown { get; set; }
    public bool FriendsDown { get; set; }
    /// <summary>A device came into the home since.</summary>
    public bool HomeJoined { get; set; }

    private async Task<HttpResponseMessage?> PagesAsync(HttpRequestMessage request, string path, NameValueCollection query, CancellationToken ct)
    {
        if (path == "UserViews" && ViewsDown || path == "Mira/friend" && FriendsDown) return new HttpResponseMessage(HttpStatusCode.BadGateway);
        if (Saga is not { } saga) return null;
        object Box() => new
        {
            Id = SagaBox.Id, saga.Name, Type = "BoxSet", ChildCount = saga.Titles.Count, ProviderIds = new { Tmdb = "4242" }, ImageTags = new Dictionary<string, string>(), BackdropImageTags = Array.Empty<string>(),
            UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false },
        };
        if (path == "Items" && query["includeItemTypes"] == "BoxSet") return Items([Box()]);
        if (path == "Items" && query["parentId"] == SagaBox.Id) return Items(_movies.Where(x => saga.Titles.Contains(Id(x))));
        if (path == "Items/" + SagaBox.Id)
        {
            if (request.Method == HttpMethod.Get) return Json(Box());
            if (request.Method == HttpMethod.Delete) Saga = null;
            else saga.Name = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.GetProperty("Name").GetString()!;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (path == $"Collections/{SagaBox.Id}/Items" && query["ids"] is { } ids)
        {
            foreach (var id in ids.Split(',')) { saga.Titles.Remove(id); if (request.Method == HttpMethod.Post) saga.Titles.Add(id); }
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        return null;
    }
}
