using System.Globalization;
using System.IO;
using Mira.Core;
using static TestSupport;

/// <summary>Mira in English or in French: which language, plurals, dates and numbers.</summary>
internal static class LanguageTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US"), France = CultureInfo.GetCultureInfo("fr-FR");

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Langue : celle des réglages, sinon celle de l’installation, sinon le français d’un système en français, sinon l’anglais", () =>
        {
            Assert(Lang.Resolve("", null, CultureInfo.GetCultureInfo("de-DE")) == "en", "German system");
            Assert(Lang.Resolve("", null, CultureInfo.GetCultureInfo("en-GB")) == "en", "English system");
            Assert(Lang.Resolve(null, null, CultureInfo.GetCultureInfo("fr-CA")) == "fr", "French system (Canada)");
            Assert(Lang.Resolve("", null, CultureInfo.InvariantCulture) == "en", "Invariant system");
            Assert(Lang.Resolve("", "french", Us) == "fr" && Lang.Resolve("", "english", France) == "en", "Installer's choice");
            Assert(Lang.Resolve("en", "french", France) == "en" && Lang.Resolve("fr", "english", Us) == "fr", "Settings' choice");
            Assert(Lang.Resolve("de", "dutch", Us) == "en" && Lang.Resolve(" FR ", null, Us) == "fr", "Unknown choices are ignored");
            return Task.CompletedTask;
        });
        await Test("Langue : dates et nombres au format de la langue, celui du système quand il est de la même langue", () =>
        {
            Lang.Use("en", CultureInfo.GetCultureInfo("de-DE"));
            Assert(Lang.Code == "en" && !Lang.IsFrench && Lang.Culture.Name == "en-US", "English on a German format: " + Lang.Culture.Name);
            Lang.Use("en", CultureInfo.GetCultureInfo("en-GB"));
            Assert(Lang.Culture.Name == "en-GB", "British format kept: " + Lang.Culture.Name);
            Lang.Use("fr", CultureInfo.GetCultureInfo("fr-CA"));
            Assert(Lang.IsFrench && Lang.Culture.Name == "fr-CA", "Canadian French kept: " + Lang.Culture.Name);
            Lang.Use("fr", Us);
            Assert(Lang.Culture.Name == "fr-FR", "French on an American format: " + Lang.Culture.Name);
            Lang.Use("xx", Us);
            Assert(Lang.Code == "en", "Unknown code");

            var evening = new DateTime(2026, 11, 3, 22, 14, 0);
            Lang.Use("fr", France);
            Assert(Lang.L("Lecture", "Play") == "Lecture", "French text");
            Assert(Lang.Time(evening) == "22:14" && Lang.Day(evening) == "3 novembre" && Lang.Date(evening) == "3 novembre 2026", $"French date: {Lang.Time(evening)} {Lang.Day(evening)} {Lang.Date(evening)}");
            Assert(Lang.Number(0.75, "0.##") == "0,75", "French decimal comma");
            Lang.Use("en", Us);
            Assert(Lang.L("Lecture", "Play") == "Play", "English text");
            // ICU and Windows write the space before PM differently (narrow no-break or plain).
            var time = Lang.Time(evening).Replace(' ', ' ').Replace(' ', ' ');
            Assert(time == "10:14 PM" && Lang.Day(evening) == "November 3" && Lang.Date(evening) == "November 3, 2026", $"English date: {time} {Lang.Day(evening)} {Lang.Date(evening)}");
            Assert(Lang.Number(0.75, "0.##") == "0.75", "English decimal point");
            Lang.Use("en", CultureInfo.GetCultureInfo("en-GB"));
            Assert(Lang.Day(evening) == "3 November" && Lang.Time(evening) == "22:14", $"British date: {Lang.Day(evening)} {Lang.Time(evening)}");
            return Task.CompletedTask;
        });
        await Test("Langue : un pourcentage a son espace en français seulement (volume, touches 1 à 9 du lecteur)", () =>
        {
            Lang.Use("fr", France);
            Assert(VolumeBoost.Text(60) == "60 %" && PlayerKeyboard.Action("D4", PlayerKeyboard.Layout.PcAzerty) == "40 %", $"In French: {VolumeBoost.Text(60)}, {PlayerKeyboard.Action("D4", PlayerKeyboard.Layout.PcAzerty)}");
            Lang.Use("en", Us);
            Assert(VolumeBoost.Text(60) == "60%" && PlayerKeyboard.Action("D4", PlayerKeyboard.Layout.PcQwerty) == "40%", $"In English: {VolumeBoost.Text(60)}, {PlayerKeyboard.Action("D4", PlayerKeyboard.Layout.PcQwerty)}");
            return Task.CompletedTask;
        });
        await Test("Langue : pluriels de chaque langue (0 au singulier en français, au pluriel en anglais)", () =>
        {
            string Episodes(long n) => Lang.Count(n, "épisode", "épisodes", "episode", "episodes");
            Lang.Use("fr", France);
            Assert(Episodes(0) == "0 épisode" && Episodes(1) == "1 épisode" && Episodes(2) == "2 épisodes", $"French: {Episodes(0)}, {Episodes(1)}, {Episodes(2)}");
            Lang.Use("en", Us);
            Assert(Episodes(0) == "0 episodes" && Episodes(1) == "1 episode" && Episodes(12) == "12 episodes", $"English: {Episodes(0)}, {Episodes(1)}, {Episodes(12)}");
            Assert(Lang.Plural(1, "titre", "titres", "title", "titles") == "title", "Noun alone");
            return Task.CompletedTask;
        });
        await Test("Language: a text agrees with its count, one included, and a day in French has its article", () =>
        {
            static void Says(string? said, string expected) => Assert(said == expected, $"« {said} », not « {expected} »");
            var now = new DateTimeOffset(2026, 12, 26, 21, 0, 0, TimeSpan.Zero);
            MediaItem Episode(int number) => new() { Id = "e" + number, Name = "", Type = "Episode", ParentIndexNumber = 1, IndexNumber = number };
            // Four that don't follow each other: three are named, one is left.
            List<MediaItem> missing = [Episode(1), Episode(3), Episode(5), Episode(7)];
            PackMatch File(MediaItem? on) => new(new("x.srt", []), on, ("srt", "fra", false, false));
            Mira.Core.AnimeLists.AnimeSiteState down = new(Mira.Core.AnimeLists.AnimeSites.AniList, true, true, "alex", Mira.Core.AnimeLists.AnimeRules.Ten) { Problem = Mira.Core.AnimeLists.AnimeProblem.Down, Since = now.AddDays(-2) };
            Lang.Use("fr", France);
            Says(MediaQuality.Left(TimeSpan.FromSeconds(20)), "1 min restante"); Says(MediaQuality.Left(TimeSpan.FromMinutes(60)), "1 h 00 restante");
            Says(MediaQuality.Left(TimeSpan.FromMinutes(2)), "2 min restantes"); Says(MediaQuality.Left(TimeSpan.FromMinutes(61)), "1 h 01 restantes");
            Says(Mira.Core.Family.SecurityText.Strength(1), "1 caractère · encore 9"); Says(Mira.Core.Family.SecurityText.Strength(4), "4 caractères · encore 6"); Says(Mira.Core.Family.SecurityText.Strength(12), "12 caractères · bien");
            Says(Mira.Core.Family.SecurityText.ProtectedOf(1, 1), "1 sur 1 protégé"); Says(Mira.Core.Family.SecurityText.ProtectedOf(2, 3), "2 sur 3 protégés");
            Says(SeasonSubtitles.Lead([File(missing[0]), File(null), File(null)]), "1 fichier sur 3 correspond à un épisode · Français");
            Says(SeasonSubtitles.Lead([File(missing[0]), File(missing[1]), File(null)]), "2 fichiers sur 3 correspondent à un épisode · Français");
            Says(Lang.AndMore(1), " et 1 autre"); Says(Lang.AndMore(3), " et 3 autres");
            Says(EpisodeCalendar.MissingText(missing), "4 épisodes manquants : S1 · É1, S1 · É3, S1 · É5 et 1 autre");
            Says(Mira.Core.AnimeLists.AnimeText.SiteLine(down, now), "Ne répond pas depuis le " + Lang.Day(now.AddDays(-2).ToLocalTime()) + ".");
            Says(Mira.Core.AnimeLists.AnimeText.SiteLine(down with { Since = now }, now), "Ne répond pas depuis " + Lang.Time(now.ToLocalTime()) + ".");
            Lang.Use("en", Us);
            Says(Mira.Core.Family.SecurityText.Strength(1), "1 character · 9 more"); Says(Mira.Core.Family.SecurityText.ProtectedOf(1, 1), "1 of 1 protected");
            Says(SeasonSubtitles.Lead([File(missing[0]), File(null), File(null)]), "1 of 3 files matches an episode · French"); Says(Lang.AndMore(1), " and 1 more");
            Says(Mira.Core.AnimeLists.AnimeText.SiteLine(down, now), "Not answering since " + Lang.Day(now.AddDays(-2).ToLocalTime()) + ".");
            return Task.CompletedTask;
        });
        await Test("Langue : les textes de Core en anglais, sans un mot de français (guide du téléphone, lecteur, groupe, accueil, durées)", () =>
        {
            Lang.Use("en", Us);
            var texts = new List<string>();
            void Add(params string?[] more) => texts.AddRange(more.OfType<string>());
            const string server = "http://127.0.0.1:8096", home = "http://192.168.1.20:8096", tailnet = "http://100.101.102.103:8096";
            JellyfinStartup.State service = new(true, true, false, true), noService = new(false, false, false, false);
            var now = new DateTimeOffset(2026, 10, 16, 21, 5, 0, TimeSpan.Zero);
            var box = new JellyfinFirewall.PublicNetwork("Wi-Fi", "Livebox-1234");
            var facts = new PhoneSetup.Facts[]
            {
                new(server, true, Web: false, Home: home, Admin: true, Tailnet: tailnet, TailnetAllowed: false, Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Public), Boot: noService),
                new(server, true, Web: true, Home: home, Admin: true, Tailnet: tailnet, TailnetAllowed: true, Firewall: new(JellyfinFirewall.Verdict.Open, JellyfinFirewall.Private), Boot: service,
                    Node: new(true, false, now.AddDays(3), false, "jellyfin-pc", now), Power: new(30, 0, null, false)),
                new(server, true, Web: true, Home: null, Admin: false, Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Public, Public: box), NetworkKept: true,
                    Node: new(true, null, now.AddDays(-1), true, null, now)),
                new(server, true, Web: true, Home: home, Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Private, Public: box with { Known = false })),
                new(server, true, Web: true, Home: home, Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Public, Public: box)),
                new(server, true, Web: true, Home: home, Firewall: new(JellyfinFirewall.Verdict.Closed, JellyfinFirewall.Domain)),
                new(server, true, Web: true, Home: home, Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Private, Kept: "Jellyfin Server")),
                new(server, true, Web: true, Home: home, Program: false),
                new(server, true, Web: true, Home: home, Firewall: new(JellyfinFirewall.Verdict.Open, JellyfinFirewall.Private), MiraRule: JellyfinFirewall.RuleState.Stale, Tailnet: tailnet),
                new(server, true, Web: null, Home: home, Answering: false, Down: LocalJellyfin.Verdict.Stopped, Boot: service),
                new(server, true, Web: null, Home: home, Answering: false, Down: LocalJellyfin.Verdict.Starting),
                new(server, true, Web: null, Home: home, Answering: false, Down: LocalJellyfin.Verdict.Failing),
                new(server, true, Web: null, Home: home, Answering: false, Tailnet: tailnet),
                new(server, true, Web: null, Home: home),
                new("http://192.168.1.30:8096", false, Web: true, Home: "http://192.168.1.30:8096"),
            };
            foreach (var step in facts.SelectMany(PhoneSetup.Steps)) Add(step.Title, step.Text, step.Action);
            foreach (var verdict in Enum.GetValues<LocalJellyfin.Verdict>()) if (LocalJellyfin.Says(verdict, true, "address already in use") is { } said) Add(said.Text, said.Action);
            Add(TailscaleNode.Warning(new(true, true, now.AddDays(2), false, "pc", now)), TailscaleNode.Warning(new(true, true, now, true, "pc", now)));
            Add(PlayerText.Track("2", null, "fra", "ac3", 6, forced: true, external: true).Label, PlayerText.Track("2", null, "fra", "ac3", 6, forced: true, external: true).Details, PlayerText.Track("3", null, null, null, 2).Label);
            Add(PlayerText.Subtitle(new MediaItem { Type = "Episode", Name = "Pilot", ParentIndexNumber = 0, IndexNumber = 1 }), new MediaItem { Type = "Series", ProductionYear = 2019 }.Subtitle,
                new MediaItem { RunTimeTicks = TimeSpan.FromMinutes(105).Ticks }.DurationLabel);
            Add(NewEpisodes.Text([new MediaItem { Type = "Episode", Name = "Pilot", ParentIndexNumber = 2, IndexNumber = 5 }]),
                NewEpisodes.Text([new MediaItem { ParentIndexNumber = 2, IndexNumber = 5 }, new MediaItem { ParentIndexNumber = 2, IndexNumber = 7 }]));
            foreach (var row in HomeLayout.Rows(null, [new LibrarySection("m", "Movies", "movies")])) Add(row.Title, HomeLayout.Detail(row));
            Add(SleepTimer.Duration(90), SleepTimer.Duration(120), WatchReport.Time(725), MediaQuality.EndsAt(new MediaItem { RunTimeTicks = TimeSpan.FromMinutes(30).Ticks }, new DateTime(2026, 10, 16, 21, 40, 0), false));
            Add(Together.GroupText(new("g", Together.GroupName("Marc"), ["Marc", "Léa"], "Idle")), Together.NamesText(["Marc", "Léa", "Sam", "Jo"]), Together.WaitingText("Marc"), Together.WaitingLead);
            Add(AccountData.SignedOut("this PC", false, true), AccountData.SignedOut("this PC", true, false), Friends.NameProblem("", []), Friends.NameProblem("<b>", []), Friends.NameProblem("marc", ["Marc"]));
            Add(SyncStatus.Describe(2, null, null, now).Text, SyncStatus.Describe(0, null, now, null).Text, SyncStatus.Describe(0, null, null, null).Text);
            Add(PlaybackFailures.When(now.AddDays(-1), now), PlaybackFailures.When(now.AddDays(-40), now));
            Add(ServerSearch.Searching, ServerSearch.Others, ServerSearch.NoneFound("this PC"), ServerSearch.SearchAgain);
            foreach (var where in Enum.GetValues<ServerSearch.Place>()) Add(ServerSearch.Said(new("http://192.168.1.20:8096/", "Living room", "nas", where), "this PC"));
            var french = texts.Where(x => x.IndexOfAny("àâçéèêëîïôûùüœ«»".ToCharArray()) >= 0 && !x.Contains("Léa") || x.Contains(" : ") || x.Contains(" ; ")).ToList();
            Assert(texts.Count > 80 && french.Count == 0, $"{texts.Count} texts; in French: " + string.Join(" | ", french));
            return Task.CompletedTask;
        });
        await Test("Langue : un groupe de Regarder ensemble se retrouve d’une langue à l’autre (« Groupe de Marc », “Marc’s group”)", () =>
        {
            Lang.Use("en", Us);
            Assert(Together.GroupName("Marc") == "Marc’s group", "English name: " + Together.GroupName("Marc"));
            Lang.Use("fr", France);
            Assert(Together.GroupName("Marc") == "Groupe de Marc", "French name: " + Together.GroupName("Marc"));
            Assert(Together.GroupHost("Groupe de Marc") == "Marc" && Together.GroupHost("Marc's group") == "Marc" && Together.GroupHost("Marc’s group") == "Marc"
                && Together.GroupHost("'s group") is null && Together.GroupHost("Soirée") is null, "Host of both forms");
            // A friend's Mira in French opens the link of a host whose Mira is in English, after the group was made again.
            Together.Group english = new("new-id", "Marc's group", ["Marc"], "Idle"), other = new("x", "Groupe de Léa", ["Léa", "Sam"], "Idle");
            Assert(Together.FindGroup([other, english], "old-id", "Marc") == english, "Found by its host across languages");
            // Shown in the language of the one who reads it, whatever Mira made it; the name kept by Jellyfin does not change
            // (Dell, 2026-12-27: « Groupe de agent », and a French name in an English Mira).
            Together.Group alexs = new("a", "Groupe de Alex", ["Alex"], "Idle");
            string Says(string name) => new Together.Group("g", name, [], "Idle").Label;
            Assert(Says("Groupe de Alex") == "Groupe d’Alex" && Says("Marc's group") == "Groupe de Marc" && Says("Soirée") == "Soirée" && Says("Groupe de ") == "Groupe de ", "Read in French: " + Says("Groupe de Alex") + " | " + Says("Marc's group"));
            Assert(Together.GroupText(alexs) == "Groupe d’Alex · 1 personne" && Together.IndicatorText(alexs, "Sam").StartsWith("En groupe · Groupe d’Alex · ", StringComparison.Ordinal), Together.GroupText(alexs) + " | " + Together.IndicatorText(alexs, "Sam"));
            Lang.Use("en", Us);
            Assert(Says("Groupe de Alex") == "Alex’s group" && Says("Marc's group") == "Marc’s group" && Says("Movie night") == "Movie night" && Together.GroupText(alexs) == "Alex’s group · 1 person", "Read in English: " + Says("Groupe de Alex"));
            return Task.CompletedTask;
        });
        await Test("Langue : l’installateur prend celle de Windows, ne la demande que si elle n’est ni l’anglais ni le français, et la garde pour Mira", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var script = File.ReadAllLines(Path.Combine(repository, "installer", "Mira.iss"));
            var messages = script.Select(x => System.Text.RegularExpressions.Regex.Match(x, @"^(french|english)\.(\w+)=")).Where(m => m.Success).GroupBy(m => m.Groups[2].Value).ToList();
            var unpaired = messages.Where(g => g.Select(m => m.Groups[1].Value).Distinct().Count() != 2).Select(g => g.Key).ToList();
            Assert(messages.Count > 5 && unpaired.Count == 0, "Messages without both languages: " + string.Join(", ", unpaired));
            var languages = script.Where(x => x.StartsWith("Name: \"", StringComparison.Ordinal) && x.Contains("MessagesFile", StringComparison.Ordinal)).ToList();
            Assert(languages is [var first, _] && first.Contains("\"english\"", StringComparison.Ordinal), "English first, the default when Windows' language is neither: " + string.Join(" | ", languages));
            Assert(script.Contains("ShowLanguageDialog=auto")
                && script.Contains(@"Root: HKCU; Subkey: ""Software\Mira""; ValueType: string; ValueName: ""Language""; ValueData: ""{language}""; Flags: uninsdeletevalue uninsdeletekeyifempty"), "Windows' own, or asked, then kept for Mira");
            Assert(Lang.Known("english") == "en" && Lang.Known("french") == "fr", "Inno Setup's names, read by Mira");
            return Task.CompletedTask;
        });
        await Test("Langue : les réglages gardent le choix, vide tant qu’il n’est pas fait", () =>
        {
            // Tracks before any choice: Mira's language first, after an anime's Japanese; a saved order is kept.
            Lang.Use("en", Us);
            Assert(new PlayerSettings() is { AudioLanguage: "jpn,ja,eng,en,fre,fra,fr", SubtitleLanguage: "eng,en,fre,fra,fr" }, "English defaults");
            var kept = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>("{\"AudioLanguage\":\"jpn,ja,fre,fra,fr,eng,en\"}", Json.Options)!;
            Assert(kept.AudioLanguage == "jpn,ja,fre,fra,fr,eng,en", "A saved order is kept: " + kept.AudioLanguage);
            var english = AccountChoices.Capture(null, new System.Text.Json.Nodes.JsonObject { ["settings"] = new System.Text.Json.Nodes.JsonObject { ["audioLanguages"] = "jpn,ja,eng,en,fre,fra,fr" } }, 5);
            Assert(english["settings"] is System.Text.Json.Nodes.JsonObject { Count: 0 }, "An English device left as it is writes nothing: " + english.ToJsonString());
            Lang.Use("fr", France);
            Assert(new PlayerSettings() is { AudioLanguage: "jpn,ja,fre,fra,fr,eng,en", SubtitleLanguage: "fre,fra,fr,eng,en" }, "French defaults");
            var settings = new PlayerSettings();
            Assert(settings.Language == "", "Not chosen by default");
            settings.Language = "fr";
            var read = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(System.Text.Json.JsonSerializer.Serialize(settings, Json.Options), Json.Options)!;
            Assert(read.Language == "fr", "Saved: " + read.Language);
            var old = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>("{\"Volume\":50}", Json.Options)!;
            Assert(old.Language == "", "A profile from before keeps no choice");
            return Task.CompletedTask;
        });
        await Test("Langues des pistes : celle de l’appareil d’abord, puis l’anglais, et chaque langue proposée (cas de languages.json)", () =>
        {
            var fixture = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Repository()!, "tests", "fixtures", "languages.json")))!;
            var listed = fixture["languages"]!.AsArray().Select(x => (x![0]!.GetValue<string>(), x[1]!.GetValue<string>())).ToList();
            Assert(listed.SequenceEqual(TrackLanguages.Known), "The same languages as the iPhone, in the same order");
            foreach (var (two, codes) in TrackLanguages.Known)
            {
                Assert(codes.Split(',').All(x => TrackLanguages.Two(x) == two), "Each code of " + two);
                Assert(PlayerText.Language(two) is not null && codes.Split(',').All(x => PlayerText.Language(x) == PlayerText.Language(two)), "Named in the menus: " + two);
            }
            foreach (var row in fixture["start"]!.AsArray())
            {
                var (device, mira) = (row!["device"]!.GetValue<string>(), row["mira"]!.GetValue<string>());
                Assert(TrackLanguages.StartFor(device, mira) == row["start"]!.GetValue<string>(), $"Start of {device} in {mira}: " + TrackLanguages.StartFor(device, mira));
            }
            foreach (var row in fixture["compose"]!.AsArray())
            {
                var (first, japanese) = (row!["first"]!.GetValue<string>(), row["japaneseFirst"]!.GetValue<bool>());
                Assert(TrackLanguages.Audio(first, japanese) == row["audio"]!.GetValue<string>(), $"Audio {first} {japanese}: " + TrackLanguages.Audio(first, japanese));
                Assert(TrackLanguages.Subtitles(first) == row["subtitles"]!.GetValue<string>(), $"Subtitles {first}: " + TrackLanguages.Subtitles(first));
                Assert(TrackLanguages.IsAudioChoice(TrackLanguages.Audio(first, japanese)) && TrackLanguages.IsSubtitleChoice(TrackLanguages.Subtitles(first)), "Read back as a choice: " + first);
            }
            foreach (var row in fixture["read"]!.AsArray())
            {
                var order = row!["order"]!.GetValue<string>();
                Assert(TrackLanguages.FirstOf(order) == row["first"]?.GetValue<string>(), $"First of « {order} »: " + TrackLanguages.FirstOf(order));
                Assert(TrackLanguages.JapaneseFirst(order) == row["japaneseFirst"]!.GetValue<bool>(), $"Japanese first in « {order} »");
            }
            foreach (var row in fixture["french"]!.AsArray())
            {
                var settings = new PlayerSettings { AudioLanguage = row!["audio"]!.GetValue<string>(), SubtitleLanguage = row["subtitles"]!.GetValue<string>() };
                Assert(settings.PrefersFrench == row["french"]!.GetValue<bool>(), $"In French: « {settings.AudioLanguage} », « {settings.SubtitleLanguage} »");
                Assert(settings.SpokenLanguages.SequenceEqual(row["spoken"]!.AsArray().Select(x => x!.GetValue<string>())), $"Listened in: « {settings.AudioLanguage} »: {string.Join(",", settings.SpokenLanguages)}");
            }
            Assert(new PlayerSettings { AudioLanguage = "" }.SpokenLanguages is ["fr"], "No order: Mira's language");
            Assert(new PlayerSettings { AudioLanguage = "", SubtitleLanguage = "" }.PrefersFrench, "Both orders emptied: Mira's language, French here");
            Assert(!TrackLanguages.IsSubtitleChoice("eng,en") && !TrackLanguages.IsAudioChoice("jpn,ja,ger,deu,de"), "An order no choice writes stays custom on Windows");
            // A German Windows in English: German first, then English; the order of an English device unchanged.
            Lang.Use("en", Us);
            try
            {
                TrackLanguages.Device = "de-DE";
                Assert(new PlayerSettings() is { AudioLanguage: "jpn,ja,ger,deu,de,eng,en", SubtitleLanguage: "ger,deu,de,eng,en" }, "German device: " + PlayerSettings.DefaultAudioLanguage);
                Assert(TrackLanguages.Choices()[0] is ("de", "German") && TrackLanguages.Choices().Count == TrackLanguages.Known.Count, "Its language first in Settings");
                var german = AccountChoices.Capture(null, new System.Text.Json.Nodes.JsonObject { ["settings"] = new System.Text.Json.Nodes.JsonObject { ["audioLanguages"] = "jpn,ja,ger,deu,de,eng,en" } }, 5);
                Assert(german["settings"] is System.Text.Json.Nodes.JsonObject { Count: 0 }, "A German device left as it is writes nothing: " + german.ToJsonString());
                TrackLanguages.Device = "fr-FR";
                Assert(new PlayerSettings() is { AudioLanguage: "jpn,ja,eng,en,fre,fra,fr", SubtitleLanguage: "eng,en,fre,fra,fr" }, "French Windows, Mira in English: as before");
            }
            finally { TrackLanguages.Device = ""; Lang.Use("fr", France); }
            return Task.CompletedTask;
        });
        await Test("Langues des pistes : l’audio gardé pour une série passe devant l’ordre des réglages, avant que le fichier s’ouvre", () =>
        {
            Assert(TrackLanguages.Leading("jpn", "fre,fra,fr,eng,en") == "jpn,ja,fre,fra,fr,eng,en", "Japanese kept for the series: first, every code of it");
            Assert(TrackLanguages.Leading("fre", "jpn,ja,fre,fra,fr,eng,en") == "fre,fra,fr,jpn,ja,eng,en" && TrackLanguages.Leading(" FR ", "jpn,ja,fre,fra,fr,eng,en") == "fre,fra,fr,jpn,ja,eng,en", "The French dub kept: moved before Japanese, never twice");
            Assert(TrackLanguages.Leading("eng", "eng,en,fre,fra,fr") == "eng,en,fre,fra,fr" && TrackLanguages.Leading("pt-BR", "eng,en") == "por,pt,eng,en", "Already first: the same order; a region: its language");
            Assert(TrackLanguages.Leading("tgl", "eng,en") == "tgl,eng,en", "A language Settings does not list: its code first");
            Assert(TrackLanguages.Leading(null, "jpn,ja,eng,en") == "jpn,ja,eng,en" && TrackLanguages.Leading("und", "eng, en") == "eng, en" && TrackLanguages.Leading(" ", "eng,en") == "eng,en", "No language kept, or undetermined: the settings' order as it is");
            return Task.CompletedTask;
        });
        await Test("Français : « d’Alex », « de Sam », « qu’Emma », « que Yann »", () =>
        {
            string[] vowels = ["Alex", "alex", "Emma", "Uma Thurman", "Élise", "Îles", "Œdipe", "Æon Flux", "Yves", "Yvonne", " Alex"], others = ["Sam", "Yann", "Yoko", "Hugo", "Zoé", "9-1-1", "Y", "", "東京"];
            Assert(vowels.FirstOrDefault(x => Elision.De(x) != "d’" + x || Elision.De(x, start: true) != "D’" + x || Elision.Que(x) != "qu’" + x) is null, "A vowel: " + string.Join(" | ", vowels.Select(x => Elision.De(x))));
            Assert(others.FirstOrDefault(x => Elision.De(x) != "de " + x || Elision.De(x, start: true) != "De " + x || Elision.Que(x) != "que " + x) is null, "Not a vowel: " + string.Join(" | ", others.Select(x => Elision.De(x))));
            return Task.CompletedTask;
        });
        await Test("Langue : Mira dit la sienne à Jellyfin, pour que le relais de TorLink réponde dans celle-ci", async () =>
        {
            var said = new List<string>();
            var handler = new Handler(request =>
            {
                said.Add(string.Join(",", request.Headers.AcceptLanguage));
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK));
            });
            Lang.Use("en", Us);
            using (var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), handler)) await client.PingAsync();
            Lang.Use("fr", France);
            using (var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), handler)) await client.PingAsync();
            Assert(said.SequenceEqual(["en", "fr"]), "Accept-Language: " + string.Join(" | ", said));
        });
    }
}
