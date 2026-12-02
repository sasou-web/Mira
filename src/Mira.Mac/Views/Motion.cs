using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// Mira's movements, with the values of Windows (Views/Motion.cs there): a page fades in while rising a few pixels
/// (260 ms, 10 px; a title's page 300 ms, 14 px), a sheet's veil fades in 260 ms while its card rises 16 px in 360 ms,
/// and goes in 140 ms. Entrances start fast and land softly (Enter), exits leave quickly (Exit). Nothing moves with
/// macOS's « Reduce motion ».
/// </summary>
public static class Motion
{
    /// <summary>Entrances: fast start, long soft landing, as Windows' ExponentialEase out (exponent 5).</summary>
    public static readonly Easing Enter = new ExponentialEaseOut();
    /// <summary>Exits: a short lift-off, gone quickly (Windows' CubicEase in).</summary>
    public static readonly Easing Exit = new CubicEaseIn();
    public const int Page = 260, Title = 300, SheetVeil = 260, SheetCard = 360, Leave = 140;

    /// <summary>Faded in from nothing while rising <paramref name="distance"/> pixels into place, once laid out.</summary>
    public static void Reveal(Control target, int ms = Page, double distance = 10)
    {
        target.Transitions = null;
        if (MacMotion.Reduced) { target.Opacity = 1; target.RenderTransform = null; return; }
        target.Opacity = 0; target.RenderTransform = TransformOperations.Parse($"translateY({distance}px)");
        target.Transitions =
        [
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Enter },
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms + 60), Easing = Enter },
        ];
        Dispatcher.UIThread.Post(() => { target.Opacity = 1; target.RenderTransform = TransformOperations.Parse("translateY(0px)"); }, DispatcherPriority.Loaded);
    }

    /// <summary>Faded out in <see cref="Leave"/> ms, then <paramref name="gone"/> (at once with « Reduce motion »).</summary>
    public static void FadeOut(Control target, Action gone)
    {
        target.IsHitTestVisible = false;
        if (MacMotion.Reduced) { gone(); return; }
        target.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(Leave), Easing = Exit }];
        target.Opacity = 0;
        DispatcherTimer.RunOnce(gone, TimeSpan.FromMilliseconds(Leave + 20));
    }
}
