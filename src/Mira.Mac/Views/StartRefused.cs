using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// All Mira shows when macOS refuses its folder (another account's, a disk that is full or read only): what to look at,
/// and the folder. Nothing else can open, neither the settings nor the session: closing it ends Mira.
/// </summary>
public sealed class StartRefused : Window
{
    public StartRefused(string folder)
    {
        Title = "Mira"; Width = 520; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Black;
        var text = Ui.Text(L("macOS refuse à Mira l’accès à son dossier. Vérifie que ce dossier est bien à toi, qu’il n’est pas en lecture seule et qu’il reste de la place sur le disque, puis rouvre Mira.",
            "macOS denies Mira access to its folder. Check that the folder is yours, that it isn’t read-only and that the disk isn’t full, then open Mira again."), 14, color: Ui.TextBody);
        text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 21;
        var where = Ui.Text(folder, 12, color: Ui.Muted); where.TextWrapping = TextWrapping.Wrap;
        var quit = Ui.Action(L("Quitter", "Quit"), null, "primary", Close);
        var show = Ui.Action(L("Montrer dans le Finder", "Show in Finder"), "folder", "", () => Show(folder)); show.IsVisible = OperatingSystem.IsMacOS();
        var actions = Ui.Row(12, quit, show); actions.Margin = new Thickness(0, 8, 0, 0);
        Content = new Border { Padding = new Thickness(32, 28), Child = Ui.Column(12, Ui.Heading(L("Mira ne peut pas s’ouvrir", "Mira can’t open"), 22, 1), text, where, actions) };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Opened += (_, _) => quit.Focus();
    }
    /// <summary>The folder selected in the Finder, whose « Get Info » says whose it is.</summary>
    private static void Show(string folder)
    {
        try { using var _ = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", folder } }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
