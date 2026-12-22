using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Discord;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// Réglages → Discord, as on Windows (panel A « Aperçu en direct », ogsas 2026-11-15): the card friends see on the left
/// (what plays, or an example of each tab), the style and what the card shows on the right; below, the buttons, who sees
/// what, the behaviour, « Hide for now » and what leaves this Mac. Each change is saved and reaches the card at once
/// (<see cref="MainWindow.DiscordSettingChanged"/>).
/// </summary>
public sealed partial class SettingsPage
{
    private const string NowTab = "now";
    private string _discordTab = DiscordPreview.Episode;
    private readonly StackPanel _discordCard = new() { Spacing = 10 };
    private readonly StackPanel _discordTabs = new();
    private SettingLine? _discordLine;
    private SettingFold? _discordCardFold, _discordOnCard, _discordHiddenFold, _discordLibrariesFold, _discordTitlesFold;
    private readonly SettingGroup _discordLibraryRows = SettingInside();
    private readonly StackPanel _discordHiddenRows = new();
    private readonly List<(ToggleSwitch Switch, Func<bool> Read)> _discordSwitches = [];
    private readonly List<(Button Card, string Style)> _discordStyles = [];
    private ToggleSwitch? _discordSwitch, _discordForNow;
    private int _discordGeneration;

    /// <summary>For the self-check: the preview's card as it stands (its main line), and the tab shown.</summary>
    public string DiscordPreviewTab => _discordTab;

