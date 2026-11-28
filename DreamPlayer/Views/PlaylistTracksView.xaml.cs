using DreamPlayer.Core;
using DreamPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Media;

namespace DreamPlayer.Views;

public sealed record PlaylistTrackRow(Track Track, int Index)
{
    public string Number => (Index + 1).ToString();
    public override string ToString() => Track.ToString();
}

public sealed partial class PlaylistTracksView : UserControl
{
    private readonly Player _p = Player.Instance;
    private PlaylistView? _playlist;

    public PlaylistTracksView()
    {
        InitializeComponent();
        Show();
    }

    /// shows a playlist (`null` — nothing selected). A method, not a
    /// property: XAML type info can't construct a PlaylistView.
    public void SetPlaylist(PlaylistView? pl)
    {
        _playlist = pl;
        Show();
    }

    public event Action? Starting;

    private void Show()
    {
        var pl = _playlist;
        HeaderCover.Playlist = pl;
        HeaderCover.Visibility = Ui.Visible(pl is not null);
        PlaylistTitle.Text = pl?.DisplayName ?? "";
        PlaylistInfo.Text = pl is null
            ? ""
            : $"{pl.CountText} · {pl.TotalDuration}";
        var editable = pl is { IsPool: false };
        TrackList.CanDragItems = editable;
        EditButton.Visibility = Ui.Visible(editable);
        ExportButton.Visibility = Ui.Visible(editable);
        PlayButton.IsEnabled = pl is { Count: > 0 };
        ShuffleButton.IsEnabled = pl is { Count: > 0 };
        EnqueueButton.IsEnabled = pl is { Count: > 0 };

        var tracks = pl is null
            ? []
            : pl.Tracks.Select((track, index) => new PlaylistTrackRow(track, index))
                .Where(row => TrackFilter.Matches(row.Track, TrackSearch.Text)).ToList();
        TrackList.ItemsSource = tracks;
        EmptyText.Text = pl switch
        {
            null => L.T("playlists.none"),
            { Count: 0 } when pl.IsPool => L.T("playlists.pool_empty"),
            { Count: 0 } => L.T("playlists.empty"),
            _ when tracks.Count == 0 => L.T("common.nothing_found"),
            _ => "",
        };
        EmptyText.Visibility = Ui.VisibleText(EmptyText.Text);
    }

    // ───────────────────────── actions ─────────────────────────

    private void Play(PlaylistView pl, int start = 0)
    {
        var order = pl.Tracks;
        if (order.Count == 0)
            return;
        _p.Shuffle = false;
        Starting?.Invoke();
        _p.Start(pl, order, start);
    }

    private void ShufflePlay(PlaylistView pl)
    {
        var order = pl.Tracks;
        if (order.Count == 0)
            return;
        _p.Shuffle = true;
        Starting?.Invoke();
        _p.Start(pl, order, Random.Shared.Next(order.Count));
    }

    private void Enqueue_Click(object sender, RoutedEventArgs e)
    {
        if (_playlist is not { Count: > 0 } playlist)
            return;
        var tracks = playlist.Tracks;
        Ui.Menu(
            new(L.T("queue.add_next"), "", () => _p.Enqueue(tracks, playlist.DisplayName, next: true)),
            new(L.T("queue.add_end"), "", () => _p.Enqueue(tracks, playlist.DisplayName, next: false)))
            .ShowAt((FrameworkElement)sender);
    }

    public static async void Delete(PlaylistView pl, XamlRoot root)
    {
        if (pl.IsPool)
            return;
        if (!await Ui.ConfirmAsync(root, L.T("confirm.delete_playlist_title"),
                L.F("confirm.delete_playlist_text", pl.Name), L.T("common.delete"), destructive: true))
            return;
        var st = CoreApi.Library.RemovePlaylist(pl.Name);
        if (st == IdxStatus.Ok)
        {
            ShellView.Current?.Notify(L.F("msg.playlist_deleted", pl.Name), LogLevel.Ok);
            ShellView.Current?.ReloadLibrary();
        }
        else
        {
            ShellView.Current?.Notify(L.F("msg.playlist_delete_failed", CoreApi.Describe(st)), LogLevel.Error);
        }
    }

