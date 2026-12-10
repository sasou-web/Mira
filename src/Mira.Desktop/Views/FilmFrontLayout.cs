using System.Windows;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>A film's first screen, its values for MainWindow.xaml (<see cref="FilmFront"/>).</summary>
public static class FilmFrontLayout
{
    /// <summary>The right column on the page's own right margin, as high above the picture's bottom.</summary>
    public static Thickness Aside { get; } = new(0, 0, FilmFront.AsideMargin, FilmFront.AsideMargin);
}