    private void DrawDiscord()
    {
        var tab = _tabs["discord"];
        var s = Shell.Settings.Discord;
        _discordSwitch = DiscordSwitch(SettingTexts.Of("discord", mac: true).Name, () => s.Enabled, v => s.Enabled = v);
        _discordLine = SettingOf("discord", _discordSwitch);
        _discordForNow = SettingSwitch(false, on => { if (on != Shell.DiscordHiddenForNow) Shell.ToggleDiscordForNow(); });

        // The card as friends see it, then what is on it: a change shows on the card at once, right above.
        _discordTabs.Width = _discordCard.Width = 318; _discordTabs.HorizontalAlignment = _discordCard.HorizontalAlignment = HorizontalAlignment.Left;
        _discordCard.Margin = new Thickness(0, 12, 0, 0);
        var preview = SettingBody(_discordTabs, _discordCard,
            SettingNote(L("Seules les autres personnes voient les boutons : c’est Discord qui les montre, pas Mira.", "Only other people see the buttons. Discord shows them, not Mira."), top: 10));
        var styles = new UniformGrid { Columns = 3 };
        foreach (var style in DiscordStyle.All)
        {
            var words = Ui.Column(3, new TextBlock { Text = DiscordStyle.Name(style), FontSize = 14, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = DiscordStyle.About(style), FontSize = 11, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });
            var card = new Button { Content = words, Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 10), Margin = new Thickness(0, 0, 6, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9) };
            Avalonia.Automation.AutomationProperties.SetName(card, DiscordStyle.Name(style) + " · " + DiscordStyle.About(style));
            card.Click += (_, _) => { if (s.Style == style) return; DiscordPreview.Apply(s, style); foreach (var (box, read) in _discordSwitches) box.IsChecked = read(); Shell.DiscordSettingChanged(); };
            _discordStyles.Add((card, style)); styles.Children.Add(card);
        }
        _discordOnCard = new()
        {
            Title = L("Sur la carte", "On the card"), SearchWords = "style discord", Content = SettingInside(
            SettingBody(styles),
            CardSwitch(L("Titre", "Title"), "", () => s.ShowTitle, v => s.ShowTitle = v),
            CardSwitch(L("Saison et épisode", "Season and episode"), "", () => s.ShowEpisode, v => s.ShowEpisode = v),
            CardSwitch(L("Nom de l’épisode", "Episode name"), Shell.Settings.HideSpoilers ? L("Caché pour les épisodes pas encore vus", "Hidden for unseen episodes") : "", () => s.ShowEpisodeName, v => s.ShowEpisodeName = v),
            CardSwitch(L("Affiche", "Poster"), L("De TMDB", "From TMDB"), () => s.ShowPoster, v => s.ShowPoster = v),
            CardSwitch(L("Barre de temps", "Time bar"), "", () => s.ShowTime, v => s.ShowTime = v),
            CardSwitch(L("Pastille de Mira sur l’affiche", "Mira badge on the poster"), "", () => s.ShowBadge, v => s.ShowBadge = v))
        };
        var buttons = DiscordButton.All.Select(x => (DiscordButton.Hint(x) is { Length: > 0 } hint ? $"{DiscordButton.Name(x)} · {hint}" : DiscordButton.Name(x), x)).ToArray();
        _discordCardFold = new()
        {
            Key = "discord-card", Content = SettingInside(
            preview,
            _discordOnCard,
            new SettingFold
            {
                Title = L("Boutons", "Buttons"), State = L("Deux au plus", "Two at most"), SearchWords = "discord", Content = SettingInside(
                DiscordLine(L("Premier bouton", "First button"), "", buttons, () => s.FirstButton, v => s.FirstButton = v),
                DiscordLine(L("Second bouton", "Second button"), "", buttons, () => s.SecondButton, v => s.SecondButton = v))
            },
            // Who may open the link is said whole, under its switch.
            new SettingFold
            {
                Title = L("Laisser mes amis rejoindre ma party", "Let friends join my party"), SearchWords = "discord funnel tailscale guest invité", Extra = DiscordSwitch(L("Laisser mes amis rejoindre ma party", "Let friends join my party"), () => s.JoinParty, v => s.JoinParty = v), Content = SettingInside(SettingBody(SettingNote(
                L("Pendant que vous regardez ensemble, le second bouton devient « Rejoindre la party ». Toute personne qui voit ton profil Discord peut alors ouvrir ton lien de party. Seulement un lien qui passe par Internet (Tailscale Funnel), jamais l’adresse de chez toi.",
                    "While you watch together, the second button becomes “Join the party”. Anyone who can see your Discord profile can then open your party link. Only a link that goes through the internet (Tailscale Funnel), never your home address."))))
            },
            DiscordLine(L("L’affiche et le titre ouvrent", "Poster and title open"), "",
                [(L("La page TMDB du titre", "The title’s TMDB page"), DiscordButton.Tmdb), (L("La page IMDb du titre", "The title’s IMDb page"), DiscordButton.Imdb), (L("Rien", "Nothing"), DiscordButton.None)], () => s.TitleLink, v => s.TitleLink = v),
            DiscordLine(L("Dans la liste des membres", "In the member list"), L("La courte ligne sous ton nom", "The short line under your name"),
                [(L("Regarde Arcane (le titre)", "Watching Arcane (the title)"), DiscordStatusLine.Title), (L("Regarde Mira", "Watching Mira"), DiscordStatusLine.App)], () => s.MemberLine, v => s.MemberLine = v),
            DiscordLine(L("Quand je mets en pause", "When I pause"), "", [.. DiscordPreview.PauseChoices.Select(x => (DiscordPreview.PauseName(x), x.ToString(CultureInfo.InvariantCulture)))],
                () => s.PausedMinutes.ToString(CultureInfo.InvariantCulture), v => s.PausedMinutes = int.Parse(v, CultureInfo.InvariantCulture)),
            DiscordLine(L("Quand rien ne joue", "When nothing plays"), "",
                [(L("Ne rien montrer", "Show nothing"), "nothing"), (L("« Parcourt la bibliothèque »", "“Browsing the library”"), "browsing")], () => s.ShowBrowsing ? "browsing" : "nothing", v => s.ShowBrowsing = v == "browsing"))
        };

