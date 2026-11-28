using System.Text;
using DreamPlayer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DreamPlayer.Views;

internal sealed class ModTabPage : UserControl, ITabPage
{
    private readonly Mods.Tab _tab;
    private readonly StackPanel _content = new() { Padding = new Thickness(18), Spacing = 8 };

    public ModTabPage(Mods.Tab tab)
    {
        _tab = tab;
        Content = new ScrollViewer { Content = _content };
        Mods.Changed += Refresh;
        Refresh();
    }

    public void OnClosed() => Mods.Changed -= Refresh;

    private unsafe FFIModTab* Current() =>
        Native.ModsGetTab(_tab.Path, _tab.Index, out var address) == 0 ? (FFIModTab*)address : null;

    private unsafe void Refresh()
    {
        _content.Children.Clear();
        var tab = Current();
        if (tab != null)
            AddElements(_content, (FFIModElement*)tab->Elements, tab->Length, []);
    }

    private unsafe void AddElements(StackPanel panel, FFIModElement* elements, nuint count, int[] parent)
    {
        if (elements == null)
            return;
        for (var i = 0; i < checked((int)count); i++)
        {
            int[] path = [.. parent, i];
            var element = elements[i];
            var title = element.Kind is 0 or 2 or 3 or 7 or 8 ? Native.Str(element.A) : null;
            switch (element.Kind)
            {
                case 0:
                    panel.Children.Add(new TextBlock { Text = title ?? "", TextWrapping = TextWrapping.Wrap });
                    break;
                case 1 when element.A != 0 && element.B > 0:
                    var image = new Image { HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 320 };
                    panel.Children.Add(image);
                    _ = LoadImage(image, new ReadOnlySpan<byte>((void*)element.A, checked((int)element.B)).ToArray());
                    break;
                case 2:
                    var input = new TextBox { PlaceholderText = title ?? "", MinWidth = 160 };
                    if (element.B != 0 && element.C > 0)
                    {
                        var bytes = new ReadOnlySpan<byte>((void*)element.B, checked((int)element.C));
                        var end = bytes.IndexOf((byte)0);
                        input.Text = Encoding.UTF8.GetString(end >= 0 ? bytes[..end] : bytes);
                    }
                    input.TextChanged += (_, _) => WriteInput(path, input.Text);
                    panel.Children.Add(input);
                    break;
                case 3:
                    var button = new Button { Content = title };
                    button.Click += (_, _) => Activate(path, 0);
                    panel.Children.Add(button);
                    break;
                case 4:
                    var list = new ListView { ItemsSource = Mods.Strings(element.A, (nuint)element.B), MaxHeight = 320 };
                    if (element.C != 0)
                        list.SelectionChanged += (_, _) =>
                        {
                            if (list.SelectedIndex >= 0)
                                Activate(path, (ulong)list.SelectedIndex);
                        };
                    panel.Children.Add(list);
                    break;
                case 5:
                    var box = new StackPanel { Spacing = 8,
                        Orientation = (byte)element.C != 0 ? Orientation.Horizontal : Orientation.Vertical };
                    AddElements(box, (FFIModElement*)element.A, (nuint)element.B, path);
                    panel.Children.Add(box);
                    break;
                case 7:
                    var toggle = new ToggleSwitch { Header = title, IsOn = (byte)element.B != 0 };
                    toggle.Toggled += (_, _) => Activate(path, toggle.IsOn ? 1UL : 0UL);
                    panel.Children.Add(toggle);
                    break;
                case 8:
                    var select = new ComboBox { Header = title, ItemsSource = Mods.Strings(element.B, (nuint)element.C) };
                    select.SelectedIndex = (nuint)element.D < (nuint)element.C ? (int)element.D : -1;
                    select.SelectionChanged += (_, _) =>
                    {
                        if (select.SelectedIndex >= 0)
                            Activate(path, (ulong)select.SelectedIndex);
                    };
                    panel.Children.Add(select);
                    break;
            }
        }
    }

    private unsafe FFIModElement* Find(int[] path)
    {
        var tab = Current();
        if (tab == null)
            return null;
        var elements = (FFIModElement*)tab->Elements;
        var count = tab->Length;
        FFIModElement* element = null;
        for (var depth = 0; depth < path.Length; depth++)
        {
            var index = path[depth];
            if (elements == null || (nuint)index >= count)
                return null;
            element = &elements[index];
            if (depth + 1 == path.Length)
                return element;
            if (element->Kind != 5)
                return null;
            elements = (FFIModElement*)element->A;
            count = (nuint)element->B;
        }
        return element;
    }

    private unsafe void Activate(int[] path, ulong target)
    {
        var element = Find(path);
        if (element != null)
        {
            var status = Native.ModsActivate(_tab.Path, (nint)element, target);
            DispatcherQueue.TryEnqueue(() => Mods.Report("mods_activate", status));
        }
    }

    private unsafe void WriteInput(int[] path, string text)
    {
        var element = Find(path);
        if (element == null || element->Kind != 2 || element->B == 0 || element->C <= 0)
            return;
        var buffer = new Span<byte>((void*)element->B, checked((int)element->C));
        Encoding.UTF8.GetEncoder().Convert(text.AsSpan(), buffer[..^1], true, out _, out var written, out _);
        buffer[written] = 0;
    }

    private static async Task LoadImage(Image image, byte[] bytes) =>
        image.Source = await Covers.DecodeAsync(bytes, 320, "mod image");
}
