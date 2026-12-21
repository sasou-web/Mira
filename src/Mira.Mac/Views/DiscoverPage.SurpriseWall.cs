using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// « Surprise me »'s draw, as on Windows (MainWindow.SurpriseWall.cs; decision of 2026-12-21, mock-up C « Le mur »; values,
// seats and clock in Core: SurpriseWall, SurpriseRun): the titles of the draw on a wall of posters that go out in waves,
// then one by one; the last one's picture opens from its place to the whole window while its poster flies to « Earlier
// draws ». « Another one » closes the title back into the next wall. Only opacities, transforms and one clip move.
public sealed partial class DiscoverPage
{
    /// <summary>Under the wall: 40 of air, « Picking one for you… », among how many; on its sides, inside the page's edges.</summary>
    private const double SurpriseWordsHeight = 118, SurpriseWallAir = 40, SurpriseWallInset = 29, SurpriseBottom = 40;
    private static double SurpriseLeft => Edge + MainWindow.RailWidth;
    private double SurpriseTop => Top + Shell.TitleBarInset;

    private SurpriseRun? _surpriseRun;
    private TaskCompletionSource? _surpriseEnded;
    /// <summary>The drawn title's words put in place, out of sight, once the title before is gone.</summary>
    private Action? _surpriseFill;
    private bool _surpriseTicking;
    private TimeSpan? _surpriseLast;
    /// <summary>For the self-check: the titles on the wall (null: the drawn one's seat).</summary>
    internal IReadOnlyList<string?> SurpriseWallShown => _surpriseSeating?.Seats.Select(x => x?.Title.Name).ToList() ?? [];
    // The wall: who sits where, its grid and middle in the layer.
    private WallSeating? _surpriseSeating;
    private WallGrid? _surpriseGrid;
    private Point _surpriseMiddle;
    private Canvas? _surpriseWall, _surpriseOldWall;
    // The picture that opens: cut to a rectangle of the layer, moved and scaled inside it; under it, the one it covers.
    private Grid? _surpriseHero, _surpriseHeroMove;
    private Image? _surpriseUnder;
    private Control? _surpriseShades;
    private readonly ScaleTransform _surpriseHeroScale = new();
    private readonly TranslateTransform _surpriseHeroShift = new();
    private SurpriseFlight? _surpriseFlight;
    private Control[] _surpriseLines = [];
    /// <summary>The shown title's poster: its picture, its place in « Earlier draws », where the picture opens from (a poster of that row shown again).</summary>
    private Bitmap? _surprisePoster;
    private Border? _surpriseSlot;
    private Rect _surpriseSlotAt, _surpriseFrom;
    private readonly Dictionary<int, DiscoverDetail?> _surpriseDetails = [];
    /// <summary>« Nothing left to draw » is said, where the wall would be.</summary>
    private bool _surpriseNothing;

    private void BuildSurpriseWall(Grid layer)
    {
        layer.Children.Add(_surpriseOldWall = new Canvas { IsHitTestVisible = false });
        layer.Children.Add(_surpriseWall = new Canvas { IsHitTestVisible = false });
        _surpriseUnder = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        _surpriseBackdrop = new Image { Stretch = Stretch.UniformToFill };
        _surpriseHeroMove = new Grid { ClipToBounds = true, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new TransformGroup { Children = { _surpriseHeroScale, _surpriseHeroShift } }, Children = { _surpriseBackdrop } };
        _surpriseHero = new Grid { IsHitTestVisible = false, IsVisible = false, Children = { _surpriseHeroMove } };
        // The page darkened where the words sit.
        _surpriseShades = new Grid
        {
            IsHitTestVisible = false, Opacity = 0,
            Children =
            {
                new Border { Background = Gradient(0, 0.5, 1, 0.5, ("#D9000000", 0), ("#66000000", 0.45), ("#00000000", 0.8)) },
                new Border { Background = Gradient(0.5, 0, 0.5, 1, ("#80000000", 0), ("#00000000", 0.2), ("#00000000", 0.45), ("#E6000000", 1)) },
            }
        };
        layer.Children.Add(_surpriseUnder); layer.Children.Add(_surpriseHero); layer.Children.Add(_surpriseShades);
        layer.SizeChanged += (_, _) => { if (SurpriseOpen) PlaceSurpriseWall(); };
    }

