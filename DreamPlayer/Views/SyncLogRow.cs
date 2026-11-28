using CommunityToolkit.Mvvm.ComponentModel;
using DreamPlayer.Core;
using DreamPlayer.Services;

namespace DreamPlayer.Views;

public sealed record SyncLogRow(LogEntry Entry, IReadOnlyList<SyncTransferRow> Items)
{
    public bool HasItems => Items.Count > 0;
}

public sealed class SyncTransferRow(CoreApi.SyncItem item) : ObservableObject
{
    private Track? _track;
    private PlaylistView? _playlist;
    private PlaylistView? _playlistPlaceholder;

    public CoreApi.SyncItem Item => item;
    public bool IsPlaylist => item.Kind is CoreApi.SyncItemKind.Playlist or CoreApi.SyncItemKind.DeletedPlaylist;
    public string Kind => L.T($"sync.item.{item.Kind}");
    public string Name => _track?.Title ?? _playlist?.DisplayName ??
        (!string.IsNullOrWhiteSpace(item.Name) ? item.Name :
            item.TrackId?.ToString() ?? L.T(IsPlaylist ? "sync.item.unnamed_playlist" : "sync.item.unnamed_song"));

    public Track? Track => _track;
    public PlaylistView? Playlist => IsPlaylist
        ? _playlist ?? (_playlistPlaceholder ??= new PlaylistView { Name = item.Name ?? "", Tracks = [] })
        : null;

    internal void Refresh(IReadOnlyDictionary<long, Track> tracks, IReadOnlyDictionary<string, PlaylistView> playlists)
    {
        var track = item.TrackId is { } id ? tracks.GetValueOrDefault(id) : null;
        if (track is not null && SetProperty(ref _track, track, nameof(Track)))
            OnPropertyChanged(nameof(Name));

        var playlist = item.Name is { } name ? playlists.GetValueOrDefault(name) : null;
        if (IsPlaylist && playlist is not null &&
            (item.Kind != CoreApi.SyncItemKind.DeletedPlaylist || _playlist is null) &&
            SetProperty(ref _playlist, playlist, nameof(Playlist)))
            OnPropertyChanged(nameof(Name));
    }

    public override string ToString() => $"{Kind} · {Name}";
}
