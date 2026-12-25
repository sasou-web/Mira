using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// What Mira says in its window: « La capsule » (mockup A chosen by ogsas, 2026-12-25), small and white at the top, in the
/// middle, never the big card at the bottom again. Its rules are Core's (<see cref="NoticeClock"/>, <see cref="NoticePlace"/>,
/// <see cref="Reminders"/>), the same on the Mac.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _noticeTimer = new() { Interval = NoticeClock.Every };
    private readonly NoticeClock _noticeClock = new();
    private Action? _noticeAction;
    /// <summary>The message on screen stays until closed (see <see cref="SetNotice(string, string?, Action?, bool?)"/>).</summary>
    private bool _noticeSticky;
    private void SetNotice(string message) => SetNotice(message, null, null);
    /// <summary>A failure: the same notice, under a warning in the danger colour.</summary>
    private void SetError(string message) => SetNotice(message, null, null, tone: NoticeTone.Error);
    /// <summary>Something done (a link copied): the same notice, under a check.</summary>
    private void SetDone(string message) => SetNotice(message, null, null, tone: NoticeTone.Done);
    private enum NoticeTone { Info, Done, Error }
    private NoticeTone _noticeTone;
    /// <summary>Said under a message still on screen, which keeps its button, instead of replacing it.</summary>
    private void AddNotice(string message)
    {
        // A reminder waits its turn again instead: what is said now would leave with it when a screen opens.
        if (NoticeShown && _reminders.Shown is null) ShowNotice(NoticeText.Text + "\n" + message, NoticeAction.Content as string, _noticeAction, _noticeSticky, _noticeTone);
        else SetNotice(message);
    }
    /// <summary>
    /// Messages slide in from the window's top edge, are said by screen readers, then leave on their own once there was time
    /// to read them (<see cref="NoticeClock"/>): never while the pointer or the keyboard focus is on them, nor while Mira is
    /// behind another window or nobody has touched the mouse or the keyboard since they came.
    /// <paramref name="action"/> adds a button, such as "Redémarrer" for a downloaded update: such a message stays until
    /// it is used or closed, as does one marked <paramref name="sticky"/> (an error that matters); sticky false lets a
    /// message with a button leave all the same (« Annuler »). Never for what the window already shows (a button that
    /// changed, a row that left): only a failure, what cannot be seen otherwise (the clipboard, work in the background or
    /// on another device, what Jellyfin does later), or a message with a button.
    /// </summary>
    private void SetNotice(string message, string? action, Action? onAction, bool? sticky = null, NoticeTone tone = NoticeTone.Info)
    {
        // While the video fills the window, mpv's window covers the notice (it lives in this window, the player's controls
        // in windows of their own): said on the player's line instead (the timer, a subtitle file refused, a lighter
        // picture, the group). A message with a button, or one that stays, also waits here for the way back to the library.
        if (NoticeOverVideo)
        {
            ShowPlayerStatus(message, Legibility.NoticeDuration(message).TotalSeconds);
            if (onAction is null && sticky != true) return;
        }
        // A message with a button that stays (« Réessayer ») is not lost under the next one: it waits its turn, as a reminder does.
        _parkedNotices.RemoveAll(parked => parked.Message == message);
        if (!_reminders.StepBack() && NoticeShown && _noticeSticky && _noticeAction is not null && NoticeAction.Content is string label && NoticeText.Text != message)
        {
            _parkedNotices.Add(new(NoticeText.Text, label, _noticeAction, _noticeTone));
            if (_parkedNotices.Count > 5) _parkedNotices.RemoveAt(0);
        }
        ShowNotice(message, action, onAction, sticky, tone);
    }
    /// <summary>
    /// Said by Mira on its own, with its button and no hurry (the firewall's rule, an update ready…): never over a screen
    /// that covers the library, Settings, Help or a film, nor in place of another notice. It leaves when one opens and comes back after.
    /// </summary>
    private void SetReminder(string message, string action, Action onAction) { _reminders.Add(new(message, action, onAction)); ShowReminder(); }
    private readonly Reminders _reminders = new();
    /// <summary>Called again whenever something that hides the library comes or goes (<see cref="WatchReminders"/>).</summary>
    private void ShowReminder()
    {
        var free = RemindersFree;
        if (!free && _reminders.StepBack()) { HideNotice(); return; }
        if (_reminders.Next(free && !NoticeShown) is { } next) ShowNotice(next.Text, next.Action, next.Act, true, NoticeTone.Info);
    }
    // The sign-in form is a page one may stay on: an update ready is still said there.
    private bool RemindersFree => !Covers.Any(x => x != LoginOverlay && x.Visibility == Visibility.Visible) && GuideOverlay.Visibility != Visibility.Visible && SettingsOverlay.Visibility != Visibility.Visible
        && (PlayerShell.Visibility != Visibility.Visible || _miniPlayer);
    private void WatchReminders() { foreach (var over in (FrameworkElement[])[.. Covers, GuideOverlay, SettingsOverlay, PlayerShell]) over.IsVisibleChanged += (_, _) => ShowReminder(); }
    private readonly List<ParkedNotice> _parkedNotices = [];
    /// <summary>A playback fills the window: neither the mini player, nor the small window, nor loading the player.</summary>
    private bool NoticeOverVideo => _playing && !_miniPlayer && _pip is null && PlayerShell.Visibility == Visibility.Visible;
    private sealed record ParkedNotice(string Message, string Action, Action OnAction, NoticeTone Tone);
    private void ShowNotice(string message, string? action, Action? onAction, bool? sticky, NoticeTone tone)
    {
        _noticeAction = onAction; NoticeAction.Content = action;
        ShowNoticeTone(_noticeTone = tone);
        NoticeAction.Visibility = onAction is null ? Visibility.Collapsed : Visibility.Visible;
        // Shown before its text changes, so that a screen reader finds it there.
        if (Notice.Visibility != Visibility.Visible || !Notice.IsHitTestVisible) Motion.Reveal(Notice, Motion.Normal, -Motion.Rise);
        NoticeText.Text = message;
        _noticeSticky = sticky ?? onAction is not null;
        _noticeTimer.Stop();
        if (!_noticeSticky) { _noticeClock.Start(message, seen: ValidationRun && !NoticesWait || NoticeOverVideo); RunNoticeTime(); }
        Accessible.Say(NoticeText);
    }
    /// <summary>A message with a button that no longer holds (what it offered happened another way): gone from the screen, and from under the next one.</summary>
    private void WithdrawNotice(string message)
    {
        _reminders.Withdraw(message);
        _parkedNotices.RemoveAll(parked => parked.Message == message);
        if (NoticeShown && NoticeText.Text == message) HideNotice();
    }
    /// <param name="transientOnly">Leaves a message that stays until closed (an update ready, an error with « Réessayer »).</param>
    private void HideNotice(bool transientOnly = false)
    {
        if (transientOnly && _noticeSticky) return;
        _reminders.Close();
        if (_parkedNotices.Count > 0)
        {
            // The message that was waiting under this one comes back, with its button.
            var next = _parkedNotices[^1]; _parkedNotices.RemoveAt(_parkedNotices.Count - 1);
            ShowNotice(next.Message, next.Action, next.OnAction, true, next.Tone);
            return;
        }
        if (_reminders.Next(RemindersFree) is { } reminder) { ShowNotice(reminder.Text, reminder.Action, reminder.Act, true, NoticeTone.Info); return; }
        _noticeTimer.Stop(); _noticeSticky = false;
        if (Notice.Visibility != Visibility.Visible) return;
        if (Notice.RenderTransform is TranslateTransform move) Motion.Animate(move, TranslateTransform.YProperty, -Motion.Rise, Motion.Normal, ease: Motion.Exit);
        _ = Motion.HideAsync(Notice, Motion.Normal);
    }
    private void NoticeAction_Click(object sender, RoutedEventArgs e) { var action = _noticeAction; HideNotice(); action?.Invoke(); }
    private void DismissNotice_Click(object sender, RoutedEventArgs e) => HideNotice();
    private void ShowNoticeTone(NoticeTone tone)
    {
        NoticeIcon.Kind = tone switch { NoticeTone.Done => "check", NoticeTone.Error => "warning", _ => "info" };
        NoticeShape.Background = Palette.Get(tone == NoticeTone.Error ? "Danger" : "Accent");
    }

    // —— Its time, only in front of someone ——

    private void InitializeNotices()
    {
        _noticeTimer.Tick += (_, _) => NoticeTick();
        Activated += (_, _) => RunNoticeTime();
        SizeChanged += (_, _) => PlaceNotice(); OfflineBadge.SizeChanged += (_, _) => PlaceNotice(); OfflineBadge.IsVisibleChanged += (_, _) => PlaceNotice();
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler((_, _) => NoticeTouched()), handledEventsToo: true);
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => NoticeTouched()), handledEventsToo: true);
        AddHandler(PreviewMouseWheelEvent, new MouseWheelEventHandler((_, _) => NoticeTouched()), handledEventsToo: true);
        // WPF also says the mouse moved when the page changes under a still pointer.
        AddHandler(PreviewMouseMoveEvent, new MouseEventHandler((_, e) => { var at = e.GetPosition(this); if (at != _noticePointer) { _noticePointer = at; NoticeTouched(); } }), handledEventsToo: true);
    }
    private Point _noticePointer;
    /// <summary>Someone is there (the mouse, a key, a controller's button): a message on screen has its time to run.</summary>
    private void NoticeTouched()
    {
        if (_noticeSticky || _noticeTimer.IsEnabled || Notice.Visibility != Visibility.Visible || !NoticeInFront) return;
        _noticeClock.Touched(); RunNoticeTime();
    }
    /// <summary>In sight, or already said on the player's line: its time may run.</summary>
    private bool NoticeInFront => IsActive || NoticeOverVideo || ValidationRun;
    /// <summary>The checks: the messages wait for someone as they do outside a check.</summary>
    private bool NoticesWait { get; set; }
    private void RunNoticeTime() { if (NoticeShown && !_noticeSticky && _noticeClock.Seen && NoticeInFront) _noticeTimer.Start(); }
    private void NoticeTick()
    {
        // Behind another window: it waits, and the timer with it, for Mira to come back (Activated).
        if (!NoticeInFront) { _noticeTimer.Stop(); return; }
        if (_noticeClock.Beat(held: Notice.IsMouseOver || Notice.IsKeyboardFocusWithin)) HideNotice();
    }

    // —— Its place, at the window's top ——

    private void Notice_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceNotice();
    /// <summary>In the title bar's strip, or under it where it would cover « Hors connexion » (<see cref="NoticePlace"/>).</summary>
    private void PlaceNotice()
    {
        if (Notice.ActualWidth <= 0 || Content is not FrameworkElement { ActualWidth: > 0 } root) return;
        var badge = _offlineShown && OfflineBadge.IsVisible ? OfflineBadge.Margin.Left + OfflineBadge.ActualWidth : 0;
        var top = NoticePlace.From(root.ActualWidth, Notice.ActualWidth * _zoom, badge, _zoom);
        if (Notice.Margin.Top != top) Notice.Margin = Notice.Margin with { Top = top };
    }
}
