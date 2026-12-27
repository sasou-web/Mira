using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « Ajouter un ami » (Réglages, an administrator), as on Windows: an account of their own on this Jellyfin, which sees
/// only the libraries chosen and downloads nothing (<see cref="Friends"/>, JellyfinClient.CreateFriendAsync). Their phone
/// then signs in by a code typed in the guide shown once it is made (where they watch from, the address to send), or with
/// the password shown there (never kept).
/// </summary>
public sealed class FriendsSection
{
    private readonly MainWindow _shell;
    private readonly StackPanel _body = new() { Spacing = 14 };
    private readonly TextBlock _status = SettingSaid();
    private List<VirtualFolder> _folders = [];
    private bool _busy;

    /// <summary>« Inviter un ami »: their account, then the guide for their devices; for whoever may invite one.</summary>
    public SettingFold Section { get; } = new() { Key = "add-friend", IsVisible = false };
    /// <summary>No friend yet: what an account of their own is, and the button that starts.</summary>
    public Control Start { get; }
    /// <summary>« Friends »: a line per friend invited by a link (maquette A « Le lien »), shown when there is one.</summary>
    public Border Lines { get; }
    /// <summary>What the last press on a friend's line said, under them.</summary>
    public Control Said { get; }
    private readonly SettingGroup _lines = SettingWithin();
    private readonly TextBlock _linesStatus = SettingSaid();
    /// <summary>This account may invite a friend: an administrator, with a library to share.</summary>
    private bool _offered;
    private Avalonia.Threading.DispatcherTimer? _linesWatch;
    private bool _linesReading;
    /// <summary>The lines, or the link being made, on screen: Réglages open on this tab (<see cref="Page.WhileShown"/>).</summary>
    private bool _linesShown, _sectionShown;
    /// <summary>For the self-check: the lines are read again every 5 s.</summary>
    internal bool LinesWatching => _linesWatch?.IsEnabled == true;
    /// <summary>For the self-check: the friends' lines as shown (name, then each device or wait).</summary>
    public IReadOnlyList<string> LinesText => [.. _lines.Rows.Select(x => string.Join(" | ", Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(x).OfType<TextBlock>().Select(t => t.Text)))];
    /// <summary>For the self-check: the libraries offered.</summary>
    public int Libraries => Friends.Choices(_folders).Count;
    /// <summary>For the self-check: the account made, once Mira shows how their phone signs in.</summary>
    public string? Made { get; private set; }
    /// <summary>For the self-check: « Créer son compte » for <paramref name="name"/> with the first library.</summary>
    public void CreateForCheck(string name)
    {
        if (_body.Children.OfType<TextBox>().FirstOrDefault() is not { } box || _body.Children.OfType<Button>().LastOrDefault() is not { } button) return;
        Open();
        box.Text = name;
        _ = CreateAsync(box, [Friends.Choices(_folders)[0].ItemId!], button);
    }

    public FriendsSection(MainWindow shell)
    {
        _shell = shell;
        Section.Content = SettingInside(SettingBody(_body, _status));
        Section.Expanded += _ => ShowEmpty();
        Start = SettingEmpty("users", L("Pas encore d’amis", "No friends yet"), L("Un ami a son propre compte et ne voit que ce que tu choisis.", "A friend gets their own account and sees only what you choose."), L("Inviter un ami…", "Invite a friend…"), Open);
        Start.IsVisible = false;
        Lines = new() { Child = _lines, IsVisible = false };
        Said = SettingJoined(_linesStatus);
        // A control out of the window stays « effectively visible » in Avalonia: Réglages closed kept reading every 5 s,
        // one more reader at each opening (M3-5). Shown again: read at once.
        Page.WhileShown(Lines, shown => { _linesShown = shown; if (shown) _ = ShowLinesAsync(); });
        Page.WhileShown(Section, shown => _sectionShown = shown);
        _ = LoadAsync();
        _ = ShowLinesAsync();
    }
    private static TextBlock Note(string text) => SettingNote(text);

