using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>The card a title's page came from: its picture, its title, and the row or grid it was in.</summary>
public sealed record TitleCard(CardFace Face, Visual? Place);

/// <summary>
/// A title's page opened from its card and closed back into it, as on Windows (MainWindow.TitleOpening.cs there; times and
/// curves in Core: <see cref="TitleOpening"/>; the pictures: DetailPage.Opening.cs). The page before stays shown under it,
/// behind a black that comes with the picture, until that black is whole. « Reduce motion »: at once.
/// </summary>
public sealed partial class MainWindow
{
    private TitleOpening? _title;
    /// <summary>The page opening or closing, and the page under it.</summary>
    private DetailPage? _titlePage;
    private Page? _titleUnder;
    private int _titleTurn;
    private TaskCompletionSource? _titleLanded, _titleDone;
    private readonly Border _titleDark = new() { Background = Brushes.Black, IsHitTestVisible = false, IsVisible = false };
    /// <summary>For the self-check: the opening under way, and its frames counted.</summary>
    internal TitleOpening? TitleShown => _title;
    internal int TitleFrames { get; private set; }
    /// <summary>For the self-check: its clock moved by hand (<see cref="StepTitle"/>).</summary>
    internal bool TitleHeld { get; set; }
    internal void StepTitle(double ms)
    {
        for (; ms > 0 && _title is { } opening && _titlePage is { } page; ms -= 10) { opening.Advance(Math.Min(10, ms)); if (opening.Done) EndTitle(); else Draw(opening, page); }
    }

    private TitleCard? CardOf(MediaItem item) => Cards.TakeChosen(item) is { } face ? new(face, face.Card.GetVisualParent()) : null;
    /// <summary>Until <paramref name="page"/>'s picture is in place, what is heavy to lay out under it waits (the episodes, the similar titles).</summary>
    internal Task TitleLandedAsync(DetailPage page) => page == _titlePage && _titleLanded is { } landed ? landed.Task : Task.CompletedTask;
    /// <summary>The page gone back to asked again once the title is back in its card, which a refresh could draw anew.</summary>
    private async Task RefreshBackAsync(Page page)
    {
        if (_titleDone is { } done) await done.Task;
        if (page == Current) await RefreshPageAsync(page, say: false);
    }

