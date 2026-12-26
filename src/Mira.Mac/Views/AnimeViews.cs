using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// AniList's or MyAnimeList's sign, drawn as its letters on its own colour (no logo file, no picture asked to the site),
/// as on Windows: the brand's colours, so the only ones here that are not Mira's palette.
/// </summary>
public sealed class SiteMark : Border
{
    private static readonly IBrush AniList = Ui.Brush("#0B1622"), AniListL = Ui.Brush("#3DB4F2"), Mal = Ui.Brush("#2E51A2"), White = Ui.Brush("#FFFFFF");

    public SiteMark(string site, double size)
    {
        Width = Height = size; CornerRadius = new CornerRadius(size * .24); VerticalAlignment = VerticalAlignment.Center;
        Background = site == AnimeSites.Mal ? Mal : AniList;
        // The whole word on a large mark; one or two letters stay readable on a small one.
        var text = new TextBlock { FontSize = site == AnimeSites.Mal ? size * .35 : size * .5, FontWeight = FontWeight.ExtraBold, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (site == AnimeSites.Mal) text.Text = "MAL";
        else text.Inlines = [new Run("A"), new Run("L") { Foreground = AniListL }];
        Child = text;
        AutomationProperties.SetName(this, AnimeSites.Name(site));
    }

    /// <summary>The marks of <paramref name="sites"/>, side by side.</summary>
    public static StackPanel Row(IEnumerable<string> sites, double size)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = size * .22 };
        foreach (var site in sites) row.Children.Add(new SiteMark(site, size));
        return row;
    }
}

/// <summary>The small pieces « Anime lists » shares between Réglages, Discover and a title's page.</summary>
public static class AnimeUi
{
    /// <summary>
    /// A button of these screens: pressed again while what it asked is under way, nothing. Not switched off meanwhile: the
    /// keyboard would leave it. <paramref name="of"/>: whose it is, for VoiceOver (« Undo · Frieren… »).
    /// </summary>
    public static Button Button(string classes, string? icon, string text, string id, Func<Task> act, string? of = null, double glyph = 15)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (icon is not null) content.Children.Add(new Icon(icon, glyph) { VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        button.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        AutomationProperties.SetName(button, of is null ? text : text + " · " + of); AutomationProperties.SetAutomationId(button, id);
        var busy = false;
        button.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            try { await act(); } finally { busy = false; }
        };
        return button;
    }
    public static T Docked<T>(T control, Dock side) where T : Control { DockPanel.SetDock(control, side); return control; }

    /// <summary>What a list asks, on the warnings' own surface: its lead in bold, the rest, its button.</summary>
    public static Border Banner(string lead, string text, Button? action)
    {
        var words = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Foreground = Ui.WarningText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Inlines = [new Run(lead) { FontWeight = FontWeight.Bold }] };
        if (text.Length > 0) words.Inlines.Add(new Run(" " + text));
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var row = new DockPanel { Children = { Docked(new Icon("warning", 18) { Foreground = Ui.Warning, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }, Dock.Left) } };
        if (action is not null) row.Children.Add(Docked(action, Dock.Right));
        row.Children.Add(words);
        return new Border { Background = Ui.WarningSurface, BorderBrush = Ui.WarningLine, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(20, 16, 16, 16), Child = row };
    }

    /// <summary>Where the keyboard is in <paramref name="root"/>, about to be drawn again, then the keyboard back there (<see cref="KeyboardPlace"/>).</summary>
    public static KeyboardPlace? Held(Control root) =>
        root.IsKeyboardFocusWithin && TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is Control focused && Stops(root).IndexOf(focused) is >= 0 and var place
            ? new(AutomationProperties.GetAutomationId(focused), place) : null;
    public static void Hold(Control root, KeyboardPlace? held)
    {
        if (held is not { } was) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var there = Stops(root);
            if (was.In([.. there.Select(AutomationProperties.GetAutomationId)]) is >= 0 and var place) there[place].Focus();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }
    private static List<Control> Stops(Control root) =>
        [.. root.GetLogicalDescendants().OfType<Control>().Where(x => x is Avalonia.Controls.Button or ToggleSwitch or TextBox && x.IsEffectivelyVisible && x.IsEffectivelyEnabled)];

    /// <summary>
    /// An anime of « My list »: its cover (its site's, through the Jellyfin server), how much of it was watched along its
    /// bottom, its name and one line under it. The look and the size of Discover's cards.
    /// </summary>
    public static Button Poster(AnimeCard card, string line, Images? images, Action<Button> open)
    {
        var name = card.Title.Name;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var placeholder = new ClampedText { Text = name, FontSize = 13, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxLines = 4, TextTrimming = TextTrimming.WordEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
        var frame = new Grid { ClipToBounds = true, Children = { placeholder, image } };
        if (MyList.Share(card) is > 0 and < 1 and var share) frame.Children.Add(new ProgressLine { Value = share, Height = 4, Margin = new Thickness(8, 0, 8, 8), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false });
        var ring = Cards.Ring(Ui.RadiusCard.TopLeft); frame.Children.Add(ring);
        var art = new Border { CornerRadius = Ui.RadiusCard, ClipToBounds = true, Child = frame, Background = Ui.Raised };
        var caption = Ui.Column(2,
            new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeight.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            new TextBlock { Text = line, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        var button = new Button { Content = new StackPanel { Spacing = 10, Width = 168, Children = { new AspectBox(1 / 1.48) { Child = art }, caption } }, Classes = { "card" } };
        Cards.Hover(button, ring, [placeholder, image]);
        button.Click += (_, _) => open(button);
        AutomationProperties.SetName(button, line.Length > 0 ? $"{name}, {line}" : name);
        ToolTip.SetTip(button, name);
        if (images is not null) Ui.LoadWhenVisible(button, image, () => images.AnimeAsync(card.Title.Cover, 360));
        return button;
    }
}
