using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using DreamPlayer.Services;
using DreamPlayer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DreamPlayer.Views;

public sealed partial class PlaylistRow : ObservableObject
{
    public PlaylistRow(PlaylistView view) => View = view;

    public PlaylistView View { get; }
    public string Stats => $"{View.CountText} · {View.TotalDuration}";

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    public override string ToString() => $"{View.DisplayName}, {View.CountText}";
}

public sealed partial class PlaylistsPage : UserControl, ITabPage
{
    private readonly Player _p = Player.Instance;
    private readonly Library _lib = Library.Instance;
    private ObservableCollection<PlaylistRow> _rows = [];

    public PlaylistsPage()
    {
        InitializeComponent();
        PlaylistSort.ItemsSource = new[] { "name", "count", "duration", "created", "updated", "custom" }
            .Select(key => L.T($"playlists.sort_{key}")).ToArray();
        ReverseSort.IsChecked = AppSettings.Current.PlaylistSortDescending;
        PlaylistSort.SelectedIndex = Math.Clamp(AppSettings.Current.PlaylistSort, 0, 5);
        _lib.Changed += Refresh;
        _p.PropertyChanged += OnPlayerChanged;
        Refresh();
    }

    public void OnClosed()
    {
        _lib.Changed -= Refresh;
        _p.PropertyChanged -= OnPlayerChanged;
        _rows.CollectionChanged -= OnRowsChanged;
    }

    // ───────────────────────── data ─────────────────────────

