using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The grid goes on by itself: the next page of titles is asked for as its end comes within a screen of the window,
/// with placeholder cards while it comes and « Réessayer » if Jellyfin does not answer. A page that brings nothing new
/// (the library changed under the offsets) stops it until the list is asked for again, rather than asking in a loop.
/// The grid holds the cards of the rows near the screen only (<see cref="RealizeGrid"/>): a page that comes makes it
/// longer, its cards are made as they come near the screen.
/// </summary>
public partial class MainWindow
{
    private bool _loadingMore, _moreFailed, _moreExhausted, _moreScheduled, _listRefreshing;

    /// <summary>The grid has more titles on Jellyfin than on screen, and nothing else is being asked for it.</summary>
    private bool GridHasMore => !_demo && _catalog.View != "offline" && !_catalog.Loading && PosterCards.Visibility == Visibility.Visible
        && _catalog.Items.Count > 0 && _catalog.HasMore;

    /// <summary>What sits under the grid: placeholders while the next page comes, the retry after a failure, else nothing.</summary>
    private void UpdateGridMore()
    {
        var more = GridHasMore;
        ShowMoreSkeleton(more && _loadingMore);
        MoreError.Visibility = more && _moreFailed && !_loadingMore ? Visibility.Visible : Visibility.Collapsed;
        ScheduleMoreCheck();
    }

