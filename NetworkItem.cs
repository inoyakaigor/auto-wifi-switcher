using System.ComponentModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace AutoWiFiSwitcher;

/// <summary>One row of the priority list.</summary>
public sealed class NetworkItem(string ssid) : INotifyPropertyChanged
{
	private static readonly Brush ConnectedBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x87, 0xCE, 0xEB));

	private int? _bars;
	private bool _isConnected;

	public string Ssid { get; } = ssid;

	public event PropertyChangedEventHandler? PropertyChanged;

	/// <summary>Signal bars 0–4, or null when the network is not in range.</summary>
	public void Update(int? bars, bool isConnected)
	{
		if (_bars == bars && _isConnected == isConnected)
			return;
		_bars = bars;
		_isConnected = isConnected;
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
	}

	// Segoe Fluent Icons: Wifi1 E872, Wifi2 E873, Wifi3 E874, Wifi E701.
	public string Glyph => _bars switch
	{
		null or >= 4 => "",
		3 => "",
		2 => "",
		_ => "",
	};

	public double IconOpacity => _bars is null ? 0.35 : 1;

	public Brush IconBrush => _isConnected
		? ConnectedBrush
		: (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
}
