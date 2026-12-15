using System.ComponentModel;

namespace AutoWiFiSwitcher;

/// <summary>One row of the priority list.</summary>
public sealed class NetworkItem(string ssid) : INotifyPropertyChanged
{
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

	// Two icons in the row instead of one brush property: the plain one inherits the theme
	// foreground, which a brush read from code would freeze at the theme active at startup.
	public bool IsConnected => _isConnected;
	public bool IsNotConnected => !_isConnected;
}
