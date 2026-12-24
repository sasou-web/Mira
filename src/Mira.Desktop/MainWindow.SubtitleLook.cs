using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Aspect des sous-titres » (maquette A « Les looks », ogsas, 2026-12-24): six looks in a click, « Customize » behind
// them, in the player's menu and in Réglages; each choice on the film and in the settings at once.
public partial class MainWindow
{
    private SubtitleLookChoices? _playerLook, _settingsLook;
    private UniformGrid? _playerLooks;

    // —— In the player ——
    /// <summary>« Look », right of the Subtitles heading: their page in the menu, the look chosen focused.</summary>
    private void SubtitleLook_Click(object sender, RoutedEventArgs e)
    {
        if (_playerLook is null)
        {
            _playerLook = new SubtitleLookChoices("player", () => _settings, SubtitleLookChanged);
            SubtitleLooksHost.Child = _playerLooks = _playerLook.Looks(3, 50); SubtitleFontsHost.Child = _playerLook.Fonts(); SubtitleColorsHost.Child = _playerLook.Colors();
            SubtitleOutlinesHost.Child = _playerLook.Outlines(); SubtitleBackgroundsHost.Child = _playerLook.Backgrounds();
        }
        TracksMenu.Visibility = Visibility.Collapsed; SubtitleLookMenu.Visibility = Visibility.Visible;
        SubtitleLookImage.Source = DetailBackdrop.Source ?? HeroImage.Source; _playerLook.Behind(SubtitleLookImage.Source);
        ShowSubtitleLookPart(custom: false);
    }
    private void SubtitleCustom_Click(object sender, RoutedEventArgs e) => ShowSubtitleLookPart(custom: true);
    /// <summary>The looks, or « Customize », a page further.</summary>
    private void ShowSubtitleLookPart(bool custom)
    {
        SubtitleLooksPart.Visibility = SubtitleCustomButton.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        SubtitleCustomPart.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        SubtitleLookTitle.Text = custom ? L("Personnaliser", "Customize") : L("Aspect des sous-titres", "Subtitle look");
        var back = custom ? L("Aspect des sous-titres", "Subtitle look") : L("Audio et sous-titres", "Audio and subtitles");
        SubtitleLookBack.ToolTip = back; AutomationProperties.SetName(SubtitleLookBack, L("Retour : ", "Back: ") + back);
        ShowSubtitleLook(); ShowPlayerControls();
        Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) SubtitleLookStart()?.Focus(); }, DispatcherPriority.Input);
    }
    private bool SubtitleCustomShown => SubtitleCustomPart.Visibility == Visibility.Visible;
    /// <summary>Where the keyboard starts on the page shown: its look or its font chosen (never the size, which Enter would reset).</summary>
    private Control? SubtitleLookStart() => (SubtitleCustomShown ? SubtitleFontsHost.Child as UniformGrid : _playerLooks) is { } grid ? SubtitleLookChoices.Chosen(grid) : null;
    private void SubtitleLookBack_Click(object sender, RoutedEventArgs e)
    {
        if (SubtitleCustomShown) { ShowSubtitleLookPart(custom: false); Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) SubtitleCustomButton.Focus(); }, DispatcherPriority.Input); return; }
        SubtitleLookMenu.Visibility = Visibility.Collapsed; TracksMenu.Visibility = Visibility.Visible;
        ShowPlayerControls();
        // Back on the link that opened the page, where the keyboard was.
        Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) SubtitleLookButton.Focus(); }, DispatcherPriority.Input);
    }
    /// <summary>« Taille »: a step smaller or larger, the value itself back to the default; on the film at once, kept in Réglages.</summary>
    private void SubtitleSizeStep_Click(object sender, RoutedEventArgs e)
    {
        var steps = int.Parse(((Button)sender).Tag.ToString()!, CultureInfo.InvariantCulture);
        _settings.SubtitleSize = SubtitleStyle.Resized(_settings.SubtitleSize, steps);
        SubtitleLookChanged();
    }
    private void SubtitleLookChanged()
    {
        RestyleSubtitles(); ShowSubtitleLook(); ShowPlayerControls();
        if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
    }
    /// <summary>The page as the settings are: each choice, the size, the sample line, and what the subtitles shown cannot follow.</summary>
    private void ShowSubtitleLook()
    {
        _playerLook?.Show();
        SubtitleSizeValue.Content = _settings.SubtitleSize.ToString(Lang.Culture);
        SubtitleLookSample.Show(SubtitleStyle.Drawn(_settings), SubtitleLookChoices.Sample, .5);
        var limits = SubtitleStyle.Limits(_mpv?.PictureSubtitles == true, _converted?.Stream.Burned is not null);
        SubtitleLookLimits.Text = limits ?? ""; SubtitleLookLimits.Visibility = limits is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // —— In Réglages ——
    /// <summary>The saved look in the page: the choices built the first time, as the player's.</summary>
    private void ShowSubtitleStyle()
    {
        if (_settingsLook is null)
        {
            _settingsLook = new SubtitleLookChoices("settings", () => _settings, SubtitleSettingChanged);
            SubtitleLooksSetting.Child = _settingsLook.Looks(6, 62); SubtitleColorLine.Control = _settingsLook.Colors();
            SubtitleOutlineLine.Control = _settingsLook.Outlines(); SubtitleBackgroundLine.Control = _settingsLook.Backgrounds();
            foreach (var (position, label) in SubtitleStyle.Heights) SubtitleHeightChoice.Items.Add(new ComboBoxItem { Content = label, Tag = position.ToString(CultureInfo.InvariantCulture) });
            foreach (var font in SubtitleFont.All) SubtitleFontChoice.Items.Add(new ComboBoxItem { Content = font.Label, Tag = font.Name, FontFamily = SubtitleSample.Family(font) });
        }
        _settingsLook.Behind(HeroImage.Source); SubtitlePreviewImage.Source = HeroImage.Source;
        SubtitleHeightChoice.SelectedItem = SubtitleHeightChoice.Items.OfType<ComboBoxItem>().First(x => (string)x.Tag == SubtitleStyle.Height(_settings.SubtitleHeight).ToString(CultureInfo.InvariantCulture));
        ShowSubtitleChoices();
    }
    private void ShowSubtitleChoices()
    {
        _settingsLook?.Show(); SubtitleBoldCheck.IsChecked = _settings.SubtitleBold;
        _showingSubtitleFont = true; try { SelectChoice(SubtitleFontChoice, SubtitleFont.Of(_settings.SubtitleFont).Name); } finally { _showingSubtitleFont = false; }
        PreviewSubtitles();
    }
    private bool _showingSubtitleFont;
    private void SubtitleFont_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_showingSubtitleFont || Choice(SubtitleFontChoice) is not { Length: > 0 } font) return;
        _settings.SubtitleFont = font; SubtitleSettingChanged();
    }
    private void SubtitleBold_Click(object sender, RoutedEventArgs e) { _settings.SubtitleBold = SubtitleBoldCheck.IsChecked == true; SubtitleSettingChanged(); }
    /// <summary>A look, or a part of one: on a film playing small and in the settings at once; the size and the height follow with the page's other settings.</summary>
    private void SubtitleSettingChanged()
    {
        RestyleSubtitles(); ShowSubtitleChoices(); ShowPlaybackStates();
        if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
    }
    private void SubtitleSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (SubtitleSizeLabel is null) return; SubtitleSizeLabel.Text = $"{e.NewValue:0}"; PreviewSubtitles(); }
    private void SubtitleHeight_Changed(object sender, SelectionChangedEventArgs e) => PreviewSubtitles();
    private int SubtitleHeight() => int.TryParse(Choice(SubtitleHeightChoice), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height) ? height : 100;
    /// <summary>The preview as mpv draws a plain text subtitle, at its height (mpv's sub-pos, a share of the picture's height).</summary>
    private void PreviewSubtitles()
    {
        if (SubtitlePreview is null || SubtitleHeightChoice is null) return;
        SubtitlePreview.Show(SubtitleStyle.Drawn(_settings, (int)SubtitleSizeSlider.Value), SubtitleLookChoices.Sample, .72);
        SubtitlePreview.Margin = new Thickness(20, 0, 20, 20 + (100 - SubtitleHeight()) / 100.0 * 165);
    }

    /// <summary>
    /// The subtitles' size and style given again to the playing mpv (Réglages or ⋮ changed them): seen at once, never only
    /// at the next film; the small window's scale and the lift over the bar set again over them.
    /// </summary>
    private void RestyleSubtitles()
    {
        if (_mpv is not { } mpv) return;
        mpv.StyleSubtitles(_settings); SizePipSubtitles(); LiftPipSubtitles(again: true); LiftSubtitlesOverBar(again: true);
    }
}
