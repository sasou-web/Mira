using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.AnimeLists;
using static TestSupport;

/// <summary>
/// « Anime lists » as the apps have it: the words of each state in both languages, the entry changed in the popover, and
/// what <see cref="JellyfinClient"/> asks the extension and makes of its answers.
/// </summary>
internal static class AnimeAppsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 21, 42, 0, DateTimeOffset.Now.Offset);
    private static AnimeTitle Title(int id = 1, string site = AnimeSites.AniList, int? episodes = 12, int? other = null) => new(site, id, "Frieren", "Sousou no Frieren", "TV", 2023, episodes, null, 8.8, 24, true, other);
    private static AnimeSiteState Site(string site = AnimeSites.AniList) => new(site, true, true, "alex_watches", AnimeRules.Ten, Watching: 4, Planning: 23, Completed: 112, Synced: Now.AddMinutes(-2));

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Listes d’anime : les cas partagés avec Mira pour iPhone", () => { Shared("fr"); Shared("en"); Lang.Use("fr"); return Task.CompletedTask; });
        await Test("Listes d’anime : la ligne d’un site dans chaque état, en anglais", () => English(() =>
        {
            Says(AnimeText.SiteLine(Site(), Now), "4 watching · 23 planning · 112 completed · synced 2 min ago");
            Says(AnimeText.SiteLine(Site() with { Synced = Now }, Now), "4 watching · 23 planning · 112 completed · synced just now");
            Says(AnimeText.SiteLine(Site() with { Problem = AnimeProblem.Down, Since = Now.AddMinutes(-2), Waiting = 2 }, Now), $"Not answering since {Time(Now.AddMinutes(-2))}. 2 episodes are waiting on your server and will be ticked when it is back.");
            Says(AnimeText.SiteLine(Site() with { Problem = AnimeProblem.Refused, Waiting = 1 }, Now), "No longer accepts Mira. 1 episode is waiting on your server and will be ticked when it is back.");
            Says(AnimeText.SiteAbout(Site() with { Name = "alex_watches" }, Now), "alex_watches · synced 2 min ago");
            Says(AnimeText.SiteAbout(Site() with { Name = "alex_watches", Problem = AnimeProblem.Refused }, Now), "alex_watches · No longer accepts Mira");
            var sent = new AnimeSent("1", Now, "tick", "Little Forest Diary", 17, 17, [AnimeSites.AniList], AnimeStatus.Watching);
            Says(AnimeText.SentLine(sent, Now), $"Episode 17 ticked · today, {Time(Now.ToLocalTime())}"); Says(AnimeText.SentLine(sent with { At = Now.AddDays(-1) }, Now), "Episode 17 ticked · yesterday");
            Says(AnimeText.SentLine(sent with { Undone = true, At = Now.AddDays(-9) }, Now), "Undone · " + Day(Now.AddDays(-9).ToLocalTime())); Says(AnimeText.SentState(0) + ", " + AnimeText.SentState(3), "Nothing yet, 3 in 30 days");
            Assert(AnimeText.SiteLine(Site() with { Problem = AnimeProblem.SignIn, Ends = Now.AddDays(-1) }, Now).StartsWith("Connection ended on ", StringComparison.Ordinal), "Its key ended");
        }));
        await Test("Listes d’anime : la bannière dit quoi faire, et que rien n’est perdu", () => English(() =>
        {
            var ended = Site() with { Problem = AnimeProblem.SignIn, Waiting = 3 };
            var banner = AnimeText.Banner(ended, [ended, Site(AnimeSites.Mal)]);
            Assert(banner is ("AniList asks you to sign in again.", "Its connection lasts one year. Nothing was lost: 3 episodes are waiting to be ticked there."), banner?.Text ?? "none");
            var refused = Site(AnimeSites.Mal) with { Problem = AnimeProblem.Refused };
            Assert(AnimeText.Banner(refused, [Site(), refused]) is ("MyAnimeList no longer accepts Mira.", "Finished episodes are kept on your server. AniList still works."), "MyAnimeList turned Mira away");
            Assert(AnimeText.Banner(refused, [refused])?.Text == "Finished episodes are kept on your server.", "Alone");
            Assert(AnimeText.Banner(Site(), [Site()]) is null && AnimeText.Banner(Site() with { Problem = AnimeProblem.Down }, []) is null, "Nothing to do: no banner");
            AnimeListsState With(params AnimeSiteState[] sites) => new(sites, new(), [], []);
            Assert(With(ended, Site(AnimeSites.Mal)).Asks && !With(Site() with { Problem = AnimeProblem.Down }).Asks && !With(ended with { Connected = false }).Asks, "The amber dot");
        }));
        await Test("Listes d’anime : les messages : premier épisode coché, saison en doute, liste qui n’a pas pris", () => English(() =>
        {
            AnimeSent Sent(int from, int to, params string[] sites) => new("1", Now, "tick", "Frieren", from, to, sites, AnimeStatus.Watching);
            Says(AnimeText.FirstTicked(Sent(17, 17, "anilist", "mal")), "Episode 17 ticked on both lists");
            Says(AnimeText.FirstTicked(Sent(8, 9, "mal")), "Episodes 8 to 9 ticked on MyAnimeList");
            Says(AnimeText.NotTicked(new("k", "i", "Frieren", 2, 1)), "Not ticked: which anime is Season 2 of Frieren?");
            Says(AnimeText.NotTicked(new("k", "i", "Your Name.", null, 1)), "Not ticked: which anime is Your Name.?");
            Says(AnimeText.NotTaken(["mal"]), "MyAnimeList didn’t take the change.");
            Says(AnimeText.MoveText(1, true), "Mira ticked 1 episode on the wrong anime, on both lists. It can take it back there and tick it on the right one.");
        }));
        await Test("Listes d’anime : la fiche dit ce que l’autre liste a de différent", () => English(() =>
        {
            AnimeOnSite On(string site, int progress, AnimeStatus status = AnimeStatus.Watching) => new(site, Title(site: site), new(status, progress), AnimeRules.Ten);
            AnimeOnTitle Of(params AnimeOnSite[] sites) => new(AnimeOnTitle.Linked, "k", 1, sites, AnimeSites.AniList);
            Says(AnimeText.Both(Of(On("anilist", 17), On("mal", 17))), "Changes go to both.");
            Says(AnimeText.Both(Of(On("anilist", 17), On("mal", 12))), "Changes go to both. MyAnimeList is at episode 12.");
            Says(AnimeText.Both(Of(On("anilist", 17), On("mal", 17, AnimeStatus.Paused))), "Changes go to both. MyAnimeList says Paused.");
            Says(AnimeText.Both(Of(On("anilist", 17), On("mal", 0) with { Entry = null })), "Changes go to both. It is not on MyAnimeList yet.");
        }));
        await Test("Listes d’anime : l’entrée changée dans le menu : montrée tout de suite, envoyée une fois, ensemble", () =>
        {
            var edit = new AnimeEditing(Title(), new(AnimeStatus.Watching, 10, 80), AnimeRules.Ten);
            Assert(!edit.Changed && edit.Take() == (null, null, null), "Nothing yet");
            edit.Episodes(true); edit.Score(true);
            Assert(edit is { Changed: true, Now: { Status: AnimeStatus.Watching, Progress: 11, Score: 90 } } && edit.Take() == (null, 11, 90) && !edit.Changed, "One press of each");
            edit.Episodes(true); edit.Episodes(true);
            Assert(edit.Now is { Status: AnimeStatus.Completed, Progress: 12 } && edit.Take() == (null, 12, null), "The last episode completes it, one press more does nothing");
            edit.Choose(AnimeStatus.Completed); Assert(!edit.Changed, "The same status");
            edit.Choose(AnimeStatus.Paused); edit.Episodes(false);
            var sent = edit.Take();
            Assert(edit.Now is { Progress: 11 } now && sent.Status == now.Status && AnimeRules.Edit(new(AnimeStatus.Completed, 12, 90), sent.Status, sent.Progress, sent.Score, 12).Same(now), "What is sent makes what is shown");
            var none = new AnimeEditing(Title(), null, AnimeRules.Ten);
            none.Episodes(false); none.Score(false); Assert(none.Now is null && !none.Changed, "Under zero");
            none.Episodes(true); Assert(none.Now is { Status: AnimeStatus.Watching, Progress: 1 }, "On no list yet");
            Assert(AnimeEditing.Ids(Title(5, other: 9)) == (5, 9) && AnimeEditing.Ids(Title(9, AnimeSites.Mal, other: 5)) == (5, 9) && AnimeEditing.Ids(Title(5)) == (5, null), "The two ids");
            return Task.CompletedTask;
        });
        await Test("Listes d’anime : un titre absent s’obtient comme un titre de Découvrir ; la barre d’une affiche", () =>
        {
            var film = MyList.Discovered(new(Title(episodes: 1), null, Tmdb: 128));
            Assert(film is { Id: 128, Show: false, Name: "Frieren", OriginalName: "Sousou no Frieren", Year: 2023, Language: "ja" }, "A film");
            Assert(MyList.Discovered(new(Title(), null, Tmdb: 7, TmdbShow: true)) is { Id: 7, Show: true } && MyList.Discovered(new(Title(), null)) is { Id: 0, Show: true } && !MyList.Discovered(new(Title(episodes: 1), null)).Show, "A series, known to TMDB or not");
            Assert(MyList.Share(new(Title(), new(AnimeStatus.Watching, 6))) == .5 && MyList.Share(new(Title(episodes: null), new(AnimeStatus.Watching, 6))) == 0 && MyList.Share(new(Title(), null)) == 0, "Half of it");
            return Task.CompletedTask;
        });
        await Test("Listes d’anime : ce que l’app demande à l’extension, et ce qu’elle fait de ses réponses", async () =>
        {
            string? asked = null, sent = null; HttpStatusCode status = HttpStatusCode.OK; string answer = "", type = "application/json";
            using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "u", "Alex", "", "d"), new Handler(async request =>
            {
                asked = request.Method + " " + request.RequestUri!.PathAndQuery; sent = request.Content is null ? null : await request.Content.ReadAsStringAsync();
                return new(status) { Content = new StringContent(answer, Encoding.UTF8, type) };
            }));
            answer = "{\"address\":\"https://anilist.co/api/v2/oauth/authorize?client_id=1&response_type=token\"}";
            Assert((await client.AnimeSignInAsync(AnimeSites.AniList)).StartsWith("https://anilist.co/", StringComparison.Ordinal) && asked == "POST /Mira/lists/anilist/start", asked!);
            foreach (var wrong in new[] { "http://anilist.co/x", "https://anilist.co.example.org/x", "https://myanimelist.net/x", "file:///C:/x.exe", "" })
            {
                answer = $"{{\"address\":\"{wrong}\"}}";
                Assert(await Throws(() => client.AnimeSignInAsync(AnimeSites.AniList)) is AnimeListsException, "Opened in the browser: " + wrong);
            }
            answer = "{\"failed\":[\"mal\"]}";
            var failed = await client.AnimeChangeAsync(5, null, "k", AnimeStatus.Watching, 3);
            Assert(failed is ["mal"] && asked == "PUT /Mira/lists/entry" && sent == "{\"anilist\":5,\"key\":\"k\",\"status\":\"Watching\",\"progress\":3}", sent!);
            answer = "{\"whole\":false}"; Assert(!await client.AnimeUndoAsync("a/b") && asked == "POST /Mira/lists/journal/a%2Fb/undo", asked!);
            answer = "{\"found\":[{\"site\":\"anilist\",\"id\":7,\"name\":\"X\",\"out\":true}]}"; Assert(await client.AnimeSearchAsync("a&b") is [{ Id: 7 }] && asked == "GET /Mira/lists/search?q=a%26b", asked!);
            // Nothing (204): no page kept yet.
            status = HttpStatusCode.NoContent; answer = ""; Assert(await client.AnimePageAsync(kept: true) is null && asked == "GET /Mira/lists/page?kept=true&again=false", asked!);
            // An older extension: no such route, or its page in answer to every address.
            status = HttpStatusCode.NotFound; Assert(await client.AnimeListsAsync() is null, "404");
            status = HttpStatusCode.OK; type = "text/html"; answer = "<html>"; Assert(await client.AnimeListsAsync() is null, "Its page as the answer");
            type = "application/json"; status = HttpStatusCode.Conflict;
            Assert(await Throws(() => client.AnimeSignedInAsync(AnimeReturn.Read("mira://anilist#access_token=secret-key")!)) is AnimeListsException { NotAsked: true } refused && !refused.ToString().Contains("secret-key"), "A sign-in nobody asked for");
            status = HttpStatusCode.BadGateway; answer = "{\"problem\":\"SignIn\"}"; Assert(await Throws(() => client.AnimeSearchAsync("x")) is AnimeListsException { Problem: AnimeProblem.SignIn }, "Its key ended");
            answer = "{}"; Assert(await Throws(() => client.AnimeSearchAsync("x")) is AnimeListsException { Problem: AnimeProblem.Down }, "Down");
            status = HttpStatusCode.OK; type = "image/png"; answer = "png"; Assert((await client.AnimeImageAsync("https://s4.anilist.co/a.png"))?.Length == 3 && asked == "GET /Mira/lists/image?url=https%3A%2F%2Fs4.anilist.co%2Fa.png", asked!);
            type = "text/html"; Assert(await client.AnimeImageAsync("https://s4.anilist.co/a.png") is null, "Not a picture");
        });
    }

    /// <summary>tests/fixtures/anime-lists.json, read by Mira for iPhone too (AnimeListsTests.swift): the same rules, the same words.</summary>
    private static void Shared(string language)
    {
        Lang.Use(language);
        var x = JsonNode.Parse(File.ReadAllText(Path.Combine(Repository() ?? throw new IOException("No repository"), "tests", "fixtures", "anime-lists.json")))!;
        T Read<T>(JsonNode? node) => node.Deserialize<T>(AnimeWire.Json)!;
        string Word(JsonNode node) => (string)node[language]!;
        foreach (var c in x["edit"]!.AsArray())
        {
            var want = Read<AnimeEntry>(c!["want"]);
            var found = AnimeRules.Edit(Read<AnimeEntry?>(c["now"]), Read<AnimeStatus?>(c["status"]), (int?)c["progress"], (int?)c["score"], (int?)c["episodes"]);
            Assert(found.Same(want) && found.Again == want.Again, $"{c.ToJsonString()}: {found}");
        }
        foreach (var c in x["scores"]!.AsArray()) Says(AnimeRules.Score((int)c!["score"]!, (string?)c["format"]), Word(c));
        foreach (var c in x["steps"]!.AsArray()) Assert(AnimeRules.Step((int)c!["score"]!, (bool)c["up"]!, (string?)c["format"]) == (int)c["want"]!, c.ToJsonString());
        foreach (var c in x["returns"]!.AsArray())
        {
            var found = AnimeReturn.Read((string)c!["link"]!); var want = c["want"];
            Assert(want is null ? found is null : found is not null && found.Site == (string?)want["site"] && found.Token == (string?)want["token"] && found.Seconds == (int?)want["seconds"] && found.Code == (string?)want["code"] && found.State == (string?)want["state"] && found.Refused == ((bool?)want["refused"] ?? false), c.ToJsonString());
        }
        foreach (var c in x["sites"]!.AsArray())
        {
            var site = Read<AnimeSiteState>(c!["site"]);
            Says(AnimeText.SiteLine(site, Now), Word(c));
            var banner = AnimeText.Banner(site, [site]);
            Assert(c["banner"] is { } wanted ? banner is { } said && said.Lead == (string?)wanted[language]![0] && said.Text == (string?)wanted[language]![1] : banner is null, $"{banner}");
        }
        foreach (var c in x["sent"]!.AsArray()) Says(AnimeWire.Said(new("1", Now, (string)c!["kind"]!, "Frieren", (int)c["from"]!, (int)c["to"]!, ["anilist"], Read<AnimeStatus>(c["status"]), (bool)c["undone"]!)), Word(c));
        foreach (var c in x["lines"]!.AsArray()) Says(MyList.Line(new(AnimeSites.AniList, Read<AnimeTitle>(c!["title"]), Read<AnimeEntry?>(c["entry"]), AnimeRules.Ten)), Word(c));
        foreach (var c in x["season"]!.AsArray())
        {
            var line = MyList.SeasonLine(Read<AnimeOnTitle?>(c!["on"]), (int?)c["season"], (int)c["seen"]!, (int)c["total"]!);
            if (c["kind"] is null) { Assert(line is null, $"Nothing to say: {line}"); continue; }
            var said = Read<string[]>(c[language]);
            Assert(line is not null && line.Kind.ToString() == (string?)c["kind"], $"{line}");
            Says(line!.Lead, said[0]); Says(line.Rest, said[1]); Says(line.Said, said[2]);
        }
        foreach (var c in x["both"]!.AsArray())
        {
            AnimeOnSite On(string site, AnimeEntry? entry) => new(site, Title(site: site), entry, AnimeRules.Ten);
            Says(AnimeText.Both(new(AnimeOnTitle.Linked, "k", 1, [On("anilist", new(AnimeStatus.Watching, 17)), On("mal", c!["progress"] is { } n ? new(Read<AnimeStatus>(c["status"]), (int)n) : null)], AnimeSites.AniList)), Word(c));
        }
        foreach (var c in x["cards"]!.AsArray())
        {
            var card = new AnimeCard(Read<AnimeTitle>(c!["title"]), Read<AnimeEntry?>(c["entry"]));
            Assert(Math.Abs(MyList.Share(card) - (double)c["share"]!) < .001, "Share");
            Says(MyList.ReadyLine(card), Word(c["ready"]!)); Says(AnimeText.CardLine(card.Title), Word(c["card"]!));
            Says(AnimeText.FinishedLine(card, AnimeRules.Ten), Word(c["finished"]!)); Says(card.Title.Facts, Word(c["facts"]!));
        }
        foreach (var c in x["notices"]!.AsArray())
        {
            Says((string?)c!["what"] switch
            {
                "first" => AnimeText.FirstTicked(new("1", Now, "tick", "Frieren", (int)c["from"]!, (int)c["to"]!, Read<string[]>(c["sites"]), AnimeStatus.Watching)),
                "season" => AnimeText.NotTicked(new("k", "i", (string)c["name"]!, (int?)c["season"], 1)),
                _ => AnimeText.NotTaken(Read<string[]>(c["sites"]))
            }, Word(c));
        }
    }

    private static Task English(Action check) { Lang.Use("en"); try { check(); } finally { Lang.Use("fr"); } return Task.CompletedTask; }
    private static void Says(string said, string wanted) => Assert(said == wanted, $"« {said} » instead of « {wanted} »");
    private static async Task<Exception?> Throws(Func<Task> act) { try { await act(); return null; } catch (IOException ex) { return ex; } }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request);
    }
}