    private async void RemoveFromLibrary(IReadOnlyList<Track> tracks)
    {
        var ids = tracks.Select(t => t.Id).OfType<long>().ToList();
        if (ids.Count == 0)
            return;
        var text = ids.Count == 1
            ? L.F("confirm.remove_track_text", Ui.TrackLine(tracks[0]))
            : L.F("confirm.remove_tracks_text", ids.Count);
        if (!await Ui.ConfirmAsync(XamlRoot, L.T("confirm.remove_track_title"), text, L.T("common.remove"), destructive: true))
            return;
        var failed = ids.Count(id => CoreApi.Library.Remove(id) != IdxStatus.Ok);
        ShellView.Current?.ReloadLibrary();
        ShellView.Current?.Notify(
            failed == 0 ? L.F("msg.tracks_removed", ids.Count) : L.F("msg.tracks_remove_failed", failed),
            failed == 0 ? LogLevel.Ok : LogLevel.Error);
    }

    /// the orphan collector mark ("keep though in no playlist").
    private static void SetKeep(IReadOnlyList<Track> tracks, bool keep)
    {
        var ids = tracks.Select(t => t.Id).OfType<long>().ToList();
        var failed = ids.Count(id => CoreApi.Library.SetIgnoreOrphan(id, keep) != IdxStatus.Ok);
        ShellView.Current?.ReloadLibrary();
        if (failed > 0)
            ShellView.Current?.Notify(L.F("msg.keep_failed", failed), LogLevel.Error);
        else if (ids.Count == 1)
            ShellView.Current?.Notify(L.F(keep ? "msg.kept_one" : "msg.unkept_one", tracks[0].Title), LogLevel.Ok);
        else if (ids.Count > 1)
            ShellView.Current?.Notify(L.F(keep ? "msg.kept_many" : "msg.unkept_many", ids.Count), LogLevel.Ok);
    }

    private List<Track> SelectedTracks() => TrackList.SelectedItems.OfType<PlaylistTrackRow>().Select(row => row.Track).ToList();

    // ───────────────────────── events ─────────────────────────