    // ——— A draw ———

    /// <summary>« Another one », Space: during a draw, straight to its result; else another title.</summary>
    private void AnotherSurprise()
    {
        if (_surpriseRun is { Opening: false } run) run.Hurry(); else _ = DrawSurpriseAsync();
    }

    /// <summary>
    /// A draw: the wall lights up while the drawn title is read (its length, for « Under 2 hr »: a film too long is put aside
    /// and the next one tried) and its pictures come, then it goes out down to it. Ends once the title is in place.
    /// </summary>
    private async Task DrawSurpriseAsync()
    {
        if (_page is not { } page || Shell.Session is not { } session || _surpriseHead is null) return;
        var version = ++_surpriseVersion;
        // Its title was opening: in place at once, and this draw closes it. Before that, its wall is under the new one.
        var cut = _surpriseRun is { Opening: false };
        if (_surpriseRun is { Opening: true }) SettleSurprise();
        var before = _surpriseShown;
        var pool = Surprise.Pool(page, _surpriseKind, new HashSet<int>(_surpriseRefused ?? []), Today, _surpriseLength);
        var candidates = SurpriseWall.Candidates(pool, page, _surpriseLength, _surpriseEarlier.Select(x => x.Title.Key).ToList(), Random.Shared);
        if (candidates.Count == 0) { ShowSurpriseNothing(); return; }
        var start = before is not null ? SurpriseStart.Again : cut ? SurpriseStart.Restart : SurpriseStart.First;
        _surpriseShown = null; _surpriseNothing = false;
        // Under 2 hr, films only: « Among 40 films ».
        _surpriseHeading!.Text = Surprise.Picking;
        _surpriseAmong!.Text = Surprise.Among(pool.Count, _surpriseLength == SurpriseLength.Short && _surpriseKind == DiscoverKind.All ? DiscoverKind.Movies : _surpriseKind);
        var seating = SurpriseWall.Seating(Surprise.Reel(pool, page, _surpriseLength), candidates, before, Random.Shared);
        Task posters = Task.CompletedTask;
        if (!MacMotion.Reduced)
        {
            posters = HangSurpriseWall(seating, version);
            StartSurpriseRun(new SurpriseRun(seating, start));
        }
        else if (before is null) { _surpriseHead.Opacity = 1; PlaceSurpriseWall(); }
        var late = Task.Delay(SurpriseRun.PostersWait);

        SurpriseDraw? drawn = null; DiscoverDetail? detail = null;
        foreach (var candidate in candidates)
        {
            detail = await SurpriseDetailAsync(session, candidate.Title);
            if (version != _surpriseVersion) return;
            if (Surprise.Fits(detail, _surpriseLength)) { drawn = candidate; break; }
        }
        if (drawn is null) { ShowSurpriseNothing(); return; }
        // Its own poster too, in the seat kept for it.
        var poster = SurprisePosterAsync(drawn.Title, version, seating.Drawn);
        await Task.WhenAny(Task.WhenAll(posters, poster), late);
        if (version != _surpriseVersion) return;
        await OpenDrawnAsync(session, drawn, detail, version, poster);
    }

    /// <summary>An earlier draw shown again: no wall (nothing to guess), its picture opens from its small poster over the one shown.</summary>
    private async Task ShowSurpriseAgainAsync(SurpriseDraw draw, Control poster)
    {
        if (Shell.Session is not { } session || _surpriseShown is null || _surpriseRun is not null) return;
        var version = ++_surpriseVersion;
        _surpriseFrom = PlaceOf(poster);
        if (!MacMotion.Reduced)
        {
            _surpriseUnder!.Source = _surpriseBackdrop!.Source; _surpriseHero!.IsVisible = false;
            StartSurpriseRun(SurpriseRun.Straight());
        }
        var detail = await SurpriseDetailAsync(session, draw.Title);
        if (version != _surpriseVersion) return;
        await OpenDrawnAsync(session, draw, detail, version, SurprisePosterAsync(draw.Title, version, seat: null));
    }

