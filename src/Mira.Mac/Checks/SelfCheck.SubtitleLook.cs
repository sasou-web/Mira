using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>« Look » in the player: a look in a click, on the film and in the settings; « Customize » a page further, its font given to mpv from Mira's own files.</summary>
    private static async Task SubtitleLookAsync(MainWindow window, PlayerPage player, Playback.MpvPlayer engine, string output, Action<bool, string, string> check)
    {
        var settings = window.Settings; var before = (settings.SubtitleFont, settings.SubtitleColor, settings.SubtitleOutline, Back: SubtitleStyle.Background(settings), settings.SubtitleBold, settings.SubtitleSize);
        var lines = Path.Combine(output, "subtitle-look.srt");
        await File.WriteAllTextAsync(lines, "1\n00:00:00,000 --> 00:10:00,000\nEncore un épisode ?\n");
        engine.TryCommand("sub-add", lines, "select"); var track = engine.Get("sid");
        var flyout = (Flyout)player.TracksButton.Flyout!;
        player.ShowControlsForCheck(); flyout.ShowAt(player.TracksButton); await Task.Delay(300); player.OpenSubtitleLook(); await Task.Delay(500);
        Button? Named(string name) => (flyout.Content as Control)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => AutomationProperties.GetName(x)?.StartsWith(name, StringComparison.Ordinal) == true);
        int Chosen() => (flyout.Content as Control)?.GetVisualDescendants().OfType<Button>().Count(x => x.Classes.Contains("sublook") && x.Classes.Contains("on")) ?? 0;
        void Press(string name) => Named(name)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string Said() => $"{engine.Get("sub-font")} {engine.Get("sub-color")} gras {engine.Get("sub-bold")} contour {engine.Get("sub-outline-size") ?? engine.Get("sub-border-size")} fond {engine.Get("sub-back-color")}";
        double Edge() => double.TryParse(engine.Get("sub-outline-size") ?? engine.Get("sub-border-size"), CultureInfo.InvariantCulture, out var edge) ? edge : -1;
        var looks = SubtitleLook.All.ToDictionary(x => x.Name);
        Press(looks["Outline"].Label); await Task.Delay(400); var outline = Said();
        var thick = engine.Get("sub-bold") == "yes" && Math.Abs(Edge() - 3.0 * settings.SubtitleSize / SubtitleStyle.DefaultSize) < .02 && SubtitleLook.Of(settings) == looks["Outline"] && Chosen() == 1;
        ScreenColour(Path.Combine(output, "08f-subtitle-look.png"));
        Press(looks["BlackBox"].Label); await Task.Delay(400); var boxed = Said();
        var black = engine.Get("sub-back-color") == SubtitleStyle.BlackBox && engine.Get("sub-bold") == "no" && Chosen() == 1;
        check(thick && black && flyout.Content is Control page && Unnamed(page).Count == 0, "lecteur : un aspect des sous-titres en un clic, sur le film aussitôt", $"contour : {outline} ; fond noir : {boxed} ; choisis {Chosen()}");
        Press(looks["Typewriter"].Label); player.OpenSubtitleLook(custom: true); await Task.Delay(500);
        var fonts = engine.Get("options/sub-fonts-dir") ?? engine.Get("sub-fonts-dir") ?? "";
        var written = Directory.Exists(fonts) && SubtitleFont.All.SelectMany(x => x.Files).All(x => File.Exists(Path.Combine(fonts, x)));
        ScreenColour(Path.Combine(output, "08f-subtitle-customize.png"));
        Press("Serif"); await Task.Delay(300);
        check(written && engine.Get("sub-font") == "PT Serif" && settings.SubtitleFont == "Serif" && SubtitleLook.Of(settings) is null && flyout.Content is Control custom && Unnamed(custom).Count == 0,
            "lecteur : « Personnaliser », la police de Mira donnée au lecteur", $"{Said()} ; polices {fonts}, écrites {written}");
        flyout.Hide(); engine.TryCommand("sub-remove", track!);
        (settings.SubtitleFont, settings.SubtitleColor, settings.SubtitleOutline, _, settings.SubtitleBold, settings.SubtitleSize) = before; SubtitleStyle.SetBackground(settings, before.Back);
        player.StyleSubtitles(); window.Profile.SaveSettings(settings);
    }

    /// <summary>The same look in Settings: a look changes the font and the bold shown under « Customize », and the line says it.</summary>
    private static async Task SubtitleLookSettingsAsync(MainWindow window, SettingsPage page, Action<string> capture, Action<bool, string, string> check)
    {
        page.Show("playback"); await Task.Delay(300);
        SettingFold Fold(string key) { var name = SettingTexts.Of(key, mac: true).Name; return page.GetLogicalDescendants().OfType<SettingFold>().First(x => x.Title == name); }
        var settings = window.Settings; var look = Fold("subtitle-look"); var custom = Fold("subtitle-customize"); look.IsExpanded = custom.IsExpanded = true; await Task.Delay(200);
        page.PageScroll.Offset = new(0, page.PageScroll.Offset.Y + (look.TranslatePoint(default, page.PageScroll)?.Y ?? 0) - 12); await Task.Delay(300);
        Button Look(string name) => look.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x)?.StartsWith(SubtitleLook.All.First(y => y.Name == name).Label, StringComparison.Ordinal) == true && x.Classes.Contains("sublook"));
        var font = custom.GetVisualDescendants().OfType<ComboBox>().First(); var first = font.SelectedIndex;
        Look("Typewriter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(300);
        var typed = (font.SelectedItem as ComboBoxItem)?.Tag as string; var state = look.State;
        capture("07n-settings-subtitle-look");
        Look("Classic").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(200);
        check(typed == "Typewriter" && state == SubtitleLook.All[^1].Label + ", " + settings.SubtitleSize && font.SelectedIndex == first && SubtitleLook.Of(settings) == SubtitleLook.All[0], "réglages : un aspect des sous-titres change la police montrée dessous", $"police {typed}, ligne « {state} »");

        // The size dragged from one end to the other: written once it rests, never at each step (a save waits for the disk).
        var slider = look.GetLogicalDescendants().OfType<Slider>().First(); var size = settings.SubtitleSize; var file = Path.Combine(window.Profile.DirectoryPath, "settings.json");
        string Saved() => System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "\"subtitleSize\"\\s*:\\s*(\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
        window.Profile.SaveSettings(settings); var before = Saved(); var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var step = 24; step <= 64; step += 2) slider.Value = step;
        var took = clock.ElapsedMilliseconds; var during = Saved(); var rested = await Until(() => Saved() == "64", 3);
        slider.Value = size; look.IsExpanded = custom.IsExpanded = false; page.Show("general"); await Task.Delay(100);
        check(during == before && rested && Saved() == $"{size}", "réglages : la taille des sous-titres écrite une fois le curseur posé, ou en quittant la page", $"{before}, pendant {during} ({took} ms), posé {rested}, page quittée {Saved()}");
        page.Show("playback"); await Task.Delay(200);
    }
}
