using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// Recherche before its first letter: this account's last searches as chips under the field, as on Windows (point 18,
/// mock-up B « The chips »; MainWindow.RecentSearches.cs). Kept in the account's library cache (<see cref="RecentSearches"/>),
/// on Return in the field or a result opened from the search; never at each letter.
/// </summary>
public sealed partial class BrowsePage
{
    private readonly WrapPanel _recentChips = new() { ItemSpacing = 8, LineSpacing = 4 };
    private DockPanel? _recentRow;
    private Control? _searchField;
    private List<string>? _recent;

    private List<string> RecentList()
    {
        if (_recent is null)
        {
            try { _recent = Shell.Session?.Store.RecentSearches() ?? []; }
            catch (Exception ex) when (Errors.Expected(ex)) { _recent = []; }
        }
        return _recent;
    }
    private void KeepRecent(List<string> list)
    {
        _recent = list;
        if (Shell.Session?.Store is not { } store) return;
        _ = Task.Run(() => { try { store.SaveRecentSearches(list); } catch (Exception ex) when (Errors.Expected(ex)) { } });
    }
    /// <summary>The search in the field kept, the newest first: Return in it, or a result opened from it.</summary>
    private void RememberSearch()
    {
        if (_kind != BrowseKind.Search || (_search.Text?.Trim() ?? "") is not { Length: > 0 } text) return;
        KeepRecent(RecentSearches.Add(RecentList(), text));
    }
    /// <summary>A result of the search opened: its words kept first.</summary>
    private void OpenFound(MediaItem item) { RememberSearch(); Shell.Open(item, searched: _kind == BrowseKind.Search); }

    /// <summary>Under the field: a clock and « Recent searches », then the chips, then « Clear »; the next line under the first chip.</summary>
    private Control RecentRow()
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        heading.Children.Add(new Icon("clock", 15) { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
        heading.Children.Add(new TextBlock { Text = RecentSearches.Heading, FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(heading, Dock.Left);
        _recentChips.AddHandler(KeyDownEvent, (_, e) =>
        {
            // ← and → from one chip to the next, as on Windows (Accessible.ArrowKeys).
            if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None) return;
            var chips = _recentChips.Children.OfType<Button>().ToList();
            var at = chips.FindIndex(x => x.IsFocused);
            if (at < 0) return;
            var next = Math.Clamp(at + (e.Key == Key.Right ? 1 : -1), 0, chips.Count - 1);
            chips[next].Focus(NavigationMethod.Directional); e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _recentRow = new DockPanel { Margin = new Thickness(0, 0, 0, 26), IsVisible = false, Children = { heading, _recentChips } };
        return _recentRow;
    }

    /// <summary>The row only while the page waits for a search and something is kept; the field's margin closes up over it.</summary>
    private void ShowRecent(bool waiting)
    {
        if (_recentRow is null) return;
        var list = waiting ? RecentList() : [];
        _recentRow.IsVisible = list.Count > 0;
        if (_searchField is not null) _searchField.Margin = new Thickness(0, 0, 0, list.Count > 0 ? 16 : 22);
        if (list.Count == 0) { _recentChips.Children.Clear(); return; }
        if (_recentChips.Children.OfType<Button>().Select(x => x.Tag as string).Where(x => x is not null).SequenceEqual(list)) return;
        var focused = _recentChips.IsKeyboardFocusWithin;
        _recentChips.Children.Clear();
        foreach (var entry in list) _recentChips.Children.Add(RecentChip(entry));
        var clear = new Button { Classes = { "chip", "genre" }, Foreground = Ui.Muted, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new Icon("close", 11) { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = RecentSearches.Clear, VerticalAlignment = VerticalAlignment.Center } } } };
        clear.Margin = new Thickness(-2, 0, 0, 0);
        Avalonia.Automation.AutomationProperties.SetName(clear, RecentSearches.ClearSaid);
        clear.Click += (_, _) => { KeepRecent([]); ShowRecent(true); _search.Focus(); };
        _recentChips.Children.Add(clear);
        if (focused && _recentChips.Children.OfType<Button>().FirstOrDefault() is { } first) first.Focus(NavigationMethod.Tab);
    }

    /// <summary>A kept search as a genre's chip: a click searches it again (first again), right click or Delete takes it out.</summary>
    private Button RecentChip(string entry)
    {
        var chip = new Button { Classes = { "chip", "genre" }, Tag = entry, Content = new TextBlock { Text = entry, MaxWidth = 214 - 32, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis } };
        ToolTip.SetTip(chip, entry.Length > 24 ? entry : null);
        Avalonia.Automation.AutomationProperties.SetName(chip, RecentSearches.Again(entry));
        chip.Click += (_, _) => { KeepRecent(RecentSearches.Add(RecentList(), entry)); _search.Text = entry; _search.CaretIndex = entry.Length; _search.Focus(); };
        Ui.MenuOn(chip, () => { var remove = new MenuItem { Header = RecentSearches.RemoveLabel }; remove.Click += (_, _) => RemoveRecent(entry); return new ContextMenu { Items = { remove } }; });
        chip.KeyDown += (_, e) => { if (e.Key is Key.Delete or Key.Back && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; RemoveRecent(entry); } };
        return chip;
    }
    private void RemoveRecent(string entry)
    {
        var at = _recentChips.Children.OfType<Button>().ToList().FindIndex(x => x.Tag as string == entry);
        KeepRecent(RecentSearches.Remove(RecentList(), entry));
        ShowRecent(true);
        if (_recentRow?.IsVisible == true && _recentChips.Children.OfType<Button>().ElementAtOrDefault(Math.Max(0, at)) is { } next) next.Focus(NavigationMethod.Tab);
        else _search.Focus();
    }
    /// <summary>For the self-check: the searches the row shows.</summary>
    public IReadOnlyList<string> RecentShown => _recentRow?.IsVisible == true ? _recentChips.Children.OfType<Button>().Select(x => x.Tag as string).OfType<string>().ToList() : [];
}