    /// <summary>The title is known: its large picture waited for (a few seconds at most), its words filled out of sight, then the run goes on to its end.</summary>
    private async Task OpenDrawnAsync(Session session, SurpriseDraw drawn, DiscoverDetail? detail, int version, Task<Bitmap?> poster)
    {
        var backdrop = session.Images.TmdbAsync(drawn.Title.Backdrop, 1920, first: true);
        await Task.WhenAny(backdrop, Task.Delay(SurpriseRun.PictureWait));
        if (version != _surpriseVersion) return;
        void Fill()
        {
            _surpriseDetail = detail; _surpriseNext = drawn;
            _surprisePoster = poster.IsCompletedSuccessfully ? poster.Result : null;
            _surpriseBackdrop!.Transitions = null; _surpriseBackdrop.Opacity = 1;
            _surpriseBackdrop.Source = backdrop.IsCompletedSuccessfully ? backdrop.Result : null;
            FillSurprise(session, drawn);
        }
        if (_surpriseRun is { } run && _surpriseEnded is { } ended) { _surpriseFill = Fill; run.Loaded = true; await ended.Task; }
        else { Fill(); SettleSurprise(); }
        // Later than all that: it fades in on its page, if that is still the one shown.
        if (!backdrop.IsCompleted && await backdrop is { } bitmap && version == _surpriseVersion && SurpriseOpen)
        {
            _surpriseBackdrop!.Source = bitmap; Motion.Reveal(_surpriseBackdrop, Motion.Slow, 0);
        }
    }
    /// <summary>The title drawn, not on screen yet: it becomes the one shown when its picture starts to open.</summary>
    private SurpriseDraw? _surpriseNext;

    private async Task<DiscoverDetail?> SurpriseDetailAsync(Session session, DiscoverTitle title)
    {
        if (_surpriseDetails.TryGetValue(title.Key, out var known)) return known;
        try { return _surpriseDetails[title.Key] = await DiscoverLoader.DetailAsync(session.Client, title.Id, session.Lifetime, title.Show); }
        catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { return null; }
    }

    // ——— The wall ———

    /// <summary>The wall's posters, plain until their pictures come; the one before under it when a filter cut its draw short.</summary>
    private Task HangSurpriseWall(WallSeating seating, int version)
    {
        _surpriseOldWall!.Children.Clear();
        if (_surpriseRun is not null)
        {
            // Posters let go one by one: a Canvas child has one parent.
            foreach (var old in _surpriseWall!.Children.ToList()) { _surpriseWall.Children.Remove(old); _surpriseOldWall.Children.Add(old); }
        }
        _surpriseWall!.Children.Clear();
        _surpriseSeating = seating;
        for (var seat = 0; seat < seating.Seats.Count; seat++)
        {
            var poster = new Border { ClipToBounds = true, Background = Ui.Raised, Opacity = 0, Child = new Image { Stretch = Stretch.UniformToFill } };
            if (seat == seating.Drawn) { poster.RenderTransformOrigin = RelativePoint.Center; poster.RenderTransform = new ScaleTransform(); poster.ZIndex = 1; }
            _surpriseWall.Children.Add(poster);
        }
        PlaceSurpriseWall();
        if (seating.Before is { } before && _surprisePoster is { } shown) ((Image)((Border)_surpriseWall.Children[before]).Child!).Source = shown;
        return Task.WhenAll(seating.Seats.Select((x, seat) => x is null ? Task.CompletedTask : SurprisePosterAsync(x.Title, version, seat)));
    }

