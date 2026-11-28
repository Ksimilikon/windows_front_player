using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace DreamPlayer.Views;

public sealed class FontSettings : INotifyPropertyChanged, IValueConverter
{
    internal static FontSettings Source { get; set; } = new();
    internal static FontSettings Current => Source;
    private double _scale = 1;

    public event PropertyChangedEventHandler? PropertyChanged;

    public double Scale
    {
        get => _scale;
        set
        {
            var scale = double.IsFinite(value) ? Math.Clamp(Math.Round(value * 2) / 2, 0.5, 4) : 1;
            if (_scale == scale)
                return;
            _scale = scale;
            PropertyChanged?.Invoke(this, new(nameof(Scale)));
        }
    }

    public object Convert(object value, Type targetType, object parameter, string language) =>
        double.Parse(parameter.ToString()!, CultureInfo.InvariantCulture) * Scale;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
