using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The first screen of a series' page, « Droit aux épisodes » (ogsas, 2026-12-24): its first row of episodes whole as it
/// opens, its picture taking the rest. A line of facts about the series alone, a summary on two lines ending on « Read
/// more », its files said under its episodes, when an episode ends in the bubble of Lecture; following it, keeping a season
/// and its trailer in its « ⋮ » (<see cref="AddSeriesActions"/>). Places and values: Core's <see cref="SeriesFront"/>.
/// </summary>
public partial class MainWindow
{
    /// <summary>The open page is a series'.</summary>
    private bool SeriesPage => _detail?.Type == "Series";
    /// <summary>Where a series' page has its lines (<see cref="LaySeries"/>); its facts' top, its summary's bottom and what opening it added, for the shade under them.</summary>
    private SeriesFront.Place? _seriesPlace;
    private (double Top, double Bottom, double Open) _seriesWords;
    /// <summary>The margins of the text over the picture, as MainWindow.xaml gives them.</summary>
    private Thickness _seriesText;
    /// <summary>The summary as it was drawn last, and how tall it is folded and as it shows.</summary>
    private (string Text, double Width, bool Open, double Folded, double Shown)? _seriesSummary;

    /// <summary>The page's shared elements as a series wears them, then everything at its place.</summary>
    private void ShapeSeriesFront(Thickness text)
    {
        _seriesText = text;
        DetailLogo.Margin = new Thickness(0); DetailLogo.MaxWidth = SeriesFront.LogoWidth;
        DetailTagline.MaxWidth = SeriesFront.TextWidth; DetailTagline.LineHeight = 25; DetailTagline.MaxHeight = 2 * 25; DetailTagline.TextTrimming = TextTrimming.WordEllipsis;
        DetailOverview.Visibility = Visibility.Visible; DetailOverview.Margin = new Thickness(1, 12, 0, 0);
        DetailOverview.MaxWidth = SeriesFront.TextWidth; DetailOverview.MaxHeight = double.PositiveInfinity; DetailOverview.TextTrimming = TextTrimming.None;
        DetailOverviewMore.Visibility = DetailAsideMore.Visibility = Visibility.Collapsed;
        LaySeries();
    }
    /// <summary>
    /// A series' lines at their places for the size of its page (<see cref="SeriesFront.Lay"/>): the picture's end, the text
    /// held by its buttons, the line of the seasons on the picture's end, the tiles. From the size and the words alone, never
    /// from what comes after (its logo, its list, its rights): nothing moves then.
    /// </summary>
    private void LaySeries()
    {
        if (!SeriesPage) return;
        double width = DetailPageWidth, height = DetailPageHeight, grid = Math.Max(1, width - DetailBody.Margin.Left - DetailBody.Margin.Right);
        var room = new Size(Math.Max(1, width - _seriesText.Left - _seriesText.Right), double.PositiveInfinity);
        DrawSeriesSummary(Math.Min(SeriesFront.TextWidth, room.Width));
        double Tall(FrameworkElement line) { line.Measure(room); return line.DesiredSize.Height; }
        var (folded, shown) = _seriesSummary is { } summary ? (summary.Folded, summary.Shown) : (0, 0);
        double facts = Tall(DetailMeta), buttons = Tall(DetailActions), words = facts + DetailOverview.Margin.Top + folded + buttons;
        // The tagline only where the row stays whole with it.
        var tagline = 0d;
        if (DetailTagline.Text.Length > 0)
        {
            DetailTagline.Visibility = Visibility.Visible; tagline = Tall(DetailTagline);
            if (!SeriesFront.Fits(grid, height, words + tagline)) { DetailTagline.Visibility = Visibility.Collapsed; tagline = 0; }
        }
        var place = SeriesFront.Lay(grid, height, words + tagline, shown - folded);
        DetailLogo.MaxHeight = place.Logo; SizeSeriesName(place.Logo, room.Width);
        DetailHeroText.Margin = new Thickness(_seriesText.Left, 0, _seriesText.Right, place.UnderButtons);
        DetailHero.Height = place.Hero;
        DetailBody.Margin = new Thickness(DetailBody.Margin.Left, -place.Rise, DetailBody.Margin.Right, DetailBody.Margin.Bottom);
        EpisodesHead.Margin = new Thickness(0, 0, 0, place.UnderLine);
        var bottom = place.Buttons - buttons; var lines = (Top: bottom - shown - DetailOverview.Margin.Top - facts - tagline + DetailMeta.Margin.Top, Bottom: bottom, Open: shown - folded);
        if (_seriesShade is { } shade)
        {
            var (top, tall) = SeriesFront.ShadeBox(place.Buttons, lines.Open);
            shade.Height = tall; shade.Margin = new Thickness(_seriesText.Left + SeriesFront.ShadeRight - SeriesFront.ShadeAcross, top, 0, 0);
        }
        if (_seriesPlace == place && _seriesWords == lines) return;
        (_seriesPlace, _seriesWords) = (place, lines); MeasureShade();
    }
    /// <summary>The name of a series without a logo: as large as its logo's room lets it be, on two lines at most.</summary>
    private void SizeSeriesName(double room, double width)
    {
        var copy = Copy(DetailTitle, DetailTitle.Text); copy.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var size = SeriesFront.NameSize(room, size =>
        {
            copy.FontSize = size; copy.LineHeight = SeriesFront.NameLine(size);
            copy.Measure(new Size(Math.Min(DetailTitle.MaxWidth, width), double.PositiveInfinity));
            return ((int)Math.Round(copy.DesiredSize.Height / copy.LineHeight), copy.DesiredSize.Height);
        });
        DetailTitle.FontSize = size; DetailTitle.LineHeight = SeriesFront.NameLine(size); DetailTitle.MaxHeight = 2 * DetailTitle.LineHeight + 1;
    }
    /// <summary>
    /// The summary on two lines, its end « … Read more » when it is longer (the page's own row went to the episodes); opened,
    /// all of it, then « Show less ». The Narrator reads it whole either way.
    /// </summary>
    private void DrawSeriesSummary(double width)
    {
        if (_seriesSummary is { } drawn && drawn.Text == _overview && drawn.Width == width && drawn.Open == _overviewOpen && DetailOverview.Inlines.Count > 0) return;
        // Folded, its paragraphs follow each other.
        var flat = string.Join(' ', _overview.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); var two = SeriesFront.SummaryLines * DetailOverview.LineHeight + 1;
        double Tall(string text, string? link)
        {
            var copy = Copy(DetailOverview, null); copy.Inlines.Add(new Run(text));
            if (link is not null) copy.Inlines.Add(SummaryLink(link));
            copy.Measure(new Size(Math.Max(1, width), double.PositiveInfinity)); return copy.DesiredSize.Height;
        }
        var whole = Tall(flat, null); string? link = null; var text = flat; double folded = whole, shown = whole;
        if (whole > two)
        {
            var cut = SeriesFront.Cut(flat, start => Tall(start + "… ", ReadMore) <= two) + "… ";
            folded = Math.Min(two - 1, Tall(cut, ReadMore));
            (text, link) = _overviewOpen ? (_overview.Trim() + "  ", ReadLess) : (cut, ReadMore);
            shown = _overviewOpen ? Tall(text, link) : folded;
        }
        DetailOverview.Inlines.Clear(); DetailOverview.Inlines.Add(new Run(text));
        if (link is not null) { var more = SummaryLink(link); more.Click += SeriesSummary_Click; DetailOverview.Inlines.Add(more); }
        AutomationProperties.SetName(DetailOverview, _overview);
        _seriesSummary = (_overview, width, _overviewOpen, folded, shown);
    }
    /// <summary>
    /// A film's or an episode's summary where a series' stood: what was drawn there is forgotten, or the series opened again
    /// would keep these words (seen on the Dell, 2026-12-24), and a screen reader would still hear the series'.
    /// </summary>
    private void ShowPlainSummary(string text)
    {
        _seriesSummary = null; DetailOverview.Text = text; DetailOverview.ClearValue(AutomationProperties.NameProperty);
    }
    /// <summary>« Read more »: never cut between its words.</summary>
    private Hyperlink SummaryLink(string words)
    {
        var link = PageLink(words.Replace(' ', '\u00A0'), Palette.Get("Text")); link.FontSize = 14; link.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetName(link, words); return link;
    }
    /// <summary>Opened where it is: the logo stays, the episodes go down by as much; the keyboard on the new link.</summary>
    private void SeriesSummary_Click(object sender, RoutedEventArgs e)
    {
        // A long one takes the page down to its « Show less », which has the keyboard; folded, the page is back where it was.
        if (!_overviewOpen) _summaryFrom = DetailScroll.VerticalOffset;
        _overviewOpen = !_overviewOpen; LaySeries();
        if (!_overviewOpen && DetailScroll.VerticalOffset > _summaryFrom) SmoothScroll.Jump(DetailScroll, _summaryFrom);
        if (DetailOverview.Inlines.OfType<Hyperlink>().FirstOrDefault() is not { } link) return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            link.Focus(); if (!_overviewOpen) return;
            // Longer than the window, it shows its beginning rather than its end.
            UpdateLayout(); var most = Math.Max(_summaryFrom, DetailOverview.TranslatePoint(new Point(), (UIElement)DetailScroll.Content).Y - 24);
            if (DetailScroll.VerticalOffset > most) SmoothScroll.Jump(DetailScroll, most);
        }, DispatcherPriority.Input);
    }
    /// <summary>Where the page was as the summary was opened.</summary>
    private double _summaryFrom;
    /// <summary>A text block as <paramref name="like"/>, to measure words before they show.</summary>
    private static TextBlock Copy(TextBlock like, string? text)
    {
        var copy = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontFamily = like.FontFamily, FontSize = like.FontSize, FontWeight = like.FontWeight, FontStyle = like.FontStyle, FontStretch = like.FontStretch,
            LineHeight = like.LineHeight, LineStackingStrategy = like.LineStackingStrategy,
        };
        if (text is not null) copy.Text = text;
        return copy;
    }

    /// <summary>A series' line of facts (the series alone), and its copy under its episodes: its seasons, the picture of the episode to go on with, its size.</summary>
    private void RenderSeriesFacts(MediaItem item)
    {
        DetailMeta.Text = SeriesFront.Facts(item);
        if (Unseen(item)) DetailMeta.Text += (DetailMeta.Text.Length > 0 ? "  ·  " : "") + L("En route sur ton PC Jellyfin", "Arriving on your Jellyfin PC");
        var picture = _detailFile is { } known && known.Id == _detailNext?.Id ? MediaQuality.Label(known.Source) : null;
        var copy = SeriesFront.Copy(item, picture, TitleStorage.Text(_detailSize));
        DetailFiles.Text = copy ?? ""; DetailFilesBlock.Visibility = copy is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>What Lecture plays on a series, and when it would end: said by its bubble, worked out as it opens.</summary>
    private MediaItem? _seriesPlays;
    private void DescribeSeriesPlay(MediaItem? episode) { _seriesPlays = episode; ShowSeriesPlayTip(); }
    private void ShowSeriesPlayTip()
    {
        if (!SeriesPage) return;
        var tip = SeriesFront.PlayTip(_seriesPlays, DateTime.Now, _seriesPlays is { Resumable: true } && _settings.RememberPosition);
        DetailPlay.ToolTip = tip;
        if (tip is null) DetailPlay.ClearValue(AutomationProperties.HelpTextProperty); else AutomationProperties.SetHelpText(DetailPlay, tip);
    }
    private void DetailPlay_ToolTipOpening(object sender, ToolTipEventArgs e) => ShowSeriesPlayTip();
    private void DetailPlay_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowSeriesPlayTip();

    // ——— Its « ⋮ » ———

    /// <summary>What a series' « ⋮ » holds before its files: following it, the season shown kept on this PC, its trailer.</summary>
    private bool HasSeriesActions(MediaItem item) => item.Type == "Series" && !_demo && !Unseen(item) && (_mayFollow || OfflineTargets().Count > 0 || Trailers.Source(item) != TrailerSource.None);
    /// <summary>
    /// They had a button each. On, an entry has a tick, and a click opens under the same « ⋮ » what can be done of it
    /// (search now, stop following; remove from this PC).
    /// </summary>
    private void AddSeriesActions(ContextMenu menu, MediaItem item)
    {
        MenuItem Entry(string header, string icon, bool on, string? tip, Func<Task> act)
        {
            var entry = MenuAction(header, icon, () => AfterMenuAsync(menu, act)); entry.IsChecked = on; entry.ToolTip = tip == header ? null : tip;
            if (entry.ToolTip is not null) AutomationProperties.SetHelpText(entry, tip);
            menu.Items.Add(entry); return entry;
        }
        if (_mayFollow) Entry(_detailFollow is null ? L("Suivre…", "Follow…") : L("Suivie", "Following"), "calendar", _detailFollow is not null, FollowTip(), FollowAsync);
        if (OfflineState() is { } kept) Entry(kept.Name, "download", kept.On, kept.Tip, ActOffline);
        if (Trailers.Source(item) != TrailerSource.None)
        {
            var tip = Trailers.Tip(item);
            Entry(Trailers.Source(item) == TrailerSource.Web ? tip : Trailers.Label, "trailer", false, tip, () => { Trailer_Click(this, new()); return Task.CompletedTask; });
        }
    }
}