    private void Refresh()
    {
        var query = PlaylistSearch.Text;
        var custom = PlaylistSort.SelectedIndex == CustomSort;
        ReverseSort.IsEnabled = !custom;
        PlaylistList.SelectionMode = custom ? ListViewSelectionMode.Single : ListViewSelectionMode.None;
        PlaylistList.CanDragItems = custom;
        PlaylistList.CanReorderItems = custom;
        _rows.CollectionChanged -= OnRowsChanged;
        _rows = new ObservableCollection<PlaylistRow>(SortedPlaylists()
            .Where(p => string.IsNullOrWhiteSpace(query) || p.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .Select(p => new PlaylistRow(p) { IsPlaying = IsPlaying(p) }));
        PlaylistList.ItemsSource = _rows;
        if (custom)
            _rows.CollectionChanged += OnRowsChanged;
        EmptyText.Text = _rows.Count == 0 ? L.T("common.nothing_found")
            : _lib.Playlists.All(p => p.IsPool) ? L.T("playlists.empty") : "";
        EmptyText.Visibility = Ui.VisibleText(EmptyText.Text);
    }

    private bool IsPlaying(PlaylistView p) =>
        _p.IsActive && _p.FromPool == p.IsPool && (p.IsPool || _p.PlaylistName == p.Name);

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.IsActive) or nameof(Player.PlaylistName))
        {
            foreach (var row in _rows)
                row.IsPlaying = IsPlaying(row.View);
        }
    }

    // ───────────────────────── events ─────────────────────────

    private const int CustomSort = 5;

    private IEnumerable<PlaylistView> SortedPlaylists()
    {
        var lists = _lib.Playlists.Where(p => !p.IsPool);
        var descending = ReverseSort.IsChecked == true;
        IOrderedEnumerable<PlaylistView>? sorted = PlaylistSort.SelectedIndex switch
        {
            1 => SortBy(lists, p => p.Count, descending),
            2 => SortBy(lists, p => p.Tracks.Sum(t => (long)t.DurationS), descending),
            3 => SortBy(lists, p => p.CreatedAt, descending),
            4 => SortBy(lists, p => p.UpdatedAt, descending),
            CustomSort => lists.OrderBy(p => p.DisplayOrder ?? long.MaxValue),
            _ => null,
        };
        var byName = sorted is null
            ? descending ? lists.OrderByDescending(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                         : lists.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            : sorted.ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        return _lib.Playlists.Where(p => p.IsPool).Concat(byName);
    }

    private static IOrderedEnumerable<PlaylistView> SortBy<T>(IEnumerable<PlaylistView> lists,
        Func<PlaylistView, T> key, bool descending) =>
        descending ? lists.OrderByDescending(key) : lists.OrderBy(key);

    private void Sort_Changed(object sender, RoutedEventArgs e)
    {
        if (PlaylistSort?.SelectedIndex is not >= 0 || PlaylistList is null)
            return;
        AppSettings.Current.PlaylistSort = PlaylistSort.SelectedIndex;
        AppSettings.Current.PlaylistSortDescending = ReverseSort.IsChecked == true;
        AppSettings.Save();
        Refresh();
    }

    private async void Reindex_Click(object sender, RoutedEventArgs e)
    {
        if (ShellView.Current is { } shell)
            await shell.IndexMusicDirAsync();
    }

    private void PlaylistList_DragItemsStarting(object sender, DragItemsStartingEventArgs e) =>
        e.Cancel = PlaylistSort.SelectedIndex != CustomSort ||
            e.Items.Count != 1 || e.Items[0] is not PlaylistRow { View.IsPool: false };

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // ListView reorders by removing and reinserting a row.
        if (e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Move) ||
            e.NewItems?[0] is not PlaylistRow { View.IsPool: false })
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _rows) && PlaylistSort.SelectedIndex == CustomSort)
                SavePlaylistOrder();
        });
    }

    private void SavePlaylistOrder()
    {
        if (_rows.FirstOrDefault(row => row.View.IsPool) is { } pool)
        {
            var poolIndex = _rows.IndexOf(pool);
            if (poolIndex > 0)
                _rows.Move(poolIndex, 0);
        }

        var current = SortedPlaylists().Where(p => !p.IsPool).Select(p => p.Name).ToArray();
        var visibleOrder = new Queue<string>(_rows.Where(row => !row.View.IsPool).Select(row => row.View.Name));
        var visibleNames = visibleOrder.ToHashSet(StringComparer.Ordinal);
        // A filtered reorder fills the same positions with the newly ordered visible rows.
        var reordered = current.Select(name => visibleNames.Contains(name) ? visibleOrder.Dequeue() : name).ToArray();
        if (current.SequenceEqual(reordered, StringComparer.Ordinal))
            return;

        for (var order = 0; order < reordered.Length; order++)
        {
            var status = CoreApi.SetPlaylistDisplayOrder(reordered[order], order);
            if (status == IdxStatus.Ok)
                continue;
            ShellView.Current?.Notify(L.F("msg.playlist_save_failed", CoreApi.Describe(status)), LogLevel.Error);
            break;
        }
        if (!_lib.Reload())
            Refresh();
    }

    private void New_Click(object sender, RoutedEventArgs e) => ShellView.Current?.OpenPlaylistEditor(null);

    private void PlaylistSearch_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void PlaylistList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistRow row)
            ShellView.Current?.OpenPlaylist(row.View);
    }

    private void Play(PlaylistView playlist)
    {
        _p.Shuffle = false;
        _p.Start(playlist, playlist.Tracks, 0);
        if (_p.IsActive)
            ShellView.Current?.OpenNowPlaying();
    }

    private void PlaylistList_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Ui.ContextItem<PlaylistRow>(e) is not { } row)
            return;
        var pl = row.View;
        List<Ui.Item?> items = [
            new(L.T("playlists.play"), "", () => Play(pl), pl.Count > 0),
            new(L.T("playlists.open_tab"), "", () => ShellView.Current?.OpenPlaylist(pl)),
            null,
            new(L.T("queue.add_next"), "", () => _p.Enqueue(pl.Tracks, pl.DisplayName, next: true), pl.Count > 0),
            new(L.T("queue.add_end"), "", () => _p.Enqueue(pl.Tracks, pl.DisplayName, next: false), pl.Count > 0),
            new(L.T("playlists.edit"), "", () => ShellView.Current?.OpenPlaylistEditor(pl), !pl.IsPool),
            new(L.T("playlists.export"), "", () => ShellView.Current?.OpenExport(ExportMode.Playlists, [pl.Name]), !pl.IsPool),
            null,
            new(L.T("playlists.delete"), "", () => PlaylistTracksView.Delete(pl, XamlRoot), !pl.IsPool, Destructive: true),
        ];
        if (!pl.IsPool)
        {
            var actions = Ui.ModActions(1, 0).ToList();
            if (actions.Count > 0)
            {
                items.Add(null);
                items.AddRange(actions);
            }
        }
        Ui.ShowMenu(Ui.Menu([.. items]), PlaylistList, e);
    }
}
