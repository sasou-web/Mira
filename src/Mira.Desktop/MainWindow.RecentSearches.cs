using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;
using static Mira.Core.Lang;

namespace Mira.Desktop;

/// <summary>
/// Recherche before its first letter: this account's last searches as chips under the field (point 18, mock-up B « The
/// chips », 2026-12-02), the invitation still below. Kept in the account's library cache (<see cref="RecentSearches"/>),
/// on Enter in the field or a result opened from the search; never at each letter.
/// </summary>
public partial class MainWindow
{
    private List<string> _recentSearches = [];
    /// <summary>The cache the list was read from: another account's (or none) reads it again.</summary>
    private LibraryStore? _recentSearchesOf;

    private List<string> RecentSearchList()
    {
        if (!ReferenceEquals(_recentSearchesOf, _store))
        {
            _recentSearchesOf = _store;
            try { _recentSearches = _store?.RecentSearches() ?? []; }
            catch (Exception ex) when (IsExpected(ex)) { _recentSearches = []; }
        }
        return _recentSearches;
    }
    private void KeepRecentSearches(List<string> list)
    {
        _recentSearches = list;
        if (_store is not { } store) return;
        _ = Task.Run(() => { try { store.SaveRecentSearches(list); } catch (Exception ex) when (IsExpected(ex)) { } });
    }
    /// <summary>The search in the field kept, the newest first: Enter in it, or a result opened from the search page.</summary>
    private void RememberSearch()
    {
        if (_catalog.View != "search" || SearchBox.Text.Trim() is not { Length: > 0 } text) return;
        KeepRecentSearches(RecentSearches.Add(RecentSearchList(), text));
    }

    /// <summary>The row, only while the page waits for a search and something is kept; the field's margin closes up over it.</summary>
    private void RenderRecentSearches(string search)
    {
        var list = _catalog.AwaitsSearch(search) ? RecentSearchList() : [];
        RecentSearchRow.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchField.Margin = new Thickness(0, 0, 0, list.Count > 0 ? 16 : 30);
        if (list.Count == 0) { RecentSearchChips.Children.Clear(); return; }
        RecentSearchHeading.Text = RecentSearches.Heading;
        var shown = RecentSearchChips.Children.OfType<Button>().Select(x => x.Tag as string).Where(x => x is not null).ToList();
        if (shown.SequenceEqual(list)) return;
        var focused = RecentSearchChips.IsKeyboardFocusWithin;
        RecentSearchChips.Children.Clear();
        foreach (var entry in list) RecentSearchChips.Children.Add(RecentChip(entry));
        // « Clear »: the end of the list, quieter, its cross before the word.
        var clear = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-2, 0, 0, 4), FontSize = 13, Foreground = Palette.Get("Muted") };
        Motion.SetRadius(clear, Palette.Popover);
        var words = new StackPanel { Orientation = Orientation.Horizontal };
        words.Children.Add(new Icon { Kind = "close", Width = 11, Height = 11, Foreground = Palette.Get("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        words.Children.Add(new TextBlock { Text = RecentSearches.Clear, VerticalAlignment = VerticalAlignment.Center });
        clear.Content = words;
        AutomationProperties.SetName(clear, RecentSearches.ClearSaid);
        clear.Click += (_, _) => { KeepRecentSearches([]); RenderRecentSearches(SearchBox.Text.Trim()); SearchBox.Focus(); };
        RecentSearchChips.Children.Add(clear);
        if (focused && RecentSearchChips.Children.OfType<Button>().FirstOrDefault() is { } first) first.Focus();
    }

    /// <summary>A kept search as the genres' chip: a click searches it again (first again), right click or Delete takes it out.</summary>
    private Button RecentChip(string entry)
    {
        var text = TruncationTip.Attach(new TextBlock { Text = entry, MaxWidth = 214 - 32, TextTrimming = TextTrimming.CharacterEllipsis });
        var chip = new Button { Content = text, Tag = entry, Style = (Style)FindResource("Quiet"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 4), FontSize = 13 };
        Motion.SetRadius(chip, Palette.Popover);
        AutomationProperties.SetName(chip, RecentSearches.Again(entry));
        chip.Click += (_, _) =>
        {
            KeepRecentSearches(RecentSearches.Add(RecentSearchList(), entry));
            SearchBox.Text = entry; SearchBox.CaretIndex = entry.Length; SearchBox.Focus();
        };
        var remove = new MenuItem { Header = RecentSearches.RemoveLabel };
        remove.Click += (_, _) => RemoveRecentSearch(entry);
        chip.ContextMenu = new ContextMenu { Items = { remove } };
        chip.PreviewKeyDown += (_, e) => { if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; RemoveRecentSearch(entry); } };
        return chip;
    }
    private void RemoveRecentSearch(string entry)
    {
        var at = RecentSearchChips.Children.OfType<Button>().ToList().FindIndex(x => x.Tag as string == entry);
        KeepRecentSearches(RecentSearches.Remove(RecentSearchList(), entry));
        RenderRecentSearches(SearchBox.Text.Trim());
        // The keyboard stays in the row, on the chip that took its place, else back in the field.
        if (RecentSearchRow.Visibility == Visibility.Visible && RecentSearchChips.Children.OfType<Button>().ElementAtOrDefault(Math.Max(0, at)) is { } next) next.Focus();
        else SearchBox.Focus();
    }
}
