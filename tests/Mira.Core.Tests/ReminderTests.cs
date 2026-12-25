using System.IO;
using Mira.Core;

/// <summary>
/// What Mira says in its window (Windows and Mac): on its own, never over a screen nor a film (the Dell, 2026-12-23):
/// <see cref="Reminders"/>; how long it stays, <see cref="NoticeClock"/>, and where, <see cref="NoticePlace"/>.
/// </summary>
internal static class ReminderTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Rappels : jamais par-dessus un écran, un film ou un autre avis ; il s’efface quand l’un arrive et revient le premier", () =>
        {
            var reminders = new Reminders(); Reminder firewall = new("Firewall", "Update", () => { }), update = new("Update ready", "Restart", () => { });
            // « What's new » opens at the start: it waits.
            reminders.Add(firewall); reminders.Add(update);
            Assert(reminders.Next(false) is null && reminders.Shown is null, "over a screen");
            Assert(reminders.Next(true) == firewall && reminders.Shown == firewall, "the first one, once free");
            Assert(reminders.Next(true) is null, "two at once");
            // A film: it steps back, and is the first to come again.
            Assert(reminders.StepBack() && reminders.Shown is null && !reminders.StepBack(), "steps back once");
            Assert(reminders.Next(false) is null && reminders.Next(true) == firewall, "first again");
            // Closed: the next one, then nothing more.
            reminders.Close();
            Assert(reminders.Next(true) == update, "the next one"); reminders.Close();
            Assert(reminders.Next(true) is null, "said again once closed");
            return Task.CompletedTask;
        });
        await test("Rappels : redit, une seule fois et comme dit en dernier ; retiré s’il ne tient plus", () =>
        {
            var reminders = new Reminders(); var acted = "";
            reminders.Add(new("Restart Jellyfin", "Restart", () => acted = "first")); reminders.Add(new("Restart Jellyfin", "Restart", () => acted = "last"));
            reminders.Next(true)!.Act(); Assert(acted == "last", "as last said");
            // On screen already: not queued behind itself.
            reminders.Add(new("Restart Jellyfin", "Restart", () => { })); reminders.Close();
            Assert(reminders.Next(true) is null, "twice");
            reminders.Add(new("Restart Jellyfin", "Restart", () => { })); reminders.Withdraw("Restart Jellyfin");
            Assert(reminders.Next(true) is null, "withdrawn");
            return Task.CompletedTask;
        });
        await test("Avis : son temps ne court que devant quelqu’un, attend sous le pointeur, et repart entier au suivant", () =>
        {
            // The beats until it leaves; 0: it does not within a minute.
            static int Beats(NoticeClock clock, bool held = false) { for (var i = 1; i <= 240; i++) if (clock.Beat(held)) return i; return 0; }
            var six = (int)(Legibility.NoticeDuration("Copied.") / NoticeClock.Every);
            var clock = new NoticeClock(); clock.Start("Copied.");
            Assert(!clock.Seen && Beats(clock) == 0, "Nobody there: it stays");
            clock.Touched();
            Assert(clock.Seen && Beats(clock) == six && six == 24, "Six seconds once someone is there");
            clock.Start("Copied.", seen: true); Assert(Beats(clock) == six, "Said another way too: at once");
            // Read under the pointer: never gone meanwhile, a moment more after.
            clock.Start("Copied."); clock.Touched(); for (var i = 1; i < six; i++) clock.Beat(held: false);
            Assert(Beats(clock, held: true) == 0 && Beats(clock) == NoticeClock.Released / NoticeClock.Every, "Three seconds after the pointer");
            // The pointer on it is someone; a message with plenty of time left loses none.
            clock.Start(new string('a', 2000)); clock.Beat(held: true);
            Assert(clock.Seen && Beats(clock) == 80, "Twenty seconds, whole");
            // The next one starts again, unseen.
            clock.Start("Next."); Assert(!clock.Seen && Beats(clock) == 0, "The next one waits too");
            return Task.CompletedTask;
        });
        await test("Avis : en haut au milieu, sous « Hors connexion » seulement où il le couvrirait, noir sur blanc comme sur l’alerte", () =>
        {
            Assert(NoticePlace.From(1440, 640, 0) == NoticePlace.Top && NoticePlace.From(960, 640, 0) == NoticePlace.Top, "No badge");
            Assert(NoticePlace.From(1440, 640, 300) == NoticePlace.Top, "A large window holds both");
            Assert(NoticePlace.From(960, 640, 300) == NoticePlace.UnderBadge && NoticePlace.From(960, 300, 300) == NoticePlace.Top, "The smallest window: only a long message goes under");
            Assert(NoticePlace.From(960, 960 - 2 * (300 + NoticePlace.Gap), 300) == NoticePlace.Top, "Just clear of it");
            Assert(NoticePlace.From(2560, 1280, 0, 2) == 20 && NoticePlace.From(1280, 1200, 300, 5) == 50, "Couch mode: its room grows with it");
            // The window's own buttons (3 × 46) are never reached: the widest message, in the smallest window.
            Assert((960 + 640) / 2 + NoticePlace.Gap <= 960 - 3 * 46, "Over the window's buttons");
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            string Value(string token) => tokens.RootElement.GetProperty("colors").GetProperty(token).GetProperty("value").GetString()!;
            foreach (var ground in new[] { "accent", "danger" })
                Assert(Legibility.Contrast(Value("onAccent"), Value(ground)) >= 7, $"{ground}: {Legibility.Contrast(Value("onAccent"), Value(ground)):0.0}");
            return Task.CompletedTask;
        });
    }
}
