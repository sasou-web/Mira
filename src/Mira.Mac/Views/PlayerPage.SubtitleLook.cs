using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Look » of the audio and subtitles menu, as on Windows (MainWindow.SubtitleLook.cs; maquette A « Les looks », ogsas,
// 2026-12-24): the six looks and the size, then « Customize »; on the film and in the settings at once.
public sealed partial class PlayerPage
{
    private enum LookPage { None, Looks, Custom }
    private LookPage _look;
    /// <summary>The film's picture behind the looks, asked once per title.</summary>
    private (string Item, IImage? Picture)? _lookPicture;
    /// <summary>« Look »: its page in the menu, as the subtitle search; <paramref name="custom"/>: « Customize » behind it (also for the self-check).</summary>
    public void OpenSubtitleLook(bool custom = false) { _look = custom ? LookPage.Custom : LookPage.Looks; RefreshMenus(); }

    private Control SubtitleLookMenu()
    {
        var custom = _look == LookPage.Custom; var settings = _shell.Settings;
        var menu = new StackPanel { Width = 320 };
        var back = Ui.IconButton("back", custom ? L("Retour à l’aspect des sous-titres", "Back to the subtitle look") : L("Retour aux pistes", "Back to the tracks"), () => { _look = custom ? LookPage.Looks : LookPage.None; RefreshMenus(); }, "player", 15);
        back.Width = back.Height = 32;
        var title = new TextBlock { Text = custom ? L("Personnaliser", "Customize") : L("Aspect des sous-titres", "Subtitle look"), FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 32, 0) };
        var header = new DockPanel { Margin = new Thickness(4, 4, 4, 8) };
        DockPanel.SetDock(back, Dock.Left); header.Children.Add(back); header.Children.Add(title);
        menu.Children.Add(header);
        var sample = new SubtitleSample { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
        void Now() => sample.Show(SubtitleStyle.Drawn(settings), SubtitleLookChoices.Sample, .5);
        void Changed() { Now(); StyleSubtitles(); _shell.Profile.SaveSettings(settings); }
        var choices = new SubtitleLookChoices("player", settings, Changed);
        var picture = new Image { Stretch = Stretch.UniformToFill, Opacity = .62 };
        if (custom)
        {
            Now();
            menu.Children.Add(new Border { Height = 76, Margin = new Thickness(4, 0, 4, 4), CornerRadius = Ui.RadiusControl, ClipToBounds = true, Background = SubtitleLookChoices.Scene(), Child = new Panel { Children = { picture, sample } } });
            var font = MenuHeading(L("Police", "Font")); font.Margin = new Thickness(12, 8, 12, 6); menu.Children.Add(font);
            var fonts = choices.Fonts(); fonts.Margin = new Thickness(4, 0, 4, 4); menu.Children.Add(fonts);
            menu.Children.Add(LookLine(L("Couleur", "Color"), choices.Colors())); menu.Children.Add(LookLine(L("Contour", "Outline"), choices.Outlines())); menu.Children.Add(LookLine(L("Fond", "Background"), choices.Backgrounds()));
        }
        else
        {
            var looks = choices.Looks(3, 50); looks.Margin = new Thickness(4, 0); menu.Children.Add(looks);
            var rule = MenuRule(); rule.Margin = new Thickness(4, 6); menu.Children.Add(rule);
        }
        menu.Children.Add(SubtitleSizeLine(Changed));
        if (!custom) menu.Children.Add(CustomizeButton());
        // Only for subtitles in pictures: what they cannot follow.
        if (SubtitleStyle.Limits(_mpv?.PictureSubtitles == true, _converted?.Stream.Burned is not null) is { } limits)
            menu.Children.Add(new TextBlock { Text = limits, FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 8) });
        _ = BehindLookAsync(found => { choices.Behind(found); picture.Source = found; if (found is not null && picture.Parent is Panel) ((Border)picture.Parent.Parent!).Background = Ui.Raised; });
        return menu;
    }
    private async Task BehindLookAsync(Action<IImage?> show)
    {
        if (_session.Item is not { } item || _shell.Session is not { } session) return;
        if (_lookPicture is { } known && known.Item == item.Id) { show(known.Picture); return; }
        try { var picture = await session.Images.BackdropAsync(item, 640); _lookPicture = (item.Id, picture); show(picture); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>« Customize »: a page further, what it holds said on its right.</summary>
    private Button CustomizeButton()
    {
        var next = new Icon("next", 13) { Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        var row = new DockPanel();
        DockPanel.SetDock(next, Dock.Right); row.Children.Add(next);
        row.Children.Add(new TextBlock { Text = L("Personnaliser", "Customize"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = L("Police, couleur, contour, fond", "Font, color, outline, background"), FontSize = 12, FontWeight = FontWeight.Normal, Foreground = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Content = row, Classes = { "menurow" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8), MinHeight = 38 };
        AutomationProperties.SetName(button, L("Personnaliser les sous-titres", "Customize the subtitles"));
        button.Click += (_, _) => OpenSubtitleLook(custom: true);
        return button;
    }
    private static DockPanel LookLine(string name, Control control)
    {
        var line = new DockPanel { Margin = new Thickness(12, 4, 4, 4), MinHeight = 42 };
        control.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(control, Dock.Right); line.Children.Add(control);
        line.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return line;
    }
    /// <summary>« Taille »: a step smaller or larger, the value itself back to the default.</summary>
    private DockPanel SubtitleSizeLine(Action changed)
    {
        var settings = _shell.Settings; Button? value = null;
        value = Chip(settings.SubtitleSize.ToString(Lang.Culture), L("Taille des sous-titres par défaut", "Default subtitle size"), false, () => Resize(0));
        void Resize(int steps) { settings.SubtitleSize = SubtitleStyle.Resized(settings.SubtitleSize, steps, 24, 64); value!.Content = settings.SubtitleSize.ToString(Lang.Culture); changed(); }
        return DelayLine(L("Taille", "Size"), value, x => Resize((int)x), 1, L("Sous-titres plus petits", "Smaller subtitles"), L("Sous-titres plus grands", "Larger subtitles"));
    }
}
