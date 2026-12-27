using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Mode canapé » (<see cref="Couch"/>): a PC plugged into the TV becomes its player. The window full screen, the pages
/// laid out as on a 1280 × 720 window and drawn larger (<see cref="UpdateZoom"/>; the player keeps its size), the focus
/// ring always shown, the arrow keys going from control to control anywhere on the screen, Backspace stepping back, a
/// remote's keys (an HDMI-CEC adapter types arrows, Enter and Escape; its play and pause reach Windows' media controls),
/// and an Xbox controller read as those keys.
/// </summary>
public partial class MainWindow
{
    private bool InCouchMode => _settings.CouchMode;
    /// <summary>The window full screen for couch mode (not the player's own full screen, <see cref="_fullscreen"/>).</summary>
    private bool _couchScreen;
    private readonly DispatcherTimer _pad = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly PadReader _padReader = new();
    private readonly System.Diagnostics.Stopwatch _padClock = System.Diagnostics.Stopwatch.StartNew();
    private bool _padOffered, _padConnected;
    private static bool _menuKeys;
    private WeakReference<FrameworkElement>? _couchLast;
    /// <summary>The episode of the tile that had it: the tile is made again once its episode was watched.</summary>
    private string? _couchEpisode;

    private void InitializeCouch()
    {
        // After the player's own handler (in the XAML): the player keeps its arrows.
        PreviewKeyDown += CouchPreviewKeyDown;
        if (!_menuKeys)
        {
            _menuKeys = true;
            foreach (var kind in new[] { typeof(ToggleButton), typeof(ComboBox) }) EventManager.RegisterClassHandler(kind, PreviewKeyDownEvent, new KeyEventHandler(MenuPreviewKeyDown));
        }
        // The page's control that had the focus: given back once what covered it is gone (« What's new », the account…).
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (InCouchMode && e.NewFocus is FrameworkElement control && !Covers.Any(Shown) && CouchScope().Any(control.IsDescendantOf)) (_couchLast, _couchEpisode) = (new(control), (control as Button)?.Tag is Core.MediaItem on ? on.Id : null);
        }), handledEventsToo: true);
        foreach (var cover in Covers)
            cover.IsVisibleChanged += (_, e) => { if (InCouchMode && e.NewValue is false) Dispatcher.BeginInvoke(RestoreFocus, DispatcherPriority.Background); };
        _pad.Tick += (_, _) => ReadPad();
        Activated += (_, _) =>
        {
            if (InCouchMode && _startupComplete) { SetCouchScreen(true); Accessible.UseController(true); Accessible.SetFocusRingShown(this, true); }
            if (XInput.Read() is { } state) _padReader.Reset(state);
            if (_startupComplete) _pad.Start();
        };
        Deactivated += (_, _) => _pad.Stop();
    }
    /// <summary>Once Mira has opened: couch mode as it was left, and the controller listened for.</summary>
    private void StartCouch()
    {
        if (InCouchMode) ApplyCouch();
        if (IsActive) _pad.Start();
    }

    private void CouchMode_Click(object sender, RoutedEventArgs e) => SetCouchMode(CouchModeCheck.IsChecked == true);
    /// <summary>Turns couch mode on or off, at once, and keeps it for the next launches.</summary>
    private void SetCouchMode(bool on)
    {
        CouchModeCheck.IsChecked = on;
        if (on == _settings.CouchMode) return;
        _settings.CouchMode = on;
        if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
        ApplyCouch();
        if (on) SetNotice(Couch.On);
    }

    private void ApplyCouch()
    {
        var on = InCouchMode;
        SetCouchScreen(on);
        // From the start, before any button or key: the focus given to the first page or to « What's new » is shown.
        Accessible.UseController(on);
        _keyboardNavigation = on || _keyboardNavigation;
        Accessible.SetFocusRingShown(this, on || _keyboardNavigation);
        if (UpdateZoom()) FitPages();
        // The focus where an arrow starts from.
        if (on) Dispatcher.BeginInvoke(() => { if (!CouchScope().Any(x => x.IsKeyboardFocusWithin)) FocusFirst(); }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The window over the whole screen, the taskbar's place included, as the player's full screen: its frame and its
    /// maximize button gone. The player's own full screen then only hides its window buttons (<see cref="ToggleFullscreen"/>).
    /// </summary>
    private void SetCouchScreen(bool on)
    {
        if (on == _couchScreen || _fullscreenWindow is null || _windowFrame is null) return;
        // The player's full screen first left: the window keeps a single full screen.
        if (on && _fullscreen) ToggleFullscreen();
        if (on)
        {
            _windowFrame.SetFullscreen(true);
            try { _fullscreenWindow.Enter(); }
            catch (System.ComponentModel.Win32Exception) { _windowFrame.SetFullscreen(false); return; }
            _couchScreen = true;
        }
        else
        {
            _couchScreen = false;
            _fullscreenWindow.Exit(); _windowFrame.SetFullscreen(false);
        }
        MaximizeButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        PlayerWindowChrome.Visibility = on || _fullscreen || _miniPlayer || !_playing ? Visibility.Collapsed : Visibility.Visible;
        UpdateMaximizeButtons();
    }

    // —— The keys ——

    private void CouchPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!InCouchMode || e.Handled || Keyboard.Modifiers != ModifierKeys.None || FromTorLinkTerminal(e)) return;
        var focused = Keyboard.FocusedElement as DependencyObject;
        var typing = focused is TextBoxBase or System.Windows.Controls.PasswordBox;
        // In the player, as on a TV: Escape and Backspace stop it and go back to the title.
        if (_playing && !_miniPlayer && !PlayerErrorShown)
        {
            if (e.Key is Key.Escape or Key.Back && !PlayerOptionsPopup.IsOpen && !e.IsRepeat) { _ = LeavePlayerAsync(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Back && !typing) { if (GoBack()) e.Handled = true; return; }
        if (ChosenByEnter(focused, e)) return;
        CardGrid.Direction? direction = e.Key switch { Key.Left => CardGrid.Direction.Left, Key.Right => CardGrid.Direction.Right, Key.Up => CardGrid.Direction.Up, Key.Down => CardGrid.Direction.Down, _ => null };
        if (direction is not { } way) return;
        var across = way is CardGrid.Direction.Left or CardGrid.Direction.Right;
        // What reads the arrows itself keeps them: the text being typed (← →), a slider along its axis, an open list or menu.
        if (typing && across && (e.IsRepeat || !(focused switch
        {
            TextBox text => Couch.LeavesText(way, text.CaretIndex, text.SelectionLength, text.Text.Length),
            // A password's caret is not told: only when it is empty.
            System.Windows.Controls.PasswordBox password => password.SecurePassword.Length == 0,
            _ => false,
        }))) return;
        if (focused is Slider slider && (slider.Orientation == Orientation.Horizontal) == across) return;
        if (focused is ComboBoxItem or MenuItem || focused is ComboBox { IsDropDownOpen: true } || InAnotherWindow(focused)) return;
        _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true);
        if (Move(way)) e.Handled = true;
    }

    /// <summary>Enter on a check box, a choice (« Movies », « My list ») or a list: ticked, chosen, opened (WPF reads only Space and F4 there).</summary>
    private bool ChosenByEnter(DependencyObject? focused, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.IsRepeat) return false;
        if (focused is ToggleButton choice) Click(choice);
        else if (focused is ComboBox { IsDropDownOpen: false } combo) combo.IsDropDownOpen = true;
        else return false;
        e.Handled = true; return true;
    }
    /// <summary>
    /// Clicked as WPF clicks a <see cref="Button"/> for Enter. Never by a Space made up here: WPF then gives the choice the
    /// mouse until the key is up, and the player's menu, which closes once it loses the mouse, closed as a controller chose.
    /// </summary>
    private static void Click(ToggleButton choice)
    {
        if (PresentationSource.FromVisual(choice) is not { } source) return;
        KeyboardNavigation.SetAcceptsReturn(choice, true);
        try { choice.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent }); }
        finally { choice.ClearValue(KeyboardNavigation.AcceptsReturnProperty); }
    }
    /// <summary>
    /// The same in a menu opened by the code (an anime's status, « Which anime is Season 1? »): a <see cref="Popup"/> outside the
    /// window's tree, whose keys the window never sees. Registered once for every such control.
    /// </summary>
    private static void MenuPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault() is not { InCouchMode: true } window) return;
        if (!window.InAnotherWindow(sender as DependencyObject)) return;
        window.ChosenByEnter(Keyboard.FocusedElement as DependencyObject, e);
    }

    /// <summary>A popup's or another window's control (a menu, a list opened): its own keys.</summary>
    private bool InAnotherWindow(DependencyObject? focused) =>
        focused is Visual visual && PresentationSource.FromVisual(visual) is { } source && source != PresentationSource.FromVisual(this);

    /// <summary>
    /// The screens that cover the whole window, its rail too, the topmost first, as the XAML stacks them (their ZIndex, then
    /// their order): the arrows, the rail's shortcuts and the zoom all read this list, and a test checks that no « …Overlay »
    /// of the XAML is missing from it or from <see cref="Pages"/> (« Who's watching? » and « Watch now » were: couch mode
    /// moved in the library behind them).
    /// </summary>
    private FrameworkElement[] Covers => [ConfirmOverlay, CollectionOverlay, IdentifyOverlay, InviteOverlay, WhatsNewOverlay, LightsOverlay, WatchNowOverlay, FamilyOverlay, PartyOverlay, WelcomeOverlay, LoginOverlay];
    /// <summary>The pages beside the rail, the topmost first.</summary>
    private FrameworkElement[] Pages => [GuideOverlay, SettingsOverlay, DetailOverlay, DiscoverOverlay, ShelfOverlay, TorLinkOverlay];

    /// <summary>
    /// Where the arrows go: the screen over everything shown (<see cref="Covers"/>), a title's whole summary (<see cref="SummaryLayer"/>),
    /// else the page on top (<see cref="Pages"/>, else the library) and the rail beside it.
    /// </summary>
    private List<FrameworkElement> CouchScope()
    {
        if (Covers.FirstOrDefault(Shown) is { } over) return [over];
        var scope = new List<FrameworkElement>();
        if (Pages.FirstOrDefault(Shown) is { } page) { if (page == DetailOverlay && SummaryOpen) return [SummaryLayer]; scope.Add(page); }
        else if (LibraryShell.IsVisible) scope.Add(LibraryShell);
        // Settings and Help are a window over the rail too (as on the Mac): ↓ from the list's last row went to it, behind.
        if (NavigationRail.IsVisible && !Shown(SettingsOverlay) && !Shown(GuideOverlay)) scope.Add(NavigationRail);
        return scope;
    }

    /// <summary>The controls of <paramref name="scope"/> the focus can go to, where they are drawn in the window.</summary>
    private List<(FrameworkElement Control, CardGrid.Box Box)> CouchTargets(List<FrameworkElement> scope) => CouchTargets(scope, (Visual)Content);
    private List<(FrameworkElement Control, CardGrid.Box Box)> CouchTargets(List<FrameworkElement> scope, Visual root)
    {
        var found = new List<(FrameworkElement, CardGrid.Box)>();
        foreach (var top in scope) Walk(top);
        return found;
        void Walk(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var visual = VisualTreeHelper.GetChild(node, i);
                // A Viewbox (« Who's watching? », the sign-in, the confirmations) holds its content in a bare ContainerVisual.
                if (visual is not FrameworkElement child) { Walk(visual); continue; }
                if (!child.IsVisible) continue;
                if (child.Focusable && child.IsEnabled && (KeyboardNavigation.GetIsTabStop(child) || child.IsKeyboardFocused || child == DetailOverview) && child is not (ScrollViewer or ItemsControl and not ComboBox) && child.ActualWidth >= 1 && child.ActualHeight >= 1)
                {
                    var rect = child.TransformToAncestor(root).TransformBounds(new Rect(child.RenderSize));
                    found.Add((child, new CardGrid.Box(rect.X, rect.Y, rect.Width, rect.Height)));
                    // A card's own buttons are reached by its menu, as with Tab.
                    if (child is ButtonBase) continue;
                }
                Walk(child);
            }
        }
    }

    /// <summary>One arrow: the focus to the nearest control that way (<see cref="Couch.Next"/>), brought into view.</summary>
    private bool Move(CardGrid.Direction way)
    {
        var across = way is CardGrid.Direction.Left or CardGrid.Direction.Right;
        var scope = CouchScope();
        var targets = CouchTargets(scope);
        // A cover's long text first (« What's new », a summary): it holds no control for the focus to bring into view.
        if (scope is [var cover] && (Covers.Contains(cover) || cover == SummaryLayer) && Text(cover, targets) is { } text && Couch.Read(text.VerticalOffset, text.ViewportHeight, text.ScrollableHeight, way) is { } to)
        { SmoothScroll.By(text, to - text.VerticalOffset); return true; }
        if (targets.Count == 0) return false;
        var focused = Keyboard.FocusedElement as DependencyObject;
        var from = focused is null ? -1 : targets.FindIndex(x => ReferenceEquals(x.Control, focused) || focused is Visual visual && visual.IsDescendantOf(x.Control));
        // Settings' list: → opens a group and ← closes it there too, before going on to the page beside.
        if (across && focused is Button { Tag: string } row && row.IsDescendantOf(SettingsNavigation) && GroupArrow(row, way == CardGrid.Direction.Right)) return true;
        // A series' seasons are one stop, the one shown, for who comes from elsewhere (as for Tab): ← and → go along them, then out by either end.
        if (across && focused is Button pill && SeasonPills.Children.Contains(pill) && SeasonPills.Children.OfType<Button>().ToList() is var pills
            && pills.ElementAtOrDefault(pills.IndexOf(pill) + (way == CardGrid.Direction.Right ? 1 : -1)) is { IsVisible: true } beside) { Give(beside); return true; }
        // The focus somewhere else (on the window, under an overlay now closed, in the video): it starts again on this screen.
        if (from < 0) return FocusLast(targets) || FocusFirst(targets);
        if (Couch.Step([.. targets.Select(x => new Couch.Target(x.Box, x.Control.IsDescendantOf(NavigationRail) || x.Control.IsDescendantOf(SettingsSide) || x.Control.IsDescendantOf(GuideSide), x.Control is TextBoxBase or System.Windows.Controls.PasswordBox || x.Control.Parent is Views.IHoldsCard holds && holds.Card == x.Control))], from, way) is not { } next) return true;
        var control = targets[next].Control;
        // From a page of Settings back to its list: the row of that page, not the nearest one.
        if (across && control.IsDescendantOf(SettingsSide) && !targets[from].Control.IsDescendantOf(SettingsSide) && LitSettingsRow() is { IsVisible: true } lit) control = lit;
        Give(control);
        if (PageScroll(control) is { } page && Couch.ToTop(way, control.TransformToAncestor(page).TransformBounds(new Rect(control.RenderSize)).Bottom + page.VerticalOffset, page.ViewportHeight)) SmoothScroll.ToTop(page);
        return true;
    }
    /// <summary>The scroller of the page <paramref name="control"/> is in: the outermost one that moves up and down.</summary>
    private static ScrollViewer? PageScroll(DependencyObject control)
    {
        ScrollViewer? page = null;
        for (var node = VisualTreeHelper.GetParent(control); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer { ScrollableHeight: > 0 } viewer) page = viewer;
        return page;
    }
    /// <summary>The scroller of <paramref name="cover"/> whose text is longer than its place and holds none of <paramref name="targets"/>.</summary>
    private static ScrollViewer? Text(DependencyObject cover, List<(FrameworkElement Control, CardGrid.Box Box)> targets)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(cover); i++)
        {
            var child = VisualTreeHelper.GetChild(cover, i);
            if (child is UIElement { IsVisible: false } or TextBoxBase or System.Windows.Controls.PasswordBox) continue;
            if (child is ScrollViewer { ScrollableHeight: > 1 } viewer && !targets.Any(x => x.Control.IsDescendantOf(viewer))) return viewer;
            if (Text(child, targets) is { } inside) return inside;
        }
        return null;
    }
    /// <summary>A cover gone: the focus back where it was on the page, its ring with it, unless the page or a menu took it.</summary>
    private void RestoreFocus()
    {
        if (!InCouchMode || _playing && !_miniPlayer) return;
        var scope = CouchScope();
        if (scope.Any(x => x.IsKeyboardFocusWithin) || InAnotherWindow(Keyboard.FocusedElement as DependencyObject)) return;
        var targets = CouchTargets(scope);
        if (!FocusLast(targets)) FocusFirst(targets);
    }
    private bool FocusLast(List<(FrameworkElement Control, CardGrid.Box Box)> targets)
    {
        var last = _couchLast?.TryGetTarget(out var held) == true ? targets.FirstOrDefault(x => ReferenceEquals(x.Control, held)).Control : null;
        last ??= _couchEpisode is { } id ? targets.FirstOrDefault(x => x.Control is Button { Tag: Core.MediaItem episode } && episode.Id == id).Control : null;
        if (last is null) return false;
        Give(last); return true;
    }
    private bool FocusFirst() => FocusFirst(CouchTargets(CouchScope()));
    private bool FocusFirst(List<(FrameworkElement Control, CardGrid.Box Box)> targets)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        var shown = targets.Where(x => x.Box.Left < width && x.Box.Top < height && x.Box.Left + x.Box.Width > 0 && x.Box.Top + x.Box.Height > 0).ToList();
        // The page's own first, before the rail beside it.
        var page = shown.Where(x => !x.Control.IsDescendantOf(NavigationRail)).ToList();
        var pool = page.Count > 0 ? page : shown;
        if (Couch.First([.. pool.Select(x => x.Box)]) is not { } first) return false;
        Give(pool[first].Control);
        return true;
    }
    private static void Give(FrameworkElement control) { control.Focus(); control.BringIntoView(); }

    /// <summary>
    /// A controller's arrow in a menu made by the code (the player's, « Which episode? », an anime's status): a
    /// <see cref="Popup"/>, outside the window's tree. WPF moves the focus there for a key Windows sent, never for one raised
    /// by <see cref="Press"/>, and the player's lists keep the arrows to themselves (Tab leaves them, which a controller
    /// hasn't): the nearest control that way, as on a page. False: no such menu, or its control reads the arrow itself.
    /// </summary>
    private bool MoveInMenu(CardGrid.Direction way)
    {
        var focused = Keyboard.FocusedElement as FrameworkElement;
        var source = PlayerOptionsPopup.IsOpen ? PresentationSource.FromVisual(PlayerMenu) : focused is null ? null : PresentationSource.FromVisual(focused);
        if (source?.RootVisual is not FrameworkElement root || root.GetType().Name != "PopupRoot") return false;
        var across = way is CardGrid.Direction.Left or CardGrid.Direction.Right;
        if (focused is ComboBoxItem or MenuItem or ComboBox { IsDropDownOpen: true } || focused is Slider slider && (slider.Orientation == Orientation.Horizontal) == across) return false;
        // « Load a file… » opens Windows' own window, which a controller neither drives nor closes.
        var targets = CouchTargets([root], root).Where(x => x.Control != LoadSubtitleButton).ToList();
        var from = targets.FindIndex(x => ReferenceEquals(x.Control, focused));
        _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true);
        if (from < 0)
        {
            if ((PlayerOptionsPopup.IsOpen ? CurrentMenuChoice() : null) is { } chosen) Give(chosen);
            else if (Couch.First([.. targets.Select(x => x.Box)]) is { } first) Give(targets[first].Control);
        }
        else if (Couch.Next([.. targets.Select(x => x.Box)], targets[from].Box, way) is { } next) Give(targets[next].Control);
        return true;
    }

    /// <summary>
    /// ☰: the player's menus, audio and subtitles first, or away with the one open; LB and RB then go to the episodes and ⋮
    /// (quality, sleep timer), in their buttons' order. The focus goes back to the picture, not to the menu's button: on the
    /// bar it would keep it over the film, with no pointer to take it away.
    /// </summary>
    private void PlayerMenus(int step = 0)
    {
        if (PlayerErrorShown) return;
        var open = PlayerOptionsPopup.IsOpen;
        if (open && step == 0) { PlayerOptionsPopup.IsOpen = false; PlayerSurface.Focus(); return; }
        var buttons = new[] { PlayerTracksButton, PlayerEpisodesButton, PlayerMoreButton }.Where(x => x.IsEnabled && x.Visibility == Visibility.Visible).ToList();
        if (buttons.Count == 0) return;
        var at = open ? buttons.IndexOf(_menuAnchor!) : -1;
        var next = buttons[Math.Clamp(at + step, 0, buttons.Count - 1)];
        if (open && ReferenceEquals(next, _menuAnchor)) return;
        PlayerOptionsPopup.IsOpen = false;
        // Once the menu left is gone: closing puts out every menu button's light.
        Dispatcher.BeginInvoke(() => { if (_playing && !_miniPlayer && !PlayerOptionsPopup.IsOpen) TogglePlayerMenu(next); }, DispatcherPriority.Input);
    }

    // —— A game controller ——

    private void ReadPad()
    {
        if (XInput.Read() is not { } state)
        {
            if (_padConnected) { _padConnected = false; _pad.Interval = TimeSpan.FromSeconds(2); }
            return;
        }
        if (!_padConnected)
        {
            _padConnected = true; _padReader.Reset(state);
            // Off: offered once per launch, with a button; on: read from now on.
            if (!InCouchMode)
            {
                if (!_padOffered && _client is not null && !ValidationRun) { _padOffered = true; SetNotice(Couch.ControllerFound, Couch.TurnOn, () => SetCouchMode(true), sticky: false); }
                return;
            }
        }
        // Turned off with the controller still plugged in: listened for again, no longer read 60 times a second.
        _pad.Interval = InCouchMode ? TimeSpan.FromMilliseconds(16) : TimeSpan.FromSeconds(2);
        if (!InCouchMode) return;
        foreach (var button in _padReader.Read(state, _padClock.Elapsed))
            if (Couch.For(button, playing: _playing && !_miniPlayer, menu: PlayerOptionsPopup.IsOpen) is { } action) Do(action);
    }

    /// <summary>A controller's button, done as its key would be (<see cref="Couch.For"/>).</summary>
    private void Do(Couch.Action action)
    {
        // Someone is there, though Windows saw no input (« Tu regardes toujours ? »).
        _stillWatching.Touched(DateTimeOffset.Now); NoticeTouched();
        Accessible.UseController(true);
        switch (action)
        {
            case Couch.Action.Up: if (!MoveInMenu(CardGrid.Direction.Up)) Press(Key.Up); break;
            case Couch.Action.Down: if (!MoveInMenu(CardGrid.Direction.Down)) Press(Key.Down); break;
            case Couch.Action.Left: if (!MoveInMenu(CardGrid.Direction.Left)) Press(Key.Left); break;
            case Couch.Action.Right: if (!MoveInMenu(CardGrid.Direction.Right)) Press(Key.Right); break;
            case Couch.Action.Select: Press(Key.Enter); break;
            case Couch.Action.Back:
                var menu = PlayerOptionsPopup.IsOpen; Press(Key.Escape);
                // Not on the menu's button, which would keep the bar over the film.
                if (menu && !PlayerOptionsPopup.IsOpen && _playing && !_miniPlayer) PlayerSurface.Focus();
                break;
            case Couch.Action.Menus: PlayerMenus(); break;
            case Couch.Action.PlayPause: Press(Key.Space); break;
            case Couch.Action.Subtitles: Press(Key.C); break;
            case Couch.Action.Skip: Press(Key.S); break;
            case Couch.Action.JumpBack: if (_playing) { SeekRelative(-LongJump); ShowPlayerControls(); } break;
            case Couch.Action.JumpForward: if (_playing) { SeekRelative(LongJump); ShowPlayerControls(); } break;
            case Couch.Action.Search: if (CouchScope().Contains(NavigationRail)) { SearchNav_Click(this, new()); } break;
            case Couch.Action.PreviousPage or Couch.Action.NextPage:
                var step = action == Couch.Action.NextPage ? 1 : -1;
                if (_playing && !_miniPlayer) PlayerMenus(step); else TurnRail(step);
                break;
        }
    }
    /// <summary>
    /// A key as the keyboard sends it: down then up, each one's preview first, through the window (or the list opened) to what has the focus
    /// (else to the window itself: the video has it). The player and the pages read it as a key typed.
    /// </summary>
    private void Press(Key key)
    {
        // An open list keeps its keys: they go to its item, in its own popup.
        var target = Keyboard.FocusedElement ?? this;
        if (PresentationSource.FromVisual(target as Visual ?? this) is not { } source) return;
        bool Raise(RoutedEvent routed)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = routed };
            target.RaiseEvent(args);
            return args.Handled;
        }
        if (!Raise(Keyboard.PreviewKeyDownEvent)) Raise(Keyboard.KeyDownEvent);
        if (!Raise(Keyboard.PreviewKeyUpEvent)) Raise(Keyboard.KeyUpEvent);
    }
    /// <summary>LB and RB: the rail's previous or next page, its buttons in their order, those shown.</summary>
    private void TurnRail(int step)
    {
        if (!CouchScope().Contains(NavigationRail)) return;
        var buttons = RailButtons.Where(x => x.IsVisible && x.IsEnabled).ToList();
        var at = ShownRailButton() is { } shown ? buttons.IndexOf(shown) : -1;
        var next = at < 0 ? 0 : Math.Clamp(at + step, 0, buttons.Count - 1);
        if (next == at) return;
        buttons[next].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, buttons[next]));
        Dispatcher.BeginInvoke(() => FocusFirst(), DispatcherPriority.Background);
    }
}