    /// <summary>After layout: the grid may now be short of the window's bottom (a first page on a tall screen, a resize).</summary>
    private void ScheduleMoreCheck()
    {
        if (_moreScheduled) return; _moreScheduled = true;
        Dispatcher.BeginInvoke(() => { _moreScheduled = false; LoadMoreIfNear(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void LoadMoreIfNear()
    {
        if (_listRefreshing || _loadingMore || _moreFailed || _moreExhausted || !GridHasMore || !PosterCards.IsVisible || LibraryScroll.ActualHeight <= 0) return;
        if (!PosterCards.IsDescendantOf(LibraryScroll)) return;
        var bottom = PosterCards.TransformToAncestor(LibraryScroll).Transform(new Point(0, PosterCards.ActualHeight)).Y;
        // Within a screen below the window: the next page is there before the reader reaches the end.
        if (bottom > LibraryScroll.ActualHeight * 2) return;
        _ = LoadMoreAsync();
    }

    private async Task LoadMoreAsync()
    {
        // Titles Jellyfin sent, not cards shown: a page whose titles all went into a collection's card is not the end.
        var before = _catalog.Fetched;
        _loadingMore = true; _moreFailed = false; UpdateGridMore();
        var failed = await RefreshAsync(more: true);
        // Another list was asked for meanwhile: it set its own state.
        if (!_loadingMore) return;
        _loadingMore = false; _moreFailed = failed;
        if (!failed && _catalog.Fetched == before) _moreExhausted = true;
        UpdateGridMore();
    }

    /// <summary>A new list (another page, filter, search, account): the grid may go on again.</summary>
    private void ResetGridMore() { _loadingMore = false; _moreFailed = false; _moreExhausted = false; }

    private void MoreRetry_Click(object sender, RoutedEventArgs e) { _moreFailed = false; _moreExhausted = false; _ = LoadMoreAsync(); }

    /// <summary>The titles the grid shows (<see cref="Catalog.Items"/> as last drawn), whether found by a search, and the cards' place at their last turn.</summary>
    private List<MediaItem> _gridItems = [];
    private bool _gridFound;
    private (int First, int End, int Count) _gridRange = (-1, -1, -1);
    /// <summary>
    /// How far above and below the screen the grid keeps its cards: a screen each way, as far as the posters' images are
    /// asked for (<see cref="LoadVisibleArtwork"/>). A row comes some forty frames before it shows at the wheel's pace.
    /// </summary>
    private double GridMargin => LibraryScroll.ActualHeight;

    /// <summary>
    /// The grid shows <paramref name="items"/>: its height for all of them at once, the cards of the rows near the screen
    /// (or near <paramref name="at"/>, where a page found again goes back to) made or kept, the others put away.
    /// </summary>
    private void ShowGridItems(List<MediaItem> items, bool found, double? at = null)
    {
        _gridItems = items; _gridFound = found; PosterCards.Count = items.Count;
        RealizeGrid(at, force: true);
    }

    /// <summary>
    /// The grid's cards for the rows on screen and within <see cref="GridMargin"/> of it (<see cref="GridWindow"/>): those
    /// already there kept (a title whose card shows the same, wherever it moved in the list), the missing ones made or taken
    /// back from <see cref="_cardShelf"/>, the others put on it. The card holding the keyboard's focus stays wherever the
    /// list goes, so that the focus is never lost. At each scroll (<see cref="Library_Scrolled"/>): nothing to do while the
    /// list stays among the same rows.
    /// </summary>
    /// <param name="at">The list about to be at this offset (a page found again, <see cref="ScrollBack"/>), not where it is.</param>
    /// <param name="force">The titles changed (another list, a title watched): each card looked at again.</param>
    private void RealizeGrid(double? at = null, bool force = false)
    {
        var items = _gridItems;
        var range = GridRange(items.Count, at);
        if (!force && (range.First, range.End, items.Count) == _gridRange) return;
        _gridRange = (range.First, range.End, items.Count);
        using var timed = FrameProbe.Time("RealizeGrid");
        var children = PosterCards.Children;
        var existing = new Dictionary<string, MediaCard>(children.Count);
        MediaCard? focused = null;
        foreach (var known in children.OfType<MediaCard>())
        {
            existing.TryAdd(known.RenderKey, known);
            if (known.IsKeyboardFocusWithin) focused = known;
        }
        // The focused card's title, if it is still in the list as it was: kept with the rows, out of them if it must.
        var kept = -1;
        if (focused is not null)
        {
            var index = PosterGrid.GetIndex(focused);
            if (index >= 0 && index < items.Count && MediaCard.Key(items[index], _settings) == focused.RenderKey) kept = index;
            else kept = items.FindIndex(x => x.Id == focused.Item.Id && MediaCard.Key(x, _settings) == focused.RenderKey);
            // Changed (marked watched, a favourite): its new card, made in its place, takes the focus over below (W1-4).
            if (kept < 0) kept = items.FindIndex(x => x.Id == focused.Item.Id);
        }
        var wanted = new List<MediaCard>(range.End - range.First + 1); var made = 0;
        var put = 0; var left = false;
        void Want(int index)
        {
            var item = items[index]; var key = MediaCard.Key(item, _settings);
            if (!existing.Remove(key, out var card))
            {
                if (Trial.Spread && !force && put >= 2) { left = true; return; }
                card = CardFor(item, key, false, _gridFound, index, ref made); put++;
            }
            PosterGrid.SetIndex(card, index); wanted.Add(card);
        }
        if (kept >= 0 && kept < range.First) Want(kept);
        for (var i = range.First; i < range.End; i++) Want(i);
        if (kept >= range.End) Want(kept);
        // Those no longer near the screen: put away with what they show, to come back as they are.
        foreach (var gone in existing.Values) { children.Remove(gone); _cardShelf.Put(gone); }
        // In the titles' order (Tab, the arrows, screen readers): the cards kept are in it already; new ones go in their place.
        for (var k = 0; k < wanted.Count; k++)
        {
            var card = wanted[k];
            if (k < children.Count && ReferenceEquals(children[k], card)) continue;
            var was = children.IndexOf(card);
            if (was >= 0) children.RemoveAt(was);
            children.Insert(k, card);
        }
        while (children.Count > wanted.Count) children.RemoveAt(children.Count - 1);
        FocusAgain(focused, wanted);
        FrameEvents.Cards += put;
        if (left) { _gridRange = (-1, -1, -1); Dispatcher.BeginInvoke(() => RealizeGrid(), System.Windows.Threading.DispatcherPriority.Loaded); }
        GridCardsMade += made; GridCardsMost = Math.Max(GridCardsMost, children.Count);
        if (made > 0) FrameProbe.Mark($"{made} new card{(made > 1 ? "s" : "")} in {PosterCards.Name}");
        RefreshHover(); ScheduleVisibleArtwork();
    }

    /// <summary>
    /// The card that had the keyboard's focus, made anew because what it shows changed (« Mark as watched » from its menu,
    /// Shift+F10): its new card takes the focus, or Tab and the arrows started again from the top of the window (W1-4).
    /// In « Continuer à regarder », an episode marked watched gives way to the next one, often at the row's end: the
    /// focus follows its series there, else the card now in its place (<paramref name="at"/>; the Dell, 2026-12-18).
    /// </summary>
    private static void FocusAgain(MediaCard? focused, IEnumerable<MediaCard> cards, int at = -1)
    {
        if (focused is null || VisualTreeHelper.GetParent(focused) is not null) return;
        var list = cards.ToList();
        var again = list.FirstOrDefault(x => x.Item.Id == focused.Item.Id)
            ?? (focused.Item.SeriesId is { Length: > 0 } series ? list.FirstOrDefault(x => x.Item.SeriesId == series || x.Item.Id == series) : null)
            ?? (at >= 0 && list.Count > 0 ? list[Math.Min(at, list.Count - 1)] : null);
        if (again is not null) Keyboard.Focus(again);
    }
    /// <summary>The cards the grid needs for <paramref name="count"/> titles, from where it lies in the list (<see cref="GridWindow.Range"/>).</summary>
    private (int First, int End) GridRange(int count, double? at)
    {
        var (columns, pitch, viewport) = (PosterCards.Columns, PosterCards.Pitch, LibraryScroll.ActualHeight);
        // Not laid out yet (a list drawn before its page shows): the first cards, enough for a screen; corrected once it is.
        if (!PosterCards.IsVisible || !PosterCards.IsDescendantOf(LibraryScroll) || columns <= 0) return GridWindow.Range(count, 0, 0, 0, viewport, 0);
        var top = -PosterCards.TransformToAncestor(LibraryScroll).Transform(new Point()).Y;
        if (at is { } offset) top += Math.Max(0, offset) - LibraryScroll.VerticalOffset;
        return GridWindow.Range(count, columns, pitch, top, viewport, GridMargin);
    }

    /// <summary>The grid's columns or card width changed (a resize, the density): its rows are elsewhere, once it is laid out.</summary>
    private void GridShapeChanged() => Dispatcher.BeginInvoke(() => RealizeGrid(), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>The cards made in the grid since Mira started, and the most it held at once (--smooth-check reads them).</summary>
    internal static int GridCardsMade;
    internal int GridCardsMost;

    /// <summary>One row of placeholders shaped like the grid's cards, under its last row.</summary>
    private void ShowMoreSkeleton(bool visible)
    {
        if (!visible) { if (MoreSkeleton.Visibility == Visibility.Visible) { Motion.Pulse(MoreSkeleton, false); MoreSkeleton.Visibility = Visibility.Collapsed; } return; }
        if (MoreSkeleton.Visibility == Visibility.Visible) return;
        var (columns, width) = PosterLayout(PosterCards.ActualWidth < 200 ? Math.Max(600, LibraryRows.ActualWidth) : PosterCards.ActualWidth);
        MoreSkeleton.Children.Clear();
        for (var i = 0; i < columns; i++) MoreSkeleton.Children.Add(SkeletonCard(width));
        MoreSkeleton.Visibility = Visibility.Visible; Motion.Pulse(MoreSkeleton, true);
    }
}
