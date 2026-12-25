using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>What a notice says, drawn by its glyph and, for a failure, its colour: news, something done, a failure.</summary>
public enum NoticeTone { Info, Done, Error }

/// <summary>
/// What Mira says in its window, as on Windows: « La capsule » (mockup A chosen by ogsas, 2026-12-25), small and white at the
/// top, in the middle, never the big card at the bottom again. Its rules are Core's (<see cref="NoticeClock"/>,
/// <see cref="NoticePlace"/>, <see cref="Reminders"/>).
/// </summary>
public sealed partial class MainWindow
{
    private readonly TextBlock _toastText = new() { FontSize = 14, FontWeight = FontWeight.Bold, LineHeight = 19, Foreground = Ui.OnAccent, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
    private readonly Button _toastAction = new() { Classes = { "notice" }, Margin = new Thickness(4, 0, 0, 0) };
    private readonly Icon _toastIcon = new("info", 17) { Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    /// <summary>Its shape, white; on the danger colour for an error.</summary>
    private readonly Border _toastShape = new() { Background = Ui.Accent, CornerRadius = new CornerRadius(18), BoxShadow = Ui.ShadowPill };
    /// <summary>What comes and goes: <see cref="_toast"/> around it has the couch mode's zoom.</summary>
    private readonly Panel _toastCard = new() { MinHeight = 36, Opacity = 0 };
    private readonly DispatcherTimer _toastTimer = new() { Interval = NoticeClock.Every };
    private readonly NoticeClock _toastClock = new();
    private Action? _toastClick;
    private bool _toastSticky;

    private Panel BuildToast()
    {
        _toastAction.Click += (_, _) => { var click = _toastClick; HideNotice(); click?.Invoke(); };
        AutomationProperties.SetLiveSetting(_toastText, AutomationLiveSetting.Polite);
        var close = Ui.IconButton("close", L("Masquer le message", "Hide the message"), HideNotice, "notice plain", 14);
        var row = new DockPanel { Margin = new Thickness(12, 4, 4, 4) };
        DockPanel.SetDock(_toastIcon, Dock.Left); DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(_toastAction, Dock.Right);
        row.Children.Add(_toastIcon); row.Children.Add(close); row.Children.Add(_toastAction); row.Children.Add(_toastText);
        _toastCard.Children.Add(_toastShape); _toastCard.Children.Add(row);
        return new Panel
        {
            IsVisible = false, MaxWidth = 640, Margin = new Thickness(12, NoticePlace.Top, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            // The zoom grows it from its top edge, where it sits (FitCouch).
            RenderTransformOrigin = new RelativePoint(.5, 0, RelativeUnit.Relative), Children = { _toastCard }
        };
    }

    /// <summary>
    /// A short message at the top of the window, as on Windows: said by VoiceOver, it leaves on its own once there was time
    /// to read it (<see cref="NoticeClock"/>): never while the pointer or the keyboard focus is on it, nor while Mira is
    /// behind another app or nobody has touched the mouse or the keyboard since it came.
    /// <paramref name="action"/> adds a button (« Réessayer », « Redémarrer »…): such a message stays until it is used or
    /// closed, as does one marked <paramref name="sticky"/> (an error that matters); sticky false lets a message with a
    /// button leave all the same (« Annuler »). A message with a button that stays is not lost under the next one: it
    /// comes back once that one is closed. Never for what the window already shows (a button that changed, a row that
    /// left): only a failure, what cannot be seen otherwise (the clipboard, work in the background or on another device,
    /// what Jellyfin does later), or a message with a button.
    /// </summary>
    public void Notice(string text, string? action = null, Action? click = null, bool? sticky = null, NoticeTone tone = NoticeTone.Info)
    {
        _parkedNotices.RemoveAll(parked => parked.Text == text);
        // A reminder waits its turn again, with the others.
        if (!_reminders.StepBack() && _toastOn && _toastSticky && _toastClick is { } waiting && _toastAction.Content is string label && _toastText.Text != text)
        {
            _parkedNotices.Add(new(_toastText.Text ?? "", label, waiting, _toastTone));
            if (_parkedNotices.Count > 5) _parkedNotices.RemoveAt(0);
        }
        ShowNotice(text, action, click, sticky ?? click is not null, tone);
    }
    /// <summary>
    /// Said by Mira on its own, with its button and no hurry (an update ready, Jellyfin to restart…), as on Windows: never over
    /// a sheet, Settings, a screen that covers the pages or a film, nor in place of another notice. It leaves when one opens and comes back after.
    /// </summary>
    public void Remind(string text, string action, Action click) { _reminders.Add(new(text, action, click)); ShowReminder(); }
    private readonly Reminders _reminders = new();
    /// <summary>Called again whenever something that hides the pages comes or goes (<see cref="WatchReminders"/>).</summary>
    private void ShowReminder()
    {
        var free = RemindersFree;
        if (!free && _reminders.StepBack()) { HideNotice(); return; }
        if (_reminders.Next(free && !_toastOn) is { } next) ShowNotice(next.Text, next.Action, next.Act, true, NoticeTone.Info);
    }
    // The sign-in form is a page one may stay on: an update ready is still said there.
    private bool RemindersFree => !Watching && CurrentSheet is null && Current is not SettingsPage && !_overlay.Children.Any(x => x is not (PlayerPage or LoginPage) && x.IsVisible);
    private void WatchReminders() => _overlay.Children.CollectionChanged += (_, _) => ShowReminder();
    /// <summary>Said under the message still on screen, which keeps its button, instead of replacing it.</summary>
    public void AddNotice(string text)
    {
        // Not under a reminder, which leaves as soon as a screen opens: what is said now would leave with it.
        if (_reminders.Shown is null && NoticeText is { Length: > 0 } shown) ShowNotice(shown + "\n" + text, _toastAction.Content as string, _toastClick, _toastSticky, _toastTone);
        else Notice(text);
    }
    private readonly List<ParkedNotice> _parkedNotices = [];
    private sealed record ParkedNotice(string Text, string Action, Action Click, NoticeTone Tone);
    private NoticeTone _toastTone;
    /// <summary>A notice is on screen (its card still fades out a moment after it is closed).</summary>
    private bool _toastOn;
    private void ShowNotice(string text, string? action, Action? click, bool sticky, NoticeTone tone)
    {
        _toastClick = click; _toastSticky = sticky; _toastTone = tone;
        _toastAction.Content = action; _toastAction.IsVisible = action is not null && click is not null;
        _toastIcon.Kind = tone switch { NoticeTone.Done => "check", NoticeTone.Error => "warning", _ => "info" };
        _toastShape.Background = tone == NoticeTone.Error ? Ui.Danger : Ui.Accent;
        // Shown before its text changes, so that VoiceOver finds it there.
        if (!_toastOn) { _toast.IsVisible = _toastOn = _toastCard.IsHitTestVisible = true; Motion.Reveal(_toastCard, Motion.Normal, -Motion.Rise); }
        _toastText.Text = text;
        _toastTimer.Stop();
        if (!sticky) { _toastClock.Start(text, seen: IsCheckRun && !NoticesWait); RunNoticeTime(); }
    }
    /// <summary>A message with a button that no longer holds (what it offered happened another way): gone from the screen, and from under the next one.</summary>
    public void WithdrawNotice(string text)
    {
        _reminders.Withdraw(text);
        _parkedNotices.RemoveAll(parked => parked.Text == text);
        if (_toastOn && _toastText.Text == text) HideNotice();
    }
    /// <summary>Closed (its button, ×, its time run out): the message that was waiting under it comes back, with its button.</summary>
    public void HideNotice()
    {
        _reminders.Close();
        if (_parkedNotices.Count > 0)
        {
            var next = _parkedNotices[^1]; _parkedNotices.RemoveAt(_parkedNotices.Count - 1);
            ShowNotice(next.Text, next.Action, next.Click, true, next.Tone);
            return;
        }
        if (_reminders.Next(RemindersFree) is { } reminder) { ShowNotice(reminder.Text, reminder.Action, reminder.Act, true, NoticeTone.Info); return; }
        _toastTimer.Stop(); _toastSticky = _toastOn = _toastCard.IsHitTestVisible = false;
        if (MacMotion.Reduced) { _toastCard.Opacity = 0; _toast.IsVisible = false; return; }
        _toastCard.Opacity = 0; _toastCard.RenderTransform = TransformOperations.Parse($"translateY({-Motion.Rise}px)");
        DispatcherTimer.RunOnce(() => { if (!_toastOn) _toast.IsVisible = false; }, TimeSpan.FromMilliseconds(Motion.Normal + 60));
    }

    public string? NoticeText => _toastOn ? _toastText.Text : null;
    /// <summary>The button of the notice shown (the checks).</summary>
    public string? NoticeAction => _toastOn && _toastAction.IsVisible ? _toastAction.Content as string : null;
    /// <summary>The button of the notice shown, pressed as a click on it does (the checks).</summary>
    public void PressNotice() => _toastAction.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    // —— Its time, only in front of someone ——

    private void InitializeNotices()
    {
        _toastTimer.Tick += (_, _) => NoticeTick();
        Activated += (_, _) => RunNoticeTime();
        SizeChanged += (_, _) => PlaceNotice(); _toast.SizeChanged += (_, _) => PlaceNotice(); _offlineBadge.SizeChanged += (_, _) => PlaceNotice();
        AddHandler(KeyDownEvent, (_, _) => NoticeTouched(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => NoticeTouched(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, (_, _) => NoticeTouched(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, (_, e) => { var at = e.GetPosition(this); if (at != _noticePointer) { _noticePointer = at; NoticeTouched(); } }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
    private Point _noticePointer;
    /// <summary>Someone is there (the mouse, a key, a controller's button): a message on screen has its time to run.</summary>
    private void NoticeTouched()
    {
        if (!_toastOn || _toastSticky || _toastTimer.IsEnabled || !NoticeInFront) return;
        _toastClock.Touched(); RunNoticeTime();
    }
    private bool NoticeInFront => IsActive || IsCheckRun;
    /// <summary>The checks: the messages wait for someone as they do outside a check, and whether the one shown has its time running.</summary>
    internal bool NoticesWait { get; set; }
    internal bool NoticeLeaving => _toastTimer.IsEnabled;
    private void RunNoticeTime() { if (_toastOn && !_toastSticky && _toastClock.Seen && NoticeInFront) _toastTimer.Start(); }
    private void NoticeTick()
    {
        // Behind another app: it waits, and the timer with it, for Mira to come back (Activated).
        if (!NoticeInFront) { _toastTimer.Stop(); return; }
        if (_toastClock.Beat(held: _toast.IsPointerOver || _toast.IsKeyboardFocusWithin)) HideNotice();
    }

    // —— Its place, at the window's top ——

    /// <summary>In the title bar's strip, or under it where it would cover « Hors connexion » (<see cref="NoticePlace"/>).</summary>
    private void PlaceNotice()
    {
        if (_toast.Bounds.Width <= 0) return;
        var badge = _offlineShown ? _offlineBadge.Margin.Left + _offlineBadge.Bounds.Width : 0;
        var top = NoticePlace.From(ClientSize.Width, _toast.Bounds.Width * CouchZoom, badge, CouchZoom);
        if (_toast.Margin.Top != top) _toast.Margin = new Thickness(12, top, 12, 0);
    }
    /// <summary>Where the message is drawn in the window, « Hors connexion » beside it (the checks).</summary>
    public Rect? NoticeBox => _toastOn && _toast.TransformToVisual(this) is { } to ? new Rect(_toast.Bounds.Size).TransformToAABB(to) : null;
    public Rect? OfflineBadgeBox => _offlineShown && _offlineBadge.TransformToVisual(this) is { } to ? new Rect(_offlineBadge.Bounds.Size).TransformToAABB(to) : null;
}
