using DreamPlayer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DreamPlayer.Views;

internal sealed class SyncItemDetailsPage : UserControl
{
    public SyncItemDetailsPage(SyncTransferRow row)
    {
        var title = new TextBlock { Text = row.Name, TextWrapping = TextWrapping.Wrap };
        title.SetBinding(TextBlock.FontSizeProperty, Appearance.FontBinding(24));
        var content = new StackPanel { Padding = new Thickness(20), Spacing = 10 };
        content.Children.Add(new CoverThumb
        {
            Width = 112, Height = 112, HorizontalAlignment = HorizontalAlignment.Left,
            Track = row.Track, Playlist = row.Playlist,
        });
        content.Children.Add(title);
        content.Children.Add(new TextBlock { Text = row.Kind, Foreground = Ui.Accent });
        if (!string.IsNullOrEmpty(row.Track?.ArtistsLine))
            content.Children.Add(new TextBlock { Text = row.Track.ArtistsLine, TextWrapping = TextWrapping.Wrap });
        if (row.IsPlaylist && row.Item.Kind == CoreApi.SyncItemKind.DeletedPlaylist && row.Playlist is { Count: > 0 } playlist)
            content.Children.Add(new TextBlock { Text = $"{playlist.CountText} · {playlist.TotalDuration}", Foreground = Ui.Muted });
        content.Children.Add(new TextBlock
        {
            Text = L.T(row.Item.Kind == CoreApi.SyncItemKind.DeletedPlaylist ? "sync.item.deleted_detail" : "sync.item.unavailable"),
            TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted,
        });
        Content = new ScrollViewer { Content = content };
    }
}
