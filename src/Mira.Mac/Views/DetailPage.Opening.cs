using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// The page's part of its opening (MainWindow.TitleOpening.cs), as on Windows: its words come one line after the other.
/// And what it lends to a playback that opens on its picture (PlayerPage.HouseLights.cs).
/// </summary>
public sealed partial class DetailPage
{
    private readonly Grid _pictures = new(), _veils = new() { RenderTransformOrigin = RelativePoint.TopLeft };
    private Control _back = null!;
    private TitleOpening? _opening;
    private readonly List<Control> _moved = [];

    internal bool HasPicture => (_backdrop.Source ?? _blur.Source) is not null && _header.Bounds.Width > 0;
    /// <summary>How much of the picture's height the scroll leaves in the window.</summary>
    private double PictureLeft => _header.Bounds.Height - Scroll.Offset.Y;

    /// <summary>What the opening shows at its clock's time.</summary>
    internal void ShowOpening(TitleOpening opening) { _opening = opening; ShowWords(opening); }
    /// <summary>The words in their place.</summary>
    internal void EndOpening()
    {
        _opening = null;
        foreach (var line in _moved) { line.ClearValue(OpacityProperty); line.RenderTransform = null; }
        _moved.Clear(); _back.ClearValue(OpacityProperty);
    }

    /// <summary>The page's picture, for the player to wait on (PlayerPage.HouseLights.cs), and where it is in the window.</summary>
    internal IImage? LitPicture => _backdrop.Source ?? _blur.Source;
    internal Rect? LitPlace(Visual over) => HasPicture && PictureLeft > 160 && _header.TranslatePoint(default, over) is { } at ? new Rect(at, _header.Bounds.Size) : null;
    internal bool Holds(MediaItem title) => HouseLights.Owns(_item, title);
    /// <summary>The picture given to the player, under the page: what stays of it is its words and their veils, which leave.</summary>
    /// <param name="place">Where the picture is now, from the page's own place for it: the veils stay on it.</param>
    internal void Lend(HouseLights lights, Rect place)
    {
        _header.ClipToBounds = false; _veils.RenderTransform = new MatrixTransform(Veiling(place));
        _pictures.Opacity = 0; _veils.Opacity = lights.Veils; _back.Opacity = lights.Frame;
        foreach (var words in new Control?[] { _top, _aside, _body, _animeLine })
        {
            if (words is null || ReferenceEquals(words, _animeLine) && !ReferenceEquals(words.Parent, _header)) continue;
            if (!_moved.Contains(words)) _moved.Add(words);
            words.Opacity = lights.Words;
        }
    }
    /// <summary>The page as it was.</summary>
    internal void TakeBack() { EndOpening(); _header.ClipToBounds = true; _veils.RenderTransform = null; _pictures.Opacity = _veils.Opacity = 1; }

    /// <summary>The veils over <paramref name="cut"/>, and 2 px past it: their edge would show as a bright line along it.</summary>
    private Matrix Veiling(Rect cut) => new((cut.Width + 4) / _header.Bounds.Width, 0, 0, (cut.Height + 4) / _header.Bounds.Height, cut.X - 2, cut.Y - 2);
    /// <summary>The page's lines, one after the other: those over its picture, its right column with the third, all that is below last.</summary>
    private void ShowWords(TitleOpening opening)
    {
        void Show(Control line, int rank)
        {
            if (!_moved.Contains(line)) _moved.Add(line);
            line.Opacity = opening.Line(rank);
            if (line.RenderTransform is not TranslateTransform move) line.RenderTransform = move = new TranslateTransform();
            move.Y = opening.Lowered(rank);
        }
        var rank = 0;
        // Its progress gone keeps its room, unseen.
        foreach (var line in _top.Children) if (line.IsVisible && (!ReferenceEquals(line, _progressLine) || Resumes(_item))) Show(line, rank++);
        Show(_aside, 2);
        Show(_body, 5);
        _back.Opacity = opening.Arrow;
    }
}
