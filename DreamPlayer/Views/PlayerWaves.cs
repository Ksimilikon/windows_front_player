using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace DreamPlayer.Views;

public sealed class PlayerWaves : Canvas
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Polygon[] _waves;
    private double _phase;
    private string? _title;
    private readonly (double Frequency, double Phase, double Speed, double Amplitude, double Height)[] _shapes = new (double, double, double, double, double)[3];

    public PlayerWaves()
    {
        IsHitTestVisible = false;
        _waves = Enumerable.Range(0, 3).Select(i => new Polygon
        {
            Fill = Ui.Accent,
            Opacity = 0.04 + i * 0.02,
        }).ToArray();
        foreach (var wave in _waves)
            Children.Add(wave);
        SetTrack("");
        SizeChanged += (_, _) => Draw();
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) =>
        {
            _phase += 0.04;
            Draw();
        };
    }

    public void SetTrack(string? title)
    {
        if (string.Equals(_title, title, StringComparison.Ordinal))
            return;
        _title = title;
        _phase = 0;
        // FNV-1a over UTF-16 code units gives a stable seed across launches.
        uint seed = 2166136261;
        foreach (var character in title ?? "")
            seed = unchecked((seed ^ character) * 16777619);
        var random = new Random((int)(seed & 0x7FFF_FFFF));
        for (var i = 0; i < _shapes.Length; i++)
            _shapes[i] = (4.4 + random.NextDouble() * 8, random.NextDouble() * Math.Tau,
                (0.35 + random.NextDouble() * 0.85) * (i == 1 ? -1 : 1),
                0.1 + random.NextDouble() * 0.13, 0.43 + random.NextDouble() * 0.28);
        Draw();
    }

    public void SetPlaying(bool playing)
    {
        if (playing)
            _timer.Start();
        else
            _timer.Stop();
    }

    private void Draw()
    {
        for (var i = 0; i < _waves.Length; i++)
        {
            var points = _waves[i].Points;
            points.Clear();
            for (var sample = 0; sample <= 64; sample++)
            {
                var fraction = sample / 64.0;
                var shape = _shapes[i];
                var angle = fraction * shape.Frequency + shape.Phase + _phase * shape.Speed;
                points.Add(new Point(ActualWidth * fraction, ActualHeight * (shape.Height + shape.Amplitude * Math.Sin(angle))));
            }
            points.Add(new Point(ActualWidth, ActualHeight));
            points.Add(new Point(0, ActualHeight));
        }
    }
}