        // Who sees what.
        _discordLibrariesFold = new() { Title = L("Bibliothèques", "Libraries"), SearchWords = "discord", Content = _discordLibraryRows };
        _discordTitlesFold = new()
        {
            Title = L("Titres masqués", "Hidden titles"), SearchWords = "discord", Content = SettingInside(SettingBody(_discordHiddenRows,
            SettingNote(L("« Masquer sur Discord » dans le menu « … » d’un film ou d’une série.", "“Hide on Discord” in the “…” menu of a film or a series."), top: 6)))
        };
        _discordHiddenFold = new()
        {
            Key = "discord-hidden", Content = SettingInside(
            _discordLibrariesFold,
            SettingOf(L("Titres pour adultes", "Mature titles"), L("Classés R, TV-MA, 16 ans et plus", "Rated R, TV-MA, 16+ and above"), Ways(L("Titres pour adultes", "Mature titles"), "mature", () => s.Mature, v => s.Mature = v), words: "discord"),
            _discordTitlesFold,
            SettingOf(L("Invité de la party d’un ami", "As a guest in a friend’s party"), L("Sa bibliothèque, ses titres", "Their library, their titles"), Ways(L("Invité de la party d’un ami", "As a guest in a friend’s party"), "guest", () => s.Guest, v => s.Guest = v), words: "discord"))
        };
        tab.Children.Add(SettingCard("", _discordLine, _discordCardFold, _discordHiddenFold, SettingOf("discord-pause", _discordForNow)));

        // What leaves this Mac: whole, on the page.
        var note = SettingNote("");
        note.Inlines = [new Run(L("Ce qui sort de ce Mac. ", "What leaves this Mac. ")) { FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody },
            new Run(L("Mira donne la carte à l’app Discord de ce Mac, qui la montre sur ton profil. Jamais l’adresse de ton Jellyfin, ton adresse Tailscale ni le nom de ton compte. L’affiche est une adresse publique de TMDB que ton serveur Jellyfin connaît déjà : c’est Discord qui la charge, pas Mira.",
                "Mira hands the card to the Discord app on this Mac; Discord then shows it on your profile. Never your Jellyfin address, your Tailscale address or your account name. The poster is a public TMDB address your Jellyfin server already knows; Discord fetches it, not Mira."))];
        var privacy = SettingAction(L("Confidentialité", "Privacy"), () => Show("privacy"), "quiet");
        privacy.HorizontalAlignment = HorizontalAlignment.Left; privacy.Margin = new Thickness(0, 10, 0, 0);
        var shield = new Icon("shield", 18) { Foreground = Ui.TextSecondary, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(shield, Dock.Left);
        tab.Children.Add(SettingCard("", SettingBody(new DockPanel { Children = { shield, Ui.Column(0, note, privacy) } })));

        Page.WhileShown(_discordCard, shown =>
        {
            if (shown) { Shell.DiscordShown += ShowDiscord; _ = Shell.LoadDiscordLibrariesAsync(); ShowDiscord(); }
            else Shell.DiscordShown -= ShowDiscord;
        });
        ShowDiscord();
    }

    /// <summary>A switch of « On the card »: put back when a style changes several.</summary>
    private SettingLine CardSwitch(string name, string about, Func<bool> read, Action<bool> write)
    {
        var toggle = DiscordSwitch(name, read, write);
        _discordSwitches.Add((toggle, read));
        return SettingOf(name, about, toggle, words: "discord");
    }
    private SettingLine DiscordLine(string name, string about, (string Label, string Value)[] options, Func<string> read, Action<string> write) =>
        SettingOf(name, about, DiscordCombo(name, options, read, write), words: "discord");

