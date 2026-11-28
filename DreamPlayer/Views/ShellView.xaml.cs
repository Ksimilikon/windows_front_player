// The shell: tab management, the menu, the now-playing bar, master volume,
// messages and library-wide actions (scan, add files, remove invalid).
//
// Tabs:
// - PLAYLISTS — permanent;
// - NOW PLAYING ("name *") — the playing playlist: exists while a queue is
//   loaded; closing it stops playback;
// - a playlist tab ("name") — one playlist, not playing; playing it turns the
//   tab into NOW PLAYING;
// - SONG — closes by itself as soon as another tab is selected;
// - editors, import, export, devices (sync), orphans, settings, log — opened
//   on demand, closable.

using System.ComponentModel;
using DreamPlayer.Core;
using DreamPlayer.Services;
using DreamPlayer.Services.Sync;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DreamPlayer.Views;

/// optional hooks of a tab page.
public interface ITabPage
{
    /// the tab was closed: drop subscriptions.
    void OnClosed() { }
    void SaveChanges() { }
}

public sealed partial class ShellView : UserControl
{
    public const string PlaylistsKey = "playlists";
    public const string NowKey = "now";
    public const string SongKey = "song";
    public const string ImportKey = "import";
    public const string ExportKey = "export";
    public const string SettingsKey = "settings";
    public const string LogKey = "log";
    public const string OrphansKey = "orphans";
    public const string SyncKey = "sync";

    private static readonly TimeSpan StatusShort = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan StatusLong = TimeSpan.FromSeconds(10);

    private readonly Player _p = Player.Instance;
    private TabViewItem? _lastSelected;
    private DateTime _statusUntil = DateTime.MaxValue;
    private bool _syncing;
    private readonly List<string> _busyMessages = [];
    private string _statusText = "";
    private LogLevel _statusLevel;
    private bool _statusSticky;
    private string? _coverKey;

    public static ShellView? Current => App.Window?.Shell;

    public ShellView()
    {
        InitializeComponent();

        Open(PlaylistsKey, L.T("tab.playlists"), "", () => new PlaylistsPage(), closable: false);
        if (_p.IsActive)
            Open(NowKey, NowHeader(), "", () => new NowPlayingPage(), select: false);

        _p.PropertyChanged += OnPlayerChanged;
        _p.TrackStarted += OnTrackStarted;
        _p.Stopped += OnStopped;
        _p.Notify += Notify;
        Covers.Invalidated += OnCoversInvalidated;



        SeekSlider.Committed += value => _p.SeekTo((ulong)value);
        SeekSlider.DragCanceled += SyncProgress;
        PreviewKeyDown += Shell_PreviewKeyDown;
        PreviewKeyUp += Shell_PreviewKeyUp;

        SyncBar();
        Loaded += (_, _) => ReportStartup();
    }

