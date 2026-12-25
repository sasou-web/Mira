using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mira.Desktop.Views;

public static class Motion
{
    private static readonly DependencyProperty VisibilityVersionProperty = DependencyProperty.RegisterAttached("VisibilityVersion", typeof(int), typeof(Motion), new PropertyMetadata(0));
    /// <summary>
    /// Mira's « Réduire les animations », or Windows' « Effets d'animation » turned off (Accessibility, Visual effects),
    /// read as it is now. Setting it sets Mira's own choice.
    /// </summary>
    public static bool Reduced { get => Chosen || FollowsWindows && !SystemParameters.ClientAreaAnimation; set => Chosen = value; }
    /// <summary>Mira's « Réduire les animations ».</summary>
    public static bool Chosen { get; set; }
    /// <summary>False for validation runs, whose captures and motion checks must not depend on the PC they run on.</summary>
    public static bool FollowsWindows { get; set; } = true;
    /// <summary>Mira's four durations, the same names on the Mac (`Views/Motion.cs`) and the iPhone (`Design/Motion.swift`): a press or a small change; a fade, an element that appears; a page, a sheet; the banner and the opening.</summary>
    public const int Quick = 140, Normal = 200, Slow = 300, Banner = 400;
    /// <summary>How far an element rises as it comes in, unless it says otherwise.</summary>
    public const double Rise = 12;
    public static readonly QuadraticEase Ease = new() { EasingMode = EasingMode.EaseInOut };
    /// <summary>Fast start, soft landing: used for pointer feedback so it reacts immediately without snapping.</summary>
    public static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    /// <summary>Gentler landing for pointer feedback: a cubic curve covers most of a short hover in its
    /// first frames and then crawls, which reads as a jump followed by a second, slower movement.</summary>
    public static readonly QuadraticEase Soft = new() { EasingMode = EasingMode.EaseOut };
    /// <summary>Entrances: fast start, long soft landing, so a page answers at once and settles without a visible stop.</summary>
    public static readonly ExponentialEase Enter = new() { EasingMode = EasingMode.EaseOut, Exponent = 5 };
    /// <summary>Exits: a short lift-off, gone quickly, so the next page is not kept waiting.</summary>
    public static readonly CubicEase Exit = new() { EasingMode = EasingMode.EaseIn };
    static Motion() { Ease.Freeze(); EaseOut.Freeze(); Soft.Freeze(); Enter.Freeze(); Exit.Freeze(); }
    public static void Animate(Animatable target, DependencyProperty property, double value, int ms = Normal, double? from = null, IEasingFunction? ease = null)
    {
        var animation = new DoubleAnimation { To = value, From = from, Duration = TimeSpan.FromMilliseconds(Reduced ? 0 : ms), EasingFunction = ease ?? Ease };
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }
    public static void Fade(UIElement target, double value, int ms = Normal, double? from = null, IEasingFunction? ease = null)
    {
        target.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation { To = value, From = from, Duration = TimeSpan.FromMilliseconds(Reduced ? 0 : ms), EasingFunction = ease ?? Ease }, HandoffBehavior.SnapshotAndReplace);
    }
    /// <summary>
    /// A picture that has just come: it fades in where it is looked at, and is simply there on a page left meanwhile or not
    /// shown yet (a hundred fades behind another page took its frames).
    /// </summary>
    public static void Arrive(UIElement picture)
    {
        if (picture.IsVisible) { Fade(picture, 1, Normal, 0, Soft); return; }
        picture.BeginAnimation(UIElement.OpacityProperty, null); picture.Opacity = 1;
    }
    /// <param name="delay">Stagger in milliseconds: the element stays hidden, then rises in. Lets a grid
    /// appear as a short cascade instead of every card popping at once.</param>
    public static void Reveal(FrameworkElement target, int ms = Slow, double distance = Rise, int delay = 0)
    {
        var version = (int)target.GetValue(VisibilityVersionProperty) + 1; target.SetValue(VisibilityVersionProperty, version);
        target.Visibility = Visibility.Visible; target.IsHitTestVisible = true;
        Picture(target, version, delay + ms + 60);
        var move = target.RenderTransform as TranslateTransform ?? new TranslateTransform(); target.RenderTransform = move;
        if (!Reduced && distance != 0) HoldRing(target, delay + ms + 60);
        if (Reduced || delay <= 0) { Animate(move, TranslateTransform.YProperty, 0, ms + 60, Reduced ? 0 : distance, Enter); Fade(target, 1, ms, Reduced ? 1 : 0, Enter); return; }
        move.BeginAnimation(TranslateTransform.YProperty, Delayed(distance, 0, delay, ms), HandoffBehavior.SnapshotAndReplace);
        target.BeginAnimation(UIElement.OpacityProperty, Delayed(0, 1, delay, ms), HandoffBehavior.SnapshotAndReplace);
    }
    /// <summary>
    /// The keyboard's ring kept on its button while <paramref name="target"/> rises: WPF places it only when the page is laid
    /// out, and a move is not, so it stayed as low as the first frame until something else changed (« What's new », the
    /// welcome: a second on the Dell, 2026-12-22).
    /// </summary>
    private static void HoldRing(FrameworkElement target, int ms)
    {
        var until = Environment.TickCount64 + ms + 50;
        CompositionTarget.Rendering += Frame;
        void Frame(object? sender, EventArgs e)
        {
            if (Environment.TickCount64 > until || !target.IsVisible) CompositionTarget.Rendering -= Frame;
            if (Accessible.GetFocusRingShown(target) && target.IsKeyboardFocusWithin && Keyboard.FocusedElement is Visual focused) AdornerLayer.GetAdornerLayer(focused)?.Update();
        }
    }
    private static DoubleAnimationUsingKeyFrames Delayed(double from, double to, int delay, int ms)
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(delay + ms) };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + ms)), EaseOut));
        return animation;
    }
    /// <summary>Slow breathing opacity for loading placeholders; stops (and settles) with <paramref name="active"/> false.</summary>
    /// <param name="delay">Still until then: a page coming in stays one picture (<see cref="PageProperty"/>).</param>
    public static void Pulse(UIElement target, bool active, int delay = 0)
    {
        if (!active || Reduced) { target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = 1; return; }
        target.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, .55, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Ease, BeginTime = TimeSpan.FromMilliseconds(delay) });
    }
    /// <summary>Shown at once, without a transition (Réglages turned over to Aide, the same window): any other transition of it stops.</summary>
    public static void Show(FrameworkElement target)
    {
        target.SetValue(VisibilityVersionProperty, (int)target.GetValue(VisibilityVersionProperty) + 1);
        target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = 1;
        if (target.RenderTransform is TranslateTransform move) { move.BeginAnimation(TranslateTransform.YProperty, null); move.Y = 0; }
        target.ClearValue(UIElement.CacheModeProperty);
        target.Visibility = Visibility.Visible; target.IsHitTestVisible = true;
    }
    /// <summary>Gone at once (<see cref="Show"/>'s other half).</summary>
    public static void Hide(FrameworkElement target)
    {
        target.SetValue(VisibilityVersionProperty, (int)target.GetValue(VisibilityVersionProperty) + 1);
        target.IsHitTestVisible = false; target.Visibility = Visibility.Collapsed;
        // The picture of a transition it cuts short, which nothing else would let go.
        if (GetPage(target)) target.ClearValue(UIElement.CacheModeProperty);
    }
    /// <summary>
    /// Once WPF has laid out and drawn what just changed: a refresh held back (the render thread busy drawing it holds
    /// the next ones, often from the third) then one at the usual pace, or <paramref name="frames"/> refreshes at the
    /// usual pace in a row, 0.6 s at most; told by the clock on the wall (RenderingTime does not see a refresh held
    /// back: two refreshes came 16 ms apart before the 130 ms one on the Dell, and the fade began before it). A transition
    /// started at once on something heavy to lay out or draw (Réglages filled and measured, the library drawn again
    /// under a title's page) had its clock run through that frame and showed nearly all of its change in the next one
    /// (interface audit, 2026-11-14: 88 to 100 % in one frame, then 2 frames for 170 ms on the Dell with two refreshes
    /// alone); started after it, it shows each step.
    /// </summary>
    public static async Task DrawnAsync(int frames = 4)
    {
        var drawn = new TaskCompletionSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = TimeSpan.MinValue; var then = 0.0; var steady = 0; var held = false;
        void Tick(object? sender, EventArgs e)
        {
            // WPF may raise it more than once for one frame.
            if (e is RenderingEventArgs { RenderingTime: var at }) { if (at == last) return; last = at; }
            var now = clock.Elapsed.TotalMilliseconds; var gap = now - then; then = now;
            if (gap >= 80) { held = true; steady = 0; return; }
            if (!held && ++steady < frames) return;
            CompositionTarget.Rendering -= Tick; drawn.TrySetResult();
        }
        CompositionTarget.Rendering += Tick;
        try { await Task.WhenAny(drawn.Task, Task.Delay(600)); }
        finally { CompositionTarget.Rendering -= Tick; }
    }
    public static async void RevealDrawn(FrameworkElement target, int ms, double distance, Action? started = null)
    {
        if (Reduced) { Reveal(target, ms, distance); started?.Invoke(); return; }
        var version = (int)target.GetValue(VisibilityVersionProperty) + 1; target.SetValue(VisibilityVersionProperty, version);
        target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = 0;
        target.Visibility = Visibility.Visible; target.IsHitTestVisible = true;
        await DrawnAsync();
        // Shown at once or hidden meanwhile: that wins.
        if (version != (int)target.GetValue(VisibilityVersionProperty)) return;
        Reveal(target, ms, distance); started?.Invoke();
    }
    /// <summary>
    /// <see cref="HideAsync"/> once what it uncovers is drawn: <paramref name="uncover"/> shows it under the page, still
    /// opaque, and the page fades only after (<see cref="DrawnAsync"/>).
    /// </summary>
    public static async Task HideDrawnAsync(FrameworkElement target, int ms, Action uncover)
    {
        if (target.Visibility != Visibility.Visible) return;
        if (Reduced) { uncover(); await HideAsync(target, ms); return; }
        var version = (int)target.GetValue(VisibilityVersionProperty) + 1; target.SetValue(VisibilityVersionProperty, version);
        target.IsHitTestVisible = false;
        // Its picture made meanwhile too (a page fades as one picture), and already a hair see-through: WPF's first frame
        // of a see-through page is heavy too (its layer made), 80 to 120 ms on the Dell, and it ate the fade begun
        // before it (interface audit, 2026-11-14). Both now fall in the wait, before the fade's clock starts.
        if (GetPage(target)) target.CacheMode = RenderCache.Picture;
        target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = .999;
        uncover();
        await DrawnAsync();
        if (version != (int)target.GetValue(VisibilityVersionProperty)) return;
        await HideAsync(target, ms);
    }
    public static async Task HideAsync(FrameworkElement target, int ms = Quick)
    {
        if (target.Visibility != Visibility.Visible) return;
        var version = (int)target.GetValue(VisibilityVersionProperty) + 1; target.SetValue(VisibilityVersionProperty, version);
        target.IsHitTestVisible = false; Picture(target, version, ms); Fade(target, 0, ms, ease: Exit);
        if (!Reduced) await Task.Delay(ms);
        // Only the latest transition may finish when navigation changes rapidly.
        if (version == (int)target.GetValue(VisibilityVersionProperty)) target.Visibility = Visibility.Collapsed;
    }
    /// <summary>
    /// A whole page of the window, opaque (<see cref="Reveal"/> and <see cref="HideAsync"/> move and fade it): while
    /// it comes or goes, WPF keeps it as one picture (<see cref="RenderCache.Picture"/>) that it moves and fades at each
    /// refresh. Otherwise it draws all of the page again at each refresh into a layer it then fades: on a 4K screen at
    /// 240 Hz, one image in three. Its content must not move by itself meanwhile (the picture would be drawn again).
    /// </summary>
    public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached("Page", typeof(bool), typeof(Motion), new PropertyMetadata(false));
    public static bool GetPage(DependencyObject value) => (bool)value.GetValue(PageProperty);
    public static void SetPage(DependencyObject value, bool enabled) => value.SetValue(PageProperty, enabled);
    /// <summary>A page kept as a picture for the <paramref name="ms"/> of its transition, then drawn as usual again (its own scroll would draw all the picture again at each frame).</summary>
    private static void Picture(FrameworkElement target, int version, int ms)
    {
        if (Reduced || !GetPage(target)) return;
        target.CacheMode = RenderCache.Picture;
        _ = LetGoAsync();
        async Task LetGoAsync()
        {
            await Task.Delay(ms + 60);
            // A newer transition of the page keeps it until its own end.
            if (version == (int)target.GetValue(VisibilityVersionProperty)) target.ClearValue(UIElement.CacheModeProperty);
        }
    }
    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached("Interactive", typeof(bool), typeof(Motion), new PropertyMetadata(false, InteractiveChanged));
    public static bool GetInteractive(DependencyObject value) => (bool)value.GetValue(InteractiveProperty);
    public static void SetInteractive(DependencyObject value, bool enabled) => value.SetValue(InteractiveProperty, enabled);
    /// <summary>Corner radius of the default button template (and of its hover wash).</summary>
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Motion), new FrameworkPropertyMetadata(new CornerRadius(10)));
    public static CornerRadius GetRadius(DependencyObject value) => (CornerRadius)value.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject value, CornerRadius radius) => value.SetValue(RadiusProperty, radius);
    public const double HoverWash = .11, PressWash = .19;
    /// <summary>Lit as pressed while what it opened is open (a menu under it), whatever the pointer does meanwhile.</summary>
    public static readonly DependencyProperty HeldProperty = DependencyProperty.RegisterAttached("Held", typeof(bool), typeof(Motion), new PropertyMetadata(false, (sender, e) =>
    {
        if (sender is Button button) Wash(button, e.NewValue is true ? PressWash : button.IsMouseOver && GetInteractive(button) ? HoverWash : 0);
    }));
    public static bool GetHeld(DependencyObject value) => (bool)value.GetValue(HeldProperty);
    public static void SetHeld(DependencyObject value, bool held) => value.SetValue(HeldProperty, held);
    /// <summary>Its pointer handlers in place: added once, whatever turns <see cref="InteractiveProperty"/> on and off.</summary>
    private static readonly DependencyProperty WiredProperty = DependencyProperty.RegisterAttached("Wired", typeof(bool), typeof(Motion), new PropertyMetadata(false));
    /// <summary>
    /// The default template's wash, set at once: buttons stay still, no fade, no scale (ogsas, 2026-11-12: an animated
    /// hover looked neither smooth nor good). Pressed is a little darker than hovered.
    /// </summary>
    /// <remarks>
    /// Read at each event, not only when it is set: the default style sets it true as soon as a button gets its style, so a
    /// button turned off afterwards (<c>SetInteractive(button, false)</c> after <c>Style = …</c>, the carousel's bars) kept
    /// the handlers and showed the wash anyway (0.9.7).
    /// </remarks>
    private static void InteractiveChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not Button button || button is MediaCard) return;
        if (e.NewValue is not true) { if ((bool)button.GetValue(WiredProperty)) Wash(button, 0); return; }
        if ((bool)button.GetValue(WiredProperty)) return;
        button.SetValue(WiredProperty, true);
        // Lit by the pointer: only then is there something to put out when the button goes.
        var lifted = false;
        void To(double wash)
        {
            if (GetHeld(button)) { lifted = true; return; }
            if (!GetInteractive(button)) wash = 0;
            if (!lifted && wash == 0) return;
            lifted = wash > 0;
            Wash(button, wash);
        }
        button.MouseEnter += (_, _) => To(HoverWash);
        button.MouseLeave += (_, _) => To(0);
        button.PreviewMouseLeftButtonDown += (_, _) => To(PressWash);
        button.PreviewMouseLeftButtonUp += (_, _) => To(button.IsMouseOver ? HoverWash : 0);
        // A button hidden or disabled under the pointer must not keep its highlight.
        button.IsVisibleChanged += (_, _) => { if (!button.IsVisible) To(0); };
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled) To(0); };
    }
    internal static void Wash(Button button, double wash)
    {
        button.ApplyTemplate();
        if (button.Template?.FindName("Hover", button) is UIElement layer) { layer.BeginAnimation(UIElement.OpacityProperty, null); layer.Opacity = wash; }
    }

    /// <summary>Changes a glyph at once: a state change on a button does not animate.</summary>
    public static void Swap(Icon icon, string kind) => icon.Kind = kind;
    public static readonly DependencyProperty SwitchProperty = DependencyProperty.RegisterAttached("Switch", typeof(bool), typeof(Motion), new PropertyMetadata(false, SwitchChanged));
    public static bool GetSwitch(DependencyObject value) => (bool)value.GetValue(SwitchProperty);
    public static void SetSwitch(DependencyObject value, bool enabled) => value.SetValue(SwitchProperty, enabled);
    private static void SwitchChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not CheckBox check || e.NewValue is not true) return;
        void Update(bool animate)
        {
            check.ApplyTemplate();
            if (check.Template.FindName("Track", check) is not Squircle track || check.Template.FindName("Dot", check) is not System.Windows.Shapes.Ellipse dot) return;
            var enabled = check.IsChecked == true;
            var move = dot.RenderTransform as TranslateTransform ?? new TranslateTransform(); dot.RenderTransform = move;
            var color = (Palette.Get(enabled ? "Accent" : "SwitchTrack") as SolidColorBrush)?.Color ?? (enabled ? Colors.WhiteSmoke : Color.FromRgb(102, 102, 102));
            var brush = new SolidColorBrush((track.Background as SolidColorBrush)?.Color ?? color); track.Background = brush;
            dot.Fill = Palette.Get(enabled ? "OnAccent" : "Text");
            if (animate && !Reduced)
            {
                Animate(move, TranslateTransform.XProperty, enabled ? 17 : 0, 190);
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, TimeSpan.FromMilliseconds(190)));
            }
            else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = enabled ? 17 : 0; brush.Color = color; }
        }
        check.Loaded += (_, _) => Update(false);
        check.IsVisibleChanged += (_, _) => { if (check.IsVisible) check.Dispatcher.InvokeAsync(() => Update(false), System.Windows.Threading.DispatcherPriority.Loaded); };
        check.Dispatcher.InvokeAsync(() => Update(false), System.Windows.Threading.DispatcherPriority.Loaded);
        check.Checked += (_, _) => { if (check.IsLoaded) Update(true); };
        check.Unchecked += (_, _) => { if (check.IsLoaded) Update(true); };
    }
}