    private ToggleSwitch DiscordSwitch(string name, Func<bool> read, Action<bool> write)
    {
        var toggle = new ToggleSwitch { IsChecked = read(), OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(toggle, name);
        toggle.IsCheckedChanged += (_, _) => { if (read() == (toggle.IsChecked == true)) return; write(toggle.IsChecked == true); Shell.DiscordSettingChanged(); };
        return toggle;
    }

    private ComboBox DiscordCombo(string name, (string Label, string Value)[] options, Func<string> read, Action<string> write)
    {
        var box = new ComboBox { MinWidth = 240, MinHeight = 38 };
        foreach (var (label, value) in options) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag! == read()) ?? box.Items[0];
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: string value } && value != read()) { write(value); Shell.DiscordSettingChanged(); } };
        return box;
    }

    /// <summary>Show, Discreet or Hide side by side, the pill of the player's menus.</summary>
    private Squircle Ways(string name, string key, Func<string> read, Action<string> write)
    {
        var track = new ChoiceTrack(0, "discord." + key);
        var chips = new List<Button>();
        foreach (var way in DiscordShow.All)
        {
            var index = track.Count;
            var chip = new Button { Content = DiscordShow.Name(way), Classes = { "menuchip" }, MinWidth = 76 };
            chip.Classes.Set("on", DiscordShow.Normal(read()) == way);
            Avalonia.Automation.AutomationProperties.SetName(chip, name + " · " + DiscordShow.Name(way));
            chip.Click += (_, _) =>
            {
                track.Select(index);
                foreach (var other in chips) other.Classes.Set("on", ReferenceEquals(other, chip));
                if (DiscordShow.Normal(read()) == way) return;
                write(way); Shell.DiscordSettingChanged();
            };
            chips.Add(chip); track.Add(chip, DiscordShow.Normal(read()) == way);
        }
        return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = track };
    }

    /// <summary>The section as things stand now: the line under the switch, the styles, the libraries, the preview.</summary>
    private void ShowDiscord()
    {
        var s = Shell.Settings.Discord;
        if (_discordSwitch is not null) _discordSwitch.IsChecked = s.Enabled;
        var state = Shell.DiscordState;
        if (_discordLine is not null)
        {
            // Off, the switch says it all; on, whether Discord has the card.
            _discordLine.About = s.Enabled ? DiscordPreview.StateLine(state, Shell.DiscordError, mac: true) : "";
            _discordLine.Dot = s.Enabled && state == DiscordState.Live ? Ui.Success : null;
        }
        foreach (var (card, style) in _discordStyles)
        {
            var on = s.Style == style;
            card.Background = on ? Ui.Raised2 : Ui.SheetRow;
            card.BorderBrush = on ? Ui.Ink : Ui.SheetRow;
        }
        if (_discordForNow is not null)
        {
            _discordForNow.IsChecked = Shell.DiscordHiddenForNow;
            _discordForNow.IsEnabled = s.Enabled;
        }
        // What each fold holds, told on its line.
        var shown = new[] { (s.ShowTitle, L("Titre", "Title")), (s.ShowEpisode, L("épisode", "episode")), (s.ShowPoster, L("affiche", "poster")), (s.ShowTime, L("temps", "time")) }.Where(x => x.Item1).Select(x => x.Item2).ToList();
        _discordCardFold!.State = _discordOnCard!.State = shown.Count == 0 ? L("Rien du titre", "Nothing of the title") : Capital(string.Join(", ", shown));
        var held = Shell.DiscordLibraries.Count(x => s.Libraries.GetValueOrDefault(x.Id, DiscordShow.Show) != DiscordShow.Show);
        var libraries = held == 0 ? "" : Lang.Count(held, "bibliothèque", "bibliothèques", "library", "libraries");
        var titles = s.Hidden.Count == 0 ? "" : Lang.Count(s.Hidden.Count, "titre", "titres", "title", "titles");
        var mature = DiscordShow.Normal(s.Mature) == DiscordShow.Show ? "" : L("titres pour adultes", "mature titles");
        var kept = string.Join(", ", new[] { libraries, titles, mature }.Where(x => x.Length > 0));
        _discordHiddenFold!.State = kept.Length == 0 ? L("Rien", "Nothing") : Capital(kept);
        _discordLibrariesFold!.State = held == 0 ? L("Toutes montrées", "All shown") : libraries;
        _discordTitlesFold!.State = titles.Length == 0 ? L("Aucun", "None") : titles;
        FillDiscordHidden();
        FillDiscordLibraries();
        DrawDiscordPreview();
    }

    private static string Capital(string text) => char.ToUpper(text[0], Lang.Culture) + text[1..];

    private string _discordLibrariesShown = "?";
    private void FillDiscordLibraries()
    {
        var libraries = Shell.DiscordLibraries;
        var key = string.Join(",", libraries.Select(x => x.Id));
        if (key == _discordLibrariesShown) return;
        _discordLibrariesShown = key;
        _discordLibraryRows.Children.Clear();
        var s = Shell.Settings.Discord;
        if (libraries.Count == 0) { _discordLibraryRows.Children.Add(SettingBody(SettingNote(L("Tes bibliothèques apparaissent ici une fois Mira connecté à ton Jellyfin.", "Your libraries show here once Mira is connected to your Jellyfin.")))); return; }
        foreach (var library in libraries)
        {
            var id = library.Id;
            var ways = Ways(library.Name, "library." + id, () => s.Libraries.GetValueOrDefault(id, DiscordShow.Show), v => { if (v == DiscordShow.Show) s.Libraries.Remove(id); else s.Libraries[id] = v; });
            var line = SettingOf(library.Name, "", ways, words: "discord");
            line.Lead = new Icon(library.CollectionType switch { "movies" => "film", "tvshows" => "series", _ => "folder" }, 16) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            _discordLibraryRows.Children.Add(line);
        }
        _discordLibraryRows.Children.Add(SettingBody(SettingNote(L("Discret : « Regarde un film » ou « Regarde une série », sans le titre.", "Discreet: “Watching a film” or “Watching a series”, without the title."))));
    }

    private void FillDiscordHidden()
    {
        _discordHiddenRows.Children.Clear();
        var hidden = Shell.Settings.Discord.Hidden;
        if (hidden.Count == 0) _discordHiddenRows.Children.Add(Description(L("Aucun titre masqué.", "No hidden title."), 0));
        foreach (var title in hidden.ToList())
        {
            var again = Ui.Action(L("Montrer de nouveau", "Show again"), null, "quiet", () => { hidden.RemoveAll(x => x.Id == title.Id); Shell.DiscordSettingChanged(); });
            Avalonia.Automation.AutomationProperties.SetName(again, L($"Montrer {title.Name} de nouveau", $"Show {title.Name} again"));
            var line = new DockPanel();
            DockPanel.SetDock(again, Dock.Right); line.Children.Add(again);
            line.Children.Add(new TextBlock { Text = title.Name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _discordHiddenRows.Children.Add(line);
        }
    }

    /// <summary>The tabs (what plays first, while something does) and the card of the one chosen.</summary>
    private void DrawDiscordPreview()
    {
        var playing = Shell.DiscordPlaying();
        var tabs = (playing is null ? DiscordPreview.Tabs : DiscordPreview.Tabs.Prepend(NowTab)).ToArray();
        if (!tabs.Contains(_discordTab)) _discordTab = tabs[0];
        var key = string.Join(",", tabs);
        if (_discordTabs.Tag as string != key)
        {
            _discordTabs.Tag = key;
            var track = new ChoiceTrack(0, "discord.preview");
            var chips = new List<Button>();
            foreach (var tab in tabs)
            {
                var index = track.Count;
                var chip = new Button { Content = tab == NowTab ? L("En cours", "Now") : DiscordPreview.Name(tab), Classes = { "menuchip" }, Padding = new Thickness(8, 0) };
                chip.Classes.Set("on", tab == _discordTab);
                chip.Click += (_, _) => { track.Select(index); _discordTab = tab; foreach (var other in chips) other.Classes.Set("on", ReferenceEquals(other, chip)); DrawDiscordCard(); };
                chips.Add(chip); track.Add(chip, tab == _discordTab);
            }
            _discordTabs.Children.Clear();
            _discordTabs.Children.Add(new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(3), Child = track });
        }
        DrawDiscordCard();
    }

    private void DrawDiscordCard()
    {
        var playback = _discordTab == NowTab ? Shell.DiscordPlaying() : DiscordPreview.Example(_discordTab);
        var generation = ++_discordGeneration;
        _discordCard.Children.Clear();
        var card = playback is null ? null : DiscordPreview.Card(Shell.Settings.Discord, playback, DateTimeOffset.UtcNow, "Mac");
        if (card is null || playback is null)
        {
            _discordCard.Children.Add(Description(L("Rien sur Discord pour ce titre : sa bibliothèque, ou le titre lui-même, est masqué (ou c’est une bande-annonce).", "Nothing on Discord for this one: its library, or the title itself, is hidden (or it’s a trailer)."), 0));
            return;
        }
        var example = _discordTab != NowTab;
        var picture = new Squircle { Width = 64, Height = 64, CornerRadius = new CornerRadius(7), Background = Ui.Raised2, ClipToBounds = true };
        if (card.HasPoster)
        {
            picture.Child = new Icon(playback.Item.Type == "Episode" ? "series" : "film", 24) { Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (!example && Shell.Session is { } session) _ = PosterAsync(session, playback.Item, picture, generation);
        }
        else picture.Child = new Icon("mark", 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var art = new Grid { Width = 72, Height = 70, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0), Children = { new Border { Child = picture, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top } } };
        if (card.SmallImage is not null)
        {
            var kind = card.SmallImage == DiscordPresence.PauseSign ? "pause" : card.SmallImage == DiscordPresence.PlaySign ? "play" : "mark";
            var badge = new Squircle
            {
                Width = 24, Height = 24, CornerRadius = Ui.RadiusCard, Background = Ui.Black, BorderBrush = Ui.Raised, BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Child = new Icon(kind, 12) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            ToolTip.SetTip(badge, card.SmallText);
            art.Children.Add(badge);
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = card.Details, FontSize = 14, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (card.State is { } state) words.Children.Add(new TextBlock { Text = state, FontSize = 12, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        if (card.Start is { } start && card.End is { } end)
        {
            var total = Math.Max(1, (end - start).TotalSeconds); var done = Math.Clamp((DateTimeOffset.UtcNow - start).TotalSeconds, 0, total);
            var bar = new Grid { Height = 3, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = new ColumnDefinitions($"{done.ToString(CultureInfo.InvariantCulture)}*,{(total - done).ToString(CultureInfo.InvariantCulture)}*") };
            var track = new Border { CornerRadius = new CornerRadius(1.5), Background = Ui.LineStrong }; Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track); bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = Ui.Ink });
            var times = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            TextBlock Time(double seconds) { var t = TimeSpan.FromSeconds(seconds); return new TextBlock { Text = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}", FontSize = 11, Foreground = Ui.Muted }; }
            var from = Time(done); var to = Time(total);
            DockPanel.SetDock(from, Dock.Left); DockPanel.SetDock(to, Dock.Right);
            times.Children.Add(from); times.Children.Add(to); times.Children.Add(bar);
            words.Children.Add(times);
        }
        var body = new DockPanel();
        DockPanel.SetDock(art, Dock.Left); body.Children.Add(art); body.Children.Add(words);
        var inside = Ui.Column(0, new TextBlock { Text = L("Regarde Mira", "Watching Mira"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.Muted, Margin = new Thickness(0, 0, 0, 8) }, body);
        foreach (var button in card.Buttons)
        {
            var shown = new Squircle { Background = Ui.Raised2, CornerRadius = new CornerRadius(5), Height = 30, Margin = new Thickness(0, 8, 0, 0), Child = new TextBlock { Text = button.Label, FontSize = 12, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            ToolTip.SetTip(shown, button.Url);
            inside.Children.Add(shown);
        }
        _discordCard.Children.Add(new Squircle { Background = Ui.Raised, CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = inside });

        var person = Shell.Session?.Connection.UserName is { Length: > 0 } name ? name : "Alex";
        var dot = new Squircle { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Ui.LineStrong, Margin = new Thickness(0, 0, 10, 0), Child = new TextBlock { Text = person[..1].ToUpperInvariant(), FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var lines = Ui.Column(0, new TextBlock { Text = person, FontSize = 12, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = DiscordPreview.MemberLine(card), FontSize = 11, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
        lines.VerticalAlignment = VerticalAlignment.Center;
        var member = new DockPanel();
        DockPanel.SetDock(dot, Dock.Left); member.Children.Add(dot); member.Children.Add(lines);
        _discordCard.Children.Add(new Squircle { Background = Ui.Raised, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Margin = new Thickness(0, 0, 50, 0), Child = member });
        if (example) _discordCard.Children.Add(new TextBlock { Text = L("Exemple : Discord montre l’affiche de TMDB du titre.", "Example: Discord shows the title’s TMDB poster."), FontSize = 11, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>What plays: its poster as Mira already has it from Jellyfin (Discord fetches its own copy from TMDB).</summary>
    private async Task PosterAsync(Session session, MediaItem item, Squircle picture, int generation)
    {
        try
        {
            var image = await session.Images.PosterAsync(item, 128);
            if (image is null || generation != _discordGeneration) return;
            picture.Child = null; picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
}