    /// <summary>A title's poster at the wall's size, put on its seat when it comes.</summary>
    private async Task<Bitmap?> SurprisePosterAsync(DiscoverTitle title, int version, int? seat)
    {
        if (Shell.Session is not { } session) return null;
        var bitmap = await session.Images.TmdbAsync(title.Poster, (int)Math.Ceiling((_surpriseGrid?.Width ?? SurpriseWall.Widest) * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 2)));
        if (bitmap is null || version != _surpriseVersion || seat is not { } at || _surpriseWall!.Children.Count <= at) return bitmap;
        var picture = (Image)((Border)_surpriseWall.Children[at]).Child!;
        if (picture.Source is not null) return bitmap;
        picture.Source = bitmap;
        // Already lit when it comes: it does not pop.
        if (_surpriseWall.Children[at].Opacity > .05) Motion.Reveal(picture, Motion.Quick, 0);
        return bitmap;
    }

    /// <summary>The wall and the words under it, in the room the window gives now.</summary>
    private void PlaceSurpriseWall()
    {
        var width = _surprise!.Bounds.Width; var height = _surprise!.Bounds.Height;
        if (width <= 0 || height <= 0) return;
        var count = Math.Max(1, _surpriseSeating?.Seats.Count ?? SurpriseWall.Most);
        var room = Math.Max(120, height - SurpriseTop - SurpriseBottom - SurpriseWordsHeight);
        (var grid, var top) = SurpriseWall.Place(count, Math.Max(200, width - SurpriseLeft - Edge - 2 * SurpriseWallInset), room);
        _surpriseGrid = grid; top += SurpriseTop;
        _surpriseMiddle = new Point(SurpriseLeft + (width - SurpriseLeft - Edge) / 2, top + grid.Down / 2);
        for (var seat = 0; seat < _surpriseWall!.Children.Count; seat++)
        {
            var poster = (Border)_surpriseWall.Children[seat]; var at = SeatPlace(seat);
            poster.Width = at.Width; poster.Height = at.Height; poster.CornerRadius = new CornerRadius(SurprisePosterRadius);
            Canvas.SetLeft(poster, at.X); Canvas.SetTop(poster, at.Y);
        }
        var head = _surpriseNothing || MacMotion.Reduced ? height / 2 - 50 : top + grid.Down + SurpriseWallAir;
        _surpriseHead!.Margin = new Thickness(SurpriseLeft, head, Edge, 0);
        if (_surpriseSlot is { IsLoaded: true } slot) _surpriseSlotAt = PlaceOf(slot);
    }
    private double SurprisePosterRadius => Math.Clamp((_surpriseGrid?.Width ?? 110) * 9 / 110, 6, 16);
    private Rect SeatPlace(int seat)
    {
        var grid = _surpriseGrid!; var (x, y) = grid.Seat(seat);
        return new Rect(_surpriseMiddle.X + x - grid.Width / 2, _surpriseMiddle.Y + y - grid.Height / 2, grid.Width, grid.Height);
    }
    /// <summary>Where an element is in the layer, its line in place (it rises as it comes).</summary>
    private Rect PlaceOf(Control element)
    {
        var line = (TranslateTransform)_surpriseLines[^1].RenderTransform!; var y = line.Y; line.Y = 0;
        var at = element.TransformToVisual(_surprise!) is { } way ? new Rect(element.Bounds.Size).TransformToAABB(way) : default;
        line.Y = y; return at;
    }

    /// <summary>The shown title's place among the earlier draws, its ring with it: empty while its poster is on its way.</summary>
    private void ShowSurpriseSlot(bool shown)
    {
        if (_surpriseSlot is { Parent: Control ring }) ring.Opacity = shown ? 1 : 0;
    }

    // ——— Frame by frame ———

    private void StartSurpriseRun(SurpriseRun run)
    {
        _surpriseEnded?.TrySetResult();
        _surpriseRun = run; _surpriseFill = null; _surpriseNext = null; _surpriseEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _surpriseLast = null;
        // Nothing of the title before answers any more, nor of the next one yet.
        _surpriseResult!.IsHitTestVisible = false;
        if (run.Start == SurpriseStart.Again && _surpriseSlot is not null) _surpriseSlotAt = PlaceOf(_surpriseSlot);
        if (!_surpriseTicking && TopLevel.GetTopLevel(this) is { } top) { _surpriseTicking = true; top.RequestAnimationFrame(SurpriseFrame); }
        ShowSurpriseFrame(run);
    }

    private void SurpriseFrame(TimeSpan time)
    {
        _surpriseTicking = false;
        if (_surpriseRun is not { } run || !SurpriseOpen) { StopSurpriseRun(); return; }
        if (_surpriseLast is { } last) run.Advance((time - last).TotalMilliseconds);
        _surpriseLast = time;
        if (run is { Loaded: true, Ready: false, Closed: true } && _surpriseFill is { } fill) { _surpriseFill = null; fill(); run.Ready = true; }
        if (run.Opening && _surpriseNext is { } next) { _surpriseNext = null; ShowSurpriseDrawn(next); }
        if (run.Done) { SettleSurprise(); return; }
        ShowSurpriseFrame(run);
        if (TopLevel.GetTopLevel(this) is { } top) { _surpriseTicking = true; top.RequestAnimationFrame(SurpriseFrame); }
    }

    /// <summary>What the draw shows at its clock's time.</summary>
    private void ShowSurpriseFrame(SurpriseRun run)
    {
        var seating = _surpriseSeating; var closing = run.Before > 0;
        if (!run.IsStraight && seating is not null && _surpriseGrid is { } grid)
        {
            for (var seat = 0; seat < _surpriseWall!.Children.Count; seat++)
            {
                // The poster that flies is not on the wall too.
                var away = closing && seat == seating.Before || run.Opening && seat == seating.Drawn;
                _surpriseWall.Children[seat].Opacity = away ? 0 : run.Poster(seat, grid.Far(seat));
            }
            if (_surpriseWall.Children[seating.Drawn].RenderTransform is ScaleTransform grow) grow.ScaleX = grow.ScaleY = run.Scale;
            _surpriseOldWall!.Opacity = run.OldWall;
            if (run.OldWall <= 0 && _surpriseOldWall.Children.Count > 0) _surpriseOldWall.Children.Clear();
        }
        _surpriseHead!.Opacity = run.Heading;

        // The picture of the title before closes into its seat; the drawn title's opens from its own.
        var drawn = run.IsStraight ? _surpriseFrom : seating is null ? default : SeatPlace(seating.Drawn);
        if (!run.IsStraight) drawn = drawn.Inflate(new Thickness(drawn.Width * (run.Scale - 1) / 2, drawn.Height * (run.Scale - 1) / 2));
        var opened = closing ? run.Before : run.Opened;
        var place = closing ? SeatPlace(seating!.Before!.Value) : drawn;
        var shown = closing || run.Opening;
        _surpriseHero!.IsVisible = shown;
        if (shown) CutSurpriseHero(place, opened);
        _surpriseShades!.Opacity = run.IsStraight ? 1 : opened;

        // Its poster, opaque, between that seat and « Earlier draws », ringed.
        var ring = run.Ring;
        if (run.IsStraight || !shown && ring <= 0) _surpriseFlight!.IsVisible = false;
        else
        {
            _surpriseFlight!.IsVisible = true;
            _surpriseFlight.Show(Between(place, _surpriseSlotAt, shown ? opened : 0), shown ? _surprisePoster : null, shown, SurprisePosterRadius + (8 - SurprisePosterRadius) * (shown ? opened : 0), 2 + 2 * (shown ? opened : 0), ring);
        }
        if (!run.IsStraight) ShowSurpriseSlot(false);

        for (var i = 0; i < _surpriseLines.Length; i++)
        {
            _surpriseLines[i].Opacity = run.Ready ? run.Word(i) : run.WordsBefore;
            ((TranslateTransform)_surpriseLines[i].RenderTransform!).Y = run.Ready ? run.Lowered(i) : 0;
        }
    }
    private static Rect Between(Rect from, Rect to, double at)
    {
        var (x, y, width, height) = SurpriseRun.Between((from.X, from.Y, from.Width, from.Height), (to.X, to.Y, to.Width, to.Height), at);
        return new Rect(x, y, width, height);
    }

    /// <summary>The large picture cut to a rectangle between <paramref name="from"/> (0) and the whole window (1), covering it.</summary>
    private void CutSurpriseHero(Rect from, double opened)
    {
        double width = _surprise!.Bounds.Width, height = _surprise!.Bounds.Height;
        var cut = Between(from, new Rect(0, 0, width, height), opened);
        var radius = SurprisePosterRadius * (1 - opened);
        _surpriseHero!.Clip = new RectangleGeometry(cut, radius, radius);
        _surpriseHeroScale.ScaleX = _surpriseHeroScale.ScaleY = Math.Max(cut.Width / width, cut.Height / height);
        _surpriseHeroShift.X = cut.X + cut.Width / 2 - width / 2; _surpriseHeroShift.Y = cut.Y + cut.Height / 2 - height / 2;
    }

    // ——— The title drawn ———

    /// <summary>The drawn title's words, actions and place among the earlier draws, laid out out of sight.</summary>
    private void FillSurprise(Session session, SurpriseDraw draw)
    {
        var title = draw.Title;
        _surpriseWhy!.Text = (Surprise.Kicker + "  ·  " + draw.Why).ToUpper(Lang.Culture);
        _surpriseName!.Text = title.Name;
        _surpriseFacts!.Text = Discovery.Facts(title, _surpriseDetail, Today);
        _surpriseOverview!.Text = title.Overview ?? "";
        var focused = _surpriseResult!.IsKeyboardFocusWithin;
        SurpriseActions(title);
        _surpriseSlot = ShowSurpriseEarlier(session, Surprise.Remember(_surpriseEarlier, draw), draw);
        _surpriseResult!.IsVisible = true;
        // A button that had the focus went with the title before.
        if (focused) _surpriseAnother!.Focus();
        UpdateLayout();
        if (_surpriseSlot is not { } slot) return;
        _surpriseSlotAt = PlaceOf(slot);
        // The poster that lands there, until its own small picture comes: never an empty place under it.
        var small = (Image)slot.Child!; small.Source ??= _surprisePoster;
    }

    /// <summary>The drawn title is the one shown from now on, and one of the earlier draws.</summary>
    private void ShowSurpriseDrawn(SurpriseDraw drawn)
    {
        _surpriseShown = drawn; _surpriseEarlier = Surprise.Remember(_surpriseEarlier, drawn);
    }

    /// <summary>The draw at its end: the title in place, the wall let go.</summary>
    private void SettleSurprise()
    {
        if (_surpriseNext is { } next) { _surpriseNext = null; ShowSurpriseDrawn(next); }
        StopSurpriseRun();
        _surpriseHead!.Opacity = 0; _surpriseShades!.Opacity = 1; _surpriseUnder!.Source = null;
        _surpriseHero!.IsVisible = true; _surpriseHero.Clip = null;
        _surpriseHeroScale.ScaleX = _surpriseHeroScale.ScaleY = 1; _surpriseHeroShift.X = _surpriseHeroShift.Y = 0;
        ShowSurpriseSlot(true);
        foreach (var line in _surpriseLines) { line.Opacity = 1; ((TranslateTransform)line.RenderTransform!).Y = 0; }
        _surpriseResult!.IsVisible = true; _surpriseResult.IsHitTestVisible = true;
        _surpriseAnother!.Focus();
    }

    /// <summary>No more frames: whoever waits for the draw's end goes on, the wall's pictures are let go.</summary>
    private void StopSurpriseRun()
    {
        _surpriseRun = null; _surpriseFill = null; _surpriseNext = null; _surpriseSeating = null;
        _surpriseEnded?.TrySetResult(); _surpriseEnded = null;
        if (_surpriseWall is null) return;
        _surpriseWall.Children.Clear(); _surpriseOldWall!.Children.Clear(); _surpriseFlight!.IsVisible = false;
    }

    /// <summary>Nothing on the layer but its bar and « Picking one for you… ».</summary>
    private void ClearSurprise()
    {
        StopSurpriseRun();
        if (_surpriseHead is null) return;
        _surpriseShown = null; _surprisePoster = null; _surpriseSlot = null; _surpriseNothing = false;
        _surpriseBackdrop!.Source = null; _surpriseUnder!.Source = null; _surpriseHero!.IsVisible = false; _surpriseShades!.Opacity = 0;
        _surpriseResult!.IsVisible = false; _surpriseHead.Opacity = 1;
    }

    /// <summary>Nothing left with these filters: said in place of « Picking one for you… » (Dell, 2026-12-18: the heading stayed).</summary>
    private void ShowSurpriseNothing()
    {
        ++_surpriseVersion;
        var focused = _surpriseResult!.IsKeyboardFocusWithin;
        ClearSurprise();
        if (focused) _surprise!.Focus();
        var (title, text) = Surprise.Nothing(_surpriseKind, _surpriseLength);
        _surpriseHeading!.Text = title;
        _surpriseAmong!.Text = text;
        _surpriseNothing = true; PlaceSurpriseWall();
    }
}