    /// the shell is being replaced (language switch): stop listening.
    public void Detach()
    {
        _p.PropertyChanged -= OnPlayerChanged;
        _p.TrackStarted -= OnTrackStarted;
        _p.Stopped -= OnStopped;
        _p.Notify -= Notify;
        Covers.Invalidated -= OnCoversInvalidated;
        foreach (var page in Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Content).OfType<ITabPage>())
            page.OnClosed();
    }

    private void ReportStartup()
    {
        if (App.CoreLoadError is { } err)
            Notify(L.F("msg.core_missing", err), LogLevel.Error, sticky: true);
        else if (App.CoreStatus is { } st && st != InitStatus.Ok && st != InitStatus.AlreadyInitialized)
            Notify(L.F("msg.core_init_failed", CoreApi.Describe(st)), LogLevel.Error, sticky: true);
    }

    // ───────────────────────── tabs ─────────────────────────

    private TabViewItem? Find(string key) =>
        Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => (string)t.Tag == key);

    /// opens (or selects an already open) tab.
    private TabViewItem Open(string key, string header, string glyph, Func<UIElement> make,
        bool closable = true, bool select = true, int? at = null)
    {
        var tab = Find(key);
        if (tab is null)
        {
            tab = new TabViewItem
            {
                Tag = key,
                Header = header,
                IconSource = new FontIconSource { Glyph = glyph },
                IsClosable = closable,
                Content = make(),
            };
            if (at is { } i && i <= Tabs.TabItems.Count)
                Tabs.TabItems.Insert(i, tab);
            else
                Tabs.TabItems.Add(tab);
        }
        if (select)
            Tabs.SelectedItem = tab;
        return tab;
    }

    private void RemoveTab(TabViewItem tab)
    {
        var index = Tabs.TabItems.IndexOf(tab);
        if (index < 0)
            return;
        if (ReferenceEquals(Tabs.SelectedItem, tab) && Tabs.TabItems.Count > 1)
            Tabs.SelectedItem = Tabs.TabItems[index > 0 ? index - 1 : 1];
        (tab.Content as ITabPage)?.OnClosed();
        Tabs.TabItems.Remove(tab);
        if (_lastSelected == tab)
            _lastSelected = null;
    }

    public void CloseTab(string key)
    {
        if (Find(key) is { } tab)
            CloseRequested(tab);
    }

    /// closes the tab hosting `page` (an editor after save / cancel).
    public void CloseTab(UIElement page)
    {
        if (Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => ReferenceEquals(t.Content, page)) is { } tab)
            CloseRequested(tab);
    }

    private void CloseRequested(TabViewItem tab)
    {
        if (!tab.IsClosable)
            return;
        // closing the queue = stop (the Stopped handler removes the tab).
        if ((string)tab.Tag == NowKey && _p.IsActive)
        {
            _p.Stop();
            return;
        }
        RemoveTab(tab);
    }

    private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) =>
        CloseRequested(args.Tab);

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = Tabs.SelectedItem as TabViewItem;
        // the song tab lives only while it is selected.
        if (_lastSelected is { } prev && prev != selected && (string)prev.Tag == SongKey)
            DispatcherQueue.TryEnqueue(() => RemoveTab(prev));
        _lastSelected = selected;
    }

    private string NowHeader() =>
        string.IsNullOrEmpty(_p.PlaylistName) ? L.T("tab.now") : L.F("tab.now_named", _p.PlaylistName);

    /// position right after PLAYLISTS / NOW PLAYING.
    private int AfterMain() => Find(NowKey) is { } now ? Tabs.TabItems.IndexOf(now) + 1 : 1;

    public void OpenNowPlaying() => Open(NowKey, NowHeader(), "", () => new NowPlayingPage(), at: 1);

    /// a tab of one playlist (not playing; selects an open one).
    public void OpenPlaylist(PlaylistView pl) =>
        Open(PlaylistPage.KeyOf(pl), pl.DisplayName, "", () => new PlaylistPage(pl), at: AfterMain());

    /// a playlist tab starts playing: it becomes the playing playlist tab in
    /// place (the previous one, of whatever playlist, goes away — there is
    /// one queue).
    public void BecomeNowPlaying(UIElement page)
    {
        if (Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => ReferenceEquals(t.Content, page)) is not { } tab)
            return;
        if (Find(NowKey) is { } now && now != tab)
            RemoveTab(now);
        // a new item in its place: TabView doesn't redraw the selected item
        // when its Content is swapped.
        var at = Tabs.TabItems.IndexOf(tab);
        RemoveTab(tab);
        Open(NowKey, NowHeader(), "", () => new NowPlayingPage(), at: at);
    }

    /// the song tab: `track` null — follows the playing track.
    public void OpenSong(Track? track = null)
    {
        if (track is null && _p.Current is null)
            return;
        if (Find(SongKey) is { } tab)
        {
            (tab.Content as ITabPage)?.OnClosed();
            tab.Content = new SongPage(track);
            Tabs.SelectedItem = tab;
            return;
        }
        Open(SongKey, L.T("tab.song"), "", () => new SongPage(track), at: AfterMain());
    }

    /// `add` — songs to put into the edited playlist (into an already open
    /// editor too).
    public void OpenPlaylistEditor(PlaylistView? pl, IReadOnlyList<Track>? add = null)
    {
        if (pl is { IsPool: true })
        {
            Notify(L.T("msg.pool_not_editable"), LogLevel.Warn);
            return;
        }
        var key = pl is null ? "pl-new" : $"pl-edit:{pl.Name}";
        var header = pl is null ? L.T("tab.new_playlist") : L.F("tab.edit_playlist", pl.Name);
        var tab = Open(key, header,pl is null ? "" : "", () => new PlaylistEditorPage(pl));
        if (add is { Count: > 0 })
            ((PlaylistEditorPage)tab.Content).AddTracks(add);
    }

    /// the "Add to playlist" submenu of a song menu: a new playlist (its
    /// editor opens with the songs) or an existing one (`except` — the
    /// playlist the songs are shown from). Songs not in the library are skipped.
    public Ui.Item AddToPlaylistItem(IReadOnlyList<Track> tracks, string? except = null)
    {
        var songs = tracks.Where(t => t.Id is not null).ToList();
        var rows = new List<Ui.Item?> { new(L.T("track.new_playlist"), "", () => OpenPlaylistEditor(null, songs)) };
        var existing = Library.Instance.Playlists.Where(p => !p.IsPool && p.Name != except).ToList();
        if (existing.Count > 0)
            rows.Add(null);
        rows.AddRange(existing.Select(p => new Ui.Item(p.Name, "", () => AddToPlaylist(p, songs))));
        var text = songs.Count > 1 ? L.F("track.add_to_playlist_n", songs.Count) : L.T("track.add_to_playlist");
        return new(text, "", () => { }, songs.Count > 0, Sub: rows);
    }

    /// appends the songs that aren't in the playlist yet.
    private void AddToPlaylist(PlaylistView pl, IReadOnlyList<Track> tracks)
    {
        var ids = pl.Tracks.Select(t => t.Id).OfType<long>().ToList();
        var have = ids.ToHashSet();
        var added = tracks.Select(t => t.Id).OfType<long>().Where(have.Add).ToList();
        if (added.Count == 0)
        {
            Notify(L.F("msg.already_in_playlist", pl.Name), LogLevel.Info);
            return;
        }
        if (AppSettings.Current.AddTracksToPlaylistEnd)
            ids.AddRange(added);
        else
            ids.InsertRange(0, added);
        var st = CoreApi.Library.SavePlaylist(pl.Name, ids, pl.CoverArt);
        if (st != IdxStatus.Ok)
        {
            Notify(L.F("msg.playlist_save_failed", CoreApi.Describe(st)), LogLevel.Error);
            return;
        }
        Notify(L.F("msg.added_to_playlist", added.Count, pl.Name), LogLevel.Ok);
        ReloadLibrary();
    }

    public void OpenTrackEditor(Track t)
    {
        if (t.Id is null)
        {
            Notify(L.T("msg.not_in_library"), LogLevel.Warn);
            return;
        }
        var title = t.Title.Length > 18 ? t.Title[..18] + "…" : t.Title;
        Open($"track-edit:{t.Key}", L.F("tab.edit_track", title), "", () => new TrackEditorPage(t));
    }

    public void OpenImport() => Open(ImportKey, L.T("tab.import"), "", () => new ImportPage());

    public void OpenExport(ExportMode? mode = null, IEnumerable<string>? playlists = null, IEnumerable<long>? ids = null)
    {
        var tab = Open(ExportKey, L.T("tab.export"), "", () => new ExportPage());
        if (mode is { } m)
            ((ExportPage)tab.Content).Preselect(m, playlists, ids);
    }

    public void OpenSettings() => Open(SettingsKey, L.T("tab.settings"), "", () => new SettingsPage());

    public void OpenLog() => Open(LogKey, L.T("tab.log"), "", () => new LogPage());

    public void OpenOrphans() => Open(OrphansKey, L.T("tab.orphans"), "", () => new OrphansPage());

    internal void OpenSyncItemDetails(SyncTransferRow row) =>
        Open($"sync-item:{row.Item.Kind}:{row.Item.TrackId}:{row.Item.Name}", row.Name,
            row.IsPlaylist ? "" : "", () => new SyncItemDetailsPage(row));

    public void OpenSync() => Open(SyncKey, L.T("tab.sync"), "", () => new SyncPage());

    // ───────────────────────── messages ─────────────────────────

    public void Notify(string text, LogLevel level) => Notify(text, level, sticky: false);

    public void Notify(string text, LogLevel level, bool sticky)
    {
        _statusText = text;
        _statusLevel = level;
        _statusSticky = sticky;
        _statusUntil = sticky ? DateTime.MaxValue : DateTime.UtcNow + (level >= LogLevel.Warn ? StatusLong : StatusShort);
        UpdateVolumeStatus();
    }

    private void UpdateVolumeStatus()
    {
        if (!_statusSticky && _busyMessages.Count > 0)
            VolumeSlider.SetStatus(_busyMessages[^1], LogLevel.Info);
        else
            VolumeSlider.SetStatus(_statusText, _statusLevel);
    }

    public void OnTick()
    {
        if (DateTime.UtcNow <= _statusUntil)
            return;
        _statusUntil = DateTime.MaxValue;
        _statusText = "";
        UpdateVolumeStatus();
    }

    public async Task<T> RunBusyAsync<T>(string text, Func<T> f)
    {
        _busyMessages.Add(text);
        BusyIndicator.Visibility = Visibility.Visible;
        BusyIndicator.IsActive = true;
        UpdateVolumeStatus();
        try
        {
            return await CoreApi.RunLong(f);
        }
        finally
        {
            _busyMessages.Remove(text);
            if (_busyMessages.Count == 0)
            {
                BusyIndicator.IsActive = false;
                BusyIndicator.Visibility = Visibility.Collapsed;
            }
            UpdateVolumeStatus();
        }
    }

    // ───────────────────────── library actions ─────────────────────────

    /// re-reads the library after a db change and syncs the queue.
    public void RemovePlaylistTracks(string name, IReadOnlySet<long> ids)
    {
        if (ids.Count == 0 || Library.Instance.Find(name) is not { } playlist)
            return;
        var remaining = playlist.Tracks.Where(t => t.Id is not { } id || !ids.Contains(id)).ToList();
        var removed = playlist.Count - remaining.Count;
        if (removed == 0)
            return;

        var st = CoreApi.Library.SavePlaylist(name, remaining.Select(t => t.Id).OfType<long>().ToList(), playlist.CoverArt);
        if (st != IdxStatus.Ok)
        {
            Notify(L.F("msg.playlist_save_failed", CoreApi.Describe(st)), LogLevel.Error);
            return;
        }

        _p.PlaylistTracksRemoved(name, ids, remaining);
        ReloadLibrary();
        Notify(L.F("msg.removed_from_playlist", removed, name), LogLevel.Ok);
    }

    public void ReloadLibrary()
    {
        if (!Library.Instance.Reload())
            Notify(L.T("msg.library_reload_failed"), LogLevel.Error);
        _p.SyncWithLibrary();
    }

    private bool RequireCore()
    {
        if (CoreApi.Initialized)
            return true;
        Notify(L.T("msg.core_not_ready"), LogLevel.Error);
        return false;
    }

    public Task IndexMusicDirAsync() => IndexDirAsync(AppSettings.Current.MusicDir);

    private static bool _indexing;

    public async Task IndexDirAsync(string dir)
    {
        if (!RequireCore())
            return;
        if (!Directory.Exists(dir))
        {
            Notify(L.F("msg.dir_missing", dir), LogLevel.Warn);
            return;
        }
        if (_indexing)
            return;
        _indexing = true;
        try
        {
            var pool = Library.Instance.Pool;
            var result = await RunBusyAsync(L.F("busy.indexing", dir), () => MusicIndexer.Index(dir, pool));
            if (result.Changed)
                ReloadLibrary();
            if (result.Success)
                Notify(L.F("msg.indexed", dir, Library.Instance.Pool.Count), LogLevel.Ok);
            else
                Notify(L.F("msg.index_failed", CoreApi.Describe(IdxStatus.IndexFailed)), LogLevel.Error);
        }
        finally
        {
            _indexing = false;
        }
    }

    public async Task ScanFolderAsync()
    {
        if (await Ui.PickFolderAsync() is { } dir)
            await IndexDirAsync(dir);
    }

    public async Task AddFilesAsync()
    {
        if (!RequireCore())
            return;
        var files = await Ui.PickFilesAsync(Ui.AudioTypes);
        if (files.Count == 0)
            return;
        var added = await RunBusyAsync(L.F("busy.adding", files.Count), () => CoreApi.Library.AddTracks(files));
        ReloadLibrary();
        if (added is { } n)
            Notify(L.F("msg.added", n, files.Count), n > 0 ? LogLevel.Ok : LogLevel.Warn);
        else
            Notify(L.T("msg.add_failed"), LogLevel.Error);
    }

    public async Task RemoveInvalidAsync()
    {
        if (!RequireCore())
            return;
        var invalid = Library.Instance.Pool.Count(t => t.Invalid);
        if (!await Ui.ConfirmAsync(XamlRoot, L.T("confirm.remove_invalid_title"),
                L.F("confirm.remove_invalid_text", invalid), L.T("common.remove"), destructive: true))
            return;
        var removed = CoreApi.Library.RemoveInvalid();
        ReloadLibrary();
        if (removed is { } n)
            Notify(L.F("msg.removed_invalid", n), LogLevel.Ok);
        else
            Notify(L.T("msg.remove_invalid_failed"), LogLevel.Error);
    }

    /// deletes songs from the device (their files + library rows) after a
    /// confirmation; a playing one stops first.
    public async Task<bool> DeleteFromDeviceAsync(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0 || !RequireCore())
            return false;
        var text = tracks.Count == 1
            ? L.F("confirm.delete_device_text", Ui.TrackLine(tracks[0]), tracks[0].Path ?? "—")
            : L.F("confirm.delete_device_text_n", tracks.Count);
        if (!await Ui.ConfirmAsync(XamlRoot, L.T("confirm.delete_device_title"), text, L.T("common.delete"), destructive: true))
            return false;
        var keys = tracks.Select(t => t.Key).ToHashSet();
        if (_p.Current is { } cur && keys.Contains(cur.Track.Key))
            _p.Stop();
        var errors = tracks.Select(Library.DeleteFromDevice).OfType<string>().ToList();
        foreach (var t in tracks)
            Covers.Forget(t);
        ReloadLibrary();
        if (errors.Count == 0)
            Notify(L.F("msg.deleted_from_device", tracks.Count), LogLevel.Ok);
        else
            Notify(L.F("msg.delete_from_device_failed", errors.Count, errors[0]), LogLevel.Error);
        return errors.Count == 0;
    }

    /// waits for a sync / send / receive, re-reads the library if received
    /// data was saved and reports the outcome.
    public async Task<SyncResult> FinishSyncAsync(SyncWorker worker)
    {
        var result = await worker.Completion;
        if (result.LibraryChanged)
            ReloadLibrary();
        // pictures written over the old ones (same path) or new cover files.
        Covers.Invalidate(result.Written);
        if (result.Complete)
            Notify(L.T("msg.sync_done"), LogLevel.Ok);
        else
            Notify(L.T("msg.sync_failed"), LogLevel.Warn);
        return result;
    }

    // ───────────────────────── menu ─────────────────────────

    internal void OpenModTab(Mods.Tab tab) =>
        Open($"mod:{tab.Index}:{tab.Path}", tab.Title, "", () => new ModTabPage(tab));

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        List<Ui.Item?> items =
        [
            new(L.T("tab.playlists"), "", () =>
                Open(PlaylistsKey, L.T("tab.playlists"), "", () => new PlaylistsPage(), closable: false)),
            new(L.T("menu.orphans"), "", OpenOrphans),
            new(L.T("menu.new_playlist"), "", () => OpenPlaylistEditor(null)),
            null,
            new(L.T("menu.sync"), "", OpenSync),
            new(L.T("menu.import"), "", OpenImport),
            new(L.T("menu.export"), "", () => OpenExport()),
            null,
            new(L.T("menu.settings"), "", OpenSettings),
            new(L.T("tab.mods"), "", () => Open("mods", L.T("tab.mods"), "", () => new ModsPage())),
            new(L.T("menu.log"), "", OpenLog),
            new(L.T("tab.about"), "", () => Open("about", L.T("tab.about"), "", () => new AboutPage())),
        ];
        var mods = Mods.List().SelectMany(Mods.Tabs)
            .Select(tab => new Ui.Item(tab.Title, "", () => OpenModTab(tab)))
            .Concat(Ui.ModActions(0, 0)).ToList();
        if (mods.Count != 0)
        {
            items.Add(null);
            items.AddRange(mods);
        }
        var menu = Ui.Menu([.. items]);
        menu.Placement = FlyoutPlacementMode.BottomEdgeAlignedRight;
        menu.ShowAt(MenuButton);
    }

    // ───────────────────────── player events ─────────────────────────

    private void OnTrackStarted(TrackItem item)
    {
        if (Find(NowKey) is null)
            OpenNowPlaying();
    }

    private void OnStopped()
    {
        if (Find(NowKey) is { } tab)
            RemoveTab(tab);
        // the song tab following the playing track has nothing to show.
        if (Find(SongKey) is { Content: SongPage { FollowsPlayer: true } } song)
            RemoveTab(song);
        SyncBar();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.Position) or nameof(Player.Duration):
                SyncProgress();
                break;
            case nameof(Player.PlaylistName):
                if (Find(NowKey) is { } tab)
                    tab.Header = NowHeader();
                break;
            case nameof(Player.MasterVolume):
                SyncVolume();
                break;
            default:
                SyncBar();
                break;
        }
    }

    // ───────────────────────── bottom bar ─────────────────────────

    private void SyncBar()
    {
        var cur = _p.Current?.Track;
        Waves.SetTrack(cur?.Title);
        BarTitle.Text = cur?.Title ?? L.T("bar.nothing");
        BarArtists.Text = cur?.ArtistsLine ?? L.T("bar.nothing_hint");
        NowButton.IsEnabled = cur is not null;
        foreach (var b in new Control[] { PrevButton, PlayButton, NextButton, SeekSlider })
            b.IsEnabled = _p.IsActive;
        PlayGlyph.Glyph = _p.IsPaused ? "" : "";
        ShuffleButton.IsChecked = _p.Shuffle;
        RepeatGlyph.Glyph = _p.Repeat == RepeatMode.One ? "" : "";
        RepeatGlyph.Foreground = _p.Repeat == RepeatMode.Off ? Ui.Muted : Ui.Accent;
        var repeat = L.T($"bar.repeat_{_p.Repeat.ToString().ToLowerInvariant()}");
        ToolTipService.SetToolTip(RepeatButton, repeat);
        AutomationProperties.SetName(RepeatButton, repeat);
        SyncProgress();
        SyncVolume();
        _ = SyncCoverAsync(cur);
    }

    private void OnCoversInvalidated(IReadOnlySet<string> changed)
    {
        if (_p.Current?.Track is { } t && changed.Contains(t.Key))
        {
            _coverKey = null;
            _ = SyncCoverAsync(t);
        }
    }

    private async Task SyncCoverAsync(Track? t)
    {
        var key = t is null ? null : $"{t.Key}|{t.CoverArt}";
        if (key == _coverKey)
            return;
        _coverKey = key;
        BarCover.Source = null;
        if (t is null)
            return;
        var image = await Covers.ImageAsync(t, 96);
        if (_coverKey == key)
            BarCover.Source = image;
    }

    private void SyncProgress()
    {
        Waves.SetPlaying(_p.IsActive && !_p.IsPaused);
        if (SeekSlider.IsDragging)
            return;
        _syncing = true;
        SeekSlider.Maximum = Math.Max(1, _p.Duration);
        SeekSlider.Value = Math.Min(_p.Position, SeekSlider.Maximum);
        _syncing = false;
        PosText.Text = _p.IsActive ? ProgressText(_p.Position) : "";
    }

    private void SyncVolume()
    {
        var pct = Math.Round(_p.MasterVolume * 100);
        _syncing = true;
        VolumeSlider.Value = pct;
        _syncing = false;
        VolumeGlyph.Glyph = pct switch { 0 => "", < 34 => "", < 67 => "", _ => "" };
    }

    private void SeekSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncing)
            return;
        PosText.Text = ProgressText((ulong)e.NewValue);
        // keyboard changes seek right away, a pointer drag — on release.
        if (!SeekSlider.IsDragging)
            _p.SeekTo((ulong)e.NewValue);
    }

    private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncing)
            return;
        _p.RequestMasterVolume((float)(e.NewValue / 100));
    }

    private string ProgressText(ulong position) => $"{Format.Duration(position)} / {Format.Duration(_p.Duration)}";

    private float _unmutedVolume = 1;
    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if (_p.MasterVolume > 0)
        {
            _unmutedVolume = _p.MasterVolume;
            _p.RequestMasterVolume(0);
        }
        else
            _p.RequestMasterVolume(_unmutedVolume);
    }

    private void NowButton_Click(object sender, RoutedEventArgs e) => OpenSong();
    private void Play_Click(object sender, RoutedEventArgs e) => _p.TogglePause();
    private void Prev_Click(object sender, RoutedEventArgs e) => _p.Prev();
    private void Next_Click(object sender, RoutedEventArgs e) => _p.Next();
    private void Shuffle_Click(object sender, RoutedEventArgs e) => _p.Shuffle = ShuffleButton.IsChecked == true;

    private void Repeat_Click(object sender, RoutedEventArgs e) =>
        _p.Repeat = _p.Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off,
        };

    // ───────────────────────── keyboard ─────────────────────────

    private VirtualKey? _handledKey;
    internal Action<ShortcutBinding?>? CaptureShortcut { get; set; }

    private void Shell_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (CaptureShortcut is { } capture)
        {
            e.Handled = true;
            if (e.Key is VirtualKey.Control or VirtualKey.Menu or VirtualKey.Shift or
                VirtualKey.LeftWindows or VirtualKey.RightWindows)
                return;
            CaptureShortcut = null;
            _handledKey = e.Key;
            capture(e.Key == VirtualKey.Escape ? null : Shortcuts.Read(e));
            return;
        }
        var pressed = Shortcuts.Read(e);
        var inText = e.OriginalSource is TextBox or PasswordBox or RichEditBox or AutoSuggestBox;
        foreach (var entry in Shortcuts.Entries)
        {
            var binding = Shortcuts.Get(entry);
            if (!binding.Enabled || binding.Key != pressed.Key || binding.Modifiers != pressed.Modifiers ||
                (inText && !entry.InText))
                continue;
            if (e.KeyStatus.WasKeyDown && entry.Id is not ("volume_up" or "volume_down" or "track_volume_up" or "track_volume_down" or "seek_forward" or "seek_back"))
            {
                e.Handled = true;
                return;
            }
            if (!RunShortcut(entry.Id))
                return;
            _handledKey = e.Key;
            e.Handled = true;
            return;
        }
    }

    private void Shell_PreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (_handledKey == e.Key)
        {
            _handledKey = null;
            e.Handled = true;
        }

    }

    private bool RunShortcut(string id)
    {
        var s = AppSettings.Current;
        switch (id)
        {
            case "play" when _p.IsActive: _p.TogglePause(); break;
            case "volume_up": _p.RequestMasterVolume(_p.MasterVolume + (float)(s.VolumeStep / 100)); break;
            case "volume_down": _p.RequestMasterVolume(_p.MasterVolume - (float)(s.VolumeStep / 100)); break;
            case "next" when _p.IsActive: _p.Next(); break;
            case "previous" when _p.IsActive: _p.Prev(); break;
            case "track_volume_up" when _p.Current is { } current:
                _p.RequestTrackVolume(current.Track, _p.TrackVolume + (float)(s.TrackVolumeStep / 100)); break;
            case "track_volume_down" when _p.Current is { } current:
                _p.RequestTrackVolume(current.Track, _p.TrackVolume - (float)(s.TrackVolumeStep / 100)); break;
            case "seek_forward" when _p.IsActive: _p.SeekBy(s.SeekStep); break;
            case "seek_back" when _p.IsActive: _p.SeekBy(-s.SeekStep); break;
            case "save" when Tabs.SelectedItem is TabViewItem { Content: ITabPage page }: page.SaveChanges(); break;
            case "close_tab" when Tabs.SelectedItem is TabViewItem tab: CloseRequested(tab); break;
            case "next_tab": CycleTabs(1); break;
            case "previous_tab": CycleTabs(-1); break;
            case "new_playlist": OpenPlaylistEditor(null); break;
            case "reindex" when Tabs.SelectedItem is TabViewItem { Tag: PlaylistsKey }: _ = IndexMusicDirAsync(); break;
            case "settings": OpenSettings(); break;
            case "quit": App.Window?.Close(); break;
            default: return false;
        }
        return true;
    }

    private void CycleTabs(int delta)
    {
        var count = Tabs.TabItems.Count;
        if (count > 0)
            Tabs.SelectedIndex = (Tabs.SelectedIndex + delta + count) % count;
    }
}