    private void ShowEmpty()
    {
        var empty = _offered && !Section.IsExpanded && !Lines.IsVisible;
        // With friends already, « Invite a friend… » is beside the page's title: its form shows only while it is open.
        Start.IsVisible = empty; Section.IsVisible = _offered && Section.IsExpanded;
        Changed?.Invoke();
    }
    /// <summary>A friend can be invited from beside the page's title: friends already, the form not open.</summary>
    public bool CanStart => _offered && !Section.IsExpanded && !Start.IsVisible;
    /// <summary><see cref="CanStart"/> may have changed.</summary>
    public event Action? Changed;
    /// <summary>« Inviter un ami » unfolded, the keyboard on their name.</summary>
    public void Open()
    {
        Section.IsExpanded = true; ShowEmpty();
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Section.BringIntoView();
            if (_body.Children.OfType<TextBox>().FirstOrDefault() is { } name) name.Focus();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Jellyfin has said that a friend can be invited.</summary>
    internal bool Offered => _offered;
    internal async Task LoadAsync()
    {
        if (_shell.Session is not { } session) return;
        try
        {
            if (await session.Client.IsAdministratorAsync(session.Lifetime) != true) return;
            var folders = await session.Client.VirtualFoldersAsync(session.Lifetime);
            if (folders is null || Friends.Choices(folders).Count == 0 || !ReferenceEquals(session, _shell.Session)) return;
            _folders = folders; ShowForm(); _offered = true; ShowEmpty();
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    private void ShowForm()
    {
        _body.Children.Clear(); _status.Text = ""; Made = null; _guide = null;
        var name = new TextBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 64, Watermark = L("Son prénom", "Their name") };
        Avalonia.Automation.AutomationProperties.SetName(name, L("Prénom de ton ami", "Your friend’s name"));
        var libraries = new StackPanel { Spacing = 2 };
        var checks = new List<(CheckBox Box, string Id)>();
        foreach (var folder in Friends.Choices(_folders))
        {
            var check = new CheckBox { Content = folder.Name };
            Avalonia.Automation.AutomationProperties.SetName(check, L($"Partager « {folder.Name} »", $"Share “{folder.Name}”"));
            checks.Add((check, folder.ItemId!)); libraries.Children.Add(check);
        }
        Button? create = null;
        create = SettingAction(L("Créer son compte", "Create their account"), () => _ = CreateAsync(name, checks.Where(x => x.Box.IsChecked == true).Select(x => x.Id).ToList(), create!), "primary"); create.HorizontalAlignment = HorizontalAlignment.Left;
        name.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; _ = CreateAsync(name, checks.Where(x => x.Box.IsChecked == true).Select(x => x.Id).ToList(), create); } };
        _body.Children.Add(Note(L("Un compte à lui sur ton Jellyfin : il ne voit que les bibliothèques choisies et ne télécharge rien. Son iPhone se connecte ensuite avec un code ; un PC ou un Mac, avec un mot de passe que Mira te donne.",
            "An account of their own on your Jellyfin: they only see the libraries you choose and can’t download anything. Their iPhone then signs in with a code; a PC or a Mac, with a password Mira gives you.")));
        _body.Children.Add(name);
        _body.Children.Add(Ui.Column(6, new TextBlock { Text = L("BIBLIOTHÈQUES PARTAGÉES", "SHARED LIBRARIES"), Classes = { "label" } }, libraries));
        _body.Children.Add(create);
    }
    private async Task CreateAsync(TextBox box, List<string> chosen, Button button)
    {
        if (_busy || _shell.Session is not { } session) return;
        var client = session.Client; var ct = session.Lifetime;
        var name = Friends.CleanName(box.Text);
        if (Friends.NameProblem(name, []) is { } wrong) { _status.Text = wrong; box.Focus(); return; }
        if (chosen.Count == 0) { _status.Text = L("Choisis au moins une bibliothèque à partager.", "Choose at least one library to share."); return; }
        _busy = true; button.IsEnabled = false; _status.Text = L("Création de son compte…", "Creating their account…");
        try
        {
            if (await client.UsersAsync(ct) is not { } users) { _status.Text = L("Seul un administrateur de Jellyfin peut ajouter un compte.", "Only a Jellyfin administrator can add an account."); return; }
            if (Friends.NameProblem(name, users.Select(x => x.Name)) is { } taken) { _status.Text = taken; box.Focus(); box.SelectAll(); return; }
            var password = Friends.NewPassword();
            var friend = await client.CreateFriendAsync(name, password, Friends.Folders(_folders, chosen), ct);
            var codes = false;
            try { codes = await client.QuickConnectEnabledAsync(ct); }
            catch (Exception ex) when (Errors.Expected(ex)) { }
            if (!ReferenceEquals(session, _shell.Session)) return;
            var shared = Friends.Choices(_folders).Where(x => chosen.Contains(x.ItemId!)).Select(x => x.Name).ToList();
            ShowDone(session, friend, password, codes, shared);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _status.Text = Errors.Friendly(ex); }
        finally { _busy = false; button.IsEnabled = true; }
    }
    /// <summary>
    /// After « Create their account », as on Windows (ogsas, maquette B « Le guide », 2026-11-18): where the friend watches
    /// from, at your home or somewhere else (the jelly switch of Quality), then the steps with the right address to copy
    /// (<see cref="FriendReach"/>): somewhere else, this Mac shared on Tailscale first, which Mira checks by itself.
    /// </summary>
    private void ShowDone(Session session, AuthUser friend, string password, bool codes, IReadOnlyList<string> shared)
    {
        _body.Children.Clear(); _status.Text = ""; Made = friend.Name;
        var server = session.Connection.Server;
        var here = Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsThisPc(uri.Host);
        var home = FriendReach.HomeAddress(server, here, here ? LocalNetwork.ThisPc() : null);
        var away = FriendReach.AwayAddress(server, here, here ? LocalNetwork.ThisPcOnTailnet() : null);
        var steps = new StackPanel();
        var guide = new Guide { Name = friend.Name, FriendId = friend.Id, Password = password, Codes = codes, Shared = shared, Home = home, Away = away, Here = here, Steps = steps, Status = _status };
        _guide = guide;
        var card = new Squircle { Background = Ui.Inset, BorderBrush = Ui.MenuLine, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(18, 16, 18, 8) };
        card.Child = Ui.Column(0, Ui.Heading(FriendReach.Question(friend.Name), 15, 3), WhereSwitch(guide, out _where), steps);
        _body.Children.Add(card);
        _party.IsVisible = false;
        _body.Children.Add(_party);
        var again = Ui.Action(L("Ajouter un autre ami", "Add another friend"), "plus", "quiet", ShowForm);
        again.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Children.Add(again);
        Render(guide);
        _ = PartyAsync(session);
        _ = OfferLinkAsync(session, guide);
        if (guide.WatchesShares) _ = WatchSharesAsync(guide);
    }
    /// <summary>« At your home | Somewhere else », the jelly switch of Quality; a click draws the guide's steps again.</summary>
    private Squircle WhereSwitch(Guide guide, out List<Button> chips)
    {
        var track = new ChoiceTrack(0, guide.Help ? "help.friend.where" : "friends.where");
        chips = [];
        foreach (var (elsewhere, label, icon) in new[] { (false, FriendReach.AtHome, "home"), (true, FriendReach.Elsewhere, "globe") })
        {
            var index = track.Count;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            content.Children.Add(new Icon(icon, 15) { VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var chip = new Button { Content = content, Classes = { "menuchip" }, MinWidth = 150, Padding = new Thickness(18, 6) };
            Avalonia.Automation.AutomationProperties.SetName(chip, label);
            chip.Click += (_, _) =>
            {
                track.Select(index);
                if (guide.Elsewhere == elsewhere) return;
                guide.Elsewhere = elsewhere; guide.Status.Text = ""; Render(guide);
            };
            chips.Add(chip); track.Add(chip, elsewhere == guide.Elsewhere);
        }
        return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 8), Child = track };
    }