    private void TrackSearch_TextChanged(object sender, TextChangedEventArgs e) => Show();

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_playlist is { } pl)
            Play(pl);
    }

    private void ShufflePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_playlist is { } pl)
            ShufflePlay(pl);
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => ShellView.Current?.OpenPlaylistEditor(_playlist);

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_playlist is { IsPool: false } pl)
            ShellView.Current?.OpenExport(ExportMode.Playlists, [pl.Name]);
    }

    private PlaylistTrackRow? _dragged;

    private void TrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_dragged is null && !Ui.IsSelectionModifierDown() &&
            _playlist is { } pl && e.ClickedItem is PlaylistTrackRow row)
            Play(pl, row.Index);
    }

    private void TrackList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        _dragged = e.Items.Count == 1 ? e.Items[0] as PlaylistTrackRow : null;
        e.Cancel = _dragged is null || _playlist is not { IsPool: false };
        if (!e.Cancel && _dragged is { } row)
        {
            e.Data.SetText(row.Track.Title);
            e.Data.RequestedOperation = DataPackageOperation.Move;
        }
    }

    private void TrackList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs e) => _dragged = null;

    private void TrackList_DragOver(object sender, DragEventArgs e) =>
        e.AcceptedOperation = DropTarget(e) is null ? DataPackageOperation.None : DataPackageOperation.Move;

    private ListViewItem? DropTarget(DragEventArgs e)
    {
        if (_dragged is null || _playlist is not { IsPool: false })
            return null;
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ListViewItem { Content: PlaylistTrackRow row } item)
                return row.Index != _dragged.Index ? item : null;
        return null;
    }

    private void TrackList_Drop(object sender, DragEventArgs e)
    {
        if (DropTarget(e) is not { Content: PlaylistTrackRow row } target ||
            _dragged is not { } source || _playlist is not { IsPool: false } playlist ||
            source.Index >= playlist.Tracks.Count || row.Index >= playlist.Tracks.Count)
            return;
        var tracks = playlist.Tracks.ToList();
        var insertAt = row.Index + (e.GetPosition(target).Y >= target.ActualHeight / 2 ? 1 : 0);
        if (source.Index < insertAt)
            insertAt--;
        if (insertAt == source.Index)
            return;
        tracks.RemoveAt(source.Index);
        tracks.Insert(insertAt, source.Track);
        var ids = tracks.Select(t => t.Id).OfType<long>().ToArray();
        e.Handled = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            var status = CoreApi.Library.SavePlaylist(playlist.Name, ids, playlist.CoverArt);
            if (status == IdxStatus.Ok)
                ShellView.Current?.ReloadLibrary();
            else
                ShellView.Current?.Notify(L.F("msg.playlist_save_failed", CoreApi.Describe(status)), LogLevel.Error);
        });
    }

    private void TrackList_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (_playlist is not { } pl || Ui.ContextItem<PlaylistTrackRow>(e) is not { } row)
            return;
        var t = row.Track;
        if (!TrackList.SelectedItems.Contains(row))
            TrackList.SelectedItem = row;
        var selected = SelectedTracks();
        var many = selected.Count > 1;
        var items = new List<Ui.Item?>
        {
            new(L.T("track.play_from_here"), "", () => Play(pl, row.Index)),
            new(L.T("queue.play_next"), "", () => _p.Enqueue([t], t.Title, next: true)),
            new(L.T("track.open_song"), "", () => ShellView.Current?.OpenSong(t)),
            new(L.T("track.edit_meta"), "", () => ShellView.Current?.OpenTrackEditor(t), !many && t.Id is not null),
            new(L.T("track.show_in_folder"), "", () => Ui.ShowInFolder(t.Path), !many && t.Path is not null),
            new(L.T("track.export"), "", () => ShellView.Current?.OpenExport(ExportMode.Tracks, null, selected.Select(x => x.Id).OfType<long>())),
            ShellView.Current?.AddToPlaylistItem(selected, pl.IsPool ? null : pl.Name),
            null,
            new(many ? L.F("track.remove_from_playlist_n", selected.Count) : L.T("track.remove_from_playlist"),
                "", () => ShellView.Current?.RemovePlaylistTracks(pl.Name, selected.Select(track => track.Id).OfType<long>().ToHashSet()), !pl.IsPool, Destructive: true),
            new(many ? L.F("track.remove_from_library_n", selected.Count) : L.T("track.remove_from_library"),
                "", () => RemoveFromLibrary(selected), Destructive: true),
        };
        // the pool is the whole library: there a song can also go from the device.
        if (pl.IsPool)
        {
            var kept = selected.All(x => x.IgnoreOrphan);
            items.Add(null);
            items.Add(new(L.T(kept ? "orphans.unkeep" : "orphans.keep"), kept ? "" : "",
                () => SetKeep(selected, !kept), selected.Any(x => x.Id is not null)));
            items.Add(new(many ? L.F("track.delete_from_device_n", selected.Count) : L.T("track.delete_from_device"),
                "", () => _ = ShellView.Current?.DeleteFromDeviceAsync(selected), Destructive: true));
        }
        if (t.Id is { } id)
        {
            var actions = Ui.ModActions(2, (ulong)id).ToList();
            if (actions.Count > 0)
            {
                items.Add(null);
                items.AddRange(actions);
            }
        }
        Ui.ShowMenu(Ui.Menu([.. items]), TrackList, e);
    }
}
