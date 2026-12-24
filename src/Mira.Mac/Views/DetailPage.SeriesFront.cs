using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The first screen of a series' page, « Droit aux épisodes », as on Windows (MainWindow.SeriesFront.cs; ogsas, 2026-12-24):
/// its first row of episodes whole as it opens, its picture taking the rest. A line of facts about the series alone, a
/// summary on two lines ending on « Read more », its files said under its episodes, when an episode ends in the bubble of
/// Lecture; following it, keeping a season and its trailer in its « ⋮ ». Places and values: Core's <see cref="SeriesFront"/>.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>This page is a series'.</summary>
    private bool Series => _item.Type == "Series";
    /// <summary>The page's size on screen, as laid out last.</summary>
    private Size _page;
    private SeriesFront.Place? _place;
    /// <summary>The top of the facts, the bottom of the summary and what opening it added, for the shade under them.</summary>
    private (double Top, double Bottom, double Open) _words;
    private TextBlock? _tagline, _factsLine;
    /// <summary>The summary, kept from one refresh to the next (the keyboard stays on its link); what it was drawn for, how tall it is folded and as it shows.</summary>
    private readonly TextBlock _summary = new() { FontSize = 16, LineHeight = 26, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap };
    /// <summary>The summary and, over the room its words leave for it, its link: a button among the words themselves would move their line.</summary>
    private Panel? _summaryBox;
    private (string Text, double Width, bool Open, FontFamily Font, double Folded, double Shown)? _summaryDrawn;
    private string _summaryText = "";
    private bool _summaryAwaited;
    private Button? _summaryMore;
    private Border? _leftVeil;
    private double _leftVeilEnds;
    private double PageWidth => _page.Width > 0 ? _page.Width : Shell.ClientSize.Width > 0 ? Shell.ClientSize.Width : 1280;
    private double PageHeight => _page.Height > 0 ? _page.Height : Shell.ClientSize.Height > 0 ? Shell.ClientSize.Height : 760;

    /// <summary>A series' veils over its picture, softer and lower than a film's; its shade, an oval under its text; the grain, none of it where the picture is black.</summary>
    private void AddSeriesVeils()
    {
        _leftVeil = new Border { IsHitTestVisible = false }; _veils.Children.Add(_leftVeil);
        _shade = new Border
        {
            Width = 2 * SeriesFront.ShadeAcross, Height = 2 * SeriesFront.ShadeDown, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Opacity = SeriesFront.ShadeLeast,
            Background = new RadialGradientBrush { RadiusX = RelativeScalar.Parse("50%"), RadiusY = RelativeScalar.Parse("50%"), GradientStops = Stops(SeriesFront.ShadeVeil) },
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }],
        };
        _veils.Children.Add(_shade);
        _veils.Children.Add(new Border { Background = Slope(0, 1, SeriesFront.VerticalVeil), IsHitTestVisible = false });
        AddGrain(); _grain!.OpacityMask = Slope(0, 1, SeriesFront.GrainLeft);
    }
    /// <summary>A veil's slope from the page's top left corner to (<paramref name="x"/>, <paramref name="y"/>), in shares of the picture.</summary>
    internal static LinearGradientBrush Slope(double x, double y, Func<double, double> veil) =>
        new() { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(x, y, RelativeUnit.Relative), GradientStops = Stops(veil) };

    /// <summary>A series' tagline, facts and summary.</summary>
    private void AddSeriesWords(Action<Control> add)
    {
        _tagline = _item.Taglines?.Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) is { } said
            ? new TextBlock { Text = said, FontSize = 18, LineHeight = 25, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.WordEllipsis, MaxWidth = SeriesFront.TextWidth, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 12, 0, 0) }
            : null;
        if (_tagline is not null) add(_tagline);
        var facts = SeriesFront.Facts(_item);
        if (Unseen) facts += (facts.Length > 0 ? "  ·  " : "") + L("En route sur ton PC Jellyfin", "Arriving on your Jellyfin PC");
        _factsLine = new TextBlock { Text = facts, FontSize = 14, LineHeight = SeriesFront.FactsLine, Foreground = Ui.TextSecondary, Margin = new Thickness(1, 16, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        add(_factsLine);
        // « Aucun résumé » only once its details said so: a bare item has none yet (M5); two lines kept, unseen, meanwhile.
        var none = string.IsNullOrWhiteSpace(_item.Overview);
        var summary = OverviewText.Plain(none ? L("Aucun résumé disponible pour ce titre.", "No summary available for this title.") : _item.Overview);
        if (summary != _summaryText) { _summaryText = summary; _overviewOpen = false; }
        _summaryAwaited = none && !_detailsRead; _summary.Opacity = _summaryAwaited ? 0 : 1;
        if (_summaryBox is null) add(_summaryBox = new Panel { Children = { _summary }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 12, 0, 0) });
    }
    /// <summary>
    /// A series' lines at their places for the size of its page (<see cref="SeriesFront.Lay"/>), from that size and the words
    /// alone, never from what comes after (its logo, its list, its rights): nothing moves then.
    /// </summary>
    private void LaySeries()
    {
        if (_factsLine is null) return;
        double width = PageWidth, height = PageHeight, inset = Shell.TitleBarInset, left = _top.Margin.Left, grid = Math.Max(1, width - _body.Margin.Left - _body.Margin.Right), room = Math.Max(1, width - left - _top.Margin.Right);
        DrawSummary(Math.Min(SeriesFront.TextWidth, room));
        double Tall(Control line) { line.Measure(new Size(room, double.PositiveInfinity)); return line.DesiredSize.Height; }
        var (folded, shown) = _summaryDrawn is { } drawn && !_summaryAwaited ? (drawn.Folded, drawn.Shown) : (SeriesFront.SummaryLines * _summary.LineHeight, SeriesFront.SummaryLines * _summary.LineHeight);
        _summaryBox!.MinHeight = shown;
        const double buttons = 22 + ActionLine.Round; double facts = _factsLine.Margin.Top + _factsLine.LineHeight, words = facts + _summaryBox.Margin.Top + folded + buttons, tagline = 0;
        // The tagline only where the row stays whole with it.
        if (_tagline is { } line) { line.IsVisible = true; tagline = Tall(line); if (!SeriesFront.Fits(grid, height, words + tagline, inset)) { line.IsVisible = false; tagline = 0; } }
        var place = SeriesFront.Lay(grid, height, words + tagline, shown - folded, inset);
        _top.Margin = new Thickness(left, 0, _top.Margin.Right, place.UnderButtons); _header.Height = place.Hero;
        _body.Margin = new Thickness(_body.Margin.Left, -place.Rise, _body.Margin.Right, _body.Margin.Bottom);
        _seasonBar.Margin = new Thickness(0, 0, 0, place.UnderLine);
        var bottom = place.Buttons - buttons; var lines = (bottom - shown - _summaryBox.Margin.Top - facts - tagline + _factsLine.Margin.Top, bottom, shown - folded);
        if (_shade is { } shade)
        {
            var (top, tall) = SeriesFront.ShadeBox(place.Buttons, shown - folded);
            shade.Height = tall; shade.Margin = new Thickness(left + SeriesFront.ShadeRight - SeriesFront.ShadeAcross, top, 0, 0);
        }
        // The left veil ends 200 past the text, two thirds across at least.
        var ends = SeriesFront.LeftVeilEnds(width);
        if (_leftVeil is not null && Math.Abs(ends - _leftVeilEnds) > .0005) { _leftVeilEnds = ends; _leftVeil.Background = Slope(ends, 0, x => SeriesFront.LeftVeil(x * ends, width)); }
        var moved = _place != place || _words != lines; (_place, _words) = (place, lines);
        SizeTitle();
        if (moved) MeasureShade();
    }
    /// <summary>
    /// Its logo as tall as its room lets it be; its name in its place, as large as it can be there on two lines at most, its
    /// lines as close as on Windows: Avalonia leaves the font's own room over the first one, taken back above and given back
    /// below, where « g » and « p » go out of it.
    /// </summary>
    private void SizeTitle()
    {
        if (_place is not { } place || _titleShown?.Children.FirstOrDefault() is not { } title) return;
        if (title is Image logo) { logo.MaxHeight = place.Logo; return; }
        if (title is not TextBlock name) return;
        var room = Math.Min(name.MaxWidth, Math.Max(1, PageWidth - _top.Margin.Left - _top.Margin.Right));
        static Thickness Around(double size) { var over = Math.Round(size * .25); return new(0, -over, 0, over); }
        var fits = SeriesFront.NameSize(place.Logo, size =>
        {
            var copy = new TextBlock { Text = name.Text, FontFamily = _top.GetValue(TextElement.FontFamilyProperty), FontSize = size, LineHeight = SeriesFront.NameLine(size), FontWeight = name.FontWeight, TextWrapping = TextWrapping.Wrap };
            copy.Measure(new Size(room, double.PositiveInfinity)); return (copy.TextLayout.TextLines.Count, copy.DesiredSize.Height);
        });
        name.FontSize = fits; name.LineHeight = SeriesFront.NameLine(fits); name.Margin = Around(fits); name.ClipToBounds = false; name.MaxLines = 2; name.TextTrimming = TextTrimming.CharacterEllipsis;
    }
    /// <summary>
    /// The summary on two lines, its end « … Read more » when it is longer; opened, all of it, then « Show less ». VoiceOver
    /// reads it whole either way.
    /// </summary>
    private void DrawSummary(double width)
    {
        var font = _top.GetValue(TextElement.FontFamilyProperty);
        if (_summaryDrawn is { } drawn && drawn.Text == _summaryText && drawn.Width == width && drawn.Open == _overviewOpen && Equals(drawn.Font, font)) return;
        // Folded, its paragraphs follow each other.
        var flat = string.Join(' ', _summaryText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); double two = SeriesFront.SummaryLines * _summary.LineHeight + 1, across = Math.Max(1, Math.Floor(width - 1));
        TextBlock Words(string text, string? link)
        {
            var copy = new TextBlock { FontFamily = font, FontSize = _summary.FontSize, LineHeight = _summary.LineHeight, TextWrapping = TextWrapping.Wrap };
            Fill(copy, text, link); copy.Measure(new Size(across, double.PositiveInfinity)); return copy;
        }
        double Tall(string text, string? link) => Words(text, link).DesiredSize.Height;
        string more = L("Lire la suite", "Read more"), less = L("Réduire", "Show less"), text = flat; string? link = null; double folded = Tall(flat, null), shown = folded;
        if (folded > two)
        {
            var cut = SeriesFront.Cut(flat, start => Tall(start + "… ", more) <= two) + "… ";
            folded = Tall(cut, more); (text, link) = _overviewOpen ? (_summaryText.Trim() + "  ", less) : (cut, more);
            shown = _overviewOpen ? Tall(text, link) : folded;
        }
        _summaryBox!.Width = across; _summary.Inlines!.Clear(); Fill(_summary, text, link); AutomationProperties.SetName(_summary, _summaryText);
        if (_summaryMore is { } old) { _summaryBox.Children.Remove(old); _summaryMore = null; }
        if (link is not null)
        {
            // On its words, its line at the height of theirs.
            var layout = Words(text, link).TextLayout; var at = layout.HitTestTextPosition(text.Length); var line = Math.Clamp((int)Math.Round(at.Y / _summary.LineHeight), 0, layout.TextLines.Count - 1);
            var own = new TextBlock { FontFamily = font, FontSize = 14, FontWeight = FontWeight.SemiBold, Text = link }; own.Measure(Size.Infinity);
            _summaryMore = new Button
            {
                Content = Whole(link), Classes = { "link" }, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(at.X, line * _summary.LineHeight + layout.TextLines[line].Baseline - own.TextLayout.Baseline, 0, 0)
            };
            AutomationProperties.SetName(_summaryMore, link); _summaryMore.Click += (_, _) => FlipSummary(); _summaryBox.Children.Add(_summaryMore);
        }
        _summaryDrawn = (_summaryText, width, _overviewOpen, font, folded, shown);
        // The words, then the room of the link, kept by words of its size that do not show.
        static void Fill(TextBlock words, string text, string? link)
        {
            words.Inlines!.Add(new Run(text));
            if (link is not null) words.Inlines.Add(new Run(Whole(link)) { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Transparent });
        }
        // « Read more » is never cut between its words.
        static string Whole(string words) => words.Replace(' ', '\u00A0');
    }
    /// <summary>Opened where it is: the logo stays, the episodes go down by as much; the keyboard on the new link, its ring too when it was there.</summary>
    private void FlipSummary()
    {
        var by = _summaryMore?.Classes.Contains(":focus-visible") == true ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        // A long one takes the page down to its « Show less », which has the keyboard; folded, the page is back where it was.
        if (!_overviewOpen) _summaryFrom = Scroll.Offset.Y;
        _overviewOpen = !_overviewOpen; LaySeries();
        if (!_overviewOpen) Up(_summaryFrom);
        Dispatcher.UIThread.Post(() =>
        {
            _summaryMore?.Focus(by);
            // Longer than the window, it shows its beginning rather than its end.
            if (_overviewOpen && _summaryBox?.TranslatePoint(default, (Visual)Scroll.Content!) is { } start) Up(Math.Max(_summaryFrom, start.Y - 24));
        }, DispatcherPriority.Loaded);
        void Up(double most) { if (Scroll.Offset.Y > most) Scroll.Offset = new Vector(Scroll.Offset.X, most); }
    }
    /// <summary>Where the page was as the summary was opened.</summary>
    private double _summaryFrom;

    /// <summary>« YOUR COPY », under its studio: its seasons, the picture of the episode to go on with, its size.</summary>
    private readonly TextBlock _copyText = new() { FontSize = 14, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap };
    private Control? _copyRow;
    private void ShowSeriesCopy()
    {
        var picture = _targetFile is { } known && known.Id == SeriesTarget?.Id ? MediaQuality.Label(known.Source) : null;
        var copy = SeriesFront.Copy(_item, picture, TitleStorage.Text(_size));
        _copyText.Text = copy ?? ""; if (_copyRow is not null) _copyRow.IsVisible = copy is not null;
    }
    /// <summary>What Lecture plays, and when it would end: said by its bubble, worked out as the pointer or the keyboard comes on it.</summary>
    private void ShowPlayTip()
    {
        if (!Series || _play is not { } play) return;
        var tip = SeriesFront.PlayTip(SeriesTarget, DateTime.Now, SeriesTarget is { } target && Resumes(target));
        ToolTip.SetTip(play, tip); AutomationProperties.SetHelpText(play, tip);
    }

    // —— Its « ⋮ » ——
    /// <summary>What a series' « ⋮ » holds before the rest: following it, the season shown kept on this Mac, its trailer.</summary>
    private bool HasSeriesActions => Series && !Unseen && (_followKnown || OfflineState() is not null || Trailers.Source(_item) != TrailerSource.None);
    /// <summary>They had a button each. On, an entry has a tick, and a click opens under the same « ⋮ » what can be done of it.</summary>
    private void AddSeriesActions(ContextMenu menu)
    {
        void Entry(string label, string icon, bool on, string? tip, Action act)
        {
            // Once the menu is closed and the keyboard back on its button, or it would take it from the menu opened meanwhile.
            var entry = Ui.Entry(label, icon, () => Dispatcher.UIThread.Post(act, DispatcherPriority.Background), on);
            if (tip is not null && tip != label) { ToolTip.SetTip(entry, tip); AutomationProperties.SetHelpText(entry, tip); }
            menu.Items.Add(entry);
        }
        if (_followKnown) Entry(_follow is null ? L("Suivre…", "Follow…") : L("Suivie", "Following"), "calendar", _follow is not null, FollowTip(), () => FollowMenu(_fix!));
        if (OfflineState() is { } kept) Entry(kept.Name, "download", kept.On, kept.Tip, OfflineClicked);
        if (Trailers.Source(_item) != TrailerSource.None) Entry(Trailers.Source(_item) == TrailerSource.Web ? Trailers.Tip(_item) : Trailers.Label, "trailer", false, Trailers.Tip(_item), () => _ = TrailerAsync());
    }

    /// <summary>For the self-check: where things are (<see cref="SeriesFront.Place"/>), what the page shows of them, and what the « ⋮ » holds.</summary>
    internal (SeriesFront.Place? Place, Control Hero, Control Words, Control Title, TextBlock Facts, TextBlock Summary, Button? More, Button Play, Control Favorite, Control Line, Control? Tile, Control? Picture, Border Shade) FrontForCheck =>
        (_place, _header, _top, _titleShown!, _factsLine!, _summary, _summaryMore, _play!, _favorite!, _seasonBar, _tiles.FirstOrDefault().Tile, _tiles.FirstOrDefault().Picture, _shade!);
    internal string CopyForCheck => _copyRow is { IsVisible: true } ? _copyText.Text ?? "" : "";
    internal IReadOnlyList<string> MenuForCheck => TitleMenu()?.Items.OfType<Control>().Select(x => x is MenuItem item ? (item.Classes.Contains("ticked") ? "✓ " : "") + AutomationProperties.GetName(x) : "—").ToList() ?? [];
    internal ContextMenu? MenuShownForCheck => _titleMenu is { IsOpen: true } menu ? menu : null;
    internal void OpenMenuForCheck() => FixMenu(_fix!);
    internal void CloseMenuForCheck() => _titleMenu?.Close();
    /// <summary>As a click on an entry of the « ⋮ » open: the menu closes with it.</summary>
    internal void ChooseForCheck(string label)
    {
        var entry = _titleMenu?.Items.OfType<MenuItem>().FirstOrDefault(x => AutomationProperties.GetName(x) == label);
        CloseMenuForCheck(); entry?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    internal void ShowBackdropForCheck(Bitmap picture) { _backdrop.Source = picture; _backdrop.Opacity = 1; MeasureShade(); }
    internal void ShowLogoForCheck(Bitmap logo) { _logo = logo; _logoPending = false; if (_titleShown is not null) { _titleShown.Children.Clear(); _titleShown.Children.Add(MakeTitle()); } SizeTitle(); }
}
