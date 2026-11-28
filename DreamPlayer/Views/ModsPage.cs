using DreamPlayer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DreamPlayer.Views;

public sealed class ModsPage : UserControl, ITabPage
{
    private readonly StackPanel _list = new() { Spacing = 8 };

    public ModsPage()
    {
        var root = new StackPanel { Padding = new Thickness(18), Spacing = 12 };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = L.T("mods.add"), IsEnabled = CoreApi.Initialized && Mods.Available };
        add.Click += async (_, _) =>
        {
            if (await Ui.PickFileAsync(".dll") is { } path &&
                await Ui.ConfirmAsync(XamlRoot, L.T("mods.add"), path, L.T("mods.add")))
                Run("mods_add", () => Mods.Add(path));
        };
        toolbar.Children.Add(add);
        toolbar.Children.Add(Command("mods.rescan", Native.ModsRescan));
        toolbar.Children.Add(Command("mods.start_all", Native.ModsStartAll));
        toolbar.Children.Add(Command("mods.stop_all", Native.ModsStopAll));
        root.Children.Add(toolbar);
        root.Children.Add(_list);
        Content = new ScrollViewer { Content = root };
        Mods.Changed += Refresh;
        Refresh();
    }

    public void OnClosed() => Mods.Changed -= Refresh;

    private static Button Command(string label, Func<uint> action)
    {
        var button = new Button { Content = L.T(label), IsEnabled = CoreApi.Initialized && Mods.Available };
        button.Click += (_, _) => Run(label, action);
        return button;
    }

    private static void Run(string operation, Func<uint> action)
    {
        var status = action();
        Mods.Report(operation, status);
        if (status != 0)
            ShellView.Current?.Notify(L.F("mods.failed", status), DreamPlayer.Services.LogLevel.Error);
    }

    private void Refresh()
    {
        _list.Children.Clear();
        var mods = Mods.List();
        if (mods.Count == 0)
            _list.Children.Add(new TextBlock { Text = L.T(Mods.Available ? "mods.empty" : "mods.unavailable"), Foreground = Ui.Muted });
        foreach (var mod in mods)
        {
            var card = new StackPanel { Spacing = 6 };
            card.Children.Add(new TextBlock { Text = $"{mod.Name}  {mod.Version}", Foreground = Ui.Accent });
            foreach (var text in new[] { mod.Author, mod.Description, mod.Error })
                if (!string.IsNullOrEmpty(text))
                    card.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });

            var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            commands.Children.Add(mod.State == 1
                ? Command("mods.stop", () => Native.ModsStop(mod.Path))
                : Command("mods.start", () => Native.ModsStart(mod.Path)));
            foreach (var tab in Mods.Tabs(mod))
            {
                var open = new Button { Content = tab.Title };
                open.Click += (_, _) => ShellView.Current?.OpenModTab(tab);
                commands.Children.Add(open);
            }
            if (!mod.IsStatic)
            {
                var remove = new Button { Content = L.T("common.remove") };
                remove.Click += async (_, _) =>
                {
                    if (await Ui.ConfirmAsync(XamlRoot, L.T("mods.remove_title"), mod.Name,
                            L.T("common.remove"), destructive: true))
                        Run("mods_remove", () => Mods.Remove(mod.Path));
                };
                commands.Children.Add(remove);
            }
            card.Children.Add(commands);
            _list.Children.Add(new Border { Style = (Style)Application.Current.Resources["DpPane"], Child = card });
        }
    }
}

public sealed class AboutPage : UserControl
{
    public AboutPage()
    {
        var content = new StackPanel { Padding = new Thickness(22), Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = "Dream Player",
            FontSize = 28,
            Foreground = Ui.Accent,
            FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["DpMono"],
        });
        content.Children.Add(new TextBlock { Text = L.T("about.tagline") });
        content.Children.Add(new TextBlock { Text = $"Windows · {typeof(AboutPage).Assembly.GetName().Version}" });
        foreach (var project in new[] { "windows_front_player", "rs_dream_player", "gtk_front_player", "android_front_player" })
            content.Children.Add(new HyperlinkButton
            {
                Content = project,
                NavigateUri = new Uri($"https://github.com/ksimilikon/{project}"),
            });
        foreach (var (title, relativePath) in new[]
        {
            ("Dream Player", "Assets/LICENSE-app.txt"),
            ("Terminus (TTF)", "Assets/Fonts/LICENSE-Terminus.txt"),
        })
        {
            var license = new Button { Content = title + " · " + L.T("about.license") };
            license.Click += async (_, _) =>
            {
                var path = Path.Combine(AppContext.BaseDirectory, relativePath);
                if (File.Exists(path))
                    await Ui.ShowTextAsync(XamlRoot, title, await File.ReadAllTextAsync(path));
            };
            content.Children.Add(license);
        }
        Content = new ScrollViewer { Content = content };
    }
}
