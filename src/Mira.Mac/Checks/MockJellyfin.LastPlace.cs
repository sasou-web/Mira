using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mira.Mac.Checks;

public sealed partial class MockJellyfin
{
    /// <summary>Where titles were left, by id, as another device of the account would have left them (SelfCheck.LastPlace.cs): over what the library says of them, in every list.</summary>
    public Dictionary<string, (long Ticks, bool Played, DateTimeOffset At)> Places { get; } = [];
    /// <summary>« Continue watching », « Next up » and what was played lately, by id, instead of the library's usual ones.</summary>
    public (string[] Resume, string[] Next, string[] Played)? Row { get; set; }

    private object Placed(object item)
    {
        if (Places.Count == 0 || item.GetType().GetProperty("Id")?.GetValue(item) is not string id || !Places.TryGetValue(id, out var place)) return item;
        var node = JsonNode.Parse(JsonSerializer.Serialize(item))!.AsObject();
        node["UserData"] = new JsonObject { ["PlaybackPositionTicks"] = place.Ticks, ["Played"] = place.Played, ["IsFavorite"] = false, ["LastPlayedDate"] = place.At.ToString("O") };
        return node;
    }
    /// <summary>The places asked again as a title starts (JellyfinClient.PlacesAsync), and the row's own lists; null for any other request.</summary>
    private HttpResponseMessage? PlacesAnswer(string path, System.Collections.Specialized.NameValueCollection query)
    {
        IEnumerable<object> These(IEnumerable<string> ids) => ids.Select(Find).OfType<object>();
        if (path == "Items" && query["enableUserData"] == "true" && query["ids"] is { } ids) return Items(These(ids.Split(',')));
        if (Row is not { } row) return null;
        if (path == "UserItems/Resume") return Items(These(row.Resume));
        if (path == "Shows/NextUp" && query["seriesId"] is null) return Items(These(row.Next));
        return path == "Items" && query["sortBy"] == "DatePlayed" && query["includeItemTypes"] == "Movie,Episode" ? Items(These(row.Played)) : null;
    }
}