    /// <summary>
    /// The friend's guide, as it stands. Réglages shows it for the account just made; Aide (<see cref="Help"/>) at any
    /// time, for « ton ami », whose account and device are done in Réglages, which its buttons open.
    /// </summary>
    private sealed class Guide
    {
        public required string Name { get; init; }
        public required StackPanel Steps { get; init; }
        public required TextBlock Status { get; init; }
        public string FriendId { get; init; } = "";
        public string Password { get; init; } = "";
        public bool Codes { get; init; }
        public IReadOnlyList<string> Shared { get; init; } = [];
        public string? Home { get; init; }
        public string? Away { get; init; }
        public bool Here { get; init; }
        public bool Help { get; init; }
        public Action<bool>? OpenSettings { get; init; }
        public bool Admin { get; set; }
        public bool Elsewhere { get; set; } = true;
        public IReadOnlyList<string>? Sharees { get; set; }
        public bool LetIn { get; set; }
        public string Code { get; set; } = "";
        public bool WatchesShares => Here && Away is not null;
        /// <summary>The home is on Tailscale: « Somewhere else » is one link (maquette A « Le lien »).</summary>
        public bool Links { get; set; }
        public FriendLinkMade? Link { get; set; }
    }
    private Guide? _guide, _helpGuide;
    private bool Current(Guide guide) => ReferenceEquals(guide, _guide) || ReferenceEquals(guide, _helpGuide);

