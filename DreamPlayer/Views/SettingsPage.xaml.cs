// SETTINGS tab. The language switch rebuilds the shell (x:Bind texts are set
// once per page), the output device switch keeps playback going.

using DreamPlayer.Core;
using DreamPlayer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DreamPlayer.Views;

public sealed partial class SettingsPage : UserControl, ITabPage
{
    private static readonly (string Code, string Name)[] Languages = [("auto", "settings.language_system"), ("ru", "Русский"), ("en", "English")];

    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = AppSettings.Current;
        AddTracksToEnd.IsOn = s.AddTracksToPlaylistEnd;
        ClosePlayedPlaylist.IsOn = s.ClosePlayedPlaylist;
        RepeatPlaylist.IsOn = Player.Instance.Repeat == RepeatMode.All;
        FontBox.ItemsSource = new[] { "Terminus", L.T("settings.font_system") };
        FontBox.SelectedIndex = s.SystemFont ? 1 : 0;
        FontScaleSlider.Value = FontSettings.Current.Scale;
        FontScaleLabel.Text = L.F("settings.font_scale_value", FontSettings.Current.Scale);
        var themes = Appearance.ThemeNames();
        ThemeBox.ItemsSource = new[] { L.T("settings.theme_dark") }.Concat(themes).ToArray();
        ThemeBox.SelectedIndex = Array.IndexOf(themes, s.Theme) + 1;
        BuildPalette();
        BuildShortcuts();
        foreach (var path in new[] { App.DataDir, App.ConfigDir, App.CacheDir, App.CoversDir, Appearance.ThemeDirectory, Path.Combine(App.DataDir, "mods") })
        {
            var open = new Button { Content = path };
            open.Click += (_, _) => Ui.OpenPath(path);
            PathsPanel.Children.Add(open);
        }
        foreach (var (code, name) in Languages)
            LanguageBox.Items.Add(code == "auto" ? L.T(name) : name);
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, l => l.Code == s.Language));
        SpeedSlider.Value = s.Speed;
        SyncSpeedText();
        SeekStepBox.Value = s.SeekStep;
        MusicDirBox.Text = s.MusicDir;
        VerboseSwitch.IsOn = s.VerboseLog;
        LoadDevices();
        SyncLibraryInfo();
        FillAbout();
        Library.Instance.Changed += SyncLibraryInfo;
        _loading = false;
    }

    public void OnClosed()
    {
        Library.Instance.Changed -= SyncLibraryInfo;
        if (ShellView.Current is { } shell)
            shell.CaptureShortcut = null;
    }

    private void LoadDevices()
    {
        var was = _loading;
        _loading = true;
        DeviceBox.Items.Clear();
        if (CoreApi.Initialized)
        {
            var current = CoreApi.Engine.OutputDevice();
            foreach (var d in CoreApi.Engine.OutputDevices())
                DeviceBox.Items.Add(d);
            DeviceBox.SelectedItem = DeviceBox.Items.OfType<string>().FirstOrDefault(d => d == current);
        }
        DeviceBox.IsEnabled = DeviceBox.Items.Count > 0;
        _loading = was;
    }

    private void SyncLibraryInfo()
    {
        var lib = Library.Instance;
        LibraryInfo.Text = L.F("settings.library_info", lib.Pool.Count, Math.Max(0, lib.Playlists.Count - 1),
            lib.Pool.Count(t => t.Invalid));
    }

    private void SyncSpeedText() => SpeedText.Text = L.F("settings.speed", SpeedSlider.Value.ToString("0.00"));

    private void FillAbout()
    {
        var core = Path.Combine(AppContext.BaseDirectory, "dream_player.dll");
        var rows = new (string, string)[]
        {
            ("settings.core_status", App.CoreLoadError is { } err
                ? L.F("settings.core_missing", err)
                : App.CoreStatus is { } st ? CoreApi.Describe(st) : "—"),
            ("settings.core_lib", File.Exists(core) ? core : "—"),
            ("settings.data_dir", App.DataDir),
            ("settings.config_dir", App.ConfigDir),
            ("settings.panics", CoreApi.PanicCount.ToString()),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            AboutGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var key = new TextBlock { Text = L.T(rows[i].Item1), Foreground = Ui.Muted };
            var value = new TextBlock { Text = rows[i].Item2, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(key, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            AboutGrid.Children.Add(key);
            AboutGrid.Children.Add(value);
        }
    }

    // ───────────────────────── events ─────────────────────────

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageBox.SelectedIndex < 0)
            return;
        var code = Languages[LanguageBox.SelectedIndex].Code;
        if (code == AppSettings.Current.Language)
            return;
        AppSettings.Current.Language = code;
        AppSettings.Save();
        L.Language = L.ResolveLanguage(code);
        CoreLog.Info("app", $"interface language: {code}");
        // after the current event: the shell (and this page) are replaced.
        DispatcherQueue.TryEnqueue(() => App.Window?.Rebuild(ShellView.SettingsKey));
    }

    private void DeviceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DeviceBox.SelectedItem is not string name)
            return;
        if (!Player.Instance.SwitchDevice(name))
            LoadDevices();
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e) => LoadDevices();

    private void SpeedSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        SyncSpeedText();
        if (!_loading && CoreApi.Initialized)
            Player.Instance.SetSpeed((float)e.NewValue);
    }

    private void ResetSpeed_Click(object sender, RoutedEventArgs e) => SpeedSlider.Value = 1;

    private void SeekStepBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue))
            return;
        AppSettings.Current.SeekStep = (int)Math.Clamp(args.NewValue, 1, 120);
        AppSettings.Save();
    }

    private void MusicDirBox_LostFocus(object sender, RoutedEventArgs e) => SetMusicDir(MusicDirBox.Text.Trim());

    private async void BrowseMusicDir_Click(object sender, RoutedEventArgs e)
    {
        if (await Ui.PickFolderAsync() is not { } dir)
            return;
        MusicDirBox.Text = dir;
        if (SetMusicDir(dir) && ShellView.Current is { } shell)
            await shell.IndexMusicDirAsync();
    }

    /// `true` — the directory changed.
    private static bool SetMusicDir(string dir)
    {
        if (dir.Length == 0 || dir == AppSettings.Current.MusicDir)
            return false;
        AppSettings.Current.MusicDir = dir;
        AppSettings.Save();
        CoreLog.Info("app", $"music directory: {dir}");
        return true;
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        SetMusicDir(MusicDirBox.Text.Trim());
        if (ShellView.Current is { } shell)
            await shell.IndexMusicDirAsync();
    }

    private async void ScanFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ShellView.Current is { } shell)
            await shell.ScanFolderAsync();
    }

    private async void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        if (ShellView.Current is { } shell)
            await shell.AddFilesAsync();
    }

    private async void RemoveInvalid_Click(object sender, RoutedEventArgs e)
    {
        if (ShellView.Current is { } shell)
            await shell.RemoveInvalidAsync();
    }

    private void FontScaleSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading)
            return;
        FontSettings.Current.Scale = e.NewValue;
        AppSettings.Current.FontScale = FontSettings.Current.Scale;
        FontScaleLabel.Text = L.F("settings.font_scale_value", FontSettings.Current.Scale);
        AppSettings.Save();
    }

    private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;
        AppSettings.Current.SystemFont = FontBox.SelectedIndex == 1;
        AppSettings.Save();
        Appearance.Apply();
        App.Window?.Rebuild(ShellView.SettingsKey);
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedIndex < 0)
            return;
        AppSettings.Current.Theme = ThemeBox.SelectedIndex == 0 ? "" : (string)ThemeBox.SelectedItem;
        AppSettings.Save();
        Appearance.ApplyColors();
        BuildPalette();
    }

    private void BuildPalette()
    {
        PalettePanel.Children.Clear();
        var theme = Appearance.ThemeColors();
        foreach (var (key, fallback) in Appearance.Colors)
        {
            var textbox = new TextBox
            {
                Header = L.T($"palette.{key}"),
                Text = Appearance.PaletteValue(key, fallback, theme),
                Width = 128,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            textbox.LostFocus += (_, _) =>
            {
                if (Ui.ParseColor(textbox.Text) is { } color)
                {
                    AppSettings.Current.Palette[key] = Ui.ToHex(color);
                    AppSettings.Save();
                    Appearance.ApplyColors();
                }
                textbox.Text = Appearance.PaletteValue(key, fallback, theme);
            };
            PalettePanel.Children.Add(textbox);
        }
        var reset = new Button { Content = L.T("settings.palette_reset") };
        reset.Click += (_, _) =>
        {
            AppSettings.Current.Palette.Clear();
            AppSettings.Save();
            Appearance.ApplyColors();
            BuildPalette();
        };
        PalettePanel.Children.Add(reset);
    }

    private void BuildShortcuts()
    {
        ShortcutPanel.Children.Clear();
        foreach (var entry in Shortcuts.Entries)
        {
            var binding = Shortcuts.Get(entry);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var enabled = new CheckBox { Content = L.T($"shortcut.{entry.Id}"), IsChecked = binding.Enabled, MinWidth = 200 };
            var capture = new Button { Content = Shortcuts.Format(binding), MinWidth = 100 };
            var reset = new Button { Content = L.T("common.reset") };
            void SaveBinding(ShortcutBinding value)
            {
                AppSettings.Current.Shortcuts[entry.Id] = value;
                AppSettings.Save();
                capture.Content = Shortcuts.Format(value);
            }
            enabled.Click += (_, _) => SaveBinding(Shortcuts.Get(entry) with { Enabled = enabled.IsChecked == true });
            capture.Click += (_, _) =>
            {
                if (ShellView.Current is not { } shell)
                    return;
                shell.CaptureShortcut?.Invoke(null);
                capture.Content = L.T("shortcut.capture");
                shell.CaptureShortcut = value =>
                {
                    if (value is not null)
                        SaveBinding(value with { Enabled = enabled.IsChecked == true });
                    else
                        capture.Content = Shortcuts.Format(Shortcuts.Get(entry));
                };
            };
            reset.Click += (_, _) =>
            {
                AppSettings.Current.Shortcuts.Remove(entry.Id);
                AppSettings.Save();
                enabled.IsChecked = true;
                capture.Content = Shortcuts.Format(entry.Default);
            };
            row.Children.Add(enabled);
            row.Children.Add(capture);
            row.Children.Add(reset);
            ShortcutPanel.Children.Add(row);
        }
        AddVolumeStep("shortcut.volume_step", AppSettings.Current.VolumeStep, value => AppSettings.Current.VolumeStep = value);
        AddVolumeStep("shortcut.track_volume_step", AppSettings.Current.TrackVolumeStep, value => AppSettings.Current.TrackVolumeStep = value);
    }

    private void AddVolumeStep(string label, double value, Action<double> save)
    {
        var step = new NumberBox
        {
            Header = L.T(label), Value = value, Minimum = 1, Maximum = 100,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        step.FontFamily = Appearance.BodyFont;
        step.SetBinding(Control.FontSizeProperty, Appearance.FontBinding(15));
        step.ValueChanged += (_, e) =>
        {
            if (!double.IsFinite(e.NewValue))
                return;
            save(e.NewValue);
            AppSettings.Save();
        };
        ShortcutPanel.Children.Add(step);
    }

    private void AddTracksToEnd_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppSettings.Current.AddTracksToPlaylistEnd = AddTracksToEnd.IsOn;
        AppSettings.Save();
    }

    private void ClosePlayedPlaylist_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppSettings.Current.ClosePlayedPlaylist = ClosePlayedPlaylist.IsOn;
        AppSettings.Save();
    }

    private void RepeatPlaylist_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        if (RepeatPlaylist.IsOn)
            Player.Instance.Repeat = RepeatMode.All;
        else if (Player.Instance.Repeat == RepeatMode.All)
            Player.Instance.Repeat = RepeatMode.Off;
    }

    private void VerboseSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        CoreLog.Verbose = AppSettings.Current.VerboseLog = VerboseSwitch.IsOn;
        AppSettings.Save();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e) => ShellView.Current?.OpenLog();
}
