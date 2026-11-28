using DreamPlayer.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace DreamPlayer.Views;

public sealed record ShortcutBinding(VirtualKey Key, VirtualKeyModifiers Modifiers, bool Enabled = true);

internal static class Shortcuts
{
    internal sealed record Entry(string Id, ShortcutBinding Default, bool InText = false);
    private const VirtualKeyModifiers Ctrl = VirtualKeyModifiers.Control;
    internal static readonly Entry[] Entries =
    [
        new("play", new(VirtualKey.Space, 0)),
        new("volume_up", new(VirtualKey.Up, 0)),
        new("volume_down", new(VirtualKey.Down, 0)),
        new("next", new(VirtualKey.Right, 0)),
        new("previous", new(VirtualKey.Left, 0)),
        new("track_volume_up", new(VirtualKey.Up, Ctrl)),
        new("track_volume_down", new(VirtualKey.Down, Ctrl)),
        new("seek_forward", new(VirtualKey.Right, Ctrl)),
        new("seek_back", new(VirtualKey.Left, Ctrl)),
        new("save", new(VirtualKey.S, Ctrl), true),
        new("close_tab", new(VirtualKey.W, Ctrl), true),
        new("next_tab", new(VirtualKey.Tab, Ctrl), true),
        new("previous_tab", new(VirtualKey.Tab, Ctrl | VirtualKeyModifiers.Shift), true),
        new("new_playlist", new(VirtualKey.N, Ctrl), true),
        new("reindex", new(VirtualKey.R, Ctrl)),
        new("settings", new((VirtualKey)0xBC, Ctrl), true),
        new("quit", new(VirtualKey.Q, Ctrl), true),
    ];

    public static ShortcutBinding Get(Entry entry) =>
        AppSettings.Current.Shortcuts.GetValueOrDefault(entry.Id, entry.Default);

    public static ShortcutBinding Read(KeyRoutedEventArgs e)
    {
        static bool Down(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        var mods = (Down(VirtualKey.Control) ? Ctrl : 0)
            | (Down(VirtualKey.Shift) ? VirtualKeyModifiers.Shift : 0)
            | (Down(VirtualKey.Menu) ? VirtualKeyModifiers.Menu : 0);
        return new(e.Key, mods);
    }

    public static string Format(ShortcutBinding binding)
    {
        var prefixes = new List<string>();
        if (binding.Modifiers.HasFlag(Ctrl)) prefixes.Add("Ctrl");
        if (binding.Modifiers.HasFlag(VirtualKeyModifiers.Shift)) prefixes.Add("Shift");
        if (binding.Modifiers.HasFlag(VirtualKeyModifiers.Menu)) prefixes.Add("Alt");
        prefixes.Add(binding.Key == (VirtualKey)0xBC ? "," : binding.Key.ToString());
        return string.Join("+", prefixes);
    }
}
