using Mira.Core;

/// <summary>A playback opening on the title's own picture (decision of 2026-12-23): <see cref="HouseLights"/>, <see cref="Artwork.Waiting"/>.</summary>
internal static class HouseLightsTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Run(HouseLights x, double ms) { for (; ms > 1e-9; ms -= 10) x.Advance(Math.Min(10, ms)); }
    private static double[] Shown(HouseLights x) => [x.Grown, x.Light, x.Black, x.Words, x.Veils, x.Frame, x.Told, x.Line, x.Zoom * 10];

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("La salle s’éteint : depuis la fiche, part de la fiche telle quelle et finit sur l’image baissée, à toute la fenêtre", () =>
        {
            var lights = new HouseLights(HouseLights.From.Page, picture: true, quick: false);
            Assert(lights is { Grown: 0, Light: 1, Words: 1, Veils: 1, Frame: 1, Told: 0, Line: 0, Zoom: 1, Alone: false }, "the first frame is not the page as it was");
            Run(lights, HouseLights.Left); Assert(lights is { Words: 0, Veils: 0, Frame: 0, Alone: true } && lights.Light > HouseLights.Dimmed, "something of the page still shows when the player takes its place");
            Run(lights, HouseLights.Down - HouseLights.Left); Assert(lights is { Grown: 1, Told: 1, Lowered: 0, Line: 0 } && Math.Abs(lights.Light - HouseLights.Dimmed) < 1e-9, "the lights are not down at 420 ms");
            // Veils that hide half of the picture leave while it goes down: the eye sees it darken all along (34, 45 then 27 of brightness on the Dell).
            var seen = new HouseLights(HouseLights.From.Page, picture: true, quick: false); var darkest = 1.0;
            for (var ms = 0; ms <= HouseLights.Down; ms += 4) { var now = seen.Light * (1 - .47 * seen.Veils); Assert(now < darkest * 1.03, $"the picture grows lighter at {ms} ms"); darkest = Math.Min(darkest, now); seen.Advance(4); }
            Run(lights, 600); Assert(lights is { Line: 1, Done: false } && lights.Runs is >= -HouseLights.Runner and < HouseLights.Track, "a long wait shows no light running");
            return Task.CompletedTask;
        });
        await test("La salle s’éteint : ailleurs que sur la fiche, le noir d’abord, puis l’image ; jamais les deux pages mêlées", () =>
        {
            var lights = new HouseLights(HouseLights.From.Library, picture: true, quick: false);
            for (var ms = 0; ms < 1200; ms += 4) { Assert(lights.Light == 0 || lights.Black >= 1, $"the picture shows over the library at {ms} ms"); lights.Advance(4); }
            Assert(Math.Abs(lights.Light - HouseLights.Dimmed) < 1e-9 && lights.Zoom == 1, "the picture is not there in the end");
            // The next episode: the player is black already. Its picture comes late from Jellyfin: it rises then.
            var next = new HouseLights(HouseLights.From.Player, picture: false, quick: false);
            Assert(next is { Alone: true, Black: 1, Light: 0 }, "the next episode does not start from black");
            Run(next, 800); Assert(next is { Light: 0, Told: 1 }, "no picture yet, and its name is not there");
            next.PictureCame(); Assert(next.Light == 0, "the picture jumps in"); Run(next, 300); Assert(Math.Abs(next.Light - HouseLights.Dimmed) < 1e-9, "the late picture did not rise");
            return Task.CompletedTask;
        });
        await test("La salle s’éteint : un départ rapide n’affiche aucun nom qui clignote", () =>
        {
            var lights = new HouseLights(HouseLights.From.Page, picture: true, quick: true);
            Run(lights, HouseLights.Quick); Assert(lights.Told == 0, "its name shows before 500 ms");
            Run(lights, 260); Assert(lights is { Told: 1, Line: < 1 }, "its name never comes");
            return Task.CompletedTask;
        });
        await test("La salle s’éteint : abandonnée à tout moment, chaque couche repart de ce qu’elle montre et la page revient", () =>
        {
            foreach (var from in new[] { HouseLights.From.Page, HouseLights.From.Library })
                for (var turn = 0; turn <= 1500; turn += 30)
                {
                    var lights = new HouseLights(from, picture: true, quick: false); Run(lights, turn);
                    var before = Shown(lights); lights.Back(); var after = Shown(lights);
                    for (var i = 0; i < before.Length; i++) Assert(Math.Abs(before[i] - after[i]) < 1e-9, $"layer {i} jumps on giving up at {turn} ms");
                    Run(lights, HouseLights.Return);
                    Assert(lights is { Done: true, Words: 1, Veils: 1, Frame: 1, Told: 0, Line: 0 } && (from == HouseLights.From.Page ? lights is { Grown: 0, Light: 1 } : lights is { Black: 0, Light: 0 }), $"the page is not back after {turn} ms");
                }
            return Task.CompletedTask;
        });
        await test("La salle s’éteint : l’image de la série pour un épisode, jamais la sienne ; son nom en court", () =>
        {
            var episode = new MediaItem { Id = "e4", Type = "Episode", Name = "Le départ", SeriesName = "Courte HLS", ParentIndexNumber = 1, IndexNumber = 4, BackdropImageTags = ["own"], ParentBackdropItemId = "s", ParentBackdropImageTags = ["series"] };
            episode.ImageTags["Primary"] = "still";
            Assert(Artwork.Waiting(episode) == new ImageRef("s", "Backdrop", "series"), "an episode's own picture tells what happens");
            Assert(Artwork.Waiting(new MediaItem { Id = "e", Type = "Episode", BackdropImageTags = ["own"] }) == Artwork.None, "an episode without its series' picture");
            Assert(Artwork.Waiting(new MediaItem { Id = "f", Type = "Movie", BackdropImageTags = ["b"] }) == new ImageRef("f", "Backdrop", "b"), "a film's picture");
            var series = new MediaItem { Id = "s", Type = "Series" }; episode = episode with { SeriesId = "s" };
            Assert(HouseLights.Owns(series, episode) && HouseLights.Owns(episode, episode) && HouseLights.Owns(episode, episode with { Id = "e5" }), "an episode from its series' page");
            Assert(HouseLights.Owns(new MediaItem { Id = "f", Type = "Movie" }, new MediaItem { Id = "t", Type = "Trailer" }), "a trailer from its film's page");
            Assert(!HouseLights.Owns(new MediaItem { Id = "f", Type = "Movie" }, new MediaItem { Id = "g", Type = "Movie" }) && !HouseLights.Owns(new MediaItem { Id = "f", Type = "Movie" }, episode), "a similar title, over another film's picture");
            Assert(PlayerText.Short(episode) == "S1 É4 · Le départ", PlayerText.Short(episode));
            Assert(PlayerText.Short(new MediaItem { Type = "Episode", Name = "Episode 7", ParentIndexNumber = 2, IndexNumber = 7 }) == "S2 É7", "a generic name is repeated");
            Assert(PlayerText.Short(new MediaItem { Type = "Movie", Name = "Dune" }) == "", "a film has a line");
            return Task.CompletedTask;
        });
    }
}
