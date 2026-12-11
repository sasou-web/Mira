using System.Windows;
using System.Windows.Controls;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// The library's grid of posters (Films, Séries, a library, a search, Accueil's « Recently added »), as tall as all of its
/// titles (<see cref="Count"/>) with only the cards near the screen in it (<see cref="GridWindow"/>, MainWindow.GridMore.cs):
/// each card says which title it stands for (<see cref="IndexProperty"/>) and lies at that title's place, rows of
/// <see cref="Columns"/> cards <see cref="Pitch"/> apart. A grid of 5,000 films made every card a control (2026-12-11, the
/// Dell): 1.6 GB, and every input waited behind them. Its children stay in the titles' order: Tab, the arrows
/// (<see cref="Accessible.ArrowKeysProperty"/>) and screen readers go from one to the next as on the page.
/// </summary>
public sealed class PosterGrid : Panel
{
    /// <summary>The title a card stands for: its place in the grid.</summary>
    public static readonly DependencyProperty IndexProperty = DependencyProperty.RegisterAttached("Index", typeof(int), typeof(PosterGrid), new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static int GetIndex(UIElement element) => (int)element.GetValue(IndexProperty);
    public static void SetIndex(UIElement element, int value) => element.SetValue(IndexProperty, value);

    /// <summary>Columns and a card's width for the grid's width (MainWindow.PosterLayout, at the density chosen).</summary>
    public Func<double, (int Columns, double Width)>? Shape { get; set; }
    /// <summary>The space right of each card, part of its slot (its margin: the grid's own right margin takes the last one's back).</summary>
    public double Gap { get; set; } = 22;

    /// <summary>The titles of the grid, with or without their card.</summary>
    public int Count
    {
        get;
        set { if (field == value) return; field = value; InvalidateMeasure(); }
    }
    /// <summary>The grid's shape at its last layout (0 columns: never laid out).</summary>
    public int Columns { get; private set; }
    public double CardWidth { get; private set; }
    /// <summary>From a row's top to the next one's: a card's whole height, its margin below included.</summary>
    public double Pitch { get; private set; }

    /// <summary>Asked for when the grid's columns or card width change: the cards it holds are then sized again by it.</summary>
    public event Action? ShapeChanged;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : ActualWidth;
        if (width >= 200 && Shape is { } shape)
        {
            var (columns, card) = shape(width);
            if (columns != Columns || Math.Abs(card - CardWidth) > .01) { (Columns, CardWidth) = (columns, card); ShapeChanged?.Invoke(); }
        }
        var slot = CardWidth > 0 ? CardWidth + Gap : double.PositiveInfinity;
        double tallest = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child is MediaCard poster && CardWidth > 0) poster.Resize(CardWidth);
            child.Measure(new Size(slot, double.PositiveInfinity));
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }
        // Every poster is as tall: the one measured, else as MediaCard lays one out (no card yet: a page found again far down).
        if (tallest > 0) Pitch = tallest; else if (CardWidth > 0) Pitch = MediaCard.PosterPitch(CardWidth);
        if (Columns <= 0) return new Size(0, tallest);
        return new Size(double.IsFinite(available.Width) ? available.Width : Columns * slot, GridWindow.Height(Count, Columns, Pitch));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Math.Max(1, Columns); var slot = CardWidth > 0 ? CardWidth + Gap : 0;
        var at = 0;
        foreach (UIElement child in InternalChildren)
        {
            // A card without its place (never so in Mira): after the one before it.
            var index = GetIndex(child); if (index < 0) index = at;
            at = index + 1;
            child.Arrange(new Rect(index % columns * slot, index / columns * Pitch, child.DesiredSize.Width, child.DesiredSize.Height));
        }
        return final;
    }
}