    /// <summary><paramref name="page"/> (<see cref="Host"/> has made it current, <paramref name="old"/> kept shown) comes from its card, or at once with its words one after the other.</summary>
    private void OpenTitle(Page old, DetailPage page)
    {
        var turn = BeginTitle(page, old);
        _titleLanded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.IsHitTestVisible = false; page.Transitions = null; page.RenderTransform = null; page.Opacity = 0;
        // Once laid out: the rectangle goes to where its picture will be (as Cross waits for a page of the rail).
        Dispatcher.UIThread.Post(() =>
        {
            if (turn != _titleTurn) return;
            var card = page.From is { } from && ShownIn(old, from.Face) && page.HasPicture ? from.Face : null;
            page.Opacity = 1;
            if (card is null) PutAway(old);
            StartTitle(card is null ? TitleOpening.AtOnce() : TitleOpening.FromCard(), card, turn);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>« Back » on a title's page: into its card on <paramref name="previous"/>, which becomes the page shown. False: nothing moves, the page is still to change.</summary>
    private bool CloseTitle(DetailPage page, Page previous)
    {
        if (_title is { Card: true, Closing: false } opening && page == _titlePage && previous == _titleUnder)
        {
            _titleDone ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            opening.Back(); Host(previous, keepLeft: true, keepTitle: true);
            page.IsHitTestVisible = false; page.Float(page.Card!, RenderScaling); _titleDark.IsVisible = true;
            return true;
        }
        if (page.From is null || !page.HasPicture || page.PictureLeft <= 80 || !CanCross(previous)) return false;
        Host(previous, keepLeft: true);
        var turn = BeginTitle(page, previous);
        _titleDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.IsHitTestVisible = false;
        // The page before laid out again under it: where its card is now.
        Dispatcher.UIThread.Post(() =>
        {
            if (turn != _titleTurn) return;
            if (ReturnCard(previous, page) is { } card) StartTitle(TitleOpening.ToCard(), card, turn); else EndTitle();
        }, DispatcherPriority.Loaded);
        return true;
    }
    private int BeginTitle(DetailPage page, Page under)
    {
        EndTitle();
        _titlePage = page; _titleUnder = under; _titleDark.ZIndex = 1; page.ZIndex = 2; TitleFrames = 0;
        return ++_titleTurn;
    }

    /// <summary>The card the page came from, or the one that took its place (its row drawn again), if most of it shows.</summary>
    private static CardFace? ReturnCard(Page previous, DetailPage page)
    {
        if (page.From is not { } from) return null;
        var card = ShownIn(previous, from.Face) ? from.Face
            : previous.GetVisualDescendants().OfType<Button>().Where(x => ReferenceEquals(x.GetVisualParent(), from.Place)).Select(Cards.FaceOf).FirstOrDefault(x => x is not null && x.Item.Id == from.Face.Item.Id && ShownIn(previous, x));
        return card is not null && card.Art.TranslatePoint(default, previous) is { } at && card.Art.TranslatePoint(new Point(card.Art.Bounds.Width, card.Art.Bounds.Height), previous) is { } end
            && TitleOpening.Shows((at.X, at.Y, end.X - at.X, end.Y - at.Y), previous.Bounds.Width, previous.Bounds.Height) ? card : null;
    }
    private static bool ShownIn(Page page, CardFace card) => card.Art.IsEffectivelyVisible && card.Art.Bounds.Width > 0 && page.IsVisualAncestorOf(card.Art);

    private void StartTitle(TitleOpening opening, CardFace? card, int turn)
    {
        if (_titlePage is not { } page) return;
        _title = opening;
        if (card is not null) { page.Float(card, RenderScaling); _titleDark.IsVisible = true; }
        Draw(opening, page);
        System.Diagnostics.Stopwatch? clock = null; var then = 0.0;
        RequestAnimationFrame(Frame);
        // A window put away draws no frame: the page does not wait for it.
        DispatcherTimer.RunOnce(() => { if (turn == _titleTurn && !TitleHeld) EndTitle(); }, TimeSpan.FromSeconds(4));
        void Frame(TimeSpan _)
        {
            if (turn != _titleTurn) return;
            if (TitleHeld) return;
            if (UnderPlayer || Away || !_host.IsVisible) { EndTitle(); return; }
            if (clock is null) clock = System.Diagnostics.Stopwatch.StartNew();
            else { var now = clock.Elapsed.TotalMilliseconds; opening.Advance(now - then); then = now; }
            TitleFrames++;
            if (opening.Done) { EndTitle(); return; }
            Draw(opening, page);
            RequestAnimationFrame(Frame);
        }
    }
    private void Draw(TitleOpening opening, DetailPage page)
    {
        if (opening.Landed) { page.Settle(); _titleDark.IsVisible = false; _titleLanded?.TrySetResult(); }
        _titleDark.Opacity = opening.Dark;
        // Nothing of the page under shows any more: not drawn.
        if (!opening.Closing && opening.Dark >= 1 && _titleUnder is { IsVisible: true } under) { page.Card?.Away = false; PutAway(under); }
        page.ShowOpening(opening);
    }
    /// <summary>The movement over, wherever it was: the page at rest, or put away if it was closing.</summary>
    private void EndTitle()
    {
        ++_titleTurn;
        if (_titlePage is not { } page) return;
        var under = _titleUnder; var closing = _title is { Closing: true } || page != Current;
        _title = null; _titlePage = null; _titleUnder = null; _titleDark.IsVisible = false;
        page.EndOpening(); page.Opacity = 1; page.ZIndex = 0; page.IsHitTestVisible = true;
        if (under is not null) under.IsHitTestVisible = true;
        if (closing) PutAway(page); else if (under is not null) PutAway(under);
        _titleLanded?.TrySetResult(); _titleLanded = null; _titleDone?.TrySetResult(); _titleDone = null;
    }

    /// <summary>
    /// The page of <paramref name="title"/> gives its picture to the player opening on it (PlayerPage.HouseLights.cs): it goes
    /// over the player, its words and veils leaving. Null: another page, or its picture scrolled away.
    /// </summary>
    internal DetailPage? LendPage(MediaItem title, out Rect place)
    {
        EndTitle(); place = default;
        _host.IsHitTestVisible = _rail.IsHitTestVisible = false;
        if (UnderPlayer || CurrentSheet is not null || Current is not DetailPage page || !page.Holds(title) || page.LitPlace(_host) is not { } at) return null;
        place = at; _overlay.ZIndex = -1; return page;
    }
    /// <summary>The page left, as it was: under the player, or shown again.</summary>
    internal void TakeBackPage(DetailPage? page)
    {
        page?.TakeBack(); _overlay.ZIndex = 0;
        _host.IsHitTestVisible = _rail.IsHitTestVisible = true; _rail.ClearValue(OpacityProperty);
    }
    internal void DimRail(double opacity) => _rail.Opacity = opacity;
    /// <summary>The room of the pages and the player: the whole window.</summary>
    internal Size StageSize => _root.Bounds.Size;
}