    /// <summary>
    /// Aide → « Inviter un ami » (ogsas, 2026-11-18: « toujours à portée de main »): the same guide, for a friend whose
    /// account is made or to make; made again each time the topic opens. <paramref name="open"/> opens Réglages → Amis et
    /// invités, on « Autoriser un appareil » when true.
    /// </summary>
    public Control HelpGuide(Action<bool> open)
    {
        var session = _shell.Session;
        var server = session?.Connection.Server;
        var here = Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsThisPc(uri.Host);
        var steps = new StackPanel();
        var status = new TextBlock { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        var guide = new Guide
        {
            Name = FriendReach.AFriend, Steps = steps, Status = status, Help = true, Here = here, OpenSettings = open,
            Home = server is null ? null : FriendReach.HomeAddress(server, here, here ? LocalNetwork.ThisPc() : null),
            Away = server is null ? null : FriendReach.AwayAddress(server, here, here ? LocalNetwork.ThisPcOnTailnet() : null),
        };
        _helpGuide = guide;
        var card = new Squircle { Background = Ui.Inset, BorderBrush = Ui.MenuLine, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(18, 16, 18, 8) };
        card.Child = Ui.Column(0, Ui.Heading(FriendReach.Capital(FriendReach.Question(FriendReach.AFriend)), 15, 2), WhereSwitch(guide, out _), steps, status);
        Render(guide);
        if (session is not null) _ = HelpAdminAsync(session, guide);
        if (guide.WatchesShares) _ = WatchSharesAsync(guide);
        return card;
    }
    /// <summary>For the self-check: Aide's guide shown, and how many steps it has.</summary>
    public int HelpSteps => _helpGuide?.Steps.Children.OfType<Grid>().Count() ?? 0;
    private async Task HelpAdminAsync(Session session, Guide guide)
    {
        bool? admin = null;
        try { admin = await session.Client.IsAdministratorAsync(session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (admin != true || !ReferenceEquals(guide, _helpGuide) || !ReferenceEquals(session, _shell.Session)) return;
        guide.Admin = true;
        Render(guide);
    }
    private List<Button> _where = [];
    /// <summary>For the self-check: the guide's steps shown, and where the friend watches from.</summary>
    public string? Where => _guide is null ? null : _guide.Elsewhere ? "elsewhere" : "home";
    /// <summary>For the self-check: a click on « At your home » or « Somewhere else ».</summary>
    public void WhereForCheck(bool elsewhere)
    { if (_where.Count == 2) _where[elsewhere ? 1 : 0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
    private readonly DockPanel _party = new() { Margin = new Thickness(2, 0, 0, 0) };

    private void Render(Guide guide)
    {
        if (!Current(guide)) return;
        var panel = guide.Steps;
        panel.Children.Clear();
        var name = guide.Name;
        var steps = new List<(string Title, string Text, Control? Action, Control? Note, bool Done)>
        {
            guide.Help
                ? (FriendReach.Account, FriendReach.AccountLine(guide.Admin), guide.Admin ? Ui.Action(FriendReach.CreateAccount, "plus", "", () => guide.OpenSettings?.Invoke(false)) : null, null, false)
                : (FriendReach.Created, FriendReach.CreatedLine(name, guide.Shared), null, null, true),
        };
        if (guide.Elsewhere && guide.Links && !guide.Help)
        {
            // One link, from anywhere: no Tailscale to open, no address, no code.
            Control action = guide.Link is { } made ? CopyField(guide, made.Link, FriendText.CopyLink) : Ui.Action(FriendText.Invite(name), "link", "primary", () => _ = MakeLinkAsync(guide));
            steps.Add((FriendText.SendTo(name), FriendText.SendLine, action, guide.Link is { } shown ? LinkQr(guide, shown.Link) : null, guide.Link is not null));
            steps.Add((L("Laisse entrer son appareil", "Let their device in"), L($"Quand {name} ouvre le lien, « Laisser entrer » apparaît sous Amis. Rien ne s’ouvre sans toi.", $"When {name} opens the link, “Let in” shows under Friends. Nothing opens without you."), null, null, false));
            var first = steps.FindIndex(x => !x.Done);
            for (var i = 0; i < steps.Count; i++)
            {
                if (i > 0) panel.Children.Add(new Border { Height = 1, Background = Ui.MenuLine });
                panel.Children.Add(Step(i + 1, steps[i].Done, i == first, steps[i].Title, steps[i].Text, steps[i].Action, steps[i].Note));
            }
            return;
        }
        if (guide.Elsewhere)
        {
            var shared = guide.Sharees is { Count: > 0 };
            Control? note = !guide.WatchesShares || guide.Sharees is null ? null
                : Note(shared ? "check" : "clock", shared ? FriendReach.SharedWith(guide.Sharees!) : FriendReach.NotShared, shared ? Ui.Success : Ui.Warning);
            var open = Ui.Action(FriendReach.OpenTailscale, "external", shared ? "quiet" : "primary", BuiltInTailscale.OpenConsole);
            var text = guide.Here && guide.Away is null ? FriendReach.NotOnTailnet : guide.Here ? FriendReach.ShareLine(name) : FriendReach.ShareElsewhere(name);
            steps.Add((FriendReach.Share(name), text, open, note, shared));
            steps.Add((FriendReach.SendAway(name), guide.Away is null ? FriendReach.AwayUnknown : FriendReach.AwayLine(name), guide.Away is { } away ? CopyField(guide, away, L("Copier l’adresse", "Copy the address")) : null, null, false));
        }
        else steps.Add((FriendReach.GiveHome(name), guide.Home is null ? FriendReach.HomeUnknown : FriendReach.HomeLine, guide.Home is { } home ? CopyField(guide, home, L("Copier l’adresse", "Copy the address")) : null, null, false));
        if (guide.Help)
            steps.Add((FriendReach.LetIn, FriendReach.LetInHelp, guide.Admin ? Ui.Action(FriendReach.AllowDevice, "phone", "", () => guide.OpenSettings?.Invoke(true)) : null, null, false));
        else
            steps.Add((FriendReach.LetIn, guide.Codes ? FriendReach.LetInCode(name) : FriendReach.LetInPassword(name),
                guide.LetIn ? null : guide.Codes ? CodeField(guide) : CopyField(guide, guide.Password, L("Copier son mot de passe", "Copy their password")),
                // Still there once a device is in: the friend may have an iPhone and a PC.
                !guide.Codes ? null : Ui.Column(8, Note(FriendReach.LetInComputer(name)), CopyField(guide, guide.Password, L("Copier son mot de passe", "Copy their password"))), guide.LetIn));
        // Aide's guide marks none: nothing is done there.
        var now = guide.Help ? -1 : steps.FindIndex(x => !x.Done);
        for (var i = 0; i < steps.Count; i++)
        {
            if (i > 0) panel.Children.Add(new Border { Height = 1, Background = Ui.MenuLine });
            panel.Children.Add(Step(i + 1, steps[i].Done, i == now, steps[i].Title, steps[i].Text, steps[i].Action, steps[i].Note));
        }
    }
    private static Grid Step(int number, bool done, bool current, string title, string text, Control? action, Control? note)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 12) };
        var lit = current && !done;
        var badge = new Squircle
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0),
            Background = done ? Ui.Ink : lit ? Brushes.Transparent : Ui.Raised2, BorderBrush = lit ? Ui.Ink : Brushes.Transparent, BorderThickness = new Thickness(lit ? 2 : 0),
            Child = done ? new Icon("check", 14) { Foreground = Ui.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock { Text = number.ToString(Lang.Culture), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = lit ? Ui.Ink : Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Avalonia.Automation.AutomationProperties.SetName(badge, done ? L($"Étape {number}, faite", $"Step {number}, done") : L($"Étape {number}", $"Step {number}"));
        grid.Children.Add(badge);
        var words = Ui.Column(4, new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = done || lit ? Ui.Ink : Ui.TextBody }, Note(text));
        Grid.SetColumn(words, 1); grid.Children.Add(words);
        // Under the button too, as on Windows: beside it, a small window left a password too little width.
        if (note is not null) { note.Margin = new Thickness(0, 8, 0, 0); Grid.SetRow(note, 1); Grid.SetColumn(note, 1); Grid.SetColumnSpan(note, 2); grid.Children.Add(note); }
        if (action is not null) { action.Margin = new Thickness(16, 0, 0, 0); action.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(action, 2); grid.Children.Add(action); }
        return grid;
    }
    private static Grid Note(string icon, string text, IBrush ink)
    {
        // The words in the width left, as on Windows: in a row without one, a long note never wrapped and lost its end.
        var line = new Grid { ColumnDefinitions = new("Auto,*"), Margin = new Thickness(0, 4, 0, 0) };
        line.Children.Add(new Icon(icon, 14) { Foreground = ink, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Top });
        var words = new TextBlock { Text = text, FontSize = 12, Foreground = ink, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(words, 1); line.Children.Add(words);
        Avalonia.Automation.AutomationProperties.SetLiveSetting(line, Avalonia.Automation.AutomationLiveSetting.Polite);
        return line;
    }
    private StackPanel CopyField(Guide guide, string value, string name)
    {
        var box = new TextBox { Text = value, IsReadOnly = true, Width = 230, FontWeight = FontWeight.SemiBold };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        var copy = Ui.Action(L("Copier", "Copy"), "link", "", () => _ = CopyAsync(value, guide.Status));
        Avalonia.Automation.AutomationProperties.SetName(copy, name);
        return Ui.Row(8, box, copy);
    }
    private StackPanel CodeField(Guide guide)
    {
        var box = new TextBox { Text = guide.Code, Width = 120, MaxLength = 7, FontSize = 16, Padding = new Thickness(14, 9), Watermark = "000 000" };
        Avalonia.Automation.AutomationProperties.SetName(box, L($"Code de l’appareil {Elision.De(guide.Name)}", $"Code of {guide.Name}’s device"));
        box.TextChanged += (_, _) => guide.Code = box.Text ?? "";
        Button? allow = null;
        allow = Ui.Action(L("Autoriser", "Allow"), null, "primary", () => _ = ApproveAsync(guide, box, allow!));
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; _ = ApproveAsync(guide, box, allow); } };
        return Ui.Row(8, box, allow);
    }
    private async Task ApproveAsync(Guide guide, TextBox box, Button button)
    {
        if (!button.IsEnabled || _shell.Session is not { } session) return;
        if (JellyfinClient.QuickConnectCode(box.Text) is not { } code) { _status.Text = L("Le code a 6 chiffres.", "The code has 6 digits."); box.Focus(); box.SelectAll(); return; }
        button.IsEnabled = false; _status.Text = L("Autorisation…", "Allowing…");
        try
        {
            var approval = await session.Client.ApproveCodeAsync(code, guide.FriendId, session.Lifetime);
            _status.Text = approval switch
            {
                CodeApproval.Approved => L($"Appareil autorisé : il se connecte au compte {Elision.De(guide.Name)}.", $"Device allowed: it’s signing in to {guide.Name}’s account."),
                CodeApproval.Unknown => L("Code inconnu ou expiré. Vérifie-le, ou demandes-en un nouveau sur l’appareil.", "Unknown or expired code. Check it, or ask for a new one on the device."),
                _ => L("Quick Connect est désactivé sur ce serveur : active-le dans le tableau de bord de Jellyfin (Général).", "Quick Connect is turned off on this server: turn it on in Jellyfin’s dashboard (General)."),
            };
            button.IsEnabled = true;
            if (approval == CodeApproval.Approved) { guide.LetIn = true; guide.Code = ""; Render(guide); }
            else { box.Focus(); box.SelectAll(); }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { button.IsEnabled = true; _status.Text = Errors.Friendly(ex); }
    }
    /// <summary>« Mira checks by itself »: who this Mac is shared with on Tailscale, every 10 s while this guide is on screen.</summary>
    private async Task WatchSharesAsync(Guide guide)
    {
        // Read only while the guide is on screen; given up after 30 min (the share is a minute's job).
        var until = DateTime.UtcNow.AddMinutes(30);
        while (Current(guide) && DateTime.UtcNow < until)
        {
            if (!guide.Steps.IsEffectivelyVisible) { await Task.Delay(TimeSpan.FromSeconds(10)); continue; }
            var sharees = await Task.Run(() => FriendReach.Sharees(TailscaleCli.Status()));
            if (!Current(guide)) return;
            if (sharees is not null && (guide.Sharees is null || !guide.Sharees.SequenceEqual(sharees)))
            {
                guide.Sharees = sharees;
                if (guide.Elsewhere) Render(guide);
            }
            await Task.Delay(TimeSpan.FromSeconds(10));
        }
    }
    /// <summary>« Only for tonight? »: this account's party link, when its Jellyfin makes one.</summary>
    private async Task PartyAsync(Session session)
    {
        PartyLink? party = null;
        try { party = await session.Client.PartyAsync(ct: session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (party is null || !ReferenceEquals(session, _shell.Session) || _guide is null) return;
        _party.Children.Clear();
        var copy = Ui.Action(FriendReach.CopyParty, "link", "quiet", () => _ = CopyAsync(party.Link, _status));
        DockPanel.SetDock(copy, Dock.Right); copy.Margin = new Thickness(12, 0, 0, 0); copy.VerticalAlignment = VerticalAlignment.Center;
        var icon = new Icon("users", 15) { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        _party.Children.Add(copy); _party.Children.Add(icon);
        _party.Children.Add(new TextBlock { Text = FriendReach.PartyLine(party), FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        _party.IsVisible = true;
    }
    // —— A friend's link (maquette A « Le lien ») ——

    /// <summary>The guide of an account just made: one link instead of Tailscale's sharing, when the extension can make them.</summary>
    private async Task OfferLinkAsync(Session session, Guide guide)
    {
        FriendsState? state;
        try { state = await session.Client.FriendsAsync(session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { return; }
        if (!Current(guide) || state is not { Ready: true }) return;
        guide.Links = true;
        Render(guide);
    }
    private async Task MakeLinkAsync(Guide guide)
    {
        if (_busy || _shell.Session is not { } session || guide.FriendId.Length == 0) return;
        _busy = true; guide.Status.Text = L("Création du lien…", "Making the link…");
        try
        {
            guide.Link = await session.Client.FriendInviteAsync(guide.FriendId, session.Lifetime);
            guide.Status.Text = "";
            Render(guide);
            await ShowLinesAsync();
        }
        catch (FriendRefusedException ex) { guide.Status.Text = ex.Message; }
        catch (Exception ex) when (Errors.Expected(ex)) { guide.Status.Text = Errors.Friendly(ex); }
        finally { _busy = false; }
    }
    /// <summary>For the self-check: « Make {name}'s invite » pressed.</summary>
    public Task MakeLinkForCheck() => _guide is { } guide ? MakeLinkAsync(guide) : Task.CompletedTask;
    /// <summary>For the self-check: the link shown in the guide.</summary>
    public string? LinkMade => _guide?.Link?.Link;
    private StackPanel LinkQr(Guide guide, string link)
    {
        var (size, path) = PhoneLink.Qr(link);
        var module = Math.Max(2, Math.Round(120.0 / size));
        var code = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Fill = Ui.Black, Stretch = Stretch.Uniform, Width = module * size, Height = module * size };
        RenderOptions.SetEdgeMode(code, EdgeMode.Aliased);
        var frame = new Squircle { Background = Ui.Ink, CornerRadius = Ui.RadiusControl, Padding = new Thickness(8), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = code };
        Avalonia.Automation.AutomationProperties.SetName(frame, L("QR code du lien, à scanner avec un téléphone", "QR code of the link, to scan with a phone"));
        var again = Ui.Action(FriendText.NewLink, "refresh", "quiet", () => { guide.Link = null; _ = MakeLinkAsync(guide); });
        again.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Column(8, frame, again);
    }

    // —— Friends: a line each ——

    /// <summary>The friends' lines, read again every 5 s while a link or a device waits and they show.</summary>
    public async Task ShowLinesAsync()
    {
        if (_linesReading || _shell.Session is not { } session) return;
        _linesReading = true;
        try
        {
            FriendsState? state;
            // No answer this time: the lines stay as Jellyfin last gave them, and go on being read.
            try { state = await session.Client.FriendsAsync(session.Lifetime); }
            catch (Exception ex) when (Errors.Expected(ex)) { return; }
            if (!ReferenceEquals(session, _shell.Session)) return;
            var any = state is { } s && ((s.Devices?.Count ?? 0) > 0 || (s.Invites ?? []).Any(x => x.State == "open"));
            Lines.IsVisible = any;
            if (any) RenderLines(state!);
            ShowEmpty();
            var waits = state is { } w && ((w.Devices ?? []).Any(x => x.Waiting) || (w.Invites ?? []).Any(x => x.State == "open"));
            if (!waits) { _linesWatch?.Stop(); return; }
            if (_linesWatch is null)
            {
                _linesWatch = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _linesWatch.Tick += (_, _) =>
                {
                    if (!_linesShown && !(_sectionShown && _guide is not null)) { _linesWatch.Stop(); return; }
                    _ = ShowLinesAsync();
                };
            }
            if (!_linesWatch.IsEnabled) _linesWatch.Start();
        }
        finally { _linesReading = false; }
    }

    private void RenderLines(FriendsState state)
    {
        var now = DateTimeOffset.UtcNow;
        var names = (state.Invites ?? []).GroupBy(x => x.User).ToDictionary(x => x.Key, x => x.OrderByDescending(y => y.Created).First().Name);
        var users = (state.Devices ?? []).Select(x => x.User).Concat((state.Invites ?? []).Where(x => x.State == "open").Select(x => x.User)).Distinct().ToList();
        _lastWaiting = null;
        Redraw(_lines, () =>
        {
            _lines.Children.Clear();
            foreach (var user in users)
            {
                var name = names.TryGetValue(user, out var known) ? known : L("Ton ami", "Your friend");
                var (devices, waiting) = state.Of(user, now);
                var inside = devices.Count(x => !x.Waiting);
                // A device at the door comes first, on the page itself: nobody unfolds a name to look for it.
                foreach (var device in devices.Where(x => x.Waiting)) { _lastWaiting = device; _lines.Children.Add(Door(device)); }
                var add = SettingAction(FriendText.AddDevice, () => _ = AddDeviceAsync(user)); add.HorizontalAlignment = HorizontalAlignment.Left;
                _lines.Children.Add(new SettingFold
                {
                    Title = name, SearchWords = "friend ami device appareil invite", Dot = inside > 0 ? Ui.Success : null,
                    State = inside > 0 ? Lang.Count(inside, "appareil", "appareils", "device", "devices") : waiting is not null ? L("Invitation pas encore ouverte", "Invite not opened yet") : "",
                    Lead = new Squircle
                    {
                        Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Ui.Raised2,
                        Child = new TextBlock { Text = name[..1].ToUpper(Lang.Culture), FontSize = 14, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    },
                    Content = SettingInside([.. devices.Where(x => !x.Waiting).Select(x => DeviceLine(x, now)),
                        waiting is null ? null : SettingOf(FriendText.Waiting(name), "", SettingAction(FriendText.Cancel, () => _ = CancelAsync(waiting), "quiet"), words: "friend ami"), SettingBody(add)]),
                });
            }
        });
    }
    /// <summary>A device that opened a link and waits: « Let in » or « Refuse ».</summary>
    private SettingLine Door(FriendDeviceRow device)
    {
        var line = SettingOf(FriendText.Knocking(device.Name), "", SettingActions(SettingAction(FriendText.Refuse, () => _ = RemoveAsync(device, refusing: true), "quiet"), SettingAction(FriendText.LetIn, () => _ = LetInAsync(device), "primary")), words: "friend ami");
        line.Lead = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = Ui.Warning, VerticalAlignment = VerticalAlignment.Center };
        return line;
    }
    private SettingLine DeviceLine(FriendDeviceRow device, DateTimeOffset now) =>
        SettingOf(FriendText.Joined(device.Name, device.Joined, now), device.LastSeen is { } at ? FriendText.Seen(at, now) : "",
            SettingAction(FriendText.RemoveDevice, () => _ = RemoveAsync(device, refusing: false), "quiet", FriendText.RemoveDevice + " · " + device.Name), words: "friend ami");
    /// <summary>For the self-check: « Let in » pressed on the first device waiting.</summary>
    public Task LetInForCheck() => _shell.Session is { } session && _lastWaiting is { } device ? LetInAsync(device) : Task.CompletedTask;
    private FriendDeviceRow? _lastWaiting;
    private async Task LetInAsync(FriendDeviceRow device)
    {
        if (_shell.Session is not { } session) return;
        try { await session.Client.FriendApproveAsync(device.Id, session.Lifetime); _linesStatus.Text = L($"{device.Name} peut entrer.", $"{device.Name} can come in."); }
        catch (Exception ex) when (Errors.Expected(ex)) { _linesStatus.Text = Errors.Friendly(ex); }
        await ShowLinesAsync();
    }
    private async Task RemoveAsync(FriendDeviceRow device, bool refusing)
    {
        if (_shell.Session is not { } session) return;
        if (!refusing && !await _shell.ConfirmAsync(FriendText.RemoveDeviceAsk, L($"{device.Name} perd aussitôt sa ligne vers ce serveur. Pour revenir, il faudra une nouvelle invitation.", $"{device.Name} loses its line to this server at once. Coming back will take a new invite."), FriendText.RemoveDevice, L("Annuler", "Cancel"))) return;
        try { await session.Client.FriendRemoveDeviceAsync(device.Id, session.Lifetime); _linesStatus.Text = ""; }
        catch (Exception ex) when (Errors.Expected(ex)) { _linesStatus.Text = Errors.Friendly(ex); }
        await ShowLinesAsync();
    }
    private async Task CancelAsync(FriendInviteRow invite)
    {
        if (_shell.Session is not { } session) return;
        try { await session.Client.FriendCancelAsync(invite.Id, session.Lifetime); _linesStatus.Text = ""; }
        catch (Exception ex) when (Errors.Expected(ex)) { _linesStatus.Text = Errors.Friendly(ex); }
        if (_guide is { Link: { } made } guide && made.Id == invite.Id) { guide.Link = null; Render(guide); }
        await ShowLinesAsync();
    }
    /// <summary>« Add a device »: a new link for the same account, copied at once.</summary>
    private async Task AddDeviceAsync(string user)
    {
        if (_shell.Session is not { } session) return;
        try
        {
            var made = await session.Client.FriendInviteAsync(user, session.Lifetime);
            await CopyAsync(made.Link, _linesStatus);
            _linesStatus.Text = FriendText.Copied;
            // The guide of this friend, if open, shows the new link, never the used one (seen on the Dell, 2026-11-20).
            if (_guide is { } guide && string.Equals(guide.FriendId.Replace("-", ""), user.Replace("-", ""), StringComparison.OrdinalIgnoreCase)) { guide.Link = made; Render(guide); }
        }
        catch (FriendRefusedException ex) { _linesStatus.Text = ex.Message; }
        catch (Exception ex) when (Errors.Expected(ex)) { _linesStatus.Text = Errors.Friendly(ex); }
        await ShowLinesAsync();
    }

    private async Task CopyAsync(string text, TextBlock status)
    {
        if (TopLevel.GetTopLevel(_shell)?.Clipboard is not { } clipboard) { status.Text = L("Copie impossible ici : sélectionne le texte.", "Can’t copy here: select the text."); return; }
        await clipboard.SetTextAsync(text);
        status.Text = L("Copié.", "Copied.");
    }
}
