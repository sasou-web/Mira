using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// The chapter list, as on Windows (maquette 3 D, 2026-12-03): when the file names its chapters, the chapter's name above
// the time is a link with a chevron; it opens their list, the start of each on the right, the one playing raised, and a
// row goes there. Page Up and Page Down stay as they were.
public sealed partial class PlayerPage
{
    private Button _chapterButton = null!;
    private readonly TextBlock _chapterName = new() { FontSize = 12, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>For the self-check.</summary>
    public Button ChapterButton => _chapterButton;

    private void BuildChapterLink()
    {
        var chevron = new Icon("down", 12) { Margin = new Thickness(3, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _chapterButton = new Button { Content = Ui.Row(0, _chapterName, chevron), Classes = { "timelink", "chapterlink" }, IsVisible = false };
        Avalonia.Automation.AutomationProperties.SetName(_chapterButton, L("Chapitres", "Chapters"));
        var flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight, ShowMode = FlyoutShowMode.Standard };
        flyout.Opening += (_, _) => { flyout.Content = ChaptersMenu(); AboveBar(flyout, _chapterButton); };
        flyout.Opened += (_, _) => { _chapterButton.Classes.Add("open"); Dispatcher.UIThread.Post(() => CurrentChapterRow()?.BringIntoView(), DispatcherPriority.Loaded); };
        flyout.Closed += (_, _) => _chapterButton.Classes.Remove("open");
        _chapterButton.Flyout = flyout; ReadMenuKeys(_chapterButton);
    }
    /// <summary>At least one chapter has a real name: the list is offered (« Chapter 1 »… alone stay on the bar).</summary>
    private bool HasNamedChapters => _skips.Chapters.Any(c => !PlaybackMarkers.IsNumbered(c.Title));
    /// <summary>The line above the time: the chapter's name as a link when the file names them, then the end.</summary>
    private void ShowChapterLine(string? chapter, string? ends)
    {
        var listed = HasNamedChapters;
        _chapterName.Text = listed ? chapter ?? L("Chapitres", "Chapters") : "";
        _chapterButton.IsVisible = listed;
        _chapter.Text = listed ? (string.IsNullOrWhiteSpace(ends) ? "" : " · " + ends) : PlayerTime.Line(chapter, ends);
        _chapter.IsVisible = _chapter.Text.Length > 0;
    }
    private Control ChaptersMenu()
    {
        var chapters = _skips.Chapters; var at = _session.Position;
        var current = Math.Max(0, chapters.Count(c => c.Start <= at + .25) - 1);
        var keys = new TextBlock { Text = "PgUp · PgDn", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center };
        var heading = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };
        DockPanel.SetDock(keys, Dock.Right); heading.Children.Add(keys);
        var title = MenuHeading(L("Chapitres", "Chapters")); title.Margin = new Thickness(0); heading.Children.Add(title);
        var list = new StackPanel { Spacing = 2 };
        for (var i = 0; i < chapters.Count; i++)
        {
            var chapter = chapters[i]; var playing = i == current;
            var name = string.IsNullOrWhiteSpace(chapter.Title) ? L($"Chapitre {i + 1}", $"Chapter {i + 1}") : chapter.Title.Trim();
            var start = new TextBlock { Text = Playback.Timeline.Clock(chapter.Start), FontSize = 12, FontWeight = FontWeight.Normal, Foreground = playing ? Ui.Ink : Ui.Faint, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
            var row = new DockPanel();
            DockPanel.SetDock(start, Dock.Right); row.Children.Add(start);
            row.Children.Add(new TextBlock { Text = name, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = playing ? FontWeight.Bold : FontWeight.SemiBold, Foreground = playing ? Ui.Ink : Ui.TextBody, VerticalAlignment = VerticalAlignment.Center });
            var item = new Button { Content = row, Classes = { "menurow" }, Tag = playing ? "current" : null, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8), MinHeight = 38 };
            item.Classes.Set("on", playing);
            Avalonia.Automation.AutomationProperties.SetName(item, $"{name}, {Playback.Timeline.Clock(chapter.Start)}");
            var target = chapter.Start;
            item.Click += (_, _) => { _chapterButton.Flyout?.Hide(); SeekTo(target, exact: true); };
            list.Children.Add(item);
        }
        var scroll = new ScrollViewer { Content = list, MaxHeight = 304, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(heading, Dock.Top);
        return new DockPanel { Width = 280, Children = { heading, scroll } };
    }
    /// <summary>The chapter playing: brought into view when the list opens.</summary>
    private Button? CurrentChapterRow() =>
        _chapterButton.Flyout is Flyout { Content: DockPanel { Children: [_, ScrollViewer { Content: StackPanel list }] } } ? list.Children.OfType<Button>().FirstOrDefault(x => Equals(x.Tag, "current")) : null;
}
