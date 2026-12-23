using Mira.Core;

/// <summary>What Mira says on its own, never over a screen nor a film (the Dell, 2026-12-23): <see cref="Reminders"/>.</summary>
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
    }
}
