using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Win32;

using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

namespace AutoWiFiSwitcher;

/// <summary>
/// Follows the Wi-Fi networks Windows sees and switches to the highest-priority one in range.
/// No polling by default: Windows scans on its own and raises AvailableNetworksChanged.
/// All events come on background threads.
/// </summary>
internal sealed class WifiWatcher(Func<Settings> settings)
{
	private static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(5);

	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly HashSet<string> _suggested = [];
	private readonly Dictionary<string, DateTime> _failed = [];
	private WiFiAdapter? _adapter;

	/// <summary>SSID → signal bars of every network in range.</summary>
	public IReadOnlyDictionary<string, int> Visible { get; private set; } = new Dictionary<string, int>();
	public string? ConnectedSsid { get; private set; }
	public bool LocationDenied { get; private set; }

	public event Action? StateChanged;
	public event Action<string>? Switched;
	public event Action<string>? UnknownNetwork;

	public async Task StartAsync()
	{
		var access = await WiFiAdapter.RequestAccessAsync();
		LocationDenied = access != WiFiAccessStatus.Allowed;
		if (!LocationDenied)
			_adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();

		if (_adapter is null)
		{
			StateChanged?.Invoke();
			return;
		}

		_adapter.AvailableNetworksChanged += (_, _) => _ = EvaluateAsync();
		NetworkInformation.NetworkStatusChanged += _ => _ = EvaluateAsync();
		await ScanAsync();
	}

	public async Task ScanAsync()
	{
		if (_adapter is null)
			return;
		try
		{
			await _adapter.ScanAsync();
		}
		catch (UnauthorizedAccessException)
		{
			LocationDenied = true;
		}
		await EvaluateAsync();
	}

	/// <summary>Lets a dismissed suggestion come back, e.g. after the user removed the network from the list.</summary>
	public void ForgetSuggestion(string ssid)
	{
		lock (_suggested)
			_suggested.Remove(ssid);
	}

	private async Task EvaluateAsync()
	{
		if (_adapter is null)
			return;

		await _gate.WaitAsync();
		try
		{
			var networks = _adapter.NetworkReport.AvailableNetworks
				.Where(n => !string.IsNullOrEmpty(n.Ssid))
				.GroupBy(n => n.Ssid)
				.ToDictionary(g => g.Key, g => g.MaxBy(n => n.SignalBars)!);

			var profile = await _adapter.NetworkAdapter.GetConnectedProfileAsync();
			var connected = profile?.IsWlanConnectionProfile == true
				? profile.WlanConnectionProfileDetails.GetConnectedSsid()
				: null;
			if (string.IsNullOrEmpty(connected))
				connected = null;

			Visible = networks.ToDictionary(kv => kv.Key, kv => (int)kv.Value.SignalBars);
			ConnectedSsid = connected;
			LocationDenied = IsLocationDeniedInSettings() || (connected is not null && networks.Count == 0);
			StateChanged?.Invoke();

			var s = settings();
			if (connected is not null && !s.Priority.Contains(connected))
			{
				bool isNew;
				lock (_suggested)
					isNew = _suggested.Add(connected);
				if (s.SuggestUnknown && !s.Ignored.Contains(connected) && isNew)
					UnknownNetwork?.Invoke(connected);
				return;
			}

			// ponytail: no hysteresis — a target on the edge of range may flip back and forth; add a SignalBars >= 2 floor if that happens.
			var target = s.Priority.FirstOrDefault(networks.ContainsKey);
			if (target is null || target == connected)
				return;

			// A wrong password or a captive network would fail every event; give it a rest.
			if (_failed.TryGetValue(target, out var failedAt) && DateTime.UtcNow - failedAt < RetryFailedAfter)
				return;

			var result = await _adapter.ConnectAsync(networks[target], WiFiReconnectionKind.Automatic);
			if (result.ConnectionStatus == WiFiConnectionStatus.Success)
			{
				_failed.Remove(target);
				Switched?.Invoke(target);
			}
			else
			{
				_failed[target] = DateTime.UtcNow;
			}
		}
		catch (Exception)
		{
			// The adapter can vanish mid-call (sleep, airplane mode); the next event tries again.
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>
	/// Windows 11 hides Wi-Fi scan results from desktop apps without location access,
	/// and WinRT still reports access as allowed. The consent store tells the truth.
	/// </summary>
	private static bool IsLocationDeniedInSettings()
	{
		const string key = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
		static bool Denied(RegistryKey root, string path) =>
			string.Equals(root.OpenSubKey(path)?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);

		return Denied(Registry.LocalMachine, key) || Denied(Registry.CurrentUser, key) || Denied(Registry.CurrentUser, key + @"\NonPackaged");
	}
}
